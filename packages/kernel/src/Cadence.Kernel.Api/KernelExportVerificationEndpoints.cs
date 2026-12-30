using System;
using System.IO;

using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Exports;
using Cadence.Kernel.Modules;
using Cadence.Security.Exports;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Kernel.Api;

/// <summary>
/// Authenticated, caller-attributed, bounded-payload online verification endpoint for asymmetrically signed
/// protected clinical exports (<c>CORE-NFR-710</c>): <c>POST /api/v1/kernel/exports/verify</c>.
/// </summary>
public static class KernelExportVerificationEndpoints
{
    /// <summary>Maximum HTTP request body size (16 MiB) accepted by the export verification endpoint.</summary>
    public const long MaxVerifyRequestBodyBytes = 16L * 1024L * 1024L;

    /// <summary>Maximum decoded payload or archive byte length (10 MiB) accepted for synchronous verification.</summary>
    public const int MaxDecodedPayloadBytes = 10 * 1024 * 1024;

    /// <summary>Verification scope when checked against the host's configured export signing public key.</summary>
    public const string HostConfiguredKeyScope = "host_configured_key";

    /// <summary>Verification scope when checked only against an arbitrary caller-supplied public key.</summary>
    public const string CallerSuppliedKeyOnlyScope = "caller_supplied_key_only";

    internal static void Map(RouteGroupBuilder reads)
    {
        reads.MapPost("/exports/verify", VerifyAsync)
            .WithName("KernelVerifyProtectedExport")
            .WithSummary("Verifies a protected clinical export ZIP archive or detached payload against an ECDSA-P256-SHA256 signature envelope.")
            .WithDescription("Verifies either a Base64-encoded StudyArchive/SasBundle/RBundle ZIP archive (with embedded manifest.signature.json or a companion detached signature envelope, validating manifest.json and every file SHA-256) or a detached payload + signature envelope using the host's configured export signing key or an explicitly supplied SubjectPublicKeyInfo PEM (CORE-NFR-710).")
            .WithMetadata(new ExportVerifyRequestSizeLimitMetadata(MaxVerifyRequestBodyBytes))
            .ProducesKernelErrors(
                ProtectedExportErrors.VerificationRequestInvalid,
                ProtectedExportErrors.VerifierAccountabilityRequired,
                ProtectedExportErrors.VerificationPayloadTooLarge);
    }

