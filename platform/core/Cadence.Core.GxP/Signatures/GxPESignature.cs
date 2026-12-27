using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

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
/// <param name="SignatureTokenId">Optional consumed single-use <c>X-Sig-Token</c> <c>jti</c> claim bound to this signature.</param>
public sealed record GxPSignatureRequest(
    ClinicalTenantId TenantId,
    string SignerId,
    string SignerDisplayName,
    string Intent,
    string TargetEntity,
    string TargetEntityKey,
    int TargetRevision,
    string RecordDigest,
    string ReasonForChange,
    string? SignatureTokenId = null);

/// <summary>Verifiable 21 CFR Part 11 electronic signature receipt.</summary>
/// <param name="SignatureId">Unique UUIDv7 signature identifier.</param>
/// <param name="TenantId">Tenant scope identifier.</param>
/// <param name="SignerId">Verified signer identifier.</param>
/// <param name="Intent">Meaning of signature.</param>
/// <param name="TargetEntity">Signed entity type.</param>
/// <param name="TargetEntityKey">Signed entity identifier.</param>
/// <param name="TargetRevision">Exact signed revision.</param>
/// <param name="RecordDigest">Digest bound to the signature.</param>
/// <param name="SignatureHash">Keyed HMAC-SHA256 signature binding digest.</param>
/// <param name="SignedAtUtc">Injected UTC timestamp when signed.</param>
/// <param name="SignerDisplayName">Verified printed name of the signer.</param>
/// <param name="ReasonForChange">Mandatory reason for signing.</param>
/// <param name="SignatureTokenId">Optional consumed <c>X-Sig-Token</c> <c>jti</c> bound to this receipt.</param>
/// <param name="KeyId">Versioned HMAC signing key identifier (<c>kid</c>).</param>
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
    DateTimeOffset SignedAtUtc,
    string SignerDisplayName = "",
    string ReasonForChange = "",
    string? SignatureTokenId = null,
    string KeyId = ConfiguredGxPSignatureKeyProvider.DefaultKeyId);

/// <summary>21 CFR Part 11 electronic signature issuance and verification service.</summary>
public interface IGxPESignatureService
{
    /// <summary>Signs the specified entity revision, persists the receipt, and records the signature in the Merkle audit trail.</summary>
    /// <param name="request">Validated signature request.</param>
    /// <returns>The verifiable signature receipt.</returns>
    GxPSignatureReceipt Sign(GxPSignatureRequest request);

    /// <summary>Verifies that <paramref name="receipt"/> matches <paramref name="expectedRecordDigest"/>, <paramref name="expectedRevision"/>, and its keyed HMAC-SHA256 signature hash.</summary>
    /// <param name="receipt">Previously issued receipt.</param>
    /// <param name="expectedRecordDigest">Expected cryptographic digest of the record.</param>
    /// <param name="expectedRevision">Expected record revision.</param>
    bool Verify(GxPSignatureReceipt receipt, string expectedRecordDigest, int expectedRevision);

    /// <summary>Loads a durably persisted receipt by <paramref name="signatureId"/> and verifies it against the expected digest and revision.</summary>
    /// <param name="signatureId">Signature identifier to load from durable storage.</param>
    /// <param name="expectedRecordDigest">Expected cryptographic digest of the record.</param>
    /// <param name="expectedRevision">Expected record revision.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<bool> VerifyPersistedAsync(
        Guid signatureId,
        string expectedRecordDigest,
        int expectedRevision,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(false);
}

