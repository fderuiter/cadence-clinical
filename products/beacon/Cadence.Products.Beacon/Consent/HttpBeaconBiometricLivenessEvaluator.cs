using System;
using System.Buffers;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Security;
using Cadence.Products.Beacon.Contracts;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Cadence.Products.Beacon.Consent;

/// <summary>
/// Configuration under <c>Beacon:BiometricLiveness</c> (with fallback to <c>Intelligence:BiometricLiveness</c>)
/// for the self-contained in-deployment anti-spoofing liveness evaluator.
/// </summary>
public sealed class BeaconBiometricLivenessOptions
{
    /// <summary>Primary configuration section path.</summary>
    public const string SectionName = "Beacon:BiometricLiveness";

    /// <summary>Fallback configuration section path when <see cref="SectionName"/> has no endpoint configured.</summary>
    public const string FallbackSectionName = "Intelligence:BiometricLiveness";

    /// <summary>Named <see cref="IHttpClientFactory"/> client identifier for Beacon liveness evaluation.</summary>
    public const string HttpClientName = "BeaconBiometricLiveness";

    /// <summary>
    /// In-deployment HTTP(S) endpoint evaluating ephemeral camera frames. Must pass <see cref="BeaconInDeploymentEndpoint"/>
    /// so raw participant camera frames never leave the deployment boundary.
    /// </summary>
    public Uri? Endpoint { get; set; }

    /// <summary>Optional internal bearer token sent to the in-deployment liveness verifier.</summary>
    public string? ApiKey { get; set; }

    /// <summary>Minimum anti-spoof confidence score required for a <see cref="BeaconBiometricLivenessVerdictStatus.Verified"/> verdict.</summary>
    public decimal MinimumAntiSpoofScore { get; set; } = GxPAttestationConstants.MinimumLivenessAntiSpoofScore;

    /// <summary>Per-request timeout in seconds for the biometric liveness verifier call (range [1, 120]).</summary>
    public int TimeoutSeconds { get; set; } = 15;

    /// <summary>
    /// Binds <see cref="BeaconBiometricLivenessOptions"/> from <see cref="SectionName"/>,
    /// falling back to <see cref="FallbackSectionName"/> when the primary endpoint is unset.
    /// </summary>
    public static BeaconBiometricLivenessOptions BindWithFallback(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var options = new BeaconBiometricLivenessOptions();
        IConfigurationSection primary = configuration.GetSection(SectionName);
        primary.Bind(options);

        if (options.Endpoint is null)
        {
            var fallback = new BeaconBiometricLivenessOptions();
            configuration.GetSection(FallbackSectionName).Bind(fallback);
            if (fallback.Endpoint is not null)
            {
                options.Endpoint = fallback.Endpoint;
                if (string.IsNullOrWhiteSpace(options.ApiKey))
                {
                    options.ApiKey = fallback.ApiKey;
                }

                if (string.IsNullOrWhiteSpace(primary[nameof(MinimumAntiSpoofScore)]))
                {
                    options.MinimumAntiSpoofScore = fallback.MinimumAntiSpoofScore;
                }

                if (string.IsNullOrWhiteSpace(primary[nameof(TimeoutSeconds)]))
                {
                    options.TimeoutSeconds = fallback.TimeoutSeconds;
                }
            }
        }

        return options;
    }
}

/// <summary>
/// Validates that a configured biometric liveness endpoint is strictly inside the deployment boundary:
/// loopback, RFC 1918 private IPv4, RFC 4193 unique-local IPv6, <c>localhost</c>, single-label internal DNS,
/// or cluster-internal suffix (<c>.svc</c>, <c>.cluster.local</c>, <c>.internal</c>, <c>.localhost</c>).
/// Public hosts, non-HTTP(S) schemes, and URL credentials are rejected.
/// </summary>
public static class BeaconInDeploymentEndpoint
{
    private static readonly string[] InternalSuffixes = [".svc", ".cluster.local", ".internal", ".localhost"];

    /// <summary>Returns null when <paramref name="endpoint"/> is strictly in-deployment; otherwise a diagnostic reason.</summary>
    public static string? Problem(Uri? endpoint)
    {
        if (endpoint is null || !endpoint.IsAbsoluteUri)
        {
            return "an absolute endpoint URL is required";
        }

        if (endpoint.Scheme != Uri.UriSchemeHttp && endpoint.Scheme != Uri.UriSchemeHttps)
        {
            return $"scheme '{endpoint.Scheme}' is not http or https";
        }

        if (!string.IsNullOrEmpty(endpoint.UserInfo))
        {
            return "credentials in the URL are not allowed; use the ApiKey setting";
        }

        return IsInDeploymentHost(endpoint.IdnHost)
            ? null
            : $"host '{endpoint.Host}' is not a loopback, private, or cluster-internal address";
    }

