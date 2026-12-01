using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Ctms.Domain;
using Cadence.Apps.Ctms.Infrastructure.Kernel;
using Cadence.Kernel.Tenancy;
using Cadence.Security.Rbac;

using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Cadence.Apps.Ctms.Application.Services;

public sealed partial class StartupGreenlightApplicationService
{
    private async Task<IReadOnlyList<CtmsKernelStudySiteRecord>> ListKernelStudySitesAsync(
        HttpContext httpContext,
        string studyId,
        CancellationToken ct)
    {
        var (actorSubject, fallbackRole) = CallerScope.ResolveActor(httpContext, "sponsor_dm");
        var (tenantId, tenantCode, actorRoles) = await DoaMutationService.ResolveCallerContextAsync(httpContext, fallbackRole, ct);
        return await _studyDirectory.ListStudySitesAsync(tenantId, tenantCode, studyId, actorSubject, actorRoles, ct);
    }

    private async Task<CtmsKernelStudySiteRecord?> FindKernelStudySiteAsync(
        HttpContext httpContext,
        string studyId,
        string siteId,
        string? countryCode,
        CancellationToken ct)
    {
        var kernelSites = await ListKernelStudySitesAsync(httpContext, studyId, ct);
        string? expectedCountry = string.IsNullOrWhiteSpace(countryCode) ? null : countryCode.Trim().ToUpperInvariant();
        return kernelSites.FirstOrDefault(s =>
            string.Equals(s.SiteCode, siteId, StringComparison.Ordinal)
            && (expectedCountry is null || string.Equals(s.CountryCode, expectedCountry, StringComparison.OrdinalIgnoreCase)));
    }

    private static CtmsSiteGreenlightGate CreateTransientHydratedGate(
        CtmsKernelStudySiteRecord kernelSite,
        string studyId,
        string? fallbackCountryCode)
    {
        string country = !string.IsNullOrWhiteSpace(kernelSite.CountryCode)
            ? kernelSite.CountryCode.Trim().ToUpperInvariant()
            : (fallbackCountryCode ?? "US").Trim().ToUpperInvariant();

        string deterministicId = kernelSite.StudySiteUuid != Guid.Empty
            ? kernelSite.StudySiteUuid.ToString("D")
            : $"hydrated:{studyId}:{kernelSite.SiteCode}";

        return new CtmsSiteGreenlightGate(deterministicId, CtmsGreenlightStatus.Pending)
        {
            StudyId = studyId,
            SiteId = kernelSite.SiteCode,
            SiteName = string.IsNullOrWhiteSpace(kernelSite.SiteName) ? $"Site {kernelSite.SiteCode}" : kernelSite.SiteName,
            CountryCode = country,
        };
    }

    private static CtmsSiteGreenlightGate CreateLazyPersistedGate(
        CtmsKernelStudySiteRecord kernelSite,
        string studyId,
        string? fallbackCountryCode)
    {
        string country = !string.IsNullOrWhiteSpace(kernelSite.CountryCode)
            ? kernelSite.CountryCode.Trim().ToUpperInvariant()
            : (fallbackCountryCode ?? "US").Trim().ToUpperInvariant();

        return new CtmsSiteGreenlightGate(Guid.NewGuid().ToString(), CtmsGreenlightStatus.Pending)
        {
            StudyId = studyId,
            SiteId = kernelSite.SiteCode,
            SiteName = string.IsNullOrWhiteSpace(kernelSite.SiteName) ? $"Site {kernelSite.SiteCode}" : kernelSite.SiteName,
            CountryCode = country,
        };
    }

    private static bool IsCertifiedOrFinalized(CtmsSiteGreenlightGate gate) =>
        gate.OverallStatus is CtmsGreenlightStatus.Approved or CtmsGreenlightStatus.Overridden
        || !string.IsNullOrWhiteSpace(gate.GreenlightToken);

