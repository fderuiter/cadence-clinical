using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Recovery;

using Microsoft.Extensions.Diagnostics.HealthChecks;

using Npgsql;

namespace Cadence.Platform.Host;

/// <summary>
/// Readiness gate verifying that <c>Cadence.Platform.Host</c>'s active write-authority epoch matches the authoritative
/// epoch in <c>kernel.recovery_epochs</c> (<c>CORE-FEAT-755</c>).
/// </summary>
public sealed class KernelRecoveryEpochHealthCheck(IKernelWriteAuthorityGuard writeAuthorityGuard) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var status = await writeAuthorityGuard.CheckAlignmentAsync(cancellationToken).ConfigureAwait(false);
            var data = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["host_epoch"] = status.HostEpoch,
                ["active_database_epoch"] = status.ActiveDatabaseEpoch,
                ["fenced"] = !status.IsAligned,
            };
            return status.IsAligned
                ? HealthCheckResult.Healthy(status.Detail, data)
                : HealthCheckResult.Unhealthy(status.Detail, data: data);
        }
        catch (NpgsqlException exception)
        {
            return HealthCheckResult.Unhealthy("Unable to verify kernel recovery epoch alignment.", exception);
        }
        catch (TimeoutException exception)
        {
            return HealthCheckResult.Unhealthy("Timed out verifying kernel recovery epoch alignment.", exception);
        }
    }
}
