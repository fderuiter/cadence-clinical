using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Modules;
using Cadence.Modules.Intelligence.Grounding;
using Cadence.Modules.Intelligence.Grounding.PlanStore;
using Cadence.Modules.Intelligence.Tools;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using KernelContentHash = Cadence.Kernel.Trust.ContentHash;

namespace Cadence.Kernel.Host.Intelligence;

/// <summary>
/// The kernel host's <see cref="IPlanArtifactStore"/> (ADR-2633 §4.9, ADR-2632). Registering an artifact is an Execute
/// verb the kernel refuses to agents, so the host records an agent's plan as its dedicated plan operator
/// (<see cref="Operator"/>), never as the agent or its requester. It checks the bytes against the plan's hash, stores
/// them in <c>intelligence.agent_plans</c> through the kernel command pipeline, then registers the kernel artifact
/// version whose storage reference names that row. Both writes are audited, and a retry for the same run replays them.
/// </summary>
internal sealed class KernelPlanArtifactStore(IServiceScopeFactory scopes, IAgentPlans storedPlans) : IPlanArtifactStore
{
    /// <summary>The plan operator's service account name.</summary>
    public const string ServiceAccountName = "intelligence-plans";

    /// <summary>The longest artifact title the kernel stores.</summary>
    private const int MaxTitleLength = 500;

    /// <summary>The plan operator: the service account that stores plans and registers their artifact versions.</summary>
    public static readonly Actor Operator = KernelAuthorityOptions.AgentPlanOperator;

    /// <inheritdoc />
    public async Task<CommandResult<ArtifactVersionId>> StoreAsync(
        AgentPrincipal principal, StudyId study, PlanContent plan, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(plan);
        if (Problem(plan) is { } problem)
        {
            return AgentPlanErrors.Invalid.WithMessage(problem);
        }

        if (Intent(plan.Utf8) is not { } intent)
        {
            return AgentPlanErrors.Invalid.WithMessage("The plan is not an agent plan document.");
        }

        var tenant = principal.Tenant;
        var version = ArtifactVersionId.FromGuid(Derive(tenant, principal.RunId, "version"));
        var artifact = ArtifactId.FromGuid(Derive(tenant, principal.RunId, "artifact"));
        var reason = string.Create(
            CultureInfo.InvariantCulture,
            $"Plan of agent run {principal.RunId:N} by {principal.Agent.Id} for {principal.Requester.Id}, stored for human review (ADR-2633).");
        var metadata = new CommandMetadata(principal.RunId);

        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ModuleServiceActor>().ActAsServiceAccount(ServiceAccountName);
        var sender = scope.ServiceProvider.GetRequiredService<IKernelCommandSender>();

        var stored = await sender.SendAsync(
            new StoreAgentPlan(
                tenant, version, study, principal.RunId, plan.Utf8, plan.ContentHash, plan.MediaType, Key(principal, "store"), reason),
            metadata,
            cancellationToken).ConfigureAwait(false);
        if (!stored.IsSuccess)
        {
            if (stored.Error!.Code != KernelErrors.AlreadyExists.Code)
            {
                return stored.Error;
            }

            // Another attempt for this run stored a plan first: only the same bytes may stand for it.
            var existing = await storedPlans.FindAsync(tenant, version, cancellationToken).ConfigureAwait(false);
            if (existing is null || !string.Equals(existing.ContentHash, plan.ContentHash, StringComparison.Ordinal))
            {
                return AgentPlanErrors.Invalid.WithMessage("Another plan is already stored for this agent run.");
            }
        }

        var registered = await sender.SendAsync(
            new RegisterArtifact(
                tenant,
                artifact,
                version,
                ArtifactKind.Other,
                study,
                Title(intent),
                new ArtifactContent(plan.ContentHash, plan.Utf8.LongLength, plan.MediaType, AgentPlan.StorageRefFor(version)),
                Key(principal, "register"),
                reason),
            metadata,
            cancellationToken).ConfigureAwait(false);
        return registered.IsSuccess || registered.Error!.Code == KernelErrors.AlreadyExists.Code
            ? CommandResult<ArtifactVersionId>.Success(version)
            : registered.Error;
    }

    /// <summary>Why the plan cannot be stored, or null when it can.</summary>
    internal static string? Problem(PlanContent plan)
    {
        if (!string.Equals(plan.MediaType, PlanDocument.MediaType, StringComparison.Ordinal))
        {
            return $"Only {PlanDocument.MediaType} plans are stored.";
        }

        if (plan.Utf8 is not { Length: > 0 and <= AgentPlan.MaxBytes })
        {
            return $"A plan has 1 to {AgentPlan.MaxBytes} bytes.";
        }

        return string.Equals(KernelContentHash.OfBytes(plan.Utf8), plan.ContentHash, StringComparison.Ordinal)
            ? null
            : "The plan's bytes do not hash to its content hash.";
    }

    private static string? Intent(byte[] utf8)
    {
        try
        {
            return JsonSerializer.Deserialize(utf8, IntelligenceToolsJsonContext.Default.PlanDocument)?.Intent;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string Title(string intent)
    {
        const string Prefix = "Agent plan: ";
        var text = intent.Trim();
        var room = MaxTitleLength - Prefix.Length;
        return Prefix + (text.Length <= room ? text : string.Concat(text.AsSpan(0, room - 1), "…"));
    }

    private static string Key(AgentPrincipal principal, string step) =>
        string.Create(CultureInfo.InvariantCulture, $"agent-plan:{principal.RunId:N}:{step}");

    /// <summary>A stable id for one run's plan, so a retry names the same artifact version.</summary>
    internal static Guid Derive(TenantId tenant, Guid runId, string slot)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture, $"cadence:agent-plan:{tenant}:{runId:N}:{slot}")));
        Span<byte> guid = stackalloc byte[16];
        bytes.AsSpan(0, 16).CopyTo(guid);
        guid[6] = (byte)((guid[6] & 0x0F) | 0x50);
        guid[8] = (byte)((guid[8] & 0x3F) | 0x80);
        return new Guid(guid);
    }
}

/// <summary>Registers the kernel host's plan store (ADR-2633 §4.9).</summary>
public static class KernelPlanArtifactStoreServiceCollectionExtensions
{
    /// <summary>
    /// Adds the module's plan store command and reader, and <see cref="IPlanArtifactStore"/> as the host's plan operator.
    /// Call it after <c>AddCadenceIntelligenceModule</c>. The plan operator (<c>svc:intelligence-plans</c>) must be a host
    /// platform operator permitted <c>agent_plan.store</c> and <c>artifact.register</c>.
    /// </summary>
    public static IServiceCollection AddKernelPlanArtifactStore(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddIntelligencePlanStore();
        services.TryAddSingleton<IPlanArtifactStore, KernelPlanArtifactStore>();
        return services;
    }
}
