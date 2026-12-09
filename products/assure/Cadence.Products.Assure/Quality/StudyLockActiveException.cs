using System;

using Cadence.Core.GxP.Identity;

namespace Cadence.Products.Assure.Quality;

/// <summary>
/// Exception raised when a write operation targets a locked study (<c>LOCK_ACTIVE</c>).
/// </summary>
public sealed class StudyLockActiveException(ClinicalStudyId studyKey, string message)
    : InvalidOperationException(message)
{
    public const string LockActiveCode = "LOCK_ACTIVE";

    public string ErrorCode { get; } = LockActiveCode;

    public ClinicalStudyId StudyKey { get; } = studyKey;
}