    internal static Results<Ok<KernelProtectedExportVerificationResponse>, ProblemHttpResult> VerifyAsync(
        KernelVerifyProtectedExportRequest? request,
        HttpContext context,
        ICurrentActor currentActor)
    {
        if (currentActor.Actor is null)
        {
            return KernelErrorEndpoints.Problem(ProtectedExportErrors.VerifierAccountabilityRequired);
        }

        if (request is null)
        {
            return KernelErrorEndpoints.Problem(ProtectedExportErrors.VerificationRequestInvalid);
        }

        bool hasZip = !string.IsNullOrWhiteSpace(request.ZipArchiveBase64);
        bool hasPayload = !string.IsNullOrWhiteSpace(request.PayloadBase64);
        bool hasEnvelope = request.Envelope is not null;
        bool hasDetachedPayload = hasPayload && hasEnvelope;
        if (hasZip && hasPayload)
        {
            return KernelErrorEndpoints.Problem(ProtectedExportErrors.VerificationRequestInvalid.WithMessage(
                "Verification request must supply either zip_archive_base64 (with optional detached envelope) or detached payload_base64 and envelope, not both."));
        }

        if (!hasZip && !hasDetachedPayload)
        {
            return KernelErrorEndpoints.Problem(ProtectedExportErrors.VerificationRequestInvalid);
        }

        IProtectedExportVerifier verifier = context.RequestServices.GetService<IProtectedExportVerifier>()
            ?? AsymmetricProtectedExportVerifier.Instance;
        IProtectedExportSigner? hostSigner = context.RequestServices.GetService<IProtectedExportSigner>();

        bool callerSuppliedKey = !string.IsNullOrWhiteSpace(request.PublicKeyPem);
        string? effectivePublicKeyPem = null;
        bool verifiedAgainstHostKey;
        string verificationScope;

        if (!callerSuppliedKey)
        {
            if (hostSigner is null)
            {
                return TypedResults.Ok(new KernelProtectedExportVerificationResponse(
                    IsValid: false,
                    VerifiedFileCount: 0,
                    FailedEntryPath: null,
                    FailureCode: "host_key_unavailable",
                    FailureReason: "No public key was supplied and this host has no configured protected export signing key.",
                    PayloadSha256: null,
                    VerifiedAgainstHostKey: false,
                    VerificationScope: HostConfiguredKeyScope));
            }

            verifiedAgainstHostKey = true;
            verificationScope = HostConfiguredKeyScope;
        }
        else
        {
            effectivePublicKeyPem = request.PublicKeyPem!.Trim();
            string normalizedCallerPem = NormalizePem(effectivePublicKeyPem);
            verifiedAgainstHostKey = hostSigner is not null
                && IsTrustedHostPublicKey(hostSigner, normalizedCallerPem);
            verificationScope = verifiedAgainstHostKey ? HostConfiguredKeyScope : CallerSuppliedKeyOnlyScope;
        }

        if (hasZip)
        {
            if (!TryDecodeBoundedBase64(request.ZipArchiveBase64!, out byte[]? zipBytes, out ProblemHttpResult? error))
            {
                return error!;
            }

            using var stream = new MemoryStream(zipBytes!, writable: false);
            ExportIntegrityVerificationResult zipResult;
            if (hasEnvelope)
            {
                ProtectedExportSignatureEnvelope detachedEnvelope = request.Envelope!.ToEnvelope();
                zipResult = callerSuppliedKey
                    ? verifier.VerifyZipArchive(stream, detachedEnvelope, effectivePublicKeyPem!)
                    : verifier.VerifyZipArchive(stream, detachedEnvelope, hostSigner!.VerificationPublicKeys);
            }
            else
            {
                zipResult = callerSuppliedKey
                    ? verifier.VerifyZipArchive(stream, effectivePublicKeyPem!)
                    : verifier.VerifyZipArchive(stream, hostSigner!.VerificationPublicKeys);
            }

            return TypedResults.Ok(KernelProtectedExportVerificationResponse.From(
                zipResult,
                verifiedAgainstHostKey && zipResult.IsValid,
                verificationScope));
        }

        if (!TryDecodeBoundedBase64(request.PayloadBase64!, out byte[]? payloadBytes, out ProblemHttpResult? payloadError))
        {
            return payloadError!;
        }

        ProtectedExportSignatureEnvelope envelope = request.Envelope!.ToEnvelope();
        if (!callerSuppliedKey
            && (!hostSigner!.TryGetVerificationPublicKey(envelope.KeyId, out effectivePublicKeyPem)
                || string.IsNullOrWhiteSpace(effectivePublicKeyPem)))
        {
            return TypedResults.Ok(new KernelProtectedExportVerificationResponse(
                IsValid: false,
                VerifiedFileCount: 0,
                FailedEntryPath: null,
                FailureCode: "unknown_key_id",
                FailureReason: $"Export signature key id '{envelope.KeyId}' is not in this host's trusted verification key ring.",
                PayloadSha256: null,
                VerifiedAgainstHostKey: false,
                VerificationScope: HostConfiguredKeyScope));
        }

        ExportIntegrityVerificationResult result = verifier.VerifyDetached(payloadBytes!, envelope, effectivePublicKeyPem!);
        return TypedResults.Ok(KernelProtectedExportVerificationResponse.From(
            result,
            verifiedAgainstHostKey && result.IsValid,
            verificationScope));
    }

