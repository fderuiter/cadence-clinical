using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Time;
using Cadence.Security.Authentication;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Cadence.Apps.Gateway;

/// <summary>
/// Stateless HTTP-backed <see cref="IRefreshTokenFamilyService"/> that delegates refresh-token family
/// issuance, atomic rotation, reuse-triggered revocation, and actor revocation to the Clinical Kernel
/// control plane (<c>/api/v1/kernel/authority/refresh-families*</c>) under a strict 1-second timeout
/// and fail-closed semantics (CORE-NFR-703). Holds zero in-memory refresh token state.
/// </summary>
public sealed class KernelRefreshTokenFamilyService(
    IHttpClientFactory httpClientFactory,
    IOptions<GatewaySigningOptions> signingOptions,
    IAuthorityFreshnessService authorityFreshness,
    IClock clock,
    ILogger<KernelRefreshTokenFamilyService>? logger = null) : IRefreshTokenFamilyService
{
    public const string RefreshFamiliesEndpointPath = "/api/v1/kernel/authority/refresh-families";
    public const string RotateEndpointPath = "/api/v1/kernel/authority/refresh-families/rotate";
    public const string RevokeFamilyEndpointPath = "/api/v1/kernel/authority/refresh-families/revoke";
    public const string RevokeActorEndpointPath = "/api/v1/kernel/authority/refresh-families/revoke-actor";

    private const string TokenPrefix = "cadr1.";
    private const string FamilyPrefix = "rfam.";
    private readonly ILogger<KernelRefreshTokenFamilyService> _logger = logger ?? NullLogger<KernelRefreshTokenFamilyService>.Instance;

    public RefreshTokenPair IssueFamily(RefreshTokenFamilyIssueRequest request) =>
        IssueFamilyAsync(request).AsTask().GetAwaiter().GetResult();

    public async ValueTask<RefreshTokenPair> IssueFamilyAsync(
        RefreshTokenFamilyIssueRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.ActorId) || string.IsNullOrWhiteSpace(request.TenantCode))
        {
            throw new ArgumentException("ActorId and TenantCode are required to issue a refresh family.");
        }

        string tenant = request.TenantCode.Trim();
        string actor = request.ActorId.Trim();
        DateTimeOffset now = clock.UtcNow;
        string familyId = EncodeFamilyId(tenant);
        string sessionId = string.IsNullOrWhiteSpace(request.SessionId) ? familyId : request.SessionId.Trim();
        DateTimeOffset authAt = request.AuthenticatedAt.ToUniversalTime();

        DateTimeOffset refreshExpiresAt = now.Add(RefreshTokenFamilyService.MaxRefreshTokenLifetime);
        if (request.IsPrivileged)
        {
            DateTimeOffset privilegedCeiling = authAt.Add(GatewaySessionPolicyMiddleware.MaxPrivilegedSessionDuration);
            if (privilegedCeiling < refreshExpiresAt)
            {
                refreshExpiresAt = privilegedCeiling;
            }
        }

        DateTimeOffset accessExpiresAt = now.Add(GatewaySessionPolicyMiddleware.MaxAccessTokenLifetime);
        if (request.IsPrivileged)
        {
            DateTimeOffset absoluteCeiling = authAt.Add(GatewaySessionPolicyMiddleware.MaxPrivilegedSessionDuration);
            if (absoluteCeiling < accessExpiresAt)
            {
                accessExpiresAt = absoluteCeiling;
            }
        }

        string rawToken = MintRawToken(tenant);
        string tokenHash = HmacSigner.ComputeSha256Hash(rawToken);

        byte[] secretBytes = signingOptions.Value.GetSecretBytes();
        if (secretBytes.Length == 0)
        {
            throw new InvalidOperationException("Gateway signing secret is not configured.");
        }

        HttpClient client = httpClientFactory.CreateClient(GatewayAuthorityFreshnessService.HttpClientName);
        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, RefreshFamiliesEndpointPath)
        {
            Content = JsonContent.Create(new
            {
                family_id = familyId,
                actor_id = actor,
                client_id = request.ClientId?.Trim() ?? string.Empty,
                session_id = sessionId,
                is_privileged = request.IsPrivileged,
                has_mfa = request.HasMfa,
                authenticated_at = authAt,
                last_activity_at = now,
                expires_at = refreshExpiresAt,
                access_token_expires_at = accessExpiresAt,
                initial_token_hash = tokenHash,
            }),
        };
        KernelSessionActivityTracker.SignProbeRequest(httpRequest, tenant, now, secretBytes);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(GatewayAuthorityFreshnessService.FreshnessBound);

        using HttpResponseMessage response = await client
            .SendAsync(httpRequest, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        return new RefreshTokenPair(rawToken, familyId, 1, accessExpiresAt, refreshExpiresAt);
    }

    public async ValueTask<RefreshTokenRotationResult> RotateAsync(
        string refreshToken,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            return Denied(StatusCodes.Status401Unauthorized, "INVALID_REFRESH_TOKEN", "Refresh token is required.");
        }

        string trimmed = refreshToken.Trim();
        if (!TryDecodeTenantFromToken(trimmed, out string tenant))
        {
            return Denied(StatusCodes.Status401Unauthorized, "INVALID_REFRESH_TOKEN", "Refresh token is unknown or invalid.");
        }

        byte[] secretBytes = signingOptions.Value.GetSecretBytes();
        if (secretBytes.Length == 0)
        {
            return Denied(StatusCodes.Status503ServiceUnavailable, "K.Authority.RefreshControlUnavailable", "Gateway signing secret is not configured.");
        }

        DateTimeOffset now = clock.UtcNow;
        string presentedHash = HmacSigner.ComputeSha256Hash(trimmed);
        string replacementToken = DeriveReplacementToken(tenant, trimmed, secretBytes);
        string replacementHash = HmacSigner.ComputeSha256Hash(replacementToken);

        try
        {
            HttpClient client = httpClientFactory.CreateClient(GatewayAuthorityFreshnessService.HttpClientName);
            using var httpRequest = new HttpRequestMessage(HttpMethod.Post, RotateEndpointPath)
            {
                Content = JsonContent.Create(new
                {
                    presented_token_hash = presentedHash,
                    replacement_token_hash = replacementHash,
                    now,
                }),
            };
            KernelSessionActivityTracker.SignProbeRequest(httpRequest, tenant, now, secretBytes);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(GatewayAuthorityFreshnessService.FreshnessBound);

            using HttpResponseMessage response = await client
                .SendAsync(httpRequest, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return Denied(
                    StatusCodes.Status503ServiceUnavailable,
                    "K.Authority.RefreshControlUnavailable",
                    "Kernel refresh control plane could not confirm rotation within the 1-second bound.");
            }

            RotateResponseDto? dto = await response.Content
                .ReadFromJsonAsync<RotateResponseDto>(cancellationToken: timeoutCts.Token)
                .ConfigureAwait(false);
            if (dto is null)
            {
                return Denied(
                    StatusCodes.Status503ServiceUnavailable,
                    "K.Authority.RefreshControlMalformed",
                    "Kernel refresh control plane returned a malformed response.");
            }

            if (!dto.Succeeded)
            {
                if (!string.IsNullOrWhiteSpace(dto.ActorId)
                    && (string.Equals(dto.ErrorCode, "REFRESH_FAMILY_REVOKED", StringComparison.Ordinal)
                        || dto.StatusCode == StatusCodes.Status403Forbidden))
                {
                    authorityFreshness.RecordRevocation(tenant, dto.ActorId, dto.SessionId, now, dto.ErrorCode ?? "REFRESH_FAMILY_REVOKED");
                }

                return new RefreshTokenRotationResult(
                    Succeeded: false,
                    StatusCode: dto.StatusCode == 0 ? StatusCodes.Status401Unauthorized : dto.StatusCode,
                    ErrorCode: dto.ErrorCode,
                    ErrorDetail: dto.ErrorDetail);
            }

            var pair = new RefreshTokenPair(
                replacementToken,
                dto.FamilyId ?? string.Empty,
                dto.Generation,
                dto.AccessTokenExpiresAt ?? now.Add(GatewaySessionPolicyMiddleware.MaxAccessTokenLifetime),
                dto.RefreshTokenExpiresAt ?? now.Add(RefreshTokenFamilyService.MaxRefreshTokenLifetime));

            return new RefreshTokenRotationResult(true, StatusCodes.Status200OK, Pair: pair);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or InvalidOperationException or System.Text.Json.JsonException)
        {
            _logger.LogWarning(ex, "Kernel refresh rotation failed; failing closed.");
            return Denied(
                StatusCodes.Status503ServiceUnavailable,
                "K.Authority.RefreshControlUnavailable",
                "Kernel refresh control plane could not confirm rotation within the 1-second bound.");
        }
    }

    public bool RevokeFamily(string familyId, string reason) =>
        RevokeFamilyAsync(familyId, reason).AsTask().GetAwaiter().GetResult();

    public async ValueTask<bool> RevokeFamilyAsync(string familyId, string reason, CancellationToken cancellationToken = default)
    {
        if (!TryDecodeTenantFromFamilyId(familyId, out string tenant))
        {
            return false;
        }

        RevokeResponseDto? dto = await PostRevokeFamilyAsync(tenant, familyId, expectedActorId: null, reason, revokedBy: "gateway", cancellationToken)
            .ConfigureAwait(false);
        return dto is { Revoked: true };
    }

    public bool RevokeFamilyForCaller(string familyId, string tenantId, string actorId, string reason) =>
        RevokeFamilyForCallerAsync(familyId, tenantId, actorId, reason).AsTask().GetAwaiter().GetResult();

    public async ValueTask<bool> RevokeFamilyForCallerAsync(
        string familyId,
        string tenantId,
        string actorId,
        string reason,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(familyId) || string.IsNullOrWhiteSpace(tenantId) || string.IsNullOrWhiteSpace(actorId))
        {
            return false;
        }

        RevokeResponseDto? dto = await PostRevokeFamilyAsync(tenantId.Trim(), familyId.Trim(), actorId.Trim(), reason, actorId.Trim(), cancellationToken)
            .ConfigureAwait(false);
        if (dto is { Revoked: true })
        {
            authorityFreshness.Evict(tenantId, actorId);
            return true;
        }

        return false;
    }

    public int RevokeActor(string tenantId, string actorId, string reason) =>
        RevokeActorAsync(tenantId, actorId, reason).AsTask().GetAwaiter().GetResult();

    public async ValueTask<int> RevokeActorAsync(
        string tenantId,
        string actorId,
        string reason,
        string? sessionId = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(tenantId) || string.IsNullOrWhiteSpace(actorId))
        {
            return 0;
        }

        string normTenant = tenantId.Trim();
        string normActor = actorId.Trim();
        DateTimeOffset now = clock.UtcNow;

        authorityFreshness.RecordRevocation(normTenant, normActor, sessionId, now, reason);

        byte[] secretBytes = signingOptions.Value.GetSecretBytes();
        if (secretBytes.Length == 0)
        {
            throw new InvalidOperationException("Gateway signing secret is not configured.");
        }

        HttpClient client = httpClientFactory.CreateClient(GatewayAuthorityFreshnessService.HttpClientName);
        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, RevokeActorEndpointPath)
        {
            Content = JsonContent.Create(new
            {
                actor_id = normActor,
                session_id = string.IsNullOrWhiteSpace(sessionId) ? null : sessionId.Trim(),
                revoked_at = now,
                reason = string.IsNullOrWhiteSpace(reason) ? "USER_LOGOUT" : reason.Trim(),
                revoked_by = normActor,
            }),
        };
        KernelSessionActivityTracker.SignProbeRequest(httpRequest, normTenant, now, secretBytes);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(GatewayAuthorityFreshnessService.FreshnessBound);

        using HttpResponseMessage response = await client
            .SendAsync(httpRequest, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        RevokeResponseDto? dto = await response.Content
            .ReadFromJsonAsync<RevokeResponseDto>(cancellationToken: timeoutCts.Token)
            .ConfigureAwait(false);
        return dto?.RevokedFamilyCount ?? 0;
    }

    public bool IsFamilyRevoked(string familyId) =>
        IsFamilyRevokedAsync(familyId).AsTask().GetAwaiter().GetResult();

    public async ValueTask<bool> IsFamilyRevokedAsync(string familyId, CancellationToken cancellationToken = default)
    {
        if (!TryDecodeTenantFromFamilyId(familyId, out string tenant))
        {
            return false;
        }

        byte[] secretBytes = signingOptions.Value.GetSecretBytes();
        if (secretBytes.Length == 0)
        {
            return true;
        }

        HttpClient client = httpClientFactory.CreateClient(GatewayAuthorityFreshnessService.HttpClientName);
        string url = $"{RefreshFamiliesEndpointPath}/{Uri.EscapeDataString(familyId.Trim())}/status";
        using var httpRequest = new HttpRequestMessage(HttpMethod.Get, url);
        KernelSessionActivityTracker.SignProbeRequest(httpRequest, tenant, clock.UtcNow, secretBytes);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(GatewayAuthorityFreshnessService.FreshnessBound);

        using HttpResponseMessage response = await client
            .SendAsync(httpRequest, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token)
            .ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return true;
        }

        FamilyStatusDto? dto = await response.Content
            .ReadFromJsonAsync<FamilyStatusDto>(cancellationToken: timeoutCts.Token)
            .ConfigureAwait(false);
        return dto?.IsRevoked ?? true;
    }

    private async Task<RevokeResponseDto?> PostRevokeFamilyAsync(
        string tenant,
        string familyId,
        string? expectedActorId,
        string reason,
        string revokedBy,
        CancellationToken cancellationToken)
    {
        byte[] secretBytes = signingOptions.Value.GetSecretBytes();
        if (secretBytes.Length == 0)
        {
            return null;
        }

        DateTimeOffset now = clock.UtcNow;
        HttpClient client = httpClientFactory.CreateClient(GatewayAuthorityFreshnessService.HttpClientName);
        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, RevokeFamilyEndpointPath)
        {
            Content = JsonContent.Create(new
            {
                family_id = familyId.Trim(),
                expected_actor_id = expectedActorId,
                revoked_at = now,
                reason = string.IsNullOrWhiteSpace(reason) ? "USER_REVOKED" : reason.Trim(),
                revoked_by = revokedBy,
            }),
        };
        KernelSessionActivityTracker.SignProbeRequest(httpRequest, tenant, now, secretBytes);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(GatewayAuthorityFreshnessService.FreshnessBound);

        using HttpResponseMessage response = await client
            .SendAsync(httpRequest, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token)
            .ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        RevokeResponseDto? dto = await response.Content
            .ReadFromJsonAsync<RevokeResponseDto>(cancellationToken: timeoutCts.Token)
            .ConfigureAwait(false);
        if (dto is { Revoked: true } && !string.IsNullOrWhiteSpace(dto.ActorId))
        {
            authorityFreshness.RecordRevocation(tenant, dto.ActorId, dto.SessionId, now, reason);
        }

        return dto;
    }

    internal static string MintRawToken(string tenantId)
    {
        string encodedTenant = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(tenantId.Trim()));
        string entropy = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        return $"{TokenPrefix}{encodedTenant}.{entropy}";
    }

    internal static string DeriveReplacementToken(string tenantId, string presentedToken, byte[] secretBytes)
    {
        string encodedTenant = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(tenantId.Trim()));
        byte[] input = Encoding.UTF8.GetBytes($"cadence:rt-rotate:v1:{presentedToken}");
        byte[] mac = HMACSHA256.HashData(secretBytes, input);
        return $"{TokenPrefix}{encodedTenant}.{Convert.ToHexStringLower(mac)}";
    }

    internal static string EncodeFamilyId(string tenantId)
    {
        string encodedTenant = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(tenantId.Trim()));
        return $"{FamilyPrefix}{encodedTenant}.{Guid.NewGuid():N}";
    }

    internal static bool TryDecodeTenantFromToken(string token, out string tenantId) =>
        TryDecodeTenant(token, TokenPrefix, out tenantId);

    internal static bool TryDecodeTenantFromFamilyId(string familyId, out string tenantId) =>
        TryDecodeTenant(familyId, FamilyPrefix, out tenantId);

    private static bool TryDecodeTenant(string value, string prefix, out string tenantId)
    {
        tenantId = string.Empty;
        if (string.IsNullOrWhiteSpace(value) || !value.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        int secondDot = value.IndexOf('.', prefix.Length);
        if (secondDot <= prefix.Length)
        {
            return false;
        }

        try
        {
            string segment = value[prefix.Length..secondDot];
            tenantId = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(segment));
            return !string.IsNullOrWhiteSpace(tenantId);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static RefreshTokenRotationResult Denied(int statusCode, string code, string detail) =>
        new(false, statusCode, code, detail);

    private sealed record RotateResponseDto(
        [property: JsonPropertyName("succeeded")] bool Succeeded,
        [property: JsonPropertyName("status_code")] int StatusCode,
        [property: JsonPropertyName("error_code")] string? ErrorCode,
        [property: JsonPropertyName("error_detail")] string? ErrorDetail,
        [property: JsonPropertyName("family_id")] string? FamilyId,
        [property: JsonPropertyName("actor_id")] string? ActorId,
        [property: JsonPropertyName("client_id")] string? ClientId,
        [property: JsonPropertyName("session_id")] string? SessionId,
        [property: JsonPropertyName("generation")] int Generation,
        [property: JsonPropertyName("access_token_expires_at")] DateTimeOffset? AccessTokenExpiresAt,
        [property: JsonPropertyName("refresh_token_expires_at")] DateTimeOffset? RefreshTokenExpiresAt);

    private sealed record RevokeResponseDto(
        [property: JsonPropertyName("revoked")] bool Revoked,
        [property: JsonPropertyName("revoked_family_count")] int RevokedFamilyCount,
        [property: JsonPropertyName("audit_entry_id")] Guid? AuditEntryId,
        [property: JsonPropertyName("revoked_at")] DateTimeOffset RevokedAt,
        [property: JsonPropertyName("actor_id")] string? ActorId = null,
        [property: JsonPropertyName("session_id")] string? SessionId = null);

    private sealed record FamilyStatusDto(
        [property: JsonPropertyName("family_id")] string FamilyId,
        [property: JsonPropertyName("is_revoked")] bool IsRevoked);
}
