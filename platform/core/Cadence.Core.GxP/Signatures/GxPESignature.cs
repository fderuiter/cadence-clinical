using System;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Time;

namespace Cadence.Core.GxP.Signatures;

/// <summary>Request to execute a 21 CFR Part 11 electronic signature bound to a specific entity revision and digest.</summary>
/// <param name="TenantId">Tenant scope identifier.</param>
/// <param name="SignerId">Verified authenticated signer identifier.</param>
/// <param name="SignerDisplayName">Printed name of the signer.</param>
/// <param name="Intent">Meaning of signature (e.g. <c>APPROVE</c>, <c>REVIEW</c>, <c>SIGN_CRF</c>).</param>
/// <param name="TargetEntity">Logical entity name being signed.</param>
/// <param name="TargetEntityKey">Logical entity identifier being signed.</param>
/// <param name="TargetRevision">Exact revision number bound to the signature.</param>
/// <param name="RecordDigest">Cryptographic digest of the signed record content.</param>
/// <param name="ReasonForChange">Mandatory reason for signing.</param>
public sealed record GxPSignatureRequest(
    ClinicalTenantId TenantId,
    string SignerId,
    string SignerDisplayName,
    string Intent,
    string TargetEntity,
    string TargetEntityKey,
    int TargetRevision,
    string RecordDigest,
    string ReasonForChange);

/// <summary>Verifiable 21 CFR Part 11 electronic signature receipt.</summary>
/// <param name="SignatureId">Unique UUIDv7 signature identifier.</param>
/// <param name="TenantId">Tenant scope identifier.</param>
/// <param name="SignerId">Verified signer identifier.</param>
/// <param name="Intent">Meaning of signature.</param>
/// <param name="TargetEntity">Signed entity type.</param>
/// <param name="TargetEntityKey">Signed entity identifier.</param>
/// <param name="TargetRevision">Exact signed revision.</param>
/// <param name="RecordDigest">Digest bound to the signature.</param>
/// <param name="SignatureHash">SHA-256 signature binding hash.</param>
/// <param name="SignedAtUtc">Injected UTC timestamp when signed.</param>
public sealed record GxPSignatureReceipt(
    Guid SignatureId,
    ClinicalTenantId TenantId,
    string SignerId,
    string Intent,
    string TargetEntity,
    string TargetEntityKey,
    int TargetRevision,
    string RecordDigest,
    string SignatureHash,
    DateTimeOffset SignedAtUtc);

/// <summary>21 CFR Part 11 electronic signature issuance and verification service.</summary>
public interface IGxPESignatureService
{
    /// <summary>Signs the specified entity revision and records the signature in the Merkle audit trail.</summary>
    /// <param name="request">Validated signature request.</param>
    /// <returns>The verifiable signature receipt.</returns>
    GxPSignatureReceipt Sign(GxPSignatureRequest request);

    /// <summary>Verifies that <paramref name="receipt"/> matches <paramref name="expectedRecordDigest"/>, <paramref name="expectedRevision"/>, and its signature hash.</summary>
    /// <param name="receipt">Previously issued receipt.</param>
    /// <param name="expectedRecordDigest">Expected cryptographic digest of the record.</param>
    /// <param name="expectedRevision">Expected record revision.</param>
    bool Verify(GxPSignatureReceipt receipt, string expectedRecordDigest, int expectedRevision);
}

