using System.Collections.Generic;

using Cadence.Kernel.Api;
using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Host.Onboarding;
using Cadence.Kernel.Modules;

using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace Cadence.Kernel.Host.Composition;

/// <summary>Endpoint slice mapping trial onboarding endpoints under the core Kernel OpenAPI document.</summary>
internal sealed class TrialOnboardingEndpointSlice : IKernelEndpointSlice
{
    public string OpenApiDocument => KernelOpenApiDocuments.Core;

    public int Order => 40;

    public void Map(RouteGroupBuilder group) => group.MapTrialOnboarding();
}

/// <summary>Host slice registering tenant resolution, Keycloak onboarding, and self-service trial onboarding.</summary>
internal sealed class OnboardingHostSlice : IKernelHostSlice, IKernelPlatformOperatorContributor
{
    public int Order => 40;

    public IEnumerable<string> GetPlatformOperators(
        IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        yield return KernelAuthorityOptions.TrialOnboardingOperator.Id;
    }

    public void ConfigureServices(KernelHostContext context)
    {
        var services = context.Services;
        services.AddSingleton<IKernelTenantResolver, DirectoryTenantResolver>();
        services.AddKeycloakOnboarding(context.Configuration);
        services.AddScoped<TrialOnboardingService>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IKernelEndpointSlice, TrialOnboardingEndpointSlice>());
    }
}
