using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Modules;
using Cadence.Kernel.References;
using Cadence.Security.Audit;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Kernel.Api;

/// <summary>
/// Isolated audit-checkpoint retrieval and DB-free public-key verification endpoints (<c>PLAT-FEAT-703</c> Req 5):
/// <c>GET /api/v1/kernel/evidence/audit/checkpoints/latest</c> and
/// <c>POST /api/v1/kernel/evidence/audit/checkpoints/verify</c>.
/// </summary>
public static class KernelAuditCheckpointEndpoints
{
    internal static void Map(RouteGroupBuilder reads)
    {
        reads.MapGet("/evidence/audit/checkpoints/latest", GetLatestAsync)
            .WithName("KernelAuditCheckpointLatest")
            .WithSummary("Returns the latest asymmetrically signed audit checkpoint envelope for the caller's tenant.")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        reads.MapPost("/evidence/audit/checkpoints/verify", VerifyAsync)
            .WithName("KernelAuditCheckpointVerify")
            .WithSummary("Verifies an exported audit stream offline against a signed checkpoint envelope using only an independently supplied public PEM key and expected cutoff.")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden);
    }

    internal static async Task<Results<Ok<KernelAuditCheckpointResponse>, ProblemHttpResult>> GetLatestAsync(
        HttpContext context,
        INodeVisibility visibility,
        IAuditCheckpointReader checkpointReader,
        ICurrentActor currentActor,
        CancellationToken cancellationToken)
    {
        if (currentActor.Actor is null)
        {
            return TypedResults.Problem(
                title: "No accountable reader",
                detail: "Audit checkpoints are read by a named reader, and your sign-in names no accountable person.",
                statusCode: StatusCodes.Status403Forbidden);
        }

        TenantId tenant = KernelRequestTenant.Get(context);
        NodeRef gate = NodeRef.For(tenant);
        var masks = await KernelReadMasking
            .MaskAsync(visibility, currentActor, tenant, [gate, gate.Unversioned()], cancellationToken)
            .ConfigureAwait(false);
        if ((masks.For(gate) ?? masks.For(gate.Unversioned())) is not null)
        {
            return KernelProblems.NotVisible("The requested audit checkpoint scope is not visible under your current authority.");
        }

        AuditCheckpointEnvelope? latest = await checkpointReader
            .GetLatestAsync(tenant, cancellationToken)
            .ConfigureAwait(false);
        if (latest is null)
        {
            return TypedResults.Problem(
                title: "Audit checkpoint not found",
                detail: "No signed audit checkpoint has been sealed for this tenant yet.",
                statusCode: StatusCodes.Status404NotFound);
        }

        return TypedResults.Ok(KernelAuditCheckpointResponse.From(latest));
    }

    internal static Results<Ok<KernelAuditCheckpointVerificationResponse>, ProblemHttpResult> VerifyAsync(
        KernelVerifyAuditCheckpointRequest? request,
        HttpContext context,
        ICurrentActor currentActor)
    {
        if (currentActor.Actor is null)
        {
            return TypedResults.Problem(
                title: "No accountable verifier",
                detail: "Audit checkpoint verification requires a named signed-in caller.",
                statusCode: StatusCodes.Status403Forbidden);
        }

        if (request?.Checkpoint is null || request.Entries is null)
        {
            return KernelProblems.BadRequest(
                "Invalid verification request",
                "Both checkpoint and entries must be supplied.");
        }

        IAuditCheckpointVerifier verifier = context.RequestServices.GetService<IAuditCheckpointVerifier>()
            ?? AuditCheckpointVerifier.Instance;

        var envelope = request.Checkpoint.ToEnvelope();
        var entries = request.Entries
            .Select(e => new AuditEvidenceEntry(
                e.Id,
                e.Sequence,
                e.RecordedAt,
                e.OccurredValid,
                e.ActorId,
                e.DelegatedClientId,
                e.Action,
                e.Outcome,
                e.AggregateType,
                e.AggregateId,
                e.AggregateVersion,
                e.ReasonForChange,
                e.ActivityId,
                e.Changes,
                e.PredecessorHash,
                e.Hash,
                e.HashVersion))
            .ToList();

        AuditCheckpointVerificationResult result = verifier.Verify(
            envelope,
            entries,
            request.PublicKeyPem ?? string.Empty,
            request.ExpectedCutoffAtUtc);

        return TypedResults.Ok(new KernelAuditCheckpointVerificationResponse(
            result.IsValid,
            result.VerifiedEntryCount,
            result.FailedAtSequence,
            result.FailureCode,
            result.FailureReason));
    }
}

/// <summary>Serialized asymmetrically signed audit checkpoint envelope (<c>PLAT-FEAT-703</c> Req 5).</summary>
public sealed record KernelAuditCheckpointResponse(
    Guid CheckpointId,
    Guid TenantId,
    string ChainId,
    long EntryCount,
    string FinalDigest,
    DateTimeOffset CutoffAtUtc,
    DateTimeOffset SealedAtUtc,
    string SealedBy,
    string KeyId,
    string Algorithm,
    string EnvelopeVersion,
    string SignatureBase64)
{
    /// <summary>Maps a domain <see cref="AuditCheckpointEnvelope"/> to its HTTP representation.</summary>
    public static KernelAuditCheckpointResponse From(AuditCheckpointEnvelope envelope) =>
        new(
            envelope.CheckpointId,
            envelope.TenantId.Value,
            envelope.ChainId,
            envelope.EntryCount,
            envelope.FinalDigest,
            envelope.CutoffAtUtc,
            envelope.SealedAtUtc,
            envelope.SealedBy,
            envelope.KeyId,
            envelope.Algorithm,
            envelope.EnvelopeVersion,
            envelope.SignatureBase64);

    /// <summary>Converts this HTTP payload into an <see cref="AuditCheckpointEnvelope"/>.</summary>
    public AuditCheckpointEnvelope ToEnvelope() =>
        new(
            CheckpointId,
            Cadence.Kernel.TenantId.FromGuid(TenantId),
            ChainId,
            EntryCount,
            FinalDigest,
            CutoffAtUtc,
            SealedAtUtc,
            SealedBy,
            KeyId,
            Algorithm,
            EnvelopeVersion,
            SignatureBase64);
}

/// <summary>Request payload for DB-free audit checkpoint verification.</summary>
public sealed record KernelVerifyAuditCheckpointRequest(
    KernelAuditCheckpointResponse Checkpoint,
    IReadOnlyList<KernelAuditEvidenceEntryResponse> Entries,
    string PublicKeyPem,
    DateTimeOffset? ExpectedCutoffAtUtc = null);

/// <summary>Result payload returned by DB-free audit checkpoint verification.</summary>
public sealed record KernelAuditCheckpointVerificationResponse(
    bool IsValid,
    long VerifiedEntryCount,
    long? FailedAtSequence,
    string? FailureCode,
    string? FailureReason);
