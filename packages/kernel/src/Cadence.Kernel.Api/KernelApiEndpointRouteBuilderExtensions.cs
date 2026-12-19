using System;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Cadence.Kernel.Api;

/// <summary>
/// Minimal API surface of the Clinical Kernel (spec §2.4). Endpoint groups are added by the slices that introduce
/// their commands; every mutating endpoint goes through the kernel command pipeline (K-AUTH-1).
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
}
