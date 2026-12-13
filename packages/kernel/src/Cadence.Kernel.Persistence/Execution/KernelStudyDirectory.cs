using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Execution;
using Cadence.Kernel.Persistence.Tenancy;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Kernel.Persistence.Execution;

/// <summary>
/// Reads studies and organizations through a context bound to the caller's tenant (ADR-2250). Read-only and untracked.
/// </summary>
internal sealed class KernelStudyDirectory(KernelTenantDbContextFactory contexts) : IStudyDirectory
{
    public Task<IReadOnlyList<StudyDirectoryEntry>> ListStudiesAsync(TenantId tenant, CancellationToken cancellationToken = default) =>
        ListStudiesAsync(tenant, includeWithdrawn: false, cancellationToken);

    public async Task<IReadOnlyList<StudyDirectoryEntry>> ListStudiesAsync(
        TenantId tenant,
        bool includeWithdrawn,
        CancellationToken cancellationToken = default)
    {
        await using var db = contexts.Create(tenant);
        var rows = await (
                from s in db.Studies.AsNoTracking()
                join o in db.Organizations.AsNoTracking() on new { s.TenantId, Id = s.SponsorId } equals new { o.TenantId, o.Id }
                where s.TenantId == tenant && (includeWithdrawn || s.IsActive)
                orderby s.StudyCode
                select new StudyDirectoryEntry(
                    s.Id,
                    s.VersionIndex,
                    s.StudyCode,
                    s.Title,
                    s.Phase,
                    o.Id,
                    o.VersionIndex,
                    o.Code,
                    o.Name,
                    db.StudySites.Count(ss => ss.TenantId == tenant && ss.StudyId == s.Id),
                    s.IsActive,
                    s.Status,
                    s.WithdrawnAt,
                    s.WithdrawalReason,
                    s.WithdrawalAttestationId,
                    s.LegalHoldActive,
                    s.RetentionPolicy,
                    s.RetentionUntil))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return rows;
    }