    private static bool IsTrustedHostPublicKey(IProtectedExportSigner hostSigner, string normalizedPem)
    {
        foreach (string keyPem in hostSigner.VerificationPublicKeys.Values)
        {
            if (string.Equals(NormalizePem(keyPem), normalizedPem, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryDecodeBoundedBase64(string base64, out byte[]? bytes, out ProblemHttpResult? error)
    {
        bytes = null;
        error = null;
        int estimatedMaxDecoded = (base64.Length / 4) * 3 + 3;
        if (estimatedMaxDecoded > MaxDecodedPayloadBytes)
        {
            error = KernelErrorEndpoints.Problem(ProtectedExportErrors.VerificationPayloadTooLarge.WithMessage(
                $"Decoded verification payload exceeds the {MaxDecodedPayloadBytes} byte synchronous limit."));
            return false;
        }

        try
        {
            byte[] decoded = Convert.FromBase64String(base64);
            if (decoded.Length > MaxDecodedPayloadBytes)
            {
                error = KernelErrorEndpoints.Problem(ProtectedExportErrors.VerificationPayloadTooLarge.WithMessage(
                    $"Decoded verification payload exceeds the {MaxDecodedPayloadBytes} byte synchronous limit."));
                return false;
            }

            bytes = decoded;
            return true;
        }
        catch (FormatException)
        {
            error = KernelErrorEndpoints.Problem(ProtectedExportErrors.VerificationRequestInvalid.WithMessage(
                "Verification payload is not valid Base64."));
            return false;
        }
    }

    private static string NormalizePem(string pem) =>
        pem.Replace("\r\n", "\n", StringComparison.Ordinal).Trim();

    private sealed class ExportVerifyRequestSizeLimitMetadata(long maxRequestBodySize) : IRequestSizeLimitMetadata
    {
        public long? MaxRequestBodySize => maxRequestBodySize;
    }
}

/// <summary>Serialized asymmetrically signed protected export signature envelope (<c>CORE-NFR-710</c>).</summary>
public sealed record KernelProtectedExportSignatureEnvelopeDto(
    string PayloadSha256,
    string ContentType,
    string SubjectRef,
    DateTimeOffset GeneratedAtUtc,
    DateTimeOffset ValidAtUtc,
    DateTimeOffset KnownAtUtc,
    string Disclosure,
    bool HiddenMoreExist,
    string KeyId,
    string Algorithm,
    string EnvelopeVersion,
    string SignatureBase64)
{
    /// <summary>Converts this HTTP DTO into a domain <see cref="ProtectedExportSignatureEnvelope"/>.</summary>
    public ProtectedExportSignatureEnvelope ToEnvelope() =>
        new(
            PayloadSha256,
            ContentType,
            SubjectRef,
            GeneratedAtUtc,
            ValidAtUtc,
            KnownAtUtc,
            Disclosure,
            HiddenMoreExist,
            KeyId,
            Algorithm,
            EnvelopeVersion,
            SignatureBase64);

    /// <summary>Maps a domain <see cref="ProtectedExportSignatureEnvelope"/> into its HTTP DTO.</summary>
    public static KernelProtectedExportSignatureEnvelopeDto From(ProtectedExportSignatureEnvelope envelope) =>
        new(
            envelope.PayloadSha256,
            envelope.ContentType,
            envelope.SubjectRef,
            envelope.GeneratedAtUtc,
            envelope.ValidAtUtc,
            envelope.KnownAtUtc,
            envelope.Disclosure,
            envelope.HiddenMoreExist,
            envelope.KeyId,
            envelope.Algorithm,
            envelope.EnvelopeVersion,
            envelope.SignatureBase64);
}

/// <summary>Request payload for online protected export verification (<c>CORE-NFR-710</c>).</summary>
public sealed record KernelVerifyProtectedExportRequest(
    string? ZipArchiveBase64 = null,
    string? PayloadBase64 = null,
    KernelProtectedExportSignatureEnvelopeDto? Envelope = null,
    string? PublicKeyPem = null);

/// <summary>Response payload returned by <c>POST /api/v1/kernel/exports/verify</c> (<c>CORE-NFR-710</c>).</summary>
public sealed record KernelProtectedExportVerificationResponse(
    bool IsValid,
    int VerifiedFileCount,
    string? FailedEntryPath,
    string? FailureCode,
    string? FailureReason,
    string? PayloadSha256,
    bool VerifiedAgainstHostKey = false,
    string VerificationScope = KernelExportVerificationEndpoints.CallerSuppliedKeyOnlyScope)
{
    /// <summary>Maps a domain <see cref="ExportIntegrityVerificationResult"/> to its HTTP response payload.</summary>
    public static KernelProtectedExportVerificationResponse From(
        ExportIntegrityVerificationResult result,
        bool verifiedAgainstHostKey,
        string verificationScope) =>
        new(
            result.IsValid,
            result.VerifiedFileCount,
            result.FailedEntryPath,
            result.FailureCode,
            result.FailureReason,
            result.PayloadSha256,
            verifiedAgainstHostKey,
            verificationScope);
}
