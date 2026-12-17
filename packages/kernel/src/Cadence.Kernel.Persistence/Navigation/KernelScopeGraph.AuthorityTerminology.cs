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
    private static async Task PopulateAuthorityAndTerminologyParentsAsync(
        KernelDbContext db,
        TenantId tenant,
        NodeRef tenantRef,
        Dictionary<string, List<Guid>> byKind,
        Dictionary<NodeRef, ScopeParent> found,
        CancellationToken cancellationToken)
    {
        if (byKind.TryGetValue(NodeKinds.Role, out var roleGuids))
        {
            var roleIds = roleGuids.Select(RoleId.FromGuid).ToList();
            var matched = await db.Roles.AsNoTracking().IgnoreAutoIncludes()
                .Where(r => r.TenantId == tenant && roleIds.Contains(r.Id))
                .Select(r => r.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            foreach (var id in matched)
            {
                found[NodeRef.For(id)] = new ScopeParent(tenantRef);
            }
        }

        if (byKind.TryGetValue(NodeKinds.Grant, out var grantGuids))
        {
            var grantIds = grantGuids.Select(GrantId.FromGuid).ToList();
            var grants = await db.Grants.AsNoTracking().IgnoreAutoIncludes()
                .Where(g => g.TenantId == tenant && grantIds.Contains(g.Id))
                .Select(g => new { g.Id, g.ScopeLevel, g.ScopeTargetId, g.ScopeCountry })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            foreach (var grant in grants)
            {
                var (parent, _, fallback) = ScopedAuthorityParent(tenant, grant.ScopeLevel, grant.ScopeTargetId, grant.ScopeCountry);
                found[NodeRef.For(grant.Id)] = new ScopeParent(parent, fallback);
            }
        }

        if (byKind.TryGetValue(NodeKinds.Qualification, out var qualificationGuids))
        {
            var qualificationIds = qualificationGuids.Select(QualificationId.FromGuid).ToList();
            var matched = await db.Qualifications.AsNoTracking().IgnoreAutoIncludes()
                .Where(q => q.TenantId == tenant && qualificationIds.Contains(q.Id))
                .Select(q => q.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            foreach (var id in matched)
            {
                found[NodeRef.For(id)] = new ScopeParent(tenantRef);
            }
        }

        if (byKind.TryGetValue(NodeKinds.QualificationRequirement, out var requirementGuids))
        {
            var requirementIds = requirementGuids.Select(QualificationRequirementId.FromGuid).ToList();
            var requirements = await db.QualificationRequirements.AsNoTracking().IgnoreAutoIncludes()
                .Where(r => r.TenantId == tenant && requirementIds.Contains(r.Id))
                .Select(r => new { r.Id, r.ScopeLevel, r.ScopeTargetId, r.ScopeCountry })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            foreach (var requirement in requirements)
            {
                var (parent, _, fallback) = ScopedAuthorityParent(tenant, requirement.ScopeLevel, requirement.ScopeTargetId, requirement.ScopeCountry);
                found[NodeRef.For(requirement.Id)] = new ScopeParent(parent, fallback);
            }
        }

        if (byKind.TryGetValue(NodeKinds.Effectivity, out var effectivityGuids))
        {
            var effectivityIds = effectivityGuids.Select(EffectivityId.FromGuid).ToList();
            var effectivities = await db.Effectivities.AsNoTracking().IgnoreAutoIncludes()
                .Where(e => e.TenantId == tenant && effectivityIds.Contains(e.Id))
                .Select(e => new { e.Id, e.StudyId, e.ScopeLevel, e.ScopeStudySiteId })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            foreach (var eff in effectivities)
            {
                var parent = eff.ScopeLevel == EffectivityLevel.StudySite && eff.ScopeStudySiteId is { IsEmpty: false } effSiteId
                    ? NodeRef.For(effSiteId)
                    : NodeRef.For(eff.StudyId);
                found[NodeRef.For(eff.Id)] = new ScopeParent(parent, FallbackParent: NodeRef.For(eff.StudyId));
            }
        }

        if (byKind.TryGetValue(NodeKinds.CodeSystem, out var codeSystemGuids))
        {
            var codeSystemIds = codeSystemGuids.Select(CodeSystemId.FromGuid).ToList();
            var matched = await db.CodeSystems.AsNoTracking().IgnoreAutoIncludes()
                .Where(cs => cs.TenantId == tenant && codeSystemIds.Contains(cs.Id))
                .Select(cs => cs.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            foreach (var id in matched)
            {
                found[NodeRef.For(id)] = new ScopeParent(tenantRef);
            }
        }

        if (byKind.TryGetValue(NodeKinds.CodeSystemVersion, out var csvGuids))
        {
            var csvIds = csvGuids.Select(CodeSystemVersionId.FromGuid).ToList();
            var versions = await db.CodeSystemVersions.AsNoTracking().IgnoreAutoIncludes()
                .Where(v => v.TenantId == tenant && csvIds.Contains(v.Id))
                .Select(v => new { v.Id, v.CodeSystemId })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            foreach (var csv in versions)
            {
                found[NodeRef.For(csv.Id)] = new ScopeParent(NodeRef.For(csv.CodeSystemId), FallbackParent: tenantRef);
            }
        }

        if (byKind.TryGetValue(NodeKinds.Concept, out var conceptGuids))
        {
            var conceptIds = conceptGuids.Select(ConceptId.FromGuid).ToList();
            var matched = await db.Concepts.AsNoTracking().IgnoreAutoIncludes()
                .Where(c => c.TenantId == tenant && conceptIds.Contains(c.Id))
                .Select(c => c.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            foreach (var id in matched)
            {
                found[NodeRef.For(id)] = new ScopeParent(tenantRef);
            }
        }

        if (byKind.TryGetValue(NodeKinds.ConceptMapping, out var mappingGuids))
        {
            var mappingIds = mappingGuids.Select(ConceptMappingId.FromGuid).ToList();
            var mappings = await db.ConceptMappings.AsNoTracking().IgnoreAutoIncludes()
                .Where(m => m.TenantId == tenant && mappingIds.Contains(m.Id))
                .Select(m => new { m.Id, m.ConceptId })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            foreach (var mapping in mappings)
            {
                found[NodeRef.For(mapping.Id)] = new ScopeParent(NodeRef.For(mapping.ConceptId), FallbackParent: tenantRef);
            }
        }

        if (byKind.TryGetValue(NodeKinds.WorkQueueDefinition, out var workQueueGuids))
        {
            var workQueueIds = workQueueGuids.Select(WorkQueueDefinitionId.FromGuid).ToList();
            var matched = await db.WorkQueueDefinitions.AsNoTracking().IgnoreAutoIncludes()
                .Where(q => q.TenantId == tenant && workQueueIds.Contains(q.Id))
                .Select(q => q.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            foreach (var id in matched)
            {
                found[NodeRef.For(id)] = new ScopeParent(tenantRef);
            }
        }

        if (byKind.TryGetValue(NodeKinds.LibraryItem, out var libraryItemGuids))
        {
            var libraryItemIds = libraryItemGuids.Select(LibraryItemId.FromGuid).ToList();
            var matched = await db.Set<LibraryItem>().AsNoTracking().IgnoreAutoIncludes()
                .Where(i => i.TenantId == tenant && libraryItemIds.Contains(i.Id))
                .Select(i => i.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            foreach (var id in matched)
            {
                found[NodeRef.For(id)] = new ScopeParent(tenantRef);
            }
        }

        if (byKind.TryGetValue(NodeKinds.StandardVersion, out var standardVersionGuids))
        {
            var standardVersionIds = standardVersionGuids.Select(StandardVersionId.FromGuid).ToList();
            var matched = await db.Set<StandardVersion>().AsNoTracking().IgnoreAutoIncludes()
                .Where(s => s.TenantId == tenant && standardVersionIds.Contains(s.Id))
                .Select(s => s.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            foreach (var id in matched)
            {
                found[NodeRef.For(id)] = new ScopeParent(tenantRef);
            }
        }

        if (byKind.TryGetValue(NodeKinds.Subscription, out var subscriptionGuids))
        {
            var subscriptionIds = subscriptionGuids.Select(SubscriptionId.FromGuid).ToList();
            var matched = await db.Subscriptions.AsNoTracking().IgnoreAutoIncludes()
                .Where(s => s.TenantId == tenant && subscriptionIds.Contains(s.Id))
                .Select(s => s.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            foreach (var id in matched)
            {
                found[NodeRef.For(id)] = new ScopeParent(tenantRef);
            }
        }

        if (byKind.TryGetValue(NodeKinds.ProductEntitlement, out var entitlementGuids))
        {
            var entitlementIds = entitlementGuids.Select(ProductEntitlementId.FromGuid).ToList();
            var entitlements = await db.ProductEntitlements.AsNoTracking().IgnoreAutoIncludes()
                .Where(e => e.TenantId == tenant && entitlementIds.Contains(e.Id))
                .Select(e => new { e.Id, e.SubscriptionId })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            foreach (var entitlement in entitlements)
            {
                found[NodeRef.For(entitlement.Id)] = new ScopeParent(
                    NodeRef.For(entitlement.SubscriptionId),
                    FallbackParent: tenantRef);
            }
        }

        if (byKind.TryGetValue(NodeKinds.ClinicalNotificationSubscription, out var notificationSubGuids))
        {
            var notificationSubIds = notificationSubGuids
                .Select(Cadence.Kernel.Notifications.ClinicalNotificationSubscriptionId.FromGuid)
                .ToList();
            var matched = await db.ClinicalNotificationSubscriptions.AsNoTracking().IgnoreAutoIncludes()
                .Where(s => s.TenantId == tenant && notificationSubIds.Contains(s.Id))
                .Select(s => s.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            foreach (var id in matched)
            {
                found[NodeRef.For(id)] = new ScopeParent(tenantRef);
            }
        }
    }


    private static async Task PopulateAuthorityAndTerminologyNodesAsync(
        KernelDbContext db,
        TenantId tenant,
        NodeRef tenantRef,
        List<NodeRef> distinct,
        Dictionary<NodeRef, NodeRef> firstByUnversioned,
        Dictionary<NodeRef, ScopeNode> found,
        CancellationToken cancellationToken)
    {
        var roleIds = distinct.Where(n => n.Kind == NodeKinds.Role).Select(n => RoleId.FromGuid(n.Id)).ToList();
        if (roleIds.Count > 0)
        {
            var roles = await db.Roles.AsNoTracking()
                .Where(r => r.TenantId == tenant && roleIds.Contains(r.Id))
                .Select(r => new { r.Id, r.Name, r.Code, r.VersionIndex })
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            foreach (var role in roles)
            {
                found[NodeRef.For(role.Id)] = new ScopeNode(
                    new NodeSummary(NodeRef.For(role.Id, role.VersionIndex), role.Name, role.Code),
                    tenantRef);
            }
        }

        var grantIds = distinct.Where(n => n.Kind == NodeKinds.Grant).Select(n => GrantId.FromGuid(n.Id)).ToList();
        if (grantIds.Count > 0)
        {
            foreach (var (grantId, scopeNode) in await LoadGrantsAsync(db, tenant, grantIds, cancellationToken).ConfigureAwait(false))
            {
                found[NodeRef.For(grantId)] = scopeNode;
            }
        }

        var qualificationIds = distinct.Where(n => n.Kind == NodeKinds.Qualification).Select(n => QualificationId.FromGuid(n.Id)).ToList();
        if (qualificationIds.Count > 0)
        {
            var qualifications = await db.Qualifications.AsNoTracking()
                .Where(q => q.TenantId == tenant && qualificationIds.Contains(q.Id))
                .Select(q => new { q.Id, q.Kind, q.Code, q.VersionIndex })
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            foreach (var qualification in qualifications)
            {
                found[NodeRef.For(qualification.Id)] = new ScopeNode(
                    new NodeSummary(
                        NodeRef.For(qualification.Id, qualification.VersionIndex),
                        $"{qualification.Code} qualification",
                        qualification.Code,
                        qualification.Kind.ToString()),
                    tenantRef);
            }
        }

        var requirementIds = distinct.Where(n => n.Kind == NodeKinds.QualificationRequirement).Select(n => QualificationRequirementId.FromGuid(n.Id)).ToList();
        if (requirementIds.Count > 0)
        {
            foreach (var (requirementId, scopeNode) in await LoadQualificationRequirementsAsync(db, tenant, requirementIds, cancellationToken).ConfigureAwait(false))
            {
                found[NodeRef.For(requirementId)] = scopeNode;
            }
        }

        var effectivityIds = distinct.Where(n => n.Kind == NodeKinds.Effectivity).Select(n => EffectivityId.FromGuid(n.Id)).ToList();
        if (effectivityIds.Count > 0)
        {
            foreach (var (effectivityId, scopeNode) in await LoadEffectivitiesAsync(db, tenant, effectivityIds, cancellationToken).ConfigureAwait(false))
            {
                found[NodeRef.For(effectivityId)] = scopeNode;
            }
        }

        var codeSystemIds = distinct.Where(n => n.Kind == NodeKinds.CodeSystem).Select(n => CodeSystemId.FromGuid(n.Id)).ToList();
        if (codeSystemIds.Count > 0)
        {
            var codeSystems = await db.CodeSystems.AsNoTracking()
                .Where(cs => cs.TenantId == tenant && codeSystemIds.Contains(cs.Id))
                .Select(cs => new { cs.Id, cs.Name, cs.Uri, cs.License, cs.VersionIndex })
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            foreach (var cs in codeSystems)
            {
                found[NodeRef.For(cs.Id)] = new ScopeNode(
                    new NodeSummary(NodeRef.For(cs.Id, cs.VersionIndex), cs.Name, cs.Uri, cs.License.ToString()),
                    tenantRef);
            }
        }

        var codeSystemVersionIds = distinct.Where(n => n.Kind == NodeKinds.CodeSystemVersion).Select(n => CodeSystemVersionId.FromGuid(n.Id)).ToList();
        if (codeSystemVersionIds.Count > 0)
        {
            foreach (var (csvId, scopeNode) in await LoadCodeSystemVersionsAsync(db, tenant, tenantRef, codeSystemVersionIds, cancellationToken).ConfigureAwait(false))
            {
                found[NodeRef.For(csvId)] = scopeNode;
            }
        }

        var conceptKeys = distinct.Where(n => n.Kind == NodeKinds.Concept).ToList();
        if (conceptKeys.Count > 0)
        {
            var requestedConcepts = conceptKeys.Select(k => firstByUnversioned[k]).ToList();
            foreach (var (conceptId, scopeNode) in await LoadConceptsAsync(db, tenant, tenantRef, requestedConcepts, cancellationToken).ConfigureAwait(false))
            {
                found[NodeRef.For(conceptId)] = scopeNode;
            }
        }

        var conceptMappingIds = distinct.Where(n => n.Kind == NodeKinds.ConceptMapping).Select(n => ConceptMappingId.FromGuid(n.Id)).ToList();
        if (conceptMappingIds.Count > 0)
        {
            var mappings = await db.ConceptMappings.AsNoTracking()
                .Where(m => m.TenantId == tenant && conceptMappingIds.Contains(m.Id))
                .Select(m => new { m.Id, m.ConceptId, m.Code, m.Relation, m.Status, m.VersionIndex })
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            foreach (var mapping in mappings)
            {
                found[NodeRef.For(mapping.Id)] = new ScopeNode(
                    new NodeSummary(
                        NodeRef.For(mapping.Id, mapping.VersionIndex),
                        $"{mapping.Relation} mapping to {mapping.Code}",
                        mapping.Code,
                        mapping.Status.ToString()),
                    NodeRef.For(mapping.ConceptId),
                    FallbackParent: tenantRef);
            }
        }

        var workQueueIds = distinct.Where(n => n.Kind == NodeKinds.WorkQueueDefinition).Select(n => WorkQueueDefinitionId.FromGuid(n.Id)).ToList();
        if (workQueueIds.Count > 0)
        {
            var workQueues = await db.WorkQueueDefinitions.AsNoTracking()
                .Where(q => q.TenantId == tenant && workQueueIds.Contains(q.Id))
                .Select(q => new { q.Id, q.Title, q.Code, q.Version, q.VersionIndex })
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            foreach (var workQueue in workQueues)
            {
                found[NodeRef.For(workQueue.Id)] = new ScopeNode(
                    new NodeSummary(NodeRef.For(workQueue.Id, workQueue.VersionIndex), workQueue.Title, workQueue.Code, $"v{workQueue.Version}"),
                    tenantRef);
            }
        }

        var libraryItemIds = distinct.Where(n => n.Kind == NodeKinds.LibraryItem).Select(n => LibraryItemId.FromGuid(n.Id)).ToList();
        if (libraryItemIds.Count > 0)
        {
            var libraryItems = await db.Set<LibraryItem>().AsNoTracking()
                .Where(i => i.TenantId == tenant && libraryItemIds.Contains(i.Id))
                .Select(i => new { i.Id, i.Title, i.Key, i.Status, i.VersionIndex })
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            foreach (var item in libraryItems)
            {
                found[NodeRef.For(item.Id)] = new ScopeNode(
                    new NodeSummary(NodeRef.For(item.Id, item.VersionIndex), item.Title, item.Key, item.Status.ToString()),
                    tenantRef);
            }
        }

        var standardVersionIds = distinct.Where(n => n.Kind == NodeKinds.StandardVersion).Select(n => StandardVersionId.FromGuid(n.Id)).ToList();
        if (standardVersionIds.Count > 0)
        {
            var standardVersions = await db.Set<StandardVersion>().AsNoTracking()
                .Where(s => s.TenantId == tenant && standardVersionIds.Contains(s.Id))
                .Select(s => new { s.Id, s.Name, s.StandardCode, s.Version, s.Status, s.VersionIndex })
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            foreach (var sv in standardVersions)
            {
                found[NodeRef.For(sv.Id)] = new ScopeNode(
                    new NodeSummary(
                        NodeRef.For(sv.Id, sv.VersionIndex),
                        $"{sv.Name} {sv.Version}",
                        $"{sv.StandardCode} {sv.Version}",
                        sv.Status.ToString()),
                    tenantRef);
            }
        }

        var subscriptionIds = distinct.Where(n => n.Kind == NodeKinds.Subscription).Select(n => SubscriptionId.FromGuid(n.Id)).ToList();
        if (subscriptionIds.Count > 0)
        {
            foreach (var (subscriptionId, scopeNode) in await LoadSubscriptionsAsync(db, tenant, tenantRef, subscriptionIds, cancellationToken).ConfigureAwait(false))
            {
                found[NodeRef.For(subscriptionId)] = scopeNode;
            }
        }

        var entitlementIds = distinct.Where(n => n.Kind == NodeKinds.ProductEntitlement).Select(n => ProductEntitlementId.FromGuid(n.Id)).ToList();
        if (entitlementIds.Count > 0)
        {
            var entitlements = await db.ProductEntitlements.AsNoTracking()
                .Where(e => e.TenantId == tenant && entitlementIds.Contains(e.Id))
                .Select(e => new { e.Id, e.SubscriptionId, e.Family, e.IsEnabled, e.VersionIndex })
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            foreach (var entitlement in entitlements)
            {
                found[NodeRef.For(entitlement.Id)] = new ScopeNode(
                    new NodeSummary(
                        NodeRef.For(entitlement.Id, entitlement.VersionIndex),
                        $"{entitlement.Family} entitlement",
                        entitlement.Family.ToString(),
                        entitlement.IsEnabled ? "Enabled" : "Disabled"),
                    NodeRef.For(entitlement.SubscriptionId),
                    FallbackParent: tenantRef);
            }
        }

        var notificationSubscriptionIds = distinct
            .Where(n => n.Kind == NodeKinds.ClinicalNotificationSubscription)
            .Select(n => Cadence.Kernel.Notifications.ClinicalNotificationSubscriptionId.FromGuid(n.Id))
            .ToList();
        if (notificationSubscriptionIds.Count > 0)
        {
            var notificationSubs = await db.ClinicalNotificationSubscriptions.AsNoTracking()
                .Where(s => s.TenantId == tenant && notificationSubscriptionIds.Contains(s.Id))
                .Select(s => new { s.Id, s.ResourceType, s.ChannelKind, s.Status, s.VersionIndex })
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            foreach (var notificationSub in notificationSubs)
            {
                found[NodeRef.For(notificationSub.Id)] = new ScopeNode(
                    new NodeSummary(
                        NodeRef.For(notificationSub.Id, notificationSub.VersionIndex),
                        $"{notificationSub.ResourceType} notification subscription",
                        notificationSub.ChannelKind.ToString(),
                        notificationSub.Status.ToString()),
                    tenantRef);
            }
        }
    }

}
