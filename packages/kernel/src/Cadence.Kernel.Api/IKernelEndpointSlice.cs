using Microsoft.AspNetCore.Routing;

namespace Cadence.Kernel.Api;

/// <summary>
/// Self-registering minimal-API endpoint slice mapped under <see cref="KernelApiEndpointRouteBuilderExtensions.RoutePrefix"/>
/// and bound to a specific Kernel bounded-context OpenAPI document (see <see cref="KernelOpenApiDocuments"/>).
/// </summary>
public interface IKernelEndpointSlice
{
    /// <summary>Target Kernel OpenAPI document name (see <see cref="KernelOpenApiDocuments"/>).</summary>
    string OpenApiDocument { get; }

    /// <summary>Deterministic registration order (lower runs first).</summary>
    int Order => 0;

    /// <summary>Maps this slice's endpoints onto the pre-configured <paramref name="group"/>.</summary>
    /// <param name="group">The <c>/api/v1/kernel</c> route group scoped to <see cref="OpenApiDocument"/>.</param>
    void Map(RouteGroupBuilder group);
}
