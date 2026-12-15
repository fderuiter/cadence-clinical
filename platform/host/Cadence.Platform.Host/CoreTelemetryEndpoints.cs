using System;
using System.Collections.Generic;
using System.Diagnostics;

using Cadence.Core.GxP.Security;
using Cadence.Kernel;
using Cadence.Telemetry;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Cadence.Platform.Host;

/// <summary>
/// Authorized, tenant-scoped operational telemetry retrieval endpoints (<c>PLAT-FEAT-707</c>, <c>CORE-NFR-709</c>).
/// Mapped only on <c>Cadence.Platform.Host</c>; never exposed on <c>Cadence.Beacon.Portal</c>.
/// </summary>
internal static class CoreTelemetryEndpoints
{
    public static IEndpointRouteBuilder MapCoreTelemetryEndpoints(this IEndpointRouteBuilder endpoints)
    {
        RouteGroupBuilder group = endpoints.MapGroup("/api/v1/core/telemetry")
            .WithTags("Core Telemetry");

        group.MapGet("/signals", (
                HttpContext httpContext,
                IGxPScopeGuard scopeGuard,
                ITelemetryCorrelationStore correlationStore,
                [FromQuery(Name = "trace_id")] string? traceId,
                [FromQuery(Name = "signal_type")] string? signalType,
                int? limit) =>
            {
                GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
                var tenantId = new TenantId(caller.TenantId.Value);

                IReadOnlyList<TelemetryCorrelationSignal> signals = correlationStore.Query(
                    new TelemetryCorrelationQuery(
                        TenantId: tenantId,
                        TraceId: traceId,
                        SignalType: signalType,
                        Limit: Math.Clamp(limit ?? 50, 1, 200)));

                string correlationId = Activity.Current?.TraceId.ToString() ?? httpContext.TraceIdentifier;
                return TypedResults.Ok(new CoreTelemetrySignalsResponse(
                    CorrelationId: correlationId,
                    TenantScope: tenantId.ToString(),
                    TraceIdFilter: string.IsNullOrWhiteSpace(traceId) ? null : traceId.Trim(),
                    SignalTypeFilter: string.IsNullOrWhiteSpace(signalType) ? null : signalType.Trim(),
                    Count: signals.Count,
                    Signals: signals));
            })
            .WithName("GetCoreTelemetrySignals")
            .WithSummary("Returns authorized, tenant-scoped, post-sanitization operational telemetry correlation signals.")
            .RequireGxPCapability("core.telemetry.read");

        return endpoints;
    }

    private sealed record CoreTelemetrySignalsResponse(
        string CorrelationId,
        string TenantScope,
        string? TraceIdFilter,
        string? SignalTypeFilter,
        int Count,
        IReadOnlyList<TelemetryCorrelationSignal> Signals);
}
