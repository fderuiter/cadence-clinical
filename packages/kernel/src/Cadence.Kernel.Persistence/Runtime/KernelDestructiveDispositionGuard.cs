using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Governance;
using Cadence.Kernel.Modules;
using Cadence.Kernel.References;
using Cadence.Kernel.Runtime;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;

namespace Cadence.Kernel.Persistence.Runtime;

/// <summary>
/// Blocks destructive resets during routine startup, restart, or regular runtime operations and requires an
/// independent, dual-authorized, 21 CFR Part 11 e-signed disposition workflow verified through
/// <see cref="IAttestationVerifier"/>, <see cref="IAuthorityStore"/>, and <see cref="ILegalHoldGuard"/>
/// (<c>CORE-FEAT-752</c>).
/// </summary>
internal sealed class KernelDestructiveDispositionGuard(
    ILegalHoldGuard legalHoldGuard,
    IAttestationVerifier attestationVerifier,
    IAuthorityStore authorityStore,
    IClock clock) : IDestructiveDispositionGuard
{
    /// <summary>Attestation target kind bound to independent destructive disposition approvals.</summary>
    public const string DispositionAttestationTargetKind = "DestructiveDisposition";

    /// <summary>Kernel capability required on both primary and secondary approvers for destructive disposition.</summary>
    public const string RequiredDispositionCapability = "disposition.approve";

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

        if (!Guid.TryParse(auth.SignatureTokenId.Trim(), out Guid attestationGuid) || attestationGuid == Guid.Empty)
        {
            const string invalidTokenReason =
                "Independent disposition rejected: signature token ID must reference a persisted Part 11 attestation record.";
            DispositionDecisionRecord recorded = await RecordDecisionAsync(
                request,
                LegalHoldDecision.BlockedUnconfirmed,
                invalidTokenReason,
                cancellationToken).ConfigureAwait(false);

            return new DestructiveDispositionDecision(
                Permitted: false,
                Code: "K.Disposition.SignatureUnverified",
                Reason: invalidTokenReason,
                DispositionDecisionId: recorded.DecisionId);
        }

        string primaryApproverId = auth.PrimaryApproverId.Trim();
        string secondaryApproverId = auth.SecondaryApproverId.Trim();
        string requestedBy = request.RequestedBy?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(requestedBy)
            || (!string.Equals(requestedBy, primaryApproverId, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(requestedBy, secondaryApproverId, StringComparison.OrdinalIgnoreCase)))
        {
            const string callerMismatchReason =
                "Independent disposition rejected: the authenticated caller must be one of the two authorized approvers.";
            DispositionDecisionRecord recorded = await RecordDecisionAsync(
                request,
                LegalHoldDecision.BlockedUnconfirmed,
                callerMismatchReason,
                cancellationToken).ConfigureAwait(false);

            return new DestructiveDispositionDecision(
                Permitted: false,
                Code: "K.Disposition.CallerUnauthorized",
                Reason: callerMismatchReason,
                DispositionDecisionId: recorded.DecisionId);
        }

        var primaryActor = Actor.Person(primaryApproverId);
        var secondaryActor = Actor.Person(secondaryApproverId);

        AttestationVerification attestationVerification = await attestationVerifier.VerifyAsync(
            new AttestationRequirement(
                Tenant: request.TenantId,
                AttestationId: new AttestationId(attestationGuid),
                Meaning: AttestationMeaning.Approved,
                Target: new AttestationTarget(
                    DispositionAttestationTargetKind,
                    auth.AuthorizationId,
                    auth.SignatureManifestHash.Trim()),
                Signer: primaryActor),
            cancellationToken).ConfigureAwait(false);

        if (!attestationVerification.Satisfied)
        {
            string unverifiedReason =
                $"Independent disposition rejected: Part 11 attestation verification failed ({attestationVerification.Reason ?? "unverified signature"}).";
            DispositionDecisionRecord recorded = await RecordDecisionAsync(
                request,
                LegalHoldDecision.BlockedUnconfirmed,
                unverifiedReason,
                cancellationToken).ConfigureAwait(false);

            return new DestructiveDispositionDecision(
                Permitted: false,
                Code: "K.Disposition.SignatureUnverified",
                Reason: unverifiedReason,
                DispositionDecisionId: recorded.DecisionId);
        }

        DateTimeOffset now = clock.UtcNow;
        ScopePath targetPath = await ResolveTargetScopePathAsync(request.TenantId, request.StudyId, cancellationToken)
            .ConfigureAwait(false);
        bool primaryAuthorized = await HasActiveDispositionAuthorityAsync(request.TenantId, primaryActor, targetPath, now, cancellationToken)
            .ConfigureAwait(false);
        bool secondaryAuthorized = await HasActiveDispositionAuthorityAsync(request.TenantId, secondaryActor, targetPath, now, cancellationToken)
            .ConfigureAwait(false);
        if (!primaryAuthorized || !secondaryAuthorized)
        {
            string unauthorizedReason =
                $"Independent disposition rejected: both primary and secondary approvers must hold an active, in-effect '{RequiredDispositionCapability}' grant covering the target scope.";
            DispositionDecisionRecord recorded = await RecordDecisionAsync(
                request,
                LegalHoldDecision.BlockedUnconfirmed,
                unauthorizedReason,
                cancellationToken).ConfigureAwait(false);

            return new DestructiveDispositionDecision(
                Permitted: false,
                Code: "K.Disposition.ApproverUnauthorized",
                Reason: unauthorizedReason,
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

    private async Task<ScopePath> ResolveTargetScopePathAsync(
        TenantId tenantId,
        StudyId? studyId,
        CancellationToken cancellationToken)
    {
        if (!studyId.HasValue)
        {
            return ScopePath.TenantWide;
        }

        ScopePath path = await authorityStore
            .PathOfAsync(tenantId, NodeRef.For(studyId.Value), cancellationToken)
            .ConfigureAwait(false);
        return path.Study is not null ? path : new ScopePath(Study: studyId.Value);
    }

    private async Task<bool> HasActiveDispositionAuthorityAsync(
        TenantId tenantId,
        Actor actor,
        ScopePath targetPath,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<Grant> held = await authorityStore
            .GrantsHeldAsync(tenantId, actor, cancellationToken)
            .ConfigureAwait(false);
        List<Grant> active = held.Where(g => g.IsInEffect(now, now)).ToList();
        if (active.Count == 0)
        {
            return false;
        }

        List<RoleId> roleIds = active
            .Where(g => g.RoleId is not null)
            .Select(g => g.RoleId!.Value)
            .Distinct()
            .ToList();
        IReadOnlyDictionary<RoleId, Role> rolesById = roleIds.Count == 0
            ? new Dictionary<RoleId, Role>()
            : (await authorityStore.RolesAsync(tenantId, roleIds, cancellationToken).ConfigureAwait(false))
                .ToDictionary(r => r.Id);

        List<Grant> carrying = active
            .Where(g => CarriesCapability(g, RequiredDispositionCapability, rolesById) && g.Scope.Covers(targetPath))
            .ToList();
        if (carrying.Count == 0)
        {
            return false;
        }

        IReadOnlySet<GrantId> inEffectIds = await GrantChain
            .FilterInEffectAsync(authorityStore, tenantId, carrying, now, now, cancellationToken)
            .ConfigureAwait(false);
        return inEffectIds.Count > 0;
    }

    private static bool CarriesCapability(Grant grant, string token, IReadOnlyDictionary<RoleId, Role> roles) =>
        string.Equals(grant.Capability, token, StringComparison.Ordinal)
        || (grant.RoleId is { } roleId
            && roles.TryGetValue(roleId, out Role? role)
            && role.Capabilities.Contains(token, StringComparer.Ordinal));
}
