using System;
using System.Collections.Generic;
using System.Linq;

using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Kernel.Host.Composition;

/// <summary>
/// Discovers and invokes self-registering <see cref="IKernelPlatformOperatorContributor"/> and
/// <see cref="IKernelHostSlice"/> implementations in deterministic order.
/// </summary>
internal static class KernelHostCompositionExtensions
{
    private static readonly IReadOnlyList<IKernelHostSlice> BuiltInSlices = DiscoverSlices();

    /// <summary>Discovers platform operator contributors and configures all host slices.</summary>
    public static WebApplicationBuilder AddKernelHostSlices(this WebApplicationBuilder builder, string connectionString)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        var contributors = DiscoverContributors(BuiltInSlices);
        var platformOperators = contributors
            .SelectMany(c => c.GetPlatformOperators(builder.Services, builder.Configuration, builder.Environment))
            .ToArray();

        var context = new KernelHostContext(
            builder.Services,
            builder.Configuration,
            builder.Environment,
            connectionString,
            platformOperators);

        foreach (var slice in BuiltInSlices)
        {
            slice.ConfigureServices(context);
        }

        return builder;
    }

    /// <summary>Maps HTTP endpoints for all discovered <see cref="IKernelHostSlice"/> implementations.</summary>
    public static WebApplication MapKernelHostSlices(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        foreach (var slice in BuiltInSlices)
        {
            slice.MapEndpoints(app);
        }

        return app;
    }

    private static IReadOnlyList<IKernelHostSlice> DiscoverSlices() =>
        typeof(KernelHostCompositionExtensions).Assembly
            .GetTypes()
            .Where(t => !t.IsAbstract && !t.IsInterface && typeof(IKernelHostSlice).IsAssignableFrom(t))
            .Select(t => (IKernelHostSlice)Activator.CreateInstance(t)!)
            .OrderBy(s => s.Order)
            .ThenBy(s => s.GetType().FullName, StringComparer.Ordinal)
            .ToArray();

    private static IReadOnlyList<IKernelPlatformOperatorContributor> DiscoverContributors(
        IReadOnlyList<IKernelHostSlice> slices)
    {
        var sliceTypes = slices.Select(s => s.GetType()).ToHashSet();
        var standalone = typeof(KernelHostCompositionExtensions).Assembly
            .GetTypes()
            .Where(t => !t.IsAbstract
                && !t.IsInterface
                && typeof(IKernelPlatformOperatorContributor).IsAssignableFrom(t)
                && !sliceTypes.Contains(t))
            .Select(t => (IKernelPlatformOperatorContributor)Activator.CreateInstance(t)!);

        return slices.OfType<IKernelPlatformOperatorContributor>()
            .Concat(standalone)
            .OrderBy(c => c.Order)
            .ThenBy(c => c.GetType().FullName, StringComparer.Ordinal)
            .ToArray();
    }
}