    /// <summary>True for a loopback/private IP literal, <c>localhost</c>, single-label hostname, or cluster-internal suffix.</summary>
    public static bool IsInDeploymentHost(string host)
    {
        ArgumentNullException.ThrowIfNull(host);
        string trimmed = host.Trim('[', ']').TrimEnd('.');
        if (IPAddress.TryParse(trimmed, out IPAddress? address))
        {
            return IsPrivate(address);
        }

        if (trimmed.Length == 0)
        {
            return false;
        }

        string lower = trimmed.ToLowerInvariant();
        if (lower == "localhost" || !lower.Contains('.', StringComparison.Ordinal))
        {
            return true;
        }

        return Array.Exists(InternalSuffixes, suffix => lower.EndsWith(suffix, StringComparison.Ordinal));
    }

    private static bool IsPrivate(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (IPAddress.IsLoopback(address))
        {
            return true;
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            byte[] b = address.GetAddressBytes();
            return b[0] == 10
                || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
                || (b[0] == 192 && b[1] == 168);
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            // fc00::/7 unique local addresses (RFC 4193).
            return (address.GetAddressBytes()[0] & 0xFE) == 0xFC;
        }

        return false;
    }
}

/// <summary>
/// Self-contained in-deployment HTTP <see cref="IBeaconBiometricLivenessEvaluator"/> calling an operator-hosted
/// anti-spoofing verifier over a non-redirecting <see cref="IHttpClientFactory"/> client.
/// Fails closed (<see cref="BeaconBiometricLivenessVerdictStatus.Unavailable"/>) on network, timeout,
/// non-2xx HTTP, invalid JSON, or out-of-range score responses; never logs or persists raw camera frames.
/// </summary>
public sealed class HttpBeaconBiometricLivenessEvaluator : IBeaconBiometricLivenessEvaluator
{
    private const string UnavailableMessage = "Live camera identity verification is currently unavailable. Please contact your study coordinator.";

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly Uri _endpoint;
    private readonly string? _apiKey;
    private readonly decimal _minimumScore;
    private readonly TimeSpan _timeout;
    private readonly ILogger<HttpBeaconBiometricLivenessEvaluator>? _logger;

    public HttpBeaconBiometricLivenessEvaluator(
        IHttpClientFactory httpClientFactory,
        BeaconBiometricLivenessOptions options,
        ILogger<HttpBeaconBiometricLivenessEvaluator>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(httpClientFactory);
        ArgumentNullException.ThrowIfNull(options);
        ValidateOptions(options);

        _httpClientFactory = httpClientFactory;
        _endpoint = options.Endpoint!;
        _apiKey = string.IsNullOrWhiteSpace(options.ApiKey) ? null : options.ApiKey.Trim();
        _minimumScore = options.MinimumAntiSpoofScore;
        _timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
        _logger = logger;
    }

    /// <summary>Validates endpoint boundary, threshold range, and timeout bounds eagerly.</summary>
    public static void ValidateOptions(BeaconBiometricLivenessOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (BeaconInDeploymentEndpoint.Problem(options.Endpoint) is { } problem)
        {
            throw new InvalidOperationException(
                $"{BeaconBiometricLivenessOptions.SectionName}:{nameof(BeaconBiometricLivenessOptions.Endpoint)} must be inside the deployment: {problem}.");
        }

        if (options.MinimumAntiSpoofScore < GxPAttestationConstants.MinimumLivenessAntiSpoofScore
            || options.MinimumAntiSpoofScore > 1.0m)
        {
            throw new InvalidOperationException(
                $"{BeaconBiometricLivenessOptions.SectionName}:{nameof(BeaconBiometricLivenessOptions.MinimumAntiSpoofScore)} must be between {GxPAttestationConstants.MinimumLivenessAntiSpoofScore.ToString("0.00", CultureInfo.InvariantCulture)} and 1.00.");
        }

        if (options.TimeoutSeconds < 1 || options.TimeoutSeconds > 120)
        {
            throw new InvalidOperationException(
                $"{BeaconBiometricLivenessOptions.SectionName}:{nameof(BeaconBiometricLivenessOptions.TimeoutSeconds)} must be between 1 and 120 seconds.");
        }
    }

