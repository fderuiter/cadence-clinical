using System;
using System.Globalization;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Beacon.Edge.Contracts;
using Cadence.Kernel.Time;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace Cadence.Beacon.Portal;

/// <summary>
/// Options for mediated HTTP forwarding from <c>Cadence.Beacon.Portal</c> to <c>Cadence.Platform.Host</c>.
/// </summary>
public sealed class BeaconInternalClientOptions
{
    private string? _internalEdgeKey;
    private byte[] _internalEdgeKeyBytes = [];

    /// <summary>Base URL of the internal Beacon backend (<c>BEACON_INTERNAL_URL</c>).</summary>
    public string? InternalBackendUrl { get; set; }

    /// <summary>Dedicated non-staff mutual HMAC secret (<c>BEACON_EDGE_INTERNAL_KEY</c>).</summary>
    public string? InternalEdgeKey
    {
        get => _internalEdgeKey;
        set
        {
            _internalEdgeKey = value;
            _internalEdgeKeyBytes = string.IsNullOrWhiteSpace(value) ? [] : Encoding.UTF8.GetBytes(value.Trim());
        }
    }

    /// <summary>Cached UTF-8 bytes of <see cref="InternalEdgeKey"/>.</summary>
    public byte[] GetKeyBytes() => _internalEdgeKeyBytes;
}

