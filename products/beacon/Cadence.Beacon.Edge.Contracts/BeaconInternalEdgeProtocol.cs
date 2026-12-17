using System;
using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Cadence.Beacon.Edge.Contracts;

/// <summary>
/// Wire header names and cryptographic signing helpers for the mediated internal channel
/// between <c>Cadence.Beacon.Portal</c> and <c>Cadence.Platform.Host</c>.
/// </summary>
public static class BeaconInternalEdgeProtocol
{
    /// <summary>Environment variable name for the dedicated non-staff mutual HMAC key.</summary>
    public const string InternalKeyEnvironmentVariable = "BEACON_EDGE_INTERNAL_KEY"; // pragma: allowlist secret

    /// <summary>Hierarchical configuration key for the dedicated non-staff mutual HMAC key.</summary>
    public const string InternalKeyConfigurationKey = "BeaconPortal:InternalEdgeKey";

    /// <summary>Environment variable name for the internal Beacon backend base URL.</summary>
    public const string InternalUrlEnvironmentVariable = "BEACON_INTERNAL_URL";

    /// <summary>Hierarchical configuration key for the internal Beacon backend base URL.</summary>
    public const string InternalUrlConfigurationKey = "BeaconPortal:InternalBackendUrl";

    /// <summary>Route prefix for internal-only participant endpoints on <c>Cadence.Platform.Host</c>.</summary>
    public const string InternalRoutePrefix = "/internal/v1/beacon/participant";

    /// <summary>Sub-path for the internal atomic signature-token consume endpoint.</summary>
    public const string SigTokenConsumeSubPath = "sig-tokens/consume";

    /// <summary>Canonical path for the internal atomic signature-token consume endpoint on <c>Cadence.Platform.Host</c>.</summary>
    public const string SigTokenConsumePath = $"{InternalRoutePrefix}/{SigTokenConsumeSubPath}";

    /// <summary>Minimum allowed length for <see cref="InternalKeyEnvironmentVariable"/> (256-bit floor).</summary>
    public const int MinimumKeyLength = 32;

    /// <summary>Maximum permitted clock skew between edge proxy and internal backend.</summary>
    public static readonly TimeSpan MaxClockSkew = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Maximum allowed retention horizon for consumed single-use participant signature tokens
    /// (60s token lifetime + 5s token skew + <see cref="MaxClockSkew"/> internal channel skew).
    /// </summary>
    public static readonly TimeSpan SigTokenMaxRetention = TimeSpan.FromSeconds(65) + MaxClockSkew;

    /// <summary>Lowercase hex SHA-256 digest of an empty request body.</summary>
    public static readonly string EmptyBodySha256Hex = ComputeBodySha256Hex(ReadOnlySpan<byte>.Empty);

    /// <summary>Forwarded participant tenant GUID header.</summary>
    public const string TenantIdHeader = "X-Participant-Tenant-Id";

    /// <summary>Forwarded participant subject GUID header.</summary>
    public const string SubjectHeader = "X-Participant-Subject";

    /// <summary>Forwarded comma-separated participant study assignments header.</summary>
    public const string StudiesHeader = "X-Participant-Studies";

    /// <summary>Forwarded verified participant display name header.</summary>
    public const string DisplayNameHeader = "X-Participant-Display-Name";

    /// <summary>Optional verified single-use step-up signature token identifier header.</summary>
    public const string VerifiedSigTokenIdHeader = "X-Verified-Sig-Token-Id";

    /// <summary>UTC Unix timestamp (seconds) header covered by the edge HMAC signature.</summary>
    public const string TimestampHeader = "X-Beacon-Edge-Timestamp";

    /// <summary>Lowercase hex HMAC-SHA256 signature header computed with <see cref="InternalKeyEnvironmentVariable"/>.</summary>
    public const string SignatureHeader = "X-Beacon-Edge-Signature";

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Computes the lowercase hex SHA-256 digest of raw request body bytes.</summary>
    public static string ComputeBodySha256Hex(ReadOnlySpan<byte> bodyBytes)
    {
        Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(bodyBytes, digest);
        return Convert.ToHexStringLower(digest);
    }

