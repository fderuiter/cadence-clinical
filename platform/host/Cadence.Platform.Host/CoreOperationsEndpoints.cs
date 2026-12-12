using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Security;
using Cadence.Kernel;
using Cadence.Kernel.Runtime;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Cadence.Platform.Host;

/// <summary>
/// Authorized, scope-guarded operational evidence and requalification endpoints (<c>CORE-FEAT-750</c>, <c>CORE-FEAT-758</c>).
/// </summary>
internal static class CoreOperationsEndpoints
{
    public static IEndpointRouteBuilder MapCoreOperationsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        RouteGroupBuilder group = endpoints.MapGroup("/api/v1/core/operations")
            .WithTags("Core Operations");

        group.MapGet("/readiness", async (
                HttpContext httpContext,
                IGxPScopeGuard scopeGuard,
                IOperationFamilyReadinessEvaluator evaluator,
                CancellationToken cancellationToken) =>
            {
                GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
                CapabilityReadinessSnapshot snapshot = await evaluator
                    .EvaluateAsync(cancellationToken)
                    .ConfigureAwait(false);
                string correlationId = Activity.Current?.TraceId.ToString() ?? httpContext.TraceIdentifier;

                return TypedResults.Ok(new ScopedOperationalReadinessResponse(
                    CorrelationId: correlationId,
                    TenantScope: caller.TenantId.ToString(),
                    HostName: snapshot.HostName,
                    ActiveReleaseDigest: snapshot.ActiveReleaseDigest,
                    ActiveConfigRevisionId: snapshot.ActiveConfigRevisionId,
                    OverallReady: snapshot.IsOverallReady,
                    EvaluatedAtUtc: snapshot.EvaluatedAtUtc,
                    Families: snapshot.Families));
            })
            .WithName("GetCoreOperationalReadiness")
            .WithSummary("Returns authorized per-operation-family readiness and active deployment identity.")
            .RequireGxPCapability("core.operations.read");

        group.MapGet("/incidents", async (
                HttpContext httpContext,
                IGxPScopeGuard scopeGuard,
                IOperationalIncidentLog incidentLog,
                string? family,
                string? scopeKey,
                int? limit,
                CancellationToken cancellationToken) =>
            {
                GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
                if (!IsScopeKeyPermittedForCaller(scopeGuard, caller, scopeKey))
                {
                    return Results.Problem(
                        title: "Forbidden",
                        detail: "The requested operational scope is outside the caller's permitted authority.",
                        statusCode: StatusCodes.Status403Forbidden);
                }

                OperationFamily? parsedFamily = null;
                if (!string.IsNullOrWhiteSpace(family))
                {
                    if (!Enum.TryParse<OperationFamily>(family.Trim(), ignoreCase: true, out OperationFamily parsed))
                    {
                        return Results.BadRequest(new { error = "Invalid operation family filter." });
                    }

                    parsedFamily = parsed;
                }

                var query = new OperationalIncidentQuery(
                    TenantId: new TenantId(caller.TenantId.Value),
                    AffectedFamily: parsedFamily,
                    ScopeKey: scopeKey,
                    Limit: limit ?? 50);
                IReadOnlyList<OperationalIncidentRecord> records = await incidentLog
                    .ListAsync(query, cancellationToken)
                    .ConfigureAwait(false);

                string correlationId = Activity.Current?.TraceId.ToString() ?? httpContext.TraceIdentifier;
                IReadOnlyList<OperationalIncidentDto> items = records.Select(r => new OperationalIncidentDto(
                    r.IncidentId,
                    r.CorrelationId,
                    r.AffectedFamily.ToString(),
                    r.Severity.ToString(),
                    r.Category,
                    r.Summary,
                    r.ScopeKey,
                    r.OccurredAtUtc,
                    r.ResolvedAtUtc)).ToList();

                return Results.Ok(new ScopedOperationalIncidentsResponse(
                    CorrelationId: correlationId,
                    Incidents: items));
            })
            .WithName("ListCoreOperationalIncidents")
            .WithSummary("Returns authorized tenant-scoped historical operational incidents with privacy-safe correlation IDs.")
            .RequireGxPCapability("core.operations.read");

        group.MapPost("/requalify", async (
                HttpContext httpContext,
                IGxPScopeGuard scopeGuard,
                IOperationFamilyReadinessEvaluator evaluator,
                RequalifyOperationFamilyRequest request,
                CancellationToken cancellationToken) =>
            {
                _ = scopeGuard.ResolveCaller(httpContext);
                if (request is null || !Enum.TryParse<OperationFamily>(request.Family, ignoreCase: true, out OperationFamily family))
                {
                    return Results.BadRequest(new { error = "A valid operation family is required." });
                }

                OperationFamilyReadiness result = await evaluator
                    .RequalifyAsync(family, cancellationToken)
                    .ConfigureAwait(false);
                string correlationId = Activity.Current?.TraceId.ToString() ?? httpContext.TraceIdentifier;

                var response = new RequalifyOperationFamilyResponse(
                    CorrelationId: correlationId,
                    Family: result.Family.ToString(),
                    Status: result.Status.ToString(),
                    IsAdmissible: result.IsAdmissible,
                    RequiresRequalification: result.RequiresRequalification,
                    Reason: result.Reason,
                    EvaluatedAtUtc: result.EvaluatedAtUtc);

                return result.IsAdmissible
                    ? Results.Ok(response)
                    : Results.Json(response, statusCode: StatusCodes.Status503ServiceUnavailable);
            })
            .WithName("RequalifyCoreOperationFamily")
            .WithSummary("Triggers fresh readiness requalification for a degraded operation family.")
            .RequireGxPCapability("core.operations.manage");

        return endpoints;
    }

    private static bool IsScopeKeyPermittedForCaller(IGxPScopeGuard scopeGuard, GxPCallerContext caller, string? scopeKey)
    {
        if (string.IsNullOrWhiteSpace(scopeKey))
        {
            return true;
        }

        string trimmed = scopeKey.Trim();
        if (trimmed.StartsWith("study:", StringComparison.OrdinalIgnoreCase))
        {
            string studyCode = trimmed["study:".Length..];
            return scopeGuard.CanAccessStudy(caller, studyCode);
        }

        if (trimmed.StartsWith("site:", StringComparison.OrdinalIgnoreCase))
        {
            string siteCode = trimmed["site:".Length..];
            return scopeGuard.CanAccessSite(caller, siteCode);
        }

        return true;
    }

    private sealed record ScopedOperationalReadinessResponse(
        string CorrelationId,
        string TenantScope,
        string HostName,
        string? ActiveReleaseDigest,
        string? ActiveConfigRevisionId,
        bool OverallReady,
        DateTimeOffset EvaluatedAtUtc,
        IReadOnlyList<OperationFamilyReadiness> Families);

    private sealed record OperationalIncidentDto(
        Guid IncidentId,
        string CorrelationId,
        string AffectedFamily,
        string Severity,
        string Category,
        string Summary,
        string? ScopeKey,
        DateTimeOffset OccurredAtUtc,
        DateTimeOffset? ResolvedAtUtc);

    private sealed record ScopedOperationalIncidentsResponse(
        string CorrelationId,
        IReadOnlyList<OperationalIncidentDto> Incidents);

    private sealed record RequalifyOperationFamilyRequest(string Family);

    private sealed record RequalifyOperationFamilyResponse(
        string CorrelationId,
        string Family,
        string Status,
        bool IsAdmissible,
        bool RequiresRequalification,
        string Reason,
        DateTimeOffset EvaluatedAtUtc);
}
