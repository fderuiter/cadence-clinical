using System;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Identity;
using Cadence.Kernel.Persistence.Tenancy;
using Cadence.Kernel.Time;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Kernel.Persistence.Trust;

/// <summary>
/// PostgreSQL-backed <see cref="IAccountSecurityStore"/> persisting <c>kernel.account_security_records</c>
/// under forced PostgreSQL Tenant Row-Level Security (<c>WORK-FEAT-768</c>–<c>WORK-FEAT-771</c>), following the
/// same parameterized control-plane SQL pattern as <see cref="KernelAuthorityControlPlane"/>.
/// </summary>
internal sealed class KernelAccountSecurityStore(
    KernelTenantDbContextFactory contexts,
    IClock clock) : IAccountSecurityStore
{
    public async Task<AccountSecurityRecord?> FindAsync(TenantId tenantId, Guid accountId, CancellationToken ct)
    {
        if (tenantId.IsEmpty || accountId == Guid.Empty)
        {
            return null;
        }

        await using KernelDbContext db = await contexts.CreateLeasedAsync(tenantId, ct).ConfigureAwait(false);
        AccountSecurityEntityRecord? row = await db.AccountSecurityRecords.AsNoTracking()
            .FirstOrDefaultAsync(x => x.TenantId == tenantId && x.AccountId == accountId, ct)
            .ConfigureAwait(false);

        return row is null ? null : MapToDomain(row);
    }

    public async Task SaveAsync(AccountSecurityRecord record, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);

        DateTimeOffset now = clock.UtcNow;
        DateTimeOffset createdAt = record.CreatedAtUtc == DateTimeOffset.UnixEpoch ? now : record.CreatedAtUtc;
        Guid? roleGuid = record.RoleId is { IsEmpty: false } r ? r.Value : null;

        await using KernelDbContext db = await contexts.CreateLeasedAsync(record.TenantId, ct).ConfigureAwait(false);
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO kernel.account_security_records (
                account_id, tenant_id, stored_role, role_id, username, email,
                is_locked, failed_attempt_count, locked_until_utc, lockout_window_seconds,
                security_revision, security_counter_value, created_at_utc, created_by,
                last_unlocked_at, last_unlocked_by, updated_at_utc
            )
            VALUES (
                {record.AccountId}, {record.TenantId.Value}, {record.StoredRole}, {roleGuid}, {record.Username}, {record.Email},
                {record.IsLocked}, {record.FailedAttemptCount}, {record.LockedUntilUtc}, {record.LockoutWindowSeconds},
                {record.SecurityRevision}, {record.SecurityCounterValue}, {createdAt}, {record.CreatedBy},
                {record.LastUnlockedAt}, {record.LastUnlockedBy}, {now}
            )
            ON CONFLICT (account_id)
            DO UPDATE SET
                is_locked = EXCLUDED.is_locked,
                failed_attempt_count = EXCLUDED.failed_attempt_count,
                locked_until_utc = EXCLUDED.locked_until_utc,
                lockout_window_seconds = EXCLUDED.lockout_window_seconds,
                security_revision = EXCLUDED.security_revision,
                security_counter_value = EXCLUDED.security_counter_value,
                last_unlocked_at = EXCLUDED.last_unlocked_at,
                last_unlocked_by = EXCLUDED.last_unlocked_by,
                updated_at_utc = EXCLUDED.updated_at_utc
            """,
            ct).ConfigureAwait(false);
    }

    public async Task<bool> CreateAccountWithRoleAtomicAsync(
        AccountSecurityRecord record,
        RoleId? roleId,
        string actorId,
        DateTimeOffset recordedAt,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        _ = actorId;

        await using KernelDbContext db = await contexts.CreateLeasedAsync(record.TenantId, ct).ConfigureAwait(false);
        await using var transaction = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);

        if (roleId is { IsEmpty: false } expectedRoleId)
        {
            bool roleExists = await db.Roles.AsNoTracking()
                .AnyAsync(r => r.TenantId == record.TenantId && r.Id == expectedRoleId, ct)
                .ConfigureAwait(false);
            if (!roleExists)
            {
                await transaction.RollbackAsync(ct).ConfigureAwait(false);
                return false;
            }
        }

        DateTimeOffset createdAt = record.CreatedAtUtc == DateTimeOffset.UnixEpoch ? recordedAt : record.CreatedAtUtc;
        Guid? roleGuid = record.RoleId is { IsEmpty: false } r ? r.Value : null;

        int affected = await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO kernel.account_security_records (
                account_id, tenant_id, stored_role, role_id, username, email,
                is_locked, failed_attempt_count, locked_until_utc, lockout_window_seconds,
                security_revision, security_counter_value, created_at_utc, created_by,
                last_unlocked_at, last_unlocked_by, updated_at_utc
            )
            VALUES (
                {record.AccountId}, {record.TenantId.Value}, {record.StoredRole}, {roleGuid}, {record.Username}, {record.Email},
                {record.IsLocked}, {record.FailedAttemptCount}, {record.LockedUntilUtc}, {record.LockoutWindowSeconds},
                {record.SecurityRevision}, {record.SecurityCounterValue}, {createdAt}, {record.CreatedBy},
                {record.LastUnlockedAt}, {record.LastUnlockedBy}, {recordedAt}
            )
            ON CONFLICT (account_id) DO NOTHING
            """,
            ct).ConfigureAwait(false);

        if (affected == 0)
        {
            await transaction.RollbackAsync(ct).ConfigureAwait(false);
            return false;
        }

        await transaction.CommitAsync(ct).ConfigureAwait(false);
        return true;
    }

    private static AccountSecurityRecord MapToDomain(AccountSecurityEntityRecord row) =>
        new(
            row.AccountId,
            row.TenantId,
            row.StoredRole,
            row.IsLocked,
            row.FailedAttemptCount,
            row.SecurityRevision,
            row.SecurityCounterValue,
            row.LockedUntilUtc,
            row.LockoutWindowSeconds,
            row.RoleId,
            row.Username,
            row.Email,
            row.CreatedAtUtc,
            row.CreatedBy,
            row.LastUnlockedAt,
            row.LastUnlockedBy);
}
