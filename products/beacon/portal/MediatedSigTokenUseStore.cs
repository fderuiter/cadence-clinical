using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Time;
using Cadence.Security.Authentication;

using Microsoft.Extensions.Options;

namespace Cadence.Beacon.Portal;

/// <summary>
/// Configuration for the DB-free mediated single-use signature token store on <c>Cadence.Beacon.Portal</c>.
/// Preserves <c>PLAT-UNIQUE-003</c> by delegating cross-replica durability to a mediated HTTP endpoint
/// instead of referencing EF Core or PostgreSQL drivers directly.
/// </summary>
public sealed class MediatedSigTokenUseStoreOptions
{
    /// <summary>Configuration section name.</summary>
    public const string SectionName = "BeaconPortal";

    /// <summary>
    /// Optional absolute HTTP(S) endpoint for the internal Beacon consumed-token service.
    /// When configured, token consumption is executed atomically via mediated HTTP POST.
    /// </summary>
    public string? SigTokenStoreEndpoint { get; set; }
}

/// <summary>
/// DB-free <see cref="IDurableSigTokenUseStore"/> adapter for <c>Cadence.Beacon.Portal</c>.
/// Sends atomic consume requests over HTTP when <see cref="MediatedSigTokenUseStoreOptions.SigTokenStoreEndpoint"/>
/// is configured, and falls back to an atomic in-process cache for single-instance/test hosts without touching any database driver.
/// </summary>
public sealed class MediatedSigTokenUseStore(
    IHttpClientFactory httpClientFactory,
    IOptions<MediatedSigTokenUseStoreOptions> options,
    IClock? clock = null) : IDurableSigTokenUseStore
{
    /// <summary>Named <see cref="HttpClient"/> registered for mediated token consumption calls.</summary>
    public const string HttpClientName = "BeaconPortalSigTokenStore";

    private readonly IHttpClientFactory _httpClientFactory = httpClientFactory ?? throw new ArgumentNullException(nameof(httpClientFactory));
    private readonly IOptions<MediatedSigTokenUseStoreOptions> _options = options ?? throw new ArgumentNullException(nameof(options));
    private readonly ReplayCache _localFallback = new(clock);

    private sealed record MediatedTokenUseItem(
        [property: JsonPropertyName("token_id")] string TokenId,
        [property: JsonPropertyName("retain_until")] DateTimeOffset RetainUntil);

    private sealed record MediatedTokenUseBatchRequest(
        [property: JsonPropertyName("uses")] IReadOnlyList<MediatedTokenUseItem> Uses);

    public Task<bool> TryRecordFirstUseAsync(
        string tokenId,
        DateTimeOffset retainUntil,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tokenId);
        return TryRecordFirstUseBatchAsync([(tokenId, retainUntil)], cancellationToken);
    }

    public async Task<bool> TryRecordFirstUseBatchAsync(
        IReadOnlyList<(string TokenId, DateTimeOffset RetainUntil)> uses,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(uses);
        if (uses.Count == 0)
        {
            return false;
        }

        string? endpoint = _options.Value.SigTokenStoreEndpoint;
        if (string.IsNullOrWhiteSpace(endpoint))
        {
            return await _localFallback.TryRecordFirstUseBatchAsync(uses, cancellationToken).ConfigureAwait(false);
        }

        if (!Uri.TryCreate(endpoint.Trim(), UriKind.Absolute, out Uri? uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new InvalidOperationException($"BeaconPortal:SigTokenStoreEndpoint must be an absolute HTTP(S) URI (was '{endpoint}').");
        }

        var payload = new MediatedTokenUseBatchRequest(
            uses.Select(static u => new MediatedTokenUseItem(u.TokenId, u.RetainUntil)).ToArray());

        HttpClient client = _httpClientFactory.CreateClient(HttpClientName);
        using HttpResponseMessage response = await client
            .PostAsJsonAsync(uri, payload, cancellationToken)
            .ConfigureAwait(false);

        if (response.IsSuccessStatusCode)
        {
            return true;
        }

        if (response.StatusCode == HttpStatusCode.Conflict)
        {
            return false;
        }

        throw new HttpRequestException(
            $"Mediated signature token store returned unexpected status {(int)response.StatusCode}.",
            inner: null,
            statusCode: response.StatusCode);
    }
}
