using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text.Json;
using System.Threading.Tasks;

using Cadence.Kernel.Modules;
using Cadence.Kernel.Runtime;
using Cadence.Kernel.Time;
using Cadence.Telemetry;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Kernel.Api.Runtime;

/// <summary>
/// Composable ASP.NET Core middleware enforcing per-operation-family admission gating (<c>CORE-FEAT-750</c>).
/// Rejects requests targeting unready or un-requalified operation families with structured RFC 9457 HTTP 503
/// without mutating state while permitting independently healthy read capabilities and operational probes.
/// </summary>
public sealed class OperationAdmissionGateMiddleware(RequestDelegate next)
{
    private static readonly JsonSerializerOptions ProblemJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    /// <summary>Evaluates admission for the incoming request's operation family before invoking downstream handlers.</summary>
    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IOperationFamilyReadinessEvaluator? evaluator = context.RequestServices.GetService<IOperationFamilyReadinessEvaluator>();
        if (evaluator is null)
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        OperationFamily family = ClassifyRequest(context.Request);
        if (family == OperationFamily.HealthProbe)
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        OperationFamilyReadiness readiness = await evaluator
            .EvaluateAdmissionAsync(family, context.RequestAborted)
            .ConfigureAwait(false);

        if (readiness.IsAdmissible)
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        string correlationId = System.Diagnostics.Activity.Current?.TraceId.ToString() ?? context.TraceIdentifier;
        await TryRecordAdmissionRejectionIncidentAsync(context, family, readiness, correlationId).ConfigureAwait(false);

        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        context.Response.ContentType = "application/problem+json";
        context.Response.Headers.RetryAfter = "5";

        var payload = new OperationAdmissionRejectedProblem(
            Type: "https://cadence.clinical/problems/operation-family-unready",
            Title: "Operation family is not ready for admission.",
            Status: StatusCodes.Status503ServiceUnavailable,
            Detail: readiness.RequiresRequalification
                ? "The targeted operation family requires fresh readiness requalification before admission can resume."
                : "One or more mandatory runtime dependencies for the targeted operation family are unavailable.",
            Code: "K.Runtime.OperationFamilyUnready",
            OperationFamily: family.ToString(),
            ReadinessStatus: readiness.Status.ToString(),
            RequiresRequalification: readiness.RequiresRequalification,
            CorrelationId: correlationId);

