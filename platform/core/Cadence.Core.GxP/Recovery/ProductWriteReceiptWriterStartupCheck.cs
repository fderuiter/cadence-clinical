using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Recovery;

using Microsoft.Extensions.Hosting;

namespace Cadence.Core.GxP.Recovery;

/// <summary>
/// Fail-closed startup guard refusing to boot a host outside <c>Development</c>/<c>Testing</c> that registers a
/// PostgreSQL <see cref="Persistence.GxPModuleDbContext"/> (via <c>AddGxPProductPostgres</c>) without an
/// <see cref="IProductWriteReceiptWriter"/> (typically supplied by <c>AddKernelPersistence</c>), preventing
/// silent omission of durable product write receipts (<c>CORE-NFR-704</c>).
/// </summary>
public sealed class ProductWriteReceiptWriterStartupCheck(
    IHostEnvironment environment,
    IEnumerable<IRecoverySchemaParticipant> schemaParticipants,
    IProductWriteReceiptWriter? receiptWriter = null) : IHostedLifecycleService
{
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
        if (environment.IsDevelopment() || environment.IsEnvironment("Testing") || receiptWriter is not null)
        {
            return;
        }

        string[] schemas = schemaParticipants
            .Select(static p => p.SchemaName)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(static s => s, StringComparer.Ordinal)
            .ToArray();
        if (schemas.Length > 0)
        {
            throw new InvalidOperationException(
                $"This host registers PostgreSQL GxP schemas ({string.Join(", ", schemas)}) without an " +
                "IProductWriteReceiptWriter. Register AddKernelPersistence(...) so every committed GxP product write " +
                "records a durable receipt in kernel.product_write_receipts (CORE-NFR-704).");
        }
    }
}
