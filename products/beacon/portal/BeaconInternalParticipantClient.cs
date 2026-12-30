using System;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Time;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Cadence.Beacon.Portal;

/// <summary>
/// Options for mediated HTTP forwarding from <c>Cadence.Beacon.Portal</c> to <c>Cadence.Platform.Host</c>.
/// </summary>
public sealed class BeaconInternalClientOptions
{
    /// <summary>Default HTTP timeout for mediated portal-to-host forwarding calls.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(15);

    private string? _internalEdgeKey;
    private byte[] _internalEdgeKeyBytes = [];

    /// <summary>Base URL of the internal Beacon backend (<c>BEACON_INTERNAL_URL</c>).</summary>
    public string? InternalBackendUrl { get; set; }

    /// <summary>HTTP timeout for mediated forwarding requests (defaults to 15 seconds).</summary>
    public TimeSpan Timeout { get; set; } = DefaultTimeout;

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

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="edgeKey"/> is empty/unset or cryptographically distinct
    /// from <c>GATEWAY_SECRET</c> and <c>BEACON_PORTAL_SIGNATURE_SECRET</c>.
    /// </summary>
    public static bool IsDistinctEdgeKey(string? edgeKey, IConfiguration configuration)
    {
        if (string.IsNullOrWhiteSpace(edgeKey))
        {
            return true;
        }

        string trimmed = edgeKey.Trim();
        string?[] forbidden =
        [
            configuration["GATEWAY_SECRET"],
            configuration["Security:GatewaySecret"],
            configuration[ParticipantSignatureSigningOptions.ConfigurationKey],
            configuration[ParticipantSignatureSigningOptions.HierarchicalKey],
        ];

        foreach (string? other in forbidden)
        {
            if (!string.IsNullOrWhiteSpace(other)
                && string.Equals(trimmed, other.Trim(), StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>
/// Typed HTTP forwarding client for <c>Cadence.Beacon.Portal</c> that signs validated participant claims
/// with <c>BEACON_EDGE_INTERNAL_KEY</c> and translates wire payloads to/from <c>Cadence.Platform.Host</c>.
/// </summary>
public sealed class BeaconInternalParticipantClient(
    HttpClient httpClient,
    IOptions<BeaconInternalClientOptions> options,
    IClock clock,
    ILogger<BeaconInternalParticipantClient>? logger = null)
{
    /// <summary>Snake-case JSON serializer options matching <c>Cadence.Platform.Host</c>.</summary>
    private static readonly JsonSerializerOptions PlatformHostJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
    };

    private readonly HttpClient _httpClient = httpClient;
    private readonly BeaconInternalEdgeRequestBuilder _requestBuilder = new(options, clock);
    private readonly ILogger<BeaconInternalParticipantClient> _logger = logger ?? NullLogger<BeaconInternalParticipantClient>.Instance;

    public async Task<IResult> ForwardGetAsync<TResponse>(
        ParticipantCallerIdentity caller,
        string internalSubPath,
        CancellationToken cancellationToken,
        HttpResponse? targetResponse = null)
    {
        using HttpRequestMessage request = _requestBuilder.BuildGetRequest(caller, internalSubPath);

        HttpResponseMessage response;
        try
        {
            response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return BeaconInternalErrorSanitizer.CreateTransportUnavailableResult(_logger, ex);
        }

        using (response)
        {
            return await RelayResponseAsync<TResponse>(response, cancellationToken, targetResponse).ConfigureAwait(false);
        }
    }

    public async Task<TResponse?> FetchInternalAsync<TResponse>(
        ParticipantCallerIdentity caller,
        string internalSubPath,
        CancellationToken cancellationToken)
    {
        using HttpRequestMessage request = _requestBuilder.BuildGetRequest(caller, internalSubPath);

        HttpResponseMessage response;
        try
        {
            response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            _logger.LogWarning(ex, "Internal Beacon host lookup failed for {SubPath}.", internalSubPath);
            return default;
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                return default;
            }

            return await response.Content
                .ReadFromJsonAsync<TResponse>(PlatformHostJsonOptions, cancellationToken)
                .ConfigureAwait(false);
        }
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

        using HttpRequestMessage request = _requestBuilder.BuildJsonPostRequest(
            caller,
            internalSubPath,
            bodyBytes,
            verifiedDisplayNameOverride,
            verifiedSigTokenId);

        HttpResponseMessage response;
        try
        {
            response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return BeaconInternalErrorSanitizer.CreateTransportUnavailableResult(_logger, ex);
        }

        using (response)
        {
            return await RelayResponseAsync<TResponse>(response, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<IResult> RelayResponseAsync<TResponse>(
        HttpResponseMessage response,
        CancellationToken cancellationToken,
        HttpResponse? targetResponse = null)
    {
        int statusCode = (int)response.StatusCode;
        if (response.IsSuccessStatusCode)
        {
            CopyPaginationHeaders(response, targetResponse);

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

        return await BeaconInternalErrorSanitizer
            .SanitizeResponseAsync(response, _logger, cancellationToken)
            .ConfigureAwait(false);
    }

    private static void CopyPaginationHeaders(HttpResponseMessage source, HttpResponse? target)
    {
        if (target is null)
        {
            return;
        }

        if (source.Headers.TryGetValues("X-Next-Cursor", out var nextCursors))
        {
            target.Headers["X-Next-Cursor"] = string.Join(",", nextCursors);
        }

        if (source.Headers.TryGetValues("X-Has-More", out var hasMoreValues))
        {
            target.Headers["X-Has-More"] = string.Join(",", hasMoreValues);
        }
    }
}