    private async Task<StudyReadinessEvidence> LoadStudyReadinessEvidenceAsync(
        HttpContext httpContext,
        string studyId,
        IReadOnlyList<string> siteIds,
        CancellationToken ct)
    {
        var distinctSites = siteIds.Distinct(StringComparer.Ordinal).ToList();
        if (distinctSites.Count == 0)
        {
            return StudyReadinessEvidence.Empty;
        }

        var achievedMilestones = await db.CtmsSiteMilestones
            .AsNoTracking()
            .Where(m => m.StudyId == studyId
                && distinctSites.Contains(m.SiteId)
                && (m.Status == CtmsSiteMilestoneStatus.Completed || m.Status == CtmsSiteMilestoneStatus.Achieved))
            .Select(m => new { m.SiteId, m.MilestoneType })
            .ToListAsync(ct);

        var overriddenSites = await db.CtmsSiteGreenlightGates
            .AsNoTracking()
            .Where(g => g.StudyId == studyId
                && distinctSites.Contains(g.SiteId)
                && g.IsOverridden)
            .Select(g => g.SiteId)
            .Distinct()
            .ToListAsync(ct);

        var approvedRegulatorySites = await db.CtmsRegulatoryForms
            .AsNoTracking()
            .Where(f => f.StudyId == studyId
                && f.SiteId != null
                && distinctSites.Contains(f.SiteId)
                && f.ApprovalStatus == CtmsRegulatoryFormStatus.Approved)
            .Select(f => f.SiteId!)
            .Distinct()
            .ToListAsync(ct);

        var studyCodeVo = new KernelStudyCode(studyId);
        var siteCodeVos = distinctSites.Select(s => new KernelSiteCode(s)).ToList();
        var signedEndorsementSites = await db.CtmsDoaTaskEndorsements
            .AsNoTracking()
            .Where(d => !d.IsDeleted
                && d.IsActive
                && d.SignedOff
                && d.StudyId == studyCodeVo
                && siteCodeVos.Contains(d.SiteId))
            .Select(d => d.SiteId)
            .Distinct()
            .ToListAsync(ct);

        var activeDelegationSites = new HashSet<string>(
            signedEndorsementSites.Select(s => s.Raw),
            StringComparer.Ordinal);

        var (_, fallbackRole) = CallerScope.ResolveActor(httpContext, "sponsor_dm");
        var (tenantId, tenantCode, _) = await DoaMutationService.ResolveCallerContextAsync(httpContext, fallbackRole, ct);
        DateTimeOffset now = clock.UtcNow;

        foreach (string targetSite in distinctSites)
        {
            if (activeDelegationSites.Contains(targetSite))
            {
                continue;
            }

            var grants = await _kernelTrust.ListSiteGrantsAsync(
                tenantId,
                tenantCode,
                studyId,
                targetSite,
                validAt: now,
                knownAt: now,
                includeInactive: false,
                ct);

            if (grants.Any(g => g.InEffect && !g.Revoked))
            {
                activeDelegationSites.Add(targetSite);
            }
        }

        var milestonesBySite = achievedMilestones
            .GroupBy(m => m.SiteId, StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                g => g.Select(x => NormalizeToken(x.MilestoneType)).Where(x => x.Length > 0).ToList(),
                StringComparer.Ordinal);

        return new StudyReadinessEvidence(
            milestonesBySite,
            new HashSet<string>(approvedRegulatorySites, StringComparer.Ordinal),
            activeDelegationSites,
            new HashSet<string>(overriddenSites, StringComparer.Ordinal));
    }

    private static void ApplyDerivedFacets(CtmsSiteGreenlightGate gate, StudyReadinessEvidence evidence)
    {
        if (evidence.OverriddenSites.Contains(gate.SiteId))
        {
            gate.IsOverridden = true;
        }

        var milestones = evidence.MilestonesBySite.GetValueOrDefault(gate.SiteId) ?? [];
        bool hasSiteActivationMilestone = milestones.Any(IsSiteActivationMilestone);

        gate.FacetRegulatoryIrb = gate.FacetRegulatoryIrb
            || hasSiteActivationMilestone
            || evidence.ApprovedRegulatorySites.Contains(gate.SiteId)
            || milestones.Any(IsRegulatoryIrbMilestone);

        gate.FacetCtaBudget = gate.FacetCtaBudget
            || hasSiteActivationMilestone
            || milestones.Any(IsCtaBudgetMilestone);

        gate.FacetEisfBaseline = gate.FacetEisfBaseline
            || hasSiteActivationMilestone
            || milestones.Any(IsEisfBaselineMilestone);

        gate.FacetDoaLog = gate.FacetDoaLog
            || hasSiteActivationMilestone
            || evidence.ActiveDelegationSites.Contains(gate.SiteId)
            || milestones.Any(IsDoaMilestone);

        gate.FacetStaffTraining = gate.FacetStaffTraining
            || hasSiteActivationMilestone
            || milestones.Any(IsStaffTrainingMilestone);

        gate.FacetIpRelease = gate.FacetIpRelease
            || hasSiteActivationMilestone
            || milestones.Any(IsIpReleaseMilestone);

        int passed = CountPassedFacets(gate);
        gate.ReadinessPercentage = gate.IsOverridden ? 100 : (int)Math.Round((passed / 6.0) * 100);
    }

