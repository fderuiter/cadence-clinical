using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Evidence;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Domain.Knowledge;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Persistence.Tenancy;
using Cadence.Kernel.Persistence.Validation;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.References;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;
using Cadence.Kernel.Validation;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Kernel.Persistence.Evidence;

/// <summary>
/// Reads study locks and their release history from canonical kernel assertions (spec §10.5, ADR-2621).
/// </summary>
internal sealed class KernelLockRecords(KernelTenantDbContextFactory contexts, IClock clock) : ILockRecords
{
    public async Task<StudyLockEntry?> FindAsync(TenantId tenant, AssertionId lockId, CancellationToken cancellationToken)
    {
        await using var db = contexts.Create(tenant);
        var assertion = await db.Assertions.AsNoTracking()
            .SingleOrDefaultAsync(a => a.Id == lockId && a.RetractsId == null, cancellationToken)
            .ConfigureAwait(false);
        if (assertion is null || !assertion.IsLock)
        {
            return null;
        }

        var release = await db.Assertions.AsNoTracking()
            .Where(a => a.RetractsId == lockId)
            .OrderBy(a => a.AssertedAt)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        var entries = await HydrateAsync(
            db,
            assertion.StudyId,
            [assertion],
            release is null ? new Dictionary<AssertionId, Assertion>() : new Dictionary<AssertionId, Assertion> { [lockId] = release },
            cancellationToken).ConfigureAwait(false);
        return entries.SingleOrDefault();
    }

    public async Task<StudyLockList?> ListByStudyAsync(
        TenantId tenant,
        StudyId study,
        DateTimeOffset validAt,
        DateTimeOffset knownAt,
        bool activeOnly,
        CancellationToken cancellationToken)
    {
        await using var db = contexts.Create(tenant);
        var foundStudy = await db.Studies.AsNoTracking()
            .SingleOrDefaultAsync(s => s.Id == study, cancellationToken)
            .ConfigureAwait(false);
        if (foundStudy is null)
        {
            return null;
        }

        var lockRows = new List<Assertion>();
        var lockStream = db.Assertions.AsNoTracking()
            .Where(a => a.StudyId == study
                && (a.Kind == AssertionKind.Frozen || a.Kind == AssertionKind.Locked)
                && a.AssertedAt <= knownAt)
            .AsAsyncEnumerable();
        await foreach (var row in lockStream.WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            lockRows.Add(row);
        }

        var applied = lockRows
            .Where(a => a.RetractsId is null)
            .ToList();
        var releasesByLock = lockRows
            .Where(a => a.RetractsId is not null)
            .GroupBy(a => a.RetractsId!.Value)
            .ToDictionary(g => g.Key, g => g.OrderBy(r => r.AssertedAt).First());

        if (activeOnly)
        {
            applied = [.. applied.Where(a => !releasesByLock.ContainsKey(a.Id))];
        }

        var hydrated = await HydrateAsync(db, study, applied, releasesByLock, cancellationToken, validAt, knownAt).ConfigureAwait(false);
        var ordered = hydrated
            .OrderBy(e => LockScopes.OrderOf(e.Scope.Kind))
            .ThenBy(e => e.LockedAt)
            .ThenBy(e => e.LockId)
            .ToList();

        return new StudyLockList(foundStudy.Id, foundStudy.StudyCode, validAt, knownAt, ordered);
    }

    public Task<LockReadinessSnapshot?> ReadReadinessAsync(
        TenantId tenant,
        StudyId study,
        NodeRef scope,
        CancellationToken cancellationToken) =>
        ReadReadinessAsync(tenant, study, scope, LockMilestone.InterimCut, cancellationToken);

