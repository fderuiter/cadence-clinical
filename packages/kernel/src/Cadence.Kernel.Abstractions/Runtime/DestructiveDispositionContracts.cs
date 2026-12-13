using System;
using System.Threading;
using System.Threading.Tasks;

namespace Cadence.Kernel.Runtime;

/// <summary>Operational lifecycle context in which a destructive reset or purge is requested (<c>CORE-FEAT-752</c>).</summary>
public enum DestructiveResetContext
{
    /// <summary>Routine host process startup or migration bootstrap.</summary>
    RoutineStartup = 0,

    /// <summary>Routine host instance restart or replacement.</summary>
    RoutineRestart = 1,

    /// <summary>Regular runtime API request or projection rebuild.</summary>
    RuntimeOperation = 2,

    /// <summary>Dedicated, independent disposition workflow separated from routine lifecycle operations.</summary>
    IndependentDispositionWorkflow = 3,
}

/// <summary>
/// Independent dual-authorized, 21 CFR Part 11 e-signed authorization backing a regulated destructive disposition.
/// Each approver signs the same disposition manifest with their own recorded attestation, so dual control rests on
/// two signatures rather than one signature and a second name.
/// </summary>
/// <param name="AuthorizationId">
/// Unique disposition workflow identifier. Single use: once it has produced an approved decision, any further
/// evaluation of it is refused with <c>K.Disposition.AuthorizationAlreadyUsed</c>, and because both attestations are
/// bound to it, neither signature can approve another disposition.
/// </param>
/// <param name="TenantId">Target tenant identifier.</param>
/// <param name="TargetScope">Target scope identifier (e.g., tenant or study scope key).</param>
/// <param name="EntitySet">Explicit non-regulated entity set eligible for disposition.</param>
/// <param name="PrimaryApproverId">Authenticated primary custodian approver ID.</param>
/// <param name="SecondaryApproverId">Distinct authenticated secondary approver ID (dual control).</param>
/// <param name="SignatureTokenId">Recorded Part 11 attestation in which the primary approver signed the manifest.</param>
/// <param name="SecondarySignatureTokenId">
/// Distinct recorded Part 11 attestation in which the secondary approver signed the same manifest for the same
/// authorization.
/// </param>
/// <param name="SignatureManifestHash">SHA-256 hash of the signed Part 11 disposition manifest.</param>
/// <param name="ApprovedAtUtc">UTC timestamp when dual authorization completed.</param>
/// <param name="Reason">Auditable reason for disposition.</param>
public sealed record DestructiveDispositionAuthorization(
    Guid AuthorizationId,
    TenantId TenantId,
    string TargetScope,
    string EntitySet,
    string PrimaryApproverId,
    string SecondaryApproverId,
    string SignatureTokenId,
    string SecondarySignatureTokenId,
    string SignatureManifestHash,
    DateTimeOffset ApprovedAtUtc,
    string Reason);

/// <summary>Request evaluated by <see cref="IDestructiveDispositionGuard"/>.</summary>
/// <param name="TenantId">Owning tenant identifier.</param>
/// <param name="Context">Lifecycle context of the request.</param>
/// <param name="TargetScope">Scope of the requested destructive operation.</param>
/// <param name="EntitySet">Target entity set or store.</param>
/// <param name="RequestedBy">Authenticated operator requesting the operation.</param>
/// <param name="Authorization">Independent dual-authorized Part 11 disposition approval, if supplied.</param>
/// <param name="StudyId">Optional study identifier evaluated against active legal holds.</param>
public sealed record DestructiveDispositionRequest(
    TenantId TenantId,
    DestructiveResetContext Context,
    string TargetScope,
    string EntitySet,
    string RequestedBy,
    DestructiveDispositionAuthorization? Authorization = null,
    StudyId? StudyId = null);

/// <summary>Fail-closed decision returned by <see cref="IDestructiveDispositionGuard"/>.</summary>
/// <param name="Permitted">True only when an independent, hold-cleared, Part 11 e-signed disposition workflow authorizes it.</param>
/// <param name="Code">Stable machine-readable decision code.</param>
/// <param name="Reason">Auditable explanation of the decision.</param>
/// <param name="DispositionDecisionId">Identifier of the persisted <c>kernel.disposition_decisions</c> record when logged.</param>
public sealed record DestructiveDispositionDecision(
    bool Permitted,
    string Code,
    string Reason,
    Guid? DispositionDecisionId = null);

/// <summary>
/// Blocks destructive reset requests during routine startup, restart, or runtime operations and enforces an independent,
/// dual-authorized, Part 11 e-signed disposition workflow integrated with <c>ILegalHoldGuard</c> (<c>CORE-FEAT-752</c>).
/// </summary>
public interface IDestructiveDispositionGuard
{
    /// <summary>Evaluates whether the requested destructive operation is permitted and records an audit decision.</summary>
    Task<DestructiveDispositionDecision> EvaluateAsync(
        DestructiveDispositionRequest request,
        CancellationToken cancellationToken = default);
}
