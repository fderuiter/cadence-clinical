using System;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Modules;

using FluentValidation;

namespace Cadence.Modules.Intelligence.Grounding.PlanStore;

/// <summary>
/// Stores the bytes of an agent's plan under the id of the kernel artifact version that will name it (ADR-2633 §4.7,
/// ADR-2632). Refused when the bytes do not hash to <c>ContentHash</c>, so the stored plan is exactly what an approver's
/// attestation covers. Execute verb class: the host stores plans for a run with its plan operator, never an agent. A
/// retry with the same idempotency key replays; another plan under the same version id is refused.
/// </summary>
/// <param name="TenantId">The tenant.</param>
/// <param name="ArtifactVersionId">The kernel artifact version that will name the plan.</param>
/// <param name="StudyId">The study the plan's proposal belongs to.</param>
/// <param name="RunId">The agent run that wrote the plan.</param>
/// <param name="Content">The plan's bytes.</param>
/// <param name="ContentHash">The kernel content hash of <paramref name="Content"/>.</param>
/// <param name="MediaType">The plan's media type.</param>
/// <param name="IdempotencyKey">The command's idempotency key (K-TX-3).</param>
/// <param name="ReasonForChange">Why the plan is stored.</param>
[KernelCapability("agent_plan.store", VerbClass.Execute, Resource = nameof(StudyId))]
[RaisesKernelErrors(typeof(KernelErrors), nameof(KernelErrors.AlreadyExists))]
[RaisesKernelErrors(typeof(AgentPlanErrors), nameof(AgentPlanErrors.Invalid))]
public sealed record StoreAgentPlan(
    TenantId TenantId,
    ArtifactVersionId ArtifactVersionId,
    StudyId StudyId,
    Guid RunId,
    byte[] Content,
    string ContentHash,
    string MediaType,
    string IdempotencyKey,
    string ReasonForChange) : ICommand<AgentPlanState>;

/// <summary>A stored plan.</summary>
/// <param name="ArtifactVersionId">The artifact version id it is stored under.</param>
/// <param name="ContentHash">The hash of its bytes.</param>
/// <param name="SizeBytes">How many bytes it has.</param>
/// <param name="MediaType">Its media type.</param>
/// <param name="StorageRef">The storage reference the kernel artifact version records.</param>
public sealed record AgentPlanState(Guid ArtifactVersionId, string ContentHash, long SizeBytes, string MediaType, string StorageRef);

/// <summary>The plan store's registered errors (K-ERR-1, ADR-2600 §4.5).</summary>
public static class AgentPlanErrors
{
    /// <summary>The bytes do not hash to the given hash, or the plan is empty, too large or of another media type.</summary>
    public static readonly KernelError Invalid =
        new("M.Intelligence.Plan.Invalid", 422, "The plan is not one this deployment stores: its bytes must be an agent plan and hash to the given content hash.");
}

/// <summary>Handles <see cref="StoreAgentPlan"/>: checks the bytes against the hash, then stores them once.</summary>
internal sealed class StoreAgentPlanHandler : ICommandHandler<StoreAgentPlan, AgentPlanState>
{
    public async Task<CommandResult<AgentPlanState>> HandleAsync(StoreAgentPlan command, ICommandContext context, CancellationToken cancellationToken)
    {
        if (Problem(command) is { } problem)
        {
            return AgentPlanErrors.Invalid.WithMessage(problem);
        }

        if (await context.Work.ExistsAsync<AgentPlan>(command.ArtifactVersionId.Value, cancellationToken).ConfigureAwait(false))
        {
            return KernelErrors.AlreadyExists.WithMessage($"A plan is already stored for artifact version {command.ArtifactVersionId.Value:D}.");
        }

        var plan = AgentPlan.Store(
            context.TenantId, command.ArtifactVersionId, command.StudyId, command.RunId, command.Content, command.ContentHash, command.MediaType, context.RecordedAt);
        context.Work.Add(plan);
        return CommandResult<AgentPlanState>.Success(
            new AgentPlanState(plan.Id, plan.ContentHash, plan.SizeBytes, plan.MediaType, AgentPlan.StorageRefFor(command.ArtifactVersionId)));
    }

    /// <summary>Why the plan cannot be stored, or null when it can.</summary>
    internal static string? Problem(StoreAgentPlan command)
    {
        if (!string.Equals(command.MediaType, PlanDocument.MediaType, StringComparison.Ordinal))
        {
            return $"Only {PlanDocument.MediaType} plans are stored here.";
        }

        if (command.Content is not { Length: > 0 and <= AgentPlan.MaxBytes })
        {
            return $"A plan has 1 to {AgentPlan.MaxBytes} bytes.";
        }

        return string.Equals(Cadence.Kernel.Trust.ContentHash.OfBytes(command.Content), command.ContentHash, StringComparison.Ordinal)
            ? null
            : "The plan's bytes do not hash to the given content hash.";
    }
}

/// <summary>The shape of a <see cref="StoreAgentPlan"/>; the handler checks the bytes against the hash.</summary>
internal sealed class StoreAgentPlanValidator : AbstractValidator<StoreAgentPlan>
{
    public StoreAgentPlanValidator()
    {
        RuleFor(c => c.ArtifactVersionId.Value).NotEmpty().WithMessage("Name the artifact version the plan is stored under.");
        RuleFor(c => c.StudyId.Value).NotEmpty().WithMessage("Name the plan's study.");
        RuleFor(c => c.RunId).NotEmpty().WithMessage("Name the agent run that wrote the plan.");
        RuleFor(c => c.Content).NotEmpty().WithMessage("A plan has at least one byte.");
        RuleFor(c => c.ContentHash).Must(Cadence.Kernel.Trust.ContentHash.IsWellFormed)
            .WithMessage("The content hash must be 'sha256:' and 64 lower-case hex characters.");
        RuleFor(c => c.MediaType).NotEmpty().MaximumLength(255);
    }
}
