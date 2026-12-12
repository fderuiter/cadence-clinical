using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain;
using Cadence.Kernel;
using Cadence.Kernel.Governance;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Cadence.Database;

/// <summary>
/// Enforces the <c>PLAT-FEAT-703</c> Req 8 no-physical-deletion invariant on regulated <see cref="IGxPAuditable"/>
/// entities inside <see cref="GxPAuditInterceptor"/>:
/// <list type="bullet">
/// <item>Regulated <see cref="IGxPAuditable"/> entities cannot be physically deleted (soft-retirement preserves
/// read-only access to full revision and audit history).</item>
/// <item>Entities explicitly annotated with <see cref="EligibleNonRegulatedCopyAttribute"/> may be physically deleted
/// only when <see cref="ILegalHoldGuard"/> positively confirms <see cref="LegalHoldDecision.Clear"/> and a
/// <see cref="DispositionDecisionRecord"/> is retained.</item>
/// </list>
/// </summary>
internal static class GxPDeletionDispositionGuard
{
    public static async Task<IReadOnlyList<DispositionDecisionRecord>> EnforceAsync(
        IReadOnlyList<EntityEntry<IGxPAuditable>> auditableEntries,
        Guid targetTenantId,
        string currentUser,
        DateTimeOffset nowUtc,
        ILegalHoldGuard? legalHoldGuard,
        Func<EntityEntry<IGxPAuditable>, string> entityIdBuilder,
        CancellationToken cancellationToken)
    {
        List<DispositionDecisionRecord> pendingClearDecisions = [];

        foreach (EntityEntry<IGxPAuditable> entry in auditableEntries)
        {
            if (entry.State != EntityState.Deleted)
            {
                continue;
            }

            Type entityType = entry.Metadata.ClrType;
            EligibleNonRegulatedCopyAttribute? eligibleCopy = entityType.GetCustomAttribute<EligibleNonRegulatedCopyAttribute>(inherit: false);
            if (eligibleCopy is null)
            {
                throw new InvalidOperationException(
                    $"Physical deletion of regulated IGxPAuditable entity '{entityType.Name}' is prohibited " +
                    "(PLAT-FEAT-703 Req 8). Soft-retire the record instead to preserve read-only revision and audit history.");
            }

            string entityId = entityIdBuilder(entry);
            Guid effectiveTenantId = ResolveEffectiveTenantId(entry, targetTenantId);
            if (legalHoldGuard is null || effectiveTenantId == Guid.Empty)
            {
                throw new InvalidOperationException(
                    $"Physical deletion of eligible copy '{entityType.Name}' ({entityId}) is blocked fail-closed " +
                    "because legal-hold state cannot be confirmed without a configured ILegalHoldGuard and tenant scope.");
            }

            TenantId tenant = TenantId.FromGuid(effectiveTenantId);
            StudyId? studyId = ResolveStudyId(entry, eligibleCopy, entityType, entityId);
            ParticipantId? participantId = ResolveParticipantId(entry, eligibleCopy, entityType, entityId);
            PersonId? personId = ResolvePersonId(entry, eligibleCopy, entityType, entityId);
            if (studyId is null && participantId is null && personId is null && !eligibleCopy.IsTenantScopedOnly)
            {
                throw new InvalidOperationException(
                    $"Physical deletion of eligible copy '{entityType.Name}' ({entityId}) is blocked fail-closed " +
                    "because none of owning StudyId, ParticipantId, or PersonId could be resolved to evaluate study/subject legal holds " +
                    "(PLAT-FEAT-703 Req 8). Populate StudyId/ParticipantId/PersonId or explicitly mark IsTenantScopedOnly = true.");
            }

            var checkRequest = new LegalHoldCheckRequest(
                tenant,
                LegalHoldScope.RecordClass,
                entityId,
                "PhysicalDelete",
                RecordClass: eligibleCopy.RecordClass,
                StudyId: studyId,
                ParticipantId: participantId,
                PersonId: personId);

            LegalHoldEvaluation evaluation = await legalHoldGuard
                .EvaluateAsync(checkRequest, cancellationToken)
                .ConfigureAwait(false);

            string summaryJson = JsonSerializer.Serialize(new
            {
                blockingHoldIds = evaluation.BlockingHoldIds,
                blockingStudyIds = evaluation.BlockingStudyIds.Select(s => s.Value),
                holdStateConfirmed = evaluation.HoldStateConfirmed,
                evaluatedStudyId = studyId?.Value,
                evaluatedParticipantId = participantId?.Value,
                evaluatedPersonId = personId?.Value,
            });

            var decisionRecord = new DispositionDecisionRecord(
                Guid.CreateVersion7(),
                tenant,
                LegalHoldScope.RecordClass,
                entityId,
                eligibleCopy.RecordClass,
                "PhysicalDelete",
                evaluation.Decision,
                evaluation.Reason,
                currentUser,
                nowUtc,
                summaryJson);

            if (evaluation.IsBlocked || !evaluation.HoldStateConfirmed)
            {
                await legalHoldGuard
                    .RecordDispositionDecisionAsync(decisionRecord, cancellationToken)
                    .ConfigureAwait(false);

                throw new InvalidOperationException(
                    $"Physical deletion of eligible copy '{entityType.Name}' ({entityId}) was blocked by legal-hold guard " +
                    $"({evaluation.Decision}): {evaluation.Reason}");
            }

            pendingClearDecisions.Add(decisionRecord);
        }

        return pendingClearDecisions;
    }

