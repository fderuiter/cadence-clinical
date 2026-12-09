using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Commands;
using Cadence.Kernel.Time;

namespace Cadence.Kernel.Application.Identity;

/// <summary>Capabilities for <c>bc-11</c> delegated lockout clearance and guarded security-state updates.</summary>
public static class AccountSecurityCapabilities
{
    public const string UnlockAccount = "account.lockout.clear";
    public const string UpdateSecurityState = "account.security_state.update";
}

/// <summary>Kernel domain errors for <c>WORK-FEAT-770</c> and <c>WORK-FEAT-771</c>.</summary>
public static class AccountSecurityErrors
{
    public static readonly KernelError Unauthorized =
        new("K.AccountSecurity.Unauthorized", 403, "Caller lacks delegated authority over the account's stored role or explicit security-state update grant.");

    public static readonly KernelError AccountNotFound =
        new("K.AccountSecurity.AccountNotFound", 404, "The specified account security record was not found.");

    public static readonly KernelError PreconditionFailed =
        new("K.AccountSecurity.PreconditionFailed", 409, "Expected security state does not match the current stored revision; newer stored state was retained.");
}

/// <summary>Represents the authoritative caller's grants and the stored account roles they are delegated to manage.</summary>
public sealed record DelegatedSecurityAuthority(
    string ActorId,
    IReadOnlySet<string> Grants,
    IReadOnlySet<string> ManageableRoles,
    bool HasExplicitSecurityServiceAuthority = false)
{
    public bool CanUnlockRole(string storedRole) =>
        Grants.Contains(AccountSecurityCapabilities.UnlockAccount) && ManageableRoles.Contains(storedRole);

    public bool CanUpdateSecurityState =>
        HasExplicitSecurityServiceAuthority && Grants.Contains(AccountSecurityCapabilities.UpdateSecurityState);
}

/// <summary>Authoritative security state for an identity account (<c>WORK-FEAT-770</c>, <c>WORK-FEAT-771</c>).</summary>
public sealed class AccountSecurityRecord
{
    public AccountSecurityRecord(
        Guid accountId,
        TenantId tenantId,
        string storedRole,
        bool isLocked,
        int failedAttemptCount,
        long securityRevision = 1,
        string? securityCounterValue = null)
    {
        AccountId = accountId;
        TenantId = tenantId;
        StoredRole = storedRole;
        IsLocked = isLocked;
        FailedAttemptCount = failedAttemptCount;
        SecurityRevision = securityRevision;
        SecurityCounterValue = securityCounterValue ?? failedAttemptCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    public Guid AccountId { get; }

    public TenantId TenantId { get; }

    /// <summary>The authoritative stored role; governs delegated unlock authority regardless of caller-supplied role text.</summary>
    public string StoredRole { get; }

    public bool IsLocked { get; private set; }

    public int FailedAttemptCount { get; private set; }

    public long SecurityRevision { get; private set; }

    public string SecurityCounterValue { get; private set; }

    public DateTimeOffset? LastUnlockedAt { get; private set; }

    public string? LastUnlockedBy { get; private set; }

    internal void ClearLockout(string actorId, DateTimeOffset at)
    {
        IsLocked = false;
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
}

/// <summary>
/// Kernel application service implementing <c>WORK-FEAT-770</c> (delegated lockout clearance governed by stored role)
/// and <c>WORK-FEAT-771</c> (optimistic-concurrency conditional account security state updates).
/// </summary>
public sealed class AccountSecurityStewardshipService(IAccountSecurityStore store, IClock clock)
{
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
}
