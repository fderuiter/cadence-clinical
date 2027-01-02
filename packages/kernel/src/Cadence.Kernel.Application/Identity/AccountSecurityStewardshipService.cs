using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;

namespace Cadence.Kernel.Application.Identity;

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
    private const string DefaultCreateReason = "Delegated account creation";
    private const string DefaultRecordLockoutReason = "Timed account lockout recorded";
    private const string DefaultClearLockoutReason = "Delegated account lockout cleared";
    private const string DefaultConditionalUpdateReason = "Conditional account security state update";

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
        string reason = NormalizeReason(request.ReasonForChange, DefaultCreateReason);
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
            .CreateAccountWithRoleAtomicAsync(record, resolvedRoleId, caller.ActorId, now, reason, ct)
            .ConfigureAwait(false);
        if (!created)
        {
            return AccountSecurityErrors.AccountAlreadyExists;
        }

        return CommandResult<AccountSecurityRecord>.Success(record);
    }

    /// <summary>
    /// Records a timed lockout window on an account using <see cref="IClock.UtcNow"/> (<c>WORK-FEAT-769</c>).
    /// Requires explicit security-state update authority and optimistic-concurrency revision match.
    /// </summary>
    public Task<CommandResult<AccountLockoutStatus>> RecordLockoutAsync(
        TenantId tenantId,
        Guid accountId,
        int failedAttemptCount,
        int? lockoutWindowSeconds,
        DelegatedSecurityAuthority caller,
        CancellationToken ct = default) =>
        RecordLockoutAsync(tenantId, accountId, failedAttemptCount, lockoutWindowSeconds, caller, reasonForChange: null, ct);

    /// <summary>
    /// Records a timed lockout window on an account using <see cref="IClock.UtcNow"/> (<c>WORK-FEAT-769</c>),
    /// capturing an explicit Part 11 <paramref name="reasonForChange"/> and enforcing optimistic concurrency.
    /// </summary>
    public async Task<CommandResult<AccountLockoutStatus>> RecordLockoutAsync(
        TenantId tenantId,
        Guid accountId,
        int failedAttemptCount,
        int? lockoutWindowSeconds,
        DelegatedSecurityAuthority caller,
        string? reasonForChange,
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

        long expectedRevision = record.SecurityRevision;
        AccountSecuritySnapshot before = AccountSecuritySnapshot.From(record);
        DateTimeOffset now = clock.UtcNow;
        record.RecordLockout(failedAttemptCount, now, lockoutWindowSeconds);

        var audit = new AccountSecurityAuditContext(
            caller.ActorId,
            AccountSecurityAuditActions.LockoutRecorded,
            NormalizeReason(reasonForChange, DefaultRecordLockoutReason),
            before,
            now);

        if (!await store.TryUpdateAsync(record, expectedRevision, audit, ct).ConfigureAwait(false))
        {
            return AccountSecurityErrors.PreconditionFailed;
        }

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
    public Task<CommandResult<AccountSecurityRecord>> ClearLockoutAsync(
        TenantId tenantId,
        Guid accountId,
        string? callerSubmittedRoleDescription,
        DelegatedSecurityAuthority caller,
        CancellationToken ct = default) =>
        ClearLockoutAsync(tenantId, accountId, callerSubmittedRoleDescription, caller, reasonForChange: null, ct);

    /// <summary>
    /// Clears lockout and resets failed attempts when the operator holds delegated authority over the target
    /// account's <see cref="AccountSecurityRecord.StoredRole"/> (<c>WORK-FEAT-770</c>), recording a Part 11
    /// audit entry with <paramref name="reasonForChange"/> and enforcing optimistic concurrency.
    /// </summary>
    public async Task<CommandResult<AccountSecurityRecord>> ClearLockoutAsync(
        TenantId tenantId,
        Guid accountId,
        string? callerSubmittedRoleDescription,
        DelegatedSecurityAuthority caller,
        string? reasonForChange,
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

        long expectedRevision = record.SecurityRevision;
        AccountSecuritySnapshot before = AccountSecuritySnapshot.From(record);
        DateTimeOffset now = clock.UtcNow;
        record.ClearLockout(caller.ActorId, now);

        var audit = new AccountSecurityAuditContext(
            caller.ActorId,
            AccountSecurityAuditActions.LockoutCleared,
            NormalizeReason(reasonForChange, DefaultClearLockoutReason),
            before,
            now);

        if (!await store.TryUpdateAsync(record, expectedRevision, audit, ct).ConfigureAwait(false))
        {
            return AccountSecurityErrors.PreconditionFailed;
        }

        return CommandResult<AccountSecurityRecord>.Success(record);
    }

    /// <summary>
    /// Applies a conditional replacement to the account's security counter only when the caller holds explicit
    /// service authority AND <paramref name="expectedValue"/> matches current stored state (<c>WORK-FEAT-771</c>).
    /// </summary>
    public Task<CommandResult<AccountSecurityRecord>> UpdateSecurityStateConditionallyAsync(
        TenantId tenantId,
        Guid accountId,
        string expectedValue,
        string replacementValue,
        DelegatedSecurityAuthority caller,
        CancellationToken ct = default) =>
        UpdateSecurityStateConditionallyAsync(tenantId, accountId, expectedValue, replacementValue, caller, reasonForChange: null, ct);

    /// <summary>
    /// Applies a conditional replacement to the account's security counter only when the caller holds explicit
    /// service authority, <paramref name="expectedValue"/> matches current stored state, and the stored revision
    /// has not changed concurrently (<c>WORK-FEAT-771</c>).
    /// </summary>
    public async Task<CommandResult<AccountSecurityRecord>> UpdateSecurityStateConditionallyAsync(
        TenantId tenantId,
        Guid accountId,
        string expectedValue,
        string replacementValue,
        DelegatedSecurityAuthority caller,
        string? reasonForChange,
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

        long expectedRevision = record.SecurityRevision;
        AccountSecuritySnapshot before = AccountSecuritySnapshot.From(record);
        if (!record.TryConditionalUpdate(expectedValue, replacementValue))
        {
            return AccountSecurityErrors.PreconditionFailed;
        }

        DateTimeOffset now = clock.UtcNow;
        var audit = new AccountSecurityAuditContext(
            caller.ActorId,
            AccountSecurityAuditActions.SecurityStateUpdated,
            NormalizeReason(reasonForChange, DefaultConditionalUpdateReason),
            before,
            now);

        if (!await store.TryUpdateAsync(record, expectedRevision, audit, ct).ConfigureAwait(false))
        {
            return AccountSecurityErrors.PreconditionFailed;
        }

        return CommandResult<AccountSecurityRecord>.Success(record);
    }

    private static string NormalizeReason(string? reason, string fallback) =>
        string.IsNullOrWhiteSpace(reason) ? fallback : reason.Trim();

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
