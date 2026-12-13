using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Runtime;
using Cadence.Kernel.Time;
using Cadence.Telemetry;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Cadence.Kernel.Api.Runtime;

/// <summary>
/// ASP.NET Core readiness <see cref="IHealthCheck"/> backed by <see cref="IOperationFamilyReadinessEvaluator"/>
/// (<c>CORE-FEAT-749</c>, <c>CORE-FEAT-750</c>).
/// Records redacted operational incidents via <see cref="IAlertPayloadRedactor"/> and
/// <see cref="IOperationalIncidentLog"/> whenever a governed operation family transitions readiness state.
/// </summary>
public sealed class OperationFamilyReadinessHealthCheck(
    IOperationFamilyReadinessEvaluator evaluator,
    IOperationalIncidentLog? incidentLog = null,
    IAlertPayloadRedactor? alertRedactor = null,
    IConfiguration? configuration = null,
    IClock? clock = null) : IHealthCheck
{
    private readonly ConcurrentDictionary<OperationFamily, OperationFamilyStatus> _lastObservedStatus = new();

    /// <inheritdoc />
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        CapabilityReadinessSnapshot snapshot = await evaluator
            .EvaluateAsync(cancellationToken)
            .ConfigureAwait(false);

        var data = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["host_name"] = snapshot.HostName,
            ["evaluated_at_utc"] = snapshot.EvaluatedAtUtc.ToString("O"),
        };

        foreach (OperationFamilyReadiness family in snapshot.Families)
        {
            data[$"family_{family.Family}"] = family.Status.ToString();
            await TryRecordReadinessTransitionAsync(snapshot.HostName, family, cancellationToken).ConfigureAwait(false);
        }

        if (snapshot.IsOverallReady)
        {
            return HealthCheckResult.Healthy("All operation families are ready.", data);
        }

        var unreadyNames = snapshot.Families
            .Where(static f => !f.IsAdmissible)
            .Select(static f => $"{f.Family}({f.Status})")
            .ToArray();

        return HealthCheckResult.Unhealthy(
            $"Unready operation families: {string.Join(", ", unreadyNames)}.",
            data: data);
    }

    private async Task TryRecordReadinessTransitionAsync(
        string hostName,
        OperationFamilyReadiness current,
        CancellationToken cancellationToken)
    {
        bool hadPrevious = _lastObservedStatus.TryGetValue(current.Family, out OperationFamilyStatus previous);
        _lastObservedStatus[current.Family] = current.Status;

        bool transitionedToUnready = current.Status == OperationFamilyStatus.Unready
            && (!hadPrevious || previous != OperationFamilyStatus.Unready);
        bool transitionedToReady = hadPrevious
            && previous != OperationFamilyStatus.Ready
            && current.Status == OperationFamilyStatus.Ready;

        if (!transitionedToUnready && !transitionedToReady)
        {
            return;
        }

        if (incidentLog is null || !TryResolveControlPlaneTenantId(configuration, out TenantId tenantId))
        {
            return;
        }

        IAlertPayloadRedactor redactor = alertRedactor ?? AllowlistAlertPayloadRedactor.Instance;
        DateTimeOffset now = (clock ?? SystemClock.Instance).UtcNow;
        Guid incidentId = Guid.NewGuid();
        string correlationId = System.Diagnostics.Activity.Current?.TraceId.ToString() ?? $"readiness-{incidentId:N}";
        string category = transitionedToUnready ? "runtime.readiness_degraded" : "runtime.readiness_recovered";
        OperationalIncidentSeverity severity = transitionedToUnready
            ? OperationalIncidentSeverity.Warning
            : OperationalIncidentSeverity.Info;

        RedactedAlertPayload safeAlert = redactor.Redact(new AlertPayloadInput(
            AlertId: incidentId.ToString("D"),
            CorrelationId: correlationId,
            ServiceName: hostName,
            OperationFamily: current.Family.ToString(),
            Severity: severity.ToString(),
            Category: category,
            Summary: $"{hostName} {current.Family} transitioned to {current.Status}: {current.Reason}",
            OccurredAtUtc: now,
            Attributes: new Dictionary<string, string?>
            {
                ["host_name"] = hostName,
                ["operation_family"] = current.Family.ToString(),
                ["category"] = category,
                ["severity"] = severity.ToString(),
            }));

        try
        {
            await incidentLog.RecordAsync(
                new OperationalIncidentRecord(
                    IncidentId: incidentId,
                    TenantId: tenantId,
                    CorrelationId: safeAlert.CorrelationId,
                    AffectedFamily: current.Family,
                    Severity: severity,
                    Category: safeAlert.Category,
                    Summary: safeAlert.SafeSummary,
                    ScopeKey: $"tenant:{tenantId.Value:D}",
                    OccurredAtUtc: now,
                    ResolvedAtUtc: transitionedToReady ? now : null),
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            // When the database itself is the unready dependency, never mask the readiness probe result.
        }
    }

    private static bool TryResolveControlPlaneTenantId(IConfiguration? configuration, out TenantId tenantId)
    {
        tenantId = default;
        string? configured = configuration?["RELEASE_TENANT_ID"] ?? configuration?["Release:TenantId"];
        if (!Guid.TryParse(configured, out Guid parsed) || parsed == Guid.Empty)
        {
            return false;
        }

        tenantId = new TenantId(parsed);
        return true;
    }
}
