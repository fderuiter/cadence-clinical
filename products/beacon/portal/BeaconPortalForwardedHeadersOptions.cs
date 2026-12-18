using System;
using System.Net;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;

namespace Cadence.Beacon.Portal;

/// <summary>
/// Trusted reverse-proxy configuration bound from <c>CADENCE_TRUSTED_PROXIES</c> and
/// <c>BeaconPortal:ForwardedHeaders</c> for resolving real client IP addresses prior to
/// anonymous ingress rate limiting.
/// </summary>
public sealed class BeaconPortalForwardedHeadersOptions
{
    /// <summary>Configuration section name.</summary>
    public const string SectionName = "BeaconPortal:ForwardedHeaders";

    /// <summary>
    /// Standard deployment environment variable listing comma-separated trusted proxy IP addresses
    /// or CIDR ranges (matching <c>CadenceHttpHardening.TrustedProxiesKey</c>).
    /// </summary>
    public const string TrustedProxiesKey = "CADENCE_TRUSTED_PROXIES";

    /// <summary>
    /// Optional maximum number of trusted proxy hops to process. When <see langword="null"/>,
    /// walks back through every trusted proxy hop to the first untrusted address.
    /// </summary>
    public int? ForwardLimit { get; set; }

    /// <summary>
    /// Comma-separated trusted proxy IP addresses or CIDR ranges (typically bound from
    /// <see cref="TrustedProxiesKey"/>).
    /// </summary>
    public string? TrustedProxies { get; set; }

    /// <summary>Explicit trusted proxy IP addresses permitted to supply forwarded headers.</summary>
    public string[] KnownProxies { get; set; } = [];

    /// <summary>Explicit trusted proxy CIDR networks (e.g. <c>10.0.0.0/8</c>) permitted to supply forwarded headers.</summary> // deid-ignore
    public string[] KnownNetworks { get; set; } = [];

    /// <summary>
    /// Binds <see cref="BeaconPortalForwardedHeadersOptions"/> from <see cref="SectionName"/> and
    /// <see cref="TrustedProxiesKey"/>.
    /// </summary>
    public static BeaconPortalForwardedHeadersOptions FromConfiguration(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        BeaconPortalForwardedHeadersOptions config = new();
        configuration.GetSection(SectionName).Bind(config);

        if (string.IsNullOrWhiteSpace(config.TrustedProxies))
        {
            config.TrustedProxies = configuration[TrustedProxiesKey];
        }

        return config;
    }

    /// <summary>
    /// Validates all configured proxy entries eagerly so malformed addresses or CIDR ranges fail
    /// startup instead of being dropped silently.
    /// </summary>
    public void Validate() => ApplyTo(new ForwardedHeadersOptions());

    /// <summary>
    /// Applies this configuration to ASP.NET Core <see cref="ForwardedHeadersOptions"/>.
    /// Loopback proxies remain trusted (matching <c>CadenceHttpHardening</c>); any malformed entry
    /// throws <see cref="InvalidOperationException"/> so misconfigurations fail startup.
    /// </summary>
    public void ApplyTo(ForwardedHeadersOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (ForwardLimit is <= 0)
        {
            throw new InvalidOperationException(
                $"{SectionName}:ForwardLimit must be greater than zero when specified (got {ForwardLimit}).");
        }

        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.ForwardLimit = ForwardLimit;

        if (!string.IsNullOrWhiteSpace(TrustedProxies))
        {
            foreach (string entry in TrustedProxies.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (entry.Contains('/', StringComparison.Ordinal)
                    && System.Net.IPNetwork.TryParse(entry, out System.Net.IPNetwork network))
                {
                    options.KnownIPNetworks.Add(network);
                }
                else if (IPAddress.TryParse(entry, out IPAddress? ip))
                {
                    options.KnownProxies.Add(ip);
                }
                else
                {
                    throw new InvalidOperationException(
                        $"{TrustedProxiesKey} entry '{entry}' is not an IP address or a CIDR range (for example 10.0.0.0/8)."); // deid-ignore
                }
            }
        }

        if (KnownProxies is { Length: > 0 })
        {
            foreach (string rawProxy in KnownProxies)
            {
                string entry = rawProxy?.Trim() ?? string.Empty;
                if (entry.Length == 0 || !IPAddress.TryParse(entry, out IPAddress? ip))
                {
                    throw new InvalidOperationException(
                        $"{SectionName}:KnownProxies entry '{rawProxy}' is not a valid IP address.");
                }

                options.KnownProxies.Add(ip);
            }
        }

        if (KnownNetworks is { Length: > 0 })
        {
            foreach (string rawNetwork in KnownNetworks)
            {
                string entry = rawNetwork?.Trim() ?? string.Empty;
                if (entry.Length == 0
                    || !entry.Contains('/', StringComparison.Ordinal)
                    || !System.Net.IPNetwork.TryParse(entry, out System.Net.IPNetwork network))
                {
                    throw new InvalidOperationException(
                        $"{SectionName}:KnownNetworks entry '{rawNetwork}' is not a valid CIDR range (for example 10.0.0.0/8)."); // deid-ignore
                }

                options.KnownIPNetworks.Add(network);
            }
        }
    }
}