    /// <summary>
    /// Deterministically encodes a participant display name as unpadded RFC 4648 UTF-8 Base64Url
    /// so non-ASCII Unicode names are RFC 7230 HTTP header safe.
    /// </summary>
    /// <param name="displayName">Raw participant display name (null or whitespace yields empty string).</param>
    /// <returns>ASCII-only Base64Url-encoded UTF-8 string, or <see cref="string.Empty"/> when blank.</returns>
    public static string EncodeDisplayName(string? displayName)
    {
        if (string.IsNullOrWhiteSpace(displayName))
        {
            return string.Empty;
        }

        byte[] utf8Bytes = Encoding.UTF8.GetBytes(displayName.Trim());
        return Base64Url.EncodeToString(utf8Bytes);
    }

    /// <summary>
    /// Decodes a wire-encoded <see cref="DisplayNameHeader"/> value from unpadded UTF-8 Base64Url
    /// back into the exact Unicode participant display name, failing closed on any malformed,
    /// non-canonical, non-ASCII, or invalid UTF-8 input.
    /// </summary>
    /// <param name="encodedDisplayName">Wire header value from <see cref="DisplayNameHeader"/>.</param>
    /// <param name="decodedDisplayName">Decoded Unicode display name, or <see cref="string.Empty"/> when blank or invalid.</param>
    /// <returns><see langword="true"/> when blank or valid canonical UTF-8 Base64Url; otherwise <see langword="false"/>.</returns>
    public static bool TryDecodeDisplayName(string? encodedDisplayName, out string decodedDisplayName)
    {
        if (string.IsNullOrWhiteSpace(encodedDisplayName))
        {
            decodedDisplayName = string.Empty;
            return true;
        }

        string trimmed = encodedDisplayName.Trim();
        if (trimmed.Length % 4 == 1)
        {
            decodedDisplayName = string.Empty;
            return false;
        }

        foreach (char c in trimmed)
        {
            bool isBase64UrlChar = (c >= 'A' && c <= 'Z')
                || (c >= 'a' && c <= 'z')
                || (c >= '0' && c <= '9')
                || c == '-'
                || c == '_';
            if (!isBase64UrlChar)
            {
                decodedDisplayName = string.Empty;
                return false;
            }
        }

        int maxDecodedLength = Base64Url.GetMaxDecodedLength(trimmed.Length);
        byte[] buffer = new byte[maxDecodedLength];
        int bytesWritten;
        try
        {
            if (!Base64Url.TryDecodeFromChars(trimmed, buffer, out bytesWritten))
            {
                decodedDisplayName = string.Empty;
                return false;
            }
        }
        catch (FormatException)
        {
            decodedDisplayName = string.Empty;
            return false;
        }

        ReadOnlySpan<byte> decodedSlice = buffer.AsSpan(0, bytesWritten);
        if (!string.Equals(Base64Url.EncodeToString(decodedSlice), trimmed, StringComparison.Ordinal))
        {
            decodedDisplayName = string.Empty;
            return false;
        }

        try
        {
            decodedDisplayName = StrictUtf8.GetString(decodedSlice);
            return true;
        }
        catch (DecoderFallbackException)
        {
            decodedDisplayName = string.Empty;
            return false;
        }
    }

