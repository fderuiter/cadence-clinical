using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Security.Authentication;
using Cadence.Security.DependencyInjection;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Cadence.Core.GxP.Security;

/// <summary>Shared security configuration constants exposed to GxP product modules without direct <c>Cadence.Security</c> coupling.</summary>
public static class GxPAttestationConstants
{
    /// <summary>Configuration key for the staff gateway signing secret.</summary>
    public const string GatewaySecretConfigurationKey = CadenceSecurityServiceCollectionExtensions.GatewaySecretConfigurationKey;

    /// <summary>Prefix prepended when recording single-use biometric liveness token IDs in the replay store.</summary>
    public const string LivenessUseStoreKeyPrefix = BiometricLivenessTokenService.UseStoreKeyPrefix;

    /// <summary>Minimum anti-spoof confidence score required for biometric liveness acceptance.</summary>
    public const decimal MinimumLivenessAntiSpoofScore = BiometricLivenessTokenService.MinimumAntiSpoofScore;

    /// <summary>Biometric liveness token mode for live camera anti-spoof verification.</summary>
    public const string CameraLivenessMode = BiometricLivenessTokenService.CameraMode;

    /// <summary>Biometric liveness token mode for authorized staff coordinator fallback attestation.</summary>
    public const string CoordinatorFallbackLivenessMode = BiometricLivenessTokenService.CoordinatorFallbackMode;

    /// <summary>Allowed clock skew for single-use attestation tokens.</summary>
    public static readonly TimeSpan ClockSkew = SigTokenVerifier.ClockSkew;

    /// <summary>Maximum lifetime for biometric liveness attestation tokens (15 minutes).</summary>
    public static readonly TimeSpan LivenessMaxLifetime = BiometricLivenessTokenService.MaxLifetime;

    /// <summary>Allowed clock skew for biometric liveness tokens.</summary>
    public static readonly TimeSpan LivenessClockSkew = BiometricLivenessTokenService.ClockSkew;
}

/// <summary>Durable single-use token replay-prevention store abstraction for GxP product modules.</summary>
public interface IGxPSingleUseTokenStore
{
    /// <summary>Records the first use of <paramref name="tokenId"/> until <paramref name="retainUntil"/>; returns false on replay.</summary>
    Task<bool> TryRecordFirstUseAsync(
        string tokenId,
        DateTimeOffset retainUntil,
        CancellationToken cancellationToken = default);

    /// <summary>Atomically records the first use of a batch of single-use token IDs; returns false if any token was already consumed.</summary>
    Task<bool> TryRecordFirstUseBatchAsync(
        IReadOnlyList<(string TokenId, DateTimeOffset RetainUntil)> uses,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Records the first use of <paramref name="tokenId"/> in the transaction open on <paramref name="context"/>, so the
    /// use commits or rolls back with that write; returns false on replay. A concurrent use of the same token waits for
    /// the open transaction to end.
    /// </summary>
    /// <remarks>
    /// After a false result the caller must roll back if it recorded another token in the same write. A process-local
    /// store can't join a transaction and records the use at once.
    /// </remarks>
    /// <exception cref="InvalidOperationException"><paramref name="context"/> is relational and has no open transaction.</exception>
    Task<bool> TryRecordFirstUseInWriteAsync(
        DbContext context,
        string tokenId,
        DateTimeOffset retainUntil,
        CancellationToken cancellationToken = default);
}

/// <summary>Verified biometric liveness token claims returned to GxP product modules.</summary>
public sealed record GxPBiometricLivenessClaims(
    string SubjectPseudonym,
    decimal AntiSpoofScore,
    string TenantScope,
    string? StudyScope,
    string? SiteScope,
    string Jti,
    long ExpiresAtUnix,
    string Mode = GxPAttestationConstants.CameraLivenessMode,
    string IssuerId = "");

/// <summary>Issued biometric liveness attestation token with expiry timestamp and unique token identifier.</summary>
public sealed record GxPBiometricLivenessIssuedToken(
    string Token,
    DateTimeOffset ExpiresAtUtc,
    string Jti = "");

/// <summary>Verifies HMAC-SHA256 signed biometric liveness tokens for GxP product modules.</summary>
public interface IGxPBiometricLivenessVerifier
{
    /// <summary>
    /// Verifies <paramref name="token"/> against the configured biometric liveness HMAC secret and expected participant/tenant/study/site scopes.
    /// </summary>
    bool TryVerify(
        string token,
        string expectedSubject,
        string expectedTenant,
        string expectedStudy,
        string expectedSite,
        DateTimeOffset now,
        out GxPBiometricLivenessClaims? claims,
        out string? error);
}

/// <summary>Issues HMAC-SHA256 signed, single-use, 15-minute biometric liveness tokens for GxP product modules.</summary>
public interface IGxPBiometricLivenessIssuer
{
    /// <summary>
    /// Issues a time-bounded biometric liveness attestation token bound to participant, tenant, study, and site scopes.
    /// </summary>
    bool TryIssue(
        string subjectPseudonym,
        decimal antiSpoofScore,
        string tenantId,
        string issuerId,
        string studyId,
        string siteId,
        DateTimeOffset now,
        out GxPBiometricLivenessIssuedToken? issuedToken,
        out string? error,
        string mode = GxPAttestationConstants.CameraLivenessMode);
}

/// <summary>Adapter delegating <see cref="IGxPSingleUseTokenStore"/> to <see cref="ISigTokenUseStore"/>.</summary>
public sealed class SigTokenUseStoreGxPAdapter(ISigTokenUseStore inner) : IGxPSingleUseTokenStore
{
    private readonly ISigTokenUseStore _inner = inner ?? throw new ArgumentNullException(nameof(inner));

