using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Clinical;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Domain.Knowledge;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Persistence.Tenancy;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.References;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Kernel.Persistence.Evidence;

/// <summary>
/// Read projections for observation group member hierarchies (<c>WORK-FEAT-755</c>) and encounter-linked observation
/// queries (<c>WORK-FEAT-756</c>) under forced PostgreSQL tenant RLS and <c>K-AUTH-4</c> blinding masks.
/// </summary>
internal static class KernelObservationHierarchyRecords
{
    public static async Task<IReadOnlyList<ObservationGroupMemberView>> ListGroupMembersAsync(
        KernelTenantDbContextFactory contexts,
        IBlindedTreatmentClassifier blinding,
        TenantId tenant,
        ObservationId groupId,
        bool unblinded,
        CancellationToken cancellationToken)
    {
        await using var db = contexts.Create(tenant);
        await db.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var root = await db.Observations.AsNoTracking()
                .Where(o => o.Id == groupId)
                .Select(o => new { o.Id, o.StudyId })
                .SingleOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);
            if (root is null)
            {
                return [];
            }

            var visited = new HashSet<ObservationId> { groupId };
            var frontier = new List<ObservationId> { groupId };
            var ordered = new List<(Observation Obs, int Depth)>();
            int depth = 1;

            while (frontier.Count > 0 && depth <= 32)
            {
                var children = await db.Observations.AsNoTracking()
                    .Where(o => o.ParentGroupId != null && frontier.Contains(o.ParentGroupId.Value))
                    .OrderBy(o => o.ObservedAt)
                    .ThenBy(o => o.Id)
                    .ToListWithRevisionsAsync(db, cancellationToken)
                    .ConfigureAwait(false);

                frontier.Clear();
                foreach (var child in children)
                {
                    if (!visited.Add(child.Id))
                    {
                        continue;
                    }

                    ordered.Add((child, depth));
                    if (child.IsGroup)
                    {
                        frontier.Add(child.Id);
                    }
                }

                depth++;
            }

            if (ordered.Count == 0)
            {
                return [];
            }

            var blindedIds = unblinded
                ? new HashSet<ObservationId>()
                : await ClassifyBlindedAsync(db, blinding, ordered.Select(x => x.Obs).ToList(), cancellationToken).ConfigureAwait(false);

            var result = new List<ObservationGroupMemberView>(ordered.Count);
            foreach (var (obs, memberDepth) in ordered)
            {
                bool isBlinded = blindedIds.Contains(obs.Id);
                var value = isBlinded
                    ? new MissingValue(NullFlavor.Masked)
                    : obs.Value;
                result.Add(new ObservationGroupMemberView(
                    obs.Id,
                    obs.ParentGroupId!.Value,
                    obs.EnrollmentId,
                    obs.ParticipantId,
                    obs.Concept,
                    value,
                    obs.ObservedAt,
                    obs.VersionIndex,
                    obs.Revision,
                    obs.IsGroup,
                    memberDepth,
                    isBlinded,
                    obs.ObservedAtOffsetMinutes,
                    obs.ObservedAtTimeZone));
            }

