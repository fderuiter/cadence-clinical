using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Database.Tenancy;
using Cadence.Security.DependencyInjection;
using Cadence.Security.Rbac;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Core.GxP.Security;

/// <summary>Endpoint metadata recording the GxP capability enforced by <c>RequireGxPCapability</c> (K-AUTH-1).</summary>
/// <param name="Capability">Required GxP capability token.</param>
public sealed record GxPCapabilityMetadata(string Capability);

/// <summary>Endpoint filter extensions enforcing fail-closed GxP capability checks on Minimal API routes.</summary>
public static class GxPEndpointExtensions
{
    /// <summary>Requires the caller to be authenticated, tenant-scoped, and authorized for <paramref name="capability"/>.</summary>
    /// <param name="builder">Route handler builder.</param>
    /// <param name="capability">Required GxP capability token.</param>
    public static RouteHandlerBuilder RequireGxPCapability(this RouteHandlerBuilder builder, string capability)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(capability);
        return builder
            .RequireTenantScope()
            .WithMetadata(new GxPCapabilityMetadata(capability))
            .AddEndpointFilter(new GxPCapabilityEndpointFilter(capability, scopeKeyResolver: null));
    }

    /// <summary>Requires the caller to be authenticated, tenant-scoped, and authorized for <paramref name="capability"/> within the resolved scope.</summary>
    /// <param name="builder">Route handler builder.</param>
    /// <param name="capability">Required GxP capability token.</param>
    /// <param name="scopeKeyResolver">Resolves the target study or site scope key from the invocation context.</param>
    public static RouteHandlerBuilder RequireGxPCapability(
        this RouteHandlerBuilder builder,
        string capability,
        Func<EndpointFilterInvocationContext, string?> scopeKeyResolver)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(capability);
        ArgumentNullException.ThrowIfNull(scopeKeyResolver);
        return builder
            .RequireTenantScope()
            .WithMetadata(new GxPCapabilityMetadata(capability))
            .AddEndpointFilter(new GxPCapabilityEndpointFilter(capability, scopeKeyResolver));
    }

    /// <summary>Requires all routes in <paramref name="group"/> to be authenticated, tenant-scoped, and authorized for <paramref name="capability"/>.</summary>
    /// <param name="group">Route group builder.</param>
    /// <param name="capability">Required GxP capability token.</param>
    public static RouteGroupBuilder RequireGxPCapability(this RouteGroupBuilder group, string capability)
    {
        ArgumentNullException.ThrowIfNull(group);
        ArgumentException.ThrowIfNullOrWhiteSpace(capability);
        return group
            .RequireTenantScope()
            .WithMetadata(new GxPCapabilityMetadata(capability))
            .AddEndpointFilter(new GxPCapabilityEndpointFilter(capability, scopeKeyResolver: null));
    }

    private sealed class GxPCapabilityEndpointFilter(
        string capability,
        Func<EndpointFilterInvocationContext, string?>? scopeKeyResolver) : IEndpointFilter
    {
        public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
        {
            if (ClinicalScopeGuard.ResolvePrincipal(context.HttpContext) is not null
                && context.HttpContext.RequestServices.GetService<ICurrentTenantAccessor>() is { } tenantAccessor
                && await tenantAccessor.GetCurrentTenantIdAsync(context.HttpContext.RequestAborted).ConfigureAwait(false) is null)
            {
                return Results.Problem(
                    statusCode: StatusCodes.Status403Forbidden,
                    title: "Forbidden",
                    detail: "Caller does not carry an active tenant scope.");
            }

            var scopeGuard = context.HttpContext.RequestServices.GetRequiredService<IGxPScopeGuard>();
            var evaluator = context.HttpContext.RequestServices.GetRequiredService<IGxPAuthorityEvaluator>();
            GxPCallerContext caller = scopeGuard.ResolveCaller(context.HttpContext);
            if (string.IsNullOrWhiteSpace(caller.ActorId))
            {
                return Results.StatusCode(StatusCodes.Status401Unauthorized);
            }

            if (caller.TenantId.IsEmpty)
            {
                return Results.Problem(
                    statusCode: StatusCodes.Status403Forbidden,
                    title: "Forbidden",
                    detail: "Caller does not carry an active tenant scope.");
            }

            IReadOnlyList<string> scopeKeys = ResolveScopeKeys(context);
            bool authorized = await IsAuthorizedForScopesAsync(
                evaluator,
                caller,
                scopeKeys,
                context.HttpContext.RequestAborted).ConfigureAwait(false);
            if (!authorized)
            {
                return Results.Problem(
                    statusCode: StatusCodes.Status403Forbidden,
                    title: "Forbidden",
                    detail: $"Caller is not authorized for GxP capability '{capability}'.");
            }

            return await next(context).ConfigureAwait(false);
        }

        private IReadOnlyList<string> ResolveScopeKeys(EndpointFilterInvocationContext context)
        {
            if (scopeKeyResolver is not null)
            {
                string? explicitScope = scopeKeyResolver(context);
                return string.IsNullOrWhiteSpace(explicitScope) ? [] : [explicitScope.Trim()];
            }

            return GxPCapabilityScopeResolver.ResolveScopeKeys(context);
        }

        private async Task<bool> IsAuthorizedForScopesAsync(
            IGxPAuthorityEvaluator evaluator,
            GxPCallerContext caller,
            IReadOnlyList<string> scopeKeys,
            CancellationToken cancellationToken)
        {
            if (scopeKeys.Count == 0)
            {
                return await evaluator
                    .IsAuthorizedAsync(caller, capability, scopeKey: null, cancellationToken)
                    .ConfigureAwait(false);
            }

            if (scopeKeys.Count == 1)
            {
                return await evaluator
                    .IsAuthorizedAsync(caller, capability, scopeKeys[0], cancellationToken)
                    .ConfigureAwait(false);
            }

            foreach (string scopeKey in scopeKeys)
            {
                if (await evaluator.IsAuthorizedAsync(caller, capability, scopeKey, cancellationToken).ConfigureAwait(false))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
