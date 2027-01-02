using System;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;

namespace Cadence.Telemetry;

/// <summary>
/// Builds and applies uniform HTTP security headers (<c>Content-Security-Policy</c>,
/// <c>X-Frame-Options</c>, <c>X-Content-Type-Options</c>, <c>Referrer-Policy</c>, and
/// <c>Permissions-Policy</c>) across Cadence Gateway and Platform hosts (<c>WORK-NFR-715</c>).
/// </summary>
public static class CadenceSecurityHeaders
{
    public const string ContentSecurityPolicyHeader = "Content-Security-Policy";
    public const string XFrameOptionsHeader = "X-Frame-Options";
    public const string XFrameOptionsValue = "DENY";
    public const string XContentTypeOptionsHeader = "X-Content-Type-Options";
    public const string XContentTypeOptionsValue = "nosniff";
    public const string ReferrerPolicyHeader = "Referrer-Policy";
    public const string ReferrerPolicyValue = "strict-origin-when-cross-origin";
    public const string PermissionsPolicyHeader = "Permissions-Policy";
    public const string PermissionsPolicyValue = "camera=(), microphone=(), geolocation=()";

    /// <summary>
    /// Validates and normalizes <see cref="CadenceHttpHardening.CspOidcOriginKey"/> into an
    /// <c>http(s)://host[:port]</c> origin without path, query, fragment, or userinfo.
    /// </summary>
    public static string? NormalizeCspOidcOrigin(string? configuredOrigin)
    {
        if (string.IsNullOrWhiteSpace(configuredOrigin))
        {
            return null;
        }

        string trimmed = configuredOrigin.Trim();
        if (Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri)
            && (string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                || string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            && string.IsNullOrEmpty(uri.UserInfo)
            && string.IsNullOrEmpty(uri.Query)
            && string.IsNullOrEmpty(uri.Fragment)
            && (string.IsNullOrEmpty(uri.AbsolutePath) || uri.AbsolutePath == "/"))
        {
            return $"{uri.Scheme.ToLowerInvariant()}://{uri.Authority}";
        }

        throw new InvalidOperationException(
            $"{CadenceHttpHardening.CspOidcOriginKey} value '{configuredOrigin}' must be an absolute http(s) origin without path, query, or fragment (for example https://sso.example.org).");
    }

    /// <summary>
    /// Builds the HTTP <c>Content-Security-Policy</c> header value for the given host environment
    /// and optional OIDC origin. Production and non-Development environments emit strict
    /// <c>style-src 'self'</c> with zero <c>'unsafe-inline'</c>.
    /// </summary>
    public static string BuildContentSecurityPolicy(IHostEnvironment environment, string? oidcOrigin = null)
    {
        ArgumentNullException.ThrowIfNull(environment);

        string? normalizedOrigin = NormalizeCspOidcOrigin(oidcOrigin);
        string styleSrc = environment.IsDevelopment() ? "'self' 'unsafe-inline'" : "'self'";
        string connectSrc = normalizedOrigin is not null ? $"'self' {normalizedOrigin}" : "'self'";
        string frameSrc = normalizedOrigin is not null ? $"'self' {normalizedOrigin}" : "'self'";

        return string.Join(
            "; ",
            "default-src 'self'",
            "frame-ancestors 'none'",
            "object-src 'none'",
            "base-uri 'self'",
            "form-action 'self'",
            "script-src 'self'",
            $"style-src {styleSrc}",
            $"connect-src {connectSrc}",
            $"frame-src {frameSrc}");
    }

    /// <summary>
    /// Applies the standard Cadence HTTP security headers to <paramref name="headers"/> when not already present.
    /// </summary>
    public static void ApplyTo(IHeaderDictionary headers, string contentSecurityPolicy)
    {
        ArgumentNullException.ThrowIfNull(headers);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentSecurityPolicy);

        headers.TryAdd(ContentSecurityPolicyHeader, contentSecurityPolicy);
        headers.TryAdd(XFrameOptionsHeader, XFrameOptionsValue);
        headers.TryAdd(XContentTypeOptionsHeader, XContentTypeOptionsValue);
        headers.TryAdd(ReferrerPolicyHeader, ReferrerPolicyValue);
        headers.TryAdd(PermissionsPolicyHeader, PermissionsPolicyValue);
    }
}
