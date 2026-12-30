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
}
