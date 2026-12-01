using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Modules.Intelligence.Endpoints;
using Cadence.Modules.Intelligence.Inference.Providers;
using Cadence.Security.Authentication;

namespace Cadence.Modules.Intelligence.Biometrics;

/// <summary>Outcome of a server-side biometric anti-spoofing liveness check.</summary>
public enum BiometricLivenessVerdictStatus
{
    /// <summary>The verifier confirmed live facial presence at or above the anti-spoofing threshold.</summary>
    Verified,

    /// <summary>The verifier evaluated the frames and rejected liveness or anti-spoofing confidence.</summary>
    Rejected,

    /// <summary>No trusted biometric liveness verifier is configured or reachable for live camera checks.</summary>
    Unavailable,
}

/// <summary>Decoded ephemeral camera frame passed in temporary memory to <see cref="IBiometricLivenessVerifier"/>.</summary>
/// <param name="MediaType">Validated image MIME type (<c>image/png</c>, <c>image/jpeg</c>, or <c>image/webp</c>).</param>
/// <param name="Width">Decoded pixel width (&gt; 0).</param>
/// <param name="Height">Decoded pixel height (&gt; 0).</param>
/// <param name="ImageBytes">Temporary pooled image bytes, zeroed immediately after <see cref="IBiometricLivenessVerifier.VerifyAsync"/> completes.</param>
public sealed record BiometricFrameInput(
    string MediaType,
    int Width,
    int Height,
    ReadOnlyMemory<byte> ImageBytes);

/// <summary>Input to <see cref="IBiometricLivenessVerifier"/> for evaluating live camera frames.</summary>
/// <param name="SubjectPseudonym">Verified participant pseudonym.</param>
/// <param name="TenantScope">Verified tenant code.</param>
/// <param name="ChallengeId">Optional liveness challenge identifier.</param>
/// <param name="Frames">Validated ephemeral image frames.</param>
/// <param name="StudyScope">Optional clinical study scope code.</param>
/// <param name="SiteScope">Optional clinical site scope code.</param>
public sealed record BiometricLivenessCheck(
    string SubjectPseudonym,
    string TenantScope,
    string? ChallengeId,
    IReadOnlyList<BiometricFrameInput> Frames,
    LivenessScopeCode? StudyScope = null,
    LivenessScopeCode? SiteScope = null);

/// <summary>Trusted liveness verdict returned by <see cref="IBiometricLivenessVerifier"/>.</summary>
/// <param name="Status">Whether liveness was verified, rejected, or unavailable.</param>
/// <param name="AntiSpoofScore">Anti-spoofing confidence score in <c>[0.00, 1.00]</c>.</param>
public readonly record struct BiometricLivenessVerdict(
    BiometricLivenessVerdictStatus Status,
    decimal AntiSpoofScore)
{
    /// <summary>True only when <see cref="Status"/> is <see cref="BiometricLivenessVerdictStatus.Verified"/> and <see cref="AntiSpoofScore"/> meets <see cref="BiometricLivenessTokenService.MinimumAntiSpoofScore"/>.</summary>
    public bool IsVerified =>
        Status == BiometricLivenessVerdictStatus.Verified
        && AntiSpoofScore >= BiometricLivenessTokenService.MinimumAntiSpoofScore
        && AntiSpoofScore <= 1.0m;

    /// <summary>Creates a verified verdict at or above <see cref="BiometricLivenessTokenService.MinimumAntiSpoofScore"/>.</summary>
    public static BiometricLivenessVerdict Verified(decimal antiSpoofScore)
    {
        if (antiSpoofScore < BiometricLivenessTokenService.MinimumAntiSpoofScore || antiSpoofScore > 1.0m)
        {
            throw new ArgumentOutOfRangeException(
                nameof(antiSpoofScore),
                $"Verified biometric liveness verdicts require a score between {BiometricLivenessTokenService.MinimumAntiSpoofScore.ToString("0.00", CultureInfo.InvariantCulture)} and 1.00.");
        }

        return new BiometricLivenessVerdict(BiometricLivenessVerdictStatus.Verified, decimal.Round(antiSpoofScore, 4));
    }

    /// <summary>Creates a negative verdict with a clamped anti-spoofing score in <c>[0.00, 1.00]</c>.</summary>
    public static BiometricLivenessVerdict Rejected(decimal antiSpoofScore)
    {
        decimal clamped = Math.Clamp(antiSpoofScore, 0m, 1m);
        return new BiometricLivenessVerdict(BiometricLivenessVerdictStatus.Rejected, decimal.Round(clamped, 4));
    }

    /// <summary>Creates an unavailable verdict indicating live camera verification cannot be performed.</summary>
    public static BiometricLivenessVerdict Unavailable() =>
        new(BiometricLivenessVerdictStatus.Unavailable, 0m);
}

