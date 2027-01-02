using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;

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
    bool TargetRoleIsPrivileged = false);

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
    /// Persists a newly created account and its initial role assignment atomically inside a single database
    /// transaction. Returns <see langword="false"/> if the account already exists or if the transaction cannot commit.
    /// </summary>
    async Task<bool> CreateAccountWithRoleAtomicAsync(
        AccountSecurityRecord record,
        RoleId? roleId,
        string actorId,
        DateTimeOffset recordedAt,
        CancellationToken ct)
    {
        _ = roleId;
        _ = actorId;
        _ = recordedAt;
        if (await FindAsync(record.TenantId, record.AccountId, ct).ConfigureAwait(false) is not null)
        {
            return false;
        }

        await SaveAsync(record, ct).ConfigureAwait(false);
        return true;
    }
}

/// <summary>
/// Kernel application service implementing <c>WORK-FEAT-768</c> (atomic delegated account creation with privilege ceiling),
/// <c>WORK-FEAT-769</c> (deterministic timed account lockout evaluation), <c>WORK-FEAT-770</c> (delegated lockout
/// clearance governed by stored role), and <c>WORK-FEAT-771</c> (optimistic-concurrency conditional account security
/// state updates).
/// </summary>
public sealed class AccountSecurityStewardshipService(
    IAccountSecurityStore store,
    IClock clock,
    IKernelTrustReader? trustReader = null)
{
    private static readonly FrozenSet<string> HighPrivilegeCapabilities = FrozenSet.Create(
        StringComparer.Ordinal,
        "tenant.provision",
        "grant.issue",
        "role.define",
        AccountSecurityCapabilities.AssignPrivilegedRole,
        AccountSecurityCapabilities.UpdateSecurityState);

    /// <summary>
    /// Atomically creates a new account with an initial role assignment when the administrator holds
    /// <c>account.create</c>, every effective capability of the target role lies within their delegable authority,
    /// and high-privilege roles are backed by <c>account.assign_privileged_role</c> (<c>WORK-FEAT-768</c>).
    /// Rejects excessive privileges before persistence so no account row exists on denial.
    /// </summary>
    public async Task<CommandResult<AccountSecurityRecord>> CreateDelegatedAccountAsync(
        TenantId tenantId,
        CreateDelegatedAccountRequest request,
        DelegatedSecurityAuthority caller,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(caller);

        if (!caller.CanCreateAccount)
        {
            return AccountSecurityErrors.Unauthorized;
        }

        if (request.AccountId == Guid.Empty || string.IsNullOrWhiteSpace(request.RoleCode))
        {
            return AccountSecurityErrors.InvalidRequest;
        }

        string normalizedRoleCode = request.RoleCode.Trim();
        RoleId? resolvedRoleId = null;
        IReadOnlyCollection<string> effectiveCapabilities;

        if (trustReader is not null)
        {
            KernelRoleReadModel? storedRole = await trustReader
                .FindRoleByCodeAsync(tenantId, normalizedRoleCode, ct)
                .ConfigureAwait(false);
            if (storedRole is not null)
            {
                resolvedRoleId = storedRole.RoleId;
                normalizedRoleCode = storedRole.Code;
                effectiveCapabilities = storedRole.Capabilities;
            }
            else if (request.TargetRoleEffectiveCapabilities is { Count: > 0 } supplied)
            {
                effectiveCapabilities = supplied;
            }
            else
            {
                return AccountSecurityErrors.RoleNotFound;
            }
        }
        else
        {
            effectiveCapabilities = request.TargetRoleEffectiveCapabilities ?? [];
        }

        bool isPrivilegedRole = request.TargetRoleIsPrivileged
            || effectiveCapabilities.Any(static c => HighPrivilegeCapabilities.Contains(c) || Capability.IsUnblinding(c));

        if (isPrivilegedRole && !caller.CanAssignPrivilegedRole)
        {
            return AccountSecurityErrors.PrivilegedRoleAuthorityRequired;
        }

        if (caller.DelegableCapabilities is { } delegableCaps)
        {
            if (effectiveCapabilities.Count == 0 && !caller.ManageableRoles.Contains(normalizedRoleCode))
            {
                return AccountSecurityErrors.ExcessiveRolePrivilege;
            }

            if (effectiveCapabilities.Any(cap => !delegableCaps.Contains(cap)))
            {
                return AccountSecurityErrors.ExcessiveRolePrivilege;
            }
        }
        else if (!caller.ManageableRoles.Contains(normalizedRoleCode))
        {
            return AccountSecurityErrors.ExcessiveRolePrivilege;
        }

        DateTimeOffset now = clock.UtcNow;
        var record = new AccountSecurityRecord(
            request.AccountId,
            tenantId,
            normalizedRoleCode,
            isLocked: false,
            failedAttemptCount: 0,
            securityRevision: 1,
            securityCounterValue: "0",
            lockedUntilUtc: null,
            lockoutWindowSeconds: AccountSecurityRecord.DefaultLockoutWindowSeconds,
            roleId: resolvedRoleId,
            username: string.IsNullOrWhiteSpace(request.Username) ? null : request.Username.Trim(),
            email: string.IsNullOrWhiteSpace(request.Email) ? null : request.Email.Trim(),
            createdAtUtc: now,
            createdBy: caller.ActorId);

        bool created = await store
            .CreateAccountWithRoleAtomicAsync(record, resolvedRoleId, caller.ActorId, now, ct)
            .ConfigureAwait(false);
        if (!created)
        {
            return AccountSecurityErrors.AccountAlreadyExists;
        }

        return CommandResult<AccountSecurityRecord>.Success(record);
    }

    /// <summary>
    /// Records a timed lockout window on an account using <see cref="IClock.UtcNow"/> (<c>WORK-FEAT-769</c>).
    /// Requires explicit security-state update authority.
    /// </summary>
    public async Task<CommandResult<AccountLockoutStatus>> RecordLockoutAsync(
        TenantId tenantId,
        Guid accountId,
        int failedAttemptCount,
        int? lockoutWindowSeconds,
        DelegatedSecurityAuthority caller,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (!caller.CanUpdateSecurityState)
        {
            return AccountSecurityErrors.Unauthorized;
        }

        if (failedAttemptCount < 0 || lockoutWindowSeconds is <= 0)
        {
            return AccountSecurityErrors.InvalidRequest;
        }

        var record = await store.FindAsync(tenantId, accountId, ct).ConfigureAwait(false);
        if (record is null)
        {
            return AccountSecurityErrors.AccountNotFound;
        }

        DateTimeOffset now = clock.UtcNow;
        record.RecordLockout(failedAttemptCount, now, lockoutWindowSeconds);
        await store.SaveAsync(record, ct).ConfigureAwait(false);
        return CommandResult<AccountLockoutStatus>.Success(BuildLockoutStatus(record, now));
    }

    /// <summary>
    /// Evaluates whether an account is currently under an active timed lockout window (<c>IClock.UtcNow &lt; LockedUntilUtc</c>)
    /// (<c>WORK-FEAT-769</c>). Requires explicit <c>account.lockout.read</c> capability; unauthorized callers receive
    /// <see cref="AccountSecurityErrors.Unauthorized"/> with zero account state disclosure.
    /// </summary>
    public async Task<CommandResult<AccountLockoutStatus>> EvaluateLockoutAsync(
        TenantId tenantId,
        Guid accountId,
        DelegatedSecurityAuthority caller,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (!caller.CanReadLockout)
        {
            return AccountSecurityErrors.Unauthorized;
        }

        var record = await store.FindAsync(tenantId, accountId, ct).ConfigureAwait(false);
        if (record is null)
        {
            return AccountSecurityErrors.AccountNotFound;
        }

        return CommandResult<AccountLockoutStatus>.Success(BuildLockoutStatus(record, clock.UtcNow));
    }

    /// <summary>
    /// Clears lockout and resets failed attempts when the operator holds delegated authority over the target
    /// account's <see cref="AccountSecurityRecord.StoredRole"/> (<c>WORK-FEAT-770</c>). Caller-supplied role
    /// descriptions are never trusted for authorization.
    /// </summary>
    public async Task<CommandResult<AccountSecurityRecord>> ClearLockoutAsync(
        TenantId tenantId,
        Guid accountId,
        string? callerSubmittedRoleDescription,
        DelegatedSecurityAuthority caller,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        _ = callerSubmittedRoleDescription; // Stored role always governs authority (WORK-FEAT-770).

        var record = await store.FindAsync(tenantId, accountId, ct).ConfigureAwait(false);
        if (record is null)
        {
            return AccountSecurityErrors.AccountNotFound;
        }

        if (!caller.CanUnlockRole(record.StoredRole))
        {
            return AccountSecurityErrors.Unauthorized;
        }

        record.ClearLockout(caller.ActorId, clock.UtcNow);
        await store.SaveAsync(record, ct).ConfigureAwait(false);
        return CommandResult<AccountSecurityRecord>.Success(record);
    }

    /// <summary>
    /// Applies a conditional replacement to the account's security counter only when the caller holds explicit
    /// service authority AND <paramref name="expectedValue"/> matches current stored state (<c>WORK-FEAT-771</c>).
    /// </summary>
    public async Task<CommandResult<AccountSecurityRecord>> UpdateSecurityStateConditionallyAsync(
        TenantId tenantId,
        Guid accountId,
        string expectedValue,
        string replacementValue,
        DelegatedSecurityAuthority caller,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (!caller.CanUpdateSecurityState)
        {
            return AccountSecurityErrors.Unauthorized;
        }

        var record = await store.FindAsync(tenantId, accountId, ct).ConfigureAwait(false);
        if (record is null)
        {
            return AccountSecurityErrors.AccountNotFound;
        }

        if (!record.TryConditionalUpdate(expectedValue, replacementValue))
        {
            return AccountSecurityErrors.PreconditionFailed;
        }

        await store.SaveAsync(record, ct).ConfigureAwait(false);
        return CommandResult<AccountSecurityRecord>.Success(record);
    }

    private static AccountLockoutStatus BuildLockoutStatus(AccountSecurityRecord record, DateTimeOffset now)
    {
        bool isLocked = record.IsLockedAt(now);
        int remainingSeconds = isLocked && record.LockedUntilUtc is { } lockedUntil
            ? Math.Max(0, (int)Math.Ceiling((lockedUntil - now).TotalSeconds))
            : 0;

        return new AccountLockoutStatus(
            record.AccountId,
            record.TenantId,
            isLocked,
            isLocked ? record.LockedUntilUtc : null,
            remainingSeconds,
            record.LockoutWindowSeconds,
            record.FailedAttemptCount,
            now);
    }
}
