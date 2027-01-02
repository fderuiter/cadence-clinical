using System;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Persistence.Commands;
using Cadence.Kernel.Time;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Kernel.Persistence.Trust;

/// <summary>
/// Shared helper for control-plane stores (<see cref="KernelAuthorityControlPlane"/>,
/// <see cref="KernelAccountSecurityStore"/>) to append tamper-evident 21 CFR Part 11 Merkle audit entries
/// to <c>kernel.audit_entries</c> and advance <c>kernel.audit_chain_heads</c> inside an active database transaction.
/// </summary>
internal static class KernelControlPlaneAuditWriter
{
    public static async Task<AuditEntryRecord> AppendAsync(
        KernelDbContext db,
        TenantId tenantId,
        string actorId,
        string action,
        string aggregateType,
        string aggregateId,
        string reasonForChange,
        string changesJson,
        DateTimeOffset recordedAt,
        CancellationToken cancellationToken,
        long? aggregateVersion = null)
    {
        Guid tenantGuid = tenantId.Value;
        DateTimeOffset storedAt = KernelTimestamps.ToStoredPrecision(recordedAt);

        await db.Database.ExecuteSqlAsync(
            $"INSERT INTO kernel.audit_chain_heads (tenant_id, last_sequence, last_hash) VALUES ({tenantGuid}, 0, '') ON CONFLICT (tenant_id) DO NOTHING",
            cancellationToken).ConfigureAwait(false);
        AuditChainHead head = await db.AuditChainHeads
            .FromSql($"SELECT * FROM kernel.audit_chain_heads WHERE tenant_id = {tenantGuid} FOR UPDATE")
            .AsNoTracking()
            .SingleAsync(cancellationToken).ConfigureAwait(false);

        var link = new AuditEntryRecord
        {
            Id = Guid.CreateVersion7(),
            TenantId = tenantId,
            Sequence = head.LastSequence + 1,
            RecordedAt = storedAt,
            OccurredValid = storedAt,
            ActorId = actorId,
            Action = action,
            Outcome = "Committed",
            AggregateType = aggregateType,
            AggregateId = aggregateId,
            AggregateVersion = aggregateVersion,
            ReasonForChange = reasonForChange,
            ActivityId = Guid.CreateVersion7(),
            Changes = changesJson,
            PredecessorHash = head.LastHash,
            HashVersion = KernelAuditHash.EnvelopeV2,
        };
        link.Hash = KernelAuditHash.Compute(link);

        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO kernel.audit_entries
                (id, tenant_id, sequence, recorded_at, occurred_valid, actor_id, action, outcome,
                 aggregate_type, aggregate_id, aggregate_version, reason_for_change, activity_id,
                 delegated_client_id, changes, predecessor_hash, hash, hash_version)
            VALUES
                ({link.Id}, {tenantGuid}, {link.Sequence}, {link.RecordedAt}, {link.OccurredValid}, {link.ActorId},
                 {link.Action}, {link.Outcome}, {link.AggregateType}, {link.AggregateId}, {link.AggregateVersion},
                 {link.ReasonForChange}, {link.ActivityId}, {link.DelegatedClientId}, {link.Changes},
                 {link.PredecessorHash}, {link.Hash}, {link.HashVersion})
            """,
            cancellationToken).ConfigureAwait(false);

        await db.Database.ExecuteSqlAsync(
            $"""
            UPDATE kernel.audit_chain_heads
            SET last_sequence = {link.Sequence},
                last_hash = {link.Hash}
            WHERE tenant_id = {tenantGuid}
            """,
            cancellationToken).ConfigureAwait(false);

        return link;
    }
}
