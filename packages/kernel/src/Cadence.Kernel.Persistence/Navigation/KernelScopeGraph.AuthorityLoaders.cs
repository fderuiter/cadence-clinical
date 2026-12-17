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
    private static async Task<Dictionary<GrantId, ScopeNode>> LoadGrantsAsync(
        KernelDbContext db,
        TenantId tenant,
        IReadOnlyCollection<GrantId> grantIds,
        CancellationToken cancellationToken)
    {
        var rows = await (
                from g in db.Grants.AsNoTracking()
                join r in db.Roles.AsNoTracking()
                    on new { g.TenantId, Id = g.RoleId } equals new { r.TenantId, Id = (RoleId?)r.Id } into roleGroup
                from r in roleGroup.DefaultIfEmpty()
                where g.TenantId == tenant && grantIds.Contains(g.Id)
                select new
                {
                    g.Id,
                    g.Capability,
                    RoleCode = r != null ? r.Code : null,
                    g.ScopeLevel,
                    g.ScopeTargetId,
                    g.ScopeCountry,
                    g.VersionIndex,
                })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var result = new Dictionary<GrantId, ScopeNode>(rows.Count);
        foreach (var grant in rows)
        {
            var label = grant.Capability ?? grant.RoleCode;
            string title;
            if (grant.Capability is not null)
            {
                title = $"{grant.Capability} grant";
            }
            else if (grant.RoleCode is not null)
            {
                title = $"{grant.RoleCode} role grant";
            }
            else
            {
                title = "Role grant";
            }

            var (parent, group, fallback) = ScopedAuthorityParent(tenant, grant.ScopeLevel, grant.ScopeTargetId, grant.ScopeCountry);
            result[grant.Id] = new ScopeNode(
                new NodeSummary(NodeRef.For(grant.Id, grant.VersionIndex), title, label, grant.ScopeLevel.ToString()),
                parent,
                group,
                fallback);
        }

        return result;
    }

    private static async Task<Dictionary<QualificationRequirementId, ScopeNode>> LoadQualificationRequirementsAsync(
        KernelDbContext db,
        TenantId tenant,
        IReadOnlyCollection<QualificationRequirementId> requirementIds,
        CancellationToken cancellationToken)
    {
        var rows = await db.QualificationRequirements.AsNoTracking()
            .Where(r => r.TenantId == tenant && requirementIds.Contains(r.Id))
            .Select(r => new { r.Id, r.Capability, r.QualificationCode, r.ScopeLevel, r.ScopeTargetId, r.ScopeCountry, r.VersionIndex })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var result = new Dictionary<QualificationRequirementId, ScopeNode>(rows.Count);
        foreach (var req in rows)
        {
            var (parent, group, fallback) = ScopedAuthorityParent(tenant, req.ScopeLevel, req.ScopeTargetId, req.ScopeCountry);
            result[req.Id] = new ScopeNode(
                new NodeSummary(
                    NodeRef.For(req.Id, req.VersionIndex),
                    $"Requires {req.QualificationCode} for {req.Capability}",
                    req.QualificationCode,
                    req.ScopeLevel.ToString()),
                parent,
                group,
                fallback);
        }

        return result;
    }

    private static async Task<Dictionary<EffectivityId, ScopeNode>> LoadEffectivitiesAsync(
        KernelDbContext db,
        TenantId tenant,
        IReadOnlyCollection<EffectivityId> effectivityIds,
        CancellationToken cancellationToken)
    {
        var rows = await db.Effectivities.AsNoTracking()
            .Where(e => e.TenantId == tenant && effectivityIds.Contains(e.Id))
            .Select(e => new { e.Id, e.StudyId, e.ScopeLevel, e.ScopeCountry, e.ScopeStudySiteId, e.Status, e.VersionIndex })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var result = new Dictionary<EffectivityId, ScopeNode>(rows.Count);
        foreach (var eff in rows)
        {
            var parent = eff.ScopeLevel == EffectivityLevel.StudySite && eff.ScopeStudySiteId is { IsEmpty: false } effSiteId
                ? NodeRef.For(effSiteId)
                : NodeRef.For(eff.StudyId);
            var group = eff.ScopeLevel == EffectivityLevel.Country ? eff.ScopeCountry : null;
            result[eff.Id] = new ScopeNode(
                new NodeSummary(NodeRef.For(eff.Id, eff.VersionIndex), $"{eff.ScopeLevel} effectivity", Code: null, eff.Status.ToString()),
                parent,
                group,
                FallbackParent: NodeRef.For(eff.StudyId));
        }

        return result;
    }

    private static async Task<Dictionary<CodeSystemVersionId, ScopeNode>> LoadCodeSystemVersionsAsync(
        KernelDbContext db,
        TenantId tenant,
        NodeRef tenantRef,
        IReadOnlyCollection<CodeSystemVersionId> codeSystemVersionIds,
        CancellationToken cancellationToken)
    {
        var rows = await (
                from v in db.CodeSystemVersions.AsNoTracking()
                join cs in db.CodeSystems.AsNoTracking()
                    on new { v.TenantId, Id = v.CodeSystemId } equals new { cs.TenantId, cs.Id } into csGroup
                from cs in csGroup.DefaultIfEmpty()
                where v.TenantId == tenant && codeSystemVersionIds.Contains(v.Id)
                select new { v.Id, v.CodeSystemId, v.Version, v.VersionIndex, SystemName = cs != null ? cs.Name : null })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var result = new Dictionary<CodeSystemVersionId, ScopeNode>(rows.Count);
        foreach (var csv in rows)
        {
            var title = csv.SystemName is not null ? $"{csv.SystemName} {csv.Version}" : csv.Version;
            result[csv.Id] = new ScopeNode(
                new NodeSummary(NodeRef.For(csv.Id, csv.VersionIndex), title, csv.Version),
                NodeRef.For(csv.CodeSystemId),
                FallbackParent: tenantRef);
        }

        return result;
    }

    private static async Task<Dictionary<SubscriptionId, ScopeNode>> LoadSubscriptionsAsync(
        KernelDbContext db,
        TenantId tenant,
        NodeRef tenantRef,
        IReadOnlyCollection<SubscriptionId> subscriptionIds,
        CancellationToken cancellationToken)
    {
        var subscriptions = await db.Subscriptions.AsNoTracking()
            .Where(s => s.TenantId == tenant && subscriptionIds.Contains(s.Id))
            .Select(s => new { s.Id, s.VersionIndex })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        if (subscriptions.Count == 0)
        {
            return [];
        }

        var matchedIds = subscriptions.Select(s => s.Id).ToList();
        var openPeriods = await db.SubscriptionPeriods.AsNoTracking()
            .Where(p => p.TenantId == tenant && matchedIds.Contains(p.SubscriptionId) && p.Period.Recorded.IsOpen)
            .OrderByDescending(p => p.Period.Valid.Start)
            .Select(p => new { p.SubscriptionId, p.Tier, p.Status })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var periodBySub = new Dictionary<SubscriptionId, (string Tier, string Status)>();
        foreach (var p in openPeriods)
        {
            periodBySub.TryAdd(p.SubscriptionId, (p.Tier.ToString(), p.Status.ToString()));
        }

        var result = new Dictionary<SubscriptionId, ScopeNode>(subscriptions.Count);
        foreach (var sub in subscriptions)
        {
            var hasPeriod = periodBySub.TryGetValue(sub.Id, out var period);
            result[sub.Id] = new ScopeNode(
                new NodeSummary(
                    NodeRef.For(sub.Id, sub.VersionIndex),
                    hasPeriod ? $"{period.Tier} subscription" : "Subscription",
                    hasPeriod ? period.Tier : null,
                    hasPeriod ? period.Status : null),
                tenantRef);
        }

        return result;
    }


    private static async Task<ScopeNode?> ConceptAsync(
        KernelDbContext db, TenantId tenant, NodeRef tenantRef, NodeRef node, CancellationToken cancellationToken) =>
        (await LoadConceptsAsync(db, tenant, tenantRef, [node], cancellationToken).ConfigureAwait(false))
            .GetValueOrDefault(ConceptId.FromGuid(node.Id));

    private static async Task<Dictionary<ConceptId, ScopeNode>> LoadConceptsAsync(
        KernelDbContext db,
        TenantId tenant,
        NodeRef tenantRef,
        IReadOnlyCollection<NodeRef> requestedNodes,
        CancellationToken cancellationToken)
    {
        var result = new Dictionary<ConceptId, ScopeNode>(requestedNodes.Count);
        var requestedByConcept = new Dictionary<ConceptId, long?>();
        foreach (var node in requestedNodes)
        {
            requestedByConcept.TryAdd(ConceptId.FromGuid(node.Id), node.Version);
        }

        var conceptIds = requestedByConcept.Keys.ToList();
        var concepts = await db.Concepts.AsNoTracking()
            .Where(c => c.TenantId == tenant && conceptIds.Contains(c.Id))
            .Select(c => new { c.Id, c.PreferredLabel, c.ExternalCode, c.Status, c.Version })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        if (concepts.Count == 0)
        {
            return result;
        }

        var revisionConceptIds = concepts
            .Where(c => requestedByConcept.TryGetValue(c.Id, out var reqVer)
                && reqVer is { } rv
                && rv != c.Version
                && rv <= int.MaxValue)
            .Select(c => c.Id)
            .ToList();
        var revisionLabels = revisionConceptIds.Count == 0
            ? []
            : (await db.ConceptRevisions.AsNoTracking()
                .Where(r => r.TenantId == tenant && revisionConceptIds.Contains(r.ConceptId))
                .Select(r => new { r.ConceptId, r.Version, r.PreferredLabel })
                .ToListAsync(cancellationToken).ConfigureAwait(false))
                .ToDictionary(r => (r.ConceptId, r.Version), r => r.PreferredLabel);

        foreach (var concept in concepts)
        {
            var label = concept.PreferredLabel;
            long resolvedVersion = concept.Version;
            if (requestedByConcept.TryGetValue(concept.Id, out var reqVer)
                && reqVer is { } requestedVersion
                && requestedVersion != concept.Version
                && requestedVersion <= int.MaxValue
                && revisionLabels.TryGetValue((concept.Id, (int)requestedVersion), out var revisionLabel)
                && !string.IsNullOrWhiteSpace(revisionLabel))
            {
                label = revisionLabel;
                resolvedVersion = requestedVersion;
            }

            result[concept.Id] = new ScopeNode(
                new NodeSummary(NodeRef.For(concept.Id, resolvedVersion), label, concept.ExternalCode, concept.Status.ToString()),
                tenantRef);
        }

        return result;
    }

}
