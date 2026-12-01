using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Protocol;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Lineage;
using Cadence.Kernel.Persistence.Tenancy;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.References;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Kernel.Persistence.Protocol;

/// <summary>
/// Reads protocol versions through a context bound to the caller's tenant (ADR-2250). Read-only: no tracking.
/// </summary>
internal sealed class KernelProtocolVersionReader(KernelTenantDbContextFactory contexts) : IProtocolVersionReader
{
    private static readonly IReadOnlyDictionary<string, NodeRef> EmptyElements =
        new ReadOnlyDictionary<string, NodeRef>(new Dictionary<string, NodeRef>(StringComparer.Ordinal));

    public async Task<IReadOnlyList<ProtocolVersionSummary>> ListForStudyAsync(TenantId tenant, StudyId study, CancellationToken cancellationToken)
    {
        await using var db = contexts.Create(tenant);
        return await LoadStudySummariesInOpenConnectionAsync(db, tenant, study, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ProtocolVersionSummary?> GetAsync(TenantId tenant, ProtocolVersionId version, CancellationToken cancellationToken)
    {
        await using var db = contexts.Create(tenant);
        return await LoadSummaryInOpenConnectionAsync(db, tenant, version, cancellationToken).ConfigureAwait(false);
    }

    public async Task<SoaMatrix?> GetScheduleOfActivitiesAsync(TenantId tenant, ProtocolVersionId version, CancellationToken cancellationToken)
    {
        var design = await GetDesignAsync(tenant, version, cancellationToken).ConfigureAwait(false);
        return design is not null ? ScheduleOfActivities.Compile(design) : null;
    }

    public async Task<ProtocolDesign?> GetDesignAsync(TenantId tenant, ProtocolVersionId version, CancellationToken cancellationToken)
    {
        var content = await GetContentAsync(tenant, version, cancellationToken).ConfigureAwait(false);
        return content is not null ? ProtocolDesignDocument.Read(content).Design : null;
    }

    public async Task<string?> GetContentAsync(TenantId tenant, ProtocolVersionId version, CancellationToken cancellationToken)
    {
        await using var db = contexts.Create(tenant);
        return await LoadContentInOpenConnectionAsync(db, tenant, version, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ProtocolAmendment?> GetAmendmentAsync(TenantId tenant, ProtocolVersionId version, CancellationToken cancellationToken)
    {
        await using var db = contexts.Create(tenant);
        return await db.ProtocolVersions.AsNoTracking()
            .Where(v => v.TenantId == tenant && v.Id == version)
            .Select(v => v.Amendment)
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyDictionary<string, NodeRef>> GetFormVersionSnapshotsAsync(
        TenantId tenant,
        ProtocolVersionId version,
        CancellationToken cancellationToken)
    {
        await using var db = contexts.Create(tenant);
        return await LoadFormVersionSnapshotsInOpenConnectionAsync(db, tenant, version, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyDictionary<string, NodeRef>> GetGovernedProtocolElementsAsync(
        TenantId tenant,
        ProtocolVersionId version,
        bool includeApprovedAncestorWhenUnapproved,
        CancellationToken cancellationToken)
    {
        await using var db = contexts.Create(tenant);
        await db.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (await LoadSummaryInOpenConnectionAsync(db, tenant, version, cancellationToken).ConfigureAwait(false) is not { } current)
            {
                return EmptyElements;
            }

            return await LoadGovernedProtocolElementsInOpenConnectionAsync(
                    db,
                    tenant,
                    current,
                    preloadedStudyVersions: null,
                    preloadedCurrentDesign: null,
                    includeApprovedAncestorWhenUnapproved,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            await db.Database.CloseConnectionAsync().ConfigureAwait(false);
        }
    }

    public async Task<ProtocolScheduleOfActivitiesBundle> ReadScheduleOfActivitiesBundleAsync(
        TenantId tenant,
        ProtocolVersionSummary version,
        bool includeApprovedAncestorWhenUnapproved,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(version);
        await using var db = contexts.Create(tenant);
        await db.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var content = await LoadContentInOpenConnectionAsync(db, tenant, version.Id, cancellationToken).ConfigureAwait(false);
            var design = content is not null ? ProtocolDesignDocument.Read(content).Design : null;
            if (design is null)
            {
                return new ProtocolScheduleOfActivitiesBundle(null, EmptyElements, EmptyElements);
            }

            var matrix = ScheduleOfActivities.Compile(design);
            var governed = await LoadGovernedProtocolElementsInOpenConnectionAsync(
                    db,
                    tenant,
                    version,
                    preloadedStudyVersions: null,
                    preloadedCurrentDesign: design,
                    includeApprovedAncestorWhenUnapproved,
                    cancellationToken)
                .ConfigureAwait(false);
            var snapshots = await LoadFormVersionSnapshotsInOpenConnectionAsync(db, tenant, version.Id, cancellationToken)
                .ConfigureAwait(false);

            return new ProtocolScheduleOfActivitiesBundle(matrix, governed, snapshots);
        }
        finally
        {
            await db.Database.CloseConnectionAsync().ConfigureAwait(false);
        }
    }

    public async Task<IReadOnlyDictionary<ProtocolVersionId, ProtocolDesign>> GetDesignsForStudyAsync(
        TenantId tenant,
        StudyId study,
        CancellationToken cancellationToken)
    {
        await using var db = contexts.Create(tenant);
        var versions = await db.ProtocolVersions.AsNoTracking()
            .Where(v => v.TenantId == tenant && v.StudyId == study)
            .OrderByDescending(v => v.Number)
            .Select(v => new { v.Id, v.Content })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var designs = new Dictionary<ProtocolVersionId, ProtocolDesign>(versions.Count);
        foreach (var version in versions)
        {
            if (ProtocolDesignDocument.Read(version.Content).Design is { } design)
            {
                designs[version.Id] = design;
            }
        }

        return designs;
    }

    internal static async Task<List<ProtocolVersionSummary>> LoadStudySummariesInOpenConnectionAsync(
        KernelDbContext db,
        TenantId tenant,
        StudyId study,
        CancellationToken cancellationToken)
    {
        var rows = await ProjectSummaryRows(
                db.ProtocolVersions.AsNoTracking()
                    .Where(v => v.TenantId == tenant && v.StudyId == study)
                    .OrderByDescending(v => v.Number))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return [.. rows.Select(ToSummary)];
    }

    internal static async Task<ProtocolVersionSummary?> LoadSummaryInOpenConnectionAsync(
        KernelDbContext db,
        TenantId tenant,
        ProtocolVersionId version,
        CancellationToken cancellationToken)
    {
        var row = await ProjectSummaryRows(
                db.ProtocolVersions.AsNoTracking()
                    .Where(v => v.TenantId == tenant && v.Id == version))
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        return row is null ? null : ToSummary(row);
    }

    internal static Task<string?> LoadContentInOpenConnectionAsync(
        KernelDbContext db,
        TenantId tenant,
        ProtocolVersionId version,
        CancellationToken cancellationToken) =>
        db.ProtocolVersions.AsNoTracking()
            .Where(v => v.TenantId == tenant && v.Id == version)
            .Select(v => v.Content)
            .SingleOrDefaultAsync(cancellationToken);

    internal static async Task<IReadOnlyDictionary<string, NodeRef>> LoadFormVersionSnapshotsInOpenConnectionAsync(
        KernelDbContext db,
        TenantId tenant,
        ProtocolVersionId version,
        CancellationToken cancellationToken)
    {
        var snapshots = await db.FormVersionSnapshots.AsNoTracking()
            .Where(s => s.TenantId == tenant && s.ProtocolVersionId == version)
            .Select(s => new { s.FormId, s.StudyId, s.Id, s.VersionIndex })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var result = new Dictionary<string, NodeRef>(snapshots.Count + 1, StringComparer.Ordinal);
        foreach (var snapshot in snapshots)
        {
            var nodeRef = NodeRef.For(snapshot.Id, snapshot.VersionIndex);
            result[snapshot.FormId] = nodeRef;
            if (string.Equals(snapshot.FormId, snapshot.StudyId.Value.ToString(), StringComparison.OrdinalIgnoreCase))
            {
                result.TryAdd("*", nodeRef);
            }
        }

        return result;
    }

    internal static async Task<IReadOnlyDictionary<string, NodeRef>> LoadGovernedProtocolElementsInOpenConnectionAsync(
        KernelDbContext db,
        TenantId tenant,
        ProtocolVersionSummary current,
        IReadOnlyList<ProtocolVersionSummary>? preloadedStudyVersions,
        ProtocolDesign? preloadedCurrentDesign,
        bool includeApprovedAncestorWhenUnapproved,
        CancellationToken cancellationToken)
    {
        var target = IsApprovedGoverning(current) ? current : null;
        var targetDesign = target is not null ? preloadedCurrentDesign : null;

        if (target is null && includeApprovedAncestorWhenUnapproved && current.ParentVersionId is not null)
        {
            var studyVersions = preloadedStudyVersions
                ?? await LoadStudySummariesInOpenConnectionAsync(db, tenant, current.StudyId, cancellationToken)
                    .ConfigureAwait(false);
            var byId = studyVersions.ToDictionary(v => v.Id);
            byId[current.Id] = current;

            var cursor = current.ParentVersionId;
            var visited = new HashSet<ProtocolVersionId> { current.Id };
            while (cursor is { } parentId && visited.Add(parentId))
            {
                var summary = byId.GetValueOrDefault(parentId)
                    ?? await LoadSummaryInOpenConnectionAsync(db, tenant, parentId, cancellationToken).ConfigureAwait(false);
                if (summary is null)
                {
                    break;
                }

                byId[summary.Id] = summary;
                if (IsApprovedGoverning(summary))
                {
                    target = summary;
                    break;
                }

                cursor = summary.ParentVersionId;
            }
        }

        if (target is null)
        {
            return EmptyElements;
        }

        var governedEdges = await db.LineageEdges.AsNoTracking()
            .Where(e => e.TenantId == tenant
                && e.FromKind == NodeKinds.ProtocolVersion
                && e.FromId == target.Id.Value
                && e.ToKind == NodeKinds.ProtocolElement
                && e.Kind == LineageEdgeKind.GovernedBy)
            .Select(e => new { e.ToId, e.ToVersion, e.FromVersion })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (governedEdges.Count == 0)
        {
            return EmptyElements;
        }

        var governedByGuid = new Dictionary<Guid, (long ToVersion, long FromVersion)>(governedEdges.Count);
        foreach (var edge in governedEdges)
        {
            if (!governedByGuid.TryGetValue(edge.ToId, out var existing) || edge.FromVersion >= existing.FromVersion)
            {
                governedByGuid[edge.ToId] = (edge.ToVersion, edge.FromVersion);
            }
        }

        if (targetDesign is null)
        {
            var targetContent = await LoadContentInOpenConnectionAsync(db, tenant, target.Id, cancellationToken).ConfigureAwait(false);
            targetDesign = targetContent is not null ? ProtocolDesignDocument.Read(targetContent).Design : null;
            if (targetDesign is null)
            {
                return EmptyElements;
            }
        }

        var filtered = new Dictionary<string, NodeRef>(governedByGuid.Count, StringComparer.Ordinal);
        foreach (var entry in targetDesign.Elements())
        {
            var elementId = ProtocolElementId.For(target.StudyId, entry.Id);
            if (governedByGuid.TryGetValue(elementId.Value, out var governed))
            {
                filtered[entry.Id] = NodeRef.For(elementId, governed.ToVersion);
            }
        }

        return filtered;
    }

    private static bool IsApprovedGoverning(ProtocolVersionSummary summary) =>
        summary.ApprovalAttestationId is not null
        || summary.Status is ProtocolVersionStatus.Approved or ProtocolVersionStatus.Superseded;

    private static IQueryable<ProjectedVersionSummaryRow> ProjectSummaryRows(IQueryable<ProtocolVersion> query) =>
        query.Select(v => new ProjectedVersionSummaryRow(
            v.Id,
            v.StudyId,
            v.Number,
            v.ParentVersionId,
            v.Status,
            v.ContentHash,
            v.Amendment,
            v.ApprovalAttestationId,
            v.WithdrawalReason));

    private static ProtocolVersionSummary ToSummary(ProjectedVersionSummaryRow row) =>
        new(
            row.Id,
            row.StudyId,
            row.Number,
            row.ParentVersionId,
            row.Status,
            row.ContentHash,
            row.Amendment?.Intent,
            row.ApprovalAttestationId,
            row.WithdrawalReason);

    private sealed record ProjectedVersionSummaryRow(
        ProtocolVersionId Id,
        StudyId StudyId,
        int Number,
        ProtocolVersionId? ParentVersionId,
        ProtocolVersionStatus Status,
        string? ContentHash,
        ProtocolAmendment? Amendment,
        AttestationId? ApprovalAttestationId,
        string? WithdrawalReason);
}
