using System;
using System.Buffers;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Security;
using Cadence.Products.Beacon.Contracts;

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Cadence.Products.Beacon.Consent;

/// <summary>
/// Self-contained in-deployment HTTP <see cref="IBeaconBiometricLivenessEvaluator"/> calling an operator-hosted
/// anti-spoofing verifier over a non-redirecting <see cref="IHttpClientFactory"/> client.
/// Fails closed (<see cref="BeaconBiometricLivenessVerdictStatus.Unavailable"/>) on network, timeout,
/// non-2xx HTTP, invalid JSON, or out-of-range score responses; never logs or persists raw camera frames.
/// </summary>
public sealed class HttpBeaconBiometricLivenessEvaluator : IBeaconBiometricLivenessEvaluator
{
    /// <summary>Maximum allowed HTTP response body size (64 KiB) read from the in-deployment liveness verifier.</summary>
    public const int MaxResponseBytes = 65_536;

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
        ILogger<HttpBeaconBiometricLivenessEvaluator>? logger = null,
        bool requireHttps = false)
    {
        ArgumentNullException.ThrowIfNull(httpClientFactory);
        ArgumentNullException.ThrowIfNull(options);
        ValidateOptions(options, requireHttps);

        _httpClientFactory = httpClientFactory;
        _endpoint = options.Endpoint!;
        _apiKey = string.IsNullOrWhiteSpace(options.ApiKey) ? null : options.ApiKey.Trim();
        _minimumScore = options.MinimumAntiSpoofScore;
        _timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
        _logger = logger;
    }

    /// <summary>Validates endpoint boundary, transport scheme, threshold range, and timeout bounds eagerly.</summary>
    public static void ValidateOptions(BeaconBiometricLivenessOptions options, bool requireHttps = false)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (BeaconInDeploymentEndpoint.Problem(options.Endpoint, requireHttps) is { } problem)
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
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token)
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

            if (response.Content.Headers.ContentLength is > MaxResponseBytes)
            {
                _logger?.LogWarning(
                    "Beacon biometric liveness verifier response Content-Length {ContentLength} exceeded {MaxResponseBytes} bytes.",
                    response.Content.Headers.ContentLength.Value,
                    MaxResponseBytes);
                return new BeaconBiometricLivenessVerdict(
                    BeaconBiometricLivenessVerdictStatus.Unavailable,
                    0m,
                    UnavailableMessage);
            }

            string? responseJson = await ReadBoundedResponseStringAsync(response.Content, timeoutCts.Token)
                .ConfigureAwait(false);
            if (responseJson is null)
            {
                _logger?.LogWarning(
                    "Beacon biometric liveness verifier response exceeded {MaxResponseBytes} bytes.",
                    MaxResponseBytes);
                return new BeaconBiometricLivenessVerdict(
                    BeaconBiometricLivenessVerdictStatus.Unavailable,
                    0m,
                    UnavailableMessage);
            }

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

            decimal roundedScore = decimal.Round(score, 4);
            string? normalizedStatus = string.IsNullOrWhiteSpace(parsed.Status) ? null : parsed.Status.Trim();

            if (string.Equals(normalizedStatus, "REJECTED", StringComparison.OrdinalIgnoreCase))
            {
                return new BeaconBiometricLivenessVerdict(
                    BeaconBiometricLivenessVerdictStatus.Rejected,
                    roundedScore,
                    "Camera liveness check was rejected by the biometric verifier.");
            }

            if (string.Equals(normalizedStatus, "UNAVAILABLE", StringComparison.OrdinalIgnoreCase)
                || (normalizedStatus is not null
                    && !string.Equals(normalizedStatus, "VERIFIED", StringComparison.OrdinalIgnoreCase)))
            {
                return new BeaconBiometricLivenessVerdict(
                    BeaconBiometricLivenessVerdictStatus.Unavailable,
                    0m,
                    UnavailableMessage);
            }

            if (parsed.IsLive.Value && score >= _minimumScore)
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

    private static async Task<string?> ReadBoundedResponseStringAsync(HttpContent content, CancellationToken ct)
    {
        await using Stream stream = await content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        byte[] buffer = ArrayPool<byte>.Shared.Rent(MaxResponseBytes + 1);
        try
        {
            int totalRead = 0;
            while (totalRead <= MaxResponseBytes)
            {
                int read = await stream
                    .ReadAsync(buffer.AsMemory(totalRead, MaxResponseBytes + 1 - totalRead), ct)
                    .ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                totalRead += read;
            }

            if (totalRead > MaxResponseBytes)
            {
                return null;
            }

            return Encoding.UTF8.GetString(buffer, 0, totalRead);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer, clearArray: false);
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
