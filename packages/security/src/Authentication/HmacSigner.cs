using System;
using System.Buffers;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Cadence.Security.Authentication;

/// <summary>
/// High-throughput HMAC-SHA256 signature generation and validation for inter-service Gateway authentication and canonical serialization.
/// @req:PRD-SYS-053
/// </summary>
public static partial class HmacSigner
{
    private const int DefaultBufferCapacity = 512;
    private const int StackAllocThreshold = 512;

    private static readonly JsonWriterOptions CanonicalWriterOptions = new()
    {
        Indented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    // Pre-encoded canonical gateway payload keys in strict StringComparer.Ordinal order.
    private static readonly JsonEncodedText AuthAmrProperty = JsonEncodedText.Encode("auth_amr", JavaScriptEncoder.UnsafeRelaxedJsonEscaping);
    private static readonly JsonEncodedText AuthIssuerProperty = JsonEncodedText.Encode("auth_issuer", JavaScriptEncoder.UnsafeRelaxedJsonEscaping);
    private static readonly JsonEncodedText AuthTimeProperty = JsonEncodedText.Encode("auth_time", JavaScriptEncoder.UnsafeRelaxedJsonEscaping);
    private static readonly JsonEncodedText AuthorityCheckedAtProperty = JsonEncodedText.Encode("authority_checked_at", JavaScriptEncoder.UnsafeRelaxedJsonEscaping);
    private static readonly JsonEncodedText ChangeReasonProperty = JsonEncodedText.Encode("change_reason", JavaScriptEncoder.UnsafeRelaxedJsonEscaping);
    private static readonly JsonEncodedText ClientIdProperty = JsonEncodedText.Encode("client_id", JavaScriptEncoder.UnsafeRelaxedJsonEscaping);
    private static readonly JsonEncodedText RolesProperty = JsonEncodedText.Encode("roles", JavaScriptEncoder.UnsafeRelaxedJsonEscaping);
    private static readonly JsonEncodedText SessionIdProperty = JsonEncodedText.Encode("session_id", JavaScriptEncoder.UnsafeRelaxedJsonEscaping);
    private static readonly JsonEncodedText SigTokenProperty = JsonEncodedText.Encode("sig_token", JavaScriptEncoder.UnsafeRelaxedJsonEscaping);
    private static readonly JsonEncodedText SiteIdProperty = JsonEncodedText.Encode("site_id", JavaScriptEncoder.UnsafeRelaxedJsonEscaping);
    private static readonly JsonEncodedText SmartPatientProperty = JsonEncodedText.Encode("smart_patient", JavaScriptEncoder.UnsafeRelaxedJsonEscaping);
    private static readonly JsonEncodedText SmartScopesProperty = JsonEncodedText.Encode("smart_scopes", JavaScriptEncoder.UnsafeRelaxedJsonEscaping);
    private static readonly JsonEncodedText SponsorIdProperty = JsonEncodedText.Encode("sponsor_id", JavaScriptEncoder.UnsafeRelaxedJsonEscaping);
    private static readonly JsonEncodedText StudyIdsProperty = JsonEncodedText.Encode("study_ids", JavaScriptEncoder.UnsafeRelaxedJsonEscaping);
    private static readonly JsonEncodedText TenantIdProperty = JsonEncodedText.Encode("tenant_id", JavaScriptEncoder.UnsafeRelaxedJsonEscaping);
    private static readonly JsonEncodedText TenantProductFamiliesProperty = JsonEncodedText.Encode("tenant_product_families", JavaScriptEncoder.UnsafeRelaxedJsonEscaping);
    private static readonly JsonEncodedText TenantReadOnlyProperty = JsonEncodedText.Encode("tenant_read_only", JavaScriptEncoder.UnsafeRelaxedJsonEscaping);
    private static readonly JsonEncodedText TenantScopingProperty = JsonEncodedText.Encode("tenant_scoping", JavaScriptEncoder.UnsafeRelaxedJsonEscaping);
    private static readonly JsonEncodedText TimestampProperty = JsonEncodedText.Encode("timestamp", JavaScriptEncoder.UnsafeRelaxedJsonEscaping);
    private static readonly JsonEncodedText UnblindedAccessProperty = JsonEncodedText.Encode("unblinded_access", JavaScriptEncoder.UnsafeRelaxedJsonEscaping);
    private static readonly JsonEncodedText UserIdProperty = JsonEncodedText.Encode("user_id", JavaScriptEncoder.UnsafeRelaxedJsonEscaping);

    private static readonly Comparison<KeyValuePair<string, object?>> OrdinalPairComparison =
        static (left, right) => StringComparer.Ordinal.Compare(left.Key, right.Key);

    [ThreadStatic]
    private static PooledUtf8JsonWriter? _cachedWriter;

    public static string ComputeSignature(string payload, string secret)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(payload);
        ArgumentException.ThrowIfNullOrWhiteSpace(secret);

        Span<byte> hash = stackalloc byte[HMACSHA256.HashSizeInBytes];
        ComputePayloadDigest(payload, secret, hash);
        return Convert.ToHexStringLower(hash);
    }

