using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Persistence.Commands;
using Cadence.Kernel.Persistence.Tenancy;
using Cadence.Kernel.References;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Kernel.Persistence.Evidence;

/// <summary>
/// Reads hash-chained change evidence from <c>kernel.audit_entries</c> through a tenant-bound context (RLS),
/// enforcing <see cref="INodeVisibility"/> on every entry's target aggregate so restricted or blinded records reveal
/// zero identifiers, fields, or counts, and guaranteeing query windows never mutate or shorten retention
/// (CORE-FEAT-743, CORE-AMB-708).
/// </summary>
internal sealed class KernelAuditEvidenceReader(
    KernelTenantDbContextFactory contexts,
    INodeVisibility visibility,
    ICurrentActor? currentActor = null) : IAuditEvidenceReader
{
    public async Task<AuditEvidencePage> ReadAsync(
        TenantId tenant,
        AuditEvidenceQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (currentActor?.Actor is not { } actor)
        {
            return new AuditEvidencePage([], null);
        }

        var limit = Math.Clamp(query.Limit, 1, AuditEvidenceQuery.MaxLimit);

        await using var db = contexts.Create(tenant);
        IQueryable<AuditEntryRecord> rows = db.AuditEntries.AsNoTracking().Where(e => e.TenantId == tenant);

        if (query.Scope is { } scope)
        {
            var idText = scope.Id.ToString("D");
            rows = rows.Where(e => e.AggregateId == idText);
        }

        if (!string.IsNullOrWhiteSpace(query.ActorId))
        {
            rows = rows.Where(e => e.ActorId == query.ActorId);
        }

        if (!string.IsNullOrWhiteSpace(query.DelegatedClientId))
        {
            rows = rows.Where(e => e.DelegatedClientId == query.DelegatedClientId);
        }

        if (!string.IsNullOrWhiteSpace(query.Outcome))
        {
            rows = rows.Where(e => e.Outcome == query.Outcome);
        }

        if (query.From is { } from)
        {
            rows = rows.Where(e => e.RecordedAt >= from);
        }

        if (query.To is { } to)
        {
            rows = rows.Where(e => e.RecordedAt <= to);
        }

        if (query.AfterSequence is { } afterSeq)
        {
            rows = rows.Where(e => e.Sequence > afterSeq);
        }

        // Over-fetch slightly so visibility filtering can still fill a page when restricted entries exist,
        // without ever disclosing restricted entries or their counts.
        var batchSize = Math.Min(limit * 2 + 1, AuditEvidenceQuery.MaxLimit * 2 + 1);
        var candidates = await rows
            .OrderBy(e => e.Sequence)
            .Take(batchSize)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (candidates.Count == 0)
        {
            return new AuditEvidencePage([], null);
        }

        var refsByIndex = new Dictionary<int, NodeRef>();
        for (var i = 0; i < candidates.Count; i++)
        {
            if (TryBuildNodeRef(candidates[i]) is { } nodeRef)
            {
                refsByIndex[i] = nodeRef;
            }
        }

        IReadOnlyDictionary<NodeRef, MaskReason>? masks = null;
        if (refsByIndex.Count > 0)
        {
            var uniqueRefs = refsByIndex.Values.Distinct().ToList();
            masks = await visibility.MaskAsync(tenant, actor, uniqueRefs, cancellationToken).ConfigureAwait(false);
        }

        var visible = new List<AuditEvidenceEntry>(Math.Min(limit, candidates.Count));
        long? lastSeenSequence = null;
        var hasMore = false;

        for (var i = 0; i < candidates.Count; i++)
        {
            var entry = candidates[i];
            if (refsByIndex.TryGetValue(i, out var nodeRef)
                && masks is not null
                && (masks.ContainsKey(nodeRef) || masks.ContainsKey(nodeRef.Unversioned())))
            {
                // Zero-leak guarantee (CORE-FEAT-743): restricted or blinded objects reveal zero records, fields, counts, or identifiers.
                continue;
            }

            if (visible.Count == limit)
            {
                hasMore = true;
                break;
            }

            visible.Add(new AuditEvidenceEntry(
                entry.Id,
                entry.Sequence,
                entry.RecordedAt,
                entry.OccurredValid,
                entry.ActorId,
                entry.DelegatedClientId,
                entry.Action,
                entry.Outcome,
                entry.AggregateType,
                entry.AggregateId,
                entry.AggregateVersion,
                entry.ReasonForChange,
                entry.ActivityId,
                entry.Changes,
                entry.PredecessorHash,
                entry.Hash,
                entry.HashVersion));
            lastSeenSequence = entry.Sequence;
        }

        return new AuditEvidencePage(visible, hasMore ? lastSeenSequence : null);
    }

    internal static NodeRef? TryBuildNodeRef(AuditEntryRecord entry)
    {
        if (string.IsNullOrWhiteSpace(entry.AggregateType)
            || string.IsNullOrWhiteSpace(entry.AggregateId)
            || !Guid.TryParse(entry.AggregateId, out var id)
            || id == Guid.Empty)
        {
            return null;
        }

        var kind = MapAggregateTypeToNodeKind(entry.AggregateType);
        if (kind is null || !NodeKinds.IsRegistered(kind))
        {
            return null;
        }

        var version = entry.AggregateVersion is > 0 ? entry.AggregateVersion : null;
        return new NodeRef(kind, id, version);
    }

    private static string? MapAggregateTypeToNodeKind(string aggregateType)
    {
        var shortName = aggregateType.Contains('.', StringComparison.Ordinal)
            ? aggregateType[(aggregateType.LastIndexOf('.') + 1)..]
            : aggregateType;

        return shortName switch
        {
            "Tenant" => NodeKinds.Tenant,
            "Study" => NodeKinds.Study,
            "StudySite" => NodeKinds.StudySite,
            "Site" => NodeKinds.Site,
            "Participant" => NodeKinds.Participant,
            "Enrollment" => NodeKinds.Enrollment,
            "CollectionInstance" => NodeKinds.CollectionInstance,
            "Observation" => NodeKinds.Observation,
            "ProtocolVersion" => NodeKinds.ProtocolVersion,
            "Attestation" => NodeKinds.Attestation,
            "Assertion" => NodeKinds.Assertion,
            "Proposal" => NodeKinds.Proposal,
            "Artifact" => NodeKinds.Artifact,
            "ArtifactVersion" => NodeKinds.ArtifactVersion,
            _ => null,
        };
    }
}