internal sealed class GxPESignatureService(
    IGxPClock clock,
    IGxPMerkleAuditService auditService,
    IGxPSignatureKeyProvider? keyProvider = null,
    IGxPSignatureReceiptStore? receiptStore = null) : IGxPESignatureService
{
    private const string CanonicalVersion = "gxp-esig-v2";

    private readonly IGxPClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly IGxPMerkleAuditService _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));
    private readonly IGxPSignatureKeyProvider _keyProvider = keyProvider ?? new ConfiguredGxPSignatureKeyProvider();
    private readonly IGxPSignatureReceiptStore _receiptStore = receiptStore ?? new InMemoryGxPSignatureReceiptStore();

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
        string signerDisplayName = request.SignerDisplayName.Trim();
        string intent = request.Intent.Trim();
        string targetEntity = request.TargetEntity.Trim();
        string targetEntityKey = request.TargetEntityKey.Trim();
        string recordDigest = request.RecordDigest.Trim();
        string reason = request.ReasonForChange.Trim();
        string? signatureTokenId = string.IsNullOrWhiteSpace(request.SignatureTokenId)
            ? null
            : request.SignatureTokenId.Trim();

        (string keyId, byte[] key) = _keyProvider.GetSigningKey();

        string signatureHash = ComputeSignatureHmac(
            key,
            keyId,
            signatureId,
            request.TenantId,
            signerId,
            signerDisplayName,
            intent,
            targetEntity,
            targetEntityKey,
            request.TargetRevision,
            recordDigest,
            reason,
            signatureTokenId,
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
            signedAtUtc,
            signerDisplayName,
            reason,
            signatureTokenId,
            keyId);

        _receiptStore.StageOrPersist(receipt);

        string payloadJson = JsonSerializer.Serialize(new
        {
            signature_id = receipt.SignatureId,
            key_id = receipt.KeyId,
            signature_token_id = receipt.SignatureTokenId,
            signer_display_name = receipt.SignerDisplayName,
            intent = receipt.Intent,
            target_revision = receipt.TargetRevision,
            record_digest = receipt.RecordDigest,
            signature_hash = receipt.SignatureHash,
        });

        _auditService.AppendWithActiveWrite(new GxPAuditEntryInput(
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
            || string.IsNullOrWhiteSpace(receipt.KeyId)
            || string.IsNullOrWhiteSpace(receipt.SignatureHash)
            || receipt.TargetRevision != expectedRevision
            || !string.Equals(receipt.RecordDigest, expectedRecordDigest.Trim(), StringComparison.Ordinal))
        {
            return false;
        }

        if (!_keyProvider.TryGetVerificationKey(receipt.KeyId, out byte[] key))
        {
            return false;
        }

        string recomputed = ComputeSignatureHmac(
            key,
            receipt.KeyId,
            receipt.SignatureId,
            receipt.TenantId,
            receipt.SignerId,
            receipt.SignerDisplayName,
            receipt.Intent,
            receipt.TargetEntity,
            receipt.TargetEntityKey,
            receipt.TargetRevision,
            receipt.RecordDigest,
            receipt.ReasonForChange,
            receipt.SignatureTokenId,
            receipt.SignedAtUtc);

        byte[] expectedBytes = Encoding.UTF8.GetBytes(recomputed);
        byte[] actualBytes = Encoding.UTF8.GetBytes(receipt.SignatureHash);
        return expectedBytes.Length == actualBytes.Length
            && CryptographicOperations.FixedTimeEquals(expectedBytes, actualBytes);
    }

    public async Task<bool> VerifyPersistedAsync(
        Guid signatureId,
        string expectedRecordDigest,
        int expectedRevision,
        CancellationToken cancellationToken = default)
    {
        GxPSignatureReceipt? receipt = await _receiptStore.GetAsync(signatureId, cancellationToken).ConfigureAwait(false);
        return receipt is not null && Verify(receipt, expectedRecordDigest, expectedRevision);
    }

    private static DateTimeOffset NormalizeToMicroseconds(DateTimeOffset value)
    {
        DateTimeOffset utc = value.ToUniversalTime();
        return new DateTimeOffset(utc.Ticks - (utc.Ticks % 10), TimeSpan.Zero);
    }

    internal static string ComputeSignatureHmac(
        byte[] key,
        string keyId,
        Guid signatureId,
        ClinicalTenantId tenantId,
        string signerId,
        string signerDisplayName,
        string intent,
        string targetEntity,
        string targetEntityKey,
        int targetRevision,
        string recordDigest,
        string reasonForChange,
        string? signatureTokenId,
        DateTimeOffset signedAtUtc)
    {
        DateTimeOffset normalized = NormalizeToMicroseconds(signedAtUtc);
        var sb = new StringBuilder(512);
        AppendLengthPrefixed(sb, CanonicalVersion);
        AppendLengthPrefixed(sb, keyId);
        AppendLengthPrefixed(sb, signatureId.ToString("D"));
        AppendLengthPrefixed(sb, tenantId.Value.ToString("D"));
        AppendLengthPrefixed(sb, signerId);
        AppendLengthPrefixed(sb, signerDisplayName);
        AppendLengthPrefixed(sb, intent);
        AppendLengthPrefixed(sb, targetEntity);
        AppendLengthPrefixed(sb, targetEntityKey);
        AppendLengthPrefixed(sb, targetRevision.ToString(CultureInfo.InvariantCulture));
        AppendLengthPrefixed(sb, recordDigest);
        AppendLengthPrefixed(sb, reasonForChange);
        AppendLengthPrefixed(sb, signatureTokenId ?? string.Empty);
        AppendLengthPrefixed(sb, normalized.ToString("O", CultureInfo.InvariantCulture));

        byte[] payload = Encoding.UTF8.GetBytes(sb.ToString());
        byte[] mac = HMACSHA256.HashData(key, payload);
        return Convert.ToHexStringLower(mac);
    }

    private static void AppendLengthPrefixed(StringBuilder builder, string value)
    {
        int byteCount = Encoding.UTF8.GetByteCount(value);
        builder.Append(byteCount.ToString(CultureInfo.InvariantCulture));
        builder.Append(':');
        builder.Append(value);
        builder.Append('|');
    }
}
