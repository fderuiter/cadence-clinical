using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Execution;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Persistence.Protocol;
using Cadence.Kernel.Persistence.Tenancy;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.References;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Kernel.Persistence.Execution;

/// <summary>
/// Implements <see cref="IEnrollmentScheduleReader"/> over a single leased <see cref="KernelDbContext"/> connection per
/// session (modeled on <c>KernelAuthorityStore</c>, ADR-2250), falling back transparently to individual ports when unit
/// tests override <see cref="IEnrollmentDirectory"/>, <see cref="IProtocolVersionReader"/>, or governance readers in DI.
/// </summary>
internal sealed class KernelEnrollmentScheduleReader(
    KernelTenantDbContextFactory contexts,
    IEnrollmentDirectory enrollments,
    IProtocolVersionReader versionReader,
    IServiceProvider services) : IEnrollmentScheduleReader
{
    private static readonly IReadOnlyDictionary<string, NodeRef> EmptyNodeRefs =
        new ReadOnlyDictionary<string, NodeRef>(new Dictionary<string, NodeRef>(StringComparer.Ordinal));

    public IEnrollmentScheduleReadSession OpenSession(TenantId tenant)
    {
        var governanceReader = services.GetService<IStudyGovernanceReader>();
        var effectivityReader = services.GetService<IEffectivityReader>();
        var studyDirectory = services.GetService<IStudyDirectory>();

        if (enrollments is KernelEnrollmentDirectory
            && versionReader is KernelProtocolVersionReader
            && governanceReader is null or KernelStudyGovernanceReader
            && effectivityReader is null or KernelEffectivityReader
            && studyDirectory is null or KernelStudyDirectory)
        {
            return new LeasedEnrollmentScheduleReadSession(contexts, tenant);
        }

        return new DelegatingEnrollmentScheduleReadSession(
            tenant,
            enrollments,
            versionReader,
            governanceReader,
            effectivityReader,
            studyDirectory);
    }

    private sealed class LeasedEnrollmentScheduleReadSession(
        KernelTenantDbContextFactory contexts,
        TenantId tenant) : IEnrollmentScheduleReadSession
    {
        private KernelDbContext? _db;
        private bool _connectionOpen;

        public async Task<EnrollmentScheduleHeaderReadResult?> ReadHeaderAsync(
            EnrollmentId enrollmentId,
            DateTimeOffset validAt,
            DateTimeOffset knownAt,
            CancellationToken cancellationToken = default)
        {
            var db = await EnsureOpenConnectionAsync(cancellationToken).ConfigureAwait(false);

            var row = await (
                    from e in db.Enrollments.AsNoTracking().IgnoreAutoIncludes()
                    join ss in db.StudySites.AsNoTracking()
                        on new { e.TenantId, Id = e.StudySiteId } equals new { ss.TenantId, ss.Id }
                    join site in db.Sites.AsNoTracking()
                        on new { ss.TenantId, Id = ss.SiteId } equals new { site.TenantId, site.Id }
                    where e.TenantId == tenant && e.Id == enrollmentId
                    select new
                    {
                        e.Id,
                        e.ParticipantId,
                        e.StudyId,
                        e.StudySiteId,
                        e.SubjectCode,
                        e.Status,
                        e.StatusSince,
                        e.EnrollmentNumber,
                        e.ContentHash,
                        site.SiteCode,
                        site.Country,
                    })
                .SingleOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);
            if (row is null)
            {
                return null;
            }

            var enrollmentState = new EnrollmentState(
                row.Id,
                row.ParticipantId,
                row.StudyId,
                row.StudySiteId,
                row.SubjectCode,
                row.Status,
                row.StatusSince,
                row.EnrollmentNumber,
                row.ContentHash);

            var studyVersions = await KernelProtocolVersionReader
                .LoadStudySummariesInOpenConnectionAsync(db, tenant, row.StudyId, cancellationToken)
                .ConfigureAwait(false);

            var effectivities = await db.Effectivities.AsNoTracking()
                .Include(e => e.Periods)
                .Where(e => e.TenantId == tenant && e.StudyId == row.StudyId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            var deciding = EffectivityResolution.EffectiveAt(
                effectivities,
                row.StudySiteId,
                row.Country,
                validAt,
                knownAt);

            List<EffectiveVersion> effectiveVersions;
            if (deciding.Count == 0)
            {
                effectiveVersions = [];
            }
            else
            {
                var versionNumbers = new Dictionary<ProtocolVersionId, int>(studyVersions.Count);
                foreach (var summary in studyVersions)
                {
                    versionNumbers[summary.Id] = summary.Number;
                }

                var missingVersionIds = deciding
                    .Select(e => e.ProtocolVersionId)
                    .Where(id => !versionNumbers.ContainsKey(id))
                    .Distinct()
                    .ToList();
                if (missingVersionIds.Count > 0)
                {
                    var extraNumbers = await db.ProtocolVersions.AsNoTracking()
                        .Where(v => v.TenantId == tenant && missingVersionIds.Contains(v.Id))
                        .Select(v => new { v.Id, v.Number })
                        .ToListAsync(cancellationToken)
                        .ConfigureAwait(false);
                    foreach (var extra in extraNumbers)
                    {
                        versionNumbers[extra.Id] = extra.Number;
                    }
                }

                effectiveVersions = [.. deciding
                    .Select(e => new EffectiveVersion(
                        e.ProtocolVersionId,
                        versionNumbers.GetValueOrDefault(e.ProtocolVersionId),
                        e.Id,
                        e.ScopeLevel))
                    .OrderByDescending(v => v.Number)];
            }

            return new EnrollmentScheduleHeaderReadResult(
                enrollmentState,
                row.SiteCode,
                row.Country,
                effectiveVersions,
                studyVersions);
        }

        public async Task<EnrollmentScheduleGoverningReadResult> ReadGoverningAsync(
            ProtocolVersionId governingVersionId,
            ProtocolVersionSummary? governingSummary,
            IReadOnlyList<ProtocolVersionSummary> studyVersions,
            CancellationToken cancellationToken = default)
        {
            var db = await EnsureOpenConnectionAsync(cancellationToken).ConfigureAwait(false);

            var summary = governingSummary
                ?? await KernelProtocolVersionReader
                    .LoadSummaryInOpenConnectionAsync(db, tenant, governingVersionId, cancellationToken)
                    .ConfigureAwait(false);

            var content = await KernelProtocolVersionReader
                .LoadContentInOpenConnectionAsync(db, tenant, governingVersionId, cancellationToken)
                .ConfigureAwait(false);
            var design = content is not null ? ProtocolDesignDocument.Read(content).Design : null;
            if (design is null || summary is null)
            {
                return new EnrollmentScheduleGoverningReadResult(summary, design, EmptyNodeRefs, EmptyNodeRefs);
            }

            var governedElements = await KernelProtocolVersionReader
                .LoadGovernedProtocolElementsInOpenConnectionAsync(
                    db,
                    tenant,
                    summary,
                    studyVersions,
                    design,
                    includeApprovedAncestorWhenUnapproved: false,
                    cancellationToken)
                .ConfigureAwait(false);
            var formSnapshots = await KernelProtocolVersionReader
                .LoadFormVersionSnapshotsInOpenConnectionAsync(db, tenant, governingVersionId, cancellationToken)
                .ConfigureAwait(false);

            return new EnrollmentScheduleGoverningReadResult(summary, design, governedElements, formSnapshots);
        }

        public async ValueTask DisposeAsync()
        {
            if (_db is { } db)
            {
                _db = null;
                try
                {
                    if (_connectionOpen)
                    {
                        _connectionOpen = false;
                        await db.Database.CloseConnectionAsync().ConfigureAwait(false);
                    }
                }
                finally
                {
                    await db.DisposeAsync().ConfigureAwait(false);
                }
            }
        }

        private async Task<KernelDbContext> EnsureOpenConnectionAsync(CancellationToken cancellationToken)
        {
            if (_db is null)
            {
                _db = contexts.Create(tenant);
            }

            if (!_connectionOpen)
            {
                await _db.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
                _connectionOpen = true;
            }

            return _db;
        }
    }

    private sealed class DelegatingEnrollmentScheduleReadSession(
        TenantId tenant,
        IEnrollmentDirectory enrollments,
        IProtocolVersionReader versionReader,
        IStudyGovernanceReader? governanceReader,
        IEffectivityReader? effectivityReader,
        IStudyDirectory? studyDirectory) : IEnrollmentScheduleReadSession
    {
        public async Task<EnrollmentScheduleHeaderReadResult?> ReadHeaderAsync(
            EnrollmentId enrollmentId,
            DateTimeOffset validAt,
            DateTimeOffset knownAt,
            CancellationToken cancellationToken = default)
        {
            if (await enrollments.FindAsync(tenant, enrollmentId, cancellationToken).ConfigureAwait(false) is not { } enrollment)
            {
                return null;
            }

            StudySiteGovernanceSummary? siteGovernance = null;
            if (governanceReader is not null)
            {
                siteGovernance = await governanceReader
                    .FindStudySiteAsync(tenant, enrollment.StudySiteId, validAt, knownAt, cancellationToken)
                    .ConfigureAwait(false);
            }

            IReadOnlyList<EffectiveVersion> effectiveVersions = siteGovernance?.EffectiveVersions ?? [];
            if (siteGovernance is null && effectivityReader is not null)
            {
                effectiveVersions = await effectivityReader
                    .EffectiveAtAsync(tenant, enrollment.StudySiteId, validAt, knownAt, cancellationToken)
                    .ConfigureAwait(false);
            }

            string? siteCode = siteGovernance?.SiteCode;
            string? country = siteGovernance?.Country;
            if ((siteCode is null || country is null) && studyDirectory is not null)
            {
                var siteEntry = await studyDirectory
                    .FindStudySiteAsync(tenant, enrollment.StudySiteId, cancellationToken)
                    .ConfigureAwait(false);
                siteCode ??= siteEntry?.SiteCode;
                country ??= siteEntry?.Country;
            }

            var studyVersions = await versionReader
                .ListForStudyAsync(tenant, enrollment.StudyId, cancellationToken)
                .ConfigureAwait(false);

            return new EnrollmentScheduleHeaderReadResult(
                enrollment,
                siteCode,
                country,
                effectiveVersions,
                studyVersions);
        }

        public async Task<EnrollmentScheduleGoverningReadResult> ReadGoverningAsync(
            ProtocolVersionId governingVersionId,
            ProtocolVersionSummary? governingSummary,
            IReadOnlyList<ProtocolVersionSummary> studyVersions,
            CancellationToken cancellationToken = default)
        {
            var summary = governingSummary
                ?? await versionReader.GetAsync(tenant, governingVersionId, cancellationToken).ConfigureAwait(false);
            var design = await versionReader
                .GetDesignAsync(tenant, governingVersionId, cancellationToken)
                .ConfigureAwait(false);
            if (design is null || summary is null)
            {
                return new EnrollmentScheduleGoverningReadResult(summary, design, EmptyNodeRefs, EmptyNodeRefs);
            }

            var governedElements = await versionReader
                .GetGovernedProtocolElementsAsync(
                    tenant,
                    governingVersionId,
                    includeApprovedAncestorWhenUnapproved: false,
                    cancellationToken)
                .ConfigureAwait(false);
            var formSnapshots = await versionReader
                .GetFormVersionSnapshotsAsync(tenant, governingVersionId, cancellationToken)
                .ConfigureAwait(false);

            return new EnrollmentScheduleGoverningReadResult(summary, design, governedElements, formSnapshots);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
