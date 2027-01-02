using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Security;
using Cadence.Products.Atlas.Compliance;
using Cadence.Products.Atlas.Contracts;

using FluentValidation.Results;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Cadence.Products.Atlas.Endpoints;

/// <summary>
/// Minimal API routes for Atlas site compliance webhooks, activation gates, and compliance-status queries
/// under <c>/api/v1/atlas</c>.
/// @req:PRD-SUB-001
/// </summary>
public static class SiteComplianceEndpoints
{
    private const string ChangeReasonHeaderName = "X-Change-Reason";
    private const string Rfc8187Prefix = "UTF-8''";

    internal static void MapSiteComplianceRoutes(this RouteGroupBuilder atlas)
    {
        atlas.MapPost("/webhooks/etmf", ApplyEtmfWebhookAsync)
            .WithName("AtlasEtmfCompletenessWebhook")
            .RequireGxPCapability("atlas.webhooks.etmf")
            .Produces<AtlasOperationEnvelopeResponse>(StatusCodes.Status200OK)
            .ProducesValidationProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        atlas.MapPost("/webhooks/etmf/batch", ApplyEtmfWebhookBatchAsync)
            .WithName("AtlasEtmfCompletenessBatchWebhook")
            .RequireGxPCapability("atlas.webhooks.etmf")
            .Produces<AtlasOperationEnvelopeResponse>(StatusCodes.Status200OK)
            .ProducesValidationProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        atlas.MapPost("/sites/{siteId}/activate", ActivateSiteAsync)
            .WithName("AtlasActivateSite")
            .RequireGxPCapability("atlas.startup.write")
            .Produces<AtlasOperationEnvelopeResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        atlas.MapGet("/sites/{siteId}/compliance-status", GetSiteComplianceStatusAsync)
            .WithName("AtlasGetSiteComplianceStatus")
            .RequireGxPCapability("atlas.startup.read")
            .Produces<ComplianceStatusResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden);
    }

    public static async Task<IResult> ApplyEtmfWebhookAsync(
        [FromBody] EtmfCompletenessWebhookPayload payload,
        [FromServices] IAtlasSiteComplianceService complianceService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        ValidationResult validation = new EtmfCompletenessWebhookPayloadValidator().Validate(payload);
        if (!validation.IsValid)
        {
            return TypedResults.ValidationProblem(validation.ToDictionary());
        }

        string? reason = ReadChangeReason(httpContext.Request);
        if (string.IsNullOrWhiteSpace(reason))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "ATLAS.CHANGE_REASON_REQUIRED",
                detail: "The X-Change-Reason header is required for 21 CFR Part 11 audit compliance.");
        }

        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (!scopeGuard.CanAccessStudy(caller, payload.StudyKey)
            || (!string.IsNullOrWhiteSpace(payload.SiteKey) && !scopeGuard.CanAccessSite(caller, payload.SiteKey)))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "ATLAS.SCOPE_DENIED",
                detail: "Caller does not hold scope for the target study or site.");
        }

        Result<bool> result = await complianceService
            .ApplyEtmfWebhookAsync(caller, payload, reason, cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? TypedResults.Ok(new AtlasOperationEnvelopeResponse("success", "Compliance cache updated successfully."))
            : MapError(result.Error!);
    }

    public static async Task<IResult> ApplyEtmfWebhookBatchAsync(
        [FromBody] EtmfCompletenessBatchWebhookPayload payload,
        [FromServices] IAtlasSiteComplianceService complianceService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        ValidationResult validation = new EtmfCompletenessBatchWebhookPayloadValidator().Validate(payload);
        if (!validation.IsValid)
        {
            return TypedResults.ValidationProblem(validation.ToDictionary());
        }

        string? reason = ReadChangeReason(httpContext.Request);
        if (string.IsNullOrWhiteSpace(reason))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "ATLAS.CHANGE_REASON_REQUIRED",
                detail: "The X-Change-Reason header is required for 21 CFR Part 11 audit compliance.");
        }

        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        IReadOnlyList<EtmfSiteCompletenessItem> sites = payload.Sites ?? [];
        if (!scopeGuard.CanAccessStudy(caller, payload.StudyKey.Value)
            || sites.Any(s => !scopeGuard.CanAccessSite(caller, s.SiteKey.Value)))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "ATLAS.SCOPE_DENIED",
                detail: "Caller does not hold scope for one or more target sites.");
        }

        Result<bool> result = await complianceService
            .ApplyEtmfWebhookBatchAsync(caller, payload, reason, cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? TypedResults.Ok(new AtlasOperationEnvelopeResponse("success", "Compliance cache updated successfully."))
            : MapError(result.Error!);
    }

    public static async Task<IResult> ActivateSiteAsync(
        string siteId,
        [FromBody] SiteActivationRequest request,
        [FromServices] IAtlasSiteComplianceService complianceService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(request.StudyKey))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "ATLAS.STUDY_KEY_REQUIRED",
                detail: "study_key is required.");
        }

        string? reason = ReadChangeReason(httpContext.Request);
        if (string.IsNullOrWhiteSpace(reason))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "ATLAS.CHANGE_REASON_REQUIRED",
                detail: "The X-Change-Reason header is required for 21 CFR Part 11 audit compliance.");
        }

        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (!scopeGuard.CanAccessStudy(caller, request.StudyKey) || !scopeGuard.CanAccessSite(caller, siteId))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "ATLAS.SCOPE_DENIED",
                detail: "Caller does not hold scope for the target study or site.");
        }

        Result<bool> result = await complianceService
            .ActivateSiteAsync(caller, siteId, request, reason, cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? TypedResults.Ok(new AtlasOperationEnvelopeResponse("success", $"Site {siteId} activated successfully."))
            : MapError(result.Error!);
    }

    public static async Task<IResult> GetSiteComplianceStatusAsync(
        string siteId,
        [FromQuery(Name = "study_id")] string? studyId,
        [FromQuery(Name = "study_key")] string? studyKey,
        [FromQuery(Name = "milestone")] string? milestone,
        [FromServices] IAtlasSiteComplianceService complianceService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken,
        [FromQuery(Name = "valid_at")] DateTimeOffset? validAt = null,
        [FromQuery(Name = "known_at")] DateTimeOffset? knownAt = null)
    {
        cancellationToken.ThrowIfCancellationRequested();

        string? resolvedStudyKey = !string.IsNullOrWhiteSpace(studyKey) ? studyKey : studyId;
        if (string.IsNullOrWhiteSpace(resolvedStudyKey))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "ATLAS.STUDY_KEY_REQUIRED",
                detail: "Query parameter study_id (or study_key) is required.");
        }

        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (!scopeGuard.CanAccessStudy(caller, resolvedStudyKey) || !scopeGuard.CanAccessSite(caller, siteId))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "ATLAS.SCOPE_DENIED",
                detail: "Caller does not hold scope for the target study or site.");
        }

        string resolvedMilestone = string.IsNullOrWhiteSpace(milestone) ? "SITE_ACTIVATION" : milestone.Trim();
        ComplianceStatusResponse response = validAt.HasValue || knownAt.HasValue
            ? await complianceService.GetComplianceStatusAsOfAsync(
                caller.TenantId,
                siteId,
                resolvedStudyKey,
                resolvedMilestone,
                validAt ?? knownAt!.Value,
                knownAt ?? validAt!.Value,
                cancellationToken).ConfigureAwait(false)
            : await complianceService.GetComplianceStatusAsync(
                caller.TenantId,
                siteId,
                resolvedStudyKey,
                resolvedMilestone,
                cancellationToken).ConfigureAwait(false);

        return TypedResults.Ok(response);
    }

    internal static string? ReadChangeReason(HttpRequest request)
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

    internal static IResult MapError(DomainError error)
    {
        int statusCode = ResolveStatusCode(error);

        return TypedResults.Problem(
            statusCode: statusCode,
            title: error.Code,
            detail: error.Description,
            extensions: error.Metadata is null ? null : new Dictionary<string, object?>(error.Metadata));
    }

    private static int ResolveStatusCode(DomainError error)
    {
        if (error.Code is "KERNEL_LOCK_ACTIVE" or "KERNEL_SCOPE_LOCKED")
        {
            return StatusCodes.Status423Locked;
        }

        if (error.Type == ErrorType.Validation &&
            error.Code is "SITE_ACTIVATION_GATE_FAILED" or "BLOCKED_ACTIVATION")
        {
            return StatusCodes.Status422UnprocessableEntity;
        }

        return error.Type switch
        {
            ErrorType.NotFound => StatusCodes.Status404NotFound,
            ErrorType.Unauthorized => StatusCodes.Status401Unauthorized,
            ErrorType.Forbidden => StatusCodes.Status403Forbidden,
            ErrorType.Conflict => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest,
        };
    }
}