    public async Task<BeaconBiometricLivenessVerdict> EvaluateAsync(
        BeaconBiometricLivenessCheck check,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(check);
        cancellationToken.ThrowIfCancellationRequested();

        if (check.Frames.Count == 0)
        {
            return new BeaconBiometricLivenessVerdict(
                BeaconBiometricLivenessVerdictStatus.Rejected,
                0.15m,
                "At least one camera frame is required for liveness verification.");
        }

        byte[]? requestBytes = null;
        int requestLength = 0;

        try
        {
            (requestBytes, requestLength) = SerializeWireRequestToPooledBuffer(check);

            using var content = new ByteArrayContent(requestBytes, 0, requestLength);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };

            using var request = new HttpRequestMessage(HttpMethod.Post, _endpoint)
            {
                Content = content,
            };
            if (_apiKey is not null)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
            }

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(_timeout);

            HttpClient client = _httpClientFactory.CreateClient(BeaconBiometricLivenessOptions.HttpClientName);
            using HttpResponseMessage response = await client
                .SendAsync(request, HttpCompletionOption.ResponseContentRead, timeoutCts.Token)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                _logger?.LogWarning(
                    "Beacon biometric liveness verifier returned non-success HTTP status {StatusCode}.",
                    (int)response.StatusCode);
                return new BeaconBiometricLivenessVerdict(
                    BeaconBiometricLivenessVerdictStatus.Unavailable,
                    0m,
                    UnavailableMessage);
            }

            string responseJson = await response.Content
                .ReadAsStringAsync(timeoutCts.Token)
                .ConfigureAwait(false);
            BeaconLivenessWireResponse? parsed = JsonSerializer.Deserialize(
                responseJson,
                BeaconLivenessJsonContext.Default.BeaconLivenessWireResponse);

            if (parsed is null || parsed.IsLive is null || parsed.AntiSpoofScore is null)
            {
                return new BeaconBiometricLivenessVerdict(
                    BeaconBiometricLivenessVerdictStatus.Unavailable,
                    0m,
                    UnavailableMessage);
            }

            decimal score = parsed.AntiSpoofScore.Value;
            if (score < 0m || score > 1.0m)
            {
                return new BeaconBiometricLivenessVerdict(
                    BeaconBiometricLivenessVerdictStatus.Unavailable,
                    0m,
                    UnavailableMessage);
            }

            if (string.Equals(parsed.Status, "UNAVAILABLE", StringComparison.OrdinalIgnoreCase))
            {
                return new BeaconBiometricLivenessVerdict(
                    BeaconBiometricLivenessVerdictStatus.Unavailable,
                    0m,
                    UnavailableMessage);
            }

            decimal roundedScore = decimal.Round(score, 4);
            if (parsed.IsLive.Value && roundedScore >= _minimumScore)
            {
                return new BeaconBiometricLivenessVerdict(
                    BeaconBiometricLivenessVerdictStatus.Verified,
                    roundedScore);
            }

            return new BeaconBiometricLivenessVerdict(
                BeaconBiometricLivenessVerdictStatus.Rejected,
                roundedScore,
                "Camera liveness check did not meet anti-spoof confidence threshold.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException ex)
        {
            _logger?.LogWarning(
                ex,
                "Beacon biometric liveness verifier request timed out after {TimeoutSeconds}s.",
                (int)_timeout.TotalSeconds);
            return new BeaconBiometricLivenessVerdict(
                BeaconBiometricLivenessVerdictStatus.Unavailable,
                0m,
                UnavailableMessage);
        }
        catch (HttpRequestException ex)
        {
            _logger?.LogWarning(ex, "Beacon biometric liveness verifier request failed due to network error.");
            return new BeaconBiometricLivenessVerdict(
                BeaconBiometricLivenessVerdictStatus.Unavailable,
                0m,
                UnavailableMessage);
        }
        catch (JsonException ex)
        {
            _logger?.LogWarning(ex, "Beacon biometric liveness verifier returned malformed JSON.");
            return new BeaconBiometricLivenessVerdict(
                BeaconBiometricLivenessVerdictStatus.Unavailable,
                0m,
                UnavailableMessage);
        }
        finally
        {
            if (requestBytes is not null)
            {
                CryptographicOperations.ZeroMemory(requestBytes.AsSpan(0, requestLength));
                ArrayPool<byte>.Shared.Return(requestBytes, clearArray: false);
            }
        }
    }

    private static (byte[] Buffer, int Length) SerializeWireRequestToPooledBuffer(BeaconBiometricLivenessCheck check)
    {
        var bufferWriter = new PooledByteBufferWriter(4096);
        try
        {
            using (var writer = new Utf8JsonWriter(bufferWriter))
            {
                writer.WriteStartObject();
                writer.WriteString("subject_pseudonym", check.ParticipantKey.ToString());
                if (!string.IsNullOrWhiteSpace(check.ChallengeId))
                {
                    writer.WriteString("challenge_id", check.ChallengeId.Trim());
                }

                writer.WriteStartArray("frames");
                for (int i = 0; i < check.Frames.Count; i++)
                {
                    BeaconBiometricFrameInput frame = check.Frames[i];
                    writer.WriteStartObject();
                    writer.WriteString("media_type", frame.MediaType);
                    writer.WriteBase64String("data_base64", frame.ImageBytes.Span);
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
                writer.WriteEndObject();
                writer.Flush();
            }

            return bufferWriter.DetachBuffer();
        }
        catch
        {
            bufferWriter.Dispose();
            throw;
        }
    }

    private sealed class PooledByteBufferWriter(int initialCapacity) : IBufferWriter<byte>, IDisposable
    {
        private byte[]? _buffer = ArrayPool<byte>.Shared.Rent(initialCapacity);
        private int _written;

        public void Advance(int count)
        {
            if (count < 0 || _buffer is null || _written + count > _buffer.Length)
            {
                throw new InvalidOperationException("Invalid buffer advance.");
            }

            _written += count;
        }

        public Memory<byte> GetMemory(int sizeHint = 0)
        {
            EnsureCapacity(sizeHint);
            return _buffer.AsMemory(_written);
        }

        public Span<byte> GetSpan(int sizeHint = 0)
        {
            EnsureCapacity(sizeHint);
            return _buffer.AsSpan(_written);
        }

        public (byte[] Buffer, int Length) DetachBuffer()
        {
            byte[] detached = _buffer ?? throw new ObjectDisposedException(nameof(PooledByteBufferWriter));
            int length = _written;
            _buffer = null;
            _written = 0;
            return (detached, length);
        }

        public void Dispose()
        {
            if (_buffer is not null)
            {
                CryptographicOperations.ZeroMemory(_buffer.AsSpan(0, _written));
                ArrayPool<byte>.Shared.Return(_buffer, clearArray: false);
                _buffer = null;
                _written = 0;
            }
        }

        private void EnsureCapacity(int sizeHint)
        {
            byte[] current = _buffer ?? throw new ObjectDisposedException(nameof(PooledByteBufferWriter));
            int needed = Math.Max(sizeHint, 1);
            if (current.Length - _written >= needed)
            {
                return;
            }

            int nextSize = Math.Max(current.Length * 2, _written + needed);
            byte[] replacement = ArrayPool<byte>.Shared.Rent(nextSize);
            current.AsSpan(0, _written).CopyTo(replacement);
            CryptographicOperations.ZeroMemory(current.AsSpan(0, _written));
            ArrayPool<byte>.Shared.Return(current, clearArray: false);
            _buffer = replacement;
        }
    }
}

/// <summary>
/// Emits a structured startup warning when Beacon runs without a configured in-deployment biometric liveness endpoint.
/// </summary>
internal sealed class BeaconBiometricLivenessStartupWarningService(
    ILogger<BeaconBiometricLivenessStartupWarningService> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        logger.LogWarning(
            "Beacon biometric liveness endpoint is not configured ({PrimaryKey} / {FallbackKey}). " +
            "Participant camera liveness checks will fail closed with 503 UNAVAILABLE until an in-deployment verifier endpoint is configured or coordinator fallback is used.",
            $"{BeaconBiometricLivenessOptions.SectionName}:Endpoint",
            $"{BeaconBiometricLivenessOptions.FallbackSectionName}:Endpoint");
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

internal sealed record BeaconLivenessWireResponse(
    [property: JsonPropertyName("is_live")] bool? IsLive,
    [property: JsonPropertyName("anti_spoof_score")] decimal? AntiSpoofScore,
    [property: JsonPropertyName("status")] string? Status);

[JsonSerializable(typeof(BeaconLivenessWireResponse))]
internal sealed partial class BeaconLivenessJsonContext : JsonSerializerContext;
