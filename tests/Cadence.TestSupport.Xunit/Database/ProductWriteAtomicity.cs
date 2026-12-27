using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Persistence;
using Cadence.Database;
using Cadence.Kernel.Security;

using Npgsql;

using Xunit;

namespace Cadence.TestSupport.Database;

/// <summary>One arranged product write, ready to run more than once with the same input.</summary>
/// <param name="Tenant">Tenant that owns every row the write creates. Use a fresh tenant for each arrangement.</param>
/// <param name="WriteAsync">
/// Runs the write in its own dependency-injection scope and returns the audit block hash the product stored or
/// returned with the record, or <see langword="null"/> when the record carries none.
/// </param>
/// <param name="ExpectedAuditEntries">Entries the write records, for a batch that audits each record on its own.</param>
public sealed record ArrangedProductWrite(
    ClinicalTenantId Tenant,
    Func<CancellationToken, Task<string?>> WriteAsync,
    int ExpectedAuditEntries = 1);

/// <summary>
/// Proves on real PostgreSQL that a product write and the Merkle audit entry describing it commit or roll back together.
/// </summary>
/// <remarks>
/// A write that saves its audit entry in a separate transaction reaches <see cref="GxPProductTransactionStage.BeforeSave"/>
/// once for the entry and once for the record, so failing every <c>BeforeSave</c> would hide the defect. The probe first
/// counts the saves of a successful run, then fails only the last one of an identical run.
/// </remarks>
public static class ProductWriteAtomicity
{
    /// <summary>
    /// Fails the write immediately before its last save and requires the whole schema to be unchanged, then runs the
    /// same write again and requires each <paramref name="auditAction"/> entry exactly once, matching the record.
    /// </summary>
    /// <param name="adminConnectionString">Superuser connection to the test database, so row-level security hides nothing.</param>
    /// <param name="schema">Product schema that holds the records and <c>audit_log_entries</c>.</param>
    /// <param name="auditAction">Audit action the write records.</param>
    /// <param name="arrangeAsync">Arranges a new write for a new tenant each time it is called.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public static async Task VerifyAsync(
        string adminConnectionString,
        string schema,
        string auditAction,
        Func<CancellationToken, Task<ArrangedProductWrite>> arrangeAsync,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(adminConnectionString);
        ModuleSchemaMigrator.ValidateSchemaName(schema);
        ArgumentException.ThrowIfNullOrWhiteSpace(auditAction);
        ArgumentNullException.ThrowIfNull(arrangeAsync);

        ArrangedProductWrite rehearsal = await arrangeAsync(cancellationToken).ConfigureAwait(false);
        var counter = new BeforeSaveInjector(failOnSave: null);
        using (GxPProductTransactionFaultInjectorAmbient.Push(counter))
        {
            await rehearsal.WriteAsync(cancellationToken).ConfigureAwait(false);
        }

        Assert.True(counter.Saves > 0, $"{auditAction} never reached the audited product write transaction.");

        ArrangedProductWrite write = await arrangeAsync(cancellationToken).ConfigureAwait(false);
        IReadOnlyList<string> before = await CaptureSchemaAsync(adminConnectionString, schema, cancellationToken).ConfigureAwait(false);

        using (GxPProductTransactionFaultInjectorAmbient.Push(new BeforeSaveInjector(counter.Saves)))
        {
            await Assert.ThrowsAsync<SimulatedSaveFaultException>(
                () => write.WriteAsync(cancellationToken)).ConfigureAwait(false);
        }

        IReadOnlyList<string> after = await CaptureSchemaAsync(adminConnectionString, schema, cancellationToken).ConfigureAwait(false);
        string[] changed = [.. after.Except(before, StringComparer.Ordinal)];
        Assert.True(
            changed.Length == 0,
            $"{auditAction} failed before its last save, but these {schema} tables still changed: {string.Join(", ", changed)}.");

