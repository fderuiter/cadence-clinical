using System;
using System.Threading;
using System.Threading.Tasks;

namespace Cadence.Core.GxP.Security;

/// <summary>Thrown when a clinical write operation targets a locked or frozen clinical scope (<c>423 Locked</c>).</summary>
public sealed class GxPClinicalScopeLockedException(string message) : InvalidOperationException(message)
{
    /// <summary>Canonical machine-readable lock error code.</summary>
    public const string LockActiveCode = "LOCK_ACTIVE";

    /// <summary>Machine-readable error code identifying the active lock refusal.</summary>
    public string ErrorCode { get; } = LockActiveCode;
}

/// <summary>Checks whether the Clinical Kernel permits writes to the requested clinical scope.</summary>
public interface IGxPClinicalWriteLock
{
    /// <summary>Returns true only when the authenticated caller can verify the scope is writable.</summary>
    Task<bool> IsWritableAsync(
        string studyCode,
        string? siteCode,
        string? subjectCode,
        CancellationToken cancellationToken);

    /// <summary>Returns true only when the authenticated caller can verify the study, site, subject, and enrollment scope is writable.</summary>
    Task<bool> IsWritableAsync(
        string studyCode,
        string? siteCode,
        string? subjectCode,
        Guid? enrollmentId,
        CancellationToken cancellationToken) =>
        IsWritableAsync(studyCode, siteCode, subjectCode, cancellationToken);

    /// <summary>
    /// Verifies that the requested clinical scope is writable, throwing <see cref="GxPClinicalScopeLockedException"/>
    /// whenever the study, site, subject, or enrollment is frozen, locked, or cannot be verified.
    /// </summary>
    async Task EnsureWritableOrThrowAsync(
        string studyCode,
        string? siteCode,
        string? subjectCode,
        Guid? enrollmentId = null,
        CancellationToken cancellationToken = default)
    {
        if (!await IsWritableAsync(studyCode, siteCode, subjectCode, enrollmentId, cancellationToken).ConfigureAwait(false))
        {
            throw new GxPClinicalScopeLockedException(
                $"Write refused ({GxPClinicalScopeLockedException.LockActiveCode}): clinical scope for study '{studyCode}' is locked.");
        }
    }

    /// <summary>
    /// Returns true when the authenticated caller can verify that no active lock covers <paramref name="studyCode"/>,
    /// permitting design-time compilation of studies not yet registered in the Clinical Kernel.
    /// Fails closed (<see langword="false"/>) whenever a lock is in force or the Kernel cannot be verified.
    /// </summary>
    Task<bool> IsWritableOrUnregisteredAsync(
        string studyCode,
        CancellationToken cancellationToken) =>
        IsWritableAsync(studyCode, siteCode: null, subjectCode: null, enrollmentId: null, cancellationToken);

    /// <summary>
    /// Verifies that no active lock covers <paramref name="studyCode"/>, permitting studies not yet registered
    /// in the Clinical Kernel while throwing <see cref="GxPClinicalScopeLockedException"/> whenever a lock is in force
    /// or the Kernel cannot be verified.
    /// </summary>
    async Task EnsureWritableOrUnregisteredOrThrowAsync(
        string studyCode,
        CancellationToken cancellationToken = default)
    {
        if (!await IsWritableOrUnregisteredAsync(studyCode, cancellationToken).ConfigureAwait(false))
        {
            throw new GxPClinicalScopeLockedException(
                $"Write refused ({GxPClinicalScopeLockedException.LockActiveCode}): clinical scope for study '{studyCode}' is locked.");
        }
    }
}

internal sealed class UnavailableClinicalWriteLock : IGxPClinicalWriteLock
{
    public Task<bool> IsWritableAsync(
        string studyCode,
        string? siteCode,
        string? subjectCode,
        CancellationToken cancellationToken) => Task.FromResult(false);

    public Task<bool> IsWritableAsync(
        string studyCode,
        string? siteCode,
        string? subjectCode,
        Guid? enrollmentId,
        CancellationToken cancellationToken) => Task.FromResult(false);

    public Task<bool> IsWritableOrUnregisteredAsync(
        string studyCode,
        CancellationToken cancellationToken) => Task.FromResult(false);
}
