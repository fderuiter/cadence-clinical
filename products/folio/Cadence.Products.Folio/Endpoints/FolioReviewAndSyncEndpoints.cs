using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Execution;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Products.Folio.Contracts;
using Cadence.Products.Folio.ESource;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Cadence.Products.Folio.Endpoints;

public static partial class FolioEndpoints
{
    /// <summary>The semantic action bound to step-up <c>X-Sig-Token</c> headers on eSource attestation writes.</summary>
    public const string ESourceAttestSignatureAction = "folio.esource.attest";

    private static void MapReviewAndSyncEndpoints(RouteGroupBuilder group)
    {
        group.MapPost("/esource", AttestESourceAsync)
            .WithName("FolioAttestESource")
            .RequireGxPCapability("folio.esource.attest")
            .RequireGxPProductSignature(ESourceAttestSignatureAction, static http => http.Request.Path.Value ?? "/api/v1/folio/esource")
            .Produces<FolioESourceSummary>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status423Locked);

        group.MapGet("/esource", ListESourceAsync)
            .WithName("FolioListESource")
            .RequireGxPCapability("folio.esource.read")
            .Produces<IReadOnlyList<FolioESourceSummary>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapPost("/subjects/screen", ScreenSubjectAsync)
            .WithName("FolioScreenSubject")
            .RequireGxPCapability("folio.subjects.write")
            .Produces<GxPEnrollmentRecord>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status423Locked);

        group.MapPost("/subjects/status", TransitionSubjectStatusAsync)
            .WithName("FolioTransitionSubjectStatus")
            .RequireGxPCapability("folio.subjects.write")
            .RequireGxPRecordScope(new GxPEnrollmentRecordScopeFilter("folio.subjects.write", readIdFromRoute: false))
            .Produces<GxPEnrollmentRecord>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status423Locked);

        group.MapGet("/subjects", ListEnrollmentsAsync)
            .WithName("FolioListEnrollments")
            .RequireGxPCapability("folio.subjects.read")
            .Produces<IReadOnlyList<GxPEnrollmentRecord>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);
    }

    private static async Task<IResult> AttestESourceAsync(
        [FromBody] FolioESourceAttestationRequest request,
        [FromServices] IFolioESourceService eSourceService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (request.TenantKey != caller.TenantId)
        {
            return TenantMismatchProblem();
        }

        if (!scopeGuard.CanAccessStudy(caller, request.StudyKey.ToString()))
        {
            return ForbiddenProblem("FOLIO.STUDY_SCOPE_DENIED", $"Caller is not authorized for study '{request.StudyKey}'.");
        }

        string verifiedSigner = GxPProductSignatures.ResolveVerifiedSignerDisplayName(httpContext, caller);
        FolioESourceAttestationRequest attestedRequest = request with { SignerDisplayName = verifiedSigner };

        try
        {
            return TypedResults.Ok(await eSourceService.AttestSourceAsync(caller, attestedRequest, cancellationToken).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is FolioClinicalScopeLockedException or GxPClinicalScopeLockedException)
        {
            return LockedProblem(GxPClinicalScopeLockedException.LockActiveCode, ex.Message);
        }
        catch (FolioFormNotFoundException ex)
        {
            return NotFoundProblem("FOLIO.FORM_NOT_FOUND", ex.Message);
        }
        catch (FolioScopeMismatchException ex)
        {
            return ConflictProblem("FOLIO.SCOPE_MISMATCH", ex.Message);
        }
        catch (FolioESourceDuplicateException ex)
        {
            return ConflictProblem("FOLIO.ESOURCE_DUPLICATE", ex.Message);
        }
        catch (UnauthorizedAccessException ex)
        {
            return ForbiddenProblem("FOLIO.STUDY_SCOPE_DENIED", ex.Message);
        }
        catch (ArgumentException ex)
        {
            return BadRequestProblem("FOLIO.INVALID_ESOURCE_REQUEST", ex.Message);
        }
    }

    private static async Task<IResult> ListESourceAsync(
        [FromQuery] Guid studyKey,
        [FromServices] IFolioESourceService eSourceService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        var study = new ClinicalStudyId(studyKey);
        if (!study.IsEmpty && !scopeGuard.CanAccessStudy(caller, study.ToString()))
        {
            return ForbiddenProblem("FOLIO.STUDY_SCOPE_DENIED", $"Caller is not authorized for study '{study}'.");
        }

        return TypedResults.Ok(await eSourceService.ListAttestationsAsync(caller.TenantId, study, cancellationToken).ConfigureAwait(false));
    }

    private static async Task<IResult> ScreenSubjectAsync(
        [FromBody] FolioScreenSubjectRequest request,
        [FromServices] IFolioEnrollmentSyncService syncService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (request.TenantKey != caller.TenantId)
        {
            return TenantMismatchProblem();
        }

        try
        {
            return TypedResults.Ok(await syncService.ScreenSubjectAsync(caller, request, cancellationToken).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is FolioClinicalScopeLockedException or GxPClinicalScopeLockedException)
        {
            return LockedProblem(GxPClinicalScopeLockedException.LockActiveCode, ex.Message);
        }
        catch (UnauthorizedAccessException ex)
        {
            return ForbiddenProblem("FOLIO.ENROLLMENT_FORBIDDEN", ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            return ConflictProblem("FOLIO.ENROLLMENT_CONFLICT", ex.Message);
        }
        catch (ArgumentException ex)
        {
            return BadRequestProblem("FOLIO.INVALID_ENROLLMENT_REQUEST", ex.Message);
        }
    }

    private static async Task<IResult> TransitionSubjectStatusAsync(
        [FromBody] FolioTransitionSubjectStatusRequest request,
        [FromServices] IFolioEnrollmentSyncService syncService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (request.TenantKey != caller.TenantId)
        {
            return TenantMismatchProblem();
        }

        try
        {
            return TypedResults.Ok(await syncService.TransitionSubjectStatusAsync(caller, request, cancellationToken).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is FolioClinicalScopeLockedException or GxPClinicalScopeLockedException)
        {
            return LockedProblem(GxPClinicalScopeLockedException.LockActiveCode, ex.Message);
        }
        catch (UnauthorizedAccessException ex)
        {
            return ForbiddenProblem("FOLIO.ENROLLMENT_FORBIDDEN", ex.Message);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFoundProblem("FOLIO.ENROLLMENT_NOT_FOUND", ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            return ConflictProblem("FOLIO.ENROLLMENT_TRANSITION_INVALID", ex.Message);
        }
        catch (ArgumentException ex)
        {
            return BadRequestProblem("FOLIO.INVALID_ENROLLMENT_REQUEST", ex.Message);
        }
    }

    private static async Task<IResult> ListEnrollmentsAsync(
        [FromQuery] Guid studyKey,
        [FromServices] IFolioEnrollmentSyncService syncService,
        [FromServices] IGxPScopeGuard scopeGuard,
        [FromServices] IGxPAuthorityEvaluator authorityEvaluator,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        IReadOnlyList<GxPEnrollmentRecord> enrollments = await syncService
            .ListEnrollmentsAsync(caller.TenantId, new ClinicalStudyId(studyKey), cancellationToken)
            .ConfigureAwait(false);

        bool enforceClaimSites = caller.AssignedSites.Count > 0 && !caller.AssignedSites.Contains("*");
        var siteAuthCache = new Dictionary<(ClinicalStudyId StudyId, ClinicalSiteId SiteId), bool>();
        var filtered = new List<GxPEnrollmentRecord>(enrollments.Count);

        foreach (GxPEnrollmentRecord record in enrollments)
        {
            if (enforceClaimSites && !scopeGuard.CanAccessSite(caller, record.SiteId.ToString()))
            {
                continue;
            }

            (ClinicalStudyId StudyId, ClinicalSiteId SiteId) cacheKey = (record.StudyId, record.SiteId);
            if (!siteAuthCache.TryGetValue(cacheKey, out bool authorized))
            {
                IReadOnlyList<GxPScopeReference> scopes =
                [
                    new GxPScopeReference(GxPScopeKind.Study, record.StudyId.Value.ToString("D")),
                    new GxPScopeReference(GxPScopeKind.Site, record.SiteId.Value.ToString("D")),
                ];
                authorized = await authorityEvaluator
                    .IsAuthorizedForAllAsync(caller, "folio.subjects.read", scopes, cancellationToken)
                    .ConfigureAwait(false);
                siteAuthCache[cacheKey] = authorized;
            }

            if (authorized)
            {
                filtered.Add(record);
            }
        }

        return TypedResults.Ok<IReadOnlyList<GxPEnrollmentRecord>>(filtered);
    }
}
