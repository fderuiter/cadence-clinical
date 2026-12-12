using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Runtime;

using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Cadence.Kernel.Api.Runtime;

/// <summary>
/// ASP.NET Core readiness <see cref="IHealthCheck"/> backed by <see cref="IOperationFamilyReadinessEvaluator"/>
/// (<c>CORE-FEAT-749</c>, <c>CORE-FEAT-750</c>).
/// </summary>
public sealed class OperationFamilyReadinessHealthCheck(
    IOperationFamilyReadinessEvaluator evaluator) : IHealthCheck
{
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
}