    /// <inheritdoc />
    public Task<bool> TryRecordFirstUseAsync(
        string tokenId,
        DateTimeOffset retainUntil,
        CancellationToken cancellationToken = default) =>
        _inner.TryRecordFirstUseAsync(tokenId, retainUntil, cancellationToken);

    /// <inheritdoc />
    public Task<bool> TryRecordFirstUseBatchAsync(
        IReadOnlyList<(string TokenId, DateTimeOffset RetainUntil)> uses,
        CancellationToken cancellationToken = default) =>
        _inner.TryRecordFirstUseBatchAsync(uses, cancellationToken);

    /// <inheritdoc />
    public Task<bool> TryRecordFirstUseInWriteAsync(
        DbContext context,
        string tokenId,
        DateTimeOffset retainUntil,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!context.Database.IsRelational())
        {
            return _inner.TryRecordFirstUseAsync(tokenId, retainUntil, cancellationToken);
        }

        IDbContextTransaction transaction = context.Database.CurrentTransaction
            ?? throw new InvalidOperationException("Recording a token use with a write requires that write's open transaction.");
        return _inner.TryRecordFirstUseInTransactionAsync(
            context.Database.GetDbConnection(),
            transaction.GetDbTransaction(),
            tokenId,
            retainUntil,
            cancellationToken);
    }
}

/// <summary>Adapter delegating <see cref="IGxPBiometricLivenessVerifier"/> to <see cref="BiometricLivenessTokenService"/>.</summary>
public sealed class BiometricLivenessGxPVerifier(IOptions<BiometricLivenessOptions> options) : IGxPBiometricLivenessVerifier
{
    private readonly IOptions<BiometricLivenessOptions> _options = options ?? throw new ArgumentNullException(nameof(options));

