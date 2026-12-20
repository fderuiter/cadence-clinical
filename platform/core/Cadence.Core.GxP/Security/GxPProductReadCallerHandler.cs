using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Time;
using Cadence.Security.Authentication;
using Cadence.Security.Rbac;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Cadence.Core.GxP.Security;

/// <summary>
/// Typed <see cref="HttpRequestMessage.Options"/> keys carrying per-request GxP mutation metadata
/// to <see cref="GxPProductKernelCallerHandler"/> for inclusion in the signed <see cref="GatewayIdentity"/> payload.
/// </summary>
public static class GxPKernelRequestOptions
{
    /// <summary>
    /// Decoded 21 CFR Part 11 reason for change to sign into <c>X-Gateway-Signature</c> and emit as an
    /// RFC 8187-encoded <c>X-Change-Reason</c> header.
    /// </summary>
    public static readonly HttpRequestOptionsKey<string> ChangeReason = new("Cadence.GxP.ChangeReason");

    /// <summary>
    /// Server-verified e-signature token to sign into <c>X-Gateway-Signature</c> and emit on <c>X-Sig-Token</c>.
    /// </summary>
    public static readonly HttpRequestOptionsKey<string> SigToken = new("Cadence.GxP.SigToken");
}

/// <summary>
/// Outgoing HTTP delegating handler that propagates the verified staff caller's signed
/// <see cref="GatewayIdentity"/> headers on server-to-server GET requests.
/// </summary>
public sealed class GxPProductReadCallerHandler(
    IHttpContextAccessor httpContextAccessor,
    IOptionsMonitor<GatewayAuthenticationOptions> options,
    IGxPClock clock) : DelegatingHandler
{
    /// <inheritdoc />
    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        HttpContext? context = httpContextAccessor.HttpContext;
        string? secret = options.Get(GatewayAuthenticationHandler.SchemeName).GatewaySecret;
        if (request.Method != HttpMethod.Get
            || context?.User.Identity?.IsAuthenticated is not true
            || ClinicalScopeGuard.ResolvePrincipal(context) is not { TenantId: { Length: > 0 } } caller
            || string.IsNullOrWhiteSpace(secret))
        {
            throw new HttpRequestException("Product evidence reads require a verified staff caller and signing configuration.");
        }

        var identity = new GatewayIdentity(
            caller.UserId,
            caller.RawRoles,
            caller.AssignedSites,
            SponsorId: caller.SponsorId,
            TenantId: caller.TenantId,
            StudyIds: caller.AssignedStudies,
            TenantReadOnly: caller.TenantReadOnly,
            ProductFamilies: caller.ProductFamilies,
            TenantScoping: caller.TenantScoping);
        foreach (var (name, value) in identity.ToSignedHeaders(clock.UtcNow, GatewayIdentity.EncodeSecret(secret)))
        {
            request.Headers.TryAddWithoutValidation(name, value);
        }

        return base.SendAsync(request, cancellationToken);
    }
}