/// <summary>
/// Typed HTTP forwarding client for <c>Cadence.Beacon.Portal</c> that signs validated participant claims
/// with <c>BEACON_EDGE_INTERNAL_KEY</c> and translates wire payloads to/from <c>Cadence.Platform.Host</c>.
/// </summary>
public sealed class BeaconInternalParticipantClient(
    HttpClient httpClient,
    IOptions<BeaconInternalClientOptions> options,
    IClock clock)
{
    /// <summary>Snake-case JSON serializer options matching <c>Cadence.Platform.Host</c>.</summary>
    private static readonly JsonSerializerOptions PlatformHostJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
    };

    public async Task<IResult> ForwardGetAsync<TResponse>(
        ParticipantCallerIdentity caller,
        string internalSubPath,
        CancellationToken cancellationToken)
    {
        using HttpRequestMessage request = BuildSignedRequest(
            HttpMethod.Get,
            caller,
            internalSubPath,
            verifiedDisplayNameOverride: null,
            verifiedSigTokenId: null,
            bodySha256Hex: BeaconInternalEdgeProtocol.EmptyBodySha256Hex);

        using HttpResponseMessage response = await httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        return await RelayResponseAsync<TResponse>(response, cancellationToken).ConfigureAwait(false);
    }

    public async Task<TResponse?> FetchInternalAsync<TResponse>(
        ParticipantCallerIdentity caller,
        string internalSubPath,
        CancellationToken cancellationToken)
    {
        using HttpRequestMessage request = BuildSignedRequest(
            HttpMethod.Get,
            caller,
            internalSubPath,
            verifiedDisplayNameOverride: null,
            verifiedSigTokenId: null,
            bodySha256Hex: BeaconInternalEdgeProtocol.EmptyBodySha256Hex);

        using HttpResponseMessage response = await httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return default;
        }

        return await response.Content
            .ReadFromJsonAsync<TResponse>(PlatformHostJsonOptions, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<IResult> ForwardPostAsync<TRequest, TResponse>(
        ParticipantCallerIdentity caller,
        string internalSubPath,
        TRequest body,
        string? verifiedDisplayNameOverride,
        string? verifiedSigTokenId,
        CancellationToken cancellationToken)
    {
        byte[] bodyBytes = JsonSerializer.SerializeToUtf8Bytes(body, PlatformHostJsonOptions); // deid-ignore
        string bodySha256Hex = BeaconInternalEdgeProtocol.ComputeBodySha256Hex(bodyBytes);

        using HttpRequestMessage request = BuildSignedRequest(
            HttpMethod.Post,
            caller,
            internalSubPath,
            verifiedDisplayNameOverride,
            verifiedSigTokenId,
            bodySha256Hex);

        var content = new ByteArrayContent(bodyBytes);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        request.Content = content;

        using HttpResponseMessage response = await httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        return await RelayResponseAsync<TResponse>(response, cancellationToken).ConfigureAwait(false);
    }

    private HttpRequestMessage BuildSignedRequest(
        HttpMethod method,
        ParticipantCallerIdentity caller,
        string internalSubPath,
        string? verifiedDisplayNameOverride,
        string? verifiedSigTokenId,
        string bodySha256Hex)
    {
        byte[] keyBytes = options.Value.GetKeyBytes();
        if (keyBytes.Length < BeaconInternalEdgeProtocol.MinimumKeyLength)
        {
            throw new InvalidOperationException(
                $"{BeaconInternalEdgeProtocol.InternalKeyEnvironmentVariable} must be configured with at least {BeaconInternalEdgeProtocol.MinimumKeyLength} characters.");
        }

        string fullPathAndQuery = $"{BeaconInternalEdgeProtocol.InternalRoutePrefix}/{internalSubPath.TrimStart('/')}";
        int queryIndex = fullPathAndQuery.IndexOf('?', StringComparison.Ordinal);
        string canonicalPath = queryIndex >= 0 ? fullPathAndQuery[..queryIndex] : fullPathAndQuery;
        long timestamp = clock.UtcNow.ToUnixTimeSeconds();
        string tenantId = caller.TenantId.ToString();
        string subject = caller.ParticipantSubject;
        string studies = string.Join(',', caller.AssignedStudies);
        string displayName = string.IsNullOrWhiteSpace(verifiedDisplayNameOverride)
            ? caller.DisplayName
            : verifiedDisplayNameOverride.Trim();

        string signature = BeaconInternalEdgeProtocol.ComputeSignature(
            keyBytes,
            method.Method,
            canonicalPath,
            timestamp,
            tenantId,
            subject,
            studies,
            displayName,
            verifiedSigTokenId,
            bodySha256Hex);

        var request = new HttpRequestMessage(method, fullPathAndQuery);
        request.Headers.Add(BeaconInternalEdgeProtocol.TenantIdHeader, tenantId);
        request.Headers.Add(BeaconInternalEdgeProtocol.SubjectHeader, subject);
        request.Headers.Add(BeaconInternalEdgeProtocol.StudiesHeader, studies);
        request.Headers.Add(BeaconInternalEdgeProtocol.DisplayNameHeader, displayName);
        request.Headers.Add(BeaconInternalEdgeProtocol.TimestampHeader, timestamp.ToString(CultureInfo.InvariantCulture));
        request.Headers.Add(BeaconInternalEdgeProtocol.SignatureHeader, signature);
        if (!string.IsNullOrWhiteSpace(verifiedSigTokenId))
        {
            request.Headers.Add(BeaconInternalEdgeProtocol.VerifiedSigTokenIdHeader, verifiedSigTokenId.Trim());
        }

        return request;
    }

    private static async Task<IResult> RelayResponseAsync<TResponse>(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        int statusCode = (int)response.StatusCode;
        if (response.IsSuccessStatusCode)
        {
            TResponse? payload = await response.Content
                .ReadFromJsonAsync<TResponse>(PlatformHostJsonOptions, cancellationToken)
                .ConfigureAwait(false);

            if (statusCode == StatusCodes.Status201Created)
            {
                string? location = response.Headers.Location?.ToString();
                return TypedResults.Created(location ?? string.Empty, payload);
            }

            if (statusCode == StatusCodes.Status202Accepted)
            {
                string? location = response.Headers.Location?.ToString();
                return TypedResults.Accepted(location, payload);
            }

            return TypedResults.Ok(payload);
        }

        string rawError = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        string contentType = response.Content.Headers.ContentType?.ToString() ?? "application/problem+json";
        return Results.Content(rawError, contentType, Encoding.UTF8, statusCode);
    }
}