    public static bool VerifySignature(string payload, string secret, string expectedSignature)
    {
        if (string.IsNullOrWhiteSpace(payload) || string.IsNullOrWhiteSpace(secret) || string.IsNullOrWhiteSpace(expectedSignature))
        {
            return false;
        }

        Span<byte> actualHash = stackalloc byte[HMACSHA256.HashSizeInBytes];
        ComputePayloadDigest(payload, secret, actualHash);
        return FixedTimeEqualsHex(actualHash, expectedSignature);
    }

    public static byte[] CanonicalSerialize(IDictionary<string, object?> payload)
    {
        ArgumentNullException.ThrowIfNull(payload);

        using var pooled = PooledUtf8JsonWriter.Rent();
        WriteCanonicalDictionary(pooled.Writer, payload);
        pooled.Writer.Flush();
        return pooled.WrittenSpan.ToArray();
    }

    public static string GenerateGatewaySignature(
        string userId,
        string roles,
        string timestamp,
        byte[] secret,
        string? changeReason = null,
        string? siteId = null,
        string? studyIds = null,
        string? sponsorId = null,
        bool unblindedAccess = false,
        string? tenantId = null,
        string? sigToken = null,
        bool tenantReadOnly = false,
        string? tenantProductFamilies = null,
        string? tenantScoping = null,
        string? authIssuer = null,
        string? clientId = null,
        string? smartScopes = null,
        string? smartPatient = null,
        string? authTime = null,
        string? authAmr = null,
        string? sessionId = null,
        string? authorityCheckedAt = null)
    {
        ArgumentNullException.ThrowIfNull(secret);

        Span<byte> hash = stackalloc byte[HMACSHA256.HashSizeInBytes];
        ComputeGatewaySignatureDigest(
            userId, roles, timestamp, secret, changeReason, siteId, studyIds, sponsorId, unblindedAccess, tenantId, sigToken, tenantReadOnly, tenantProductFamilies, tenantScoping,
            authIssuer, clientId, smartScopes, smartPatient, authTime, authAmr, sessionId, authorityCheckedAt, hash);
        return Convert.ToHexStringLower(hash);
    }

    /// <summary>
    /// Verifies a gateway identity signature against the one canonical payload
    /// <see cref="GenerateGatewaySignature"/> produces. There are deliberately no fallback payload shapes: every
    /// signed field must match exactly, so a caller cannot drop a scope field (site, study, sponsor, tenant, unblinded
    /// access, tenant read-only state, product families, scoping caps, or SMART launch/session posture) and still pass verification.
    /// </summary>
    public static bool VerifyGatewaySignature(
        string userId,
        string roles,
        string timestamp,
        string signature,
        byte[] secret,
        string? changeReason = null,
        string? siteId = null,
        string? studyIds = null,
        string? sponsorId = null,
        bool unblindedAccess = false,
        string? tenantId = null,
        string? sigToken = null,
        bool tenantReadOnly = false,
        string? tenantProductFamilies = null,
        string? tenantScoping = null,
        string? authIssuer = null,
        string? clientId = null,
        string? smartScopes = null,
        string? smartPatient = null,
        string? authTime = null,
        string? authAmr = null,
        string? sessionId = null,
        string? authorityCheckedAt = null)
    {
        if (string.IsNullOrWhiteSpace(signature) || secret is null || secret.Length == 0)
        {
            return false;
        }

        Span<byte> expectedHash = stackalloc byte[HMACSHA256.HashSizeInBytes];
        ComputeGatewaySignatureDigest(
            userId, roles, timestamp, secret, changeReason, siteId, studyIds, sponsorId, unblindedAccess, tenantId, sigToken, tenantReadOnly, tenantProductFamilies, tenantScoping,
            authIssuer, clientId, smartScopes, smartPatient, authTime, authAmr, sessionId, authorityCheckedAt, expectedHash);

        return FixedTimeEqualsHex(expectedHash, signature);
    }