/// <summary>
/// Outgoing HTTP delegating handler that propagates the verified staff caller's signed
/// <see cref="GatewayIdentity"/> headers on server-to-server GET and POST calls to Cadence Core.
/// </summary>
public sealed class GxPProductKernelCallerHandler(
    IHttpContextAccessor httpContextAccessor,
    IOptionsMonitor<GatewayAuthenticationOptions> options,
    IGxPClock clock) : DelegatingHandler
{
    /// <inheritdoc />
    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        HttpContext? context = httpContextAccessor.HttpContext;
        string? secret = options.Get(GatewayAuthenticationHandler.SchemeName).GatewaySecret;
        if ((request.Method != HttpMethod.Get && request.Method != HttpMethod.Post)
            || context?.User.Identity?.IsAuthenticated is not true
            || ClinicalScopeGuard.ResolvePrincipal(context) is not { TenantId: { Length: > 0 } } caller
            || string.IsNullOrWhiteSpace(secret))
        {
            throw new HttpRequestException("Core kernel calls require a verified staff caller and signing configuration.");
        }

        string? changeReason = ExtractChangeReason(request);
        string? sigToken = ExtractSigToken(request);
        StripGatewaySignedHeaders(request);

        var identity = new GatewayIdentity(
            caller.UserId,
            caller.RawRoles,
            caller.AssignedSites,
            SponsorId: caller.SponsorId,
            TenantId: caller.TenantId,
            ChangeReason: changeReason,
            StudyIds: caller.AssignedStudies,
            SigToken: sigToken,
            TenantReadOnly: caller.TenantReadOnly,
            ProductFamilies: caller.ProductFamilies,
            TenantScoping: caller.TenantScoping);
        foreach (var (name, value) in identity.ToSignedHeaders(clock.UtcNow, GatewayIdentity.EncodeSecret(secret)))
        {
            request.Headers.TryAddWithoutValidation(name, value);
        }

        return base.SendAsync(request, cancellationToken);
    }

    private static string? ExtractChangeReason(HttpRequestMessage request)
    {
        if (request.Options.TryGetValue(GxPKernelRequestOptions.ChangeReason, out string? optionReason)
            && !string.IsNullOrWhiteSpace(optionReason))
        {
            return optionReason.Trim();
        }

        if (!request.Headers.TryGetValues(GatewayHeaders.ChangeReason, out IEnumerable<string>? values))
        {
            return null;
        }

        string? raw = values.FirstOrDefault(static v => !string.IsNullOrWhiteSpace(v));
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        if (!ChangeReasonHeader.TryDecode(raw, out string? decoded))
        {
            throw new HttpRequestException("X-Change-Reason header is not a valid RFC 8187 UTF-8 value.");
        }

        return string.IsNullOrWhiteSpace(decoded) ? null : decoded.Trim();
    }

    private static string? ExtractSigToken(HttpRequestMessage request)
    {
        if (request.Options.TryGetValue(GxPKernelRequestOptions.SigToken, out string? optionSigToken)
            && !string.IsNullOrWhiteSpace(optionSigToken))
        {
            return optionSigToken.Trim();
        }

        if (!request.Headers.TryGetValues(GatewayHeaders.SigToken, out IEnumerable<string>? values))
        {
            return null;
        }

        string? raw = values.FirstOrDefault(static v => !string.IsNullOrWhiteSpace(v));
        return string.IsNullOrWhiteSpace(raw) ? null : raw.Trim();
    }

    private static void StripGatewaySignedHeaders(HttpRequestMessage request)
    {
        foreach (string headerName in GatewayHeaders.GatewayAsserted)
        {
            request.Headers.Remove(headerName);
        }

        request.Headers.Remove(GatewayHeaders.ChangeReason);
        request.Headers.Remove(GatewayHeaders.SigToken);
    }
}

/// <summary>
/// HTTP client builder extensions for attaching shared GxP server-to-server caller propagation handlers.
/// </summary>
public static class GxPProductHttpClientExtensions
{
    /// <summary>
    /// Registers <see cref="GxPProductReadCallerHandler"/> as a transient service and attaches it to
    /// <paramref name="builder"/> so outgoing evidence reads carry the verified staff caller's signed headers.
    /// </summary>
    /// <param name="builder">The HTTP client builder to configure.</param>
    /// <returns>The configured <see cref="IHttpClientBuilder"/>.</returns>
    public static IHttpClientBuilder AddGxPProductReadCallerHandler(this IHttpClientBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.TryAddTransient<GxPProductReadCallerHandler>();
        return builder.AddHttpMessageHandler<GxPProductReadCallerHandler>();
    }

    /// <summary>
    /// Registers <see cref="GxPProductKernelCallerHandler"/> as a transient service and attaches it to
    /// <paramref name="builder"/> so outgoing Core GET/POST lock calls carry the verified staff caller's signed headers.
    /// </summary>
    /// <param name="builder">The HTTP client builder to configure.</param>
    /// <returns>The configured <see cref="IHttpClientBuilder"/>.</returns>
    public static IHttpClientBuilder AddGxPProductKernelCallerHandler(this IHttpClientBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.TryAddTransient<GxPProductKernelCallerHandler>();
        return builder.AddHttpMessageHandler<GxPProductKernelCallerHandler>();
    }
}
