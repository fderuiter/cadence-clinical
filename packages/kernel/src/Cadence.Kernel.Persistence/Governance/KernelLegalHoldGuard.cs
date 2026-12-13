using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Identity;
using Cadence.Kernel.Governance;
using Cadence.Kernel.Persistence.Tenancy;
using Cadence.Kernel.Time;

using Microsoft.EntityFrameworkCore;

using Npgsql;

namespace Cadence.Kernel.Persistence.Governance;

/// <summary>
/// Unified, fail-closed legal-hold guard and registry operating strictly inside the <c>kernel</c> schema with zero
/// cross-schema SQL joins (<c>PLAT-FEAT-703</c> Req 8). Composes <c>kernel.studies.legal_hold_active</c>
/// (<c>CORE-FEAT-706</c>) directly for studies, via <c>kernel.enrollments</c> for participants, and via
/// <see cref="IIdentityVaultStore"/> + <c>kernel.enrollments</c> for people, alongside active insert-only
/// <c>kernel.legal_holds</c> rows.
/// </summary>
internal sealed class KernelLegalHoldGuard(
    KernelTenantDbContextFactory contextFactory,
    IIdentityVaultStore? identityVaultStore = null) : ILegalHoldGuard, ILegalHoldRegistry
{
    public async Task<LegalHoldEvaluation> EvaluateAsync(
        LegalHoldCheckRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request is null || request.TenantId.IsEmpty || string.IsNullOrWhiteSpace(request.ScopeKey))
        {
            return LegalHoldEvaluation.BlockedUnconfirmed(
                "Legal-hold evaluation requires a valid tenant and scope key.");
        }

        try
        {
            await using KernelDbContext db = contextFactory.Create(request.TenantId);

            (HashSet<StudyId> targetStudyIds, HashSet<string> subjectKeys, string? unconfirmedReason) =
                await ResolveSubjectAndStudyScopesAsync(db, request, cancellationToken).ConfigureAwait(false);
            if (unconfirmedReason is not null)
            {
                return LegalHoldEvaluation.BlockedUnconfirmed(unconfirmedReason);
            }

            List<StudyId> heldStudyIds = [];
            if (targetStudyIds.Count > 0)
            {
                heldStudyIds = await db.Studies.AsNoTracking()
                    .Where(s => s.TenantId == request.TenantId && targetStudyIds.Contains(s.Id) && s.LegalHoldActive)
                    .Select(s => s.Id)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);
            }

            IReadOnlyList<LegalHoldRecord> activeHolds = await ReadActiveHoldsAsync(db, request.TenantId, cancellationToken)
                .ConfigureAwait(false);

            List<Guid> matchingHoldIds = MatchActiveHolds(activeHolds, request, targetStudyIds, subjectKeys);

            if (heldStudyIds.Count > 0 || matchingHoldIds.Count > 0)
            {
                string detail = FormatHoldDetail(heldStudyIds.Count, matchingHoldIds.Count);
                return LegalHoldEvaluation.BlockedActive(detail, matchingHoldIds, heldStudyIds);
            }

            return LegalHoldEvaluation.Clear();
        }
        catch (DbException ex)
        {
            return LegalHoldEvaluation.BlockedUnconfirmed($"Failed to confirm legal-hold state against database: {ex.Message}");
        }
        catch (InvalidOperationException ex)
        {
            return LegalHoldEvaluation.BlockedUnconfirmed($"Failed to confirm legal-hold state: {ex.Message}");
        }
    }

    private static string FormatHoldDetail(int heldStudyCount, int matchingHoldCount)
    {
        if (heldStudyCount > 0 && matchingHoldCount > 0)
        {
            return $"Blocked by {heldStudyCount} study legal hold(s) and {matchingHoldCount} active legal hold record(s).";
        }

        if (heldStudyCount > 0)
        {
            return $"Blocked by active study legal hold on {heldStudyCount} study/studies (kernel.studies.legal_hold_active).";
        }

        return $"Blocked by {matchingHoldCount} active legal hold record(s) in kernel.legal_holds.";
    }

    public async Task<DispositionDecisionRecord> RecordDispositionDecisionAsync(
        DispositionDecisionRecord record,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);

        var decisionId = record.DecisionId == Guid.Empty ? Guid.CreateVersion7() : record.DecisionId;
        var decidedAt = KernelTimestamps.ToStoredPrecision(record.DecidedAtUtc);
        string scopeText = record.Scope.ToString();
        string scopeKey = record.ScopeKey.Trim();
        string recordClass = record.RecordClass.Trim();
        string operation = record.Operation.Trim();
        string decisionText = record.Decision.ToString();
        string reason = record.Reason.Trim();
        string actorId = record.ActorId.Trim();
        string? summaryJson = record.HoldSummaryJson;

        await using KernelDbContext db = contextFactory.Create(record.TenantId);
        try
        {
            await db.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO kernel.disposition_decisions (
                    decision_id, tenant_id, scope, scope_key, record_class, operation,
                    decision, reason, actor_id, decided_at_utc, hold_summary_json)
                VALUES (
                    {decisionId}, {record.TenantId.Value}, {scopeText}, {scopeKey}, {recordClass}, {operation},
                    {decisionText}, {reason}, {actorId}, {decidedAt}, CAST({summaryJson} AS jsonb))
                """,
                cancellationToken).ConfigureAwait(false);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            throw new DispositionDecisionAlreadyRecordedException(decisionId, ex);
        }

        return record with { DecisionId = decisionId, DecidedAtUtc = decidedAt };
    }

    public async Task<IReadOnlyList<LegalHoldRecord>> ListActiveAsync(
        TenantId tenant,
        CancellationToken cancellationToken = default)
    {
        await using KernelDbContext db = contextFactory.Create(tenant);
        return await ReadActiveHoldsAsync(db, tenant, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<LegalHoldRecord>> ListHistoryAsync(
        TenantId tenant,
        LegalHoldScope? scope = null,
        string? scopeKey = null,
        CancellationToken cancellationToken = default)
    {
        await using KernelDbContext db = contextFactory.Create(tenant);
        IQueryable<LegalHoldEventRecord> query = db.LegalHolds.AsNoTracking()
            .Where(h => h.TenantId == tenant);

        if (scope is { } filterScope)
        {
            string scopeText = filterScope.ToString();
            query = query.Where(h => h.Scope == scopeText);
        }

        if (!string.IsNullOrWhiteSpace(scopeKey))
        {
            string trimmed = scopeKey.Trim();
            query = query.Where(h => h.ScopeKey == trimmed);
        }

        List<LegalHoldEventRecord> rows = await query
            .OrderBy(h => h.RecordedAtUtc)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return MaterializeHoldHistory(rows);
    }

    public async Task<IReadOnlyList<DispositionDecisionRecord>> ListDispositionDecisionsAsync(
        TenantId tenant,
        CancellationToken cancellationToken = default)
    {
        await using KernelDbContext db = contextFactory.Create(tenant);
        List<DispositionDecisionEntityRecord> rows = await db.DispositionDecisions.AsNoTracking()
            .Where(d => d.TenantId == tenant)
            .OrderByDescending(d => d.DecidedAtUtc)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return
        [
            .. rows.Select(d => new DispositionDecisionRecord(
                d.DecisionId,
                d.TenantId,
                Enum.Parse<LegalHoldScope>(d.Scope, ignoreCase: true),
                d.ScopeKey,
                d.RecordClass,
                d.Operation,
                Enum.Parse<LegalHoldDecision>(d.Decision, ignoreCase: true),
                d.Reason,
                d.ActorId,
                d.DecidedAtUtc,
                d.HoldSummaryJson)),
        ];
    }

    public async Task<LegalHoldRecord> RecordPlacedAsync(
        LegalHoldRecord record,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);

        var placedAt = KernelTimestamps.ToStoredPrecision(record.PlacedAtUtc);
        var eventId = Guid.CreateVersion7();
        string scopeText = record.Scope.ToString();
        string scopeKey = record.ScopeKey.Trim();
        string statusText = LegalHoldStatus.Active.ToString();
        string reason = record.Reason.Trim();
        string actorId = record.PlacedBy.Trim();

        await using KernelDbContext db = contextFactory.Create(record.TenantId);
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO kernel.legal_holds (
                event_id, hold_id, tenant_id, scope, scope_key, status, reason, actor_id, recorded_at_utc)
            VALUES (
                {eventId}, {record.HoldId}, {record.TenantId.Value}, {scopeText}, {scopeKey},
                {statusText}, {reason}, {actorId}, {placedAt})
            """,
            cancellationToken).ConfigureAwait(false);

        return record with { PlacedAtUtc = placedAt, Status = LegalHoldStatus.Active };
    }

    public async Task<LegalHoldRecord?> RecordReleasedAsync(
        TenantId tenant,
        Guid holdId,
        string releasedBy,
        DateTimeOffset releasedAtUtc,
        string releaseReason,
        CancellationToken cancellationToken = default)
    {
        await using KernelDbContext db = contextFactory.Create(tenant);
        List<LegalHoldEventRecord> events = await db.LegalHolds.AsNoTracking()
            .Where(h => h.TenantId == tenant && h.HoldId == holdId)
            .OrderBy(h => h.RecordedAtUtc)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        LegalHoldEventRecord? placed = events.FirstOrDefault(e => string.Equals(e.Status, LegalHoldStatus.Active.ToString(), StringComparison.Ordinal));
        if (placed is null)
        {
            return null;
        }

        if (events.Any(e => string.Equals(e.Status, LegalHoldStatus.Released.ToString(), StringComparison.Ordinal)))
        {
            return MaterializeHoldHistory(events).Single();
        }

        var storedReleasedAt = KernelTimestamps.ToStoredPrecision(releasedAtUtc);
        var releaseEventId = Guid.CreateVersion7();
        string releasedStatus = LegalHoldStatus.Released.ToString();
        string trimmedReason = releaseReason.Trim();
        string trimmedActor = releasedBy.Trim();

        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO kernel.legal_holds (
                event_id, hold_id, tenant_id, scope, scope_key, status, reason, actor_id, recorded_at_utc)
            VALUES (
                {releaseEventId}, {placed.HoldId}, {tenant.Value}, {placed.Scope}, {placed.ScopeKey},
                {releasedStatus}, {trimmedReason}, {trimmedActor}, {storedReleasedAt})
            """,
            cancellationToken).ConfigureAwait(false);

        return new LegalHoldRecord(
            placed.HoldId,
            tenant,
            Enum.Parse<LegalHoldScope>(placed.Scope, ignoreCase: true),
            placed.ScopeKey,
            LegalHoldStatus.Released,
            placed.Reason,
            placed.ActorId,
            placed.RecordedAtUtc,
            releasedBy.Trim(),
            storedReleasedAt,
            releaseReason.Trim());
    }

    public async Task<bool> HasOtherActiveStudyHoldAsync(
        TenantId tenant,
        StudyId studyId,
        Guid excludingHoldId,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<LegalHoldRecord> active = await ListActiveAsync(tenant, cancellationToken).ConfigureAwait(false);
        string studyGuid = studyId.Value.ToString("D");
        string studyNodeRef = $"study:{studyGuid}";
        return active.Any(h =>
            h.HoldId != excludingHoldId
            && h.Scope == LegalHoldScope.Study
            && (string.Equals(h.ScopeKey, studyGuid, StringComparison.OrdinalIgnoreCase)
                || string.Equals(h.ScopeKey, studyNodeRef, StringComparison.OrdinalIgnoreCase)));
    }

    private async Task<(HashSet<StudyId> StudyIds, HashSet<string> SubjectKeys, string? UnconfirmedReason)>
        ResolveSubjectAndStudyScopesAsync(
            KernelDbContext db,
            LegalHoldCheckRequest request,
            CancellationToken cancellationToken)
    {
        var studyIds = new HashSet<StudyId>();
        var subjectKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { request.ScopeKey.Trim() };
        var participantIds = new HashSet<ParticipantId>();
        var personIds = new HashSet<PersonId>();

        if (request.StudyId is { IsEmpty: false } explicitStudyId)
        {
            studyIds.Add(explicitStudyId);
        }
        else if (request.Scope == LegalHoldScope.Study)
        {
            if (TryParseStudyId(request.ScopeKey, out StudyId parsedStudy))
            {
                studyIds.Add(parsedStudy);
            }
            else
            {
                return (studyIds, subjectKeys, $"Cannot resolve study scope key '{request.ScopeKey}'.");
            }
        }

        if (request.ParticipantId is { IsEmpty: false } explicitParticipant)
        {
            participantIds.Add(explicitParticipant);
            subjectKeys.Add(explicitParticipant.Value.ToString("D"));
            subjectKeys.Add($"participant:{explicitParticipant.Value:D}");

            if (identityVaultStore is null)
            {
                return (studyIds, subjectKeys, "Identity vault store is unavailable; cannot confirm linked person or cross-enrollment study holds for participant.");
            }

            PersonId? linkedPerson = await identityVaultStore
                .LinkedPersonAsync(request.TenantId, explicitParticipant, cancellationToken)
                .ConfigureAwait(false);
            if (linkedPerson is { IsEmpty: false } resolvedPerson)
            {
                personIds.Add(resolvedPerson);
            }
        }

        if (request.PersonId is { IsEmpty: false } explicitPerson)
        {
            if (identityVaultStore is null)
            {
                return (studyIds, subjectKeys, "Identity vault store is unavailable; cannot confirm linked participant study holds for person erasure.");
            }

            personIds.Add(explicitPerson);
        }

        foreach (PersonId person in personIds)
        {
            subjectKeys.Add(person.Value.ToString("D"));
            subjectKeys.Add($"person:{person.Value:D}");

            IReadOnlyList<ParticipantId> linked = await identityVaultStore!
                .LinkedParticipantsAsync(request.TenantId, person, cancellationToken)
                .ConfigureAwait(false);
            foreach (ParticipantId pid in linked)
            {
                participantIds.Add(pid);
                subjectKeys.Add(pid.Value.ToString("D"));
                subjectKeys.Add($"participant:{pid.Value:D}");
            }
        }

        if (participantIds.Count > 0)
        {
            List<StudyId> enrolledStudies = await db.Enrollments.AsNoTracking()
                .Where(e => e.TenantId == request.TenantId && participantIds.Contains(e.ParticipantId))
                .Select(e => e.StudyId)
                .Distinct()
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            foreach (StudyId sid in enrolledStudies)
            {
                studyIds.Add(sid);
            }
        }

        return (studyIds, subjectKeys, null);
    }

    private static async Task<IReadOnlyList<LegalHoldRecord>> ReadActiveHoldsAsync(
        KernelDbContext db,
        TenantId tenant,
        CancellationToken cancellationToken)
    {
        List<LegalHoldEventRecord> rows = await db.LegalHolds.AsNoTracking()
            .Where(h => h.TenantId == tenant)
            .OrderBy(h => h.RecordedAtUtc)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return MaterializeHoldHistory(rows)
            .Where(h => h.Status == LegalHoldStatus.Active)
            .ToList();
    }

    private static List<LegalHoldRecord> MaterializeHoldHistory(IReadOnlyList<LegalHoldEventRecord> rows)
    {
        var result = new List<LegalHoldRecord>();
        foreach (IGrouping<Guid, LegalHoldEventRecord> group in rows.GroupBy(r => r.HoldId))
        {
            LegalHoldEventRecord? placed = group.FirstOrDefault(e => string.Equals(e.Status, LegalHoldStatus.Active.ToString(), StringComparison.Ordinal));
            if (placed is null)
            {
                continue;
            }

            LegalHoldEventRecord? released = group.LastOrDefault(e => string.Equals(e.Status, LegalHoldStatus.Released.ToString(), StringComparison.Ordinal));
            result.Add(new LegalHoldRecord(
                placed.HoldId,
                placed.TenantId,
                Enum.Parse<LegalHoldScope>(placed.Scope, ignoreCase: true),
                placed.ScopeKey,
                released is null ? LegalHoldStatus.Active : LegalHoldStatus.Released,
                placed.Reason,
                placed.ActorId,
                placed.RecordedAtUtc,
                released?.ActorId,
                released?.RecordedAtUtc,
                released?.Reason));
        }

        return result;
    }

    private static List<Guid> MatchActiveHolds(
        IReadOnlyList<LegalHoldRecord> activeHolds,
        LegalHoldCheckRequest request,
        HashSet<StudyId> targetStudyIds,
        HashSet<string> subjectKeys)
    {
        var matches = new List<Guid>();
        foreach (LegalHoldRecord hold in activeHolds)
        {
            bool matched = hold.Scope switch
            {
                LegalHoldScope.Tenant => true,
                LegalHoldScope.Study => TryParseStudyId(hold.ScopeKey, out StudyId heldStudy) && targetStudyIds.Contains(heldStudy),
                LegalHoldScope.Subject => subjectKeys.Contains(hold.ScopeKey),
                LegalHoldScope.RecordClass =>
                    (!string.IsNullOrWhiteSpace(request.RecordClass)
                        && string.Equals(hold.ScopeKey, request.RecordClass, StringComparison.OrdinalIgnoreCase))
                    || (request.Scope == LegalHoldScope.RecordClass
                        && string.Equals(hold.ScopeKey, request.ScopeKey, StringComparison.OrdinalIgnoreCase)),
                _ => false,
            };

            if (matched)
            {
                matches.Add(hold.HoldId);
            }
        }

        return matches;
    }

    internal static bool TryParseStudyId(string scopeKey, out StudyId studyId)
    {
        string trimmed = (scopeKey ?? string.Empty).Trim();
        if (trimmed.StartsWith("study:", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed["study:".Length..];
        }

        if (Guid.TryParse(trimmed, out Guid guid) && guid != Guid.Empty)
        {
            studyId = StudyId.FromGuid(guid);
            return true;
        }

        studyId = default;
        return false;
    }
}
