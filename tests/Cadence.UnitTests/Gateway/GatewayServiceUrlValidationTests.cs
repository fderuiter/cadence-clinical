using System;
using System.Linq;

using Cadence.Testing;
using Cadence.Testing.Security;
using Cadence.Topology;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

using Yarp.ReverseProxy.Configuration;

namespace Cadence.UnitTests.Gateway;

/// <summary>
/// Checks that the gateway fails closed when a mandatory <see cref="ServiceTier.CoreHost"/> address is missing
/// outside Development or when any configured service address is not an absolute http(s) URL, while cleanly
/// omitting unconfigured <see cref="ServiceTier.LegacyTransitional"/> services outside Development.
/// </summary>
public sealed class GatewayServiceUrlValidationTests
{
    [Fact]
    [Trait("Category", "GxP_IQ")]
    [GxPRequirement("PRD-SYS-190")]
    public void HostStartup_OutsideDevelopment_WithoutServiceUrls_FailsFast()
    {
        using var gateway = CreateGateway(host => host
            .UseEnvironment("Production")
            .UseSetting("CADENCE_ALLOWED_HOSTS", "localhost"));

        Action start = () => gateway.CreateClient();

        start.Should().Throw<InvalidOperationException>().WithMessage("*_SERVICE_URL must be set*");
    }

    [Theory]
    [InlineData("KERNEL_SERVICE_URL", "PLATFORM_HOST_SERVICE_URL")]
    [InlineData("PLATFORM_HOST_SERVICE_URL", "KERNEL_SERVICE_URL")]
    [Trait("Category", "GxP_IQ")]
    [GxPRequirement("PRD-SYS-190")]
    public void HostStartup_OutsideDevelopment_WithMissingCoreHostUrl_FailsFast(string presentCoreVar, string missingCoreVar)
    {
        using var gateway = CreateGateway(host => host
            .UseEnvironment("Production")
            .UseSetting("CADENCE_ALLOWED_HOSTS", "localhost")
            .UseSetting(presentCoreVar, "https://core-host.internal:8080"));

        Action start = () => gateway.CreateClient();

        start.Should().Throw<InvalidOperationException>()
            .WithMessage($"{missingCoreVar} must be set to the service's base URL outside Development.");
    }

    [Fact]
    [Trait("Category", "GxP_IQ")]
    [GxPRequirement("PRD-SYS-190")]
    public void HostStartup_WithARelativeServiceUrl_FailsFast()
    {
        using var gateway = CreateGateway(host => host.UseSetting("PLATFORM_HOST_SERVICE_URL", "platform-host:8080"));

        Action start = () => gateway.CreateClient();

        start.Should().Throw<InvalidOperationException>().WithMessage("PLATFORM_HOST_SERVICE_URL must be an absolute http or https URL*");
    }

    [Fact]
    [Trait("Category", "GxP_IQ")]
    [GxPRequirement("PRD-SYS-190")]
    public void HostStartup_OutsideDevelopment_WithMalformedLegacyServiceUrl_FailsFast()
    {
        using var gateway = CreateGateway(host => host
            .UseEnvironment("Production")
            .UseSetting("CADENCE_ALLOWED_HOSTS", "localhost")
            .UseSetting("KERNEL_SERVICE_URL", "https://kernel.internal:8080")
            .UseSetting("PLATFORM_HOST_SERVICE_URL", "https://platform-host.internal:8080")
            .UseSetting("CTMS_SERVICE_URL", "not-a-valid-uri"));

        Action start = () => gateway.CreateClient();

        start.Should().Throw<InvalidOperationException>()
            .WithMessage("CTMS_SERVICE_URL must be an absolute http or https URL*");
    }

    [Fact]
    [Trait("Category", "GxP_IQ")]
    [GxPRequirement("PRD-SYS-190")]
    public void HostStartup_OutsideDevelopment_WithOnlyCoreHostUrls_BootsCleanlyAndRoutesCoreHostPrefixesOnly()
    {
        using var gateway = CreateGateway(host => host
            .UseEnvironment("Production")
            .UseSetting("CADENCE_ALLOWED_HOSTS", "localhost")
            .UseSetting("KERNEL_SERVICE_URL", "https://kernel.internal:8080")
            .UseSetting("PLATFORM_HOST_SERVICE_URL", "https://platform-host.internal:8080"));

        using var client = gateway.CreateClient();
        IProxyConfig proxyConfig = gateway.Services.GetRequiredService<IProxyConfigProvider>().GetConfig();

        proxyConfig.Clusters.Select(c => c.ClusterId)
            .Should().BeEquivalentTo("kernel-cluster", "platform-host-cluster");

        string[] expectedCorePaths =
        [
            .. PlatformProductCatalog.KernelHostRoutePrefixes.Select(p => $"/api/v1/{p}/{{**catch-all}}"),
            .. PlatformProductCatalog.PlatformHostRoutePrefixes.Select(p => $"/api/v1/{p}/{{**catch-all}}"),
        ];

        proxyConfig.Routes.Select(r => r.Match.Path)
            .Should().BeEquivalentTo(expectedCorePaths);
    }

    [Fact]
    [Trait("Category", "GxP_IQ")]
    [GxPRequirement("PRD-SYS-190")]
    public void HostStartup_OutsideDevelopment_WithConfiguredLegacyServiceUrl_RoutesCoreHostsAndConfiguredLegacyService()
    {
        using var gateway = CreateGateway(host => host
            .UseEnvironment("Production")
            .UseSetting("CADENCE_ALLOWED_HOSTS", "localhost")
            .UseSetting("KERNEL_SERVICE_URL", "https://kernel.internal:8080")
            .UseSetting("PLATFORM_HOST_SERVICE_URL", "https://platform-host.internal:8080")
            .UseSetting("CTMS_SERVICE_URL", "https://ctms.internal:8080"));

        using var client = gateway.CreateClient();
        IProxyConfig proxyConfig = gateway.Services.GetRequiredService<IProxyConfigProvider>().GetConfig();

        proxyConfig.Clusters.Select(c => c.ClusterId)
            .Should().BeEquivalentTo("kernel-cluster", "platform-host-cluster", "ctms-cluster");
        proxyConfig.Routes.Select(r => r.Match.Path)
            .Should().Contain("/api/v1/ctms/{**catch-all}")
            .And.NotContain("/api/v1/etmf/{**catch-all}");
    }

    private static WebApplicationFactory<Cadence.Apps.Gateway.Program> CreateGateway(Action<IWebHostBuilder> configure) =>
        new WebApplicationFactory<Cadence.Apps.Gateway.Program>().WithWebHostBuilder(host =>
        {
            host.UseSetting("OIDC_AUTHORITY", "https://keycloak.test/realms/cadence")
                .UseSetting("OIDC_AUDIENCE", "cadence-api")
                .UseTestGatewaySecret();
            configure(host);
        });
}
