using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Security;
using Cadence.Kernel;
using Cadence.Kernel.Runtime;
using Cadence.Kernel.Time;
using Cadence.Telemetry;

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

                int requestedLimit = Math.Clamp(limit ?? 50, 1, 200);
                var query = new OperationalIncidentQuery(
                    TenantId: new TenantId(caller.TenantId.Value),
                    AffectedFamily: parsedFamily,
                    ScopeKey: scopeKey,
                    Limit: string.IsNullOrWhiteSpace(scopeKey) ? 200 : requestedLimit);
                IReadOnlyList<OperationalIncidentRecord> records = await incidentLog
                    .ListAsync(query, cancellationToken)
                    .ConfigureAwait(false);

                // Even when scopeKey is omitted, strip any study:/site:/unknown-prefix incidents outside the caller's authority.
                IReadOnlyList<OperationalIncidentRecord> visibleRecords = string.IsNullOrWhiteSpace(scopeKey)
                    ? records.Where(r => IsScopeKeyPermittedForCaller(scopeGuard, caller, r.ScopeKey)).Take(requestedLimit).ToList()
                    : records;

                string correlationId = Activity.Current?.TraceId.ToString() ?? httpContext.TraceIdentifier;
                IReadOnlyList<OperationalIncidentDto> items = visibleRecords.Select(r => new OperationalIncidentDto(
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
                IOperationalIncidentLog incidentLog,
                IAlertPayloadRedactor alertRedactor,
                IClock? clock,
                RequalifyOperationFamilyRequest request,
                CancellationToken cancellationToken) =>
            {
                GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
                if (!HasPlatformOperatorRole(caller))
                {
                    return Results.Problem(
                        title: "Forbidden",
                        detail: "Clearing a host-wide requalification latch requires a platform administrator role (sysadmin or platform_admin).",
                        statusCode: StatusCodes.Status403Forbidden);
                }

                if (request is null || !Enum.TryParse<OperationFamily>(request.Family, ignoreCase: true, out OperationFamily family))
                {
                    return Results.BadRequest(new { error = "A valid operation family is required." });
                }

                string reasonText = string.IsNullOrWhiteSpace(request.Reason)
                    ? "Operator-initiated requalification."
                    : request.Reason.Trim();
                OperationFamilyReadiness result = await evaluator
                    .RequalifyAsync(family, caller.ActorId, reasonText, cancellationToken)
                    .ConfigureAwait(false);
                string correlationId = Activity.Current?.TraceId.ToString() ?? httpContext.TraceIdentifier;
                DateTimeOffset now = (clock ?? SystemClock.Instance).UtcNow;
                Guid incidentId = Guid.NewGuid();

                RedactedAlertPayload safeAlert = alertRedactor.Redact(new AlertPayloadInput(
                    AlertId: incidentId.ToString("D"),
                    CorrelationId: correlationId,
                    ServiceName: "Cadence.Platform.Host",
                    OperationFamily: family.ToString(),
                    Severity: result.IsAdmissible ? "Info" : "Warning",
                    Category: "runtime.requalification",
                    Summary: $"Actor '{caller.ActorId}' requalified {family}: {result.Status} ({reasonText})",
                    OccurredAtUtc: now));

                await incidentLog.RecordAsync(
                    new OperationalIncidentRecord(
                        IncidentId: incidentId,
                        TenantId: new TenantId(caller.TenantId.Value),
                        CorrelationId: safeAlert.CorrelationId,
                        AffectedFamily: family,
                        Severity: result.IsAdmissible ? OperationalIncidentSeverity.Info : OperationalIncidentSeverity.Warning,
                        Category: safeAlert.Category,
                        Summary: safeAlert.SafeSummary,
                        ScopeKey: $"tenant:{caller.TenantId.Value:D}",
                        OccurredAtUtc: now,
                        ResolvedAtUtc: result.IsAdmissible ? now : null),
                    cancellationToken).ConfigureAwait(false);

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

    private static bool HasPlatformOperatorRole(GxPCallerContext caller) =>
        caller.Roles.Any(r =>
            string.Equals(r, "sysadmin", StringComparison.OrdinalIgnoreCase)
            || string.Equals(r, "platform_admin", StringComparison.OrdinalIgnoreCase));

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
            return !string.IsNullOrWhiteSpace(studyCode) && scopeGuard.CanAccessStudy(caller, studyCode);
        }

        if (trimmed.StartsWith("site:", StringComparison.OrdinalIgnoreCase))
        {
            string siteCode = trimmed["site:".Length..];
            return !string.IsNullOrWhiteSpace(siteCode) && scopeGuard.CanAccessSite(caller, siteCode);
        }

        if (trimmed.StartsWith("tenant:", StringComparison.OrdinalIgnoreCase))
        {
            string tenantCode = trimmed["tenant:".Length..];
            return string.Equals(tenantCode, caller.TenantId.Value.ToString("D"), StringComparison.OrdinalIgnoreCase);
        }

        return false;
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

    private sealed record RequalifyOperationFamilyRequest(string Family, string? Reason = null);

    private sealed record RequalifyOperationFamilyResponse(
        string CorrelationId,
        string Family,
        string Status,
        bool IsAdmissible,
        bool RequiresRequalification,
        string Reason,
        DateTimeOffset EvaluatedAtUtc);
}
