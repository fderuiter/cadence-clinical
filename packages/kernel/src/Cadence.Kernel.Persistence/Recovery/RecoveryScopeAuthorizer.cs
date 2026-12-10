using System;
using System.Linq;

using Cadence.Kernel.Commands;
using Cadence.Kernel.Recovery;

namespace Cadence.Kernel.Persistence.Recovery;

/// <summary>
/// Fail-closed scope and capability authorizer for Kernel recovery operations (<c>CORE-FEAT-753</c>,
/// <c>CORE-FEAT-754</c>, <c>CORE-FEAT-755</c>). Evaluates tenant, study, site, patient, and blinding boundaries
/// before any database access and returns a uniform generic denial revealing zero restricted records, fields, counts,
/// or identifiers.
/// </summary>
public sealed class RecoveryScopeAuthorizer : IRecoveryScopeAuthorizer
{
    /// <inheritdoc />
    public KernelError? Authorize(RecoveryCallerContext caller, RecoveryScope scope, string requiredCapability)
    {
        if (caller is null
            || scope is null
            || string.IsNullOrWhiteSpace(requiredCapability)
            || caller.Actor is null
            || string.IsNullOrWhiteSpace(caller.Actor.Id)
            || caller.GrantedCapabilities is null
            || !caller.GrantedCapabilities.Contains(requiredCapability))
        {
            return RecoveryErrors.UnauthorizedScope;
        }

        if (scope.TenantIds is null
            || scope.TenantIds.Count == 0
            || caller.AuthorizedTenants is null
            || caller.AuthorizedTenants.Count == 0)
        {
            return RecoveryErrors.UnauthorizedScope;
        }

        foreach (var tenantId in scope.TenantIds)
        {
            if (tenantId.IsEmpty || !caller.AuthorizedTenants.Contains(tenantId))
            {
                return RecoveryErrors.UnauthorizedScope;
            }
        }

        if (scope.StudyId is { } studyId)
        {
            if (studyId.IsEmpty || (caller.AuthorizedStudies is not null && !caller.AuthorizedStudies.Contains(studyId)))
            {
                return RecoveryErrors.UnauthorizedScope;
            }
        }
        else if (caller.AuthorizedStudies is { Count: > 0 })
        {
            // A caller restricted to specific studies cannot request an unrestricted tenant-wide recovery scope.
            return RecoveryErrors.UnauthorizedScope;
        }

        if (scope.SiteId is { } siteId)
        {
            if (siteId.IsEmpty || (caller.AuthorizedSites is not null && !caller.AuthorizedSites.Contains(siteId)))
            {
                return RecoveryErrors.UnauthorizedScope;
            }
        }
        else if (caller.AuthorizedSites is { Count: > 0 })
        {
            return RecoveryErrors.UnauthorizedScope;
        }

        if (scope.ParticipantId is { } participantId)
        {
            if (participantId.IsEmpty || (caller.AuthorizedParticipants is not null && !caller.AuthorizedParticipants.Contains(participantId)))
            {
                return RecoveryErrors.UnauthorizedScope;
            }
        }
        else if (caller.AuthorizedParticipants is { Count: > 0 })
        {
            return RecoveryErrors.UnauthorizedScope;
        }

        if (scope.IncludeBlindedRecords && !caller.CanAccessBlindedScope)
        {
            return RecoveryErrors.UnauthorizedScope;
        }

        return null;
    }
}
