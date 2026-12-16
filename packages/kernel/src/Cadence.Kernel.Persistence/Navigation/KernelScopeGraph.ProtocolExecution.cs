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
    private static async Task PopulateProtocolAndExecutionParentsAsync(
        KernelDbContext db,
        TenantId tenant,
        Dictionary<string, List<Guid>> byKind,
        Dictionary<NodeRef, ScopeParent> found,
        CancellationToken cancellationToken)
    {
        if (byKind.TryGetValue(NodeKinds.CollectionInstance, out var instanceGuids))
        {
            var instanceIds = instanceGuids.Select(CollectionInstanceId.FromGuid).ToList();
            var instances = await db.CollectionInstances.AsNoTracking().IgnoreAutoIncludes()
                .Where(c => c.TenantId == tenant && instanceIds.Contains(c.Id))
                .Select(c => new { c.Id, c.EnrollmentId, c.StudyId })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            foreach (var instance in instances)
            {
                found[NodeRef.For(instance.Id)] = new ScopeParent(
                    NodeRef.For(instance.EnrollmentId),
                    FallbackParent: NodeRef.For(instance.StudyId));
            }
        }

        if (byKind.TryGetValue(NodeKinds.Observation, out var observationGuids))
        {
            var observationIds = observationGuids.Select(ObservationId.FromGuid).ToList();
            var observations = await db.Observations.AsNoTracking().IgnoreAutoIncludes()
                .Where(o => o.TenantId == tenant && observationIds.Contains(o.Id))
                .Select(o => new { o.Id, o.EnrollmentId, o.StudyId })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            if (observations.Count > 0)
            {
                var matchedIds = observations.Select(o => o.Id).ToList();
                var members = await db.Set<CollectionInstanceMember>().AsNoTracking().IgnoreAutoIncludes()
                    .Where(m => m.TenantId == tenant && matchedIds.Contains(m.ObservationId))
                    .Select(m => new { m.ObservationId, m.CollectionInstanceId })
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);
                var instanceByObservation = new Dictionary<ObservationId, CollectionInstanceId>(members.Count);
                foreach (var member in members)
                {
                    instanceByObservation.TryAdd(member.ObservationId, member.CollectionInstanceId);
                }

                foreach (var observation in observations)
                {
                    var parentRef = instanceByObservation.TryGetValue(observation.Id, out var instanceId)
                        ? NodeRef.For(instanceId)
                        : NodeRef.For(observation.EnrollmentId);
                    found[NodeRef.For(observation.Id)] = new ScopeParent(
                        parentRef,
                        FallbackParent: NodeRef.For(observation.StudyId));
                }
            }
        }

        if (byKind.TryGetValue(NodeKinds.ProtocolVersion, out var protocolVersionGuids))
        {
            var protocolVersionIds = protocolVersionGuids.Select(ProtocolVersionId.FromGuid).ToList();
            var protocolVersions = await db.ProtocolVersions.AsNoTracking().IgnoreAutoIncludes()
                .Where(p => p.TenantId == tenant && protocolVersionIds.Contains(p.Id))
                .Select(p => new { p.Id, p.StudyId })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            foreach (var pv in protocolVersions)
            {
                found[NodeRef.For(pv.Id)] = new ScopeParent(NodeRef.For(pv.StudyId));
            }
        }

        if (byKind.TryGetValue(NodeKinds.FormVersionSnapshot, out var snapshotGuids))
        {
            var snapshotIds = snapshotGuids.Select(FormVersionSnapshotId.FromGuid).ToList();
            var snapshots = await db.FormVersionSnapshots.AsNoTracking().IgnoreAutoIncludes()
                .Where(s => s.TenantId == tenant && snapshotIds.Contains(s.Id))
                .Select(s => new { s.Id, s.ProtocolVersionId, s.StudyId })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            foreach (var snapshot in snapshots)
            {
                found[NodeRef.For(snapshot.Id)] = new ScopeParent(
                    NodeRef.For(snapshot.ProtocolVersionId),
                    FallbackParent: NodeRef.For(snapshot.StudyId));
            }
        }

        if (byKind.TryGetValue(NodeKinds.ProtocolElement, out var elementGuids))
        {
            var edges = await db.LineageEdges.AsNoTracking().IgnoreAutoIncludes()
                .Where(e => e.TenantId == tenant
                    && e.ToKind == NodeKinds.ProtocolElement
                    && elementGuids.Contains(e.ToId)
                    && e.FromKind == NodeKinds.ProtocolVersion
                    && e.Kind == LineageEdgeKind.GovernedBy)
                .OrderByDescending(e => e.RecordedAt)
                .ThenByDescending(e => e.Id)
                .Select(e => new { e.ToId, e.FromId })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            if (edges.Count > 0)
            {
                var governingByElement = new Dictionary<Guid, ProtocolVersionId>();
                foreach (var edge in edges)
                {
                    governingByElement.TryAdd(edge.ToId, ProtocolVersionId.FromGuid(edge.FromId));
                }

                var versionIds = governingByElement.Values.Distinct().ToList();
                var studyByVersion = await db.ProtocolVersions.AsNoTracking().IgnoreAutoIncludes()
                    .Where(p => p.TenantId == tenant && versionIds.Contains(p.Id))
                    .Select(p => new { p.Id, p.StudyId })
                    .ToDictionaryAsync(p => p.Id, p => p.StudyId, cancellationToken)
                    .ConfigureAwait(false);
                var governedGuids = governingByElement.Keys.ToList();
                var recordedNodes = (await db.LineageNodes.AsNoTracking().IgnoreAutoIncludes()
                        .Where(n => n.TenantId == tenant && n.Kind == NodeKinds.ProtocolElement && governedGuids.Contains(n.NodeId))
                        .Select(n => n.NodeId)
                        .Distinct()
                        .ToListAsync(cancellationToken)
                        .ConfigureAwait(false))
                    .ToHashSet();

                foreach (var (elementGuid, versionId) in governingByElement)
                {
                    if (studyByVersion.TryGetValue(versionId, out var studyId) && recordedNodes.Contains(elementGuid))
                    {
                        found[NodeRef.For(ProtocolElementId.FromGuid(elementGuid))] = new ScopeParent(
                            NodeRef.For(versionId),
                            FallbackParent: NodeRef.For(studyId));
                    }
                }
            }
        }

        if (byKind.TryGetValue(NodeKinds.FormQuery, out var queryGuids))
        {
            var edges = await db.LineageEdges.AsNoTracking().IgnoreAutoIncludes()
                .Where(e => e.TenantId == tenant
                    && e.ToKind == NodeKinds.FormQuery
                    && queryGuids.Contains(e.ToId)
                    && e.FromKind == NodeKinds.Enrollment
                    && e.Kind == LineageEdgeKind.GovernedBy)
                .OrderByDescending(e => e.RecordedAt)
                .ThenByDescending(e => e.Id)
                .Select(e => new { e.ToId, e.FromId })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            if (edges.Count > 0)
            {
                var governingByQuery = new Dictionary<Guid, Guid>();
                foreach (var edge in edges)
                {
                    governingByQuery.TryAdd(edge.ToId, edge.FromId);
                }

                var governedGuids = governingByQuery.Keys.ToList();
                var recordedNodes = (await db.LineageNodes.AsNoTracking().IgnoreAutoIncludes()
                        .Where(n => n.TenantId == tenant && n.Kind == NodeKinds.FormQuery && governedGuids.Contains(n.NodeId))
                        .Select(n => n.NodeId)
                        .Distinct()
                        .ToListAsync(cancellationToken)
                        .ConfigureAwait(false))
                    .ToHashSet();

                foreach (var (queryGuid, enrollmentGuid) in governingByQuery)
                {
                    if (recordedNodes.Contains(queryGuid))
                    {
                        found[NodeRef.For(FormQueryId.FromGuid(queryGuid))] = new ScopeParent(
                            NodeRef.For(EnrollmentId.FromGuid(enrollmentGuid)));
                    }
                }
            }
        }

        if (byKind.TryGetValue(NodeKinds.StudyStandardsProfile, out var profileGuids))
        {
            var profileIds = profileGuids.Select(StudyStandardsProfileId.FromGuid).ToList();
            var profiles = await db.Set<StudyStandardsProfile>().AsNoTracking().IgnoreAutoIncludes()
                .Where(p => p.TenantId == tenant && profileIds.Contains(p.Id))
                .Select(p => new { p.Id, p.StudyId })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            foreach (var profile in profiles)
            {
                found[NodeRef.For(profile.Id)] = new ScopeParent(NodeRef.For(profile.StudyId));
            }
        }
    }


    private static async Task PopulateProtocolAndExecutionNodesAsync(
        KernelDbContext db,
        TenantId tenant,
        List<NodeRef> distinct,
        Dictionary<NodeRef, ScopeNode> found,
        CancellationToken cancellationToken)
    {
        var collectionInstanceIds = distinct.Where(n => n.Kind == NodeKinds.CollectionInstance).Select(n => CollectionInstanceId.FromGuid(n.Id)).ToList();
        if (collectionInstanceIds.Count > 0)
        {
            foreach (var (instanceId, scopeNode) in await LoadCollectionInstancesAsync(db, tenant, collectionInstanceIds, cancellationToken).ConfigureAwait(false))
            {
                found[NodeRef.For(instanceId)] = scopeNode;
            }
        }

        var observationIds = distinct.Where(n => n.Kind == NodeKinds.Observation).Select(n => ObservationId.FromGuid(n.Id)).ToList();
        if (observationIds.Count > 0)
        {
            foreach (var (observationId, scopeNode) in await LoadObservationsAsync(db, tenant, observationIds, cancellationToken).ConfigureAwait(false))
            {
                found[NodeRef.For(observationId)] = scopeNode;
            }
        }

        var protocolVersionIds = distinct.Where(n => n.Kind == NodeKinds.ProtocolVersion).Select(n => ProtocolVersionId.FromGuid(n.Id)).ToList();
        if (protocolVersionIds.Count > 0)
        {
            var protocolVersions = await db.ProtocolVersions.AsNoTracking()
                .Where(p => p.TenantId == tenant && protocolVersionIds.Contains(p.Id))
                .Select(p => new { p.Id, p.StudyId, p.Number, p.Status, p.VersionIndex })
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            foreach (var pv in protocolVersions)
            {
                found[NodeRef.For(pv.Id)] = new ScopeNode(
                    new NodeSummary(
                        NodeRef.For(pv.Id, pv.VersionIndex),
                        $"Protocol version {pv.Number}",
                        $"v{pv.Number}",
                        pv.Status.ToString()),
                    NodeRef.For(pv.StudyId));
            }
        }

        var snapshotIds = distinct.Where(n => n.Kind == NodeKinds.FormVersionSnapshot).Select(n => FormVersionSnapshotId.FromGuid(n.Id)).ToList();
        if (snapshotIds.Count > 0)
        {
            var snapshots = await db.FormVersionSnapshots.AsNoTracking()
                .Where(s => s.TenantId == tenant && snapshotIds.Contains(s.Id))
                .Select(s => new { s.Id, s.StudyId, s.ProtocolVersionId, s.FormId, s.VersionIndex })
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            foreach (var snapshot in snapshots)
            {
                found[NodeRef.For(snapshot.Id)] = new ScopeNode(
                    new NodeSummary(
                        NodeRef.For(snapshot.Id, snapshot.VersionIndex),
                        $"Form version snapshot {snapshot.FormId}",
                        snapshot.FormId),
                    NodeRef.For(snapshot.ProtocolVersionId),
                    FallbackParent: NodeRef.For(snapshot.StudyId));
            }
        }

        var protocolElementGuids = distinct.Where(n => n.Kind == NodeKinds.ProtocolElement).Select(n => n.Id).ToList();
        if (protocolElementGuids.Count > 0)
        {
            foreach (var (elementGuid, scopeNode) in await LoadProtocolElementsAsync(db, tenant, protocolElementGuids, cancellationToken).ConfigureAwait(false))
            {
                found[NodeRef.For(ProtocolElementId.FromGuid(elementGuid))] = scopeNode;
            }
        }

        var formQueryGuids = distinct.Where(n => n.Kind == NodeKinds.FormQuery).Select(n => n.Id).ToList();
        if (formQueryGuids.Count > 0)
        {
            foreach (var (queryGuid, scopeNode) in await LoadFormQueriesAsync(db, tenant, formQueryGuids, cancellationToken).ConfigureAwait(false))
            {
                found[NodeRef.For(FormQueryId.FromGuid(queryGuid))] = scopeNode;
            }
        }

        var profileIds = distinct.Where(n => n.Kind == NodeKinds.StudyStandardsProfile).Select(n => StudyStandardsProfileId.FromGuid(n.Id)).ToList();
        if (profileIds.Count > 0)
        {
            var profiles = await db.Set<StudyStandardsProfile>().AsNoTracking()
                .Where(p => p.TenantId == tenant && profileIds.Contains(p.Id))
                .Select(p => new { p.Id, p.StudyId, p.VersionIndex })
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            foreach (var profile in profiles)
            {
                found[NodeRef.For(profile.Id)] = new ScopeNode(
                    new NodeSummary(NodeRef.For(profile.Id, profile.VersionIndex), "Study standards", Code: null),
                    NodeRef.For(profile.StudyId));
            }
        }
    }


    /// <summary>
    /// Protocol elements (ADR-2474) sit under the protocol version that last governed them, at their latest lineage
    /// version, labelled with their element id from that version's content.
    /// </summary>
    private static async Task<Dictionary<Guid, ScopeNode>> LoadProtocolElementsAsync(
        KernelDbContext db,
        TenantId tenant,
        IReadOnlyCollection<Guid> elementGuids,
        CancellationToken cancellationToken)
    {
        var result = new Dictionary<Guid, ScopeNode>(elementGuids.Count);
        var edges = await db.LineageEdges.AsNoTracking()
            .Where(e => e.TenantId == tenant
                && e.ToKind == NodeKinds.ProtocolElement
                && elementGuids.Contains(e.ToId)
                && e.FromKind == NodeKinds.ProtocolVersion
                && e.Kind == LineageEdgeKind.GovernedBy)
            .OrderByDescending(e => e.RecordedAt)
            .ThenByDescending(e => e.Id)
            .Select(e => new { e.ToId, e.FromId })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        if (edges.Count == 0)
        {
            return result;
        }

        var governingByElement = new Dictionary<Guid, ProtocolVersionId>();
        foreach (var edge in edges)
        {
            governingByElement.TryAdd(edge.ToId, ProtocolVersionId.FromGuid(edge.FromId));
        }

        var versionIds = governingByElement.Values.Distinct().ToList();
        var owners = await db.ProtocolVersions.AsNoTracking()
            .Where(p => p.TenantId == tenant && versionIds.Contains(p.Id))
            .Select(p => new { p.Id, p.StudyId, p.Content })
            .ToDictionaryAsync(p => p.Id, cancellationToken).ConfigureAwait(false);
        var governedGuids = governingByElement.Keys.ToList();
        var latestVersions = await db.LineageNodes.AsNoTracking()
            .Where(n => n.TenantId == tenant && n.Kind == NodeKinds.ProtocolElement && governedGuids.Contains(n.NodeId))
            .GroupBy(n => n.NodeId)
            .Select(g => new { ElementGuid = g.Key, Latest = g.Max(n => (long?)n.Version) })
            .ToDictionaryAsync(x => x.ElementGuid, x => x.Latest, cancellationToken).ConfigureAwait(false);

        var elementsByVersion = new Dictionary<ProtocolVersionId, IReadOnlyList<string>?>();
        foreach (var (versionId, owner) in owners)
        {
            var diff = ProtocolStructuralDiff.Compare(null, owner.Content);
            elementsByVersion[versionId] = diff.IsSuccess
                ? [.. diff.Value!.Select(c => c.ElementId).Where(e => e != ProtocolStructuralDiff.RootId)]
                : null;
        }

        foreach (var (elementGuid, versionId) in governingByElement)
        {
            if (!owners.TryGetValue(versionId, out var owner)
                || !latestVersions.TryGetValue(elementGuid, out var latest)
                || latest is null)
            {
                continue;
            }

            var id = ProtocolElementId.FromGuid(elementGuid);
            var elementId = elementsByVersion.GetValueOrDefault(versionId)?
                .FirstOrDefault(e => ProtocolElementId.For(owner.StudyId, e) == id);
            result[elementGuid] = new ScopeNode(
                new NodeSummary(NodeRef.For(id, latest.Value), elementId is null ? "Protocol element" : $"Protocol element {elementId}", elementId),
                NodeRef.For(versionId),
                FallbackParent: NodeRef.For(owner.StudyId));
        }

        return result;
    }

    private static (NodeRef Parent, string? Group, NodeRef? FallbackParent) ScopedAuthorityParent(
        TenantId tenant,
        ScopeLevel scopeLevel,
        Guid? scopeTargetId,
        string? scopeCountry)
    {
        var tenantRef = NodeRef.For(tenant);
        return (scopeLevel, scopeTargetId) switch
        {
            (ScopeLevel.StudySite, { } siteGuid) => (NodeRef.For(StudySiteId.FromGuid(siteGuid)), null, tenantRef),
            (ScopeLevel.Study, { } studyGuid) => (NodeRef.For(StudyId.FromGuid(studyGuid)), null, tenantRef),
            (ScopeLevel.StudyCountry, { } countryStudyGuid) => (NodeRef.For(StudyId.FromGuid(countryStudyGuid)), scopeCountry, tenantRef),
            (ScopeLevel.Organization, { } orgGuid) => (NodeRef.For(OrganizationId.FromGuid(orgGuid)), null, tenantRef),
            _ => (tenantRef, null, null),
        };
    }

    private static async Task<Dictionary<ArtifactVersionId, ScopeNode>> LoadArtifactVersionsAsync(
        KernelDbContext db,
        TenantId tenant,
        NodeRef tenantRef,
        IReadOnlyCollection<ArtifactVersionId> artifactVersionIds,
        CancellationToken cancellationToken)
    {
        var rows = await (
                from v in db.ArtifactVersions.AsNoTracking()
                join a in db.Artifacts.AsNoTracking()
                    on new { v.TenantId, Id = v.ArtifactId } equals new { a.TenantId, a.Id } into artifactGroup
                from a in artifactGroup.DefaultIfEmpty()
                where v.TenantId == tenant && artifactVersionIds.Contains(v.Id)
                select new { v.Id, v.ArtifactId, v.Number, Title = a != null ? a.Title : null, StudyId = a != null ? a.StudyId : null })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var result = new Dictionary<ArtifactVersionId, ScopeNode>(rows.Count);
        foreach (var av in rows)
        {
            var title = av.Title is not null ? $"{av.Title} v{av.Number}" : $"Artifact v{av.Number}";
            var fallback = av.StudyId is { } avStudyId ? NodeRef.For(avStudyId) : tenantRef;
            result[av.Id] = new ScopeNode(
                new NodeSummary(NodeRef.For(av.Id, 1), title, $"v{av.Number}"),
                NodeRef.For(av.ArtifactId),
                FallbackParent: fallback);
        }

        return result;
    }


    private static async Task<Dictionary<ProtocolVersionId, ProtocolDesign?>> LoadDesignsByVersionAsync(
        KernelDbContext db,
        TenantId tenant,
        IEnumerable<ProtocolVersionId> protocolVersionIds,
        CancellationToken cancellationToken)
    {
        var versionIds = protocolVersionIds.Distinct().ToList();
        if (versionIds.Count == 0)
        {
            return [];
        }

        return (await db.ProtocolVersions.AsNoTracking()
                .Where(v => v.TenantId == tenant && versionIds.Contains(v.Id))
                .Select(v => new { v.Id, v.Content })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
            .ToDictionary(
                v => v.Id,
                v => ProtocolDesignDocument.Read(v.Content).Design);
    }

}
