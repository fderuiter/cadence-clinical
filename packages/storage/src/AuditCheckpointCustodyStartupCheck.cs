using System;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Evidence;

using Microsoft.Extensions.Hosting;

namespace Cadence.Storage;

/// <summary>
/// Fail-closed startup guard refusing to boot outside <c>Development</c> and <c>Testing</c> when
/// <see cref="IAuditCheckpointCustodySink"/> is not backed by an independent durable external custody store
/// (such as <see cref="S3WormAuditCheckpointCustodySink"/>) (<c>PLAT-FEAT-703</c> Req 5).
/// </summary>
public sealed class AuditCheckpointCustodyStartupCheck(
    IAuditCheckpointCustodySink custodySink,
    IHostEnvironment environment) : IHostedLifecycleService
{
    private readonly IAuditCheckpointCustodySink _custodySink = custodySink ?? throw new ArgumentNullException(nameof(custodySink));
    private readonly IHostEnvironment _environment = environment ?? throw new ArgumentNullException(nameof(environment));

    /// <inheritdoc />
    public Task StartingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        Validate();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StartedAsync(CancellationToken cancellationToken) => StartAsync(cancellationToken);

    /// <inheritdoc />
    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private void Validate()
    {
        if (_environment.IsDevelopment() || _environment.IsEnvironment("Testing"))
        {
            return;
        }

        if (!_custodySink.IsIndependentDurableCustody)
        {
            throw new InvalidOperationException(
                $"Independent durable audit checkpoint custody is required outside Development and Testing " +
                $"(active provider: '{_custodySink.ProviderName}'). Configure " +
                $"{AuditCheckpointCustodyOptions.ProviderEnvironmentVariable} ('s3' or 'minio'), " +
                $"{AuditCheckpointCustodyOptions.BucketNameEnvironmentVariable}, and " +
                $"{AuditCheckpointCustodyOptions.RetentionDaysEnvironmentVariable} (>= {AuditCheckpointCustodyOptions.MinimumProductionRetentionDays} days).");
        }

        if (_custodySink is S3WormAuditCheckpointCustodySink wormSink)
        {
            wormSink.Options.Validate(requireProductionMinimums: true);
        }
    }
}
