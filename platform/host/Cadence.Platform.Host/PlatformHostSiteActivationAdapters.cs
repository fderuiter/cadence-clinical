using System;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Kernel;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Execution;
using Cadence.Products.Atlas.Contracts;

namespace Cadence.Platform.Host;

/// <summary>
/// Composition-root implementation of <see cref="ISiteGreenlightVerifier"/> delegating exclusively
/// to <see cref="IAtlasSiteComplianceService"/> without cross-schema SQL joins (<c>K-XS-2</c>).
/// Fails closed when Atlas compliance/greenlight state cannot be verified.
/// </summary>
internal sealed class PlatformHostSiteGreenlightVerifier(
    IAtlasSiteComplianceService atlasCompliance) : ISiteGreenlightVerifier
{
    public async Task<SiteGreenlightVerificationResult> VerifyAsync(
        SiteGreenlightVerificationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.TenantId.IsEmpty || request.StudyId.IsEmpty || request.SiteId.IsEmpty)
        {
            return SiteGreenlightVerificationResult.Denied(
                etmfComplete: false,
                greenlightCertified: false,
                unfulfilledFacets: ["Scope: Valid tenant, study, and site identifiers are required."],
                reason: "Valid tenant, study, and site identifiers are required to verify Atlas greenlight.");
        }

        try
        {
            SiteActivationReadinessResponse readiness = await atlasCompliance
                .VerifyActivationReadinessAsync(
                    new ClinicalTenantId(request.TenantId.Value),
                    request.StudyId.Value.ToString("D"),
                    request.SiteId.Value.ToString("D"),
                    request.StudyCode,
                    request.SiteCode,
                    cancellationToken)
                .ConfigureAwait(false);

            return readiness.IsEligible
                ? SiteGreenlightVerificationResult.Eligible()
                : SiteGreenlightVerificationResult.Denied(
                    readiness.EtmfComplete,
                    readiness.GreenlightCertified,
                    readiness.UnfulfilledFacets,
                    readiness.Reason ?? "Site has not satisfied Atlas eTMF completeness and certified 6-facet greenlight.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return SiteGreenlightVerificationResult.Denied(
                etmfComplete: false,
                greenlightCertified: false,
                unfulfilledFacets: ["GreenlightVerification: Atlas greenlight verification failed closed."],
                reason: "Atlas site greenlight readiness could not be verified.");
        }
    }
}

/// <summary>
/// Composition-root implementation of <see cref="ISiteActivationGate"/> enforcing Core Kernel
/// <c>StudySite.Status == "Active"</c> (via <see cref="IStudyDirectory"/>) with fail-closed fallback
/// to <see cref="IAtlasSiteComplianceService"/> when a study/site is not yet registered in Kernel (<c>K-XS-2</c>).
/// </summary>
internal sealed class PlatformHostSiteActivationGate(
    IStudyDirectory studyDirectory,
    IAtlasSiteComplianceService atlasCompliance) : ISiteActivationGate
{
    private const string ActiveStatus = "Active";
    private const string SiteActivationMilestone = "SITE_ACTIVATION";

    public async Task<SiteActivationStatus> IsSiteActivatedAsync(
        TenantId tenantId,
        string studyKey,
        string siteKey,
        CancellationToken cancellationToken = default)
    {
        if (tenantId.IsEmpty || string.IsNullOrWhiteSpace(studyKey) || string.IsNullOrWhiteSpace(siteKey))
        {
            return SiteActivationStatus.NotActivated(
                "Tenant, study, and site identifiers are required before screening, enrollment, or data capture.");
        }

        string trimmedStudy = studyKey.Trim();
        string trimmedSite = siteKey.Trim();

        try
        {
            StudySiteDirectoryEntry? studySite = await PlatformHostStudySiteLookup
                .TryResolveStudySiteAsync(studyDirectory, tenantId, trimmedStudy, trimmedSite, cancellationToken)
                .ConfigureAwait(false);
            if (studySite is not null)
            {
                return string.Equals(studySite.Status, ActiveStatus, StringComparison.Ordinal)
                    ? SiteActivationStatus.Activated()
                    : SiteActivationStatus.NotActivated(
                        $"Study site '{trimmedSite}' in study '{trimmedStudy}' is not active in Core Kernel (status: '{studySite.Status}'); Atlas 6-facet greenlight and site activation are required.");
            }

            ComplianceStatusResponse status = await atlasCompliance
                .GetComplianceStatusAsync(
                    new ClinicalTenantId(tenantId.Value),
                    trimmedSite,
                    trimmedStudy,
                    SiteActivationMilestone,
                    cancellationToken)
                .ConfigureAwait(false);

            if (status.IsComplete && status.IsActivated)
            {
                return SiteActivationStatus.Activated(status.ActivatedAt);
            }

            string reason = status.IsComplete
                ? $"Site '{trimmedSite}' in study '{trimmedStudy}' has complete eTMF documents but has not been activated in Atlas."
                : $"Site '{trimmedSite}' in study '{trimmedStudy}' is not compliant and activated in Atlas.";
            return SiteActivationStatus.NotActivated(reason, etmfComplete: status.IsComplete);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return SiteActivationStatus.NotActivated(
                $"Site activation status for site '{trimmedSite}' in study '{trimmedStudy}' could not be verified.");
        }
    }
}

