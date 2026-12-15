using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Persistence.Commands;
using Cadence.Kernel.Trust;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Kernel.Persistence.Trust;

internal sealed partial class KernelAuthorityControlPlane
{
    internal static readonly TimeSpan RotationRetryGraceWindow = TimeSpan.FromSeconds(5);

    public async Task<KernelRefreshFamilyIssueResult> IssueRefreshFamilyAsync(
        TenantId tenantId,
        KernelIssueRefreshFamilyRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        DateTimeOffset now = clock.UtcNow;

        await using KernelDbContext db = await contexts.CreateLeasedAsync(tenantId, cancellationToken).ConfigureAwait(false);
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        string familyId = request.FamilyId.Trim();
        string actorId = request.ActorId.Trim();
        string clientId = request.ClientId?.Trim() ?? string.Empty;
        string sessionId = request.SessionId.Trim();
        DateTimeOffset authenticatedAt = request.AuthenticatedAt.ToUniversalTime();
        DateTimeOffset lastActivityAt = request.LastActivityAt.ToUniversalTime();
        DateTimeOffset expiresAt = request.ExpiresAt.ToUniversalTime();
        string tokenHash = request.InitialTokenHash.Trim();

        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO kernel.refresh_token_families
                (family_id, tenant_id, actor_id, client_id, session_id, is_privileged, has_mfa,
                 authenticated_at, last_activity_at, expires_at, current_generation, is_revoked, revoked_at, revocation_reason)
            VALUES
                ({familyId}, {tenantId.Value}, {actorId}, {clientId}, {sessionId}, {request.IsPrivileged}, {request.HasMfa},
                 {authenticatedAt}, {lastActivityAt}, {expiresAt}, {1}, {false}, {(DateTimeOffset?)null}, {(string?)null})
            """,
            cancellationToken).ConfigureAwait(false);

        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO kernel.refresh_token_generations
                (token_hash, tenant_id, family_id, generation, expires_at, is_consumed, consumed_at, created_at)
            VALUES
                ({tokenHash}, {tenantId.Value}, {familyId}, {1}, {expiresAt}, {false}, {(DateTimeOffset?)null}, {now})
            """,
            cancellationToken).ConfigureAwait(false);