            return result;
        }
        finally
        {
            await db.Database.CloseConnectionAsync().ConfigureAwait(false);
        }
    }

    public static async Task<EncounterObservationPage?> ListByEncounterAsync(
        KernelTenantDbContextFactory contexts,
        IBlindedTreatmentClassifier blinding,
        TenantId tenant,
        EncounterId encounterId,
        bool unblinded,
        int skip,
        int take,
        CancellationToken cancellationToken)
    {
        int boundedSkip = Math.Max(0, skip);
        int boundedTake = Math.Clamp(take, 1, 500);

        await using var db = contexts.Create(tenant);
        await db.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var encounter = await db.ClinicalEncounters.AsNoTracking()
                .SingleOrDefaultAsync(e => e.Id == encounterId, cancellationToken)
                .ConfigureAwait(false);
            if (encounter is null)
            {
                return null;
            }

            var baseQuery = db.Observations.AsNoTracking()
                .Where(o => o.EncounterId == encounterId);

            var countsByEnrollment = await baseQuery
                .GroupBy(o => o.EnrollmentId)
                .Select(g => new { EnrollmentId = g.Key, Count = g.Count() })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            var enrollmentCounts = countsByEnrollment.ToDictionary(x => x.EnrollmentId, x => x.Count);
            int totalCount = countsByEnrollment.Sum(x => x.Count);

            var page = await baseQuery
                .OrderBy(o => o.ObservedAt)
                .ThenBy(o => o.Id)
                .Skip(boundedSkip)
                .Take(boundedTake)
                .ToListWithRevisionsAsync(db, cancellationToken)
                .ConfigureAwait(false);

            var blindedIds = unblinded || page.Count == 0
                ? new HashSet<ObservationId>()
                : await ClassifyBlindedAsync(db, blinding, page, cancellationToken).ConfigureAwait(false);

            var items = new List<EncounterObservationSummaryView>(page.Count);
            foreach (var obs in page)
            {
                bool isBlinded = blindedIds.Contains(obs.Id);
                var value = isBlinded ? new MissingValue(NullFlavor.Masked) : obs.Value;
                items.Add(new EncounterObservationSummaryView(
                    obs.Id,
                    obs.EnrollmentId,
                    obs.ParticipantId,
                    obs.StudyId,
                    obs.Concept,
                    value,
                    obs.ObservedAt,
                    obs.VersionIndex,
                    obs.Revision,
                    obs.IsGroup,
                    obs.ParentGroupId,
                    isBlinded,
                    obs.ObservedAtOffsetMinutes,
                    obs.ObservedAtTimeZone));
            }

            var summary = new ObservationEncounterSummary(
                encounter.Id,
                encounter.ParticipantId,
                encounter.EncounterType,
                encounter.OccurredAt);
            return new EncounterObservationPage(summary, items, totalCount, enrollmentCounts);
        }
        finally
        {
            await db.Database.CloseConnectionAsync().ConfigureAwait(false);
        }
    }

    private static async Task<HashSet<ObservationId>> ClassifyBlindedAsync(
        KernelDbContext db,
        IBlindedTreatmentClassifier blinding,
        IReadOnlyList<Observation> observations,
        CancellationToken cancellationToken)
    {
        var conceptIds = observations.Select(o => o.ConceptId).Distinct().ToList();
        var concepts = await db.Concepts.AsNoTracking()
            .Where(c => conceptIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, cancellationToken)
            .ConfigureAwait(false);
        var studyIds = observations.Select(o => o.StudyId).Distinct().ToList();
        var protocolContents = await db.ProtocolVersions.AsNoTracking()
            .Where(v => studyIds.Contains(v.StudyId))
            .Select(v => new { v.StudyId, v.Content })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var designsByStudy = protocolContents
            .GroupBy(v => v.StudyId)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<ProtocolDesign>)g
                    .Select(v => ProtocolDesignDocument.Read(v.Content).Design)
                    .Where(d => d is not null)
                    .Select(d => d!)
                    .ToList());

        var blinded = new HashSet<ObservationId>();
        foreach (var obs in observations)
        {
            var concept = concepts.GetValueOrDefault(obs.ConceptId);
            BlindedConceptMetadata? meta = concept is not null
                ? new BlindedConceptMetadata(concept.ExternalCode, concept.PreferredLabel, concept.Definition)
                : null;
            var designs = designsByStudy.GetValueOrDefault(obs.StudyId, []);
            bool isBlinded = blinding.IsBlindedObservation(obs.ConceptId, obs.Value, meta, null, null, designs)
                || obs.Revisions.Any(r => blinding.IsBlindedObservation(obs.ConceptId, r.Value, meta, null, null, designs));
            if (isBlinded)
            {
                blinded.Add(obs.Id);
            }
        }

        return blinded;
    }

    internal static async Task<ObservationEncounterSummary?> LoadEncounterSummaryAsync(
        KernelDbContext db,
        EncounterId encounterId,
        CancellationToken cancellationToken)
    {
        var enc = await db.ClinicalEncounters.AsNoTracking()
            .Where(e => e.Id == encounterId)
            .Select(e => new { e.Id, e.ParticipantId, e.EncounterType, e.OccurredAt })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        return enc is null
            ? null
            : new ObservationEncounterSummary(enc.Id, enc.ParticipantId, enc.EncounterType, enc.OccurredAt);
    }

    internal static List<ObservationRevisionView> BuildRevisionViews(IReadOnlyList<ObservationRevision> revisions) =>
        revisions
            .Select((r, i) => new ObservationRevisionView(
                r.Number,
                r.Value,
                r.ReasonForChange,
                r.RecordedBy,
                r.RecordedAt,
                i + 1 < revisions.Count ? revisions[i + 1].RecordedAt : (DateTimeOffset?)null,
                r.RecordedAtOffsetMinutes,
                r.RecordedAtTimeZone,
                r.Id,
                i > 0 ? revisions[i - 1].Id : null,
                i > 0 ? revisions[i - 1].Number : null,
                i + 1 < revisions.Count ? revisions[i + 1].ReasonForChange : null))
            .ToList();
}

internal sealed partial class KernelObservationRecords
{
    public async Task<ObservationRecord?> FindForReaderAsync(
        TenantId tenant,
        ObservationId observation,
        CancellationToken cancellationToken)
    {
        var record = await ReadCoreAsync(
            tenant,
            observation,
            includeFullBlindedClassification: true,
            asOfRevision: null,
            cancellationToken).ConfigureAwait(false);
        if (record is null || !record.IsBlindedTreatment)
        {
            return record;
        }

        if (authorizationProbe is null)
        {
            return record.MaskBlinded();
        }

        var decision = await authorizationProbe.CanIAsync(
            tenant,
            EnrollmentUnblindCapability,
            NodeRef.For(record.EnrollmentId),
            cancellationToken).ConfigureAwait(false);
        return decision.Permitted ? record : record.MaskBlinded();
    }

    public async Task<ObservationRecord?> FindAtRevisionForReaderAsync(
        TenantId tenant,
        ObservationId observation,
        int asOfRevision,
        bool unblinded,
        CancellationToken cancellationToken)
    {
        if (asOfRevision < 1)
        {
            return null;
        }

        var record = await ReadCoreAsync(
            tenant,
            observation,
            includeFullBlindedClassification: !unblinded,
            asOfRevision: asOfRevision,
            cancellationToken).ConfigureAwait(false);
        if (record is null || unblinded)
        {
            return record;
        }

        return record.IsBlindedTreatment ? record.MaskBlinded() : record;
    }

    public Task<IReadOnlyList<ObservationGroupMemberView>> ListGroupMembersAsync(
        TenantId tenant,
        ObservationId groupId,
        bool unblinded,
        CancellationToken cancellationToken) =>
        KernelObservationHierarchyRecords.ListGroupMembersAsync(contexts, _blinding, tenant, groupId, unblinded, cancellationToken);

    public Task<EncounterObservationPage?> ListByEncounterAsync(
        TenantId tenant,
        EncounterId encounterId,
        bool unblinded,
        int skip,
        int take,
        CancellationToken cancellationToken) =>
        KernelObservationHierarchyRecords.ListByEncounterAsync(contexts, _blinding, tenant, encounterId, unblinded, skip, take, cancellationToken);
}
