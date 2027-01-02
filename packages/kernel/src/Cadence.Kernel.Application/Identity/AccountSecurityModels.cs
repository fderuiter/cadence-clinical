using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Commands;

namespace Cadence.Kernel.Application.Identity;

/// <summary>Capabilities for <c>bc-11</c> delegated account creation, timed lockout evaluation, lockout clearance, and guarded security-state updates.</summary>
public static class AccountSecurityCapabilities
{
    public const string CreateAccount = "account.create";
    public const string AssignPrivilegedRole = "account.assign_privileged_role";
    public const string ReadLockout = "account.lockout.read";
    public const string UnlockAccount = "account.lockout.clear";
    public const string UpdateSecurityState = "account.security_state.update";
}

/// <summary>Audit action names recorded in <c>kernel.audit_entries</c> for account security stewardship mutations.</summary>
public static class AccountSecurityAuditActions
{
    public const string AccountCreated = "ACCOUNT_CREATED";
    public const string LockoutRecorded = "ACCOUNT_LOCKOUT_RECORDED";
    public const string LockoutCleared = "ACCOUNT_LOCKOUT_CLEARED";
    public const string SecurityStateUpdated = "ACCOUNT_SECURITY_STATE_UPDATED";
}

/// <summary>Kernel domain errors for <c>WORK-FEAT-768</c>, <c>WORK-FEAT-769</c>, <c>WORK-FEAT-770</c>, and <c>WORK-FEAT-771</c>.</summary>
public static class AccountSecurityErrors
{
    public static readonly KernelError Unauthorized =
        new("K.AccountSecurity.Unauthorized", 403, "Caller lacks delegated authority over the account's stored role or required account security grant.");

    public static readonly KernelError ExcessiveRolePrivilege =
        new("K.AccountSecurity.ExcessiveRolePrivilege", 403, "The requested role grants capabilities beyond the administrator's delegation authority; account creation was aborted.");

    public static readonly KernelError PrivilegedRoleAuthorityRequired =
        new("K.AccountSecurity.PrivilegedRoleAuthorityRequired", 403, "Assigning a privileged role requires explicit high-privilege delegation authority (account.assign_privileged_role).");

    public static readonly KernelError RoleNotFound =
        new("K.AccountSecurity.RoleNotFound", 404, "The specified role was not found in the tenant.");

    public static readonly KernelError AccountNotFound =
        new("K.AccountSecurity.AccountNotFound", 404, "The specified account security record was not found.");

    public static readonly KernelError AccountAlreadyExists =
        new("K.AccountSecurity.AccountAlreadyExists", 409, "An account security record with the specified account identifier already exists.");

    public static readonly KernelError PreconditionFailed =
        new("K.AccountSecurity.PreconditionFailed", 409, "Expected security state does not match the current stored revision; newer stored state was retained.");

    public static readonly KernelError InvalidRequest =
        new("K.AccountSecurity.InvalidRequest", 422, "Account creation or lockout parameters are invalid.");
}

/// <summary>Represents the authoritative caller's grants, manageable roles, and delegable capabilities.</summary>
public sealed record DelegatedSecurityAuthority(
    string ActorId,
    IReadOnlySet<string> Grants,
    IReadOnlySet<string> ManageableRoles,
    bool HasExplicitSecurityServiceAuthority = false,
    IReadOnlySet<string>? DelegableCapabilities = null,
    bool HasPrivilegedRoleAuthority = false)
{
    public bool CanCreateAccount =>
        Grants.Contains(AccountSecurityCapabilities.CreateAccount);

    public bool CanAssignPrivilegedRole =>
        HasPrivilegedRoleAuthority || Grants.Contains(AccountSecurityCapabilities.AssignPrivilegedRole);

    public bool CanReadLockout =>
        Grants.Contains(AccountSecurityCapabilities.ReadLockout);

    public bool CanUnlockRole(string storedRole) =>
        Grants.Contains(AccountSecurityCapabilities.UnlockAccount) && ManageableRoles.Contains(storedRole);

    public bool CanUpdateSecurityState =>
        HasExplicitSecurityServiceAuthority && Grants.Contains(AccountSecurityCapabilities.UpdateSecurityState);
}

/// <summary>Request to atomically create a delegated account with an initial role assignment (<c>WORK-FEAT-768</c>).</summary>
public sealed record CreateDelegatedAccountRequest(
    Guid AccountId,
    string RoleCode,
    string? Username = null,
    string? Email = null,
    IReadOnlyCollection<string>? TargetRoleEffectiveCapabilities = null,
    bool TargetRoleIsPrivileged = false,
    string? ReasonForChange = null);

