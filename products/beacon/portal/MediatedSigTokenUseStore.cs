using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Time;

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Cadence.Beacon.Portal;

/// <summary>
/// Single-use signature token store contract for the DB-free <c>Cadence.Beacon.Portal</c> edge.
/// </summary>
public interface IParticipantSigTokenUseStore
{
    /// <summary>Atomically records the first use of a signature token ID until <paramref name="retainUntil"/>.</summary>
    Task<bool> TryRecordFirstUseAsync(
        string tokenId,
        DateTimeOffset retainUntil,
        CancellationToken cancellationToken = default);

    /// <summary>Atomically records the first use of a batch of signature token IDs.</summary>
    Task<bool> TryRecordFirstUseBatchAsync(
        IReadOnlyList<(string TokenId, DateTimeOffset RetainUntil)> uses,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Marker interface for a cross-replica durable <see cref="IParticipantSigTokenUseStore"/> implementation.
/// </summary>
public interface IDurableParticipantSigTokenUseStore : IParticipantSigTokenUseStore
{
}

/// <summary>
/// Non-durable in-process replay cache used only in local fallback or explicit non-production tests.
/// </summary>
public sealed class InMemoryParticipantSigTokenReplayCache(IClock? clock = null) : IParticipantSigTokenUseStore
{
    private readonly IClock _clock = clock ?? SystemClock.Instance;
    private readonly ConcurrentDictionary<string, DateTimeOffset> _used = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();

    public Task<bool> TryRecordFirstUseAsync(
        string tokenId,
        DateTimeOffset retainUntil,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tokenId);
        return TryRecordFirstUseBatchAsync([(tokenId, retainUntil)], cancellationToken);
    }

    public Task<bool> TryRecordFirstUseBatchAsync(
        IReadOnlyList<(string TokenId, DateTimeOffset RetainUntil)> uses,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(uses);
        if (uses.Count == 0)
        {
            return Task.FromResult(false);
        }

        DateTimeOffset now = _clock.UtcNow;
        lock (_gate)
        {
            foreach (KeyValuePair<string, DateTimeOffset> entry in _used)
            {
                if (entry.Value <= now)
                {
                    _used.TryRemove(entry.Key, out _);
                }
            }

            foreach ((string tokenId, _) in uses)
            {
                if (_used.ContainsKey(tokenId))
                {
                    return Task.FromResult(false);
                }
            }

            foreach ((string tokenId, DateTimeOffset retainUntil) in uses)
            {
                _used[tokenId] = retainUntil;
            }
        }

        return Task.FromResult(true);
    }
}

/// <summary>
/// Fails fast in Production when <see cref="IParticipantSigTokenUseStore"/> is backed only by process memory.
/// </summary>
public sealed class ParticipantSigTokenUseStoreStartupCheck(
    IParticipantSigTokenUseStore store,
    IHostEnvironment environment) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (!environment.IsDevelopment() && store is not IDurableParticipantSigTokenUseStore)
        {
            throw new InvalidOperationException(
                "Cadence.Beacon.Portal cannot run outside Development with a non-durable signature token store backed only by process memory.");
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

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
/// DB-free <see cref="IDurableParticipantSigTokenUseStore"/> adapter for <c>Cadence.Beacon.Portal</c>.
/// Sends atomic consume requests over HTTP when <see cref="MediatedSigTokenUseStoreOptions.SigTokenStoreEndpoint"/>
/// is configured, and falls back to an atomic in-process cache for single-instance/test hosts without touching any database driver.
/// </summary>
public sealed class MediatedSigTokenUseStore(
    IHttpClientFactory httpClientFactory,
    IOptions<MediatedSigTokenUseStoreOptions> options,
    IClock? clock = null) : IDurableParticipantSigTokenUseStore
{
    /// <summary>Named <see cref="HttpClient"/> registered for mediated token consumption calls.</summary>
    public const string HttpClientName = "BeaconPortalSigTokenStore";

    private readonly IHttpClientFactory _httpClientFactory = httpClientFactory ?? throw new ArgumentNullException(nameof(httpClientFactory));
    private readonly IOptions<MediatedSigTokenUseStoreOptions> _options = options ?? throw new ArgumentNullException(nameof(options));
    private readonly InMemoryParticipantSigTokenReplayCache _localFallback = new(clock);

    private sealed record MediatedTokenUseItem(
        [property: JsonPropertyName("token_id")] string TokenId,
        [property: JsonPropertyName("retain_until")] DateTimeOffset RetainUntil);

    private sealed record MediatedTokenUseBatchRequest(
        [property: JsonPropertyName("uses")] IReadOnlyList<MediatedTokenUseItem> Uses);

    public Task<bool> TryRecordFirstUseAsync(
        string tokenId,
        DateTimeOffset retainUntil,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tokenId);
        return TryRecordFirstUseBatchAsync([(tokenId, retainUntil)], cancellationToken);
    }

    public async Task<bool> TryRecordFirstUseBatchAsync(
        IReadOnlyList<(string TokenId, DateTimeOffset RetainUntil)> uses,
        CancellationToken cancellationToken = default)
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