internal sealed class GxPESignatureService(IGxPClock clock, IGxPMerkleAuditService auditService) : IGxPESignatureService
{
    private readonly IGxPClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly IGxPMerkleAuditService _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));

    public GxPSignatureReceipt Sign(GxPSignatureRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.TenantId.IsEmpty)
        {
            throw new ArgumentException("TenantId must be non-empty.", nameof(request));
        }

        if (string.IsNullOrWhiteSpace(request.SignerId)
            || string.Equals(request.SignerId.Trim(), "system", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("SignerId must be a non-empty authenticated identity and never 'system'.", nameof(request));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(request.SignerDisplayName);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Intent);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.TargetEntity);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.TargetEntityKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.RecordDigest);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ReasonForChange);
        ArgumentOutOfRangeException.ThrowIfLessThan(request.TargetRevision, 1);

        Guid signatureId = Guid.CreateVersion7();
        DateTimeOffset signedAtUtc = NormalizeToMicroseconds(_clock.UtcNow);
        string signerId = request.SignerId.Trim();
        string intent = request.Intent.Trim();
        string targetEntity = request.TargetEntity.Trim();
        string targetEntityKey = request.TargetEntityKey.Trim();
        string recordDigest = request.RecordDigest.Trim();
        string reason = request.ReasonForChange.Trim();

        string signatureHash = ComputeSignatureHash(
            signatureId,
            request.TenantId,
            signerId,
            intent,
            targetEntity,
            targetEntityKey,
            request.TargetRevision,
            recordDigest,
            signedAtUtc);

        var receipt = new GxPSignatureReceipt(
            signatureId,
            request.TenantId,
            signerId,
            intent,
            targetEntity,
            targetEntityKey,
            request.TargetRevision,
            recordDigest,
            signatureHash,
            signedAtUtc);

        string payloadJson = JsonSerializer.Serialize(new
        {
            signature_id = receipt.SignatureId,
            signer_display_name = request.SignerDisplayName.Trim(),
            intent = receipt.Intent,
            target_revision = receipt.TargetRevision,
            record_digest = receipt.RecordDigest,
            signature_hash = receipt.SignatureHash,
        });

        _auditService.Append(new GxPAuditEntryInput(
            receipt.TenantId,
            receipt.SignerId,
            "ESIGN",
            receipt.TargetEntity,
            receipt.TargetEntityKey,
            reason,
            payloadJson,
            signedAtUtc));

        return receipt;
    }

    public bool Verify(GxPSignatureReceipt receipt, string expectedRecordDigest, int expectedRevision)
    {
        if (receipt is null
            || receipt.TenantId.IsEmpty
            || string.IsNullOrWhiteSpace(expectedRecordDigest)
            || receipt.TargetRevision != expectedRevision
            || !string.Equals(receipt.RecordDigest, expectedRecordDigest.Trim(), StringComparison.Ordinal))
        {
            return false;
        }

        string recomputed = ComputeSignatureHash(
            receipt.SignatureId,
            receipt.TenantId,
            receipt.SignerId,
            receipt.Intent,
            receipt.TargetEntity,
            receipt.TargetEntityKey,
            receipt.TargetRevision,
            receipt.RecordDigest,
            receipt.SignedAtUtc);

        byte[] expectedBytes = Encoding.UTF8.GetBytes(recomputed);
        byte[] actualBytes = Encoding.UTF8.GetBytes(receipt.SignatureHash ?? string.Empty);
        return expectedBytes.Length == actualBytes.Length
            && CryptographicOperations.FixedTimeEquals(expectedBytes, actualBytes);
    }

    private static DateTimeOffset NormalizeToMicroseconds(DateTimeOffset value)
    {
        DateTimeOffset utc = value.ToUniversalTime();
        return new DateTimeOffset(utc.Ticks - (utc.Ticks % 10), TimeSpan.Zero);
    }

    private static string ComputeSignatureHash(
        Guid signatureId,
        ClinicalTenantId tenantId,
        string signerId,
        string intent,
        string targetEntity,
        string targetEntityKey,
        int targetRevision,
        string recordDigest,
        DateTimeOffset signedAtUtc)
    {
        string raw = $"{signatureId:D}|{tenantId.Value:D}|{signerId}|{intent}|{targetEntity}|{targetEntityKey}|{targetRevision}|{recordDigest}|{signedAtUtc:O}";
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexStringLower(hash);
    }
}
