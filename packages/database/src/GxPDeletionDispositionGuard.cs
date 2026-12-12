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
    public static async Task EnforceAsync(
        IReadOnlyList<EntityEntry<IGxPAuditable>> auditableEntries,
        Guid targetTenantId,
        string currentUser,
        DateTimeOffset nowUtc,
        ILegalHoldGuard? legalHoldGuard,
        Func<EntityEntry<IGxPAuditable>, string> entityIdBuilder,
        CancellationToken cancellationToken)
    {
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
            var checkRequest = new LegalHoldCheckRequest(
                tenant,
                LegalHoldScope.RecordClass,
                entityId,
                "PhysicalDelete",
                RecordClass: eligibleCopy.RecordClass);

            LegalHoldEvaluation evaluation = await legalHoldGuard
                .EvaluateAsync(checkRequest, cancellationToken)
                .ConfigureAwait(false);

            string summaryJson = JsonSerializer.Serialize(new
            {
                blockingHoldIds = evaluation.BlockingHoldIds,
                blockingStudyIds = evaluation.BlockingStudyIds.Select(s => s.Value),
                holdStateConfirmed = evaluation.HoldStateConfirmed,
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

            await legalHoldGuard
                .RecordDispositionDecisionAsync(decisionRecord, cancellationToken)
                .ConfigureAwait(false);

            if (evaluation.IsBlocked || !evaluation.HoldStateConfirmed)
            {
                throw new InvalidOperationException(
                    $"Physical deletion of eligible copy '{entityType.Name}' ({entityId}) was blocked by legal-hold guard " +
                    $"({evaluation.Decision}): {evaluation.Reason}");
            }
        }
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