/// <summary>
/// Port that evaluates ephemeral biometric camera frames for live facial presence and anti-spoofing confidence before
/// consent evidence tokens may be issued.
/// </summary>
public interface IBiometricLivenessVerifier
{
    /// <summary>Evaluates <paramref name="check"/> and returns a trusted <see cref="BiometricLivenessVerdict"/>.</summary>
    ValueTask<BiometricLivenessVerdict> VerifyAsync(BiometricLivenessCheck check, CancellationToken cancellationToken);
}

/// <summary>Configuration under <c>Intelligence:BiometricLiveness</c> for the in-deployment anti-spoofing verifier.</summary>
public sealed class BiometricLivenessVerifierOptions
{
    /// <summary>Configuration section path.</summary>
    public const string Section = "Intelligence:BiometricLiveness";

    /// <summary>Provider identifier for the pinned <see cref="IHttpClientFactory"/> client.</summary>
    public const string ClientId = "biometric-liveness";

    /// <summary>
    /// In-deployment HTTP(S) endpoint that evaluates biometric liveness frames. Must pass <see cref="InDeploymentEndpoint"/>
    /// so raw participant camera frames never leave the deployment boundary.
    /// </summary>
    public Uri? Endpoint { get; set; }

    /// <summary>Optional bearer token sent to the internal biometric liveness verifier endpoint.</summary>
    public string? ApiKey { get; set; }

    /// <summary>Minimum anti-spoof confidence score required for a <see cref="BiometricLivenessVerdictStatus.Verified"/> verdict.</summary>
    public decimal MinimumAntiSpoofScore { get; set; } = BiometricLivenessTokenService.MinimumAntiSpoofScore;

    /// <summary>Per-request timeout in seconds for the biometric liveness verifier call.</summary>
    public int TimeoutSeconds { get; set; } = 15;
}

/// <summary>Fail-closed default verifier used when no biometric liveness backend is configured.</summary>
internal sealed class UnavailableBiometricLivenessVerifier : IBiometricLivenessVerifier
{
    public static readonly UnavailableBiometricLivenessVerifier Instance = new();

    public ValueTask<BiometricLivenessVerdict> VerifyAsync(BiometricLivenessCheck check, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(check);
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(BiometricLivenessVerdict.Unavailable());
    }
}

/// <summary>
/// Calls an operator-hosted in-deployment biometric anti-spoofing endpoint through an egress-pinned
/// <see cref="IHttpClientFactory"/> client. Network, HTTP, timeout, or schema failures fail closed as
/// <see cref="BiometricLivenessVerdictStatus.Unavailable"/> so unverified camera frames never mint tokens.
/// </summary>
internal sealed class HttpBiometricLivenessVerifier : IBiometricLivenessVerifier
{
    private readonly IHttpClientFactory _httpClients;
    private readonly Uri _endpoint;
    private readonly string? _apiKey;
    private readonly decimal _minimumScore;
    private readonly TimeSpan _timeout;

