using System.Collections.Generic;

using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Cadence.Kernel.Host.Composition;

/// <summary>Shared host bootstrap context passed to <see cref="IKernelHostSlice"/> and <see cref="IKernelPlatformOperatorContributor"/>.</summary>
internal sealed record KernelHostContext(
    IServiceCollection Services,
    IConfiguration Configuration,
    IHostEnvironment Environment,
    string ConnectionString,
    IReadOnlyList<string> PlatformOperators);

/// <summary>Contributes host-scoped platform operator actor identifiers to the kernel authority evaluator.</summary>
internal interface IKernelPlatformOperatorContributor
{
    /// <summary>Deterministic contribution order (lower runs first).</summary>
    int Order => 0;

    /// <summary>Returns the platform operator identifiers contributed by this slice or module.</summary>
    IEnumerable<string> GetPlatformOperators(
        IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment);
}

/// <summary>Self-registering composition slice for <c>apps/kernel-api</c>.</summary>
internal interface IKernelHostSlice
{
    /// <summary>Deterministic registration and endpoint-mapping order (lower runs first).</summary>
    int Order => 0;

    /// <summary>Registers this slice's services into DI.</summary>
    void ConfigureServices(KernelHostContext context);

    /// <summary>Maps this slice's HTTP endpoints onto <paramref name="app"/>.</summary>
    void MapEndpoints(WebApplication app)
    {
    }
}
