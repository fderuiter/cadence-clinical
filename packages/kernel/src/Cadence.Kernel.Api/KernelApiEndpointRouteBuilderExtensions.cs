using System;
using System.Collections.Generic;
using System.Linq;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Cadence.Kernel.Api;

/// <summary>
/// Minimal API surface of the Clinical Kernel (spec §2.4). Endpoint groups are added by self-registering
/// <see cref="IKernelEndpointSlice"/> implementations; every mutating endpoint goes through the kernel command
/// pipeline (K-AUTH-1).
/// </summary>
public static class KernelApiEndpointRouteBuilderExtensions
{
    /// <summary>Route prefix for all kernel endpoints.</summary>
    public const string RoutePrefix = "/api/v1/kernel";

    /// <summary>Named OpenAPI document and endpoint group name for core kernel routes.</summary>
    public const string OpenApiDocument = KernelOpenApiDocuments.Core;

    /// <summary>
    /// The host policy every kernel route requires: a signed-in caller (ADR-2516). The kernel then authorizes each
    /// object itself from the caller's grants: reads mask what the grants do not cover (ADR-2457, ADR-2471) and every
    /// command goes through the authority evaluator (K-AUTH-1), so the route needs no role permission.
    /// </summary>
    public const string SignedInCallerPolicy = "SignedInCaller";

    /// <summary>
    /// Registers every built-in <see cref="IKernelEndpointSlice"/> declared in <c>Cadence.Kernel.Api</c> into DI so
    /// hosts can map the complete Kernel API surface via <see cref="MapKernelApiSlices"/> without chaining individual
    /// <c>MapKernel*</c> calls.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The updated service collection.</returns>
    public static IServiceCollection AddKernelApiEndpointSlices(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        var sliceTypes = typeof(KernelApiEndpointRouteBuilderExtensions).Assembly
            .GetTypes()
            .Where(t => !t.IsAbstract && !t.IsInterface && typeof(IKernelEndpointSlice).IsAssignableFrom(t))
            .OrderBy(t => t.FullName, StringComparer.Ordinal);

        foreach (var sliceType in sliceTypes)
        {
            services.TryAddEnumerable(ServiceDescriptor.Singleton(typeof(IKernelEndpointSlice), sliceType));
        }

        return services;
    }

    /// <summary>
    /// Maps a kernel route group bound to the specified Kernel bounded-context OpenAPI document (defaulting to
    /// <see cref="OpenApiDocument"/>) without altering the <c>/api/v1/kernel</c> route prefix, default tag, or
    /// <see cref="SignedInCallerPolicy"/> authorization policy.
    /// </summary>
    /// <param name="endpoints">Host endpoint route builder.</param>
    /// <param name="openApiDocument">Target Kernel OpenAPI document name (see <see cref="KernelOpenApiDocuments"/>).</param>
    /// <returns>A configured <see cref="RouteGroupBuilder"/> scoped to <paramref name="openApiDocument"/>.</returns>
    public static RouteGroupBuilder MapKernelApi(
        this IEndpointRouteBuilder endpoints,
        string openApiDocument = OpenApiDocument)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentException.ThrowIfNullOrWhiteSpace(openApiDocument);

        return endpoints.MapGroup(RoutePrefix)
            .WithGroupName(openApiDocument)
            .WithTags("Kernel")
            .RequireAuthorization(SignedInCallerPolicy);
    }

    /// <summary>
    /// Resolves all DI-registered <see cref="IKernelEndpointSlice"/> implementations and maps each bounded-context
    /// slice onto a <c>/api/v1/kernel</c> route group scoped to its declared <see cref="IKernelEndpointSlice.OpenApiDocument"/>.
    /// </summary>
    /// <param name="endpoints">Host endpoint route builder.</param>
    /// <returns>The endpoint route builder for chaining.</returns>
    public static IEndpointRouteBuilder MapKernelApiSlices(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var orderedSlices = endpoints.ServiceProvider
            .GetServices<IKernelEndpointSlice>()
            .OrderBy(s => s.Order)
            .ThenBy(s => s.GetType().FullName, StringComparer.Ordinal)
            .ToArray();

        var groups = new Dictionary<string, RouteGroupBuilder>(StringComparer.Ordinal);
        foreach (var slice in orderedSlices)
        {
            if (!groups.TryGetValue(slice.OpenApiDocument, out var group))
            {
                group = endpoints.MapKernelApi(slice.OpenApiDocument);
                groups[slice.OpenApiDocument] = group;
            }

            slice.Map(group);
        }

        return endpoints;
    }
}