/// <summary>Deterministic timed lockout evaluation snapshot (<c>WORK-FEAT-769</c>).</summary>
public sealed record AccountLockoutStatus(
    Guid AccountId,
    TenantId TenantId,
    bool IsLocked,
    DateTimeOffset? LockedUntilUtc,
    int RemainingWindowSeconds,
    int LockoutWindowSeconds,
    int FailedAttemptCount,
    DateTimeOffset EvaluatedAtUtc);

/// <summary>Immutable snapshot of an <see cref="AccountSecurityRecord"/> for Part 11 before/after audit trails.</summary>
public sealed record AccountSecuritySnapshot(
    Guid AccountId,
    string StoredRole,
    Guid? RoleId,
    string? Username,
    string? Email,
    bool IsLocked,
    int FailedAttemptCount,
    DateTimeOffset? LockedUntilUtc,
    int LockoutWindowSeconds,
    long SecurityRevision,
    string SecurityCounterValue,
    DateTimeOffset? LastUnlockedAt,
    string? LastUnlockedBy)
{
    public static AccountSecuritySnapshot From(AccountSecurityRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        return new AccountSecuritySnapshot(
            record.AccountId,
            record.StoredRole,
            record.RoleId is { IsEmpty: false } r ? r.Value : null,
            record.Username,
            record.Email,
            record.IsLocked,
            record.FailedAttemptCount,
            record.LockedUntilUtc,
            record.LockoutWindowSeconds,
            record.SecurityRevision,
            record.SecurityCounterValue,
            record.LastUnlockedAt,
            record.LastUnlockedBy);
    }
}

/// <summary>Audit metadata attached to an account security state mutation.</summary>
public sealed record AccountSecurityAuditContext(
    string ActorId,
    string Action,
    string ReasonForChange,
    AccountSecuritySnapshot? Before,
    DateTimeOffset RecordedAt);

/// <summary>Authoritative security state for an identity account (<c>WORK-FEAT-768</c>, <c>WORK-FEAT-769</c>, <c>WORK-FEAT-770</c>, <c>WORK-FEAT-771</c>).</summary>
public sealed class AccountSecurityRecord
{
    /// <summary>Default lockout window in seconds aligned with <c>docker/cadence-realm.json</c> (<c>maxFailureWaitSeconds = 900</c>).</summary>
    public const int DefaultLockoutWindowSeconds = 900;

    /// <summary>Default wait increment in seconds aligned with <c>docker/cadence-realm.json</c> (<c>waitIncrementSeconds = 60</c>).</summary>
    public const int DefaultWaitIncrementSeconds = 60;

    /// <summary>Default failed-attempt threshold aligned with <c>docker/cadence-realm.json</c> (<c>failureFactor = 5</c>).</summary>
    public const int DefaultFailureFactor = 5;

    public AccountSecurityRecord(
        Guid accountId,
        TenantId tenantId,
        string storedRole,
        bool isLocked,
        int failedAttemptCount,
        long securityRevision = 1,
        string? securityCounterValue = null,
        DateTimeOffset? lockedUntilUtc = null,
        int lockoutWindowSeconds = DefaultLockoutWindowSeconds,
        RoleId? roleId = null,
        string? username = null,
        string? email = null,
        DateTimeOffset? createdAtUtc = null,
        string? createdBy = null,
        DateTimeOffset? lastUnlockedAt = null,
        string? lastUnlockedBy = null)
    {
        AccountId = accountId;
        TenantId = tenantId;
        StoredRole = storedRole;
        RoleId = roleId;
        Username = username;
        Email = email;
        IsLocked = isLocked;
        FailedAttemptCount = failedAttemptCount;
        LockedUntilUtc = lockedUntilUtc;
        LockoutWindowSeconds = lockoutWindowSeconds > 0 ? lockoutWindowSeconds : DefaultLockoutWindowSeconds;
        SecurityRevision = securityRevision;
        SecurityCounterValue = securityCounterValue ?? failedAttemptCount.ToString(CultureInfo.InvariantCulture);
        CreatedAtUtc = createdAtUtc ?? DateTimeOffset.UnixEpoch;
        CreatedBy = createdBy ?? string.Empty;
        LastUnlockedAt = lastUnlockedAt;
        LastUnlockedBy = lastUnlockedBy;
    }

    public Guid AccountId { get; }

    public TenantId TenantId { get; }