    public async Task<LockReadinessSnapshot?> ReadReadinessAsync(
        TenantId tenant,
        StudyId study,
        NodeRef scope,
        LockMilestone milestone,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        await using var db = contexts.Create(tenant);
        var foundStudy = await db.Studies.AsNoTracking()
            .SingleOrDefaultAsync(s => s.Id == study, cancellationToken)
            .ConfigureAwait(false);
        if (foundStudy is null || !await ScopeExistsInStudyAsync(db, study, scope, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return await EvaluateReadinessAsync(db, foundStudy.Id, foundStudy.StudyCode, scope, clock.UtcNow, milestone, cancellationToken).ConfigureAwait(false);
    }

    public Task<LockApplyPrecheck> PrecheckApplyAsync(
        TenantId tenant,
        StudyId study,
        NodeRef scope,
        LockKind kind,
        CancellationToken cancellationToken) =>
        PrecheckApplyAsync(tenant, study, scope, kind, LockMilestone.InterimCut, cancellationToken);

    public async Task<LockApplyPrecheck> PrecheckApplyAsync(
        TenantId tenant,
        StudyId study,
        NodeRef scope,
        LockKind kind,
        LockMilestone milestone,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        await using var db = contexts.Create(tenant);
        var foundStudy = await db.Studies.AsNoTracking()
            .SingleOrDefaultAsync(s => s.Id == study, cancellationToken)
            .ConfigureAwait(false);
        if (foundStudy is null)
        {
            return new LockApplyPrecheck(ScopeExistsInStudy: false, AlreadyLocked: false, Readiness: null);
        }

        var (exists, ancestors) = await ResolveScopeAncestorsInStudyAsync(db, study, scope, cancellationToken).ConfigureAwait(false);
        if (!exists)
        {
            return new LockApplyPrecheck(ScopeExistsInStudy: false, AlreadyLocked: false, Readiness: null);
        }

        var candidateScopes = new List<NodeRef>(ancestors.Count + 1);
        candidateScopes.AddRange(ancestors);
        candidateScopes.Add(scope);
        var targetGuids = candidateScopes.Select(s => s.Id).ToList();

        var candidateLocks = await db.Assertions.AsNoTracking()
            .Where(a => a.StudyId == study
                && (a.Kind == AssertionKind.Frozen || a.Kind == AssertionKind.Locked)
                && a.RetractsId == null
                && targetGuids.Contains(a.TargetId))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        candidateLocks = [.. candidateLocks.Where(a => candidateScopes.Any(s => s.Kind == a.TargetKind && s.Id == a.TargetId))];
        if (candidateLocks.Count > 0)
        {
            var candidateIds = candidateLocks.Select(a => a.Id).ToList();
            var retracted = await db.Assertions.AsNoTracking()
                .Where(a => a.RetractsId != null && candidateIds.Contains(a.RetractsId.Value))
                .Select(a => a.RetractsId!.Value)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            var retractedSet = retracted.ToHashSet();
            var activeLocks = candidateLocks.Where(a => !retractedSet.Contains(a.Id)).ToList();

            var ancestorLock = activeLocks
                .Where(a => !(a.TargetKind == scope.Kind && a.TargetId == scope.Id))
                .OrderBy(a => LockScopes.OrderOf(a.TargetKind))
                .ThenBy(a => a.AssertedAt)
                .FirstOrDefault();
            if (ancestorLock is not null)
            {
                return new LockApplyPrecheck(
                    ScopeExistsInStudy: true,
                    AlreadyLocked: true,
                    Readiness: null,
                    CoveringLockScope: ancestorLock.Target,
                    CoveringLockKind: (LockKind)ancestorLock.Kind);
            }

            var targetAssertionKind = (AssertionKind)kind;
            if (activeLocks.Any(a => a.TargetKind == scope.Kind && a.TargetId == scope.Id && a.Kind == targetAssertionKind))
            {
                return new LockApplyPrecheck(
                    ScopeExistsInStudy: true,
                    AlreadyLocked: true,
                    Readiness: null,
                    CoveringLockScope: scope,
                    CoveringLockKind: kind);
            }
        }

        if (kind != LockKind.Locked)
        {
            return new LockApplyPrecheck(ScopeExistsInStudy: true, AlreadyLocked: false, Readiness: null);
        }

        var readiness = await EvaluateReadinessAsync(db, foundStudy.Id, foundStudy.StudyCode, scope, clock.UtcNow, milestone, cancellationToken).ConfigureAwait(false);
        return new LockApplyPrecheck(ScopeExistsInStudy: true, AlreadyLocked: false, Readiness: readiness);
    }

    public async Task<ScopeWriteLockCheck> CheckScopeWriteLockAsync(
        TenantId tenant,
        string studyCodeOrId,
        string? siteCodeOrId = null,
        string? subjectCode = null,
        Guid? enrollmentId = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(studyCodeOrId))
        {
            return new ScopeWriteLockCheck(StudyExists: false, Locked: false, LockKind: null, ScopeKind: null);
        }

        var trimmedStudy = studyCodeOrId.Trim();
        await using var db = contexts.Create(tenant);

        Study? foundStudy;
        if (NodeRef.TryParse(trimmedStudy, out var studyNode) && studyNode.Kind == NodeKinds.Study)
        {
            var parsedStudyId = StudyId.FromGuid(studyNode.Id);
            foundStudy = await db.Studies.AsNoTracking()
                .SingleOrDefaultAsync(s => s.Id == parsedStudyId, cancellationToken)
                .ConfigureAwait(false);
        }
        else if (Guid.TryParse(trimmedStudy, out var rawStudyGuid))
        {
            var parsedStudyId = StudyId.FromGuid(rawStudyGuid);
            foundStudy = await db.Studies.AsNoTracking()
                .FirstOrDefaultAsync(s => s.Id == parsedStudyId || s.StudyCode == trimmedStudy, cancellationToken)
                .ConfigureAwait(false);
        }
        else
        {
            foundStudy = await db.Studies.AsNoTracking()
                .SingleOrDefaultAsync(s => s.StudyCode == trimmedStudy, cancellationToken)
                .ConfigureAwait(false);
        }

        if (foundStudy is null)
        {
            return new ScopeWriteLockCheck(StudyExists: false, Locked: false, LockKind: null, ScopeKind: null);
        }

        var study = foundStudy.Id;
        var hasExplicitSite = !string.IsNullOrWhiteSpace(siteCodeOrId);
        StudySiteId? resolvedStudySiteId = null;
        if (hasExplicitSite)
        {
            var trimmedSite = siteCodeOrId!.Trim();
            if (NodeRef.TryParse(trimmedSite, out var siteNode) && siteNode.Kind == NodeKinds.StudySite)
            {
                var candidateId = StudySiteId.FromGuid(siteNode.Id);
                var exists = await db.StudySites.AsNoTracking()
                    .AnyAsync(s => s.StudyId == study && s.Id == candidateId, cancellationToken)
                    .ConfigureAwait(false);
                if (exists)
                {
                    resolvedStudySiteId = candidateId;
                }
            }
            else if (Guid.TryParse(trimmedSite, out var rawSiteGuid))
            {
                var asStudySite = StudySiteId.FromGuid(rawSiteGuid);
                var asSite = SiteId.FromGuid(rawSiteGuid);
                resolvedStudySiteId = await db.StudySites.AsNoTracking()
                    .Where(s => s.StudyId == study && (s.Id == asStudySite || s.SiteId == asSite))
                    .Select(s => (StudySiteId?)s.Id)
                    .FirstOrDefaultAsync(cancellationToken)
                    .ConfigureAwait(false);
            }

            if (resolvedStudySiteId is null)
            {
                resolvedStudySiteId = await (
                        from ss in db.StudySites.AsNoTracking()
                        join s in db.Sites.AsNoTracking() on ss.SiteId equals s.Id
                        where ss.StudyId == study && s.SiteCode == trimmedSite
                        select (StudySiteId?)ss.Id)
                    .FirstOrDefaultAsync(cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        EnrollmentId? resolvedEnrollmentId = null;
        StudySiteId? enrollmentStudySiteId = null;
        if (enrollmentId is { } givenEnrollment && givenEnrollment != Guid.Empty)
        {
            var candidateEnrollmentId = EnrollmentId.FromGuid(givenEnrollment);
            var matchedEnrollment = await db.Enrollments.AsNoTracking()
                .Where(e => e.StudyId == study && e.Id == candidateEnrollmentId)
                .Select(e => new { e.Id, e.StudySiteId })
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);
            if (matchedEnrollment is not null)
            {
                resolvedEnrollmentId = matchedEnrollment.Id;
                enrollmentStudySiteId = matchedEnrollment.StudySiteId;
                if (!hasExplicitSite)
                {
                    resolvedStudySiteId = matchedEnrollment.StudySiteId;
                }
            }
        }
        else if (!string.IsNullOrWhiteSpace(subjectCode) && SubjectCode.TryFrom(subjectCode.Trim(), out var parsedSubjectCode))
        {
            var matchedEnrollment = await db.Enrollments.AsNoTracking()
                .Where(e => e.StudyId == study && e.SubjectCode == parsedSubjectCode)
                .Select(e => new { e.Id, e.StudySiteId })
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);
            if (matchedEnrollment is not null)
            {
                resolvedEnrollmentId = matchedEnrollment.Id;
                enrollmentStudySiteId = matchedEnrollment.StudySiteId;
                if (!hasExplicitSite)
                {
                    resolvedStudySiteId = matchedEnrollment.StudySiteId;
                }
            }
        }

        var coveringScopes = new List<NodeRef> { NodeRef.For(study) };
        if (resolvedStudySiteId is { } ssid)
        {
            coveringScopes.Add(NodeRef.For(ssid));
        }

        if (enrollmentStudySiteId is { } esid && esid != resolvedStudySiteId)
        {
            coveringScopes.Add(NodeRef.For(esid));
        }

        if (resolvedEnrollmentId is { } eid)
        {
            coveringScopes.Add(NodeRef.For(eid));
        }

        var targetGuids = coveringScopes.Select(s => s.Id).ToList();
        var candidateLocks = await db.Assertions.AsNoTracking()
            .Where(a => a.StudyId == study
                && (a.Kind == AssertionKind.Frozen || a.Kind == AssertionKind.Locked)
                && a.RetractsId == null
                && targetGuids.Contains(a.TargetId))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        candidateLocks = [.. candidateLocks.Where(a => coveringScopes.Any(s => s.Kind == a.TargetKind && s.Id == a.TargetId))];
        if (candidateLocks.Count == 0)
        {
            return new ScopeWriteLockCheck(
                StudyExists: true,
                Locked: false,
                LockKind: null,
                ScopeKind: null,
                StudyId: study,
                StudySiteId: resolvedStudySiteId,
                EnrollmentId: resolvedEnrollmentId,
                CoveringLocks: [],
                EnrollmentStudySiteId: enrollmentStudySiteId);
        }

        var candidateIds = candidateLocks.Select(l => l.Id).ToList();
        var retracted = await db.Assertions.AsNoTracking()
            .Where(r => r.RetractsId != null && candidateIds.Contains(r.RetractsId.Value))
            .Select(r => r.RetractsId!.Value)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var retractedSet = retracted.ToHashSet();
        var activeCandidates = candidateLocks
            .Where(l => !retractedSet.Contains(l.Id))
            .OrderByDescending(l => l.Kind == AssertionKind.Locked)
            .ThenBy(l => LockScopes.OrderOf(l.TargetKind))
            .Select(l => new ScopeWriteLockCandidate((LockKind)l.Kind, new NodeRef(l.TargetKind, l.TargetId)))
            .ToList();
        var active = activeCandidates.FirstOrDefault();
        if (active is null)
        {
            return new ScopeWriteLockCheck(
                StudyExists: true,
                Locked: false,
                LockKind: null,
                ScopeKind: null,
                StudyId: study,
                StudySiteId: resolvedStudySiteId,
                EnrollmentId: resolvedEnrollmentId,
                CoveringLocks: [],
                EnrollmentStudySiteId: enrollmentStudySiteId);
        }

        return new ScopeWriteLockCheck(
            StudyExists: true,
            Locked: true,
            LockKind: active.Kind,
            ScopeKind: active.Scope.Kind,
            StudyId: study,
            StudySiteId: resolvedStudySiteId,
            EnrollmentId: resolvedEnrollmentId,
            CoveringLocks: activeCandidates,
            EnrollmentStudySiteId: enrollmentStudySiteId);
    }

    public async Task<BatchScopeWriteLockCheck> CheckBatchScopeWriteLocksAsync(
        TenantId tenant,
        string studyCodeOrId,
        IReadOnlyList<string> siteCodesOrIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(siteCodesOrIds);
        if (string.IsNullOrWhiteSpace(studyCodeOrId))
        {
            return new BatchScopeWriteLockCheck(StudyExists: false, Locked: false, LockKind: null, ScopeKind: null);
        }

        var trimmedStudy = studyCodeOrId.Trim();
        await using var db = contexts.Create(tenant);

        Study? foundStudy;
        if (NodeRef.TryParse(trimmedStudy, out var studyNode) && studyNode.Kind == NodeKinds.Study)
        {
            var parsedStudyId = StudyId.FromGuid(studyNode.Id);
            foundStudy = await db.Studies.AsNoTracking()
                .SingleOrDefaultAsync(s => s.Id == parsedStudyId, cancellationToken)
                .ConfigureAwait(false);
        }
        else if (Guid.TryParse(trimmedStudy, out var rawStudyGuid))
        {
            var parsedStudyId = StudyId.FromGuid(rawStudyGuid);
            foundStudy = await db.Studies.AsNoTracking()
                .FirstOrDefaultAsync(s => s.Id == parsedStudyId || s.StudyCode == trimmedStudy, cancellationToken)
                .ConfigureAwait(false);
        }
        else
        {
            foundStudy = await db.Studies.AsNoTracking()
                .SingleOrDefaultAsync(s => s.StudyCode == trimmedStudy, cancellationToken)
                .ConfigureAwait(false);
        }

        if (foundStudy is null)
        {
            return new BatchScopeWriteLockCheck(StudyExists: false, Locked: false, LockKind: null, ScopeKind: null);
        }

        var study = foundStudy.Id;
        var distinctTokens = new List<string>();
        var seenTokens = new HashSet<string>(StringComparer.Ordinal);
        var candidateStudySiteIds = new List<StudySiteId>();
        var candidateRawSiteIds = new List<SiteId>();
        var candidatePlainCodes = new List<string>();

        foreach (string rawToken in siteCodesOrIds)
        {
            if (string.IsNullOrWhiteSpace(rawToken))
            {
                continue;
            }

            string trimmedSite = rawToken.Trim();
            if (!seenTokens.Add(trimmedSite))
            {
                continue;
            }

            distinctTokens.Add(trimmedSite);
            if (NodeRef.TryParse(trimmedSite, out var siteNode) && siteNode.Kind == NodeKinds.StudySite)
            {
                candidateStudySiteIds.Add(StudySiteId.FromGuid(siteNode.Id));
            }
            else if (Guid.TryParse(trimmedSite, out var rawSiteGuid))
            {
                candidateStudySiteIds.Add(StudySiteId.FromGuid(rawSiteGuid));
                candidateRawSiteIds.Add(SiteId.FromGuid(rawSiteGuid));
            }

            candidatePlainCodes.Add(trimmedSite);
        }

        var resolvedStudySites = new Dictionary<string, StudySiteId>(StringComparer.Ordinal);
        if (distinctTokens.Count > 0)
        {
            var matchedStudySites = await (
                    from ss in db.StudySites.AsNoTracking()
                    join s in db.Sites.AsNoTracking() on ss.SiteId equals s.Id
                    where ss.StudyId == study
                        && (candidateStudySiteIds.Contains(ss.Id)
                            || candidateRawSiteIds.Contains(ss.SiteId)
                            || candidatePlainCodes.Contains(s.SiteCode))
                    select new { ss.Id, ss.SiteId, s.SiteCode })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            var byStudySiteId = new Dictionary<StudySiteId, StudySiteId>();
            var bySiteId = new Dictionary<SiteId, StudySiteId>();
            var bySiteCode = new Dictionary<string, StudySiteId>(StringComparer.Ordinal);
            foreach (var row in matchedStudySites)
            {
                byStudySiteId.TryAdd(row.Id, row.Id);
                bySiteId.TryAdd(row.SiteId, row.Id);
                bySiteCode.TryAdd(row.SiteCode, row.Id);
            }

            foreach (string token in distinctTokens)
            {
                StudySiteId? resolved = null;
                if (NodeRef.TryParse(token, out var siteNode) && siteNode.Kind == NodeKinds.StudySite)
                {
                    var candidateId = StudySiteId.FromGuid(siteNode.Id);
                    if (byStudySiteId.TryGetValue(candidateId, out var matchedByNode))
                    {
                        resolved = matchedByNode;
                    }
                }
                else if (Guid.TryParse(token, out var rawSiteGuid))
                {
                    if (byStudySiteId.TryGetValue(StudySiteId.FromGuid(rawSiteGuid), out var matchedAsStudySite))
                    {
                        resolved = matchedAsStudySite;
                    }
                    else if (bySiteId.TryGetValue(SiteId.FromGuid(rawSiteGuid), out var matchedAsSite))
                    {
                        resolved = matchedAsSite;
                    }
                }

                if (resolved is null && bySiteCode.TryGetValue(token, out var matchedByCode))
                {
                    resolved = matchedByCode;
                }

                if (resolved is { } studySiteId)
                {
                    resolvedStudySites[token] = studySiteId;
                }
            }
        }

        var coveringScopes = new List<NodeRef>(1 + resolvedStudySites.Count) { NodeRef.For(study) };
        var seenSiteIds = new HashSet<StudySiteId>();
        foreach (var resolvedSiteId in resolvedStudySites.Values)
        {
            if (seenSiteIds.Add(resolvedSiteId))
            {
                coveringScopes.Add(NodeRef.For(resolvedSiteId));
            }
        }

        var targetGuids = coveringScopes.Select(s => s.Id).ToList();
        var candidateLocks = await db.Assertions.AsNoTracking()
            .Where(a => a.StudyId == study
                && (a.Kind == AssertionKind.Frozen || a.Kind == AssertionKind.Locked)
                && a.RetractsId == null
                && targetGuids.Contains(a.TargetId))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        candidateLocks = [.. candidateLocks.Where(a => coveringScopes.Any(s => s.Kind == a.TargetKind && s.Id == a.TargetId))];
        if (candidateLocks.Count == 0)
        {
            return new BatchScopeWriteLockCheck(
                StudyExists: true,
                Locked: false,
                LockKind: null,
                ScopeKind: null,
                StudyId: study,
                ResolvedStudySites: resolvedStudySites,
                CoveringLocks: []);
        }

        var candidateIds = candidateLocks.Select(l => l.Id).ToList();
        var retracted = await db.Assertions.AsNoTracking()
            .Where(r => r.RetractsId != null && candidateIds.Contains(r.RetractsId.Value))
            .Select(r => r.RetractsId!.Value)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var retractedSet = retracted.ToHashSet();
        var activeCandidates = candidateLocks
            .Where(l => !retractedSet.Contains(l.Id))
            .OrderByDescending(l => l.Kind == AssertionKind.Locked)
            .ThenBy(l => LockScopes.OrderOf(l.TargetKind))
            .Select(l => new ScopeWriteLockCandidate((LockKind)l.Kind, new NodeRef(l.TargetKind, l.TargetId)))
            .ToList();
        var active = activeCandidates.FirstOrDefault();
        if (active is null)
        {
            return new BatchScopeWriteLockCheck(
                StudyExists: true,
                Locked: false,
                LockKind: null,
                ScopeKind: null,
                StudyId: study,
                ResolvedStudySites: resolvedStudySites,
                CoveringLocks: []);
        }

        return new BatchScopeWriteLockCheck(
            StudyExists: true,
            Locked: true,
            LockKind: active.Kind,
            ScopeKind: active.Scope.Kind,
            StudyId: study,
            ResolvedStudySites: resolvedStudySites,
            CoveringLocks: activeCandidates);
    }

    private static async Task<(bool Exists, IReadOnlyList<NodeRef> Ancestors)> ResolveScopeAncestorsInStudyAsync(
        KernelDbContext db,
        StudyId study,
        NodeRef scope,
        CancellationToken cancellationToken)
    {
        switch (scope.Kind)
        {
            case NodeKinds.Study:
                return StudyId.FromGuid(scope.Id) == study ? (true, []) : (false, []);

            case NodeKinds.StudySite:
                var siteId = StudySiteId.FromGuid(scope.Id);
                var siteExists = await db.StudySites.AsNoTracking()
                    .AnyAsync(s => s.Id == siteId && s.StudyId == study, cancellationToken)
                    .ConfigureAwait(false);
                return siteExists
                    ? (true, [.. LockScopes.Covering(study, siteId).Where(s => s != scope)])
                    : (false, []);

            case NodeKinds.Enrollment:
                var enrollmentId = EnrollmentId.FromGuid(scope.Id);
                var enrollment = await db.Enrollments.AsNoTracking()
                    .Where(e => e.Id == enrollmentId && e.StudyId == study)
                    .Select(e => new { e.Id, e.StudySiteId })
                    .FirstOrDefaultAsync(cancellationToken)
                    .ConfigureAwait(false);
                return enrollment is not null
                    ? (true, [.. LockScopes.Covering(study, enrollment.StudySiteId, enrollment.Id).Where(s => s != scope)])
                    : (false, []);

            case NodeKinds.CollectionInstance:
                var instanceId = CollectionInstanceId.FromGuid(scope.Id);
                var instance = await db.CollectionInstances.AsNoTracking()
                    .Where(c => c.Id == instanceId && c.StudyId == study)
                    .Select(c => new { c.Id, c.StudySiteId, c.EnrollmentId })
                    .FirstOrDefaultAsync(cancellationToken)
                    .ConfigureAwait(false);
                return instance is not null
                    ? (true, [.. LockScopes.Covering(study, instance.StudySiteId, instance.EnrollmentId, instance: instance.Id).Where(s => s != scope)])
                    : (false, []);

            case NodeKinds.Observation:
                var obsId = ObservationId.FromGuid(scope.Id);
                var obs = await db.Observations.AsNoTracking()
                    .IgnoreAutoIncludes()
                    .Where(o => o.Id == obsId && o.StudyId == study)
                    .Select(o => new { o.Id, o.EnrollmentId })
                    .FirstOrDefaultAsync(cancellationToken)
                    .ConfigureAwait(false);
                if (obs is null)
                {
                    return (false, []);
                }

                var obsEnrollment = await db.Enrollments.AsNoTracking()
                    .Where(e => e.Id == obs.EnrollmentId && e.StudyId == study)
                    .Select(e => new { e.Id, e.StudySiteId })
                    .FirstOrDefaultAsync(cancellationToken)
                    .ConfigureAwait(false);
                if (obsEnrollment is null)
                {
                    return (false, []);
                }

                var containingInstanceId = await db.CollectionInstances.AsNoTracking()
                    .Where(c => c.StudyId == study && c.Members.Any(m => m.ObservationId == obsId))
                    .Select(c => (CollectionInstanceId?)c.Id)
                    .FirstOrDefaultAsync(cancellationToken)
                    .ConfigureAwait(false);
                return (true, [.. LockScopes.Covering(study, obsEnrollment.StudySiteId, obsEnrollment.Id, obs.Id, containingInstanceId).Where(s => s != scope)]);

            default:
                return (false, []);
        }
    }

    private static async Task<bool> ScopeExistsInStudyAsync(
        KernelDbContext db,
        StudyId study,
        NodeRef scope,
        CancellationToken cancellationToken) =>
        scope.Kind switch
        {
            NodeKinds.Study => StudyId.FromGuid(scope.Id) == study,
            NodeKinds.StudySite => await db.StudySites.AsNoTracking()
                .AnyAsync(s => s.Id == StudySiteId.FromGuid(scope.Id) && s.StudyId == study, cancellationToken)
                .ConfigureAwait(false),
            NodeKinds.Enrollment => await db.Enrollments.AsNoTracking()
                .AnyAsync(e => e.Id == EnrollmentId.FromGuid(scope.Id) && e.StudyId == study, cancellationToken)
                .ConfigureAwait(false),
            NodeKinds.CollectionInstance => await db.CollectionInstances.AsNoTracking()
                .AnyAsync(c => c.Id == CollectionInstanceId.FromGuid(scope.Id) && c.StudyId == study, cancellationToken)
                .ConfigureAwait(false),
            NodeKinds.Observation => await db.Observations.AsNoTracking()
                .IgnoreAutoIncludes()
                .AnyAsync(o => o.Id == ObservationId.FromGuid(scope.Id) && o.StudyId == study, cancellationToken)
                .ConfigureAwait(false),
            _ => false,
        };

    private static async Task<LockReadinessSnapshot> EvaluateReadinessAsync(
        KernelDbContext db,
        StudyId study,
        string studyCode,
        NodeRef scope,
        DateTimeOffset evaluatedAt,
        LockMilestone milestone,
        CancellationToken cancellationToken)
    {
        List<CollectionInstance> instances;
        List<Observation> coveredObservations;
        List<Enrollment>? scopedEnrollments = null;

        switch (scope.Kind)
        {
            case NodeKinds.Study:
                scopedEnrollments = await db.Enrollments.AsNoTracking()
                    .Include(e => e.Periods)
                    .Where(e => e.StudyId == study)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);
                instances = await db.CollectionInstances.AsNoTracking()
                    .Where(c => c.StudyId == study)
                    .ToListWithMembersAsync(db, cancellationToken)
                    .ConfigureAwait(false);
                coveredObservations = await db.Observations.AsNoTracking()
                    .IgnoreAutoIncludes()
                    .Where(o => o.StudyId == study)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);
                break;

            case NodeKinds.StudySite:
                var siteId = StudySiteId.FromGuid(scope.Id);
                scopedEnrollments = await db.Enrollments.AsNoTracking()
                    .Include(e => e.Periods)
                    .Where(e => e.StudyId == study && e.StudySiteId == siteId)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);
                var siteEnrollmentIds = scopedEnrollments.Select(e => e.Id).ToList();
                instances = await db.CollectionInstances.AsNoTracking()
                    .Where(c => c.StudyId == study && c.StudySiteId == siteId)
                    .ToListWithMembersAsync(db, cancellationToken)
                    .ConfigureAwait(false);
                coveredObservations = siteEnrollmentIds.Count == 0
                    ? []
                    : await db.Observations.AsNoTracking()
                        .IgnoreAutoIncludes()
                        .Where(o => o.StudyId == study && siteEnrollmentIds.Contains(o.EnrollmentId))
                        .ToListAsync(cancellationToken)
                        .ConfigureAwait(false);
                break;

            case NodeKinds.Enrollment:
                var enrollmentId = EnrollmentId.FromGuid(scope.Id);
                scopedEnrollments = await db.Enrollments.AsNoTracking()
                    .Include(e => e.Periods)
                    .Where(e => e.StudyId == study && e.Id == enrollmentId)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);
                instances = await db.CollectionInstances.AsNoTracking()
                    .Where(c => c.StudyId == study && c.EnrollmentId == enrollmentId)
                    .ToListWithMembersAsync(db, cancellationToken)
                    .ConfigureAwait(false);
                coveredObservations = await db.Observations.AsNoTracking()
                    .IgnoreAutoIncludes()
                    .Where(o => o.StudyId == study && o.EnrollmentId == enrollmentId)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);
                break;

            case NodeKinds.CollectionInstance:
                var instanceId = CollectionInstanceId.FromGuid(scope.Id);
                instances = await db.CollectionInstances.AsNoTracking()
                    .Where(c => c.StudyId == study && c.Id == instanceId)
                    .ToListWithMembersAsync(db, cancellationToken)
                    .ConfigureAwait(false);
                var memberIds = instances.SelectMany(i => i.Members.Select(m => m.ObservationId)).Distinct().ToList();
                coveredObservations = memberIds.Count == 0
                    ? []
                    : await db.Observations.AsNoTracking()
                        .IgnoreAutoIncludes()
                        .Where(o => o.StudyId == study && memberIds.Contains(o.Id))
                        .ToListAsync(cancellationToken)
                        .ConfigureAwait(false);
                break;

            default:
                instances = [];
                var observationId = ObservationId.FromGuid(scope.Id);
                coveredObservations = await db.Observations.AsNoTracking()
                    .IgnoreAutoIncludes()
                    .Where(o => o.StudyId == study && o.Id == observationId)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);
                break;
        }

        var obsById = coveredObservations.ToDictionary(o => o.Id);
        var missingMemberIds = instances
            .SelectMany(i => i.Members.Select(m => m.ObservationId))
            .Where(id => !obsById.ContainsKey(id))
            .Distinct()
            .ToList();
        if (missingMemberIds.Count > 0)
        {
            var extraObs = await db.Observations.AsNoTracking()
                .IgnoreAutoIncludes()
                .Where(o => missingMemberIds.Contains(o.Id))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            foreach (var extra in extraObs)
            {
                obsById[extra.Id] = extra;
            }
        }

        Dictionary<EnrollmentId, Enrollment> enrollmentsById;
        if (scopedEnrollments is not null)
        {
            enrollmentsById = scopedEnrollments.ToDictionary(e => e.Id);
            var extraEnrollmentIds = instances.Select(i => i.EnrollmentId)
                .Concat(coveredObservations.Select(o => o.EnrollmentId))
                .Where(id => !enrollmentsById.ContainsKey(id))
                .Distinct()
                .ToList();
            if (extraEnrollmentIds.Count > 0)
            {
                var extraEnrollments = await db.Enrollments.AsNoTracking()
                    .Include(e => e.Periods)
                    .Where(e => extraEnrollmentIds.Contains(e.Id))
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);
                foreach (var extra in extraEnrollments)
                {
                    enrollmentsById[extra.Id] = extra;
                }
            }
        }
        else
        {
            var enrollmentIds = instances.Select(i => i.EnrollmentId)
                .Concat(coveredObservations.Select(o => o.EnrollmentId))
                .Distinct()
                .ToList();
            enrollmentsById = enrollmentIds.Count == 0
                ? new Dictionary<EnrollmentId, Enrollment>()
                : await db.Enrollments.AsNoTracking()
                    .Include(e => e.Periods)
                    .Where(e => enrollmentIds.Contains(e.Id))
                    .ToDictionaryAsync(e => e.Id, cancellationToken)
                    .ConfigureAwait(false);
        }

        Dictionary<ProtocolVersionId, ProtocolVersion> versionsById;
        if (scope.Kind == NodeKinds.Study)
        {
            versionsById = await db.ProtocolVersions.AsNoTracking()
                .Where(v => v.StudyId == study)
                .ToDictionaryAsync(v => v.Id, cancellationToken)
                .ConfigureAwait(false);
        }
        else
        {
            var versionIds = instances.Select(i => i.ProtocolVersionId).Distinct().ToList();
            versionsById = versionIds.Count == 0
                ? new Dictionary<ProtocolVersionId, ProtocolVersion>()
                : await db.ProtocolVersions.AsNoTracking()
                    .Where(v => versionIds.Contains(v.Id))
                    .ToDictionaryAsync(v => v.Id, cancellationToken)
                    .ConfigureAwait(false);
        }

        var (openQueries, answeredQueryIds, verifiedRevisions, reviewedRevisions) = coveredObservations.Count == 0
            ? (new List<Assertion>(), new HashSet<AssertionId>(), new HashSet<(ObservationId ObservationId, int Revision)>(), new HashSet<(ObservationId ObservationId, int Revision)>())
            : await ReadScopedReadinessAssertionsAsync(
                db,
                study,
                scope,
                instances,
                coveredObservations,
                obsById,
                cancellationToken).ConfigureAwait(false);

        Dictionary<CollectionInstanceId, IReadOnlyList<Attestation>> formSignaturesByInstance = [];
        if (instances.Count > 0)
        {
            var signableInstanceGuids = instances
                .Where(i => milestone == LockMilestone.FinalDatabaseLock
                    || i.Members.Any(m => obsById.TryGetValue(m.ObservationId, out var obs)
                        && obs.Value is not MissingValue { Reason: NullFlavor.NotAsked }))
                .Select(i => i.Id.Value)
                .ToList();
            if (signableInstanceGuids.Count > 0)
            {
                List<Attestation> formAttestations;
                if (signableInstanceGuids.Count <= 512)
                {
                    formAttestations = await db.Attestations.AsNoTracking()
                        .Where(a => a.TargetKind == NodeKinds.CollectionInstance
                            && signableInstanceGuids.Contains(a.TargetId)
                            && (a.Meaning == AttestationMeaning.Approved || a.Meaning == AttestationMeaning.Responsibility))
                        .ToListAsync(cancellationToken)
                        .ConfigureAwait(false);
                }
                else
                {
                    var signableInstanceGuidSet = signableInstanceGuids.ToHashSet();
                    var candidateAttestations = await db.Attestations.AsNoTracking()
                        .Where(a => a.TargetKind == NodeKinds.CollectionInstance
                            && (a.Meaning == AttestationMeaning.Approved || a.Meaning == AttestationMeaning.Responsibility))
                        .ToListAsync(cancellationToken)
                        .ConfigureAwait(false);
                    formAttestations = [.. candidateAttestations.Where(a => signableInstanceGuidSet.Contains(a.TargetId))];
                }

                formSignaturesByInstance = formAttestations
                    .GroupBy(a => CollectionInstanceId.FromGuid(a.TargetId))
                    .ToDictionary(g => g.Key, g => (IReadOnlyList<Attestation>)g.ToList());
            }
        }

        Dictionary<StudySiteId, StudySite>? studySitesById = null;
        Dictionary<SiteId, Site>? sitesById = null;
        IReadOnlyList<Effectivity>? studyEffectivities = null;
        if (scope.Kind is NodeKinds.Study or NodeKinds.StudySite or NodeKinds.Enrollment
            && enrollmentsById.Values.Any(LockReadinessEvaluator.NeedsScheduleEvaluation))
        {
            var scheduleStudySiteIds = enrollmentsById.Values
                .Where(LockReadinessEvaluator.NeedsScheduleEvaluation)
                .Select(e => e.StudySiteId)
                .Distinct()
                .ToList();
            studySitesById = await db.StudySites.AsNoTracking()
                .Where(s => scheduleStudySiteIds.Contains(s.Id))
                .ToDictionaryAsync(s => s.Id, cancellationToken)
                .ConfigureAwait(false);
            var rawSiteIds = studySitesById.Values.Select(s => s.SiteId).Distinct().ToList();
            sitesById = rawSiteIds.Count == 0
                ? new Dictionary<SiteId, Site>()
                : await db.Sites.AsNoTracking()
                    .Where(s => rawSiteIds.Contains(s.Id))
                    .ToDictionaryAsync(s => s.Id, cancellationToken)
                    .ConfigureAwait(false);
            if (scope.Kind == NodeKinds.Study)
            {
                studyEffectivities = await db.Effectivities.AsNoTracking()
                    .Include(e => e.Periods)
                    .Where(e => e.StudyId == study)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                var scheduleCountries = sitesById.Values
                    .Select(s => s.Country)
                    .Where(c => !string.IsNullOrWhiteSpace(c))
                    .Distinct(StringComparer.Ordinal)
                    .ToList();
                studyEffectivities = await db.Effectivities.AsNoTracking()
                    .Include(e => e.Periods)
                    .Where(e => e.StudyId == study
                        && (e.ScopeLevel == EffectivityLevel.Study
                            || (e.ScopeLevel == EffectivityLevel.Country && e.ScopeCountry != null && scheduleCountries.Contains(e.ScopeCountry))
                            || (e.ScopeLevel == EffectivityLevel.StudySite && e.ScopeStudySiteId != null && scheduleStudySiteIds.Contains(e.ScopeStudySiteId.Value))))
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);
            }

            var extraScheduleVersions = studyEffectivities
                .Select(e => e.ProtocolVersionId)
                .Where(id => !versionsById.ContainsKey(id))
                .Distinct()
                .ToList();
            if (extraScheduleVersions.Count > 0)
            {
                var loadedVersions = await db.ProtocolVersions.AsNoTracking()
                    .Where(v => extraScheduleVersions.Contains(v.Id))
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);
                foreach (var v in loadedVersions)
                {
                    versionsById[v.Id] = v;
                }
            }
        }

        // When evaluating a narrower scope whose observations belong to CollectionInstances not loaded above (e.g. a single observation
        // or a single form referencing cross-form edit checks), load the enrollment's CollectionInstances so blockers and blinding resolve accurately.
        IReadOnlyList<CollectionInstance>? containingInstances = null;
        if (scope.Kind == NodeKinds.Observation && coveredObservations.Count > 0)
        {
            var singleObsId = ObservationId.FromGuid(scope.Id);
            var containing = await db.CollectionInstances.AsNoTracking()
                .Where(c => c.StudyId == study && c.Members.Any(m => m.ObservationId == singleObsId))
                .ToListWithMembersAsync(db, cancellationToken)
                .ConfigureAwait(false);
            if (containing.Count > 0)
            {
                containingInstances = containing;
                var missingVersions = containing.Select(c => c.ProtocolVersionId).Where(id => !versionsById.ContainsKey(id)).Distinct().ToList();
                if (missingVersions.Count > 0)
                {
                    var extraVersions = await db.ProtocolVersions.AsNoTracking()
                        .Where(v => missingVersions.Contains(v.Id))
                        .ToListAsync(cancellationToken)
                        .ConfigureAwait(false);
                    foreach (var v in extraVersions)
                    {
                        versionsById[v.Id] = v;
                    }
                }
            }
        }

        var activeErrorFindings = await KernelValidationStore.LoadActiveErrorFindingsAsync(
                db,
                study,
                scope,
                enrollmentsById.Keys.ToHashSet(),
                (containingInstances ?? instances).Select(i => i.Id).ToHashSet(),
                obsById.Keys.ToHashSet(),
                cancellationToken)
            .ConfigureAwait(false);

        if (scope.Kind == NodeKinds.CollectionInstance && activeErrorFindings.Count > 0 && enrollmentsById.Count > 0)
        {
            var siblingEnrollmentIds = enrollmentsById.Keys.ToList();
            var siblingInstances = await db.CollectionInstances.AsNoTracking()
                .Where(c => c.StudyId == study && siblingEnrollmentIds.Contains(c.EnrollmentId))
                .ToListWithMembersAsync(db, cancellationToken)
                .ConfigureAwait(false);
            if (siblingInstances.Count > instances.Count)
            {
                containingInstances = siblingInstances;
                var extraSiblingObsIds = siblingInstances
                    .SelectMany(c => c.Members.Select(m => m.ObservationId))
                    .Where(id => !obsById.ContainsKey(id))
                    .Distinct()
                    .ToList();
                if (extraSiblingObsIds.Count > 0)
                {
                    var extraSiblingObs = await db.Observations.AsNoTracking()
                        .IgnoreAutoIncludes()
                        .Where(o => extraSiblingObsIds.Contains(o.Id))
                        .ToListAsync(cancellationToken)
                        .ConfigureAwait(false);
                    foreach (var extra in extraSiblingObs)
                    {
                        obsById[extra.Id] = extra;
                    }
                }

                var missingVersions = siblingInstances.Select(c => c.ProtocolVersionId).Where(id => !versionsById.ContainsKey(id)).Distinct().ToList();
                if (missingVersions.Count > 0)
                {
                    var extraVersions = await db.ProtocolVersions.AsNoTracking()
                        .Where(v => missingVersions.Contains(v.Id))
                        .ToListAsync(cancellationToken)
                        .ConfigureAwait(false);
                    foreach (var v in extraVersions)
                    {
                        versionsById[v.Id] = v;
                    }
                }
            }
        }

        var pendingAssertionObservationIds = coveredObservations
            .Where(o => o.Value is not MissingValue { Reason: NullFlavor.NotAsked }
                && (!verifiedRevisions.Contains((o.Id, o.Revision)) || !reviewedRevisions.Contains((o.Id, o.Revision))))
            .Select(o => o.Id);

        var candidateBlindedObservations = openQueries
            .Select(q => ObservationId.FromGuid(q.TargetId))
            .Concat(pendingAssertionObservationIds)
            .Concat(activeErrorFindings
                .Select(f => f.Target.Node is { Kind: NodeKinds.Observation } obsNode ? ObservationId.FromGuid(obsNode.Id) : ObservationId.Empty)
                .Where(id => !id.IsEmpty))
            .Concat(activeErrorFindings.Count > 0
                ? coveredObservations.Select(o => o.Id)
                    .Concat((containingInstances ?? instances).SelectMany(i => i.Members.Select(m => m.ObservationId)))
                : [])
            .Where(obsById.ContainsKey)
            .Select(id => obsById[id])
            .DistinctBy(o => o.Id)
            .ToList();
        var preloadedBlindingInstances = (IReadOnlyCollection<CollectionInstance>?)containingInstances ?? instances;
        var blindedObservations = candidateBlindedObservations.Count == 0
            ? new HashSet<ObservationId>()
            : await ResolveBlindedObservationsAsync(
                db,
                study,
                candidateBlindedObservations,
                cancellationToken,
                preloadedInstances: preloadedBlindingInstances,
                preloadedVersions: versionsById,
                preloadedVersionsCompleteForStudy: scope.Kind == NodeKinds.Study).ConfigureAwait(false);

        return LockReadinessEvaluator.BuildSnapshot(
            study,
            studyCode,
            scope,
            instances,
            obsById,
            enrollmentsById,
            versionsById,
            openQueries,
            answeredQueryIds,
            blindedObservations,
            containingInstances,
            activeErrorFindings,
            verifiedRevisions,
            formSignaturesByInstance,
            evaluatedAt,
            studySitesById,
            sitesById,
            studyEffectivities,
            milestone,
            reviewedRevisions);
    }

    internal static async Task<IReadOnlyList<StudyLockEntry>> HydrateAsync(
        KernelDbContext db,
        StudyId studyId,
        IReadOnlyList<Assertion> applied,
        IReadOnlyDictionary<AssertionId, Assertion> releasesByLock,
        CancellationToken cancellationToken,
        DateTimeOffset? validAt = null,
        DateTimeOffset? knownAt = null)
    {
        if (applied.Count == 0)
        {
            return [];
        }

        var attestationIds = applied
            .Select(a => a.AttestationId)
            .Concat(releasesByLock.Values.Select(r => r.AttestationId))
            .Where(id => id.HasValue)
            .Select(id => id!.Value)
            .Distinct()
            .ToList();

        var attestations = attestationIds.Count == 0
            ? new Dictionary<AttestationId, Attestation>()
            : await db.Attestations.AsNoTracking()
                .Where(a => attestationIds.Contains(a.Id) && (knownAt == null || a.RecordedAt <= knownAt.Value))
                .ToDictionaryAsync(a => a.Id, cancellationToken)
                .ConfigureAwait(false);

        var observationScopeIds = applied
            .Where(a => a.TargetKind == NodeKinds.Observation)
            .Select(a => ObservationId.FromGuid(a.TargetId))
            .Distinct()
            .ToList();

        Dictionary<ObservationId, Observation> observations;
        if (observationScopeIds.Count == 0)
        {
            observations = [];
        }
        else if (knownAt is null)
        {
            observations = await db.Observations.AsNoTracking()
                .IgnoreAutoIncludes()
                .Where(o => observationScopeIds.Contains(o.Id) && (validAt == null || o.ObservedAt <= validAt.Value))
                .ToDictionaryAsync(o => o.Id, cancellationToken)
                .ConfigureAwait(false);
        }
        else
        {
            var rawObservations = await db.Observations.AsNoTracking()
                .Where(o => observationScopeIds.Contains(o.Id) && (validAt == null || o.ObservedAt <= validAt.Value))
                .ToListWithRevisionsAsync(db, cancellationToken)
                .ConfigureAwait(false);
            observations = rawObservations
                .Where(o => o.Revisions.Any(r => r.RecordedAt <= knownAt.Value))
                .ToDictionary(o => o.Id);
        }

        var collectionScopeIds = applied
            .Where(a => a.TargetKind == NodeKinds.CollectionInstance)
            .Select(a => CollectionInstanceId.FromGuid(a.TargetId))
            .Distinct()
            .ToList();

        var collections = collectionScopeIds.Count == 0
            ? new Dictionary<CollectionInstanceId, CollectionInstance>()
            : (await db.CollectionInstances.AsNoTracking()
                .Where(c => collectionScopeIds.Contains(c.Id)
                    && (validAt == null || c.CollectedAt <= validAt.Value)
                    && (knownAt == null || c.OpenedAt <= knownAt.Value))
                .ToListWithMembersAsync(db, cancellationToken)
                .ConfigureAwait(false))
                .ToDictionary(c => c.Id);

        var enrollmentIds = applied
            .Select(a => a.EnrollmentId)
            .Where(id => id.HasValue)
            .Select(id => id!.Value)
            .Concat(applied.Where(a => a.TargetKind == NodeKinds.Enrollment).Select(a => EnrollmentId.FromGuid(a.TargetId)))
            .Concat(observations.Values.Select(o => o.EnrollmentId))
            .Concat(collections.Values.Select(c => c.EnrollmentId))
            .Distinct()
            .ToList();

        Dictionary<EnrollmentId, Enrollment> enrollments;
        if (enrollmentIds.Count == 0)
        {
            enrollments = [];
        }
        else
        {
            var rawEnrollments = await db.Enrollments.AsNoTracking()
                .Include(e => e.Periods)
                .Where(e => enrollmentIds.Contains(e.Id))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            enrollments = rawEnrollments
                .Where(e => validAt is null || knownAt is null || e.StatusAsOf(validAt.Value, knownAt.Value) is not null)
                .ToDictionary(e => e.Id);
        }

        var blindedObservationIds = await ResolveBlindedObservationsAsync(
            db, studyId, observations.Values, cancellationToken, validAt, knownAt).ConfigureAwait(false);

        var attestationMeaningById = new Dictionary<AttestationId, AttestationMeaning>(attestations.Count);
        foreach (var (attId, att) in attestations)
        {
            attestationMeaningById[attId] = att.Meaning;
        }

        return HydrateFromLookups(
            applied,
            releasesByLock,
            attestationMeaningById,
            collections,
            observations,
            enrollments,
            blindedObservationIds,
            skipMissingAsOfTargets: validAt is not null || knownAt is not null);
    }

    internal static IReadOnlyList<StudyLockEntry> HydrateFromLookups(
        IReadOnlyList<Assertion> applied,
        IReadOnlyDictionary<AssertionId, Assertion> releasesByLock,
        IReadOnlyDictionary<AttestationId, AttestationMeaning> attestationMeaningById,
        IReadOnlyDictionary<CollectionInstanceId, CollectionInstance> collections,
        IReadOnlyDictionary<ObservationId, Observation> observations,
        IReadOnlyDictionary<EnrollmentId, Enrollment> enrollments,
        IReadOnlySet<ObservationId> blindedObservationIds,
        bool skipMissingAsOfTargets)
    {
        var result = new List<StudyLockEntry>(applied.Count);
        foreach (var lockAssertion in applied)
        {
            EnrollmentId? enrollmentId = lockAssertion.EnrollmentId;
            StudySiteId? studySiteId = null;
            bool blinded = false;

            switch (lockAssertion.TargetKind)
            {
                case NodeKinds.StudySite:
                    studySiteId = StudySiteId.FromGuid(lockAssertion.TargetId);
                    break;
                case NodeKinds.Enrollment:
                    enrollmentId ??= EnrollmentId.FromGuid(lockAssertion.TargetId);
                    break;
                case NodeKinds.CollectionInstance:
                    var cid = CollectionInstanceId.FromGuid(lockAssertion.TargetId);
                    if (collections.TryGetValue(cid, out var coll))
                    {
                        enrollmentId ??= coll.EnrollmentId;
                        studySiteId = coll.StudySiteId;
                    }
                    else if (skipMissingAsOfTargets)
                    {
                        continue;
                    }

                    break;
                case NodeKinds.Observation:
                    var oid = ObservationId.FromGuid(lockAssertion.TargetId);
                    blinded = blindedObservationIds.Contains(oid);
                    if (observations.TryGetValue(oid, out var obs))
                    {
                        enrollmentId ??= obs.EnrollmentId;
                    }
                    else if (skipMissingAsOfTargets)
                    {
                        continue;
                    }

                    break;
            }

            string? subjectCode = null;
            if (enrollmentId is { } eid)
            {
                if (enrollments.TryGetValue(eid, out var enrollment))
                {
                    studySiteId ??= enrollment.StudySiteId;
                    subjectCode = enrollment.SubjectCode.Value;
                }
                else if (skipMissingAsOfTargets)
                {
                    continue;
                }
            }

            var attestationId = lockAssertion.AttestationId ?? AttestationId.Empty;
            var meaning = attestationMeaningById.TryGetValue(attestationId, out var foundMeaning)
                ? foundMeaning
                : (AttestationMeaning?)null;
            releasesByLock.TryGetValue(lockAssertion.Id, out var release);
            var milestone = lockAssertion.Milestone ?? LockMilestone.InterimCut;
            var certificate = DatabaseLockCertificateJson.Deserialize(lockAssertion.CertificateJson);
            if (certificate is not null && release is not null)
            {
                certificate = certificate with
                {
                    Revoked = true,
                    RevokedAt = release.AssertedAt,
                    RevokedBy = release.AssertedBy,
                };
            }

            result.Add(new StudyLockEntry(
                lockAssertion.Id,
                lockAssertion.StudyId,
                enrollmentId,
                studySiteId,
                subjectCode,
                (LockKind)lockAssertion.Kind,
                lockAssertion.Target,
                blinded,
                attestationId,
                meaning,
                lockAssertion.AssertedAt,
                lockAssertion.AssertedBy,
                lockAssertion.ReasonForChange,
                release is not null,
                release?.Id,
                release?.AttestationId,
                release?.AssertedAt,
                release?.AssertedBy,
                release?.ReasonForChange,
                milestone,
                certificate));
        }

        return result;
    }

    private static async Task<(
        List<Assertion> OpenQueries,
        HashSet<AssertionId> AnsweredQueryIds,
        HashSet<(ObservationId ObservationId, int Revision)> VerifiedRevisions,
        HashSet<(ObservationId ObservationId, int Revision)> ReviewedRevisions)> ReadScopedReadinessAssertionsAsync(
        KernelDbContext db,
        StudyId study,
        NodeRef scope,
        IReadOnlyList<CollectionInstance> instances,
        IReadOnlyList<Observation> coveredObservations,
        IReadOnlyDictionary<ObservationId, Observation> obsById,
        CancellationToken cancellationToken)
    {
        IQueryable<Assertion> baseAssertions = db.Assertions.AsNoTracking()
            .Where(a => a.StudyId == study
                && (a.Kind == AssertionKind.Queried || a.Kind == AssertionKind.Verified || a.Kind == AssertionKind.Reviewed)
                && a.RetractsId == null
                && a.TargetKind == NodeKinds.Observation);
        IQueryable<EnrollmentId?>? siteEnrollmentSubquery = null;
        EnrollmentId? scopedEnrollmentId = null;

        switch (scope.Kind)
        {
            case NodeKinds.Study:
                break;

            case NodeKinds.StudySite:
                var siteId = StudySiteId.FromGuid(scope.Id);
                siteEnrollmentSubquery = db.Enrollments.AsNoTracking()
                    .Where(e => e.StudyId == study && e.StudySiteId == siteId)
                    .Select(e => (EnrollmentId?)e.Id);
                baseAssertions = baseAssertions.Where(a => siteEnrollmentSubquery.Contains(a.EnrollmentId));
                break;

            case NodeKinds.Enrollment:
                scopedEnrollmentId = EnrollmentId.FromGuid(scope.Id);
                baseAssertions = baseAssertions.Where(a => a.EnrollmentId == scopedEnrollmentId);
                break;

            case NodeKinds.CollectionInstance:
                var memberGuids = coveredObservations.Select(o => o.Id.Value).Distinct().ToList();
                var instanceEnrollmentIds = instances.Select(i => (EnrollmentId?)i.EnrollmentId).Distinct().ToList();
                baseAssertions = instanceEnrollmentIds.Count == 1
                    ? baseAssertions.Where(a => a.EnrollmentId == instanceEnrollmentIds[0] && memberGuids.Contains(a.TargetId))
                    : baseAssertions.Where(a => memberGuids.Contains(a.TargetId));
                break;

            default:
                var singleObsGuid = scope.Id;
                baseAssertions = baseAssertions.Where(a => a.TargetId == singleObsGuid);
                break;
        }

        var coveredObservationIds = coveredObservations.Select(o => o.Id).ToHashSet();
        var candidateAssertions = await baseAssertions.ToListAsync(cancellationToken).ConfigureAwait(false);
        candidateAssertions = [.. candidateAssertions.Where(a =>
            coveredObservationIds.Contains(ObservationId.FromGuid(a.TargetId))
            && obsById.ContainsKey(ObservationId.FromGuid(a.TargetId)))];
        if (candidateAssertions.Count == 0)
        {
            return ([], [], [], []);
        }

        HashSet<AssertionId> retractedSet = await LoadScopedRetractedIdsAsync(
            db,
            study,
            siteEnrollmentSubquery,
            scopedEnrollmentId,
            candidateAssertions.Select(a => a.Id).ToList(),
            cancellationToken).ConfigureAwait(false);

        var openQueries = candidateAssertions
            .Where(a => a.Kind == AssertionKind.Queried && !retractedSet.Contains(a.Id))
            .ToList();
        var verifiedRevisions = candidateAssertions
            .Where(a => a.Kind == AssertionKind.Verified && !retractedSet.Contains(a.Id) && a.TargetRevision is not null)
            .Select(a => (ObservationId.FromGuid(a.TargetId), a.TargetRevision!.Value))
            .ToHashSet();
        var reviewedRevisions = candidateAssertions
            .Where(a => a.Kind == AssertionKind.Reviewed && !retractedSet.Contains(a.Id) && a.TargetRevision is not null)
            .Select(a => (ObservationId.FromGuid(a.TargetId), a.TargetRevision!.Value))
            .ToHashSet();

        HashSet<AssertionId> answeredQueryIds = [];
        if (openQueries.Count > 0)
        {
            List<Assertion> candidateAnswers;
            if (openQueries.Count <= 256)
            {
                var openGuids = openQueries.Select(q => q.Id.Value).ToList();
                candidateAnswers = await db.Assertions.AsNoTracking()
                    .Where(a => a.StudyId == study
                        && a.Kind == AssertionKind.QueryAnswered
                        && a.RetractsId == null
                        && a.TargetKind == NodeKinds.Assertion
                        && openGuids.Contains(a.TargetId))
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                var openGuidSet = openQueries.Select(q => q.Id.Value).ToHashSet();
                IQueryable<Assertion> answerQuery = db.Assertions.AsNoTracking()
                    .Where(a => a.StudyId == study
                        && a.Kind == AssertionKind.QueryAnswered
                        && a.RetractsId == null
                        && a.TargetKind == NodeKinds.Assertion);
                if (siteEnrollmentSubquery is not null)
                {
                    answerQuery = answerQuery.Where(a => siteEnrollmentSubquery.Contains(a.EnrollmentId));
                }
                else if (scopedEnrollmentId is { } eid)
                {
                    answerQuery = answerQuery.Where(a => a.EnrollmentId == eid);
                }

                var rawAnswers = await answerQuery.ToListAsync(cancellationToken).ConfigureAwait(false);
                candidateAnswers = [.. rawAnswers.Where(a => openGuidSet.Contains(a.TargetId))];
            }

            if (candidateAnswers.Count > 0)
            {
                var retractedAnswerSet = await LoadScopedRetractedIdsAsync(
                    db,
                    study,
                    siteEnrollmentSubquery,
                    scopedEnrollmentId,
                    candidateAnswers.Select(a => a.Id).ToList(),
                    cancellationToken).ConfigureAwait(false);
                answeredQueryIds = candidateAnswers
                    .Where(a => !retractedAnswerSet.Contains(a.Id))
                    .Select(a => AssertionId.FromGuid(a.TargetId))
                    .ToHashSet();
            }
        }

        return (openQueries, answeredQueryIds, verifiedRevisions, reviewedRevisions);
    }

    private static async Task<HashSet<AssertionId>> LoadScopedRetractedIdsAsync(
        KernelDbContext db,
        StudyId study,
        IQueryable<EnrollmentId?>? siteEnrollmentSubquery,
        EnrollmentId? scopedEnrollmentId,
        List<AssertionId> candidateIds,
        CancellationToken cancellationToken)
    {
        if (candidateIds.Count == 0)
        {
            return [];
        }

        if (candidateIds.Count <= 256)
        {
            var retracted = await db.Assertions.AsNoTracking()
                .Where(a => a.RetractsId != null && candidateIds.Contains(a.RetractsId.Value))
                .Select(a => a.RetractsId!.Value)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            return retracted.ToHashSet();
        }

        var candidateIdSet = candidateIds.ToHashSet();
        IQueryable<Assertion> retractionQuery = db.Assertions.AsNoTracking()
            .Where(a => a.StudyId == study && a.RetractsId != null);
        if (siteEnrollmentSubquery is not null)
        {
            retractionQuery = retractionQuery.Where(a => siteEnrollmentSubquery.Contains(a.EnrollmentId));
        }
        else if (scopedEnrollmentId is { } eid)
        {
            retractionQuery = retractionQuery.Where(a => a.EnrollmentId == eid);
        }

        var rawRetractions = await retractionQuery
            .Select(a => a.RetractsId!.Value)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return rawRetractions.Where(candidateIdSet.Contains).ToHashSet();
    }

    internal static async Task<HashSet<ObservationId>> ResolveBlindedObservationsAsync(
        KernelDbContext db,
        StudyId studyId,
        IEnumerable<Observation> observations,
        CancellationToken cancellationToken,
        DateTimeOffset? validAt = null,
        DateTimeOffset? knownAt = null,
        IReadOnlyCollection<CollectionInstance>? preloadedInstances = null,
        IReadOnlyDictionary<ProtocolVersionId, ProtocolVersion>? preloadedVersions = null,
        bool preloadedVersionsCompleteForStudy = false)
    {
        var obsList = observations.ToList();
        if (obsList.Count == 0)
        {
            return [];
        }

        var obsIds = obsList.Select(o => o.Id).ToList();
        var obsIdSet = obsIds.ToHashSet();
        IReadOnlyCollection<CollectionInstance> instances;
        if (preloadedInstances is not null && validAt is null && knownAt is null)
        {
            instances = preloadedInstances;
        }
        else
        {
            instances = await db.CollectionInstances.AsNoTracking()
                .Where(c => c.StudyId == studyId
                    && (validAt == null || c.CollectedAt <= validAt.Value)
                    && (knownAt == null || c.OpenedAt <= knownAt.Value)
                    && c.Members.Any(m => obsIds.Contains(m.ObservationId)))
                .ToListWithMembersAsync(db, cancellationToken)
                .ConfigureAwait(false);
        }

        var itemByObs = new Dictionary<ObservationId, (string SpecId, string ItemId)>();
        foreach (var instance in instances)
        {
            foreach (var member in instance.Members.Where(m => knownAt is null || m.JoinedAt <= knownAt.Value))
            {
                itemByObs[member.ObservationId] = (instance.CollectionSpecId, member.ItemId);
            }
        }

        IReadOnlyList<ProtocolDesign> designs;
        if (validAt is { } vAt && knownAt is { } kAt)
        {
            var referencedVersionIds = instances
                .Where(c => c.Members.Any(m => m.JoinedAt <= kAt && obsIdSet.Contains(m.ObservationId)))
                .Select(c => c.ProtocolVersionId)
                .ToHashSet();
            var protocols = await KernelExportReader.ReadProtocolsAsync(db, studyId, vAt, kAt, referencedVersionIds, cancellationToken)
                .ConfigureAwait(false);
            designs = protocols.Where(p => p.Design is not null).Select(p => p.Design!).ToList();
        }
        else if (preloadedVersionsCompleteForStudy || (preloadedVersions is { Count: > 0 } && obsList.All(o => itemByObs.ContainsKey(o.Id))))
        {
            designs = (preloadedVersions?.Values ?? [])
                .Select(v => ProtocolDesignDocument.Read(v.Content).Design)
                .Where(d => d is not null)
                .Select(d => d!)
                .ToList();
        }
        else
        {
            var alreadyLoadedIds = preloadedVersions?.Keys.ToList() ?? [];
            var extraVersions = alreadyLoadedIds.Count == 0
                ? await db.ProtocolVersions.AsNoTracking()
                    .Where(v => v.StudyId == studyId)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false)
                : await db.ProtocolVersions.AsNoTracking()
                    .Where(v => v.StudyId == studyId && !alreadyLoadedIds.Contains(v.Id))
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);
            var combinedVersions = preloadedVersions is { Count: > 0 }
                ? preloadedVersions.Values.Concat(extraVersions)
                : extraVersions;

            designs = combinedVersions
                .Select(v => ProtocolDesignDocument.Read(v.Content).Design)
                .Where(d => d is not null)
                .Select(d => d!)
                .ToList();
        }

        var conceptIds = obsList.Select(o => o.ConceptId).Distinct().ToList();
        var concepts = conceptIds.Count == 0
            ? new Dictionary<ConceptId, Concept>()
            : await db.Concepts.AsNoTracking()
                .Where(c => conceptIds.Contains(c.Id))
                .ToDictionaryAsync(c => c.Id, cancellationToken)
                .ConfigureAwait(false);

        var blindingLookup = BlindedObservationClassifier.CreateLookup(concepts, designs);
        var blinded = new HashSet<ObservationId>();
        foreach (var obs in obsList)
        {
            ObservationValue valueAtCut = obs.Value;
            if (knownAt is { } kCut && obs.Revisions.Count > 0)
            {
                var latestAtCut = obs.Revisions
                    .Where(r => r.RecordedAt <= kCut)
                    .OrderBy(r => r.Number)
                    .LastOrDefault();
                if (latestAtCut is null)
                {
                    continue;
                }

                valueAtCut = latestAtCut.Value;
            }

            itemByObs.TryGetValue(obs.Id, out var membership);
            if (blindingLookup.IsBlindedTreatment(
                    obs.ConceptId,
                    valueAtCut,
                    membership.SpecId,
                    membership.ItemId))
            {
                blinded.Add(obs.Id);
            }
        }

        return blinded;
    }
}

