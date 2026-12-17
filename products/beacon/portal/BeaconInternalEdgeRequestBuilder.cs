using System;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;

using Cadence.Beacon.Edge.Contracts;
using Cadence.Kernel.Time;

using Microsoft.Extensions.Options;

namespace Cadence.Beacon.Portal;

/// <summary>
/// Single internal builder for HMAC-authenticated requests from <c>Cadence.Beacon.Portal</c>
/// to <c>Cadence.Platform.Host</c> internal participant endpoints, ensuring identical ASCII-safe
/// display-name encoding, body SHA-256 hashing, and HMAC signing across all edge clients.
/// </summary>
internal sealed class BeaconInternalEdgeRequestBuilder(
    IOptions<BeaconInternalClientOptions> options,
    IClock clock)
{
    private readonly IOptions<BeaconInternalClientOptions> _options = options ?? throw new ArgumentNullException(nameof(options));
    private readonly IClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));

    /// <summary>Builds a signed GET request targeting an internal participant sub-path.</summary>
    public HttpRequestMessage BuildGetRequest(ParticipantCallerIdentity caller, string internalSubPath)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentException.ThrowIfNullOrWhiteSpace(internalSubPath);

        string fullPathAndQuery = $"{BeaconInternalEdgeProtocol.InternalRoutePrefix}/{internalSubPath.TrimStart('/')}";
        int queryIndex = fullPathAndQuery.IndexOf('?', StringComparison.Ordinal);
        string canonicalPath = queryIndex >= 0 ? fullPathAndQuery[..queryIndex] : fullPathAndQuery;

        var request = new HttpRequestMessage(HttpMethod.Get, fullPathAndQuery);
        ApplySignedHeaders(
            request,
            HttpMethod.Get,
            canonicalPath,
            caller,
            verifiedDisplayNameOverride: null,
            verifiedSigTokenId: null,
            bodySha256Hex: BeaconInternalEdgeProtocol.EmptyBodySha256Hex);
        return request;
    }

    /// <summary>Builds a signed JSON POST request targeting an internal participant sub-path.</summary>
    public HttpRequestMessage BuildJsonPostRequest(
        ParticipantCallerIdentity caller,
        string internalSubPath,
        byte[] bodyBytes,
        string? verifiedDisplayNameOverride = null,
        string? verifiedSigTokenId = null)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentException.ThrowIfNullOrWhiteSpace(internalSubPath);
        ArgumentNullException.ThrowIfNull(bodyBytes);

        string fullPathAndQuery = $"{BeaconInternalEdgeProtocol.InternalRoutePrefix}/{internalSubPath.TrimStart('/')}";
        int queryIndex = fullPathAndQuery.IndexOf('?', StringComparison.Ordinal);
        string canonicalPath = queryIndex >= 0 ? fullPathAndQuery[..queryIndex] : fullPathAndQuery;

        var request = new HttpRequestMessage(HttpMethod.Post, fullPathAndQuery);
        AttachJsonBodyAndSign(
            request,
            canonicalPath,
            caller,
            bodyBytes,
            verifiedDisplayNameOverride,
            verifiedSigTokenId);
        return request;
    }

    /// <summary>Builds a signed JSON POST request targeting an explicit absolute internal endpoint URI.</summary>
    public HttpRequestMessage BuildJsonPostRequest(
        ParticipantCallerIdentity caller,
        Uri absoluteUri,
        byte[] bodyBytes,
        string? verifiedDisplayNameOverride = null,
        string? verifiedSigTokenId = null)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(absoluteUri);
        ArgumentNullException.ThrowIfNull(bodyBytes);

        var request = new HttpRequestMessage(HttpMethod.Post, absoluteUri);
        AttachJsonBodyAndSign(
            request,
            absoluteUri.AbsolutePath,
            caller,
            bodyBytes,
            verifiedDisplayNameOverride,
            verifiedSigTokenId);
        return request;
    }

    private void AttachJsonBodyAndSign(
        HttpRequestMessage request,
        string canonicalPath,
        ParticipantCallerIdentity caller,
        byte[] bodyBytes,
        string? verifiedDisplayNameOverride,
        string? verifiedSigTokenId)
    {
        string bodySha256Hex = BeaconInternalEdgeProtocol.ComputeBodySha256Hex(bodyBytes);
        ApplySignedHeaders(
            request,
            HttpMethod.Post,
            canonicalPath,
            caller,
            verifiedDisplayNameOverride,
            verifiedSigTokenId,
            bodySha256Hex);

        var content = new ByteArrayContent(bodyBytes);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        request.Content = content;
    }

    private void ApplySignedHeaders(
        HttpRequestMessage request,
        HttpMethod method,
        string canonicalPath,
        ParticipantCallerIdentity caller,
        string? verifiedDisplayNameOverride,
        string? verifiedSigTokenId,
        string bodySha256Hex)
    {
        byte[] keyBytes = _options.Value.GetKeyBytes();
        if (keyBytes.Length < BeaconInternalEdgeProtocol.MinimumKeyLength)
        {
            throw new InvalidOperationException(
                $"{BeaconInternalEdgeProtocol.InternalKeyEnvironmentVariable} must be configured with at least {BeaconInternalEdgeProtocol.MinimumKeyLength} characters.");
        }

        long timestamp = _clock.UtcNow.ToUnixTimeSeconds();
        string tenantId = caller.TenantId.ToString();
        string subject = caller.ParticipantSubject;
        string studies = string.Join(
            ',',
            caller.AssignedStudies
                .Where(static s => !string.IsNullOrWhiteSpace(s) && !string.Equals(s.Trim(), "*", StringComparison.Ordinal))
                .Select(static s => s.Trim()));
        string rawDisplayName = string.IsNullOrWhiteSpace(verifiedDisplayNameOverride)
            ? caller.DisplayName
            : verifiedDisplayNameOverride.Trim();
        string encodedDisplayName = BeaconInternalEdgeProtocol.EncodeDisplayName(rawDisplayName);

        string signature = BeaconInternalEdgeProtocol.ComputeSignature(
            keyBytes,
            method.Method,
            canonicalPath,
            timestamp,
            tenantId,
            subject,
            studies,
            encodedDisplayName,
            verifiedSigTokenId,
            bodySha256Hex);

        request.Headers.Add(BeaconInternalEdgeProtocol.TenantIdHeader, tenantId);
        request.Headers.Add(BeaconInternalEdgeProtocol.SubjectHeader, subject);
        request.Headers.Add(BeaconInternalEdgeProtocol.StudiesHeader, studies);
        request.Headers.Add(BeaconInternalEdgeProtocol.DisplayNameHeader, encodedDisplayName);
        request.Headers.Add(BeaconInternalEdgeProtocol.TimestampHeader, timestamp.ToString(CultureInfo.InvariantCulture));
        request.Headers.Add(BeaconInternalEdgeProtocol.SignatureHeader, signature);
        if (!string.IsNullOrWhiteSpace(verifiedSigTokenId))
        {
            request.Headers.Add(BeaconInternalEdgeProtocol.VerifiedSigTokenIdHeader, verifiedSigTokenId.Trim());
        }
    }
}
