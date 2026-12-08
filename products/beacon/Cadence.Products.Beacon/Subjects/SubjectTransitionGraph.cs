using System.Collections.Generic;

using Cadence.Core.Domain;

namespace Cadence.Products.Beacon.Subjects;

/// <summary>
/// Authoritative directed transition graph for <see cref="SubjectState"/> lifecycle mutations.
/// @req:PRD-SUB-001
/// </summary>
public static class SubjectTransitionGraph
{
    private static readonly IReadOnlyDictionary<SubjectState, IReadOnlySet<SubjectState>> Allowed =
        new Dictionary<SubjectState, IReadOnlySet<SubjectState>>
        {
            [SubjectState.Screening] = new HashSet<SubjectState>
            {
                SubjectState.ScreenFailed,
                SubjectState.Enrolled,
                SubjectState.Withdrawn,
                SubjectState.ReconsentRequired,
            },
            [SubjectState.Enrolled] = new HashSet<SubjectState>
            {
                SubjectState.Randomized,
                SubjectState.Withdrawn,
                SubjectState.ReconsentRequired,
            },
            [SubjectState.Randomized] = new HashSet<SubjectState>
            {
                SubjectState.Active,
                SubjectState.Withdrawn,
                SubjectState.Unblinded,
                SubjectState.ReconsentRequired,
            },
            [SubjectState.Active] = new HashSet<SubjectState>
            {
                SubjectState.Completed,
                SubjectState.Withdrawn,
                SubjectState.Unblinded,
                SubjectState.ReconsentRequired,
            },
            [SubjectState.Unblinded] = new HashSet<SubjectState>
            {
                SubjectState.Withdrawn,
                SubjectState.Completed,
                SubjectState.ReconsentRequired,
            },
            [SubjectState.ReconsentRequired] = new HashSet<SubjectState>
            {
                SubjectState.Screening,
                SubjectState.Enrolled,
                SubjectState.Randomized,
                SubjectState.Active,
                SubjectState.Unblinded,
                SubjectState.Completed,
                SubjectState.Withdrawn,
            },
            [SubjectState.ScreenFailed] = new HashSet<SubjectState>(),
            [SubjectState.Completed] = new HashSet<SubjectState>(),
            [SubjectState.Withdrawn] = new HashSet<SubjectState>(),
        };

    /// <summary>Validates whether <paramref name="current"/> may transition to <paramref name="target"/>.</summary>
    public static Result<SubjectState> Guard(SubjectState? current, SubjectState target)
    {
        if (current is null)
        {
            return target == SubjectState.Screening
                ? target
                : SubjectErrors.InvalidStateTransition("NONE", SubjectStateCodec.ToCode(target));
        }

        if (current.Value == target)
        {
            return target;
        }

        return Allowed.TryGetValue(current.Value, out var nextStates) && nextStates.Contains(target)
            ? target
            : SubjectErrors.InvalidStateTransition(
                SubjectStateCodec.ToCode(current.Value),
                SubjectStateCodec.ToCode(target));
    }
}
