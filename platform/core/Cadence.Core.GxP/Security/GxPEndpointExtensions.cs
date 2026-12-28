using System;
using System.Collections.Generic;
using System.Linq;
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

/// <summary>
/// Endpoint metadata recording that the route names a record rather than a study, and that a later filter checks the
/// caller against the record's own study.
/// </summary>
/// <param name="FilterType">The filter that checks the record.</param>
public sealed record GxPRecordScopeMetadata(Type FilterType);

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
            .AddCapabilityFilter(capability, scopeKeyResolver: null);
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
            .AddCapabilityFilter(capability, scopeKeyResolver);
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
            .AddCapabilityFilter(capability, scopeKeyResolver: null);
    }

    /// <summary>
    /// Adds <paramref name="recordFilter"/>, which must load the record the route names and refuse a caller who may not
    /// reach its study. Without it, a route that names no study needs tenant-wide authority.
    /// </summary>
    /// <param name="builder">Route handler builder.</param>
    /// <param name="recordFilter">Checks the caller against the record's own study.</param>
    public static RouteHandlerBuilder RequireGxPRecordScope(this RouteHandlerBuilder builder, IEndpointFilter recordFilter)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(recordFilter);
        return builder
            .WithMetadata(new GxPRecordScopeMetadata(recordFilter.GetType()))
            .AddEndpointFilter(recordFilter);
    }

    private static TBuilder AddCapabilityFilter<TBuilder>(
        this TBuilder builder,
        string capability,
        Func<EndpointFilterInvocationContext, string?>? scopeKeyResolver)
        where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilterFactory((route, next) =>
        {
            var filter = new GxPCapabilityEndpointFilter(
                capability,
                scopeKeyResolver,
                new GxPCapabilityScopeResolver(route.MethodInfo, route.ApplicationServices.GetService<IServiceProviderIsService>()));
            return context => filter.InvokeAsync(context, next);
        });

    private sealed class GxPCapabilityEndpointFilter(
        string capability,
        Func<EndpointFilterInvocationContext, string?>? scopeKeyResolver,
        GxPCapabilityScopeResolver requestScopes)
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

            bool authorized = await IsAuthorizedAsync(evaluator, caller, context).ConfigureAwait(false);
            if (!authorized)
            {
                return Results.Problem(
                    statusCode: StatusCodes.Status403Forbidden,
                    title: "Forbidden",
                    detail: $"Caller is not authorized for GxP capability '{capability}'.");
            }

            return await next(context).ConfigureAwait(false);
        }

        private async Task<bool> IsAuthorizedAsync(
            IGxPAuthorityEvaluator evaluator,
            GxPCallerContext caller,
            EndpointFilterInvocationContext context)
        {
            CancellationToken cancellationToken = context.HttpContext.RequestAborted;
            if (scopeKeyResolver is not null)
            {
                return await evaluator
                    .IsAuthorizedAsync(caller, capability, scopeKeyResolver(context), cancellationToken)
                    .ConfigureAwait(false);
            }

            // What the handler acts on has to be authorized by itself. When it acts on no named study, that takes
            // tenant-wide authority, unless a record filter checks the record's own study next.
            GxPRequestScopes scopes = requestScopes.Resolve(context);
            bool recordIsChecked = context.HttpContext.GetEndpoint()?.Metadata.GetMetadata<GxPRecordScopeMetadata>() is not null;
            if (recordIsChecked && scopes.All.Count == 0)
            {
                return true;
            }

            if (!recordIsChecked
                && !await evaluator.IsAuthorizedForAllAsync(caller, capability, scopes.Bound, cancellationToken).ConfigureAwait(false))
            {
                return false;
            }

            return (!recordIsChecked && scopes.All.All(scopes.Bound.Contains))
                || await evaluator.IsAuthorizedForAllAsync(caller, capability, scopes.All, cancellationToken).ConfigureAwait(false);
        }
    }
}
