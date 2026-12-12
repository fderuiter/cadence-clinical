using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Database;
using Cadence.Kernel.Persistence.Recovery;

using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using Npgsql;

namespace Cadence.Platform.Host;

/// <summary>
/// Readiness gate verifying that every governed Core and GxP product table currently present in PostgreSQL
/// has an enabled <c>KF001</c> write-authority epoch fencing trigger installed (<c>CORE-NFR-704</c>).
/// </summary>
public sealed class MultiSchemaFencingHealthCheck(
    Func<CancellationToken, Task<IReadOnlyList<string>>> findUnfencedTables) : IHealthCheck
{
    public MultiSchemaFencingHealthCheck(string connectionString)
        : this(ct => MultiSchemaRecoveryFencingSql.FindUnfencedGovernedTablesAsync(connectionString, ct))
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
    }

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            IReadOnlyList<string> missing = await findUnfencedTables(cancellationToken).ConfigureAwait(false);
            var data = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["unfenced_table_count"] = missing.Count,
                ["unfenced_tables"] = missing,
            };

            return missing.Count == 0
                ? HealthCheckResult.Healthy(
                    "All present governed Core and product tables have active write-authority fencing triggers.",
                    data)
                : HealthCheckResult.Unhealthy(
                    $"Missing or disabled write-authority fencing triggers on {missing.Count} governed table(s): {string.Join(", ", missing)}.",
                    data: data);
        }
        catch (NpgsqlException exception)
        {
            return HealthCheckResult.Unhealthy("Unable to verify multi-schema write-authority fencing triggers.", exception);
        }
        catch (TimeoutException exception)
        {
            return HealthCheckResult.Unhealthy("Timed out verifying multi-schema write-authority fencing triggers.", exception);
        }
    }
}

/// <summary>
/// Re-applies idempotent multi-schema <c>KF001</c> write-authority fencing triggers during host startup
/// after all <see cref="CadenceMigrationHostedService{TContext}.StartingAsync"/> migrations have completed.
/// </summary>
internal sealed partial class MultiSchemaFencingStartupService(
    string connectionString,
    ILogger<MultiSchemaFencingStartupService> logger) : IHostedLifecycleService
{
    [LoggerMessage(EventId = 2010, Level = LogLevel.Information, Message = "Ensuring multi-schema write-authority fencing triggers across governed tables")]
    private static partial void LogEnsuring(ILogger logger);

    public Task StartingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        LogEnsuring(logger);
        await MultiSchemaRecoveryFencingSql
            .EnsureInstalledAsync(connectionString, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
    }

    public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
