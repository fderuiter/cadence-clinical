using System;

using Cadence.Database.Tenancy;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Core.GxP.Security;

/// <summary>
/// Reusable Core GxP middleware helpers for scoping <see cref="ITenantScope"/> binding without requiring
/// product assemblies to reference <c>Cadence.Database</c> directly.
/// </summary>
public static class GxPTenantScopeMiddlewareExtensions
{
    /// <summary>
    /// Scopes explicit <see cref="ITenantScope"/> binding strictly to requests under <paramref name="pathPrefix"/>
    /// whose authenticated principal matches <paramref name="authenticationScheme"/> and carries a non-empty
    /// GUID claim named <paramref name="tenantClaimType"/>.
    /// </summary>
    /// <param name="app">Host application builder.</param>
    /// <param name="pathPrefix">Leading route segment prefix (e.g. <c>/internal/v1/beacon/participant</c>).</param>
    /// <param name="authenticationScheme">Exact authentication scheme name required on the request identity.</param>
    /// <param name="tenantClaimType">Claim type carrying the tenant GUID (defaults to <c>tenant_id</c>).</param>
    /// <returns>The configured <see cref="IApplicationBuilder"/>.</returns>
    public static IApplicationBuilder UseGxPAuthenticatedTenantScopeBinding(
        this IApplicationBuilder app,
        string pathPrefix,
        string authenticationScheme,
        string tenantClaimType = "tenant_id")
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentException.ThrowIfNullOrWhiteSpace(pathPrefix);
        ArgumentException.ThrowIfNullOrWhiteSpace(authenticationScheme);
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantClaimType);

        var prefix = new PathString(pathPrefix);
        return app.UseWhen(
            context => context.Request.Path.StartsWithSegments(prefix, StringComparison.OrdinalIgnoreCase),
            branch => branch.Use(async (context, next) =>
            {
                bool isMatchingScheme = string.Equals(
                    context.User.Identity?.AuthenticationType,
                    authenticationScheme,
                    StringComparison.Ordinal);
                string? tenantClaim = isMatchingScheme
                    ? context.User.FindFirst(tenantClaimType)?.Value
                    : null;
                ITenantScope? tenantScope = Guid.TryParse(tenantClaim, out Guid tenantGuid) && tenantGuid != Guid.Empty
                    ? context.RequestServices.GetService<ITenantScope>()
                    : null;
                using IDisposable? binding = tenantScope is not null
                    ? tenantScope.Bind(tenantGuid)
                    : null;
                await next(context).ConfigureAwait(false);
            }));
    }
}
