using System;
using System.Collections.Generic;
using System.Linq;

using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.References;

namespace Cadence.Kernel.Application.Evidence;

internal static class LockReadinessObservationAndQueryBlockers
{
    internal static void CollectOpenQueryBlockers(
        List<LockReadinessBlocker> blockers,
        IReadOnlyList<Assertion> openQueries,
        IReadOnlySet<AssertionId> answeredQueryIds,
        IReadOnlyDictionary<ObservationId, Observation> observationsById,
        IReadOnlyDictionary<EnrollmentId, Enrollment> enrollmentsById,
        IReadOnlyDictionary<ObservationId, (CollectionInstance Instance, CollectionSpec? Spec, CollectionItem? Item)> membershipByObservation,
        IReadOnlySet<ObservationId> blindedObservationIds)
    {
        foreach (var query in openQueries.OrderBy(q => q.AssertedAt).ThenBy(q => q.Id))
        {
            var obsId = ObservationId.FromGuid(query.TargetId);
            observationsById.TryGetValue(obsId, out var obs);
            var enrollmentId = query.EnrollmentId ?? obs?.EnrollmentId;
            Enrollment? enrollment = enrollmentId is { } eid && enrollmentsById.TryGetValue(eid, out var foundEnrollment)
                ? foundEnrollment
                : null;
            membershipByObservation.TryGetValue(obsId, out var memberInfo);

            var answered = answeredQueryIds.Contains(query.Id);
            var owner = answered ? LockReadinessEvaluator.MonitorOwner : LockReadinessEvaluator.SiteOwner;
            var targetRef = NodeRef.For(obsId);
            var queryRef = NodeRef.For(query.Id);
            var collectionTitle = string.IsNullOrWhiteSpace(memberInfo.Spec?.Name) ? memberInfo.Instance?.CollectionSpecId : memberInfo.Spec!.Name;
            var itemLabel = !string.IsNullOrWhiteSpace(memberInfo.Item?.Prompt)
                ? memberInfo.Item!.Prompt
                : memberInfo.Item?.Id ?? obs?.Concept.ToString() ?? targetRef.ToString();
            var capability = answered ? "assertion.retract" : "observation.query.answer";
            var nextAction = answered
                ? $"{owner}: review the site response and close query {queryRef} on {itemLabel} ({targetRef})."
                : $"{owner}: answer open query {queryRef} on {itemLabel} ({targetRef}) or close it if resolved.";

            blockers.Add(new LockReadinessBlocker(
                LockBlockerKind.OpenQuery,
                owner,
                targetRef,
                enrollment?.StudySiteId ?? memberInfo.Instance?.StudySiteId,
                enrollmentId,
                memberInfo.Instance?.Id,
                obsId,
                query.Id,
                enrollment?.SubjectCode.Value,
                memberInfo.Instance?.CollectionSpecId,
                collectionTitle,
                memberInfo.Item?.Id,
                itemLabel,
                query.Text,
                answered,
                blindedObservationIds.Contains(obsId),
                nextAction,
                capability,
                targetRef));
        }
    }

    internal static void CollectUnverifiedValueBlockers(
        List<LockReadinessBlocker> blockers,
        NodeRef scope,
        IReadOnlyList<CollectionInstance> instances,
        IReadOnlyDictionary<ObservationId, Observation> observationsById,
        IReadOnlyDictionary<EnrollmentId, Enrollment> enrollmentsById,
        IReadOnlyDictionary<ObservationId, (CollectionInstance Instance, CollectionSpec? Spec, CollectionItem? Item)> membershipByObservation,
        IReadOnlySet<ObservationId> blindedObservationIds,
        IReadOnlySet<(ObservationId ObservationId, int Revision)>? verifiedRevisions)
    {
        var verifiedSet = verifiedRevisions ?? new HashSet<(ObservationId, int)>();
        var inScopeObservationIds = ResolveInScopeObservationIds(scope, instances, observationsById);

        foreach (var obs in observationsById.Values
            .Where(o => inScopeObservationIds.Contains(o.Id) && o.Value is not MissingValue { Reason: NullFlavor.NotAsked })
            .OrderBy(o => o.ObservedAt)
            .ThenBy(o => o.Id))
        {
            if (verifiedSet.Contains((obs.Id, obs.Revision)))
            {
                continue;
            }

            enrollmentsById.TryGetValue(obs.EnrollmentId, out var enrollment);
            membershipByObservation.TryGetValue(obs.Id, out var memberInfo);
            var targetRef = NodeRef.For(obs.Id);
            var collectionTitle = string.IsNullOrWhiteSpace(memberInfo.Spec?.Name) ? memberInfo.Instance?.CollectionSpecId : memberInfo.Spec!.Name;
            var itemLabel = !string.IsNullOrWhiteSpace(memberInfo.Item?.Prompt)
                ? memberInfo.Item!.Prompt
                : memberInfo.Item?.Id ?? obs.Concept.ToString();
            var nextAction = $"{LockReadinessEvaluator.MonitorOwner}: complete source data verification for revision {obs.Revision} of '{itemLabel}' ({targetRef}).";

            blockers.Add(new LockReadinessBlocker(
                LockBlockerKind.UnverifiedValue,
                LockReadinessEvaluator.MonitorOwner,
                targetRef,
                enrollment?.StudySiteId ?? memberInfo.Instance?.StudySiteId,
                obs.EnrollmentId,
                memberInfo.Instance?.Id,
                obs.Id,
                QueryAssertionId: null,
                enrollment?.SubjectCode.Value,
                memberInfo.Instance?.CollectionSpecId,
                collectionTitle,
                memberInfo.Item?.Id,
                itemLabel,
                QueryText: null,
                Answered: false,
                Blinded: blindedObservationIds.Contains(obs.Id),
                nextAction,
                NextCapability: "observation.verify",
                NextTarget: targetRef,
                CurrentRevision: obs.Revision));
        }
    }

