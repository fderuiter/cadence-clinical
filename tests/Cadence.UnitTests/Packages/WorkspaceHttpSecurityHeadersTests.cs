using System;
using System.Linq;
using System.Net;
using System.Threading.Tasks;

using Cadence.Telemetry;
using Cadence.Testing;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;
using Cadence.UnitTests.TestSupport;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

using Xunit;

namespace Cadence.UnitTests.Packages;

/// <summary>
/// Verifies WORK-NFR-715 and WORK-ADR-703 shared HTTP security response headers emitted by
/// <see cref="CadenceTelemetryExtensions.UseCadenceWebDefaults"/> across Cadence web hosts.
/// </summary>
public sealed class WorkspaceHttpSecurityHeadersTests
{
    [Fact]
    [GxPRequirement("WORK-NFR-715")]
    public void BuildContentSecurityPolicy_InProduction_EmitsStrictDirectivesWithoutUnsafeInline()
    {
        var csp = CadenceSecurityHeaders.BuildContentSecurityPolicy(
            new FakeHostEnvironment(Environments.Production),
            oidcOrigin: "https://sso.cadence.example");

        csp.Should().Contain("default-src 'self'");
        csp.Should().Contain("script-src 'self'");
        csp.Should().Contain("style-src 'self'");
        csp.Should().NotContain("'unsafe-inline'");
        csp.Should().Contain("frame-ancestors 'none'");
        csp.Should().Contain("object-src 'none'");
        csp.Should().Contain("connect-src 'self' https://sso.cadence.example");
        csp.Should().Contain("frame-src 'self' https://sso.cadence.example");
    }

    [Fact]
    [GxPRequirement("WORK-NFR-715")]
    public void BuildContentSecurityPolicy_InDevelopment_PermitsStyleUnsafeInlineForHmrOnly()
    {
        var csp = CadenceSecurityHeaders.BuildContentSecurityPolicy(
            new FakeHostEnvironment(Environments.Development),
            oidcOrigin: null);

        csp.Should().Contain("script-src 'self'");
        csp.Should().NotContain("script-src 'self' 'unsafe-inline'");
        csp.Should().Contain("style-src 'self' 'unsafe-inline'");
        csp.Should().Contain("frame-ancestors 'none'");
    }

    [Theory]
    [InlineData("ftp://sso.cadence.example")]
    [InlineData("https://sso.cadence.example?bad=1")]
    [InlineData("https://sso.cadence.example/realms/cadence")]
    [InlineData("not-a-valid-uri")]
    [GxPRequirement("WORK-NFR-715")]
    public void InvalidCspOidcOrigin_FailsStartup(string badOrigin)
    {
        Action start = () =>
        {
            using var service = CreateStatelessService(
                "Production",
                (CadenceHttpHardening.CspOidcOriginKey, badOrigin));
            _ = service.Services;
        };

        start.Should().Throw<InvalidOperationException>()
            .WithMessage($"*{CadenceHttpHardening.CspOidcOriginKey}*");
    }

    [Fact]
    [Trait("Category", "GxP_OQ")]
    [GxPRequirement("WORK-NFR-715")]
    public async Task NonProbeResponses_InProduction_EmitAllRequiredHttpSecurityHeaders()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var service = CreateStatelessService(
            "Production",
            (CadenceHttpHardening.CspOidcOriginKey, "https://sso.cadence.example"));

        var context = await service.Server.SendAsync(http =>
        {
            http.Request.Method = HttpMethods.Get;
            http.Request.Scheme = "https";
            http.Request.Host = new HostString("cadence.example.org");
            http.Request.Path = "/api/v1/studies";
        }, ct);

        context.Response.Headers.TryGetValue(CadenceSecurityHeaders.ContentSecurityPolicyHeader, out var cspValues)
            .Should().BeTrue();
        var csp = cspValues.ToString();
        csp.Should().Contain("frame-ancestors 'none'");
        csp.Should().Contain("script-src 'self'");
        csp.Should().Contain("style-src 'self'");
        csp.Should().NotContain("'unsafe-inline'");
        csp.Should().Contain("connect-src 'self' https://sso.cadence.example");

        context.Response.Headers[CadenceSecurityHeaders.XFrameOptionsHeader].ToString()
            .Should().Be(CadenceSecurityHeaders.XFrameOptionsValue);
        context.Response.Headers[CadenceSecurityHeaders.XContentTypeOptionsHeader].ToString()
            .Should().Be(CadenceSecurityHeaders.XContentTypeOptionsValue);
        context.Response.Headers[CadenceSecurityHeaders.ReferrerPolicyHeader].ToString()
            .Should().Be(CadenceSecurityHeaders.ReferrerPolicyValue);
        context.Response.Headers[CadenceSecurityHeaders.PermissionsPolicyHeader].ToString()
            .Should().Be(CadenceSecurityHeaders.PermissionsPolicyValue);
    }

    private sealed class FakeHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "Cadence.UnitTests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    [Fact]
    [GxPRequirement("WORK-NFR-715")]
    public async Task HealthProbes_SkipSecurityHeaderMiddlewareOverhead()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var service = CreateStatelessService("Production");

        var context = await service.Server.SendAsync(http =>
        {
            http.Request.Method = HttpMethods.Get;
            http.Request.Scheme = "https";
            http.Request.Host = new HostString("cadence.example.org");
            http.Request.Path = "/healthz/live";
        }, ct);

        context.Response.StatusCode.Should().Be(StatusCodes.Status200OK);
        context.Response.Headers.ContainsKey(CadenceSecurityHeaders.ContentSecurityPolicyHeader)
            .Should().BeFalse();
    }

    [Fact]
    [GxPRequirement("WORK-NFR-715")]
    public async Task ScalarApiReference_InDevelopment_Returns200WithoutStrictScriptCsp()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var service = CreateStatelessService("Development");

        var context = await service.Server.SendAsync(http =>
        {
            http.Request.Method = HttpMethods.Get;
            http.Request.Scheme = "http";
            http.Request.Host = new HostString("localhost");
            http.Request.Path = "/scalar/v1";
        }, ct);

        context.Response.StatusCode.Should().Be(StatusCodes.Status200OK);
        context.Response.Headers.ContainsKey(CadenceSecurityHeaders.ContentSecurityPolicyHeader)
            .Should().BeFalse();
    }

    private static WebApplicationFactory<Cadence.Apps.Designer.Program> CreateStatelessService(
        string environment, params (string Key, string Value)[] settings) =>
        new WebApplicationFactory<Cadence.Apps.Designer.Program>().WithWebHostBuilder(host =>
        {
            host.UseEnvironment(environment).UseTestGatewaySecret();
            if (!string.Equals(environment, "Development", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(environment, "Testing", StringComparison.OrdinalIgnoreCase)
                && settings.All(item => !string.Equals(item.Key, CadenceHttpHardening.AllowedHostsKey, StringComparison.OrdinalIgnoreCase)))
            {
                host.UseSetting(CadenceHttpHardening.AllowedHostsKey, "cadence.example.org,localhost");
            }

            foreach (var (key, value) in settings)
            {
                host.UseSetting(key, value);
            }

            host.ConfigureTestServices(services =>
            {
                services.RemoveBackgroundHostedServices();
                services.AddHealthChecks()
                    .AddCheck("ready-probe", () => HealthCheckResult.Healthy(), tags: [CadenceTelemetryExtensions.ReadinessTag]);
            });
        });
}