        await JsonSerializer.SerializeAsync(context.Response.Body, payload, ProblemJsonOptions, context.RequestAborted)
            .ConfigureAwait(false);
    }

    internal static OperationFamily ClassifyRequest(HttpRequest request)
    {
        PathString path = request.Path;
        if (path.StartsWithSegments("/healthz", StringComparison.OrdinalIgnoreCase)
            || path.StartsWithSegments("/api/v1/core/operations", StringComparison.OrdinalIgnoreCase)
            || path.StartsWithSegments("/api/v1/kernel/operations", StringComparison.OrdinalIgnoreCase)
            || path.StartsWithSegments("/api/v1/platform/status", StringComparison.OrdinalIgnoreCase)
            || path.StartsWithSegments("/api/v1/kernel/status", StringComparison.OrdinalIgnoreCase)
            || path.StartsWithSegments("/scalar", StringComparison.OrdinalIgnoreCase)
            || path.StartsWithSegments("/openapi", StringComparison.OrdinalIgnoreCase))
        {
            return OperationFamily.HealthProbe;
        }

        if (HttpMethods.IsGet(request.Method)
            || HttpMethods.IsHead(request.Method)
            || HttpMethods.IsOptions(request.Method))
        {
            return OperationFamily.ClinicalRead;
        }

        return OperationFamily.ClinicalWrite;
    }

    private const string DatabaseReadinessDependencyName = "kernel-postgres-connectivity-and-schema";

    private static async Task TryRecordAdmissionRejectionIncidentAsync(
        HttpContext context,
        OperationFamily family,
        OperationFamilyReadiness readiness,
        string correlationId)
    {
        IOperationalIncidentLog? incidentLog = context.RequestServices.GetService<IOperationalIncidentLog>();
        if (incidentLog is null)
        {
            return;
        }

        // When the database dependency itself is unhealthy, fail fast with 503 without paying a DB connection timeout.
        if (readiness.Dependencies is not null)
        {
            foreach (DependencyProbeResult dep in readiness.Dependencies)
            {
                if (!dep.IsHealthy && string.Equals(dep.Name, DatabaseReadinessDependencyName, StringComparison.Ordinal))
                {
                    return;
                }
            }
        }

        TenantId tenantId;
        string? tenantClaim = context.User.FindFirst("tenant_id")?.Value
            ?? context.User.FindFirst("tid")?.Value;
        if (Guid.TryParse(tenantClaim, out Guid tenantGuid) && tenantGuid != Guid.Empty)
        {
            tenantId = new TenantId(tenantGuid);
        }
        else
        {
            IKernelTenantResolver? tenantResolver = context.RequestServices.GetService<IKernelTenantResolver>();
            if (tenantResolver is null)
            {
                return;
            }

            try
            {
                KernelTenantResolution resolved = await tenantResolver
                    .ResolveAsync(context.User, context.RequestAborted)
                    .ConfigureAwait(false);
                if (resolved.Tenant is not { } resolvedTenant || resolvedTenant.IsEmpty)
                {
                    return;
                }

                tenantId = resolvedTenant;
            }
            catch (Exception) when (!context.RequestAborted.IsCancellationRequested)
            {
                return;
            }
        }

        IAlertPayloadRedactor redactor = context.RequestServices.GetService<IAlertPayloadRedactor>()
            ?? AllowlistAlertPayloadRedactor.Instance;
        IClock clock = context.RequestServices.GetService<IClock>() ?? SystemClock.Instance;
        DateTimeOffset now = clock.UtcNow;
        Guid incidentId = Guid.NewGuid();
        RedactedAlertPayload safeAlert = redactor.Redact(new AlertPayloadInput(
            AlertId: incidentId.ToString("D"),
            CorrelationId: correlationId,
            ServiceName: "Cadence.Host",
            OperationFamily: family.ToString(),
            Severity: "Warning",
            Category: "runtime.admission_rejected",
            Summary: $"Admission rejected for {family} ({readiness.Status}): {readiness.Reason}",
            OccurredAtUtc: now));

        try
        {
            await incidentLog.RecordAsync(
                new OperationalIncidentRecord(
                    IncidentId: incidentId,
                    TenantId: tenantId,
                    CorrelationId: safeAlert.CorrelationId,
                    AffectedFamily: family,
                    Severity: OperationalIncidentSeverity.Warning,
                    Category: safeAlert.Category,
                    Summary: safeAlert.SafeSummary,
                    ScopeKey: $"tenant:{tenantId.Value:D}",
                    OccurredAtUtc: now),
                context.RequestAborted).ConfigureAwait(false);
        }
        catch (Exception) when (!context.RequestAborted.IsCancellationRequested)
        {
            // When the database itself is the unready dependency, never mask the structured 503 response.
        }
    }

    private sealed record OperationAdmissionRejectedProblem(
        string Type,
        string Title,
        int Status,
        string Detail,
        string Code,
        string OperationFamily,
        string ReadinessStatus,
        bool RequiresRequalification,
        string CorrelationId);
}

/// <summary>Extension methods for registering <see cref="OperationAdmissionGateMiddleware"/> in Cadence hosts.</summary>
public static class OperationAdmissionGateExtensions
{
    /// <summary>
    /// Adds the composable per-operation-family admission gate middleware to the HTTP pipeline (<c>CORE-FEAT-750</c>).
    /// </summary>
    public static IApplicationBuilder UseCadenceOperationAdmissionGate(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app.UseMiddleware<OperationAdmissionGateMiddleware>();
    }
}
