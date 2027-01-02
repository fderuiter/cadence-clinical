using System;
using System.Net.Http;

using Cadence.Core.GxP.Capabilities;
using Cadence.Core.GxP.Execution;
using Cadence.Core.GxP.Security;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace Cadence.Platform.Host.Capabilities;

/// <summary>
/// Registers typed HTTP client bridges to the remote Clinical Kernel service when
/// <c>KERNEL_SERVICE_URL</c> is configured on <c>Cadence.Platform.Host</c>.
/// </summary>
internal sealed class KernelHttpBridgesHostCapabilityRegistrar : ICoreGxPHostCapabilityRegistrar
{
    public int Order => 200;

    public void RegisterServices(
        IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        if (!Uri.TryCreate(configuration["KERNEL_SERVICE_URL"], UriKind.Absolute, out Uri? kernelAddress)
            || kernelAddress.Scheme is not ("http" or "https")
            || kernelAddress.UserInfo.Length != 0)
        {
            return;
        }

        services.AddHttpClient<IGxPClinicalWriteLock, KernelClinicalWriteLock>(client => client.BaseAddress = kernelAddress)
            .ConfigurePrimaryHttpMessageHandler(static () => new HttpClientHandler { AllowAutoRedirect = false })
            .AddGxPProductReadCallerHandler();
        services.AddHttpClient<IGxPKernelLockClient, KernelLockClient>(client => client.BaseAddress = kernelAddress)
            .ConfigurePrimaryHttpMessageHandler(static () => new HttpClientHandler { AllowAutoRedirect = false })
            .AddGxPProductKernelCallerHandler();
        services.AddHttpClient<IGxPAuthorityMutationPort, HttpKernelTrustAuthorityBridge>(client => client.BaseAddress = kernelAddress)
            .ConfigurePrimaryHttpMessageHandler(static () => new HttpClientHandler { AllowAutoRedirect = false })
            .AddGxPProductKernelCallerHandler();
        services.AddHttpClient<IGxPIdentityResidencyPort, HttpKernelIdentityResidencyPort>(client => client.BaseAddress = kernelAddress)
            .ConfigurePrimaryHttpMessageHandler(static () => new HttpClientHandler { AllowAutoRedirect = false })
            .AddGxPProductReadCallerHandler();
        services.Replace(ServiceDescriptor.Singleton<IGxPEnrollmentService, RemoteKernelEnrollmentUnavailableService>());
    }
}
