using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Kernel;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Trust;

namespace Cadence.Core.GxP.Security;

/// <summary>Decides whether one grant or stored entry covers every study and site a request names (K-SCOPE-1).</summary>
internal sealed partial class DefaultGxPAuthorityEvaluator
{
    /// <summary>A revocation of any scope the request names, or of the whole tenant, refuses the request.</summary>
    private bool IsRevokedInStore(GxPCallerContext caller, string capability, IReadOnlyList<GxPScopeReference> scopes) =>
        scopes.Count == 0
            ? _store.IsRevoked(caller.TenantId, caller.ActorId, capability)
            : scopes.Any(s => _store.IsRevoked(caller.TenantId, caller.ActorId, capability, s.Value));

    /// <summary>
    /// A store entry is one scope name with no level or parent. An entry for a study also covers that study's sites. An
    /// entry for a site cannot show which study it is for, so it does not cover a request that names a study.
    /// </summary>
    private bool IsGrantedInStore(GxPCallerContext caller, string capability, IReadOnlyList<GxPScopeReference> scopes)
    {
        if (scopes.Count == 0)
        {
            return _store.HasGrant(caller.TenantId, caller.ActorId, capability);
        }

        List<GxPScopeReference> missing = [.. scopes.Where(s => !_store.HasGrant(caller.TenantId, caller.ActorId, capability, s.Value))];
        return missing.Count == 0
            || (missing.All(static s => s.Kind == GxPScopeKind.Site)
                && scopes.Except(missing).Any(static s => s.Kind == GxPScopeKind.Study));
    }

    /// <summary>
    /// True when this one grant covers every study and site the request names. A site can serve several studies, so a
    /// study-level grant covers a site only together with its own study, and a site-level grant covers a study only when it
    /// is the study the grant is for.
    /// </summary>
    private static bool CoversRequest(
        KernelGrantReadModel grant,
        string capability,
        IReadOnlyList<GxPScopeReference> scopes,
        bool restrictedHumanOnly)
    {
        if (!grant.InEffect || grant.Revoked)
        {
            return false;
        }

        bool capabilityMatches = restrictedHumanOnly
            ? string.Equals(grant.Capability, capability, StringComparison.OrdinalIgnoreCase)
                || grant.Capabilities.Any(c => string.Equals(c, capability, StringComparison.OrdinalIgnoreCase))
            : string.Equals(grant.Capability, capability, StringComparison.OrdinalIgnoreCase)
                || string.Equals(grant.Capability, "*", StringComparison.Ordinal)
                || grant.Capabilities.Any(c =>
                    string.Equals(c, capability, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(c, "*", StringComparison.Ordinal));
        if (!capabilityMatches)
        {
            return false;
        }

        if (grant.ScopeLevel == ScopeLevel.Tenant)
        {
            return !restrictedHumanOnly;
        }

        List<GxPScopeReference> unnamed = [.. scopes.Where(s => !NamesScope(grant, s))];
        return unnamed.Count < scopes.Count
            && (unnamed.Count == 0
                || (grant.ScopeLevel != ScopeLevel.StudySite && unnamed.All(static s => s.Kind == GxPScopeKind.Site)));
    }

    /// <summary>
    /// A study-level grant covers a site only when the directory links it to the study, and a country-level grant only when
    /// it is also in that country. A site-level grant names its own site and needs no lookup. A host without a directory
    /// can't tell, so there a country-level grant is refused and a study-level one relies on the handler reading the site's
    /// records within the study.
    /// </summary>
    private async Task<bool> CoversSitesAsync(
        ClinicalTenantId tenant,
        KernelGrantReadModel grant,
        IReadOnlyList<GxPScopeReference> scopes,
        CancellationToken cancellationToken)
    {
        List<string> sites = [.. scopes.Where(static s => s.Kind == GxPScopeKind.Site).Select(static s => s.Value)];
        if (sites.Count == 0 || grant.ScopeLevel is ScopeLevel.Tenant or ScopeLevel.StudySite)
        {
            return true;
        }

        bool isCountryLevel = grant.ScopeLevel == ScopeLevel.StudyCountry;
        if (_studyDirectory is null)
        {
            return !isCountryLevel;
        }

        if (grant.StudyId is not { } study || (isCountryLevel && string.IsNullOrWhiteSpace(grant.ScopeCountry)))
        {
            return false;
        }

        IReadOnlyList<StudySiteDirectoryEntry> studySites = await _studyDirectory
            .ListStudySitesAsync(new TenantId(tenant.Value), study, cancellationToken)
            .ConfigureAwait(false);
        return sites.TrueForAll(site => studySites.Any(s =>
            (!isCountryLevel || string.Equals(s.Country, grant.ScopeCountry, StringComparison.OrdinalIgnoreCase))
            && (MatchesScopeToken(s.SiteCode, site)
                || MatchesScopeToken(s.SiteId.Value.ToString("D"), site)
                || MatchesScopeToken(s.StudySiteId.Value.ToString("D"), site))));
    }

    /// <summary>True when <paramref name="scope"/> is one of the names of the study or site this grant is for.</summary>
    private static bool NamesScope(KernelGrantReadModel grant, GxPScopeReference scope)
    {
        bool isStudyName = MatchesScopeToken(grant.StudyCode, scope.Value) || MatchesScopeToken(grant.StudyId?.Value.ToString("D"), scope.Value);
        bool isStudySiteName = MatchesScopeToken(grant.StudySiteId?.Value.ToString("D"), scope.Value);
        bool isSiteName = isStudySiteName
            || MatchesScopeToken(grant.SiteCode, scope.Value)
            || MatchesScopeToken(grant.SiteId?.Value.ToString("D"), scope.Value);
        bool isTarget = MatchesScopeToken(grant.ScopeTargetId?.ToString("D"), scope.Value);
        bool isSiteLevel = grant.ScopeLevel == ScopeLevel.StudySite;
        return scope.Kind switch
        {
            GxPScopeKind.Study => isStudyName || (isTarget && !isSiteLevel),
            GxPScopeKind.Site => isSiteName || (isTarget && isSiteLevel),
            GxPScopeKind.StudySite => isStudySiteName || (isTarget && isSiteLevel),
            _ => isStudyName || isSiteName || isTarget,
        };
    }

    private static bool MatchesScopeToken(string? candidate, string expected) =>
        !string.IsNullOrWhiteSpace(candidate)
        && string.Equals(candidate.Trim(), expected, StringComparison.OrdinalIgnoreCase);
}
