using System;
using System.Collections.Generic;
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
using Microsoft.AspNetCore.Http.Metadata;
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
    /// <summary>Maximum number of audit entries accepted in a single synchronous verification request.</summary>
    public const int MaxVerifyEntries = 10_000;

    /// <summary>Maximum HTTP request body size (10 MiB) accepted by the checkpoint verification endpoint.</summary>
    public const long MaxVerifyRequestBodyBytes = 10L * 1024L * 1024L;

    /// <summary>Verification scope when checked against the host's configured checkpoint public key and <c>kid</c>.</summary>
    public const string HostConfiguredKeyScope = "host_configured_key";

    /// <summary>Verification scope when checked only against an arbitrary caller-supplied public key.</summary>
    public const string CallerSuppliedKeyOnlyScope = "caller_supplied_key_only";

    internal static void Map(RouteGroupBuilder reads)
    {
        reads.MapGet("/evidence/audit/checkpoints/latest", GetLatestAsync)
            .WithName("KernelAuditCheckpointLatest")
            .WithSummary("Returns the latest asymmetrically signed audit checkpoint envelope for the caller's tenant.")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        reads.MapPost("/evidence/audit/checkpoints/verify", VerifyAsync)
            .WithName("KernelAuditCheckpointVerify")
            .WithSummary("Verifies an exported audit stream against a signed checkpoint envelope using either the host's configured public key (default) or an explicitly supplied public PEM key (scoped as caller_supplied_key_only unless it matches the host key).")
            .WithMetadata(new CheckpointVerifyRequestSizeLimitMetadata(MaxVerifyRequestBodyBytes))
            .ProducesKernelErrors(
                AuditCheckpointErrors.VerificationRequestInvalid,
                AuditCheckpointErrors.VerifierAccountabilityRequired,
                AuditCheckpointErrors.VerificationPayloadTooLarge);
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
            return KernelErrorEndpoints.Problem(AuditCheckpointErrors.VerifierAccountabilityRequired);
        }

        if (request?.Checkpoint is null || request.Entries is null)
        {
            return KernelErrorEndpoints.Problem(AuditCheckpointErrors.VerificationRequestInvalid);
        }

        if (request.Entries.Count > MaxVerifyEntries)
        {
            return KernelErrorEndpoints.Problem(AuditCheckpointErrors.VerificationPayloadTooLarge.WithMessage(
                $"At most {MaxVerifyEntries} audit entries may be verified per request (received {request.Entries.Count})."));
        }

        IAuditCheckpointVerifier verifier = context.RequestServices.GetService<IAuditCheckpointVerifier>()
            ?? AuditCheckpointVerifier.Instance;
        IAuditCheckpointSigner? hostSigner = context.RequestServices.GetService<IAuditCheckpointSigner>();
        IAuditCheckpointTrustStore? trustStore = context.RequestServices.GetService<IAuditCheckpointTrustStore>();

        var envelope = request.Checkpoint.ToEnvelope();
        bool callerSuppliedKey = !string.IsNullOrWhiteSpace(request.PublicKeyPem);
        string effectivePublicKeyPem;
        bool verifiedAgainstHostKey;
        string verificationScope;

        if (!callerSuppliedKey)
        {
            if (trustStore is not null)
            {
                if (!trustStore.TryGetPublicKeyPem(envelope.KeyId, out string? trustedPem) || string.IsNullOrWhiteSpace(trustedPem))
                {
                    return TypedResults.Ok(new KernelAuditCheckpointVerificationResponse(
                        false,
                        0,
                        null,
                        "unknown_key_id",
                        $"Checkpoint key id '{envelope.KeyId}' is not present in this host's configured audit checkpoint trust store.",
                        false,
                        HostConfiguredKeyScope));
                }

                effectivePublicKeyPem = trustedPem;
                verifiedAgainstHostKey = true;
                verificationScope = HostConfiguredKeyScope;
            }
            else if (hostSigner is null)
            {
                return TypedResults.Ok(new KernelAuditCheckpointVerificationResponse(
                    false,
                    0,
                    null,
                    "host_key_unavailable",
                    "No public key was supplied and this host has no configured audit checkpoint key.",
                    false,
                    HostConfiguredKeyScope));
            }
            else if (!string.Equals(envelope.KeyId, hostSigner.KeyId, StringComparison.Ordinal))
            {
                return TypedResults.Ok(new KernelAuditCheckpointVerificationResponse(
                    false,
                    0,
                    null,
                    "unknown_key_id",
                    $"Checkpoint key id '{envelope.KeyId}' does not match this host's configured key id '{hostSigner.KeyId}'.",
                    false,
                    HostConfiguredKeyScope));
            }
            else
            {
                effectivePublicKeyPem = hostSigner.PublicKeyPem;
                verifiedAgainstHostKey = true;
                verificationScope = HostConfiguredKeyScope;
            }
        }
        else
        {
            effectivePublicKeyPem = request.PublicKeyPem!.Trim();
            bool matchesTrustStore = trustStore is not null
                && trustStore.TryGetPublicKeyPem(envelope.KeyId, out string? trustedPem)
                && !string.IsNullOrWhiteSpace(trustedPem)
                && string.Equals(NormalizePem(effectivePublicKeyPem), NormalizePem(trustedPem), StringComparison.Ordinal);
            bool matchesHostSigner = hostSigner is not null
                && string.Equals(envelope.KeyId, hostSigner.KeyId, StringComparison.Ordinal)
                && string.Equals(NormalizePem(effectivePublicKeyPem), NormalizePem(hostSigner.PublicKeyPem), StringComparison.Ordinal);
            verifiedAgainstHostKey = matchesTrustStore || matchesHostSigner;
            verificationScope = verifiedAgainstHostKey ? HostConfiguredKeyScope : CallerSuppliedKeyOnlyScope;
        }

        var entries = new List<AuditEvidenceEntry>(request.Entries.Count);
        foreach (KernelAuditEvidenceEntryResponse e in request.Entries)
        {
            entries.Add(new AuditEvidenceEntry(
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
                e.HashVersion));
        }

        AuditCheckpointVerificationResult result = verifier.Verify(
            envelope,
            entries,
            effectivePublicKeyPem,
            request.ExpectedCutoffAtUtc);

        return TypedResults.Ok(new KernelAuditCheckpointVerificationResponse(
            result.IsValid,
            result.VerifiedEntryCount,
            result.FailedAtSequence,
            result.FailureCode,
            result.FailureReason,
            verifiedAgainstHostKey && result.IsValid,
            verificationScope));
    }

    private static string NormalizePem(string pem) =>
        pem.Replace("\r\n", "\n", StringComparison.Ordinal).Trim();

    private sealed class CheckpointVerifyRequestSizeLimitMetadata(long maxRequestBodySize) : IRequestSizeLimitMetadata
    {
        public long? MaxRequestBodySize => maxRequestBodySize;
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

/// <summary>Request payload for audit checkpoint verification. Omit <see cref="PublicKeyPem"/> to verify against the host's configured checkpoint key.</summary>
public sealed record KernelVerifyAuditCheckpointRequest(
    KernelAuditCheckpointResponse Checkpoint,
    IReadOnlyList<KernelAuditEvidenceEntryResponse> Entries,
    string? PublicKeyPem = null,
    DateTimeOffset? ExpectedCutoffAtUtc = null);

/// <summary>
/// Result payload returned by audit checkpoint verification. When <see cref="VerificationScope"/> is
/// <c>caller_supplied_key_only</c>, <see cref="IsValid"/> indicates mathematical consistency with the caller-supplied
/// public key only and is not a platform key attestation (<see cref="VerifiedAgainstHostKey"/> is <c>false</c>).
/// </summary>
public sealed record KernelAuditCheckpointVerificationResponse(
    bool IsValid,
    long VerifiedEntryCount,
    long? FailedAtSequence,
    string? FailureCode,
    string? FailureReason,
    bool VerifiedAgainstHostKey = false,
    string VerificationScope = KernelAuditCheckpointEndpoints.CallerSuppliedKeyOnlyScope);