        string sessionKey = $"sid:{sessionId}";
        await UpsertSessionActivityInTxAsync(db, tenantId, sessionKey, actorId, lastActivityAt, now, cancellationToken)
            .ConfigureAwait(false);

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new KernelRefreshFamilyIssueResult(familyId, 1, request.AccessTokenExpiresAt.ToUniversalTime(), expiresAt);
    }

    public async Task<KernelRefreshRotationResult> RotateRefreshTokenAsync(
        TenantId tenantId,
        string presentedTokenHash,
        string replacementTokenHash,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        if (tenantId.IsEmpty || string.IsNullOrWhiteSpace(presentedTokenHash) || string.IsNullOrWhiteSpace(replacementTokenHash))
        {
            return Denied(401, "INVALID_REFRESH_TOKEN", "Refresh token is required.");
        }

        string normHash = presentedTokenHash.Trim();
        string nextHash = replacementTokenHash.Trim();
        DateTimeOffset utcNow = now.ToUniversalTime();

        await using KernelDbContext db = await contexts.CreateLeasedAsync(tenantId, cancellationToken).ConfigureAwait(false);
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        RefreshTokenGenerationRecord? tokenRecord = await db.RefreshTokenGenerations
            .FromSql($"SELECT * FROM kernel.refresh_token_generations WHERE tenant_id = {tenantId.Value} AND token_hash = {normHash} FOR UPDATE")
            .AsNoTracking()
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (tokenRecord is null)
        {
            return Denied(401, "INVALID_REFRESH_TOKEN", "Refresh token is unknown or invalid.");
        }

        RefreshTokenFamilyRecord? family = await db.RefreshTokenFamilies
            .FromSql($"SELECT * FROM kernel.refresh_token_families WHERE tenant_id = {tenantId.Value} AND family_id = {tokenRecord.FamilyId} FOR UPDATE")
            .AsNoTracking()
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (family is null)
        {
            return Denied(401, "INVALID_REFRESH_TOKEN", "Refresh token family is unknown or invalid.");
        }

        if (tokenRecord.IsConsumed && !family.IsRevoked
            && tokenRecord.Generation == family.CurrentGeneration - 1
            && tokenRecord.ConsumedAt is { } consumedAt
            && utcNow >= consumedAt
            && (utcNow - consumedAt) <= RotationRetryGraceWindow)
        {
            RefreshTokenGenerationRecord? currentGen = await db.RefreshTokenGenerations
                .FromSql($"SELECT * FROM kernel.refresh_token_generations WHERE tenant_id = {tenantId.Value} AND family_id = {family.FamilyId} AND generation = {family.CurrentGeneration} FOR UPDATE")
                .AsNoTracking()
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);

            if (currentGen is not null
                && !currentGen.IsConsumed
                && string.Equals(currentGen.TokenHash, nextHash, StringComparison.Ordinal)
                && utcNow < family.ExpiresAt
                && utcNow < currentGen.ExpiresAt)
            {
                KernelRevocationCheckResult graceRevocation = await CheckRevocationCoreAsync(
                    db, tenantId, family.ActorId, family.SessionId, utcNow, family.AuthenticatedAt, cancellationToken)
                    .ConfigureAwait(false);
                if (!graceRevocation.IsRevoked)
                {
                    return new KernelRefreshRotationResult(
                        Succeeded: true,
                        StatusCode: 200,
                        FamilyId: family.FamilyId,
                        ActorId: family.ActorId,
                        ClientId: family.ClientId,
                        SessionId: family.SessionId,
                        Generation: family.CurrentGeneration,
                        AccessTokenExpiresAt: ComputeAccessExpiresAt(family, utcNow),
                        RefreshTokenExpiresAt: family.ExpiresAt);
                }
            }
        }

        if (tokenRecord.IsConsumed || family.IsRevoked)
        {
            AuditEntryRecord reuseAudit = await RevokeFamilyInTxAsync(
                db, tenantId, family, utcNow, "REFRESH_TOKEN_REUSE_DETECTED", family.ActorId, "REFRESH_TOKEN_REUSE_REVOKED", cancellationToken)
                .ConfigureAwait(false);
            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
            return new KernelRefreshRotationResult(
                Succeeded: false,
                StatusCode: 401,
                ErrorCode: "REFRESH_FAMILY_REVOKED",
                ErrorDetail: "Refresh credential reuse detected; the refresh family has been revoked and no replacement credential was issued.",
                FamilyId: family.FamilyId,
                ActorId: family.ActorId,
                ClientId: family.ClientId,
                SessionId: family.SessionId,
                AuditEntryId: reuseAudit.Id);
        }

        if (utcNow >= family.ExpiresAt || utcNow >= tokenRecord.ExpiresAt)
        {
            return Denied(401, "REFRESH_TOKEN_EXPIRED", "Refresh credential has expired.");
        }

        if (family.IsPrivileged)
        {
            if (!family.HasMfa)
            {
                return Denied(403, "PRIVILEGED_MFA_REQUIRED", "Privileged refresh requires verified MFA.");
            }

            if ((utcNow - family.AuthenticatedAt) >= MaxPrivilegedSessionDuration)
            {
                return Denied(401, "SESSION_ABSOLUTE_CEILING_EXCEEDED", "Refresh cannot extend a privileged session past 8 hours from authentication.");
            }

            string sessionKey = $"sid:{family.SessionId}";
            DateTimeOffset effectiveLastActivity = family.LastActivityAt;
            PrivilegedSessionActivityRecord? tracked = await db.PrivilegedSessionActivities.AsNoTracking()
                .FirstOrDefaultAsync(x => x.TenantId == tenantId && x.SessionKey == sessionKey, cancellationToken)
                .ConfigureAwait(false);
            if (tracked is not null
                && (!tracked.ClearedAt.HasValue || tracked.LastActivityAt > tracked.ClearedAt.Value)
                && tracked.LastActivityAt > effectiveLastActivity)
            {
                effectiveLastActivity = tracked.LastActivityAt;
            }

            if ((utcNow - effectiveLastActivity) >= MaxPrivilegedInactivity)
            {
                await ClearSessionActivityInTxAsync(db, tenantId, sessionKey, utcNow, cancellationToken).ConfigureAwait(false);
                await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
                return Denied(401, "SESSION_INACTIVITY_TIMEOUT", "Privileged session exceeded the 15-minute inactivity cut-off; new authentication is required.");
            }
        }

        KernelRevocationCheckResult revocation = await CheckRevocationCoreAsync(
            db, tenantId, family.ActorId, family.SessionId, utcNow, family.AuthenticatedAt, cancellationToken)
            .ConfigureAwait(false);
        if (revocation.IsRevoked)
        {
            AuditEntryRecord revAudit = await RevokeFamilyInTxAsync(
                db, tenantId, family, utcNow, revocation.Reason ?? "K.Authority.Revoked", family.ActorId, "REFRESH_FAMILY_REVOKED", cancellationToken)
                .ConfigureAwait(false);
            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
            return new KernelRefreshRotationResult(
                Succeeded: false,
                StatusCode: 403,
                ErrorCode: "K.Authority.Revoked",
                ErrorDetail: "Authority or session has been revoked.",
                FamilyId: family.FamilyId,
                ActorId: family.ActorId,
                SessionId: family.SessionId,
                AuditEntryId: revAudit.Id);
        }

        if (family.IsPrivileged)
        {
            IReadOnlyList<KernelGrantReadModel> grants = await trustReader
                .ListGrantsAsync(
                    tenantId,
                    new KernelGrantQuery(ValidAt: utcNow, KnownAt: utcNow, GranteeId: family.ActorId, IncludeInactive: false),
                    cancellationToken)
                .ConfigureAwait(false);
            if (!grants.Any(static g => g.InEffect && !g.Revoked))
            {
                AuditEntryRecord grantAudit = await RevokeFamilyInTxAsync(
                    db, tenantId, family, utcNow, "K.Authority.GrantRevoked", family.ActorId, "REFRESH_FAMILY_REVOKED", cancellationToken)
                    .ConfigureAwait(false);
                await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
                return new KernelRefreshRotationResult(
                    Succeeded: false,
                    StatusCode: 403,
                    ErrorCode: "K.Authority.GrantRevoked",
                    ErrorDetail: "Caller does not hold an active, non-revoked grant.",
                    FamilyId: family.FamilyId,
                    ActorId: family.ActorId,
                    SessionId: family.SessionId,
                    AuditEntryId: grantAudit.Id);
            }
        }

        int nextGeneration = family.CurrentGeneration + 1;
        await db.Database.ExecuteSqlAsync(
            $"""
            UPDATE kernel.refresh_token_generations
            SET is_consumed = true,
                consumed_at = {utcNow}
            WHERE tenant_id = {tenantId.Value} AND token_hash = {normHash}
            """,
            cancellationToken).ConfigureAwait(false);

        await db.Database.ExecuteSqlAsync(
            $"""
            UPDATE kernel.refresh_token_families
            SET current_generation = {nextGeneration},
                last_activity_at = {utcNow}
            WHERE tenant_id = {tenantId.Value} AND family_id = {family.FamilyId}
            """,
            cancellationToken).ConfigureAwait(false);

        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO kernel.refresh_token_generations
                (token_hash, tenant_id, family_id, generation, expires_at, is_consumed, consumed_at, created_at)
            VALUES
                ({nextHash}, {tenantId.Value}, {family.FamilyId}, {nextGeneration}, {family.ExpiresAt}, {false}, {(DateTimeOffset?)null}, {utcNow})
            """,
            cancellationToken).ConfigureAwait(false);

        DateTimeOffset accessExpiresAt = ComputeAccessExpiresAt(family, utcNow);

        await UpsertSessionActivityInTxAsync(db, tenantId, $"sid:{family.SessionId}", family.ActorId, utcNow, utcNow, cancellationToken)
            .ConfigureAwait(false);

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        return new KernelRefreshRotationResult(
            Succeeded: true,
            StatusCode: 200,
            FamilyId: family.FamilyId,
            ActorId: family.ActorId,
            ClientId: family.ClientId,
            SessionId: family.SessionId,
            Generation: nextGeneration,
            AccessTokenExpiresAt: accessExpiresAt,
            RefreshTokenExpiresAt: family.ExpiresAt);
    }

    public async Task<KernelRefreshRevokeResult> RevokeRefreshFamilyAsync(
        TenantId tenantId,
        string familyId,
        string? expectedActorId,
        DateTimeOffset revokedAt,
        string reason,
        string revokedBy,
        CancellationToken cancellationToken = default)
    {
        if (tenantId.IsEmpty || string.IsNullOrWhiteSpace(familyId))
        {
            return new KernelRefreshRevokeResult(false, 0, null, revokedAt.ToUniversalTime());
        }

        string normFamily = familyId.Trim();
        DateTimeOffset utcRevokedAt = revokedAt.ToUniversalTime();
        string normReason = string.IsNullOrWhiteSpace(reason) ? "USER_REVOKED" : reason.Trim();

        await using KernelDbContext db = await contexts.CreateLeasedAsync(tenantId, cancellationToken).ConfigureAwait(false);
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        RefreshTokenFamilyRecord? family = await db.RefreshTokenFamilies
            .FromSql($"SELECT * FROM kernel.refresh_token_families WHERE tenant_id = {tenantId.Value} AND family_id = {normFamily} FOR UPDATE")
            .AsNoTracking()
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (family is null
            || (!string.IsNullOrWhiteSpace(expectedActorId)
                && !string.Equals(family.ActorId, expectedActorId.Trim(), StringComparison.Ordinal)))
        {
            return new KernelRefreshRevokeResult(false, 0, null, utcRevokedAt);
        }

        string actorBy = string.IsNullOrWhiteSpace(revokedBy) ? family.ActorId : revokedBy.Trim();
        AuditEntryRecord audit = await RevokeFamilyInTxAsync(
            db, tenantId, family, utcRevokedAt, normReason, actorBy, "REFRESH_FAMILY_REVOKED", cancellationToken)
            .ConfigureAwait(false);

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new KernelRefreshRevokeResult(true, 1, audit.Id, utcRevokedAt, family.ActorId, family.SessionId);
    }

    public async Task<KernelRefreshRevokeResult> RevokeActorAsync(
        TenantId tenantId,
        string actorId,
        string? sessionId,
        DateTimeOffset revokedAt,
        string reason,
        string revokedBy,
        CancellationToken cancellationToken = default)
    {
        if (tenantId.IsEmpty || string.IsNullOrWhiteSpace(actorId))
        {
            return new KernelRefreshRevokeResult(false, 0, null, revokedAt.ToUniversalTime());
        }

        string normActor = actorId.Trim();
        string? normSession = string.IsNullOrWhiteSpace(sessionId) ? null : sessionId.Trim();
        DateTimeOffset utcRevokedAt = revokedAt.ToUniversalTime();
        string normReason = string.IsNullOrWhiteSpace(reason) ? "USER_LOGOUT" : reason.Trim();
        string actorBy = string.IsNullOrWhiteSpace(revokedBy) ? normActor : revokedBy.Trim();

        await using KernelDbContext db = await contexts.CreateLeasedAsync(tenantId, cancellationToken).ConfigureAwait(false);
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        int affectedFamilies = normSession is null
            ? await db.Database.ExecuteSqlAsync(
                $"""
                UPDATE kernel.refresh_token_families
                SET is_revoked = true,
                    revoked_at = COALESCE(revoked_at, {utcRevokedAt}),
                    revocation_reason = COALESCE(revocation_reason, {normReason})
                WHERE tenant_id = {tenantId.Value} AND actor_id = {normActor}
                """,
                cancellationToken).ConfigureAwait(false)
            : await db.Database.ExecuteSqlAsync(
                $"""
                UPDATE kernel.refresh_token_families
                SET is_revoked = true,
                    revoked_at = COALESCE(revoked_at, {utcRevokedAt}),
                    revocation_reason = COALESCE(revocation_reason, {normReason})
                WHERE tenant_id = {tenantId.Value} AND actor_id = {normActor} AND session_id = {normSession}
                """,
                cancellationToken).ConfigureAwait(false);

        string action = normSession is null ? "PRIVILEGED_ACTOR_LOGOUT_REVOKED" : "PRIVILEGED_SESSION_LOGOUT_REVOKED";
        string changes = JsonSerializer.Serialize(new
        {
            actor_id = normActor,
            session_id = normSession,
            revoked_family_count = affectedFamilies,
            revoked_at = utcRevokedAt,
            reason = normReason,
            revoked_by = actorBy,
        });

        AuditEntryRecord audit = await AppendAuditEntryAsync(
            db, tenantId, actorBy, action, "AuthoritySession", normSession ?? normActor, normReason, changes, utcRevokedAt, cancellationToken)
            .ConfigureAwait(false);

        await InsertAuthorityRevocationInTxAsync(
            db, Guid.CreateVersion7(), tenantId, normActor, normSession, utcRevokedAt, normReason, actorBy, audit.Id, cancellationToken)
            .ConfigureAwait(false);

        if (normSession is not null)
        {
            await ClearSessionActivityInTxAsync(db, tenantId, $"sid:{normSession}", utcRevokedAt, cancellationToken).ConfigureAwait(false);
        }

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        return new KernelRefreshRevokeResult(true, affectedFamilies, audit.Id, utcRevokedAt, normActor, normSession);
    }

    public async Task<bool> IsRefreshFamilyRevokedAsync(
        TenantId tenantId,
        string familyId,
        CancellationToken cancellationToken = default)
    {
        if (tenantId.IsEmpty || string.IsNullOrWhiteSpace(familyId))
        {
            return false;
        }

        string normFamily = familyId.Trim();
        await using KernelDbContext db = await contexts.CreateLeasedAsync(tenantId, cancellationToken).ConfigureAwait(false);
        return await db.RefreshTokenFamilies.AsNoTracking()
            .AnyAsync(f => f.TenantId == tenantId && f.FamilyId == normFamily && f.IsRevoked, cancellationToken)
            .ConfigureAwait(false);
    }

    private static async Task<AuditEntryRecord> RevokeFamilyInTxAsync(
        KernelDbContext db,
        TenantId tenantId,
        RefreshTokenFamilyRecord family,
        DateTimeOffset utcNow,
        string reason,
        string revokedBy,
        string auditAction,
        CancellationToken cancellationToken)
    {
        await db.Database.ExecuteSqlAsync(
            $"""
            UPDATE kernel.refresh_token_families
            SET is_revoked = true,
                revoked_at = COALESCE(revoked_at, {utcNow}),
                revocation_reason = COALESCE(revocation_reason, {reason})
            WHERE tenant_id = {tenantId.Value} AND family_id = {family.FamilyId}
            """,
            cancellationToken).ConfigureAwait(false);

        string changes = JsonSerializer.Serialize(new
        {
            family_id = family.FamilyId,
            actor_id = family.ActorId,
            session_id = family.SessionId,
            revoked_at = utcNow,
            reason,
            revoked_by = revokedBy,
        });

        AuditEntryRecord audit = await AppendAuditEntryAsync(
            db, tenantId, revokedBy, auditAction, "RefreshTokenFamily", family.FamilyId, reason, changes, utcNow, cancellationToken)
            .ConfigureAwait(false);

        await InsertAuthorityRevocationInTxAsync(
            db, Guid.CreateVersion7(), tenantId, family.ActorId, family.SessionId, utcNow, reason, revokedBy, audit.Id, cancellationToken)
            .ConfigureAwait(false);

        await ClearSessionActivityInTxAsync(db, tenantId, $"sid:{family.SessionId}", utcNow, cancellationToken).ConfigureAwait(false);
        return audit;
    }

    private static DateTimeOffset ComputeAccessExpiresAt(RefreshTokenFamilyRecord family, DateTimeOffset utcNow)
    {
        DateTimeOffset accessExpiresAt = utcNow.Add(MaxAccessTokenLifetime);
        if (family.IsPrivileged)
        {
            DateTimeOffset absoluteCeiling = family.AuthenticatedAt.Add(MaxPrivilegedSessionDuration);
            if (absoluteCeiling < accessExpiresAt)
            {
                accessExpiresAt = absoluteCeiling;
            }
        }

        return accessExpiresAt;
    }
}