    public static string ComputeSha256Hash(string input)
    {
        if (input is null)
        {
            return string.Empty;
        }

        int maxByteCount = Encoding.UTF8.GetMaxByteCount(input.Length);
        byte[]? rented = maxByteCount <= StackAllocThreshold
            ? null
            : ArrayPool<byte>.Shared.Rent(maxByteCount);
        Span<byte> utf8Buffer = rented is null
            ? stackalloc byte[StackAllocThreshold]
            : rented;

        try
        {
            int byteCount = Encoding.UTF8.GetBytes(input.AsSpan(), utf8Buffer);
            Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
            SHA256.HashData(utf8Buffer[..byteCount], hash);
            return Convert.ToHexStringLower(hash);
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }

    public static string ComputeSha256Hash(byte[] input)
    {
        if (input is null || input.Length == 0)
        {
            return string.Empty;
        }

        Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(input, hash);
        return Convert.ToHexStringLower(hash);
    }

    private static void ComputeGatewaySignatureDigest(
        string? userId,
        string? roles,
        string? timestamp,
        ReadOnlySpan<byte> secret,
        string? changeReason,
        string? siteId,
        string? studyIds,
        string? sponsorId,
        bool unblindedAccess,
        string? tenantId,
        string? sigToken,
        bool tenantReadOnly,
        string? tenantProductFamilies,
        string? tenantScoping,
        string? authIssuer,
        string? clientId,
        string? smartScopes,
        string? smartPatient,
        string? authTime,
        string? authAmr,
        string? sessionId,
        string? authorityCheckedAt,
        Span<byte> destination)
    {
        using var pooled = PooledUtf8JsonWriter.Rent();
        var writer = pooled.Writer;

        writer.WriteStartObject();
        if (authAmr is not null)
        {
            writer.WriteString(AuthAmrProperty, authAmr);
        }

        if (authIssuer is not null)
        {
            writer.WriteString(AuthIssuerProperty, authIssuer);
        }

        if (authTime is not null)
        {
            writer.WriteString(AuthTimeProperty, authTime);
        }

        if (authorityCheckedAt is not null)
        {
            writer.WriteString(AuthorityCheckedAtProperty, authorityCheckedAt);
        }

        writer.WriteString(ChangeReasonProperty, changeReason ?? string.Empty);
        if (clientId is not null)
        {
            writer.WriteString(ClientIdProperty, clientId);
        }

        writer.WriteString(RolesProperty, roles ?? string.Empty);
        if (sessionId is not null)
        {
            writer.WriteString(SessionIdProperty, sessionId);
        }

        if (sigToken is not null)
        {
            writer.WriteString(SigTokenProperty, sigToken);
        }

        writer.WriteString(SiteIdProperty, siteId ?? string.Empty);
        if (smartPatient is not null)
        {
            writer.WriteString(SmartPatientProperty, smartPatient);
        }

        if (smartScopes is not null)
        {
            writer.WriteString(SmartScopesProperty, smartScopes);
        }

        writer.WriteString(SponsorIdProperty, sponsorId ?? string.Empty);
        writer.WriteString(StudyIdsProperty, studyIds ?? string.Empty);
        writer.WriteString(TenantIdProperty, tenantId ?? string.Empty);
        if (tenantProductFamilies is not null)
        {
            writer.WriteString(TenantProductFamiliesProperty, tenantProductFamilies);
        }

        if (tenantReadOnly)
        {
            writer.WriteBoolean(TenantReadOnlyProperty, true);
        }

        if (tenantScoping is not null)
        {
            writer.WriteString(TenantScopingProperty, tenantScoping);
        }

        writer.WriteString(TimestampProperty, timestamp ?? string.Empty);
        writer.WriteBoolean(UnblindedAccessProperty, unblindedAccess);
        writer.WriteString(UserIdProperty, userId ?? string.Empty);
        writer.WriteEndObject();
        writer.Flush();

        HMACSHA256.HashData(secret, pooled.WrittenSpan, destination);
    }

    private static void ComputePayloadDigest(string payload, string secret, Span<byte> destination)
    {
        int maxKeyBytes = Encoding.UTF8.GetMaxByteCount(secret.Length);
        int maxPayloadBytes = Encoding.UTF8.GetMaxByteCount(payload.Length);

        byte[]? rentedKey = maxKeyBytes <= StackAllocThreshold
            ? null
            : ArrayPool<byte>.Shared.Rent(maxKeyBytes);
        byte[]? rentedPayload = maxPayloadBytes <= StackAllocThreshold
            ? null
            : ArrayPool<byte>.Shared.Rent(maxPayloadBytes);
        Span<byte> keyBuffer = rentedKey is null
            ? stackalloc byte[StackAllocThreshold]
            : rentedKey;
        Span<byte> payloadBuffer = rentedPayload is null
            ? stackalloc byte[StackAllocThreshold]
            : rentedPayload;

        try
        {
            int keyLength = Encoding.UTF8.GetBytes(secret.AsSpan(), keyBuffer);
            int payloadLength = Encoding.UTF8.GetBytes(payload.AsSpan(), payloadBuffer);
            HMACSHA256.HashData(keyBuffer[..keyLength], payloadBuffer[..payloadLength], destination);
        }
        finally
        {
            if (rentedKey is not null)
            {
                keyBuffer.Clear();
                ArrayPool<byte>.Shared.Return(rentedKey);
            }

            if (rentedPayload is not null)
            {
                ArrayPool<byte>.Shared.Return(rentedPayload);
            }
        }
    }

    private static bool FixedTimeEqualsHex(ReadOnlySpan<byte> expectedDigest, string? hexSignature)
    {
        if (string.IsNullOrEmpty(hexSignature) || hexSignature.Length != expectedDigest.Length * 2)
        {
            return false;
        }

        Span<byte> actualDigest = expectedDigest.Length <= 64
            ? stackalloc byte[expectedDigest.Length]
            : new byte[expectedDigest.Length];

        OperationStatus status = Convert.FromHexString(hexSignature.AsSpan(), actualDigest, out int charsConsumed, out int bytesWritten);
        if (status != OperationStatus.Done || charsConsumed != hexSignature.Length || bytesWritten != expectedDigest.Length)
        {
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(expectedDigest, actualDigest);
    }
}
