using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Application.Commands;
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

        CommercialTier requestedTier = CommercialTier.Complete;
        if (!string.IsNullOrWhiteSpace(input.Tier)
            && !Enum.TryParse(input.Tier.Trim(), ignoreCase: true, out requestedTier))
        {
            return CommercialErrors.TierInvalid;
        }

        string? siteTimeZone = string.IsNullOrWhiteSpace(input.SiteTimeZone) ? null : input.SiteTimeZone.Trim();
        if (TemporalValidator.ValidateOptionalTimeZone(siteTimeZone) is { } zoneError)
        {
            return StudyErrors.TimeZoneInvalid.WithMessage(zoneError);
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
                    reason,
                    siteTimeZone),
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

        if (await EnsureRoleAndGrantAsync(
                tenant,
                ids.Role("TRIAL_DATA_MANAGER"),
                "TRIAL_DATA_MANAGER",
                "Trial data manager",
                TrialDataManagerCapabilities,
                ids.Grant("founder:trial-data-manager"),
                Actor.Person(subject),
                AuthorityScope.Tenant(),
                GrantEpoch,
                withGrantOption: false,
                ids,
                "trial-data-manager",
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
}

/// <summary>Validated inputs to <see cref="TrialOnboardingService"/>.</summary>
public sealed record TrialOnboardingInput(
    string OrganizationName,
    string? Residency = null,
    string? Tier = null,
    string? IdempotencyKey = null,
    string? Reason = null,
    string? SiteTimeZone = null);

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
