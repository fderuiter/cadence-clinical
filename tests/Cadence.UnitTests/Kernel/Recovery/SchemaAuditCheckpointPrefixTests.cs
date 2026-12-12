using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain.Audit;
using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Recovery;
using Cadence.Database.Tenancy;
using Cadence.Kernel;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Recovery;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.UnitTests.Kernel.Recovery;

/// <summary>
/// Unit regression tests verifying that <see cref="PostgresGxPRecoverySchemaParticipant{TContext}"/> validates both
/// the signed Merkle root and latest block hash over the manifest-length prefix when reconciling equal or longer
/// recovery histories, while still validating the full audit chain.
/// </summary>
public sealed class SchemaAuditCheckpointPrefixTests
{
    private static readonly DateTime BaseTimestamp = new(2026, 12, 11, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task ReconcileSchemaAsync_LegitimateContinuation_PassesWhenPrefixMatchesAndFullChainIsValid()
    {
        var tenantId = TenantId.New();
        var e1 = CreateEntry("FolioCrf", "crf-1", "CREATE", BaseTimestamp, 1, """{"v":1}""", string.Empty);
        var e2 = CreateEntry("FolioCrf", "crf-1", "UPDATE", BaseTimestamp.AddSeconds(1), 2, """{"v":2}""", e1.BlockHash);
        var e3 = CreateEntry("FolioCrf", "crf-1", "UPDATE", BaseTimestamp.AddSeconds(2), 3, """{"v":3}""", e2.BlockHash);

        var expectedWatermark = BuildWatermark(tenantId, "folio", [e1, e2]);
        var result = await ReconcileInMemoryAsync(tenantId, "folio", [e1, e2, e3], expectedWatermark);

        result.Summary.AuditChainIntact.Should().BeTrue();
        result.Summary.DiscrepancyCount.Should().Be(0);
        result.Summary.AuditEntriesChecked.Should().Be(3);
        result.BlockingReasons.Should().BeEmpty();
    }

    [Fact]
    public async Task ReconcileSchemaAsync_AlternateLongerValidChain_FailsClosedOnCheckpointPrefixMismatch()
    {
        var tenantId = TenantId.New();
        var e1 = CreateEntry("FolioCrf", "crf-1", "CREATE", BaseTimestamp, 1, """{"v":1}""", string.Empty);
        var e2 = CreateEntry("FolioCrf", "crf-1", "UPDATE", BaseTimestamp.AddSeconds(1), 2, """{"v":2}""", e1.BlockHash);
        var expectedWatermark = BuildWatermark(tenantId, "folio", [e1, e2]);

        var f1 = CreateEntry("FolioCrf", "crf-alt", "CREATE", BaseTimestamp, 1, """{"alt":1}""", string.Empty);
        var f2 = CreateEntry("FolioCrf", "crf-alt", "UPDATE", BaseTimestamp.AddSeconds(1), 2, """{"alt":2}""", f1.BlockHash);
        var f3 = CreateEntry("FolioCrf", "crf-alt", "UPDATE", BaseTimestamp.AddSeconds(2), 3, """{"alt":3}""", f2.BlockHash);

        var result = await ReconcileInMemoryAsync(tenantId, "folio", [f1, f2, f3], expectedWatermark);

        result.Summary.AuditChainIntact.Should().BeFalse();
        result.Summary.DiscrepancyCount.Should().Be(1);
        result.BlockingReasons.Should().ContainSingle(r => r.Contains("prefix (first 2 of 3 entries)", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ReconcileSchemaAsync_LongerChainWithCorruptedTail_StillFailsFullChainValidation()
    {
        var tenantId = TenantId.New();
        var e1 = CreateEntry("FolioCrf", "crf-1", "CREATE", BaseTimestamp, 1, """{"v":1}""", string.Empty);
        var e2 = CreateEntry("FolioCrf", "crf-1", "UPDATE", BaseTimestamp.AddSeconds(1), 2, """{"v":2}""", e1.BlockHash);
        var e3 = CreateEntry("FolioCrf", "crf-1", "UPDATE", BaseTimestamp.AddSeconds(2), 3, """{"v":3}""", e2.BlockHash);
        var tamperedE3 = new AuditLogEntry
        {
            Id = e3.Id,
            EntityName = e3.EntityName,
            EntityId = e3.EntityId,
            Action = e3.Action,
            Timestamp = e3.Timestamp,
            UserId = e3.UserId,
            ReasonForChange = e3.ReasonForChange,
            VersionIndex = e3.VersionIndex,
            ChangesJson = """{"v":999}""",
            PredecessorHash = e3.PredecessorHash,
            BlockHash = e3.BlockHash,
        };

        var expectedWatermark = BuildWatermark(tenantId, "folio", [e1, e2]);
        var result = await ReconcileInMemoryAsync(tenantId, "folio", [e1, e2, tamperedE3], expectedWatermark);

        result.Summary.AuditChainIntact.Should().BeFalse();
        result.Summary.DiscrepancyCount.Should().BeGreaterThan(0);
        result.BlockingReasons.Should().NotBeEmpty();
    }

    [Fact]
    public async Task ReconcileSchemaAsync_LongerChainWithMismatchedLatestHashOrMerkleRoot_FailsClosed()
    {
        var tenantId = TenantId.New();
        var e1 = CreateEntry("FolioCrf", "crf-1", "CREATE", BaseTimestamp, 1, """{"v":1}""", string.Empty);
        var e2 = CreateEntry("FolioCrf", "crf-1", "UPDATE", BaseTimestamp.AddSeconds(1), 2, """{"v":2}""", e1.BlockHash);
        var e3 = CreateEntry("FolioCrf", "crf-1", "UPDATE", BaseTimestamp.AddSeconds(2), 3, """{"v":3}""", e2.BlockHash);
        var validWatermark = BuildWatermark(tenantId, "folio", [e1, e2]);

        var badLatest = await ReconcileInMemoryAsync(
            tenantId,
            "folio",
            [e1, e2, e3],
            validWatermark with { LatestBlockHash = new string('0', 64) });
        badLatest.Summary.AuditChainIntact.Should().BeFalse();
        badLatest.BlockingReasons.Should().ContainSingle(r => r.Contains("prefix (first 2 of 3 entries)", StringComparison.Ordinal));

        var badMerkle = await ReconcileInMemoryAsync(
            tenantId,
            "folio",
            [e1, e2, e3],
            validWatermark with { SchemaMerkleRootSha256 = new string('f', 64) });
        badMerkle.Summary.AuditChainIntact.Should().BeFalse();
        badMerkle.BlockingReasons.Should().ContainSingle(r => r.Contains("prefix (first 2 of 3 entries)", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ReconcileSchemaAsync_EmptyWatermarkContinuedLegitimately_PassesAndRejectsForgedEmptyWatermark()
    {
        var tenantId = TenantId.New();
        var e1 = CreateEntry("FolioCrf", "crf-1", "CREATE", BaseTimestamp, 1, """{"v":1}""", string.Empty);

        var validEmpty = new SchemaAuditWatermark(tenantId, "folio", 0, Rfc6962MerkleTree.EmptyRootHash, null);
        var ok = await ReconcileInMemoryAsync(tenantId, "folio", [e1], validEmpty);
        ok.Summary.AuditChainIntact.Should().BeTrue();
        ok.BlockingReasons.Should().BeEmpty();

        var forgedEmpty = new SchemaAuditWatermark(tenantId, "folio", 0, Rfc6962MerkleTree.EmptyRootHash, e1.BlockHash);
        var blocked = await ReconcileInMemoryAsync(tenantId, "folio", [e1], forgedEmpty);
        blocked.Summary.AuditChainIntact.Should().BeFalse();
        blocked.BlockingReasons.Should().ContainSingle(r => r.Contains("prefix (first 0 of 1 entries)", StringComparison.Ordinal));
    }

    private static async Task<RecoverySchemaReconciliationResult> ReconcileInMemoryAsync(
        TenantId tenantId,
        string schemaName,
        IReadOnlyList<AuditLogEntry> candidateRows,
        SchemaAuditWatermark expectedWatermark)
    {
        string dbName = $"checkpoint-prefix-{Guid.NewGuid():N}";
        var services = new ServiceCollection();
        services.AddDbContext<InMemoryGxPAuditDbContext>(o => o.UseInMemoryDatabase(dbName));
        using ServiceProvider provider = services.BuildServiceProvider();

        using (IServiceScope seedScope = provider.CreateScope())
        {
            var db = seedScope.ServiceProvider.GetRequiredService<InMemoryGxPAuditDbContext>();
            var clinicalTenant = new ClinicalTenantId(tenantId.Value);
            foreach (AuditLogEntry row in candidateRows)
            {
                db.AuditLogEntries.Add(row);
                db.Entry(row).Property<ClinicalTenantId>(StandaloneTenantModelExtensions.TenantPropertyName).CurrentValue = clinicalTenant;
            }

            await db.SaveChangesAsync(CancellationToken.None);
        }

        var participant = new PostgresGxPRecoverySchemaParticipant<InMemoryGxPAuditDbContext>(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new GxPProductAuditSchema<InMemoryGxPAuditDbContext>(schemaName));
        var caller = new RecoveryCallerContext(
            Actor.Person("qa@cadence.test"),
            new HashSet<string>(StringComparer.Ordinal) { RecoveryCapabilities.ReconcileCandidate },
            new HashSet<TenantId> { tenantId });

        return await participant.ReconcileSchemaAsync(
            caller,
            tenantId,
            expectedWatermark,
            null,
            [],
            CancellationToken.None);
    }

    private static SchemaAuditWatermark BuildWatermark(TenantId tenantId, string schemaName, IReadOnlyList<AuditLogEntry> rows)
    {
        var outcome = GxPAuditChainVerifier.VerifyRows(rows);
        outcome.Result.IsValid.Should().BeTrue();
        string root = Rfc6962MerkleTree.ComputeRoot(outcome.OrderedBlockHashes);
        return new SchemaAuditWatermark(tenantId, schemaName, rows.Count, root, outcome.OrderedBlockHashes[^1]);
    }

    private static AuditLogEntry CreateEntry(
        string entityName,
        string entityId,
        string action,
        DateTime timestampUtc,
        long versionIndex,
        string changesJson,
        string predecessorHash)
    {
        DateTime normalized = AuditLogEntry.NormalizeTimestamp(timestampUtc);
        return new AuditLogEntry
        {
            Id = Guid.CreateVersion7(),
            EntityName = entityName,
            EntityId = entityId,
            Action = action,
            Timestamp = normalized,
            UserId = "qa@cadence.test",
            ReasonForChange = "Checkpoint prefix test",
            VersionIndex = versionIndex,
            ChangesJson = changesJson,
            PredecessorHash = predecessorHash,
            BlockHash = AuditLogEntry.ComputeBlockHash(
                entityName,
                entityId,
                action,
                normalized,
                "qa@cadence.test",
                versionIndex,
                changesJson,
                predecessorHash),
        };
    }

    private sealed class InMemoryGxPAuditDbContext(DbContextOptions<InMemoryGxPAuditDbContext> options)
        : GxPModuleDbContext(options, "folio");
}
