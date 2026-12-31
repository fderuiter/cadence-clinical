using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Database.Concurrency;
using Cadence.Products.Atlas.Contracts;
using Cadence.Products.Atlas.Delegation;
using Cadence.Products.Atlas.Startup;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Atlas.Endpoints;

/// <summary>
/// Minimal API routes for Atlas Site Startup &amp; Greenlight (<c>/api/v1/atlas/startup</c>) enforcing
/// readiness-revision optimistic concurrency (<c>expected_readiness_revision</c> / <c>If-Match</c>) and
/// revision-bound 21 CFR Part 11 <c>X-Sig-Token</c> verification.
/// </summary>
internal static class AtlasStartupEndpoints
{
    internal static void MapAtlasStartupRoutes(this RouteGroupBuilder atlas)
    {
        RouteGroupBuilder startup = atlas.MapGroup("/startup");
        startup.MapPost("/greenlight", EvaluateGreenlightAsync)
            .WithName("AtlasEvaluateSiteGreenlight")
            .RequireGxPCapability("atlas.startup.write")
            .Produces<SiteGreenlightStatus>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status423Locked);

        startup.MapPost("/greenlight/certify", CertifyGreenlightAsync)
            .WithName("AtlasCertifySiteGreenlight")
            .RequireGxPCapability("atlas.startup.write")
            .RequireGxPProductBoundSignature("atlas.greenlight.certify", ResolveCertifySignatureAction)
            .Produces<SiteGreenlightStatus>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesProblem(StatusCodes.Status423Locked);