    private static string NormalizeToken(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        return raw.Trim().ToUpperInvariant().Replace('-', '_').Replace(' ', '_');
    }

    private static bool IsSiteActivationMilestone(string code) =>
        code is "SITE_ACTIVATION" or "GREENLIGHT_READY";

    private static bool IsRegulatoryIrbMilestone(string code) =>
        code.Contains("IRB", StringComparison.Ordinal)
        || code.Contains("REGULATORY", StringComparison.Ordinal)
        || code.Contains("ETHICS", StringComparison.Ordinal)
        || code.Contains("IEC", StringComparison.Ordinal)
        || code.Contains("EC_APPROVAL", StringComparison.Ordinal)
        || code.Contains("FDA_1572", StringComparison.Ordinal)
        || code.Contains("COMPETENT_AUTHORITY", StringComparison.Ordinal);

    private static bool IsCtaBudgetMilestone(string code) =>
        code.Contains("CTA", StringComparison.Ordinal)
        || code.Contains("BUDGET", StringComparison.Ordinal)
        || code.Contains("CONTRACT", StringComparison.Ordinal)
        || code.Contains("GRANT", StringComparison.Ordinal);

    private static bool IsEisfBaselineMilestone(string code) =>
        code.Contains("EISF", StringComparison.Ordinal)
        || code.Contains("ESSENTIAL_DOC", StringComparison.Ordinal)
        || code.Contains("BASELINE_DOC", StringComparison.Ordinal)
        || code.Contains("SITE_INITIATION", StringComparison.Ordinal)
        || code is "SIV" or "ISF" or "ISF_BASELINE";

    private static bool IsDoaMilestone(string code) =>
        code.Contains("DOA", StringComparison.Ordinal)
        || code.Contains("DELEGATION", StringComparison.Ordinal);

    private static bool IsStaffTrainingMilestone(string code) =>
        code.Contains("TRAINING", StringComparison.Ordinal)
        || code.Contains("GCP", StringComparison.Ordinal)
        || code.Contains("QUALIFICATION", StringComparison.Ordinal)
        || code.Contains("CURRICULUM", StringComparison.Ordinal);

    private static bool IsIpReleaseMilestone(string code) =>
        code.Contains("IP_RELEASE", StringComparison.Ordinal)
        || code.Contains("IP_DEPOT", StringComparison.Ordinal)
        || code.Contains("SUPPLY", StringComparison.Ordinal)
        || code.Contains("DRUG_RELEASE", StringComparison.Ordinal)
        || code.Contains("RTSM", StringComparison.Ordinal)
        || code.Contains("DEPOT", StringComparison.Ordinal)
        || code.Contains("INVESTIGATIONAL_PRODUCT", StringComparison.Ordinal);

    private static int CountPassedFacets(CtmsSiteGreenlightGate gate)
    {
        int passed = 0;
        if (gate.FacetRegulatoryIrb) passed++;
        if (gate.FacetCtaBudget) passed++;
        if (gate.FacetEisfBaseline) passed++;
        if (gate.FacetDoaLog) passed++;
        if (gate.FacetStaffTraining) passed++;
        if (gate.FacetIpRelease) passed++;
        return passed;
    }

    private sealed record StudyReadinessEvidence(
        IReadOnlyDictionary<string, List<string>> MilestonesBySite,
        IReadOnlySet<string> ApprovedRegulatorySites,
        IReadOnlySet<string> ActiveDelegationSites,
        IReadOnlySet<string> OverriddenSites)
    {
        public static StudyReadinessEvidence Empty { get; } = new(
            new Dictionary<string, List<string>>(StringComparer.Ordinal),
            new HashSet<string>(StringComparer.Ordinal),
            new HashSet<string>(StringComparer.Ordinal),
            new HashSet<string>(StringComparer.Ordinal));
    }
}
