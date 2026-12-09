using System;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.References;
using Cadence.Kernel.Time;

namespace Cadence.Kernel.Application.Exports;

/// <summary>
/// A deferred export job descriptor recording the requesting principal and target study (PLAT-FEAT-702, PLAT-AMB-702).
/// Authority is never cached from submission time; it is re-evaluated at execution and retrieval time via <see cref="IClock"/>.
/// </summary>
/// <param name="JobId">Unique deferred export job identifier.</param>
/// <param name="TenantId">Target tenant owning the study.</param>
/// <param name="StudyId">Study being exported.</param>
/// <param name="RequestedBy">Principal who requested the export (or delegated workload actor).</param>
/// <param name="Format">Requested export format token.</param>
/// <param name="RequestedAt">Instant when the export was queued.</param>
/// <param name="SourceTenantId">Optional source tenant when executed under an explicit cross-tenant delegation.</param>
public sealed record DeferredExportRequest(
    Guid JobId,
    TenantId TenantId,
    StudyId StudyId,
    Actor RequestedBy,
    string Format,
    DateTimeOffset RequestedAt,
    TenantId? SourceTenantId = null);

/// <summary>A prepared deferred export artifact awaiting authorized delivery.</summary>
/// <param name="JobId">Matching deferred export job identifier.</param>
/// <param name="Content">Prepared export payload bytes.</param>
/// <param name="ContentType">MIME content type of the payload.</param>
/// <param name="PreparedAt">Instant when the payload was generated.</param>
public sealed record DeferredExportArtifact(
    Guid JobId,
    byte[] Content,
    string ContentType,
    DateTimeOffset PreparedAt);

/// <summary>Result of attempting to execute a deferred export job after live reauthorization.</summary>
public sealed record DeferredExportExecutionOutcome(
    bool Permitted,
    DeferredExportArtifact? Artifact,
    KernelError? Error);

/// <summary>Result of attempting to deliver/retrieve a prepared deferred export artifact after live reauthorization.</summary>
public sealed record DeferredExportDeliveryOutcome(
    bool Permitted,
    byte[] Content,
    string? ContentType,
    KernelError? Error);

/// <summary>
/// Reauthorizes deferred export execution and artifact retrieval against live grants, visibility, and explicit
/// cross-tenant delegations at <see cref="IClock.UtcNow"/> (PLAT-FEAT-702, ADR-PLATFORM-20261209-cross-tenant-delegation-and-deferred-workload-reauthorization).
/// </summary>
public interface IDeferredExportAuthorizationGate
{
    /// <summary>Evaluates live export authority and study visibility for <paramref name="request"/> at the current clock instant.</summary>
    Task<AuthorizationDecision> ReauthorizeAsync(DeferredExportRequest request, CancellationToken cancellationToken);
}

/// <summary>Default kernel implementation of <see cref="IDeferredExportAuthorizationGate"/>.</summary>
public sealed class DeferredExportAuthorizationGate(
    IAuthorizationEvaluator sameTenantEvaluator,
    ICrossTenantDelegationEvaluator crossTenantEvaluator,
    INodeVisibility visibility,
    IClock clock) : IDeferredExportAuthorizationGate
{
    /// <summary>Capability required to export clinical study snapshots.</summary>
    public static readonly Capability StudyExportCapability = new("study.export", VerbClass.Read);

    /// <inheritdoc />
    public async Task<AuthorizationDecision> ReauthorizeAsync(DeferredExportRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var now = clock.UtcNow;
        var studyNode = NodeRef.For(request.StudyId);

        AuthorizationDecision decision;
        if (request.SourceTenantId is { } sourceTenant && sourceTenant != request.TenantId)
        {
            decision = await crossTenantEvaluator.EvaluateAsync(
                new CrossTenantAuthorizationRequest(
                    request.RequestedBy,
                    sourceTenant,
                    request.TenantId,
                    StudyExportCapability,
                    studyNode,
                    now,
                    now),
                cancellationToken).ConfigureAwait(false);
        }
        else
        {
            decision = await sameTenantEvaluator.EvaluateAsync(
                new AuthorizationRequest(
                    request.RequestedBy,
                    request.TenantId,
                    StudyExportCapability,
                    studyNode,
                    now,
                    now),
                cancellationToken).ConfigureAwait(false);
        }

        if (!decision.Permitted)
        {
            return decision;
        }

        if (request.SourceTenantId is null || request.SourceTenantId == request.TenantId)
        {
            var masks = await visibility.MaskAsync(request.TenantId, request.RequestedBy, [studyNode], cancellationToken).ConfigureAwait(false);
            if (masks.ContainsKey(studyNode))
            {
                return AuthorizationDecision.Deny(
                    "The requesting principal no longer has visibility over the target study.");
            }
        }

        return decision;
    }
}

/// <summary>
/// Coordinates deferred export execution and retrieval, enforcing live reauthorization at both boundaries so
/// grant revocation discloses zero restricted bytes (PLAT-FEAT-702).
/// </summary>
public sealed class DeferredExportCoordinator(IDeferredExportAuthorizationGate gate, IClock clock)
{
    /// <summary>Reauthorizes <paramref name="request"/> before invoking <paramref name="produceBytes"/>.</summary>
    public async Task<DeferredExportExecutionOutcome> ExecuteAsync(
        DeferredExportRequest request,
        Func<CancellationToken, Task<byte[]>> produceBytes,
        string contentType,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(produceBytes);

        var decision = await gate.ReauthorizeAsync(request, cancellationToken).ConfigureAwait(false);
        if (!decision.Permitted)
        {
            return new DeferredExportExecutionOutcome(
                Permitted: false,
                Artifact: null,
                Error: KernelErrors.NotFound);
        }

        var bytes = await produceBytes(cancellationToken).ConfigureAwait(false);
        return new DeferredExportExecutionOutcome(
            Permitted: true,
            Artifact: new DeferredExportArtifact(request.JobId, bytes, contentType, clock.UtcNow),
            Error: null);
    }

    /// <summary>Reauthorizes <paramref name="request"/> before disclosing any bytes of <paramref name="preparedArtifact"/>.</summary>
    public async Task<DeferredExportDeliveryOutcome> RetrieveAsync(
        DeferredExportRequest request,
        DeferredExportArtifact? preparedArtifact,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var decision = await gate.ReauthorizeAsync(request, cancellationToken).ConfigureAwait(false);
        if (!decision.Permitted || preparedArtifact is null || preparedArtifact.JobId != request.JobId)
        {
            return new DeferredExportDeliveryOutcome(
                Permitted: false,
                Content: [],
                ContentType: null,
                Error: KernelErrors.NotFound);
        }

        return new DeferredExportDeliveryOutcome(
            Permitted: true,
            Content: preparedArtifact.Content,
            ContentType: preparedArtifact.ContentType,
            Error: null);
    }
}