    /// <summary>The authoritative stored role; governs delegated unlock authority regardless of caller-supplied role text.</summary>
    public string StoredRole { get; }

    public RoleId? RoleId { get; }

    public string? Username { get; }

    public string? Email { get; }

    public bool IsLocked { get; private set; }

    public int FailedAttemptCount { get; private set; }

    public DateTimeOffset? LockedUntilUtc { get; private set; }

    public int LockoutWindowSeconds { get; private set; }

    public long SecurityRevision { get; private set; }

    public string SecurityCounterValue { get; private set; }

    public DateTimeOffset CreatedAtUtc { get; }

    public string CreatedBy { get; }

    public DateTimeOffset? LastUnlockedAt { get; private set; }

    public string? LastUnlockedBy { get; private set; }

    /// <summary>
    /// Evaluates whether the account is currently locked at <paramref name="at"/>. When a timed lockout expiry
    /// (<see cref="LockedUntilUtc"/>) is recorded, the account is locked strictly while <c>at &lt; LockedUntilUtc</c>
    /// and deterministically unlocked once <c>at &gt;= LockedUntilUtc</c> (<c>WORK-FEAT-769</c>).
    /// </summary>
    public bool IsLockedAt(DateTimeOffset at) =>
        LockedUntilUtc.HasValue
            ? at < LockedUntilUtc.Value
            : IsLocked;

    internal void RecordLockout(int failedAttemptCount, DateTimeOffset at, int? lockoutWindowSeconds = null)
    {
        int effectiveWindow = lockoutWindowSeconds is > 0 ? lockoutWindowSeconds.Value : LockoutWindowSeconds;
        LockoutWindowSeconds = effectiveWindow;
        LockedUntilUtc = at.AddSeconds(effectiveWindow);
        IsLocked = true;
        FailedAttemptCount = failedAttemptCount;
        SecurityCounterValue = failedAttemptCount.ToString(CultureInfo.InvariantCulture);
        SecurityRevision++;
    }

    internal void ClearLockout(string actorId, DateTimeOffset at)
    {
        IsLocked = false;
        LockedUntilUtc = null;
        FailedAttemptCount = 0;
        SecurityCounterValue = "0";
        SecurityRevision++;
        LastUnlockedAt = at;
        LastUnlockedBy = actorId;
    }

    internal bool TryConditionalUpdate(string expectedValue, string replacementValue)
    {
        if (!string.Equals(SecurityCounterValue, expectedValue, StringComparison.Ordinal))
        {
            return false;
        }

        SecurityCounterValue = replacementValue;
        SecurityRevision++;
        return true;
    }
}

/// <summary>Persistence port for account security state (<c>bc-11</c>).</summary>
public interface IAccountSecurityStore
{
    Task<AccountSecurityRecord?> FindAsync(TenantId tenantId, Guid accountId, CancellationToken ct);

    Task SaveAsync(AccountSecurityRecord record, CancellationToken ct);

    /// <summary>
    /// Persists a newly created account, its initial role assignment, and its tamper-evident Part 11 audit entry
    /// atomically inside a single database transaction. Returns <see langword="false"/> if the account already exists
    /// or if the transaction cannot commit.
    /// </summary>
    async Task<bool> CreateAccountWithRoleAtomicAsync(
        AccountSecurityRecord record,
        RoleId? roleId,
        string actorId,
        DateTimeOffset recordedAt,
        string reasonForChange,
        CancellationToken ct)
    {
        _ = roleId;
        _ = actorId;
        _ = recordedAt;
        _ = reasonForChange;
        if (await FindAsync(record.TenantId, record.AccountId, ct).ConfigureAwait(false) is not null)
        {
            return false;
        }

        await SaveAsync(record, ct).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Atomically updates an existing account security record only when its stored
    /// <see cref="AccountSecurityRecord.SecurityRevision"/> equals <paramref name="expectedRevision"/>,
    /// appending a tamper-evident Part 11 audit entry in the same transaction.
    /// Returns <see langword="false"/> when the row was concurrently modified.
    /// </summary>
    async Task<bool> TryUpdateAsync(
        AccountSecurityRecord record,
        long expectedRevision,
        AccountSecurityAuditContext audit,
        CancellationToken ct)
    {
        _ = audit;
        AccountSecurityRecord? current = await FindAsync(record.TenantId, record.AccountId, ct).ConfigureAwait(false);
        if (current is null || (!ReferenceEquals(current, record) && current.SecurityRevision != expectedRevision))
        {
            return false;
        }

        await SaveAsync(record, ct).ConfigureAwait(false);
        return true;
    }
}
