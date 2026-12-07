namespace Cadence.Products.Beacon.Subjects;

/// <summary>
/// The 9 lifecycle states of a <see cref="ClinicalSubject"/>.
/// @req:PRD-SUB-001
/// </summary>
public enum SubjectState
{
    Screening,
    ScreenFailed,
    Enrolled,
    Randomized,
    Active,
    Unblinded,
    Completed,
    Withdrawn,
    ReconsentRequired,
}
