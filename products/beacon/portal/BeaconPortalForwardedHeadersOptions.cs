using System;
using System.Net;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HttpOverrides;

namespace Cadence.Beacon.Portal;

/// <summary>
/// Trusted reverse-proxy configuration bound from <c>BeaconPortal:ForwardedHeaders</c> for
/// resolving real client IP addresses prior to anonymous ingress rate limiting.
/// </summary>
public sealed class BeaconPortalForwardedHeadersOptions
{
    /// <summary>Configuration section name.</summary>
    public const string SectionName = "BeaconPortal:ForwardedHeaders";

    /// <summary>Maximum number of trusted proxy hops to process (defaults to 1).</summary>
    public int ForwardLimit { get; set; } = 1;

    /// <summary>Explicit trusted proxy IP addresses permitted to supply forwarded headers.</summary>
    public string[] KnownProxies { get; set; } = [];

    /// <summary>Explicit trusted proxy CIDR networks (e.g. <c>10.0.0.0/8</c>) permitted to supply forwarded headers.</summary> // deid-ignore
    public string[] KnownNetworks { get; set; } = [];

    /// <summary>Applies this configuration fail-closed to ASP.NET Core <see cref="ForwardedHeadersOptions"/>.</summary>
    public void ApplyTo(ForwardedHeadersOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.ForwardLimit = Math.Max(1, ForwardLimit);

        // Fail-closed: clear default entries and trust only explicitly configured proxies/networks.
        options.KnownProxies.Clear();
        options.KnownIPNetworks.Clear();

        if (KnownProxies is { Length: > 0 })
        {
            foreach (string rawProxy in KnownProxies)
            {
                if (!string.IsNullOrWhiteSpace(rawProxy) && IPAddress.TryParse(rawProxy.Trim(), out IPAddress? ip))
                {
                    options.KnownProxies.Add(ip);
                }
            }
        }

        if (KnownNetworks is { Length: > 0 })
        {
            foreach (string rawNetwork in KnownNetworks)
            {
                if (!string.IsNullOrWhiteSpace(rawNetwork)
                    && System.Net.IPNetwork.TryParse(rawNetwork.Trim(), out System.Net.IPNetwork network))
                {
                    options.KnownIPNetworks.Add(network);
                }
            }
        }
    }
}
