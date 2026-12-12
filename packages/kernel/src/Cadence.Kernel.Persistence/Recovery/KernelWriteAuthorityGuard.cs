using System;
using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Persistence.Background;
using Cadence.Kernel.Recovery;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

using Npgsql;

namespace Cadence.Kernel.Persistence.Recovery;

/// <summary>
/// Enforces monotonic recovery-epoch write-authority fencing (<c>CORE-FEAT-755</c>). Every write transaction
/// validates that this host's <see cref="HostEpoch"/> matches the authoritative epoch in
/// <c>kernel.recovery_epochs</c> and binds <see cref="RecoveryEpochSql.WriterEpochSetting"/> for the PostgreSQL
/// trigger guard before any row is written.
/// </summary>
internal sealed class KernelWriteAuthorityGuard(KernelConnectionString connectionString) : IKernelWriteAuthorityGuard
{
    private const string ActiveEpochQuery = "SELECT COALESCE(MAX(epoch_number), 0) AS \"Value\" FROM kernel.recovery_epochs";
    private const string EnforceAndBindEpochSql =
        $"SELECT COALESCE((SELECT MAX(epoch_number) FROM kernel.recovery_epochs), 0) AS \"Value\" "
        + $"FROM (SELECT pg_catalog.set_config('{RecoveryEpochSql.WriterEpochSetting}', @writer_epoch, true)) AS _bind";

    private long _hostEpoch;

    /// <inheritdoc />
    public long HostEpoch => Interlocked.Read(ref _hostEpoch);

    /// <inheritdoc />
    public void SetHostEpoch(long epoch)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(epoch);
        Interlocked.Exchange(ref _hostEpoch, epoch);
    }

    /// <inheritdoc />
    public async Task<long> SyncWithDatabaseAsync(CancellationToken cancellationToken = default)
    {
        var active = await ReadActiveEpochDirectAsync(cancellationToken).ConfigureAwait(false);
        Interlocked.Exchange(ref _hostEpoch, active);
        return active;
    }

    /// <inheritdoc />
    public async Task<WriteAuthorityStatus> CheckAlignmentAsync(CancellationToken cancellationToken = default)
    {
        var active = await ReadActiveEpochDirectAsync(cancellationToken).ConfigureAwait(false);
        var host = HostEpoch;
        var aligned = active == 0 || host == active;
        var detail = aligned
            ? $"Host write epoch {host} is aligned with authoritative recovery epoch {active}."
            : $"Host write epoch {host} is fenced; authoritative recovery epoch is {active}.";
        return new WriteAuthorityStatus(aligned, host, active, detail);
    }

    /// <inheritdoc />
    public async Task EnforceOnTransactionAsync(
        DbConnection connection,
        DbTransaction transaction,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);

        var host = HostEpoch;
        var boundEpoch = host.ToString(CultureInfo.InvariantCulture);

        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        }

        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = EnforceAndBindEpochSql;
        var parameter = command.CreateParameter();
        parameter.ParameterName = "writer_epoch";
        parameter.Value = boundEpoch;
        command.Parameters.Add(parameter);

        var scalar = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        var active = Convert.ToInt64(scalar, CultureInfo.InvariantCulture);

        if (active > 0 && host != active)
        {
            throw new WriteAuthorityFencedException(host, active);
        }
    }

    /// <summary>
    /// Validates write authority inside an active <see cref="KernelDbContext"/> transaction and binds the
    /// transaction-local <c>cadence.writer_epoch</c> GUC so PostgreSQL's <c>BEFORE INSERT</c> trigger independently
    /// enforces epoch alignment on commit.
    /// </summary>
    internal async Task EnforceInTransactionAsync(KernelDbContext db, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        var connection = db.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
        {
            await db.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        }

        if (db.Database.CurrentTransaction is { } currentTx)
        {
            await EnforceOnTransactionAsync(connection, currentTx.GetDbTransaction(), cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        var host = HostEpoch;
        var boundEpoch = host.ToString(CultureInfo.InvariantCulture);
        await using var command = connection.CreateCommand();
        command.CommandText = EnforceAndBindEpochSql;
        var parameter = command.CreateParameter();
        parameter.ParameterName = "writer_epoch";
        parameter.Value = boundEpoch;
        command.Parameters.Add(parameter);

        var scalar = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        var active = Convert.ToInt64(scalar, CultureInfo.InvariantCulture);

        if (active > 0 && host != active)
        {
            throw new WriteAuthorityFencedException(host, active);
        }
    }

    private async Task<long> ReadActiveEpochDirectAsync(CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString.Value);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(ActiveEpochQuery, connection);
        var scalar = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToInt64(scalar, CultureInfo.InvariantCulture);
    }
}