/// <summary>
/// Classifies whether an observation records blinded treatment allocation, investigational intervention, or masked
/// drug dispensation according to protocol design elements and concept metadata (K-AUTH-4).
/// </summary>
internal static class BlindedObservationClassifier
{
    public static bool IsBlindedTreatment(
        ConceptId conceptId,
        ObservationValue valueAtCut,
        Concept? concept,
        string? collectionSpecId,
        string? itemId,
        IReadOnlyList<ProtocolDesign> designs) =>
        BlindedTreatmentClassifier.Instance.IsBlindedObservation(
            conceptId,
            valueAtCut,
            ToMetadata(concept),
            collectionSpecId,
            itemId,
            designs);

    public static BlindedConceptMetadata? ToMetadata(Concept? concept) =>
        concept is null
            ? null
            : new BlindedConceptMetadata(concept.ExternalCode, concept.PreferredLabel, concept.Definition);

    public static BlindedObservationLookup CreateLookup(
        IReadOnlyDictionary<ConceptId, Concept> conceptsById,
        IReadOnlyList<ProtocolDesign> designs,
        IBlindedTreatmentClassifier? classifier = null) =>
        new(conceptsById, designs, classifier);
}

internal sealed class BlindedObservationLookup(
    IReadOnlyDictionary<ConceptId, Concept> conceptsById,
    IReadOnlyList<ProtocolDesign> designs,
    IBlindedTreatmentClassifier? classifier = null)
{
    private readonly IBlindedTreatmentClassifier _classifier = classifier ?? BlindedTreatmentClassifier.Instance;
    private readonly Dictionary<BlindingKey, bool> _cache = new(BlindingKeyComparer.Instance);
    private readonly Dictionary<ConceptId, BlindedConceptMetadata?> _metadataByConcept = [];

    public bool IsBlindedTreatment(
        ConceptId conceptId,
        ObservationValue valueAtCut,
        string? collectionSpecId,
        string? itemId)
    {
        // Check per-observation NullFlavor.Masked before consulting or populating the memo cache so a masked
        // value never marks unmasked siblings on the same (ConceptId, CollectionSpecId, ItemId) as blinded.
        if (valueAtCut is MissingValue { Reason: NullFlavor.Masked })
        {
            return true;
        }

        var key = new BlindingKey(conceptId, collectionSpecId, itemId);
        if (_cache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        if (!_metadataByConcept.TryGetValue(conceptId, out var metadata))
        {
            conceptsById.TryGetValue(conceptId, out var concept);
            metadata = BlindedObservationClassifier.ToMetadata(concept);
            _metadataByConcept[conceptId] = metadata;
        }

        var isBlinded = _classifier.IsBlindedObservation(
            conceptId,
            value: null,
            metadata,
            collectionSpecId,
            itemId,
            designs);
        _cache[key] = isBlinded;
        return isBlinded;
    }

    private readonly record struct BlindingKey(ConceptId ConceptId, string? CollectionSpecId, string? ItemId);

    private sealed class BlindingKeyComparer : IEqualityComparer<BlindingKey>
    {
        public static readonly BlindingKeyComparer Instance = new();

        public bool Equals(BlindingKey x, BlindingKey y) =>
            x.ConceptId == y.ConceptId
            && string.Equals(x.CollectionSpecId, y.CollectionSpecId, StringComparison.Ordinal)
            && string.Equals(x.ItemId, y.ItemId, StringComparison.Ordinal);

        public int GetHashCode(BlindingKey obj)
        {
            var hash = new HashCode();
            hash.Add(obj.ConceptId);
            hash.Add(obj.CollectionSpecId, StringComparer.Ordinal);
            hash.Add(obj.ItemId, StringComparer.Ordinal);
            return hash.ToHashCode();
        }
    }
}
