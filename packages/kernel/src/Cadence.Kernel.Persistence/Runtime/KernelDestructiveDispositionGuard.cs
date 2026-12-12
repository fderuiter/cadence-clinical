using System;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Governance;
using Cadence.Kernel.Runtime;
using Cadence.Kernel.Time;

namespace Cadence.Kernel.Persistence.Runtime;

/// <summary>
/// Blocks destructive resets during routine startup, restart, or regular runtime operations and requires an
/// independent, dual-authorized, 21 CFR Part 11 e-signed disposition workflow cleared by <see cref="ILegalHoldGuard"/>
/// (<c>CORE-FEAT-752</c>).
/// </summary>
internal sealed class KernelDestructiveDispositionGuard(
    ILegalHoldGuard legalHoldGuard,
    IClock clock) : IDestructiveDispositionGuard
{
    public async Task<DestructiveDispositionDecision> EvaluateAsync(
        DestructiveDispositionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.TenantId.IsEmpty)
        {
            return new DestructiveDispositionDecision(
                Permitted: false,
                Code: "K.Disposition.InvalidTenant",
                Reason: "Destructive disposition requires a valid tenant scope.");
        }

        if (request.Context != DestructiveResetContext.IndependentDispositionWorkflow)
        {
            string refusalReason =
                $"Destructive reset in context '{request.Context}' is blocked. Authoritative records require an independent, dual-authorized, Part 11 e-signed disposition workflow.";
            DispositionDecisionRecord recorded = await RecordDecisionAsync(
                request,
                LegalHoldDecision.BlockedUnconfirmed,
                refusalReason,
                cancellationToken).ConfigureAwait(false);

            return new DestructiveDispositionDecision(
                Permitted: false,
                Code: "K.Disposition.RoutineResetBlocked",
                Reason: refusalReason,
                DispositionDecisionId: recorded.DecisionId);
        }

        DestructiveDispositionAuthorization? auth = request.Authorization;
        if (auth is null
            || auth.AuthorizationId == Guid.Empty
            || auth.TenantId != request.TenantId
            || !string.Equals(auth.TargetScope, request.TargetScope, StringComparison.Ordinal)
            || !string.Equals(auth.EntitySet, request.EntitySet, StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(auth.PrimaryApproverId)
            || string.IsNullOrWhiteSpace(auth.SecondaryApproverId)
            || string.Equals(auth.PrimaryApproverId.Trim(), auth.SecondaryApproverId.Trim(), StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(auth.SignatureTokenId)
            || string.IsNullOrWhiteSpace(auth.SignatureManifestHash)
            || string.IsNullOrWhiteSpace(auth.Reason))
        {
            const string missingAuthReason =
                "Independent disposition requires matching tenant/scope/entity-set authorization with two distinct approvers and a verified Part 11 e-signature manifest.";
            DispositionDecisionRecord recorded = await RecordDecisionAsync(
                request,
                LegalHoldDecision.BlockedUnconfirmed,
                missingAuthReason,
                cancellationToken).ConfigureAwait(false);

            return new DestructiveDispositionDecision(
                Permitted: false,
                Code: "K.Disposition.AuthorizationIncomplete",
                Reason: missingAuthReason,
                DispositionDecisionId: recorded.DecisionId);
        }

        LegalHoldScope holdScope = request.StudyId.HasValue ? LegalHoldScope.Study : LegalHoldScope.Tenant;
        string holdScopeKey = request.StudyId.HasValue ? request.StudyId.Value.Value.ToString("D") : request.TenantId.Value.ToString("D");
        LegalHoldEvaluation holdEvaluation = await legalHoldGuard.EvaluateAsync(
            new LegalHoldCheckRequest(
                TenantId: request.TenantId,
                Scope: holdScope,
                ScopeKey: holdScopeKey,
                Operation: "IndependentDestructiveDisposition",
                RecordClass: request.EntitySet,
                StudyId: request.StudyId),
            cancellationToken).ConfigureAwait(false);

        if (holdEvaluation.IsBlocked)
        {
            string holdReason = $"Independent disposition blocked by legal-hold guard ({holdEvaluation.Decision}): {holdEvaluation.Reason}";
            DispositionDecisionRecord recorded = await RecordDecisionAsync(
                request,
                holdEvaluation.Decision,
                holdReason,
                cancellationToken).ConfigureAwait(false);

            return new DestructiveDispositionDecision(
                Permitted: false,
                Code: "K.Disposition.LegalHoldBlocked",
                Reason: holdReason,
                DispositionDecisionId: recorded.DecisionId);
        }

        string approvedReason =
            $"Independent dual-authorized Part 11 disposition approved (auth={auth.AuthorizationId:D}, token={auth.SignatureTokenId}, primary={auth.PrimaryApproverId}, secondary={auth.SecondaryApproverId}).";
        DispositionDecisionRecord approvedRecord = await RecordDecisionAsync(
            request,
            LegalHoldDecision.Clear,
            approvedReason,
            cancellationToken).ConfigureAwait(false);

        return new DestructiveDispositionDecision(
            Permitted: true,
            Code: "K.Disposition.Approved",
            Reason: approvedReason,
            DispositionDecisionId: approvedRecord.DecisionId);
    }

    private Task<DispositionDecisionRecord> RecordDecisionAsync(
        DestructiveDispositionRequest request,
        LegalHoldDecision decision,
        string reason,
        CancellationToken cancellationToken)
    {
        LegalHoldScope scope = request.StudyId.HasValue ? LegalHoldScope.Study : LegalHoldScope.Tenant;
        string scopeKey = string.IsNullOrWhiteSpace(request.TargetScope)
            ? request.TenantId.Value.ToString("D")
            : request.TargetScope.Trim();
        string actor = string.IsNullOrWhiteSpace(request.RequestedBy) ? "unknown" : request.RequestedBy.Trim();
        string recordClass = string.IsNullOrWhiteSpace(request.EntitySet) ? "UnspecifiedEntitySet" : request.EntitySet.Trim();

        return legalHoldGuard.RecordDispositionDecisionAsync(
            new DispositionDecisionRecord(
                DecisionId: Guid.NewGuid(),
                TenantId: request.TenantId,
                Scope: scope,
                ScopeKey: scopeKey,
                RecordClass: recordClass,
                Operation: $"DestructiveReset:{request.Context}",
                Decision: decision,
                Reason: reason,
                ActorId: actor,
                DecidedAtUtc: clock.UtcNow),
            cancellationToken);
    }
}
