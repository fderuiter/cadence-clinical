using System;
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
