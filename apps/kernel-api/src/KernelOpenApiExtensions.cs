using System;

using Cadence.Kernel.Api;
using Cadence.Telemetry;

using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Kernel.Host;

/// <summary>
/// OpenAPI document registration extensions for <c>Cadence.Kernel.Host</c> mirroring
/// <c>PlatformCoreCompositionExtensions.AddCadencePlatformOpenApiDocuments</c>.
/// </summary>
internal static class KernelOpenApiExtensions
{
    /// <summary>
    /// Registers the 8 bounded-context OpenAPI documents owned by <c>Cadence.Kernel.Host</c>
    /// (<c>kernel</c> with <c>includeUngrouped: true</c> plus the 7 isolated <c>kernel_*</c> domain documents),
    /// preserving OpenAPI 3.1.1 and <see cref="KernelWireTypesOpenApiTransformer"/> across all documents.
    /// </summary>
    /// <param name="services">Host service collection.</param>
    /// <returns>The configured <see cref="IServiceCollection"/>.</returns>
    public static IServiceCollection AddCadenceKernelOpenApiDocuments(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        foreach (KernelOpenApiDocumentDescriptor descriptor in KernelOpenApiDocuments.All)
        {
            services.AddCadenceOpenApiDocument(descriptor.DocumentName, includeUngrouped: descriptor.IncludeUngrouped);
        }

        return services;
    }
}