    /// <summary>
    /// Computes the lowercase hex HMAC-SHA256 signature over the canonical internal edge request envelope,
    /// binding the exact wire-encoded <see cref="DisplayNameHeader"/> value and the SHA-256 digest of the raw request body.
    /// </summary>
    /// <param name="keyBytes">UTF-8 bytes of the shared internal edge secret.</param>
    /// <param name="httpMethod">HTTP method (e.g. GET, POST).</param>
    /// <param name="path">Absolute request path (e.g. <c>/internal/v1/beacon/participant/...</c>).</param>
    /// <param name="timestampUnixSeconds">UTC Unix timestamp in seconds from <c>IClock</c>.</param>
    /// <param name="tenantId">Participant tenant GUID string.</param>
    /// <param name="participantSubject">Participant subject GUID string.</param>
    /// <param name="studies">Comma-separated assigned studies.</param>
    /// <param name="displayName">Wire-encoded participant display name (<see cref="EncodeDisplayName"/>).</param>
    /// <param name="verifiedSigTokenId">Optional verified single-use signature token ID.</param>
    /// <param name="bodySha256Hex">Optional lowercase hex SHA-256 digest of the raw request body (defaults to <see cref="EmptyBodySha256Hex"/>).</param>
    /// <returns>Lowercase hexadecimal HMAC-SHA256 digest.</returns>
    public static string ComputeSignature(
        byte[] keyBytes,
        string httpMethod,
        string path,
        long timestampUnixSeconds,
        string tenantId,
        string participantSubject,
        string studies,
        string displayName,
        string? verifiedSigTokenId = null,
        string? bodySha256Hex = null)
    {
        ArgumentNullException.ThrowIfNull(keyBytes);
        if (keyBytes.Length == 0)
        {
            throw new ArgumentException("Internal edge key must be non-empty.", nameof(keyBytes));
        }

        string normalizedBodyHash = string.IsNullOrWhiteSpace(bodySha256Hex)
            ? EmptyBodySha256Hex
            : bodySha256Hex.Trim().ToLowerInvariant();

        string canonical = string.Join(
            '\n',
            (httpMethod ?? string.Empty).Trim().ToUpperInvariant(),
            (path ?? string.Empty).Trim(),
            timestampUnixSeconds.ToString(CultureInfo.InvariantCulture),
            (tenantId ?? string.Empty).Trim(),
            (participantSubject ?? string.Empty).Trim(),
            (studies ?? string.Empty).Trim(),
            (displayName ?? string.Empty).Trim(),
            (verifiedSigTokenId ?? string.Empty).Trim(),
            normalizedBodyHash);

        byte[] mac = HMACSHA256.HashData(keyBytes, Encoding.UTF8.GetBytes(canonical));
        return Convert.ToHexStringLower(mac);
    }

    /// <summary>
    /// Performs constant-time verification of an internal edge HMAC-SHA256 signature and timestamp window.
    /// </summary>
    /// <param name="keyBytes">UTF-8 bytes of the shared internal edge secret.</param>
    /// <param name="httpMethod">HTTP method.</param>
    /// <param name="path">Absolute request path.</param>
    /// <param name="rawTimestamp">Raw timestamp header value.</param>
    /// <param name="providedSignature">Raw signature header value.</param>
    /// <param name="nowUtc">Current UTC time from <c>IClock</c>.</param>
    /// <param name="tenantId">Forwarded tenant ID.</param>
    /// <param name="participantSubject">Forwarded participant subject.</param>
    /// <param name="studies">Forwarded studies.</param>
    /// <param name="displayName">Forwarded display name.</param>
    /// <param name="verifiedSigTokenId">Optional forwarded verified signature token ID.</param>
    /// <param name="bodySha256Hex">Optional lowercase hex SHA-256 digest of the raw request body (defaults to <see cref="EmptyBodySha256Hex"/>).</param>
    /// <returns>True when the timestamp is within <see cref="MaxClockSkew"/> and the HMAC matches.</returns>
    public static bool VerifySignature(
        byte[] keyBytes,
        string httpMethod,
        string path,
        string? rawTimestamp,
        string? providedSignature,
        DateTimeOffset nowUtc,
        string tenantId,
        string participantSubject,
        string studies,
        string displayName,
        string? verifiedSigTokenId = null,
        string? bodySha256Hex = null)
    {
        if (keyBytes is null || keyBytes.Length == 0
            || string.IsNullOrWhiteSpace(rawTimestamp)
            || string.IsNullOrWhiteSpace(providedSignature)
            || !long.TryParse(rawTimestamp.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long ts))
        {
            return false;
        }

        long nowSeconds = nowUtc.ToUnixTimeSeconds();
        if (Math.Abs(nowSeconds - ts) > (long)MaxClockSkew.TotalSeconds)
        {
            return false;
        }

        string expected = ComputeSignature(
            keyBytes,
            httpMethod,
            path,
            ts,
            tenantId,
            participantSubject,
            studies,
            displayName,
            verifiedSigTokenId,
            bodySha256Hex);

        byte[] expectedBytes = Encoding.UTF8.GetBytes(expected);
        byte[] actualBytes = Encoding.UTF8.GetBytes(providedSignature.Trim().ToLowerInvariant());
        return expectedBytes.Length == actualBytes.Length
            && CryptographicOperations.FixedTimeEquals(expectedBytes, actualBytes);
    }
}