        startup.MapGet("/studies/{studyKey:guid}/sites/{siteKey:guid}/greenlight", GetGreenlightAsync)
            .RequireGxPCapability("atlas.startup.read")
            .Produces<SiteGreenlightStatus>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status403Forbidden);
    }

    private static string? ResolveCertifySignatureAction(EndpointFilterInvocationContext context)
    {
        SiteGreenlightRequest? request = context.Arguments.OfType<SiteGreenlightRequest>().FirstOrDefault();
        if (request is null
            || request.StudyKey.IsEmpty
            || request.SiteKey.IsEmpty
            || !TryResolveExpectedReadinessRevision(context.HttpContext.Request, request, out string? expectedRevision, out _))
        {
            return null;
        }

        return AtlasEndpoints.BuildGreenlightCertifySignatureAction(request.StudyKey, request.SiteKey, expectedRevision!);
    }

    private static bool TryResolveExpectedReadinessRevision(
        HttpRequest httpRequest,
        SiteGreenlightRequest? request,
        out string? expectedRevision,
        out bool usedIfMatch)
    {
        expectedRevision = null;
        usedIfMatch = false;

        string? bodyRevision = NormalizeRevisionToken(request?.ExpectedReadinessRevision);
        bool hasBodyRevision = !string.IsNullOrWhiteSpace(request?.ExpectedReadinessRevision);
        if (hasBodyRevision && bodyRevision is null)
        {
            return false;
        }

        string rawIfMatch = httpRequest.Headers.IfMatch.ToString().Trim();
        string? headerRevision = null;
        if (!string.IsNullOrEmpty(rawIfMatch))
        {
            usedIfMatch = true;
            headerRevision = ParseStrongSingleIfMatch(rawIfMatch);
            if (headerRevision is null)
            {
                return false;
            }
        }

        if (headerRevision is not null && bodyRevision is not null
            && !string.Equals(headerRevision, bodyRevision, StringComparison.Ordinal))
        {
            return false;
        }

        expectedRevision = headerRevision ?? bodyRevision;
        return !string.IsNullOrWhiteSpace(expectedRevision);
    }

    private static string? ParseStrongSingleIfMatch(string rawHeader)
    {
        if (string.IsNullOrWhiteSpace(rawHeader)
            || rawHeader.Contains(',', StringComparison.Ordinal)
            || rawHeader.StartsWith("W/", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        string unquoted = rawHeader.Length >= 2 && rawHeader[0] == '"' && rawHeader[^1] == '"'
            ? rawHeader[1..^1]
            : rawHeader;

        return NormalizeRevisionToken(unquoted);
    }

    private static string? NormalizeRevisionToken(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        string trimmed = raw.Trim();
        return string.Equals(trimmed, "*", StringComparison.Ordinal) ? null : trimmed;
    }

    private static void WriteReadinessETag(HttpContext httpContext, SiteGreenlightStatus status)
    {
        if (!string.IsNullOrWhiteSpace(status.ReadinessRevision))
        {
            httpContext.Response.Headers.ETag = $"\"{status.ReadinessRevision}\"";
        }
    }

    private static async Task<IResult> EvaluateGreenlightAsync(
        [FromBody] SiteGreenlightRequest request,
        [FromServices] IAtlasSiteStartupService startupService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        try
        {
            SiteGreenlightStatus status = await startupService
                .EvaluateGreenlightAsync(caller, request, cancellationToken)
                .ConfigureAwait(false);
            WriteReadinessETag(httpContext, status);
            return TypedResults.Ok(status);
        }
        catch (AtlasClinicalScopeLockedException ex)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status423Locked,
                title: "ATLAS.CLINICAL_SCOPE_LOCKED",
                detail: ex.Message);
        }
    }

    private static async Task<IResult> CertifyGreenlightAsync(
        [FromBody] SiteGreenlightRequest request,
        [FromServices] IAtlasSiteStartupService startupService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        string? changeReason = SiteComplianceEndpoints.ReadChangeReason(httpContext.Request);
        if (string.IsNullOrWhiteSpace(changeReason))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "ATLAS.CHANGE_REASON_REQUIRED",
                detail: "The X-Change-Reason header is required for 21 CFR Part 11 audit compliance.");
        }

        if (!TryResolveExpectedReadinessRevision(httpContext.Request, request, out string? expectedRevision, out bool usedIfMatch))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "ATLAS.EXPECTED_READINESS_REVISION_REQUIRED",
                detail: "A valid expected readiness revision (expected_readiness_revision or strong If-Match header) is required for greenlight certification.");
        }

        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        string verifiedSigner = GxPProductSignatures.ResolveVerifiedSignerDisplayName(httpContext, caller);
        string? signatureReceiptId = GxPProductSignatures.ResolveVerifiedSignatureTokenId(httpContext);
        if (string.IsNullOrWhiteSpace(signatureReceiptId))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "REAUTHENTICATION_REQUIRED",
                detail: "A verified single-use 21 CFR Part 11 X-Sig-Token is required for greenlight certification.");
        }

        SiteGreenlightRequest effectiveRequest = request with
        {
            ReasonForChange = changeReason,
            ExpectedReadinessRevision = expectedRevision,
        };

        SiteGreenlightStatus status;
        try
        {
            status = await startupService
                .CertifyGreenlightAsync(caller, effectiveRequest, verifiedSigner, signatureReceiptId, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (AtlasClinicalScopeLockedException ex)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status423Locked,
                title: "ATLAS.CLINICAL_SCOPE_LOCKED",
                detail: ex.Message);
        }
        catch (AtlasGreenlightRevisionConflictException ex)
        {
            return StaleGreenlightRevisionProblem(usedIfMatch, ex.ExpectedRevision, ex.CurrentRevision, ex.Message);
        }
        catch (DbUpdateConcurrencyException)
        {
            return StaleGreenlightRevisionProblem(
                usedIfMatch,
                expectedRevision!,
                currentRevision: null,
                "Site greenlight readiness changed concurrently before certification committed. Reload the current readiness state, review it, and obtain a fresh signature.");
        }

        if (!status.IsGreenlit)
        {
            WriteReadinessETag(httpContext, status);
            return TypedResults.Problem(
                statusCode: StatusCodes.Status422UnprocessableEntity,
                title: "ATLAS.GREENLIGHT_FACETS_UNFULFILLED",
                detail: "Site greenlight certification failed because one or more of the six required facets are unfulfilled.",
                extensions: new Dictionary<string, object?>
                {
                    ["completed_facet_count"] = status.CompletedFacetCount,
                    ["status"] = status.Status,
                    ["readiness_revision"] = status.ReadinessRevision,
                    ["unfulfilled_facets"] = status.UnfulfilledFacets ?? [],
                });
        }

        WriteReadinessETag(httpContext, status);
        return TypedResults.Ok(status);
    }

    private static IResult StaleGreenlightRevisionProblem(
        bool usedIfMatch,
        string expectedRevision,
        string? currentRevision,
        string detail) =>
        TypedResults.Problem(
            statusCode: usedIfMatch ? StatusCodes.Status412PreconditionFailed : StatusCodes.Status409Conflict,
            title: "ATLAS.STALE_GREENLIGHT_REVISION",
            detail: detail,
            extensions: new Dictionary<string, object?>
            {
                ["code"] = StandaloneConcurrencyExceptionHandler.ConflictCode,
                ["expected_readiness_revision"] = expectedRevision,
                ["current_readiness_revision"] = currentRevision,
            });

    private static async Task<IResult> GetGreenlightAsync(
        Guid studyKey,
        Guid siteKey,
        [FromServices] IAtlasSiteStartupService startupService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        SiteGreenlightStatus? status = await startupService
            .GetGreenlightStatusAsync(caller.TenantId, new ClinicalStudyId(studyKey), new ClinicalSiteId(siteKey), cancellationToken)
            .ConfigureAwait(false);
        if (status is null)
        {
            return TypedResults.NotFound();
        }

        WriteReadinessETag(httpContext, status);
        return TypedResults.Ok(status);
    }
}
