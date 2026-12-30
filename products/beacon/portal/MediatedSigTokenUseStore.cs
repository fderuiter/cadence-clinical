using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Beacon.Edge.Contracts;
using Cadence.Kernel.Time;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Cadence.Beacon.Portal;

/// <summary>
/// Thrown when the mediated single-use signature token store cannot be reached or returns an unexpected upstream error,
/// allowing callers to return a structured HTTP 503 Service Unavailable response instead of a 500 error.
/// </summary>
public sealed class SigTokenStoreUnavailableException : Exception
{
    public SigTokenStoreUnavailableException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}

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
/// Fails fast outside Development/Test when <see cref="IParticipantSigTokenUseStore"/> is backed only by process memory
/// or when the mediated remote endpoint / <c>BEACON_EDGE_INTERNAL_KEY</c> is missing or malformed.
/// </summary>
public sealed class ParticipantSigTokenUseStoreStartupCheck(
    IParticipantSigTokenUseStore store,
    IOptions<MediatedSigTokenUseStoreOptions> storeOptions,
    IOptions<BeaconInternalClientOptions> internalClientOptions,
    IHostEnvironment environment) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (environment.IsDevelopment() || environment.IsEnvironment("Test"))
        {
            return Task.CompletedTask;
        }

        if (store is not IDurableParticipantSigTokenUseStore)
        {
            throw new InvalidOperationException(
                "Cadence.Beacon.Portal cannot run outside Development/Test with a non-durable signature token store backed only by process memory.");
        }

        if (store is MediatedSigTokenUseStore)
        {
            if (!MediatedSigTokenUseStoreOptions.IsValidEndpoint(storeOptions.Value.SigTokenStoreEndpoint, requireHttps: true))
            {
                throw new InvalidOperationException(
                    "Cadence.Beacon.Portal cannot run outside Development/Test without a valid absolute HTTPS BeaconPortal:SigTokenStoreEndpoint.");
            }

            if (internalClientOptions.Value.GetKeyBytes().Length < BeaconInternalEdgeProtocol.MinimumKeyLength)
            {
                throw new InvalidOperationException(
                    $"Cadence.Beacon.Portal requires {BeaconInternalEdgeProtocol.InternalKeyEnvironmentVariable} (at least {BeaconInternalEdgeProtocol.MinimumKeyLength} characters) outside Development/Test for HMAC-signed signature token consumption.");
            }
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
    /// Absolute HTTPS endpoint (HTTP allowed only in Development/Test) for the internal Beacon consumed-token service
    /// (required outside Development/Test; targets <see cref="BeaconInternalEdgeProtocol.SigTokenConsumePath"/> on the internal host).
    /// </summary>
    public string? SigTokenStoreEndpoint { get; set; }

    /// <summary>True when <paramref name="endpoint"/> is an absolute HTTP(S) URI (or strictly HTTPS when <paramref name="requireHttps"/> is true).</summary>
    public static bool IsValidEndpoint(string? endpoint, bool requireHttps = false) =>
        !string.IsNullOrWhiteSpace(endpoint)
        && Uri.TryCreate(endpoint.Trim(), UriKind.Absolute, out Uri? uri)
        && (uri.Scheme == Uri.UriSchemeHttps || (!requireHttps && uri.Scheme == Uri.UriSchemeHttp));
}

/// <summary>
/// DB-free <see cref="IDurableParticipantSigTokenUseStore"/> adapter for <c>Cadence.Beacon.Portal</c>.
/// Sends HMAC-authenticated atomic consume requests over HTTP when <see cref="MediatedSigTokenUseStoreOptions.SigTokenStoreEndpoint"/>
/// is configured, and restricts process-local fallback strictly to Development.
/// </summary>
public sealed class MediatedSigTokenUseStore : IDurableParticipantSigTokenUseStore
{
    /// <summary>Named <see cref="HttpClient"/> registered for mediated token consumption calls.</summary>
    public const string HttpClientName = "BeaconPortalSigTokenStore";

