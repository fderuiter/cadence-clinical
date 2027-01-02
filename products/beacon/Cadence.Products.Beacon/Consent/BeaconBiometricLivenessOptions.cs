using System;
using System.Net;
using System.Net.Sockets;

using Cadence.Core.GxP.Security;
using Cadence.Products.Beacon.Contracts;

using Microsoft.Extensions.Configuration;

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
    public static string? Problem(Uri? endpoint, bool requireHttps = false)
    {
        if (endpoint is null || !endpoint.IsAbsoluteUri)
        {
            return "an absolute endpoint URL is required";
        }

        if (requireHttps && endpoint.Scheme != Uri.UriSchemeHttps)
        {
            return $"scheme '{endpoint.Scheme}' is not allowed outside Development/Test; https is required";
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
