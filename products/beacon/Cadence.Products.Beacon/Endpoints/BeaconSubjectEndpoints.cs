using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Security;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Subjects;

using FluentValidation.Results;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Cadence.Products.Beacon.Endpoints;

/// <summary>
/// Staff endpoints for Beacon participant screening, consent, site assignment, demographics,
/// and signed amendment re-consent under <c>/api/v1/beacon</c>.
/// @req:PRD-SUB-001
/// </summary>
internal static class BeaconSubjectEndpoints
{
    private const string ChangeReasonHeaderName = "X-Change-Reason";
    private const string Rfc8187Prefix = "UTF-8''";

    internal static void MapBeaconSubjectRoutes(this RouteGroupBuilder staff)
    {
        staff.MapPost("/subjects", CreateSubjectAsync)
            .WithName("BeaconCreateSubject")
            .RequireGxPCapability("beacon.subjects.write");

        staff.MapPost("/subjects/{subjectId}/consent", RecordConsentAsync)
            .WithName("BeaconRecordConsentLegacy")
            .RequireGxPCapability("beacon.consent.write")
            .RequireGxPProductSignature("beacon.consent.record", static http => http.Request.Path.Value ?? "/api/v1/beacon/subjects/consent")
            .Produces<SubjectConsentResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        staff.MapPost("/subjects/{subjectId}/consents", RecordConsentAsync)
            .WithName("BeaconRecordConsent")
            .RequireGxPCapability("beacon.consent.write")
            .RequireGxPProductSignature("beacon.consent.record", static http => http.Request.Path.Value ?? "/api/v1/beacon/subjects/consents")
            .Produces<SubjectConsentResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        staff.MapPatch("/subjects/{subjectId}/state", UpdateSubjectStateAsync)
            .WithName("BeaconUpdateSubjectState")
            .RequireGxPCapability("beacon.subjects.write");

        staff.MapPatch("/subjects/{subjectId}/site", AssignSubjectSiteAsync)
            .WithName("BeaconAssignSubjectSite")
            .RequireGxPCapability("beacon.subjects.write");

        staff.MapGet("/subjects", ListSubjectsAsync)
            .WithName("BeaconListSubjects")
            .RequireGxPCapability("beacon.subjects.read");

        staff.MapGet("/subjects/counts", GetSubjectCountsAsync)
            .WithName("BeaconGetSubjectCounts")
            .RequireGxPCapability("beacon.subjects.read");

        staff.MapGet("/subjects/{subjectId}", GetSubjectDetailAsync)
            .WithName("BeaconGetSubjectDetail")
            .RequireGxPCapability("beacon.subjects.read");

        staff.MapPut("/subjects/{subjectId}/demographics", UpdateDemographicsAsync)
            .WithName("BeaconUpdateDemographics")
            .RequireGxPCapability("beacon.subjects.write");

        staff.MapDelete("/subjects/{subjectId}/demographics", DeleteDemographicsAsync)
            .WithName("BeaconDeleteDemographics")
            .RequireGxPCapability("beacon.subjects.write");

        staff.MapPost("/subjects/{subjectId}/demographics/reveal", RevealDemographicsAsync)
            .WithName("BeaconRevealDemographics")
            .RequireGxPCapability("beacon.subjects.pii.reveal")
            .Produces<SubjectDemographicsRevealResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        staff.MapPost("/amendments/reconsent", ReconsentAmendmentAsync)
            .WithName("BeaconAmendmentReconsent")
            .RequireGxPCapability("beacon.consent.write")
            .RequireGxPProductSignature("econsent.reconsent.sign", http => http.Request.Path.Value ?? "/api/v1/beacon/amendments/reconsent");
    }

