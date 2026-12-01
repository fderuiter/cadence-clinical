using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Application.WorkQueues;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Simulation;
using Cadence.Kernel.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Cadence.Kernel.Host.Onboarding;

public sealed partial class TrialOnboardingService
{
    /// <summary>Derives the deterministic kernel tenant code for an OIDC <paramref name="subject"/>.</summary>
    public static string DeriveTenantCode(string subject)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes($"cadence-trial-tenant-code:{subject}"));
        return $"trial-{Convert.ToHexStringLower(hash)[..12]}";
    }

    /// <summary>Derives the deterministic starter sandbox site code for an OIDC <paramref name="subject"/>.</summary>
    public static string DeriveSandboxSiteCode(string subject)
    {
        string tenantCode = DeriveTenantCode(subject);
        return $"SITE-{tenantCode["trial-".Length..][..6].ToUpperInvariant()}";
    }

    internal static string DeriveDefaultSiteCountry(string? residency)
    {
        if (string.IsNullOrWhiteSpace(residency))
        {
            return "US";
        }

        string upper = residency.Trim().ToUpperInvariant();
        if (string.Equals(upper, "EU", StringComparison.Ordinal))
        {
            return "NL";
        }

        return upper.Length == 2 ? upper : "US";
    }

    private static string ClampName(string value) =>
        value.Length <= 200 ? value : value[..200].TrimEnd();

    private async Task<KernelError?> EnsureRoleDefinedAsync(
        TenantId tenant,
        RoleId roleId,
        string roleCode,
        string roleName,
        IReadOnlyList<string> capabilities,
        TrialIds ids,
        string reason,
        CancellationToken cancellationToken)
    {
        var roleResult = await SendAsOperatorAsync(
            new DefineRole(tenant, roleId, roleCode, roleName, capabilities, ids.Key($"role:{roleCode}"), reason),
            cancellationToken).ConfigureAwait(false);
        if (!roleResult.IsSuccess
            && roleResult.Error?.Code != KernelErrors.AlreadyExists.Code
            && roleResult.Error?.Code != AuthorityErrors.RoleCodeTaken.Code
            && roleResult.Error?.Code != KernelErrors.IdempotencyConflict.Code)
        {
            return roleResult.Error!;
        }

        return null;
    }

    private async Task<KernelError?> EnsureRoleAndGrantAsync(
        TenantId tenant,
        RoleId roleId,
        string roleCode,
        string roleName,
        IReadOnlyList<string> capabilities,
        GrantId grantId,
        Actor grantee,
        AuthorityScope scope,
        DateTimeOffset validFrom,
        bool withGrantOption,
        TrialIds ids,
        string keySuffix,
        string reason,
        CancellationToken cancellationToken)
    {
        if (await EnsureRoleDefinedAsync(tenant, roleId, roleCode, roleName, capabilities, ids, reason, cancellationToken).ConfigureAwait(false) is { } roleErr)
        {
            return roleErr;
        }

        var grantResult = await SendAsOperatorAsync(
            new IssueGrant(tenant, grantId, grantee, null, roleId, scope, validFrom, null, withGrantOption, ids.Key($"grant:{keySuffix}"), reason),
            cancellationToken).ConfigureAwait(false);
        if (!grantResult.IsSuccess
            && grantResult.Error?.Code != KernelErrors.AlreadyExists.Code
            && grantResult.Error?.Code != KernelErrors.IdempotencyConflict.Code)
        {
            return grantResult.Error!;
        }

        return null;
    }

    private async Task<KernelError?> EnsureCapabilityGrantAsync(
        TenantId tenant,
        GrantId grantId,
        Actor grantee,
        string capability,
        AuthorityScope scope,
        DateTimeOffset validFrom,
        TrialIds ids,
        string keySuffix,
        string reason,
        CancellationToken cancellationToken)
    {
        var grantResult = await SendAsOperatorAsync(
            new IssueGrant(tenant, grantId, grantee, capability, null, scope, validFrom, null, false, ids.Key($"grant:{keySuffix}"), reason),
            cancellationToken).ConfigureAwait(false);
        if (!grantResult.IsSuccess
            && grantResult.Error?.Code != KernelErrors.AlreadyExists.Code
            && grantResult.Error?.Code != KernelErrors.IdempotencyConflict.Code)
        {
            return grantResult.Error!;
        }

        return null;
    }

    private async Task<KernelError?> EnsureDefaultWorkQueuesAsync(
        TenantId tenant,
        TrialIds ids,
        string reason,
        CancellationToken cancellationToken)
    {
        HashSet<string> existingCodes = [];
        await using (var scope = scopes.CreateAsyncScope())
        {
            if (scope.ServiceProvider.GetService<IWorkQueueDefinitions>() is { } definitions)
            {
                var current = await definitions.CurrentAsync(tenant, cancellationToken).ConfigureAwait(false);
                existingCodes = current.Select(d => d.Code).ToHashSet(StringComparer.Ordinal);
            }
        }

        foreach (var (code, title, capability, verbClass, source) in DevelopmentDemoData.DefaultWorkQueues)
        {
            if (existingCodes.Contains(code))
            {
                continue;
            }

            if (await EnsureRecordAsync(
                    new DefineWorkQueue(
                        tenant,
                        ids.WorkQueueDefinition(code),
                        code,
                        title,
                        capability,
                        verbClass,
                        source,
                        ids.Key($"work-queue:{code}"),
                        reason),
                    cancellationToken).ConfigureAwait(false) is { } err)
            {
                return err;
            }
        }

        return null;
    }

    private async Task<KernelError?> EnsureRecordAsync<TResult>(ICommand<TResult> command, CancellationToken cancellationToken)
    {
        var result = await SendAsOperatorAsync(command, cancellationToken).ConfigureAwait(false);
        if (result.IsSuccess
            || result.Error?.Code == KernelErrors.AlreadyExists.Code
            || result.Error?.Code == KernelErrors.IdempotencyConflict.Code)
        {
            return null;
        }

        return result.Error!;
    }

    private async Task<KernelError?> EnsureSiteRecordAsync(RegisterSite command, CancellationToken cancellationToken)
    {
        var result = await SendAsOperatorAsync(command, cancellationToken).ConfigureAwait(false);
        if (result.IsSuccess
            || result.Error?.Code == KernelErrors.AlreadyExists.Code
            || result.Error?.Code == StudyErrors.SiteCodeTaken.Code
            || result.Error?.Code == KernelErrors.IdempotencyConflict.Code)
        {
            return null;
        }

        return result.Error!;
    }

    private async Task<CommandResult<TResult>> SendAsOperatorAsync<TResult>(ICommand<TResult> command, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        services.GetRequiredService<ServiceActorScope>().Actor = KernelAuthorityOptions.TrialOnboardingOperator;
        return await services.GetRequiredService<IKernelCommandSender>().SendAsync(command, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    [LoggerMessage(EventId = 2595, Level = LogLevel.Information, Message = "Trial workspace {TenantCode} ({TenantId}) ready (NewlyProvisioned={NewlyProvisioned}, Tier={Tier})")]
    private static partial void LogTrialProvisioned(ILogger logger, string tenantCode, TenantId tenantId, bool newlyProvisioned, CommercialTier tier);

    [GeneratedRegex("^[A-Z]{2,8}$", RegexOptions.CultureInvariant)]
    private static partial Regex ResidencyPattern();

    private sealed class TrialIds(string subject)
    {
        public string TenantCode { get; } = DeriveTenantCode(subject);

        public string OrganizationCode => $"ORG-{TenantCode["trial-".Length..].ToUpperInvariant()}";

        public string SandboxInstitutionCode => $"INST-{TenantCode["trial-".Length..].ToUpperInvariant()}";

        public string SandboxSiteCode { get; } = DeriveSandboxSiteCode(subject);

        public TenantId Tenant => TenantId.FromGuid(Derive("tenant", "primary"));

        public OrganizationId Organization => OrganizationId.FromGuid(Derive("organization", "sponsor"));

        public OrganizationId SandboxInstitution => OrganizationId.FromGuid(Derive("organization", "sandbox-site-institution"));

        public SiteId SandboxSite => SiteId.FromGuid(Derive("site", "sandbox-default"));

        public PersonId Person => PersonId.FromGuid(Derive("person", "founder"));

        public TenantMembershipId Membership => TenantMembershipId.FromGuid(Derive("membership", "founder"));

        public SubscriptionId Subscription => SubscriptionId.FromGuid(Derive("subscription", "trial"));

        public RoleId Role(string code) => RoleId.FromGuid(Derive("role", code));

        public GrantId Grant(string name) => GrantId.FromGuid(Derive("grant", name));

        public ArtifactId Artifact(string name) => ArtifactId.FromGuid(Derive("artifact", name));

        public ArtifactVersionId ArtifactVersion(string name) => ArtifactVersionId.FromGuid(Derive("artifact-version", name));

        public QualificationId Qualification(string name) => QualificationId.FromGuid(Derive("qualification", name));

        public QualificationRequirementId QualificationRequirement(string name) =>
            QualificationRequirementId.FromGuid(Derive("qualification-requirement", name));

        public WorkQueueDefinitionId WorkQueueDefinition(string code) =>
            WorkQueueDefinitionId.FromGuid(Derive("work-queue-definition", code));

        public string Key(string step) => $"trial-onboarding:{TenantCode}:{step}";

        private Guid Derive(string kind, string name)
        {
            Span<byte> hash = stackalloc byte[32];
            SHA256.HashData(Encoding.UTF8.GetBytes($"cadence-trial-onboarding:{subject}:{kind}:{name}"), hash);
            var bytes = hash[..16];
            bytes[6] = (byte)((bytes[6] & 0x0F) | 0x80);
            bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
            return new Guid(bytes, bigEndian: true);
        }
    }
}
