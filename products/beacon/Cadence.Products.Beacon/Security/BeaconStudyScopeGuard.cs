using System;
using System.Collections.Generic;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;

using Microsoft.AspNetCore.Http;

namespace Cadence.Products.Beacon.Security;

/// <summary>
/// Shared internal study-scope guard providing exact non-wildcard participant study membership
/// checks across Beacon endpoints and downstream services.
/// </summary>
internal static class BeaconStudyScopeGuard
{
    internal const string ScopeDeniedCode = "BEACON.SCOPE_DENIED";

    public static bool CanParticipantAccessStudy(GxPCallerContext? caller, ClinicalStudyId studyKey) =>
        !studyKey.IsEmpty && CanParticipantAccessStudy(caller, studyKey.Value);

    public static bool CanParticipantAccessStudy(GxPCallerContext? caller, Guid studyKey)
    {
        if (caller is null
            || !caller.IsParticipant
            || studyKey == Guid.Empty
            || caller.AssignedStudies is null
            || caller.AssignedStudies.Count == 0)
        {
            return false;
        }

        foreach (string assigned in caller.AssignedStudies)
        {
            if (string.IsNullOrWhiteSpace(assigned))
            {
                continue;
            }

            string trimmed = assigned.Trim();
            if (string.Equals(trimmed, "*", StringComparison.Ordinal))
            {
                continue;
            }

            if (Guid.TryParse(trimmed, out Guid parsed) && parsed == studyKey)
            {
                return true;
            }
        }

        return false;
    }

    public static bool IsParticipantAuthorizedForStudy(
        GxPCallerContext? caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey) =>
        caller is not null
        && caller.IsParticipant
        && !tenantKey.IsEmpty
        && caller.TenantId == tenantKey
        && CanParticipantAccessStudy(caller, studyKey);

    public static void EnsureParticipantAuthorizedForStudy(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId? participantKey = null)
    {
        if (!caller.IsParticipant)
        {
            return;
        }

        if (tenantKey.IsEmpty
            || caller.TenantId != tenantKey
            || !CanParticipantAccessStudy(caller, studyKey)
            || (participantKey.HasValue
                && !string.Equals(caller.ParticipantSubject, participantKey.Value.ToString(), StringComparison.OrdinalIgnoreCase)))
        {
            throw new UnauthorizedAccessException("Participant caller is not authorized for the requested study scope.");
        }
    }

    public static IResult ScopeDeniedProblem(string detail) =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status403Forbidden,
            title: ScopeDeniedCode,
            detail: detail,
            extensions: new Dictionary<string, object?> { ["error"] = ScopeDeniedCode });
}
