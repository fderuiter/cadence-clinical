using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Persistence.Commands;
using Cadence.Kernel.Persistence.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Kernel.Persistence.Trust;

/// <summary>
/// PostgreSQL-backed <see cref="IKernelAuthorityControlPlane"/> persisting privileged session watermarks,
/// durable actor/session revocations, refresh-token families with atomic rotation and reuse-triggered
/// full-family revocation, and tamper-evident 21 CFR Part 11 Merkle audit entries in the <c>kernel</c> schema
/// under forced PostgreSQL Tenant RLS (CORE-NFR-703).
/// </summary>
internal sealed partial class KernelAuthorityControlPlane(
    KernelTenantDbContextFactory contexts,
    IKernelTrustReader trustReader,
    IClock clock) : IKernelAuthorityControlPlane
{
    private static readonly TimeSpan MaxAccessTokenLifetime = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan MaxPrivilegedInactivity = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan MaxPrivilegedSessionDuration = TimeSpan.FromHours(8);

    public async Task<DateTimeOffset?> GetSessionActivityAsync(
        TenantId tenantId,
        string sessionKey,
        CancellationToken cancellationToken = default)
    {
        if (tenantId.IsEmpty || string.IsNullOrWhiteSpace(sessionKey))
        {
            return null;
        }

        string normKey = sessionKey.Trim();
        await using KernelDbContext db = await contexts.CreateLeasedAsync(tenantId, cancellationToken).ConfigureAwait(false);
        PrivilegedSessionActivityRecord? row = await db.PrivilegedSessionActivities.AsNoTracking()
            .FirstOrDefaultAsync(x => x.TenantId == tenantId && x.SessionKey == normKey, cancellationToken)
            .ConfigureAwait(false);

        if (row is null || (row.ClearedAt.HasValue && row.ClearedAt.Value >= row.LastActivityAt))
        {
            return null;
        }

        return row.LastActivityAt;
    }

    public async Task RecordSessionActivityAsync(
        TenantId tenantId,
        string sessionKey,
        string actorId,
        DateTimeOffset activityAt,
        CancellationToken cancellationToken = default)
    {
        if (tenantId.IsEmpty || string.IsNullOrWhiteSpace(sessionKey))
        {
            return;
        }

        string normKey = sessionKey.Trim();
        string normActor = string.IsNullOrWhiteSpace(actorId) ? "unknown" : actorId.Trim();
        DateTimeOffset utcAt = activityAt.ToUniversalTime();
        DateTimeOffset now = clock.UtcNow;

        await using KernelDbContext db = await contexts.CreateLeasedAsync(tenantId, cancellationToken).ConfigureAwait(false);
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO kernel.privileged_session_activities (tenant_id, session_key, actor_id, last_activity_at, cleared_at, updated_at)
            VALUES ({tenantId.Value}, {normKey}, {normActor}, {utcAt}, NULL, {now})
            ON CONFLICT (tenant_id, session_key)
            DO UPDATE SET
                actor_id = EXCLUDED.actor_id,
                last_activity_at = GREATEST(kernel.privileged_session_activities.last_activity_at, EXCLUDED.last_activity_at),
                cleared_at = CASE
                    WHEN kernel.privileged_session_activities.cleared_at IS NOT NULL
                         AND EXCLUDED.last_activity_at > kernel.privileged_session_activities.cleared_at
                    THEN NULL
                    ELSE kernel.privileged_session_activities.cleared_at
                END,
                updated_at = EXCLUDED.updated_at
            """,
            cancellationToken).ConfigureAwait(false);
    }

    public async Task ClearSessionActivityAsync(
        TenantId tenantId,
        string sessionKey,
        DateTimeOffset clearedAt,
        CancellationToken cancellationToken = default)
    {
        if (tenantId.IsEmpty || string.IsNullOrWhiteSpace(sessionKey))
        {
            return;
        }

        string normKey = sessionKey.Trim();
        DateTimeOffset utcCleared = clearedAt.ToUniversalTime();
        DateTimeOffset now = clock.UtcNow;

        await using KernelDbContext db = await contexts.CreateLeasedAsync(tenantId, cancellationToken).ConfigureAwait(false);
        await db.Database.ExecuteSqlAsync(
            $"""
            UPDATE kernel.privileged_session_activities
            SET cleared_at = GREATEST(COALESCE(cleared_at, {utcCleared}), {utcCleared}),
                updated_at = {now}
            WHERE tenant_id = {tenantId.Value} AND session_key = {normKey}
            """,
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<KernelRevocationCheckResult> CheckRevocationAsync(
        TenantId tenantId,
        string actorId,
        string? sessionId,
        DateTimeOffset now,
        DateTimeOffset? authenticatedAt = null,
        CancellationToken cancellationToken = default)
    {
        if (tenantId.IsEmpty || string.IsNullOrWhiteSpace(actorId))
        {
            return new KernelRevocationCheckResult(false, null, null, null);
        }

        string normActor = actorId.Trim();
        string? normSession = string.IsNullOrWhiteSpace(sessionId) ? null : sessionId.Trim();
        DateTimeOffset utcNow = now.ToUniversalTime();

        await using KernelDbContext db = await contexts.CreateLeasedAsync(tenantId, cancellationToken).ConfigureAwait(false);
        return await CheckRevocationCoreAsync(db, tenantId, normActor, normSession, utcNow, authenticatedAt, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<KernelRevocationRecordResult> RecordRevocationAsync(
        TenantId tenantId,
        string actorId,
        string? sessionId,
        DateTimeOffset revokedAt,
        string reason,
        string revokedBy,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actorId);
        string normActor = actorId.Trim();
        string? normSession = string.IsNullOrWhiteSpace(sessionId) ? null : sessionId.Trim();
        string normReason = string.IsNullOrWhiteSpace(reason) ? "REVOKED" : reason.Trim();
        string normBy = string.IsNullOrWhiteSpace(revokedBy) ? normActor : revokedBy.Trim();
        DateTimeOffset utcRevokedAt = revokedAt.ToUniversalTime();

        await using KernelDbContext db = await contexts.CreateLeasedAsync(tenantId, cancellationToken).ConfigureAwait(false);
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        string action = normSession is null ? "AUTHORITY_ACTOR_REVOKED" : "AUTHORITY_SESSION_REVOKED";
        string changes = JsonSerializer.Serialize(new
        {
            actor_id = normActor,
            session_id = normSession,
            revoked_at = utcRevokedAt,
            reason = normReason,
            revoked_by = normBy,
        });

        AuditEntryRecord audit = await AppendAuditEntryAsync(
            db,
            tenantId,
            normBy,
            action,
            "AuthoritySession",
            normSession ?? normActor,
            normReason,
            changes,
            utcRevokedAt,
            cancellationToken).ConfigureAwait(false);

        Guid revocationId = Guid.CreateVersion7();
        await InsertAuthorityRevocationInTxAsync(
            db, revocationId, tenantId, normActor, normSession, utcRevokedAt, normReason, normBy, audit.Id, cancellationToken)
            .ConfigureAwait(false);

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        return new KernelRevocationRecordResult(revocationId, audit.Id, audit.Hash, utcRevokedAt);
    }

    private static Task InsertAuthorityRevocationInTxAsync(
        KernelDbContext db,
        Guid revocationId,
        TenantId tenantId,
        string actorId,
        string? sessionId,
        DateTimeOffset revokedAt,
        string reason,
        string revokedBy,
        Guid auditEntryId,
        CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO kernel.authority_revocations
                (id, tenant_id, actor_id, session_id, revoked_at, reason, revoked_by, audit_entry_id)
            VALUES
                ({revocationId}, {tenantId.Value}, {actorId}, {sessionId}, {revokedAt}, {reason}, {revokedBy}, {auditEntryId})
            """,
            cancellationToken);

    private static async Task<KernelRevocationCheckResult> CheckRevocationCoreAsync(
        KernelDbContext db,
        TenantId tenantId,
        string normActor,
        string? normSession,
        DateTimeOffset utcNow,
        DateTimeOffset? authenticatedAt,
        CancellationToken cancellationToken)
    {
        if (normSession is not null)
        {
            AuthorityRevocationRecord? sessionRev = await db.AuthorityRevocations.AsNoTracking()
                .Where(r => r.TenantId == tenantId && r.SessionId == normSession && r.RevokedAt <= utcNow)
                .OrderByDescending(r => r.RevokedAt)
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);
            if (sessionRev is not null)
            {
                return new KernelRevocationCheckResult(true, sessionRev.RevokedAt, sessionRev.Reason, "session");
            }
        }

        AuthorityRevocationRecord? actorRev = await db.AuthorityRevocations.AsNoTracking()
            .Where(r => r.TenantId == tenantId && r.ActorId == normActor && r.SessionId == null && r.RevokedAt <= utcNow)
            .OrderByDescending(r => r.RevokedAt)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (actorRev is not null
            && (!authenticatedAt.HasValue || authenticatedAt.Value.ToUniversalTime() <= actorRev.RevokedAt))
        {
            return new KernelRevocationCheckResult(true, actorRev.RevokedAt, actorRev.Reason, "actor");
        }

        return new KernelRevocationCheckResult(false, null, null, null);
    }

    private static async Task<AuditEntryRecord> AppendAuditEntryAsync(
        KernelDbContext db,
        TenantId tenantId,
        string actorId,
        string action,
        string aggregateType,
        string aggregateId,
        string reasonForChange,
        string changesJson,
        DateTimeOffset recordedAt,
        CancellationToken cancellationToken)
    {
        Guid tenantGuid = tenantId.Value;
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
            RecordedAt = recordedAt,
            OccurredValid = recordedAt,
            ActorId = actorId,
            Action = action,
            Outcome = "Committed",
            AggregateType = aggregateType,
            AggregateId = aggregateId,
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

    private static Task UpsertSessionActivityInTxAsync(
        KernelDbContext db,
        TenantId tenantId,
        string sessionKey,
        string actorId,
        DateTimeOffset activityAt,
        DateTimeOffset now,
        CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO kernel.privileged_session_activities (tenant_id, session_key, actor_id, last_activity_at, cleared_at, updated_at)
            VALUES ({tenantId.Value}, {sessionKey}, {actorId}, {activityAt}, NULL, {now})
            ON CONFLICT (tenant_id, session_key)
            DO UPDATE SET
                actor_id = EXCLUDED.actor_id,
                last_activity_at = GREATEST(kernel.privileged_session_activities.last_activity_at, EXCLUDED.last_activity_at),
                cleared_at = NULL,
                updated_at = EXCLUDED.updated_at
            """,
            cancellationToken);

    private static Task ClearSessionActivityInTxAsync(
        KernelDbContext db,
        TenantId tenantId,
        string sessionKey,
        DateTimeOffset clearedAt,
        CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync(
            $"""
            UPDATE kernel.privileged_session_activities
            SET cleared_at = GREATEST(COALESCE(cleared_at, {clearedAt}), {clearedAt}),
                updated_at = {clearedAt}
            WHERE tenant_id = {tenantId.Value} AND session_key = {sessionKey}
            """,
            cancellationToken);

    private static KernelRefreshRotationResult Denied(int statusCode, string code, string detail) =>
        new(false, statusCode, code, detail);
}
