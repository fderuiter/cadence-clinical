using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Products.Lens.Contracts;
using Cadence.Products.Lens.ReferenceRanges.Import;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Cadence.Products.Lens.Endpoints;

internal static partial class LensEndpoints
{
    public const string ToxicityReviewActionSemanticAction = "lens.labs.toxicity.review";

    public static string ToxicityReviewActionPath(string reviewId) =>
        $"/api/v1/lens/labs/toxicity/review/{reviewId}/action";

    private static string ToxicityReviewActionFor(HttpContext httpContext) =>
        ToxicityReviewActionPath(httpContext.Request.RouteValues["review_id"]?.ToString() ?? string.Empty);

    private static void MapToxicityEndpoints(RouteGroupBuilder group)
    {
        RouteGroupBuilder toxicity = group.MapGroup("/labs/toxicity");

        Describe<IReadOnlyList<StagedAdverseEventReviewResponse>>(
            toxicity.MapGet("/review-queue", ListToxicityReviewQueueAsync),
            "LensListStagedAeReviewQueue",
            "lens.labs.toxicity.read");

        Describe<StagedAdverseEventActionResponse>(
            toxicity.MapPost("/review/{review_id}/action", ExecuteToxicityReviewActionAsync),
            "LensActionStagedAeReview",
            "lens.labs.toxicity.review")
            .RequireGxPProductSignature(ToxicityReviewActionSemanticAction, ToxicityReviewActionFor);

        Describe<LabToxicityEvaluateResponse>(
            toxicity.MapPost("/evaluate", EvaluateLabToxicityAsync),
            "LensEvaluateLabToxicity",
            "lens.labs.toxicity.read");
    }

    private static async Task<IResult> ListToxicityReviewQueueAsync(
        [FromQuery(Name = "study_id")] string? studyId,
        [FromQuery(Name = "site_id")] string? siteId,
        [FromQuery(Name = "review_status")] string? reviewStatus,
        ILabToxicityGovernanceService service,
        IGxPScopeGuard scope,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scope.ResolveCaller(context);
        ClinicalStudyId? studyKey = null;
        if (!string.IsNullOrWhiteSpace(studyId))
        {
            if (!Guid.TryParse(studyId, out Guid studyGuid) || studyGuid == Guid.Empty)
            {
                return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, detail: "Provide a valid study UUID.");
            }

            studyKey = new ClinicalStudyId(studyGuid);
        }

        ClinicalSiteId? siteKey = null;
        if (!string.IsNullOrWhiteSpace(siteId))
        {
            if (!Guid.TryParse(siteId, out Guid siteGuid) || siteGuid == Guid.Empty)
            {
                return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, detail: "Provide a valid site UUID.");
            }

            siteKey = new ClinicalSiteId(siteGuid);
        }

        string status = string.IsNullOrWhiteSpace(reviewStatus) ? "STAGED_FOR_INVESTIGATOR_REVIEW" : reviewStatus;
        Result<IReadOnlyList<StagedAdverseEventReviewResponse>> result = await service
            .ListQueueAsync(caller, studyKey, siteKey, status, cancellationToken)
            .ConfigureAwait(false);
        return ToHttpResult(result);
    }

    private static async Task<IResult> ExecuteToxicityReviewActionAsync(
        [FromRoute(Name = "review_id")] string reviewId,
        [FromBody] StagedAdverseEventActionRequest request,
        ILabToxicityGovernanceService service,
        IGxPScopeGuard scope,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scope.ResolveCaller(context);
        string? headerReason = context.Request.Headers["X-Change-Reason"].FirstOrDefault();
        StagedAdverseEventActionRequest effectiveRequest = string.IsNullOrWhiteSpace(request.ReasonForChange) && !string.IsNullOrWhiteSpace(headerReason)
            ? request with { ReasonForChange = headerReason.Trim() }
            : request;

        Result<StagedAdverseEventActionResponse> result = await service
            .ExecuteActionAsync(caller, reviewId, effectiveRequest, cancellationToken)
            .ConfigureAwait(false);
        return ToHttpResult(result);
    }

    private static async Task<IResult> EvaluateLabToxicityAsync(
        [FromBody] LabToxicityEvaluateRequest request,
        ILabToxicityGovernanceService service,
        IGxPScopeGuard scope,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scope.ResolveCaller(context);
        if (caller.IsParticipant || (!caller.AssignedStudies.Contains("*") && caller.AssignedStudies.Count == 0))
        {
            return TypedResults.Forbid();
        }

        if (request.StudyKey is { IsEmpty: false } study && !LensScope.CanAccess(scope, caller, study, null))
        {
            return TypedResults.Forbid();
        }

        if (string.IsNullOrWhiteSpace(request.TestCode) || string.IsNullOrWhiteSpace(request.Unit) || !double.IsFinite(request.Value))
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, detail: "Provide a test code, unit, and finite observed value.");
        }

        Result<LabToxicityEvaluateResponse> result = await service
            .EvaluateAsync(request, cancellationToken)
            .ConfigureAwait(false);
        return ToHttpResult(result);
    }

    private static IResult ToHttpResult<T>(Result<T> result)
    {
        if (result.IsSuccess)
        {
            return TypedResults.Ok(result.Value);
        }

        DomainError error = result.Error!;
        int statusCode = error.Type switch
        {
            ErrorType.Forbidden => StatusCodes.Status403Forbidden,
            ErrorType.NotFound => StatusCodes.Status404NotFound,
            ErrorType.Conflict => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest,
        };
        return TypedResults.Problem(statusCode: statusCode, title: error.Code, detail: error.Description);
    }
}
