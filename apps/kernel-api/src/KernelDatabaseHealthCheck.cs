using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Recovery;

using Microsoft.Extensions.Diagnostics.HealthChecks;

using Npgsql;

namespace Cadence.Kernel.Host;

/// <summary>
/// Readiness: the kernel database accepts a connection as the application role and this host's write-authority epoch
/// aligns with <c>kernel.recovery_epochs</c> (<c>CORE-FEAT-755</c>).
/// </summary>
internal sealed class KernelDatabaseHealthCheck(
    string connectionString,
    IKernelWriteAuthorityGuard? writeAuthorityGuard = null) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

            if (writeAuthorityGuard is not null)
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

            return HealthCheckResult.Healthy();
        }
        catch (NpgsqlException exception)
        {
            return HealthCheckResult.Unhealthy("The kernel database is unreachable.", exception);
        }
        catch (TimeoutException exception)
        {
            return HealthCheckResult.Unhealthy("The kernel database did not answer in time.", exception);
        }
    }
}