/// <summary>
/// Composition-root implementation of <see cref="ISiteActivationPropagator"/> propagating certified Atlas
/// site activation synchronously into Core Kernel <c>StudySite</c> via <see cref="IKernelCommandSender"/> (<c>K-XS-2</c>).
/// </summary>
internal sealed class PlatformHostSiteActivationPropagator(
    IStudyDirectory studyDirectory,
    IKernelCommandSender commandSender,
    ICurrentActor currentActor,
    ServiceActorScope serviceActorScope) : ISiteActivationPropagator
{
    private const string ActiveStatus = "Active";

    public async Task<SiteActivationPropagationResult> PropagateActivationAsync(
        SiteActivationPropagationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.TenantId.IsEmpty || string.IsNullOrWhiteSpace(request.StudyKey) || string.IsNullOrWhiteSpace(request.SiteKey))
        {
            return SiteActivationPropagationResult.Failure(
                "KERNEL_ACTIVATION_INVALID_SCOPE",
                "Tenant, study, and site identifiers are required to propagate site activation.",
                statusCode: 400);
        }

        string trimmedStudy = request.StudyKey.Trim();
        string trimmedSite = request.SiteKey.Trim();

        StudyDirectoryEntry? study = await PlatformHostStudySiteLookup
            .TryResolveStudyAsync(studyDirectory, request.TenantId, trimmedStudy, cancellationToken)
            .ConfigureAwait(false);
        if (study is null)
        {
            return SiteActivationPropagationResult.Success();
        }

        StudySiteDirectoryEntry? studySite = await PlatformHostStudySiteLookup
            .TryResolveStudySiteAsync(studyDirectory, request.TenantId, study, trimmedSite, cancellationToken)
            .ConfigureAwait(false);
        if (studySite is null)
        {
            return SiteActivationPropagationResult.Failure(
                EffectivityErrors.StudySiteUnknown.Code,
                $"Study site '{trimmedSite}' is not linked to study '{trimmedStudy}' in Core Kernel.",
                EffectivityErrors.StudySiteUnknown.HttpStatus);
        }

        if (string.Equals(studySite.Status, ActiveStatus, StringComparison.Ordinal))
        {
            return SiteActivationPropagationResult.Success(alreadyActive: true);
        }

        Actor? previousActor = serviceActorScope.Actor;
        bool actorOverridden = false;
        if (currentActor.Actor is null && !string.IsNullOrWhiteSpace(request.ActorId))
        {
            serviceActorScope.Actor = Actor.Person(request.ActorId.Trim());
            actorOverridden = true;
        }

        try
        {
            CommandResult<StudySiteState> result = await commandSender
                .SendAsync(
                    new ActivateStudySite(
                        request.TenantId,
                        studySite.StudySiteId,
                        request.IdempotencyKey,
                        request.ReasonForChange),
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            if (result.IsSuccess)
            {
                return SiteActivationPropagationResult.Success();
            }

            if (string.Equals(result.Error?.Code, EffectivityErrors.StudySiteAlreadyActive.Code, StringComparison.Ordinal))
            {
                return SiteActivationPropagationResult.Success(alreadyActive: true);
            }

            return SiteActivationPropagationResult.Failure(
                result.Error?.Code ?? "KERNEL_ACTIVATION_REJECTED",
                result.Error?.Message ?? $"Core Kernel rejected activation for study site '{trimmedSite}'.",
                result.Error?.HttpStatus ?? 409);
        }
        finally
        {
            if (actorOverridden)
            {
                serviceActorScope.Actor = previousActor;
            }
        }
    }
}

internal static class PlatformHostStudySiteLookup
{
    public static Task<StudyDirectoryEntry?> TryResolveStudyAsync(
        IStudyDirectory directory,
        TenantId tenantId,
        string studyKey,
        CancellationToken cancellationToken)
    {
        if (Guid.TryParse(studyKey, out Guid studyGuid) && studyGuid != Guid.Empty)
        {
            return directory.FindStudyAsync(tenantId, StudyId.FromGuid(studyGuid), cancellationToken);
        }

        return directory.FindStudyByCodeAsync(tenantId, studyKey, cancellationToken);
    }

    public static async Task<StudySiteDirectoryEntry?> TryResolveStudySiteAsync(
        IStudyDirectory directory,
        TenantId tenantId,
        string studyKey,
        string siteKey,
        CancellationToken cancellationToken)
    {
        StudyDirectoryEntry? study = await TryResolveStudyAsync(directory, tenantId, studyKey, cancellationToken)
            .ConfigureAwait(false);
        return study is null
            ? null
            : await TryResolveStudySiteAsync(directory, tenantId, study, siteKey, cancellationToken).ConfigureAwait(false);
    }

    public static async Task<StudySiteDirectoryEntry?> TryResolveStudySiteAsync(
        IStudyDirectory directory,
        TenantId tenantId,
        StudyDirectoryEntry study,
        string siteKey,
        CancellationToken cancellationToken)
    {
        if (Guid.TryParse(siteKey, out Guid siteGuid) && siteGuid != Guid.Empty)
        {
            StudySiteDirectoryEntry? bySiteId = await directory
                .FindStudySiteBySiteAsync(tenantId, study.StudyId, SiteId.FromGuid(siteGuid), cancellationToken)
                .ConfigureAwait(false);
            if (bySiteId is not null)
            {
                return bySiteId;
            }

            StudySiteDirectoryEntry? byStudySiteId = await directory
                .FindStudySiteAsync(tenantId, StudySiteId.FromGuid(siteGuid), cancellationToken)
                .ConfigureAwait(false);
            if (byStudySiteId is not null && byStudySiteId.StudyId == study.StudyId)
            {
                return byStudySiteId;
            }

            return null;
        }

        SiteDirectoryEntry? site = await directory
            .FindSiteByCodeAsync(tenantId, siteKey, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        return site is null
            ? null
            : await directory.FindStudySiteBySiteAsync(tenantId, study.StudyId, site.SiteId, cancellationToken).ConfigureAwait(false);
    }
}