    public async Task<StudyDirectoryEntry?> FindStudyAsync(TenantId tenant, StudyId studyId, CancellationToken cancellationToken = default)
    {
        await using var db = contexts.Create(tenant);
        return await (
                from s in db.Studies.AsNoTracking()
                join o in db.Organizations.AsNoTracking() on new { s.TenantId, Id = s.SponsorId } equals new { o.TenantId, o.Id }
                where s.TenantId == tenant && s.Id == studyId
                select new StudyDirectoryEntry(
                    s.Id,
                    s.VersionIndex,
                    s.StudyCode,
                    s.Title,
                    s.Phase,
                    o.Id,
                    o.VersionIndex,
                    o.Code,
                    o.Name,
                    db.StudySites.Count(ss => ss.TenantId == tenant && ss.StudyId == s.Id),
                    s.IsActive,
                    s.Status,
                    s.WithdrawnAt,
                    s.WithdrawalReason,
                    s.WithdrawalAttestationId,
                    s.LegalHoldActive,
                    s.RetentionPolicy,
                    s.RetentionUntil))
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<StudyDirectoryEntry?> FindStudyByCodeAsync(TenantId tenant, string studyCode, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(studyCode))
        {
            return null;
        }

        var normalized = studyCode.Trim().ToUpperInvariant();
        await using var db = contexts.Create(tenant);
        return await (
                from s in db.Studies.AsNoTracking()
                join o in db.Organizations.AsNoTracking() on new { s.TenantId, Id = s.SponsorId } equals new { o.TenantId, o.Id }
                where s.TenantId == tenant && s.StudyCode.ToUpper() == normalized
                select new StudyDirectoryEntry(
                    s.Id,
                    s.VersionIndex,
                    s.StudyCode,
                    s.Title,
                    s.Phase,
                    o.Id,
                    o.VersionIndex,
                    o.Code,
                    o.Name,
                    db.StudySites.Count(ss => ss.TenantId == tenant && ss.StudyId == s.Id),
                    s.IsActive,
                    s.Status,
                    s.WithdrawnAt,
                    s.WithdrawalReason,
                    s.WithdrawalAttestationId,
                    s.LegalHoldActive,
                    s.RetentionPolicy,
                    s.RetentionUntil))
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<OrganizationDirectoryEntry>> ListOrganizationsAsync(TenantId tenant, CancellationToken cancellationToken = default)
    {
        await using var db = contexts.Create(tenant);
        return await db.Organizations.AsNoTracking()
            .Where(o => o.TenantId == tenant)
            .OrderBy(o => o.Name)
            .ThenBy(o => o.Code)
            .Select(o => new OrganizationDirectoryEntry(o.Id, o.VersionIndex, o.Code, o.Name, o.Kind))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<OrganizationDirectoryEntry?> FindOrganizationAsync(
        TenantId tenant,
        OrganizationId organizationId,
        CancellationToken cancellationToken = default)
    {
        await using var db = contexts.Create(tenant);
        return await db.Organizations.AsNoTracking()
            .Where(o => o.TenantId == tenant && o.Id == organizationId)
            .Select(o => new OrganizationDirectoryEntry(o.Id, o.VersionIndex, o.Code, o.Name, o.Kind))
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<OrganizationDirectoryEntry?> FindOrganizationByCodeAsync(
        TenantId tenant,
        string code,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return null;
        }

        var normalized = code.Trim().ToUpperInvariant();
        await using var db = contexts.Create(tenant);
        return await db.Organizations.AsNoTracking()
            .Where(o => o.TenantId == tenant && o.Code.ToUpper() == normalized)
            .Select(o => new OrganizationDirectoryEntry(o.Id, o.VersionIndex, o.Code, o.Name, o.Kind))
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<SiteDirectoryEntry>> ListSitesAsync(
        TenantId tenant,
        CancellationToken cancellationToken = default)
    {
        await using var db = contexts.Create(tenant);
        return await (
                from s in db.Sites.AsNoTracking()
                join o in db.Organizations.AsNoTracking() on new { s.TenantId, Id = s.InstitutionId } equals new { o.TenantId, o.Id }
                where s.TenantId == tenant && s.IsActive
                orderby s.SiteCode, o.Code
                select new SiteDirectoryEntry(
                    s.Id,
                    s.VersionIndex,
                    o.Id,
                    o.VersionIndex,
                    o.Code,
                    o.Name,
                    s.SiteCode,
                    s.Name,
                    s.Country,
                    s.IsActive,
                    db.StudySites.Count(ss => ss.TenantId == tenant && ss.SiteId == s.Id && ss.IsActive),
                    s.TimeZone))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<SiteDirectoryEntry?> FindSiteAsync(
        TenantId tenant,
        SiteId siteId,
        CancellationToken cancellationToken = default)
    {
        await using var db = contexts.Create(tenant);
        return await (
                from s in db.Sites.AsNoTracking()
                join o in db.Organizations.AsNoTracking() on new { s.TenantId, Id = s.InstitutionId } equals new { o.TenantId, o.Id }
                where s.TenantId == tenant && s.Id == siteId && s.IsActive
                select new SiteDirectoryEntry(
                    s.Id,
                    s.VersionIndex,
                    o.Id,
                    o.VersionIndex,
                    o.Code,
                    o.Name,
                    s.SiteCode,
                    s.Name,
                    s.Country,
                    s.IsActive,
                    db.StudySites.Count(ss => ss.TenantId == tenant && ss.SiteId == s.Id && ss.IsActive),
                    s.TimeZone))
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<SiteDirectoryEntry?> FindSiteByCodeAsync(
        TenantId tenant,
        string siteCode,
        OrganizationId? institutionId = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(siteCode))
        {
            return null;
        }

        var normalized = siteCode.Trim().ToUpperInvariant();
        await using var db = contexts.Create(tenant);
        var sites = db.Sites.AsNoTracking()
            .Where(s => s.TenantId == tenant && s.IsActive && s.SiteCode.ToUpper() == normalized);
        if (institutionId is { } instId)
        {
            sites = sites.Where(s => s.InstitutionId == instId);
        }

        return await (
                from s in sites
                join o in db.Organizations.AsNoTracking() on new { s.TenantId, Id = s.InstitutionId } equals new { o.TenantId, o.Id }
                orderby s.SiteCode, o.Code, s.Id
                select new SiteDirectoryEntry(
                    s.Id,
                    s.VersionIndex,
                    o.Id,
                    o.VersionIndex,
                    o.Code,
                    o.Name,
                    s.SiteCode,
                    s.Name,
                    s.Country,
                    s.IsActive,
                    db.StudySites.Count(ss => ss.TenantId == tenant && ss.SiteId == s.Id && ss.IsActive),
                    s.TimeZone))
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<StudySiteDirectoryEntry>> ListStudySitesAsync(
        TenantId tenant,
        StudyId studyId,
        CancellationToken cancellationToken = default)
    {
        await using var db = contexts.Create(tenant);
        return await (
                from ss in db.StudySites.AsNoTracking()
                join st in db.Studies.AsNoTracking() on new { ss.TenantId, Id = ss.StudyId } equals new { st.TenantId, st.Id }
                join s in db.Sites.AsNoTracking() on new { ss.TenantId, Id = ss.SiteId } equals new { s.TenantId, s.Id }
                join o in db.Organizations.AsNoTracking() on new { s.TenantId, Id = s.InstitutionId } equals new { o.TenantId, o.Id }
                where ss.TenantId == tenant && ss.StudyId == studyId && ss.IsActive
                orderby s.SiteCode, o.Code
                select new StudySiteDirectoryEntry(
                    ss.Id,
                    ss.VersionIndex,
                    st.Id,
                    s.Id,
                    s.VersionIndex,
                    s.SiteCode,
                    s.Name,
                    s.Country,
                    o.Id,
                    o.VersionIndex,
                    o.Code,
                    o.Name,
                    ss.Status,
                    st.StudyCode,
                    st.VersionIndex,
                    ss.IsActive,
                    ss.TimeZone ?? s.TimeZone))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<StudySiteDirectoryEntry?> FindStudySiteAsync(
        TenantId tenant,
        StudySiteId studySiteId,
        CancellationToken cancellationToken = default)
    {
        await using var db = contexts.Create(tenant);
        return await (
                from ss in db.StudySites.AsNoTracking()
                join st in db.Studies.AsNoTracking() on new { ss.TenantId, Id = ss.StudyId } equals new { st.TenantId, st.Id }
                join s in db.Sites.AsNoTracking() on new { ss.TenantId, Id = ss.SiteId } equals new { s.TenantId, s.Id }
                join o in db.Organizations.AsNoTracking() on new { s.TenantId, Id = s.InstitutionId } equals new { o.TenantId, o.Id }
                where ss.TenantId == tenant && ss.Id == studySiteId && ss.IsActive
                select new StudySiteDirectoryEntry(
                    ss.Id,
                    ss.VersionIndex,
                    st.Id,
                    s.Id,
                    s.VersionIndex,
                    s.SiteCode,
                    s.Name,
                    s.Country,
                    o.Id,
                    o.VersionIndex,
                    o.Code,
                    o.Name,
                    ss.Status,
                    st.StudyCode,
                    st.VersionIndex,
                    ss.IsActive,
                    ss.TimeZone ?? s.TimeZone))
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<StudySiteDirectoryEntry?> FindStudySiteBySiteAsync(
        TenantId tenant,
        StudyId studyId,
        SiteId siteId,
        CancellationToken cancellationToken = default)
    {
        await using var db = contexts.Create(tenant);
        return await (
                from ss in db.StudySites.AsNoTracking()
                join st in db.Studies.AsNoTracking() on new { ss.TenantId, Id = ss.StudyId } equals new { st.TenantId, st.Id }
                join s in db.Sites.AsNoTracking() on new { ss.TenantId, Id = ss.SiteId } equals new { s.TenantId, s.Id }
                join o in db.Organizations.AsNoTracking() on new { s.TenantId, Id = s.InstitutionId } equals new { o.TenantId, o.Id }
                where ss.TenantId == tenant && ss.StudyId == studyId && ss.SiteId == siteId && ss.IsActive
                select new StudySiteDirectoryEntry(
                    ss.Id,
                    ss.VersionIndex,
                    st.Id,
                    s.Id,
                    s.VersionIndex,
                    s.SiteCode,
                    s.Name,
                    s.Country,
                    o.Id,
                    o.VersionIndex,
                    o.Code,
                    o.Name,
                    ss.Status,
                    st.StudyCode,
                    st.VersionIndex,
                    ss.IsActive,
                    ss.TimeZone ?? s.TimeZone))
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
    }
}
