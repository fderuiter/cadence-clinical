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

/// <summary>
/// Self-service trial workspace bootstrap for newly registered OIDC users lacking an active <c>tenant_id</c> claim.
/// Dispatches single-aggregate commands through <see cref="IKernelCommandSender"/> as
/// <see cref="KernelAuthorityOptions.TrialOnboardingOperator"/> so every record (<c>Tenant</c>, sponsor
/// <c>Organization</c>, sandbox <c>SiteInstitution</c>, default sandbox <c>Site</c>, pseudonymous <c>Person</c>,
/// <c>TenantMembership</c>, <c>Role</c>, <c>Grant</c>, <c>Subscription</c>, and <c>ProductEntitlement</c>) commits
/// with full kernel audit and outbox guarantees, then writes <c>tenant_id</c>, explicit sandbox <c>site_id</c>,
/// explicit <c>study_ids</c>, and initial roles back to Keycloak. Strictly idempotent per OIDC <c>sub</c>.
/// </summary>
public sealed partial class TrialOnboardingService(
    ITenantDirectory directory,
    IStudyDirectory studyDirectory,
    ISubjectTenantBindingProbe bindingProbe,
    ITenantEntitlementReader entitlementReader,
    IServiceScopeFactory scopes,
    IKeycloakOnboardingClient keycloak,
    IClock clock,
    ILogger<TrialOnboardingService> logger)
{
    /// <summary>Initial realm roles written back to Keycloak for the workspace founder.</summary>
    public static readonly IReadOnlyList<string> InitialKeycloakRoles =
    [
        "Sponsor Admin",
        "Sponsor Designer",
        "Site Investigator",
    ];

    /// <summary>Fixed valid-from anchor for initial trial grants so command payloads remain identical across retries.</summary>
    internal static readonly DateTimeOffset GrantEpoch = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>Canonical qualification code gating protocol capture capabilities across clinical workspaces.</summary>
    public const string CaptureQualificationCode = "protocol_training";

    /// <summary>All 6 capture capabilities gated by <see cref="DefineQualificationRequirement"/> under K-AUTH-6.</summary>
    internal static readonly string[] CaptureGatedCapabilities =
    [
        "participant.screen",
        "observation.record",
        "observation.correct",
        "collection.open",
        "collection.record",
        "collection.sign",
    ];

    private const int TrialDurationDays = 30;
    private const string DefaultReason = "Bootstrap self-service pre-release trial workspace for authenticated OIDC caller";
    private const string FounderTrainingPayload = "cadence-trial-founder-baseline-gcp-protocol-training-v1";

    private static readonly string[] OnboardingOperatorCapabilities =
    [
        "organization.register",
        "site.register",
        "person.register",
        "tenant.enroll_member",
        "subscription.provision",
        "work_queue.define",
        "artifact.register",
        "qualification.record",
        "qualification_requirement.define",
    ];

    private static readonly string[] SponsorAdminCapabilities =
    [
        "organization.register",
        "person.register",
        "tenant.enroll_member",
        "role.define",
        "grant.issue",
        "grant.delegate",
        "grant.revoke",
        "qualification.record",
        "qualification.revoke",
        "qualification_requirement.define",
        "qualification_requirement.retire",
        "study.register",
        "site.register",
        "study_site.link",
        "study_site.activate",
        "participant.register",
        "participant.screen",
        "enrollment.change_status",
        "participant.withdraw",
        "observation.record",
        "observation.correct",
        "observation.verify",
        "observation.review",
        "observation.query",
        "observation.query.answer",
        "assertion.retract",
        "lock.release",
        "collection.open",
        "collection.record",
        "collection.record_unasked",
        "collection.sign",
        "attestation.sign",
        "code_system.register",
        "code_system.import_version",
        "concept.define",
        "concept.revise",
        "artifact.register",
        "artifact.add_version",
        "effectivity.declare",
        "effectivity.change_status",
        "subscription.switch_tier",
        "execution.query.raise",
        "execution.query.answer",
        "execution.query.manage",
        "library_item.draft",
        "library_item.approve",
        "library_item.deprecate",
        "standard.register",
        "standard.approve",
        "study.declare_standards",
        "validation_run.record",
        "validation_finding.investigate",
        "validation_finding.classify",
        "validation_finding.accept",
        "validation_finding.explain",
        "validation_finding.reopen",
        "work_queue.define",
        "proposal.approve",
        "proposal.reject",
        "simulation.run",
        "study.export",
        "enrollment.export",
        "simulation.save_report",
    ];

    private static readonly string[] SponsorDesignerCapabilities =
    [
        "study.register",
        "protocol.draft",
        "protocol.revise_draft",
        "protocol.submit_for_review",
        "protocol.return_to_draft",
        "protocol.approve",
        "protocol.withdraw",
        "protocol.amend",
        "simulation.run",
        "artifact.register",
        "artifact.add_version",
        "effectivity.declare",
        "effectivity.change_status",
        "code_system.register",
        "code_system.import_version",
        "concept.define",
        "concept.revise",
        "library_item.draft",
        "library_item.approve",
        "standard.register",
        "standard.approve",
        "study.declare_standards",
        "validation_run.record",
        "attestation.sign",
        "simulation.save_report",
        "qualification.record",
        "qualification.revoke",
        "qualification_requirement.define",
        "qualification_requirement.retire",
    ];

    private static readonly string[] SiteInvestigatorCapabilities =
    [
        "participant.register",
        "participant.screen",
        "enrollment.change_status",
        "participant.withdraw",
        "observation.record",
        "observation.correct",
        "collection.open",
        "collection.record",
        "collection.sign",
        "attestation.sign",
        "execution.query.answer",
        "enrollment.export",
        "grant.delegate",
        "grant.revoke",
        "qualification.record",
        "qualification.revoke",
        "artifact.register",
        "artifact.add_version",
    ];

    private static readonly string[] SiteCoordinatorCapabilities =
    [
        "participant.register",
        "participant.screen",
        "enrollment.change_status",
        "observation.record",
        "observation.correct",
        "collection.open",
        "collection.record",
        "execution.query.answer",
        "enrollment.export",
    ];

    private static readonly string[] TrialDataManagerCapabilities =
    [
        "study.declare_standards", "validation_run.record",
        "validation_finding.investigate", "validation_finding.classify", "validation_finding.accept", "validation_finding.reopen",
        "lock.apply", "attestation.sign",
        "observation.verify", "observation.review", "assertion.retract", "collection.record_unasked",
        "execution.query.raise", "execution.query.manage",
        "artifact.register", "artifact.add_version", "effectivity.declare", "effectivity.change_status",
        "site.register", "study_site.link", "study_site.activate",
        "proposal.approve", "proposal.reject",
        "simulation.run",
        "study.export", "enrollment.export",
    ];

    private static readonly (string Consumer, string RoleCode, string Name, string[] Capabilities)[] ModuleServiceAccounts =
    [
        ("execution-forms", "TRIAL_EXECUTION_FORMS", "Execution forms consumer", ["execution.form.open", "participant.register"]),
        ("execution-queries", "TRIAL_EXECUTION_QUERIES", "Execution queries consumer", ["observation.query", "observation.query.answer", "assertion.retract"]),
        ("execution-edit-checks", "TRIAL_EXECUTION_EDIT_CHECKS", "Execution edit checks consumer", ["validation_run.record", "collection.record_unasked", "execution.query.raise", "execution.query.manage"]),
        ("execution-query-sla", "TRIAL_EXECUTION_QUERY_SLA", "Execution query SLA scheduler", ["execution.query.manage"]),
        ("execution-sdv-alerts", "TRIAL_EXECUTION_SDV_ALERTS", "Execution SDV alerts consumer", ["execution.query.manage"]),
    ];

    public async Task<CommandResult<TrialOnboardingOutcome>> BootstrapAsync(
        Actor? caller,
        TrialOnboardingInput input,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (caller is not { Kind: ActorKind.Person, Id.Length: > 0 })
        {
            return CommercialErrors.OnboardingCallerInvalid;
        }

        string organizationName = (input.OrganizationName ?? string.Empty).Trim();
        if (organizationName.Length is 0 or > 200)
        {
            return IdentityErrors.NameRequired;
        }

        string? residency = string.IsNullOrWhiteSpace(input.Residency)
            ? null
            : input.Residency.Trim().ToUpperInvariant();
        if (residency is not null && !ResidencyPattern().IsMatch(residency))
        {
            return IdentityErrors.ResidencyInvalid;
        }

        CommercialTier requestedTier = CommercialTier.Individual;
        if (!string.IsNullOrWhiteSpace(input.Tier)
            && !Enum.TryParse(input.Tier.Trim(), ignoreCase: true, out requestedTier))
        {
            return CommercialErrors.TierInvalid;
        }

        string subject = caller.Id;
        var ids = new TrialIds(subject);
        string tenantCode = ids.TenantCode;
        string reason = string.IsNullOrWhiteSpace(input.Reason) ? DefaultReason : input.Reason.Trim();

        if (await bindingProbe.HasForeignBindingAsync(subject, ids.Person, ids.Tenant, cancellationToken).ConfigureAwait(false))
        {
            return CommercialErrors.OnboardingCallerInvalid;
        }

        var existingTenant = await directory.FindActiveByCodeAsync(tenantCode, cancellationToken).ConfigureAwait(false);
        bool newlyProvisioned = existingTenant is null;
        TenantId tenant;
        if (existingTenant is { } resolvedTenant)
        {
            tenant = resolvedTenant;
        }
        else
        {
            var provisioned = await SendAsOperatorAsync(
                new ProvisionTenant(ids.Tenant, tenantCode, organizationName, ids.Key("tenant"), reason, residency),
                cancellationToken).ConfigureAwait(false);
            if (!provisioned.IsSuccess)
            {
                if (provisioned.Error?.Code == KernelErrors.AlreadyExists.Code
                    && await directory.FindActiveByCodeAsync(tenantCode, cancellationToken).ConfigureAwait(false) is { } raced)
                {
                    tenant = raced;
                    newlyProvisioned = false;
                }
                else
                {
                    return provisioned.Error!;
                }
            }
            else
            {
                tenant = provisioned.Value;
            }
        }

        if (await EnsureRoleAndGrantAsync(
                tenant,
                ids.Role("TRIAL_ONBOARDING"),
                "TRIAL_ONBOARDING",
                "Trial onboarding operator",
                OnboardingOperatorCapabilities,
                ids.Grant("operator"),
                KernelAuthorityOptions.TrialOnboardingOperator,
                AuthorityScope.Tenant(),
                GrantEpoch,
                withGrantOption: false,
                ids,
                "operator",
                reason,
                cancellationToken).ConfigureAwait(false) is { } operatorErr)
        {
            return operatorErr;
        }

        OrganizationId organizationId = ids.Organization;
        if (await EnsureRecordAsync(
                new RegisterOrganization(
                    tenant,
                    organizationId,
                    ids.OrganizationCode,
                    organizationName,
                    OrganizationKind.Sponsor,
                    ids.Key($"organization:{organizationName}"),
                    reason),
                cancellationToken).ConfigureAwait(false) is { } orgErr)
        {
            return orgErr;
        }

        OrganizationId sandboxInstitutionId = ids.SandboxInstitution;
        string sandboxInstitutionName = ClampName($"{organizationName} Clinical Site");
        if (await EnsureRecordAsync(
                new RegisterOrganization(
                    tenant,
                    sandboxInstitutionId,
                    ids.SandboxInstitutionCode,
                    sandboxInstitutionName,
                    OrganizationKind.SiteInstitution,
                    ids.Key($"sandbox-institution:{sandboxInstitutionName}"),
                    reason),
                cancellationToken).ConfigureAwait(false) is { } instErr)
        {
            return instErr;
        }

        SiteId sandboxSiteId = ids.SandboxSite;
        string sandboxSiteName = ClampName($"{organizationName} Sandbox Site");
        string sandboxSiteCountry = DeriveDefaultSiteCountry(residency);
        if (await EnsureSiteRecordAsync(
                new RegisterSite(
                    tenant,
                    sandboxSiteId,
                    sandboxInstitutionId,
                    ids.SandboxSiteCode,
                    sandboxSiteName,
                    sandboxSiteCountry,
                    ids.Key($"sandbox-site:{ids.SandboxSiteCode}"),
                    reason),
                cancellationToken).ConfigureAwait(false) is { } siteErr)
        {
            return siteErr;
        }

        if (await EnsureRecordAsync(
                new RegisterPerson(tenant, ids.Person, ids.Key("person"), reason),
                cancellationToken).ConfigureAwait(false) is { } personErr)
        {
            return personErr;
        }

        if (await EnsureRecordAsync(
                new RegisterTenantMembership(tenant, ids.Membership, ids.Person, ids.Key("membership"), reason),
                cancellationToken).ConfigureAwait(false) is { } membershipErr)
        {
            return membershipErr;
        }

        if (await EnsureRoleAndGrantAsync(
                tenant,
                ids.Role("SPONSOR_ADMIN"),
                "SPONSOR_ADMIN",
                "Sponsor administrator",
                SponsorAdminCapabilities,
                ids.Grant("founder:sponsor-admin"),
                Actor.Person(subject),
                AuthorityScope.Tenant(),
                GrantEpoch,
                withGrantOption: true,
                ids,
                "sponsor-admin",
                reason,
                cancellationToken).ConfigureAwait(false) is { } adminErr)
        {
            return adminErr;
        }

        if (await EnsureRoleAndGrantAsync(
                tenant,
                ids.Role("SPONSOR_DESIGNER"),
                "SPONSOR_DESIGNER",
                "Sponsor study designer",
                SponsorDesignerCapabilities,
                ids.Grant("founder:sponsor-designer"),
                Actor.Person(subject),
                AuthorityScope.Tenant(),
                GrantEpoch,
                withGrantOption: false,
                ids,
                "sponsor-designer",
                reason,
                cancellationToken).ConfigureAwait(false) is { } designerErr)
        {
            return designerErr;
        }

        if (await EnsureCapabilityGrantAsync(
                tenant,
                ids.Grant("founder:simulation-run"),
                Actor.Person(subject),
                SimulationCapabilities.Run.Token,
                AuthorityScope.Tenant(),
                GrantEpoch,
                ids,
                "simulation-run",
                reason,
                cancellationToken).ConfigureAwait(false) is { } simGrantErr)
        {
            return simGrantErr;
        }

        if (await EnsureRoleAndGrantAsync(
                tenant,
                ids.Role("SITE_INVESTIGATOR"),
                "SITE_INVESTIGATOR",
                "Site investigator and coordinator",
                SiteInvestigatorCapabilities,
                ids.Grant("founder:site-investigator"),
                Actor.Person(subject),
                AuthorityScope.Tenant(),
                GrantEpoch,
                withGrantOption: true,
                ids,
                "site-investigator",
                reason,
                cancellationToken).ConfigureAwait(false) is { } investigatorErr)
        {
            return investigatorErr;
        }

        if (await EnsureRoleDefinedAsync(
                tenant,
                ids.Role("SITE_COORDINATOR"),
                "SITE_COORDINATOR",
                "Site clinical research coordinator",
                SiteCoordinatorCapabilities,
                ids,
                reason,
                cancellationToken).ConfigureAwait(false) is { } crcRoleErr)
        {
            return crcRoleErr;
        }

        if (await EnsureRoleDefinedAsync(
                tenant,
                ids.Role("TRIAL_DATA_MANAGER"),
                "TRIAL_DATA_MANAGER",
                "Trial data manager",
                TrialDataManagerCapabilities,
                ids,
                reason,
                cancellationToken).ConfigureAwait(false) is { } dmRoleErr)
        {
            return dmRoleErr;
        }

        foreach (string gatedCapability in CaptureGatedCapabilities)
        {
            if (await EnsureRecordAsync(
                    new DefineQualificationRequirement(
                        tenant,
                        ids.QualificationRequirement($"capture:{gatedCapability}"),
                        gatedCapability,
                        CaptureQualificationCode,
                        null,
                        AuthorityScope.Tenant(),
                        GrantEpoch,
                        null,
                        ids.Key($"qual-req:{gatedCapability}"),
                        reason),
                    cancellationToken).ConfigureAwait(false) is { } reqErr)
            {
                return reqErr;
            }
        }

        byte[] founderTrainingBytes = Encoding.UTF8.GetBytes(FounderTrainingPayload);
        ArtifactVersionId founderTrainingVersionId = ids.ArtifactVersion("founder:training:v1");
        if (await EnsureRecordAsync(
                new RegisterArtifact(
                    tenant,
                    ids.Artifact("founder:training"),
                    founderTrainingVersionId,
                    ArtifactKind.TrainingRecord,
                    null,
                    "Principal Investigator Baseline GCP and Capture Qualification Record",
                    new ArtifactContent(
                        ContentHash.OfBytes(founderTrainingBytes),
                        founderTrainingBytes.Length,
                        "application/pdf",
                        $"blob://trial/{tenantCode}/founder-gcp-training-v1.pdf"),
                    ids.Key("artifact:founder:training:v1"),
                    reason),
                cancellationToken).ConfigureAwait(false) is { } trainingArtifactErr)
        {
            return trainingArtifactErr;
        }

        if (await EnsureRecordAsync(
                new RecordQualification(
                    tenant,
                    ids.Qualification("founder:protocol-training"),
                    Actor.Person(subject),
                    QualificationKind.Training,
                    CaptureQualificationCode,
                    null,
                    founderTrainingVersionId,
                    GrantEpoch,
                    null,
                    ids.Key("qualification:founder:protocol-training"),
                    reason),
                cancellationToken).ConfigureAwait(false) is { } founderQualErr)
        {
            return founderQualErr;
        }

        foreach (var (consumer, roleCode, roleName, capabilities) in ModuleServiceAccounts)
        {
            if (await EnsureRoleAndGrantAsync(
                    tenant,
                    ids.Role(roleCode),
                    roleCode,
                    roleName,
                    capabilities,
                    ids.Grant($"svc:{consumer}"),
                    Actor.ServiceAccount(consumer),
                    AuthorityScope.Tenant(),
                    GrantEpoch,
                    withGrantOption: false,
                    ids,
                    $"svc:{consumer}",
                    reason,
                    cancellationToken).ConfigureAwait(false) is { } svcErr)
            {
                return svcErr;
            }
        }

        if (await EnsureCapabilityGrantAsync(
                tenant,
                ids.Grant("agent:mcp"),
                Actor.AutomationAgent("mcp"),
                SimulationCapabilities.Run.Token,
                AuthorityScope.Tenant(),
                GrantEpoch,
                ids,
                "agent:mcp",
                reason,
                cancellationToken).ConfigureAwait(false) is { } mcpErr)
        {
            return mcpErr;
        }

        var currentEntitlements = await entitlementReader.GetEntitlementsAsync(tenant, clock.UtcNow, cancellationToken).ConfigureAwait(false);
        SubscriptionId subscriptionId = currentEntitlements.SubscriptionId ?? ids.Subscription;
        if (currentEntitlements.SubscriptionId is null)
        {
            var trialEndsAt = KernelTimestamps.ToStoredPrecision(clock.UtcNow).AddDays(TrialDurationDays);
            var subResult = await SendAsOperatorAsync(
                new ProvisionSubscription(
                    tenant,
                    subscriptionId,
                    requestedTier,
                    SubscriptionStatus.Trialing,
                    trialEndsAt,
                    ids.Key($"subscription:{requestedTier}:{trialEndsAt.UtcTicks}"),
                    reason),
                cancellationToken).ConfigureAwait(false);
            if (!subResult.IsSuccess
                && subResult.Error?.Code != CommercialErrors.SubscriptionAlreadyProvisioned.Code
                && subResult.Error?.Code != KernelErrors.IdempotencyConflict.Code)
            {
                return subResult.Error!;
            }
        }

        var finalSnapshot = await entitlementReader.GetEntitlementsAsync(tenant, clock.UtcNow, cancellationToken).ConfigureAwait(false);
        if (!finalSnapshot.IsReadOnly
            && await EnsureDefaultWorkQueuesAsync(tenant, ids, reason, cancellationToken).ConfigureAwait(false) is { } wqErr)
        {
            return wqErr;
        }

        var existingStudies = await studyDirectory.ListStudiesAsync(tenant, cancellationToken).ConfigureAwait(false);
        var explicitStudyCodes = existingStudies
            .Select(s => s.StudyCode)
            .Where(code => !string.IsNullOrWhiteSpace(code))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var persistedSandboxSite = await studyDirectory.FindSiteAsync(tenant, sandboxSiteId, cancellationToken).ConfigureAwait(false);
        string resolvedSandboxSiteCode = persistedSandboxSite?.SiteCode ?? ids.SandboxSiteCode;
        string resolvedSandboxSiteName = persistedSandboxSite?.Name ?? sandboxSiteName;
        string resolvedSandboxSiteCountry = persistedSandboxSite?.Country ?? sandboxSiteCountry;

        try
        {
            await keycloak.AssignTrialWorkspaceAsync(
                subject,
                tenantCode,
                InitialKeycloakRoles,
                [resolvedSandboxSiteCode],
                explicitStudyCodes,
                cancellationToken).ConfigureAwait(false);
        }
        catch (KeycloakOnboardingException)
        {
            return CommercialErrors.IdentityProviderSyncFailed;
        }

        LogTrialProvisioned(logger, tenantCode, tenant, newlyProvisioned, finalSnapshot.Tier);

        return CommandResult<TrialOnboardingOutcome>.Success(
            new TrialOnboardingOutcome(
                newlyProvisioned,
                tenant,
                tenantCode,
                organizationId,
                sandboxInstitutionId,
                ids.SandboxInstitutionCode,
                sandboxSiteId,
                resolvedSandboxSiteCode,
                resolvedSandboxSiteName,
                resolvedSandboxSiteCountry,
                ids.Person,
                ids.Membership,
                ids.Role("SPONSOR_ADMIN"),
                ids.Grant("founder:sponsor-admin"),
                InitialKeycloakRoles,
                finalSnapshot));
    }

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

/// <summary>Validated inputs to <see cref="TrialOnboardingService"/>.</summary>
public sealed record TrialOnboardingInput(
    string OrganizationName,
    string? Residency = null,
    string? Tier = null,
    string? IdempotencyKey = null,
    string? Reason = null);

/// <summary>Result of provisioning or replaying a self-service trial workspace.</summary>
public sealed record TrialOnboardingOutcome(
    bool NewlyProvisioned,
    TenantId TenantId,
    string TenantCode,
    OrganizationId OrganizationId,
    OrganizationId SandboxInstitutionId,
    string SandboxInstitutionCode,
    SiteId SandboxSiteId,
    string SandboxSiteCode,
    string SandboxSiteName,
    string SandboxSiteCountry,
    PersonId PersonId,
    TenantMembershipId MembershipId,
    RoleId AdminRoleId,
    GrantId AdminGrantId,
    IReadOnlyList<string> AssignedRoles,
    TenantEntitlementSnapshot Entitlements);