    internal static void CollectUnreviewedValueBlockers(
        List<LockReadinessBlocker> blockers,
        NodeRef scope,
        IReadOnlyList<CollectionInstance> instances,
        IReadOnlyDictionary<ObservationId, Observation> observationsById,
        IReadOnlyDictionary<EnrollmentId, Enrollment> enrollmentsById,
        IReadOnlyDictionary<ObservationId, (CollectionInstance Instance, CollectionSpec? Spec, CollectionItem? Item)> membershipByObservation,
        IReadOnlySet<ObservationId> blindedObservationIds,
        LockMilestone milestone,
        IReadOnlySet<(ObservationId ObservationId, int Revision)>? reviewedRevisions)
    {
        if (milestone != LockMilestone.FinalDatabaseLock)
        {
            return;
        }

        var reviewedSet = reviewedRevisions ?? new HashSet<(ObservationId, int)>();
        var inScopeObservationIds = ResolveInScopeObservationIds(scope, instances, observationsById);

        foreach (var obs in observationsById.Values
            .Where(o => inScopeObservationIds.Contains(o.Id) && o.Value is not MissingValue { Reason: NullFlavor.NotAsked })
            .OrderBy(o => o.ObservedAt)
            .ThenBy(o => o.Id))
        {
            if (reviewedSet.Contains((obs.Id, obs.Revision)))
            {
                continue;
            }

            enrollmentsById.TryGetValue(obs.EnrollmentId, out var enrollment);
            membershipByObservation.TryGetValue(obs.Id, out var memberInfo);
            var targetRef = NodeRef.For(obs.Id);
            var collectionTitle = string.IsNullOrWhiteSpace(memberInfo.Spec?.Name) ? memberInfo.Instance?.CollectionSpecId : memberInfo.Spec!.Name;
            var itemLabel = !string.IsNullOrWhiteSpace(memberInfo.Item?.Prompt)
                ? memberInfo.Item!.Prompt
                : memberInfo.Item?.Id ?? obs.Concept.ToString();
            var nextAction = $"{LockReadinessEvaluator.MonitorOwner}: complete source data review for revision {obs.Revision} of '{itemLabel}' ({targetRef}) before final database lock.";

            blockers.Add(new LockReadinessBlocker(
                LockBlockerKind.UnreviewedValue,
                LockReadinessEvaluator.MonitorOwner,
                targetRef,
                enrollment?.StudySiteId ?? memberInfo.Instance?.StudySiteId,
                obs.EnrollmentId,
                memberInfo.Instance?.Id,
                obs.Id,
                QueryAssertionId: null,
                enrollment?.SubjectCode.Value,
                memberInfo.Instance?.CollectionSpecId,
                collectionTitle,
                memberInfo.Item?.Id,
                itemLabel,
                QueryText: null,
                Answered: false,
                Blinded: blindedObservationIds.Contains(obs.Id),
                nextAction,
                NextCapability: "observation.review",
                NextTarget: targetRef,
                CurrentRevision: obs.Revision));
        }
    }

    private static HashSet<ObservationId> ResolveInScopeObservationIds(
        NodeRef scope,
        IReadOnlyList<CollectionInstance> instances,
        IReadOnlyDictionary<ObservationId, Observation> observationsById) =>
        scope.Kind switch
        {
            NodeKinds.CollectionInstance => instances.SelectMany(i => i.Members.Select(m => m.ObservationId)).ToHashSet(),
            NodeKinds.Observation => [ObservationId.FromGuid(scope.Id)],
            _ => observationsById.Keys.ToHashSet(),
        };
}