    private static PersonId? ResolvePersonId(
        EntityEntry<IGxPAuditable> entry,
        EligibleNonRegulatedCopyAttribute eligibleCopy,
        Type entityType,
        string entityId)
    {
        if (!string.IsNullOrWhiteSpace(eligibleCopy.PersonIdProperty))
        {
            if (TryReadGuidProperty(entry, eligibleCopy.PersonIdProperty.Trim(), "person:", out Guid explicitGuid))
            {
                return PersonId.FromGuid(explicitGuid);
            }

            throw new InvalidOperationException(
                $"Physical deletion of eligible copy '{entityType.Name}' ({entityId}) is blocked fail-closed " +
                $"because declared PersonIdProperty '{eligibleCopy.PersonIdProperty}' could not be resolved to a non-empty person ID.");
        }

        return TryReadGuidProperty(entry, "PersonId", "person:", out Guid personGuid)
            ? PersonId.FromGuid(personGuid)
            : null;
    }

    private static StudyId? ResolveStudyId(
        EntityEntry<IGxPAuditable> entry,
        EligibleNonRegulatedCopyAttribute eligibleCopy,
        Type entityType,
        string entityId)
    {
        if (!string.IsNullOrWhiteSpace(eligibleCopy.StudyIdProperty))
        {
            if (TryReadGuidProperty(entry, eligibleCopy.StudyIdProperty.Trim(), "study:", out Guid explicitGuid))
            {
                return StudyId.FromGuid(explicitGuid);
            }

            throw new InvalidOperationException(
                $"Physical deletion of eligible copy '{entityType.Name}' ({entityId}) is blocked fail-closed " +
                $"because declared StudyIdProperty '{eligibleCopy.StudyIdProperty}' could not be resolved to a non-empty study ID.");
        }

        return TryReadGuidProperty(entry, "StudyId", "study:", out Guid studyGuid)
            ? StudyId.FromGuid(studyGuid)
            : null;
    }

    private static ParticipantId? ResolveParticipantId(
        EntityEntry<IGxPAuditable> entry,
        EligibleNonRegulatedCopyAttribute eligibleCopy,
        Type entityType,
        string entityId)
    {
        if (!string.IsNullOrWhiteSpace(eligibleCopy.ParticipantIdProperty))
        {
            if (TryReadGuidProperty(entry, eligibleCopy.ParticipantIdProperty.Trim(), "participant:", out Guid explicitGuid))
            {
                return ParticipantId.FromGuid(explicitGuid);
            }

            throw new InvalidOperationException(
                $"Physical deletion of eligible copy '{entityType.Name}' ({entityId}) is blocked fail-closed " +
                $"because declared ParticipantIdProperty '{eligibleCopy.ParticipantIdProperty}' could not be resolved to a non-empty participant ID.");
        }

        if (TryReadGuidProperty(entry, "ParticipantId", "participant:", out Guid participantGuid))
        {
            return ParticipantId.FromGuid(participantGuid);
        }

        return TryReadGuidProperty(entry, "SubjectId", "participant:", out Guid subjectGuid)
            ? ParticipantId.FromGuid(subjectGuid)
            : null;
    }

    private static bool TryReadGuidProperty(
        EntityEntry<IGxPAuditable> entry,
        string propertyName,
        string optionalPrefix,
        out Guid result)
    {
        result = Guid.Empty;
        object? value = null;
        if (entry.Metadata.FindProperty(propertyName) is not null)
        {
            PropertyEntry prop = entry.Property(propertyName);
            value = prop.CurrentValue ?? prop.OriginalValue;
        }
        else if (entry.Metadata.ClrType.GetProperty(propertyName) is { } clrProp)
        {
            value = clrProp.GetValue(entry.Entity);
        }

        if (value is Guid g && g != Guid.Empty)
        {
            result = g;
            return true;
        }

        if (value is StudyId sid && !sid.IsEmpty)
        {
            result = sid.Value;
            return true;
        }

        if (value is ParticipantId pid && !pid.IsEmpty)
        {
            result = pid.Value;
            return true;
        }

        if (value is PersonId personId && !personId.IsEmpty)
        {
            result = personId.Value;
            return true;
        }

        return value is string s && TryParsePrefixedGuid(s, optionalPrefix, out result);
    }

    private static bool TryParsePrefixedGuid(string raw, string optionalPrefix, out Guid result)
    {
        string trimmed = raw.Trim();
        if (trimmed.StartsWith(optionalPrefix, StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[optionalPrefix.Length..];
        }

        return Guid.TryParse(trimmed, out result) && result != Guid.Empty;
    }

    private static Guid ResolveEffectiveTenantId(EntityEntry<IGxPAuditable> entry, Guid targetTenantId)
    {
        if (targetTenantId != Guid.Empty)
        {
            return targetTenantId;
        }

        var tenantProp = entry.Metadata.FindProperty("TenantId");
        if (tenantProp is not null && entry.Property("TenantId").CurrentValue is Guid entityTenantId && entityTenantId != Guid.Empty)
        {
            return entityTenantId;
        }

        return Guid.Empty;
    }
}
