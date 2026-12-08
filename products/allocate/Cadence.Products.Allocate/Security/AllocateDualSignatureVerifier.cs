using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Cadence.Core.GxP.Time;

using Microsoft.Extensions.Configuration;

namespace Cadence.Products.Allocate.Security;

/// <summary>
/// Thread-safe single-use replay store for dual-signer CGT step-up signature tokens.
/// </summary>
public sealed class AllocateDualSignatureReplayStore
{
    private readonly ConcurrentDictionary<string, DateTimeOffset> _consumed = new(StringComparer.Ordinal);
    private readonly object _batchLock = new();

    public bool TryConsumeBatch(IReadOnlyList<(string TokenId, DateTimeOffset RetainUntil)> entries, DateTimeOffset nowUtc)
    {
        lock (_batchLock)
        {
            foreach ((string tokenId, DateTimeOffset _) in entries)
            {
                if (_consumed.TryGetValue(tokenId, out DateTimeOffset retainUntil) && retainUntil >= nowUtc)
                {
                    return false;
                }
            }

            foreach ((string tokenId, DateTimeOffset retainUntil) in entries)
            {
                _consumed[tokenId] = retainUntil;
            }

            return true;
        }
    }
}

/// <summary>
/// Validates dual-witness and dual-verifier v3 HS256 step-up signature tokens using <see cref="HMACSHA256"/>
/// without cross-referencing internal security assemblies.
/// </summary>
public sealed class AllocateDualSignatureVerifier(
    AllocateDualSignatureReplayStore replayStore,
    IConfiguration configuration,
    IGxPClock clock)
{
    public const string ReauthenticationRequired = "REAUTHENTICATION_REQUIRED";

    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan ClockSkew = TimeSpan.FromSeconds(5);
    private static readonly HashSet<string> AuditorRoles = new(StringComparer.OrdinalIgnoreCase)
    {
        "auditor", "inspector", "regulatory_inspector", "qa_auditor", "read_only_auditor",
    };

    private readonly AllocateDualSignatureReplayStore _replayStore = replayStore ?? throw new ArgumentNullException(nameof(replayStore));
    private readonly IConfiguration _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
    private readonly IGxPClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));

    public void VerifyAndConsumeDual(
        string? primaryToken,
        string expectedPrimaryUserId,
        string? secondaryToken,
        string expectedSecondaryUserId,
        string expectedAction,
        string expectedSemanticAction,
        string? expectedBatchId)
    {
        if (string.IsNullOrWhiteSpace(expectedPrimaryUserId)
            || string.IsNullOrWhiteSpace(expectedSecondaryUserId)
            || string.Equals(expectedPrimaryUserId.Trim(), expectedSecondaryUserId.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException(ReauthenticationRequired);
        }

        string? secret = _configuration["GATEWAY_SECRET"] ?? _configuration["Security:GatewaySecret"];
        if (string.IsNullOrWhiteSpace(secret))
        {
            throw new UnauthorizedAccessException(ReauthenticationRequired);
        }

        byte[] secretBytes = Encoding.UTF8.GetBytes(secret);
        DateTimeOffset now = _clock.UtcNow;

        (string primaryJti, DateTimeOffset primaryRetain) = ValidateBound(
            primaryToken, expectedPrimaryUserId, expectedAction, expectedSemanticAction, expectedBatchId, secretBytes, now);
        (string secondaryJti, DateTimeOffset secondaryRetain) = ValidateBound(
            secondaryToken, expectedSecondaryUserId, expectedAction, expectedSemanticAction, expectedBatchId, secretBytes, now);

        if (string.Equals(primaryJti, secondaryJti, StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException(ReauthenticationRequired);
        }

        if (!_replayStore.TryConsumeBatch([(primaryJti, primaryRetain), (secondaryJti, secondaryRetain)], now))
        {
            throw new UnauthorizedAccessException(ReauthenticationRequired);
        }
    }

    private static (string Jti, DateTimeOffset RetainUntil) ValidateBound(
        string? jwt,
        string expectedUserId,
        string expectedAction,
        string expectedSemanticAction,
        string? expectedBatchId,
        byte[] secret,
        DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(jwt))
        {
            throw new UnauthorizedAccessException(ReauthenticationRequired);
        }

        string[] parts = jwt.Split('.');
        if (parts.Length != 3)
        {
            throw new UnauthorizedAccessException(ReauthenticationRequired);
        }

        byte[] signature = DecodeBase64Url(parts[2]);
        byte[] expectedSig = HMACSHA256.HashData(secret, Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}"));
        if (!CryptographicOperations.FixedTimeEquals(signature, expectedSig))
        {
            throw new UnauthorizedAccessException(ReauthenticationRequired);
        }

        using var headerDoc = JsonDocument.Parse(DecodeBase64Url(parts[0]));
        if (!headerDoc.RootElement.TryGetProperty("alg", out JsonElement algEl)
            || !string.Equals(algEl.GetString(), "HS256", StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException(ReauthenticationRequired);
        }

        using var doc = JsonDocument.Parse(DecodeBase64Url(parts[1]));
        JsonElement root = doc.RootElement;

        string? sub = GetString(root, "sub");
        string? jti = GetString(root, "jti");
        string? ver = GetString(root, "sig_ver");
        string? action = GetString(root, "action");
        string? semanticAction = GetString(root, "semantic_action");
        string? batchId = GetString(root, "batch_id");

        if (!string.Equals(sub, expectedUserId, StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(jti)
            || !string.Equals(ver, "v3", StringComparison.Ordinal)
            || !string.Equals(action, expectedAction, StringComparison.Ordinal)
            || !string.Equals(semanticAction, expectedSemanticAction, StringComparison.Ordinal)
            || (expectedBatchId is not null && !string.Equals(batchId, expectedBatchId, StringComparison.Ordinal)))
        {
            throw new UnauthorizedAccessException(ReauthenticationRequired);
        }

        if (HasAuditorRole(root))
        {
            throw new UnauthorizedAccessException(ReauthenticationRequired);
        }

        if (!TryGetUnixTime(root, "iat", out DateTimeOffset iat)
            || !TryGetUnixTime(root, "exp", out DateTimeOffset exp))
        {
            throw new UnauthorizedAccessException(ReauthenticationRequired);
        }

        DateTimeOffset nbf = TryGetUnixTime(root, "nbf", out DateTimeOffset parsedNbf) ? parsedNbf : iat;
        if (exp <= iat || (exp - iat) > Lifetime || now < iat - ClockSkew || now < nbf - ClockSkew || now >= exp + ClockSkew)
        {
            throw new UnauthorizedAccessException(ReauthenticationRequired);
        }

        return (jti, exp + ClockSkew);
    }

    private static bool HasAuditorRole(JsonElement root)
    {
        if (!root.TryGetProperty("roles", out JsonElement rolesEl))
        {
            return false;
        }

        if (rolesEl.ValueKind == JsonValueKind.String)
        {
            return IsAuditor(rolesEl.GetString());
        }

        if (rolesEl.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in rolesEl.EnumerateArray())
            {
                if (IsAuditor(item.GetString()))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool IsAuditor(string? role) =>
        !string.IsNullOrWhiteSpace(role)
        && (AuditorRoles.Contains(role.Trim()) || AuditorRoles.Contains(role.Trim().Replace(' ', '_')));

    private static string? GetString(JsonElement root, string name) =>
        root.TryGetProperty(name, out JsonElement el) && el.ValueKind == JsonValueKind.String ? el.GetString() : null;

    private static bool TryGetUnixTime(JsonElement root, string name, out DateTimeOffset value)
    {
        value = default;
        if (!root.TryGetProperty(name, out JsonElement el) || !el.TryGetInt64(out long seconds))
        {
            return false;
        }

        value = DateTimeOffset.FromUnixTimeSeconds(seconds);
        return true;
    }

    private static byte[] DecodeBase64Url(string input)
    {
        string padded = input.Replace('-', '+').Replace('_', '/');
        switch (padded.Length % 4)
        {
            case 2: padded += "=="; break;
            case 3: padded += "="; break;
        }

        try
        {
            return Convert.FromBase64String(padded);
        }
        catch (FormatException ex)
        {
            throw new UnauthorizedAccessException(ReauthenticationRequired, ex);
        }
    }
}