        string? recordHash = await write.WriteAsync(cancellationToken).ConfigureAwait(false);
        IReadOnlyList<string> entryHashes = await ReadAuditBlockHashesAsync(
            adminConnectionString, schema, write.Tenant, auditAction, cancellationToken).ConfigureAwait(false);
        Assert.Equal(write.ExpectedAuditEntries, entryHashes.Count);
        if (recordHash is not null)
        {
            Assert.Contains(recordHash, entryHashes);
        }
    }

    /// <summary>
    /// Runs <see cref="VerifyAsync"/> for the e-signature side of a signed write: a failed write must leave no signature
    /// receipt and no <c>ESIGN</c> entry in the <c>core</c> schema and must not use up the caller's one-time signing
    /// code, so the retry with the same code succeeds.
    /// </summary>
    /// <remarks>
    /// Register the durable Core signature and audit stores in the host under test, as production does, and migrate the
    /// <c>core</c> schema, for example with <see cref="CoreGxPSchema.MigrateAsync"/>.
    /// </remarks>
    /// <param name="adminConnectionString">Superuser connection to the test database.</param>
    /// <param name="arrangeAsync">
    /// Arranges a new signed write for a new tenant each time it is called. <see cref="ArrangedProductWrite.ExpectedAuditEntries"/>
    /// counts every signature of that tenant, so add the signatures the arrangement itself makes.
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public static Task VerifySignedWriteAsync(
        string adminConnectionString,
        Func<CancellationToken, Task<ArrangedProductWrite>> arrangeAsync,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(arrangeAsync);

        return VerifyAsync(
            adminConnectionString,
            CoreAuditDbContext.CoreSchemaName,
            "ESIGN",
            async ct =>
            {
                ArrangedProductWrite write = await arrangeAsync(ct).ConfigureAwait(false);
                var signingCode = new RecordingSigningCode();
                return write with
                {
                    WriteAsync = async writeCt =>
                    {
                        using IDisposable lease = SigTokenTransactionAmbient.Push(signingCode);
                        try
                        {
                            await write.WriteAsync(writeCt).ConfigureAwait(false);
                        }
                        catch (SimulatedSaveFaultException)
                        {
                            Assert.False(signingCode.IsCommitted, "The failed write used up the one-time signing code.");
                            throw;
                        }

                        Assert.True(signingCode.IsCommitted, "The stored write must use up the one-time signing code.");
                        return null;
                    },
                };
            },
            cancellationToken);
    }

    private static async Task<IReadOnlyList<string>> CaptureSchemaAsync(
        string connectionString,
        string schema,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        var tables = new List<string>();
        await using (var list = new NpgsqlCommand(
            "SELECT table_name FROM information_schema.tables WHERE table_schema = @schema AND table_type = 'BASE TABLE' ORDER BY table_name;",
            connection))
        {
            list.Parameters.AddWithValue("schema", schema);
            await using NpgsqlDataReader reader = await list.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                tables.Add(reader.GetString(0));
            }
        }

        var captured = new List<string>(tables.Count);
        foreach (string table in tables)
        {
            await using var digest = new NpgsqlCommand(
                $"SELECT count(*), coalesce(sum(hashtextextended(t::text, 0)::numeric), 0)::text FROM \"{schema}\".\"{table}\" t;",
                connection);
            await using NpgsqlDataReader reader = await digest.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            captured.Add(string.Create(CultureInfo.InvariantCulture, $"{table} ({reader.GetInt64(0)} rows, digest {reader.GetString(1)})"));
        }

        return captured;
    }

    private static async Task<IReadOnlyList<string>> ReadAuditBlockHashesAsync(
        string connectionString,
        string schema,
        ClinicalTenantId tenant,
        string auditAction,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var query = new NpgsqlCommand(
            $"SELECT \"BlockHash\" FROM \"{schema}\".audit_log_entries WHERE tenant_id = @tenant AND \"Action\" = @action;",
            connection);
        query.Parameters.AddWithValue("tenant", tenant.Value);
        query.Parameters.AddWithValue("action", auditAction);

        var hashes = new List<string>();
        await using NpgsqlDataReader reader = await query.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            hashes.Add(reader.GetString(0));
        }

        return hashes;
    }

    private sealed class RecordingSigningCode : ISigTokenTransactionParticipant
    {
        public string TokenId { get; } = Guid.CreateVersion7().ToString("D");

        public bool IsCommitted { get; private set; }

        public Task EnlistBeforeCommitAsync(
            DbConnection connection,
            DbTransaction transaction,
            CancellationToken cancellationToken) => Task.CompletedTask;

        public void MarkCommitted() => IsCommitted = true;
    }

    private sealed class BeforeSaveInjector(int? failOnSave) : IGxPProductTransactionFaultInjector
    {
        public int Saves { get; private set; }

        public ValueTask OnStageAsync(GxPProductTransactionStage stage, CancellationToken cancellationToken = default)
        {
            if (stage == GxPProductTransactionStage.BeforeSave && ++Saves == failOnSave)
            {
                throw new SimulatedSaveFaultException();
            }

            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>Fault raised by <see cref="ProductWriteAtomicity"/> immediately before a product write saves.</summary>
public sealed class SimulatedSaveFaultException() : Exception("Simulated fault before the product write saved.");
