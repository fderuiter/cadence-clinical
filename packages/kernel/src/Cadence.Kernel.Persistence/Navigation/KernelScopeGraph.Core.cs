using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Navigation;
using Cadence.Kernel.Application.Simulation;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Domain.Knowledge;
using Cadence.Kernel.Domain.Standards;
using Cadence.Kernel.Domain.Validation;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Lineage;
using Cadence.Kernel.Navigation;
using Cadence.Kernel.Persistence.Lineage;
using Cadence.Kernel.Persistence.Tenancy;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.References;
using Cadence.Kernel.Standards;
using Cadence.Kernel.Validation;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Cadence.Kernel.Persistence.Navigation;

internal sealed partial class KernelScopeGraph
{
    public async Task<SiteId?> FindSiteIdForStudySiteAsync(
        TenantId tenant,
        StudySiteId studySiteId,
        CancellationToken cancellationToken)
    {
        await using var db = contexts.Create(tenant);
        return await db.StudySites.AsNoTracking()
            .Where(ss => ss.TenantId == tenant && ss.Id == studySiteId)
            .Select(ss => (SiteId?)ss.SiteId)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    private static async Task PopulateCoreScopeParentsAsync(
        KernelDbContext db,
        TenantId tenant,
        NodeRef tenantRef,
        Dictionary<string, List<Guid>> byKind,
        Dictionary<NodeRef, ScopeParent> found,
        CancellationToken cancellationToken)
    {
        if (byKind.TryGetValue(NodeKinds.Tenant, out var tenantGuids) && tenantGuids.Contains(tenant.Value))
        {
            var tenantExists = await db.Tenants.AsNoTracking().IgnoreAutoIncludes()
                .AnyAsync(t => t.Id == tenant, cancellationToken)
                .ConfigureAwait(false);
            if (tenantExists)
            {
                found[tenantRef] = new ScopeParent(ZoomParent: null);
            }
        }

        if (byKind.TryGetValue(NodeKinds.Organization, out var orgGuids))
        {
            var organizationIds = orgGuids.Select(OrganizationId.FromGuid).ToList();
            var matched = await db.Organizations.AsNoTracking().IgnoreAutoIncludes()
                .Where(o => o.TenantId == tenant && organizationIds.Contains(o.Id))
                .Select(o => o.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            foreach (var id in matched)
            {
                found[NodeRef.For(id)] = new ScopeParent(tenantRef);
            }
        }

        if (byKind.TryGetValue(NodeKinds.Person, out var personGuids))
        {
            var personIds = personGuids.Select(PersonId.FromGuid).ToList();
            var matched = await (
                    from p in db.People.AsNoTracking().IgnoreAutoIncludes()
                    where personIds.Contains(p.Id)
                        && db.TenantMemberships.IgnoreAutoIncludes().Any(m => m.TenantId == tenant && m.PersonId == p.Id && m.IsActive)
                    select p.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            foreach (var id in matched)
            {
                found[NodeRef.For(id)] = new ScopeParent(tenantRef);
            }
        }

        if (byKind.TryGetValue(NodeKinds.TenantMembership, out var membershipGuids))
        {
            var membershipIds = membershipGuids.Select(TenantMembershipId.FromGuid).ToList();
            var matched = await db.TenantMemberships.AsNoTracking().IgnoreAutoIncludes()
                .Where(m => m.TenantId == tenant && membershipIds.Contains(m.Id))
                .Select(m => m.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            foreach (var id in matched)
            {
                found[NodeRef.For(id)] = new ScopeParent(tenantRef);
            }
        }

        if (byKind.TryGetValue(NodeKinds.Site, out var siteGuids))
        {
            var siteIds = siteGuids.Select(SiteId.FromGuid).ToList();
            var sites = await db.Sites.AsNoTracking().IgnoreAutoIncludes()
                .Where(s => s.TenantId == tenant && siteIds.Contains(s.Id))
                .Select(s => new { s.Id, s.InstitutionId })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            foreach (var site in sites)
            {
                found[NodeRef.For(site.Id)] = new ScopeParent(NodeRef.For(site.InstitutionId), FallbackParent: tenantRef);
            }
        }

        if (byKind.TryGetValue(NodeKinds.Study, out var studyGuids))
        {
            var studyIds = studyGuids.Select(StudyId.FromGuid).ToList();
            var matched = await db.Studies.AsNoTracking().IgnoreAutoIncludes()
                .Where(s => s.TenantId == tenant && studyIds.Contains(s.Id))
                .Select(s => s.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            foreach (var id in matched)
            {
                found[NodeRef.For(id)] = new ScopeParent(tenantRef);
            }
        }

        if (byKind.TryGetValue(NodeKinds.StudySite, out var studySiteGuids))
        {
            var studySiteIds = studySiteGuids.Select(StudySiteId.FromGuid).ToList();
            var studySites = await db.StudySites.AsNoTracking().IgnoreAutoIncludes()
                .Where(ss => ss.TenantId == tenant && studySiteIds.Contains(ss.Id))
                .Select(ss => new { ss.Id, ss.StudyId })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            foreach (var studySite in studySites)
            {
                found[NodeRef.For(studySite.Id)] = new ScopeParent(NodeRef.For(studySite.StudyId), FallbackParent: tenantRef);
            }
        }

        if (byKind.TryGetValue(NodeKinds.Participant, out var participantGuids))
        {
            var participantIds = participantGuids.Select(ParticipantId.FromGuid).ToList();
            var matched = await db.Participants.AsNoTracking().IgnoreAutoIncludes()
                .Where(p => p.TenantId == tenant && participantIds.Contains(p.Id))
                .Select(p => p.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            foreach (var id in matched)
            {
                found[NodeRef.For(id)] = new ScopeParent(tenantRef);
            }
        }

        if (byKind.TryGetValue(NodeKinds.Enrollment, out var enrollmentGuids))
        {
            var enrollmentIds = enrollmentGuids.Select(EnrollmentId.FromGuid).ToList();
            var enrollments = await db.Enrollments.AsNoTracking().IgnoreAutoIncludes()
                .Where(e => e.TenantId == tenant && enrollmentIds.Contains(e.Id))
                .Select(e => new { e.Id, e.StudyId, e.StudySiteId })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            foreach (var enrollment in enrollments)
            {
                found[NodeRef.For(enrollment.Id)] = new ScopeParent(
                    ZoomRules.EnrollmentParent(enrollment.StudyId, enrollment.StudySiteId),
                    FallbackParent: NodeRef.For(enrollment.StudyId));
            }
        }
    }


    private static async Task PopulateCoreScopeNodesAsync(
        KernelDbContext db,
        TenantId tenant,
        NodeRef tenantRef,
        List<NodeRef> distinct,
        Dictionary<NodeRef, ScopeNode> found,
        CancellationToken cancellationToken)
    {
        if (distinct.Any(n => n.Kind == NodeKinds.Tenant && n.Id == tenant.Value))
        {
            var tenantRow = await db.Tenants.AsNoTracking()
                .Where(t => t.Id == tenant)
                .Select(t => new { t.Name, t.Code, t.VersionIndex })
                .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
            if (tenantRow is not null)
            {
                found[tenantRef] = new ScopeNode(
                    new NodeSummary(NodeRef.For(tenant, tenantRow.VersionIndex), tenantRow.Name, tenantRow.Code),
                    ZoomParent: null);
            }
        }

        var organizationIds = distinct.Where(n => n.Kind == NodeKinds.Organization).Select(n => OrganizationId.FromGuid(n.Id)).ToList();
        if (organizationIds.Count > 0)
        {
            var organizations = await db.Organizations.AsNoTracking()
                .Where(o => o.TenantId == tenant && organizationIds.Contains(o.Id))
                .Select(o => new { o.Id, o.Name, o.Code, o.VersionIndex })
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            foreach (var organization in organizations)
            {
                found[NodeRef.For(organization.Id)] = new ScopeNode(
                    new NodeSummary(NodeRef.For(organization.Id, organization.VersionIndex), organization.Name, organization.Code),
                    tenantRef);
            }
        }

        var personIds = distinct.Where(n => n.Kind == NodeKinds.Person).Select(n => PersonId.FromGuid(n.Id)).ToList();
        if (personIds.Count > 0)
        {
            var people = await (
                    from p in db.People.AsNoTracking()
                    where personIds.Contains(p.Id)
                        && db.TenantMemberships.Any(m => m.TenantId == tenant && m.PersonId == p.Id && m.IsActive)
                    select new { p.Id, p.IsActive, p.VersionIndex })
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            foreach (var person in people)
            {
                found[NodeRef.For(person.Id)] = new ScopeNode(
                    new NodeSummary(NodeRef.For(person.Id, person.VersionIndex), "Person", Code: null, person.IsActive ? "Active" : "Inactive"),
                    tenantRef);
            }
        }

        var membershipIds = distinct.Where(n => n.Kind == NodeKinds.TenantMembership).Select(n => TenantMembershipId.FromGuid(n.Id)).ToList();
        if (membershipIds.Count > 0)
        {
            var memberships = await db.TenantMemberships.AsNoTracking()
                .Where(m => m.TenantId == tenant && membershipIds.Contains(m.Id))
                .Select(m => new { m.Id, m.IsActive, m.VersionIndex })
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            foreach (var membership in memberships)
            {
                found[NodeRef.For(membership.Id)] = new ScopeNode(
                    new NodeSummary(NodeRef.For(membership.Id, membership.VersionIndex), "Tenant membership", Code: null, membership.IsActive ? "Active" : "Inactive"),
                    tenantRef);
            }
        }

        var siteIds = distinct.Where(n => n.Kind == NodeKinds.Site).Select(n => SiteId.FromGuid(n.Id)).ToList();
        if (siteIds.Count > 0)
        {
            var sites = await db.Sites.AsNoTracking()
                .Where(s => s.TenantId == tenant && siteIds.Contains(s.Id))
                .Select(s => new { s.Id, s.Name, s.SiteCode, s.InstitutionId, s.VersionIndex })
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            foreach (var site in sites)
            {
                found[NodeRef.For(site.Id)] = new ScopeNode(
                    new NodeSummary(NodeRef.For(site.Id, site.VersionIndex), site.Name, site.SiteCode),
                    NodeRef.For(site.InstitutionId),
                    FallbackParent: tenantRef);
            }
        }

        var studyIds = distinct.Where(n => n.Kind == NodeKinds.Study).Select(n => StudyId.FromGuid(n.Id)).ToList();
        if (studyIds.Count > 0)
        {
            var studies = await db.Studies.AsNoTracking()
                .Where(s => s.TenantId == tenant && studyIds.Contains(s.Id))
                .Select(s => new { s.Id, s.Title, s.StudyCode, s.VersionIndex })
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            foreach (var study in studies)
            {
                found[NodeRef.For(study.Id)] = new ScopeNode(
                    new NodeSummary(NodeRef.For(study.Id, study.VersionIndex), study.Title, study.StudyCode),
                    tenantRef);
            }
        }

        var studySiteIds = distinct.Where(n => n.Kind == NodeKinds.StudySite).Select(n => StudySiteId.FromGuid(n.Id)).ToList();
        if (studySiteIds.Count > 0)
        {
            var studySites = await StudySitesWithSites(db, tenant)
                .Where(x => studySiteIds.Contains(x.Id))
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            foreach (var studySite in studySites)
            {
                found[NodeRef.For(studySite.Id)] = new ScopeNode(
                    StudySiteSummary(studySite),
                    NodeRef.For(studySite.StudyId),
                    studySite.Country,
                    FallbackParent: tenantRef);
            }
        }

        var participantIds = distinct.Where(n => n.Kind == NodeKinds.Participant).Select(n => ParticipantId.FromGuid(n.Id)).ToList();
        if (participantIds.Count > 0)
        {
            var participants = await db.Participants.AsNoTracking()
                .Where(p => p.TenantId == tenant && participantIds.Contains(p.Id))
                .Select(p => new { p.Id, p.VersionIndex })
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            foreach (var participant in participants)
            {
                found[NodeRef.For(participant.Id)] = new ScopeNode(
                    new NodeSummary(NodeRef.For(participant.Id, participant.VersionIndex), "Participant", Code: null),
                    tenantRef);
            }
        }

        var enrollmentIds = distinct.Where(n => n.Kind == NodeKinds.Enrollment).Select(n => EnrollmentId.FromGuid(n.Id)).ToList();
        if (enrollmentIds.Count > 0)
        {
            var enrollments = await db.Enrollments.AsNoTracking()
                .Where(e => e.TenantId == tenant && enrollmentIds.Contains(e.Id))
                .Select(e => new { e.Id, e.SubjectCode, e.StudyId, e.StudySiteId, e.Status, e.VersionIndex })
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            foreach (var enrollment in enrollments)
            {
                found[NodeRef.For(enrollment.Id)] = new ScopeNode(
                    EnrollmentSummary(enrollment.Id, enrollment.SubjectCode, enrollment.Status, enrollment.VersionIndex),
                    ZoomRules.EnrollmentParent(enrollment.StudyId, enrollment.StudySiteId),
                    FallbackParent: NodeRef.For(enrollment.StudyId));
            }
        }
    }


    private static string? SiteLabel(bool hasSite, string? siteCode, string? siteName)
    {
        if (!hasSite)
        {
            return null;
        }

        return string.IsNullOrEmpty(siteCode) ? siteName : siteCode;
    }


    private static IQueryable<StudySiteRow> StudySitesWithSites(KernelDbContext db, TenantId tenant) =>
        from studySite in db.StudySites.AsNoTracking()
        join site in db.Sites.AsNoTracking() on new { studySite.TenantId, Id = studySite.SiteId } equals new { site.TenantId, site.Id }
        where studySite.TenantId == tenant
        select new StudySiteRow
        {
            Id = studySite.Id,
            StudyId = studySite.StudyId,
            VersionIndex = studySite.VersionIndex,
            Status = studySite.Status,
            SiteName = site.Name,
            SiteCode = site.SiteCode,
            Country = site.Country,
        };

    private static NodeSummary EnrollmentSummary(EnrollmentId id, SubjectCode code, EnrollmentStatus status, long versionIndex) =>
        new(NodeRef.For(id, versionIndex), code.Value, code.Value, status.ToString());

    private static NodeSummary StudySiteSummary(StudySiteRow row) =>
        new(NodeRef.For(row.Id, row.VersionIndex), row.SiteName, row.SiteCode, row.Status);


    private sealed class StudySiteRow
    {
        public StudySiteId Id { get; init; }

        public StudyId StudyId { get; init; }

        public long VersionIndex { get; init; }

        public string Status { get; init; } = string.Empty;

        public string SiteName { get; init; } = string.Empty;

        public string SiteCode { get; init; } = string.Empty;

        public string Country { get; init; } = string.Empty;
    }

}