    public static async Task<IResult> CreateSubjectAsync(
        [FromBody] SubjectCreateRequest request,
        [FromServices] IBeaconSubjectService service,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken ct)
    {
        ValidationResult validation = new SubjectCreateRequestValidator().Validate(request);
        if (!validation.IsValid)
        {
            return TypedResults.ValidationProblem(validation.ToDictionary());
        }

        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (SubjectAuthority.AuthorizeParticipantChange(caller, ReadRawTenantId(httpContext)) is { } authError)
        {
            return authError.ToProblemResult();
        }

        if (!scopeGuard.CanAccessStudy(caller, request.StudyKey!)
            || (!string.IsNullOrWhiteSpace(request.SiteKey) && !scopeGuard.CanAccessSite(caller, request.SiteKey)))
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, title: "BEACON.SCOPE_DENIED", detail: "Caller lacks study or site scope.");
        }

        string? headerReason = ReadChangeReason(httpContext.Request);
        Result<SubjectResponse> result = await service.CreateAsync(caller, request, headerReason, ct).ConfigureAwait(false);
        return result.IsSuccess
            ? TypedResults.Created($"/api/v1/beacon/subjects/{result.Value!.Id:D}", result.Value)
            : result.Error!.ToProblemResult();
    }

    public static async Task<IResult> RecordConsentAsync(
        string subjectId,
        [FromBody] SubjectConsentRequest request,
        [FromServices] IBeaconSubjectService service,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken ct)
    {
        ValidationResult validation = new SubjectConsentRequestValidator().Validate(request);
        if (!validation.IsValid)
        {
            return TypedResults.ValidationProblem(validation.ToDictionary());
        }

        string? reason = ReadChangeReason(httpContext.Request);
        if (string.IsNullOrWhiteSpace(reason))
        {
            return MissingReasonProblem();
        }

        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (SubjectAuthority.AuthorizeParticipantChange(caller, ReadRawTenantId(httpContext)) is { } authError)
        {
            return authError.ToProblemResult();
        }

        if (await CheckSubjectScopeAsync(service, scopeGuard, caller, subjectId, ct).ConfigureAwait(false) is { } scopeDenied)
        {
            return scopeDenied;
        }

        string verifiedSigner = GxPProductSignatures.ResolveVerifiedSignerDisplayName(httpContext, caller);
        string? signatureTokenId = GxPProductSignatures.ResolveVerifiedSignatureTokenId(httpContext);
        if (string.IsNullOrWhiteSpace(signatureTokenId))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "REAUTHENTICATION_REQUIRED",
                detail: "A verified single-use 21 CFR Part 11 X-Sig-Token is required to record subject consent.");
        }

        Result<SubjectConsentResponse> result = await service
            .RecordConsentAsync(caller, subjectId, request, reason, ct, verifiedSigner, signatureTokenId)
            .ConfigureAwait(false);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error!.ToProblemResult();
    }

    public static async Task<IResult> UpdateSubjectStateAsync(
        string subjectId,
        [FromBody] SubjectStateUpdateRequest request,
        [FromServices] IBeaconSubjectService service,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken ct)
    {
        ValidationResult validation = new SubjectStateUpdateRequestValidator().Validate(request);
        if (!validation.IsValid)
        {
            return TypedResults.ValidationProblem(validation.ToDictionary());
        }

        string? reason = ReadChangeReason(httpContext.Request);
        if (string.IsNullOrWhiteSpace(reason))
        {
            return MissingReasonProblem();
        }

        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (SubjectAuthority.AuthorizeStateChange(caller, request.Target ?? string.Empty, ReadRawTenantId(httpContext)) is { } authError)
        {
            return authError.ToProblemResult();
        }

        if (await CheckSubjectScopeAsync(service, scopeGuard, caller, subjectId, ct).ConfigureAwait(false) is { } scopeDenied)
        {
            return scopeDenied;
        }

        Result<SubjectResponse> result = await service.AdvanceStateAsync(caller, subjectId, request, reason, ct).ConfigureAwait(false);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error!.ToProblemResult();
    }

    public static async Task<IResult> AssignSubjectSiteAsync(
        string subjectId,
        [FromBody] SubjectSiteAssignmentRequest request,
        [FromServices] IBeaconSubjectService service,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken ct)
    {
        ValidationResult validation = new SubjectSiteAssignmentRequestValidator().Validate(request);
        if (!validation.IsValid)
        {
            return TypedResults.ValidationProblem(validation.ToDictionary());
        }

        string? reason = ReadChangeReason(httpContext.Request);
        if (string.IsNullOrWhiteSpace(reason))
        {
            return MissingReasonProblem();
        }

        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (SubjectAuthority.AuthorizeParticipantChange(caller, ReadRawTenantId(httpContext)) is { } authError)
        {
            return authError.ToProblemResult();
        }

        if (!scopeGuard.CanAccessSite(caller, request.SiteKey!))
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, title: "BEACON.SCOPE_DENIED", detail: "Caller lacks scope for target site.");
        }

        if (await CheckSubjectScopeAsync(service, scopeGuard, caller, subjectId, ct).ConfigureAwait(false) is { } scopeDenied)
        {
            return scopeDenied;
        }

        Result<SubjectResponse> result = await service.AssignSiteAsync(caller, subjectId, request, reason, ct).ConfigureAwait(false);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error!.ToProblemResult();
    }

    public static async Task<IResult> ListSubjectsAsync(
        [FromQuery(Name = "study_id")] string? studyId,
        [FromQuery(Name = "study_key")] string? studyKey,
        [FromQuery(Name = "site_id")] string? siteId,
        [FromQuery(Name = "site_key")] string? siteKey,
        [FromQuery(Name = "status")] string? status,
        [FromQuery(Name = "limit")] int? limit,
        [FromQuery(Name = "offset")] int? offset,
        [FromQuery(Name = "q")] string? query,
        [FromServices] IBeaconSubjectService service,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken ct)
    {
        string? resolvedStudy = !string.IsNullOrWhiteSpace(studyKey) ? studyKey : studyId;
        string? resolvedSite = !string.IsNullOrWhiteSpace(siteKey) ? siteKey : siteId;
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (!string.IsNullOrWhiteSpace(resolvedStudy) && !scopeGuard.CanAccessStudy(caller, resolvedStudy))
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, title: "BEACON.SCOPE_DENIED", detail: "Caller lacks study scope.");
        }

        if (!string.IsNullOrWhiteSpace(resolvedSite) && !scopeGuard.CanAccessSite(caller, resolvedSite))
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, title: "BEACON.SCOPE_DENIED", detail: "Caller lacks site scope.");
        }

        Result<SubjectListResponse> result = await service.ListAsync(caller, resolvedStudy, resolvedSite, status, limit, offset, query, ct).ConfigureAwait(false);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error!.ToProblemResult();
    }

    public static async Task<IResult> GetSubjectCountsAsync(
        [FromQuery(Name = "study_id")] string? studyId,
        [FromQuery(Name = "study_key")] string? studyKey,
        [FromQuery(Name = "site_id")] string? siteId,
        [FromQuery(Name = "site_key")] string? siteKey,
        [FromServices] IBeaconSubjectService service,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken ct)
    {
        string? resolvedStudy = !string.IsNullOrWhiteSpace(studyKey) ? studyKey : studyId;
        string? resolvedSite = !string.IsNullOrWhiteSpace(siteKey) ? siteKey : siteId;
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (!string.IsNullOrWhiteSpace(resolvedStudy) && !scopeGuard.CanAccessStudy(caller, resolvedStudy))
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, title: "BEACON.SCOPE_DENIED", detail: "Caller lacks study scope.");
        }

        if (!string.IsNullOrWhiteSpace(resolvedSite) && !scopeGuard.CanAccessSite(caller, resolvedSite))
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, title: "BEACON.SCOPE_DENIED", detail: "Caller lacks site scope.");
        }

        Result<SubjectCountsResponse> result = await service.GetCountsAsync(caller, resolvedStudy, resolvedSite, ct).ConfigureAwait(false);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error!.ToProblemResult();
    }

    public static async Task<IResult> GetSubjectDetailAsync(
        string subjectId,
        [FromServices] IBeaconSubjectService service,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken ct)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        Result<SubjectDetailResponse> result = await service.GetDetailAsync(caller, subjectId, ct).ConfigureAwait(false);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error!.ToProblemResult();
    }

    public static async Task<IResult> UpdateDemographicsAsync(
        string subjectId,
        [FromBody] SubjectDemographicsUpdateRequest request,
        [FromServices] IBeaconSubjectService service,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken ct)
    {
        string? reason = ReadChangeReason(httpContext.Request);
        if (string.IsNullOrWhiteSpace(reason))
        {
            return MissingReasonProblem();
        }

        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (SubjectAuthority.AuthorizeParticipantChange(caller, ReadRawTenantId(httpContext)) is { } authError)
        {
            return authError.ToProblemResult();
        }

        if (await CheckSubjectScopeAsync(service, scopeGuard, caller, subjectId, ct).ConfigureAwait(false) is { } scopeDenied)
        {
            return scopeDenied;
        }

        Result<SubjectResponse> result = await service.UpdateDemographicsAsync(caller, subjectId, request, reason, ct).ConfigureAwait(false);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error!.ToProblemResult();
    }

    public static async Task<IResult> DeleteDemographicsAsync(
        string subjectId,
        [FromServices] IBeaconSubjectService service,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken ct)
    {
        string? reason = ReadChangeReason(httpContext.Request);
        if (string.IsNullOrWhiteSpace(reason))
        {
            return MissingReasonProblem();
        }

        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (SubjectAuthority.AuthorizeParticipantChange(caller, ReadRawTenantId(httpContext)) is { } authError)
        {
            return authError.ToProblemResult();
        }

        if (await CheckSubjectScopeAsync(service, scopeGuard, caller, subjectId, ct).ConfigureAwait(false) is { } scopeDenied)
        {
            return scopeDenied;
        }

        Result<SubjectResponse> result = await service.DeleteDemographicsAsync(caller, subjectId, reason, ct).ConfigureAwait(false);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error!.ToProblemResult();
    }

    public static async Task<IResult> RevealDemographicsAsync(
        string subjectId,
        [FromServices] IBeaconSubjectService service,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken ct)
    {
        string? reason = ReadChangeReason(httpContext.Request);
        if (string.IsNullOrWhiteSpace(reason))
        {
            return MissingReasonProblem();
        }

        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (SubjectAuthority.AuthorizeParticipantChange(caller, ReadRawTenantId(httpContext)) is { } authError)
        {
            return authError.ToProblemResult();
        }

        if (await CheckSubjectScopeAsync(service, scopeGuard, caller, subjectId, ct).ConfigureAwait(false) is { } scopeDenied)
        {
            return scopeDenied;
        }

        Result<SubjectDemographicsRevealResponse> result = await service
            .RevealDemographicsAsync(caller, subjectId, reason, ct)
            .ConfigureAwait(false);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error!.ToProblemResult();
    }

    public static async Task<IResult> ReconsentAmendmentAsync(
        [FromBody] SubjectReconsentRequest request,
        [FromServices] IBeaconSubjectService service,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken ct)
    {
        ValidationResult validation = new SubjectReconsentRequestValidator().Validate(request);
        if (!validation.IsValid)
        {
            return TypedResults.ValidationProblem(validation.ToDictionary());
        }

        string? reason = ReadChangeReason(httpContext.Request);
        if (string.IsNullOrWhiteSpace(reason))
        {
            return MissingReasonProblem();
        }

        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (SubjectAuthority.AuthorizeParticipantChange(caller, ReadRawTenantId(httpContext)) is { } authError)
        {
            return authError.ToProblemResult();
        }

        if (!scopeGuard.CanAccessStudy(caller, request.StudyKey))
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, title: "BEACON.SCOPE_DENIED", detail: "Caller lacks study scope.");
        }

        if (await CheckSubjectScopeAsync(service, scopeGuard, caller, request.SubjectKey, ct).ConfigureAwait(false) is { } scopeDenied)
        {
            return scopeDenied;
        }

        Result<SubjectConsentResponse> result = await service.ReconsentAmendmentAsync(caller, request, reason, ct).ConfigureAwait(false);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error!.ToProblemResult();
    }

    private static async Task<IResult?> CheckSubjectScopeAsync(
        IBeaconSubjectService service,
        IGxPScopeGuard scopeGuard,
        GxPCallerContext caller,
        string subjectId,
        CancellationToken ct)
    {
        (string StudyKey, string? SiteKey, string SubjectCode)? scope =
            await service.GetSubjectLockScopeAsync(caller, subjectId, ct).ConfigureAwait(false);
        if (scope is null)
        {
            return null;
        }

        if (!scopeGuard.CanAccessStudy(caller, scope.Value.StudyKey)
            || (!string.IsNullOrWhiteSpace(scope.Value.SiteKey) && !scopeGuard.CanAccessSite(caller, scope.Value.SiteKey)))
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, title: "BEACON.SCOPE_DENIED", detail: "Caller lacks study or site scope.");
        }

        return null;
    }

    private static IResult MissingReasonProblem() =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status400BadRequest,
            title: "BEACON.CHANGE_REASON_REQUIRED",
            detail: "The X-Change-Reason header is required for 21 CFR Part 11 audit compliance.");

    private static string? ReadRawTenantId(HttpContext httpContext) =>
        httpContext.Request.Headers.TryGetValue("X-Tenant-Id", out var values) ? values.FirstOrDefault() : null;

    private static string? ReadChangeReason(HttpRequest request)
    {
        if (!request.Headers.TryGetValue(ChangeReasonHeaderName, out var values))
        {
            return null;
        }

        string? raw = values.FirstOrDefault();
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        string trimmed = raw.Trim();
        if (trimmed.StartsWith(Rfc8187Prefix, StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                string decoded = Uri.UnescapeDataString(trimmed[Rfc8187Prefix.Length..]);
                return string.IsNullOrWhiteSpace(decoded) ? null : decoded.Trim();
            }
            catch (UriFormatException)
            {
                return null;
            }
        }

        return trimmed;
    }
}