    /// <inheritdoc />
    public bool TryVerify(
        string token,
        string expectedSubject,
        string expectedTenant,
        string expectedStudy,
        string expectedSite,
        DateTimeOffset now,
        out GxPBiometricLivenessClaims? claims,
        out string? error)
    {
        claims = null;
        byte[] secret = _options.Value.DecodeKey();
        if (secret.Length == 0)
        {
            error = "Biometric liveness signing key is not configured.";
            return false;
        }

        if (!BiometricLivenessTokenService.VerifyToken(
            token,
            expectedSubject,
            out BiometricLivenessTokenData? data,
            secret,
            now,
            expectedTenantId: expectedTenant,
            expectedStudyId: expectedStudy,
            expectedSiteId: expectedSite) || data is null)
        {
            error = "Biometric liveness token failed verification.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(data.StudyScope)
            || !string.Equals(data.StudyScope, expectedStudy, StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(data.SiteScope)
            || !string.Equals(data.SiteScope, expectedSite, StringComparison.OrdinalIgnoreCase))
        {
            error = "Biometric liveness token is missing required study or site scope binding.";
            return false;
        }

        claims = new GxPBiometricLivenessClaims(
            data.SubjectPseudonym,
            data.AntiSpoofScore,
            data.TenantScope,
            data.StudyScope,
            data.SiteScope,
            data.Jti,
            data.ExpiresAtUnix,
            data.Mode,
            data.IssuerId);
        error = null;
        return true;
    }
}

/// <summary>Adapter delegating <see cref="IGxPBiometricLivenessIssuer"/> to <see cref="BiometricLivenessTokenService"/>.</summary>
public sealed class BiometricLivenessGxPIssuer(IOptions<BiometricLivenessOptions> options) : IGxPBiometricLivenessIssuer
{
    private readonly IOptions<BiometricLivenessOptions> _options = options ?? throw new ArgumentNullException(nameof(options));

    /// <inheritdoc />
    public bool TryIssue(
        string subjectPseudonym,
        decimal antiSpoofScore,
        string tenantId,
        string issuerId,
        string studyId,
        string siteId,
        DateTimeOffset now,
        out GxPBiometricLivenessIssuedToken? issuedToken,
        out string? error,
        string mode = GxPAttestationConstants.CameraLivenessMode)
    {
        issuedToken = null;
        byte[] secret = _options.Value.DecodeKey();
        if (secret.Length == 0)
        {
            error = "Biometric liveness signing key is not configured.";
            return false;
        }

        string normalizedMode = string.IsNullOrWhiteSpace(mode)
            ? BiometricLivenessTokenService.CameraMode
            : mode.Trim();
        if (!string.Equals(normalizedMode, BiometricLivenessTokenService.CameraMode, StringComparison.Ordinal)
            && !string.Equals(normalizedMode, BiometricLivenessTokenService.CoordinatorFallbackMode, StringComparison.Ordinal))
        {
            error = $"Unsupported biometric liveness mode '{normalizedMode}'.";
            return false;
        }

        DateTimeOffset expiresAt = now.Add(BiometricLivenessTokenService.MaxLifetime);
        string token = BiometricLivenessTokenService.IssueToken(
            subjectPseudonym: subjectPseudonym,
            antiSpoofScore: antiSpoofScore,
            isLive: true,
            mode: normalizedMode,
            secret: secret,
            now: now,
            lifetime: BiometricLivenessTokenService.MaxLifetime,
            tenantId: tenantId,
            issuerId: issuerId,
            studyId: studyId,
            siteId: siteId);

        string jti = string.Empty;
        if (BiometricLivenessTokenService.VerifyToken(
                token,
                subjectPseudonym,
                out BiometricLivenessTokenData? issuedData,
                secret,
                now,
                expectedTenantId: tenantId,
                expectedStudyId: studyId,
                expectedSiteId: siteId)
            && issuedData is not null)
        {
            jti = issuedData.Jti;
        }

        issuedToken = new GxPBiometricLivenessIssuedToken(token, expiresAt, jti);
        error = null;
        return true;
    }
}

/// <summary>Dependency injection registration for GxP attestation primitives.</summary>
public static class GxPAttestationServiceCollectionExtensions
{
    /// <summary>Registers <see cref="IGxPBiometricLivenessVerifier"/>, <see cref="IGxPBiometricLivenessIssuer"/>, and <see cref="IGxPSingleUseTokenStore"/> backed by <c>Cadence.Security</c>.</summary>
    public static IServiceCollection AddGxPBiometricLiveness(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddCadenceBiometricLiveness();
        services.TryAddSingleton<IGxPBiometricLivenessVerifier, BiometricLivenessGxPVerifier>();
        services.TryAddSingleton<IGxPBiometricLivenessIssuer, BiometricLivenessGxPIssuer>();
        services.TryAddSingleton<IGxPSingleUseTokenStore, SigTokenUseStoreGxPAdapter>();
        return services;
    }
}