    /// <summary>Default HTTP timeout for mediated signature-token consume calls.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(5);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IOptions<MediatedSigTokenUseStoreOptions> _options;
    private readonly BeaconInternalEdgeRequestBuilder _requestBuilder;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly IHostEnvironment _environment;
    private readonly InMemoryParticipantSigTokenReplayCache _localFallback;

    public MediatedSigTokenUseStore(
        IHttpClientFactory httpClientFactory,
        IOptions<MediatedSigTokenUseStoreOptions> options,
        IOptions<BeaconInternalClientOptions> internalClientOptions,
        IHttpContextAccessor httpContextAccessor,
        IHostEnvironment environment,
        IClock clock)
    {
        _httpClientFactory = httpClientFactory ?? throw new ArgumentNullException(nameof(httpClientFactory));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _requestBuilder = new BeaconInternalEdgeRequestBuilder(
            internalClientOptions ?? throw new ArgumentNullException(nameof(internalClientOptions)),
            clock ?? throw new ArgumentNullException(nameof(clock)));
        _httpContextAccessor = httpContextAccessor ?? throw new ArgumentNullException(nameof(httpContextAccessor));
        _environment = environment ?? throw new ArgumentNullException(nameof(environment));
        _localFallback = new InMemoryParticipantSigTokenReplayCache(clock);
    }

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

        bool isDevOrTest = _environment.IsDevelopment() || _environment.IsEnvironment("Test");
        string? endpoint = _options.Value.SigTokenStoreEndpoint;
        if (string.IsNullOrWhiteSpace(endpoint))
        {
            if (!isDevOrTest)
            {
                throw new InvalidOperationException(
                    "BeaconPortal:SigTokenStoreEndpoint is required outside Development/Test; process-local fallback is forbidden.");
            }

            return await _localFallback.TryRecordFirstUseBatchAsync(uses, cancellationToken).ConfigureAwait(false);
        }

        if (!Uri.TryCreate(endpoint.Trim(), UriKind.Absolute, out Uri? uri)
            || (uri.Scheme != Uri.UriSchemeHttps && (!isDevOrTest || uri.Scheme != Uri.UriSchemeHttp)))
        {
            string expectedScheme = isDevOrTest ? "HTTP(S)" : "HTTPS";
            throw new InvalidOperationException($"BeaconPortal:SigTokenStoreEndpoint must be an absolute {expectedScheme} URI (was '{endpoint}').");
        }

        ParticipantCallerIdentity caller = ResolveCallerOrThrow();
        var payload = new EdgeSigTokenConsumeRequest(
            uses.Select(static u => new EdgeSigTokenConsumeItem(u.TokenId, u.RetainUntil)).ToArray());
        byte[] bodyBytes = JsonSerializer.SerializeToUtf8Bytes(payload); // deid-ignore

        using HttpRequestMessage request = _requestBuilder.BuildJsonPostRequest(
            caller,
            uri,
            bodyBytes);

        HttpClient client = _httpClientFactory.CreateClient(HttpClientName);
        HttpResponseMessage response;
        try
        {
            response = await client
                .SendAsync(request, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new SigTokenStoreUnavailableException(
                "Mediated signature token store is unreachable.",
                ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new SigTokenStoreUnavailableException(
                "Mediated signature token store request timed out.",
                ex);
        }

        using (response)
        {
            if (response.IsSuccessStatusCode)
            {
                return true;
            }

            if (response.StatusCode == HttpStatusCode.Conflict)
            {
                return false;
            }

            throw new SigTokenStoreUnavailableException(
                $"Mediated signature token store returned unexpected status {(int)response.StatusCode}.");
        }
    }

    private ParticipantCallerIdentity ResolveCallerOrThrow()
    {
        HttpContext? context = _httpContextAccessor.HttpContext;
        if (context is not null
            && context.Items.TryGetValue(ParticipantPortalHttpContextKeys.CallerItemKey, out object? raw)
            && raw is ParticipantCallerIdentity caller
            && !caller.TenantId.IsEmpty
            && !string.IsNullOrWhiteSpace(caller.ParticipantSubject))
        {
            return caller;
        }

        throw new InvalidOperationException(
            "Cannot sign mediated signature token consumption without an authenticated participant caller in HttpContext.");
    }
}