    public HttpBiometricLivenessVerifier(IHttpClientFactory httpClients, BiometricLivenessVerifierOptions options)
    {
        ArgumentNullException.ThrowIfNull(httpClients);
        ArgumentNullException.ThrowIfNull(options);
        ValidateOptions(options);

        _httpClients = httpClients;
        _endpoint = options.Endpoint!;
        _apiKey = string.IsNullOrWhiteSpace(options.ApiKey) ? null : options.ApiKey.Trim();
        _minimumScore = options.MinimumAntiSpoofScore;
        _timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
        EndpointHosts = new[] { _endpoint.IdnHost }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);
    }

    public IReadOnlySet<string> EndpointHosts { get; }

    public static void ValidateOptions(BiometricLivenessVerifierOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (InDeploymentEndpoint.Problem(options.Endpoint) is { } problem)
        {
            throw new InvalidOperationException(
                $"{BiometricLivenessVerifierOptions.Section}:{nameof(BiometricLivenessVerifierOptions.Endpoint)} must be inside the deployment: {problem}.");
        }

        if (options.MinimumAntiSpoofScore < BiometricLivenessTokenService.MinimumAntiSpoofScore || options.MinimumAntiSpoofScore > 1.0m)
        {
            throw new InvalidOperationException(
                $"{BiometricLivenessVerifierOptions.Section}:{nameof(BiometricLivenessVerifierOptions.MinimumAntiSpoofScore)} must be between {BiometricLivenessTokenService.MinimumAntiSpoofScore.ToString("0.00", CultureInfo.InvariantCulture)} and 1.00.");
        }

        if (options.TimeoutSeconds < 1 || options.TimeoutSeconds > 120)
        {
            throw new InvalidOperationException(
                $"{BiometricLivenessVerifierOptions.Section}:{nameof(BiometricLivenessVerifierOptions.TimeoutSeconds)} must be between 1 and 120 seconds.");
        }
    }

    public async ValueTask<BiometricLivenessVerdict> VerifyAsync(BiometricLivenessCheck check, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(check);
        cancellationToken.ThrowIfCancellationRequested();

        if (check.Frames.Count == 0)
        {
            return BiometricLivenessVerdict.Rejected(0.15m);
        }

        var wireFrames = new VerifierWireFrame[check.Frames.Count];
        for (int i = 0; i < check.Frames.Count; i++)
        {
            BiometricFrameInput frame = check.Frames[i];
            wireFrames[i] = new VerifierWireFrame(
                MediaType: frame.MediaType,
                Width: frame.Width,
                Height: frame.Height,
                DataBase64: Convert.ToBase64String(frame.ImageBytes.Span));
        }

        var payload = new VerifierWireRequest(
            SubjectPseudonym: check.SubjectPseudonym,
            ChallengeId: check.ChallengeId,
            Frames: wireFrames);

        string json = JsonSerializer.Serialize(payload, BiometricVerifierJsonContext.Default.VerifierWireRequest);
        using var request = new HttpRequestMessage(HttpMethod.Post, _endpoint)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        if (_apiKey is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(_timeout);

        try
        {
            var client = _httpClients.CreateClient(InferenceHttpClients.NameFor(BiometricLivenessVerifierOptions.ClientId));
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseContentRead, timeoutCts.Token);
            if (!response.IsSuccessStatusCode)
            {
                return BiometricLivenessVerdict.Unavailable();
            }

            string responseJson = await response.Content.ReadAsStringAsync(timeoutCts.Token);
            var parsed = JsonSerializer.Deserialize(responseJson, BiometricVerifierJsonContext.Default.VerifierWireResponse);
            if (parsed is null || parsed.IsLive is null || parsed.AntiSpoofScore is null)
            {
                return BiometricLivenessVerdict.Unavailable();
            }

            decimal score = parsed.AntiSpoofScore.Value;
            if (score < 0m || score > 1.0m)
            {
                return BiometricLivenessVerdict.Unavailable();
            }

            if (string.Equals(parsed.Status, "UNAVAILABLE", StringComparison.OrdinalIgnoreCase))
            {
                return BiometricLivenessVerdict.Unavailable();
            }

            if (!parsed.IsLive.Value
                || score < _minimumScore
                || string.Equals(parsed.Status, "REJECTED", StringComparison.OrdinalIgnoreCase))
            {
                return BiometricLivenessVerdict.Rejected(score);
            }

            return BiometricLivenessVerdict.Verified(score);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or JsonException)
        {
            return BiometricLivenessVerdict.Unavailable();
        }
    }
}

internal sealed record VerifierWireFrame(
    [property: JsonPropertyName("media_type")] string MediaType,
    [property: JsonPropertyName("width")] int Width,
    [property: JsonPropertyName("height")] int Height,
    [property: JsonPropertyName("data_base64")] string DataBase64);

internal sealed record VerifierWireRequest(
    [property: JsonPropertyName("subject_pseudonym")] string SubjectPseudonym,
    [property: JsonPropertyName("challenge_id")] string? ChallengeId,
    [property: JsonPropertyName("frames")] IReadOnlyList<VerifierWireFrame> Frames);

internal sealed record VerifierWireResponse(
    [property: JsonPropertyName("is_live")] bool? IsLive,
    [property: JsonPropertyName("anti_spoof_score")] decimal? AntiSpoofScore,
    [property: JsonPropertyName("status")] string? Status);

[JsonSerializable(typeof(VerifierWireRequest))]
[JsonSerializable(typeof(VerifierWireResponse))]
internal sealed partial class BiometricVerifierJsonContext : JsonSerializerContext;
