using System;
using System.Collections.Generic;
using System.Linq;

using Cadence.Testing.Persistence;
using Cadence.ToolingCore.Services;
using Cadence.Topology;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.AppHost;

/// <summary>
/// Builds the pure CLI local orchestration plan (<see cref="LocalDevOrchestrator.BuildPlan(string[])"/>; no containers
/// or processes start) and checks it can run the platform: every service maps to its project on the compose port,
/// receives the secrets and database settings it refuses to start without, and the gateway is told where each service
/// listens. The <c>core</c> profile and external PostgreSQL / OIDC switches (#4991) are verified without
/// <c>Aspire.Hosting.Testing</c>.
/// </summary>
public sealed class AppHostModelTests
{
    private static readonly Dictionary<string, int> ServicePorts = ServiceTopology.Services
        .ToDictionary(s => s.Name, s => s.Port, StringComparer.Ordinal)
        .Append(new KeyValuePair<string, int>("gateway", ServiceTopology.GatewayPort))
        .ToDictionary(StringComparer.Ordinal);

    private static readonly string[] WithoutDatabase =
        ["gateway", .. ServiceTopology.Services.Where(s => !s.Database).Select(s => s.Name)];

    [Fact]
    public void EveryService_IsAProjectOnItsComposePort()
    {
        var plan = BuildPlan();

        plan.Services.Keys.Should().BeEquivalentTo(ServicePorts.Keys);
        foreach (var (name, service) in plan.Services)
        {
            service.Port.Should().Be(ServicePorts[name], name);
            service.BaseUrl.Should().Be($"http://localhost:{ServicePorts[name]}", name);
            service.Environment["ASPNETCORE_URLS"].Should().Be(service.BaseUrl, name);
        }
    }

    [Fact]
    public void EveryService_GetsTheSettingsItRefusesToStartWithout()
    {
        var plan = BuildPlan();

        foreach (var (name, service) in plan.Services)
        {
            var environment = service.Environment;
            var variables = environment.Keys;
            variables.Should().Contain(
                [
                    "GATEWAY_SECRET",
                    "CADENCE_DATA_PROTECTION_KEY",
                    "CADENCE_DATA_PROTECTION_KEYS_PATH",
                    "CADENCE_TRUSTED_PROXIES",
                    "CADENCE_ALLOWED_HOSTS",
                ],
                name);
            environment["CADENCE_TRUSTED_PROXIES"].Should().Be("127.0.0.1,::1", name);
            environment["CADENCE_ALLOWED_HOSTS"].Should().Be("localhost,127.0.0.1,[::1]", name);
            if (name != "gateway")
            {
                variables.Should().Contain("AUDIT_LOG_SECRET_KEY", name);
            }

            if (!WithoutDatabase.Contains(name))
            {
                variables.Should().Contain(["ConnectionStrings__cadence", "Database__MigrateOnStartup"], name);
            }
            else
            {
                variables.Should().NotContain(["ConnectionStrings__cadence", "Database__MigrateOnStartup"], name);
            }
        }

        plan.Services["execution"].Environment.Keys.Should()
            .Contain(["DemographicsEncryption__KeyBase64", "RANDOMIZATION_ALLOCATION_KEY", "CGT_BARCODE_HMAC_KEY"]);
        plan.Services["econsent"].Environment.Keys.Should()
            .Contain(["FIELD_ENCRYPTION_KEY", "CADENCE_BIOMETRIC_LIVENESS_KEY"]);
        plan.Services["kernel"].Environment.Keys.Should()
            .Contain("CADENCE_BIOMETRIC_LIVENESS_KEY");
        plan.Services["payments"].Environment.Keys.Should()
            .Contain("FIELD_ENCRYPTION_KEY");
        plan.Services["interop"].Environment.Keys.Should()
            .Contain(["FIELD_LOOKUP_HASH_KEY", "CADENCE_SCE_SIGNING_KEY"]);
        plan.Services["imaging"].Environment.Keys.Should()
            .Contain(["CADENCE_IMAGING_DEID_SIGNING_KEY", "CADENCE_IMAGING_DEID_PSEUDONYMIZATION_KEY"]);
    }

    [Fact]
    public void Gateway_IsToldWhereEveryServiceIs()
    {
        var plan = BuildPlan();

        var variables = plan.Services["gateway"].Environment.Keys;

        variables.Should().Contain("OIDC_AUTHORITY").And.Contain("OIDC_AUDIENCE");
        variables.Should().Contain(ServiceTopology.Services.Select(s => s.UrlVariable));
    }

    [Fact]
    public void FullProfile_RunsTheWebAppAndEveryContainer()
    {
        var plan = BuildPlan();

        plan.Frontends.Should().ContainKey("web");
        plan.Containers.Keys.Should().Contain(["postgres", "keycloak", "minio"]);
        plan.Containers["postgres"].Image.Should().Be(PostgresTestImage.Image);
        plan.DatabaseConnectionString.Should().Contain("Database=cadence");
    }

    [Fact]
    public void FullProfile_RunsTheSubjectPortalOnItsComposePort()
    {
        var plan = BuildPlan();

        var portal = plan.Frontends.Should().ContainKey("subject-portal").WhoseValue;
        portal.Port.Should().Be(5174);
        portal.Environment["VITE_API_BASE_URL"].Should().Be("http://localhost:5174");
        portal.Environment["CADENCE_GATEWAY_URL"].Should().Be($"http://localhost:{ServiceTopology.GatewayPort}");
        portal.Environment.Keys.Should().Contain(["VITE_KEYCLOAK_URL", "VITE_KEYCLOAK_REALM", "VITE_KEYCLOAK_CLIENT_ID"]);
    }

    [Fact]
    public void CoreProfile_RunsOnlyWhatTheCanvasCalls()
    {
        var plan = BuildPlan("--AppHost:Profile=core");

        plan.Services.Keys.Should().BeEquivalentTo(["gateway", .. ServiceTopology.Services.Where(s => s.Core).Select(s => s.Name)]);
        plan.Frontends.Should().ContainKey("web");
        plan.Frontends.Should().NotContainKey("subject-portal");
        plan.Containers.Should().NotContainKey("minio");
        foreach (var (name, service) in plan.Services)
        {
            service.Port.Should().Be(ServicePorts[name], name);
        }

        var gateway = plan.Services["gateway"].Environment;
        gateway["EXECUTION_SERVICE_URL"].Should().Be("http://localhost:8002");
        gateway["ETMF_SERVICE_URL"].Should().Be("http://localhost:8003");
        gateway["CTMS_SERVICE_URL"].Should().Be("http://localhost:8007");
        gateway["KNOWLEDGE_SERVICE_URL"].Should().Be("http://localhost:8015");
        gateway["KERNEL_SERVICE_URL"].Should().Be("http://localhost:8018");
        gateway.Keys.Should().Contain(["CADENCE_DATA_PROTECTION_KEY", "CADENCE_DATA_PROTECTION_KEYS_PATH"]);
        foreach (var service in ServiceTopology.Services.Where(s => !s.Core))
        {
            gateway[service.UrlVariable].Should().Be($"http://localhost:{service.Port}", service.Name);
        }

        plan.Services["execution"].Environment.Keys.Should().Contain(
            [
                "GATEWAY_SECRET",
                "AUDIT_LOG_SECRET_KEY",
                "CADENCE_DATA_PROTECTION_KEY",
                "CADENCE_DATA_PROTECTION_KEYS_PATH",
                "ConnectionStrings__cadence",
                "DemographicsEncryption__KeyBase64",
                "RANDOMIZATION_ALLOCATION_KEY",
                "CGT_BARCODE_HMAC_KEY",
            ]);
        plan.Services["kernel"].Environment.Keys.Should().Contain("CADENCE_BIOMETRIC_LIVENESS_KEY");
        plan.Services["etmf"].Environment["EXECUTION_SERVICE_URL"].Should().Be("http://localhost:8002");
    }

    [Fact]
    public void ExistingPostgres_ReplacesThePostgresContainer()
    {
        var plan = BuildPlan("--AppHost:Profile=core", "--ConnectionStrings:cadence=Host=localhost;Database=cadence");

        plan.UsesExternalPostgres.Should().BeTrue();
        plan.Containers.Should().NotContainKey("postgres");
        plan.Services["kernel"].Environment["ConnectionStrings__cadence"].Should().Be("Host=localhost;Database=cadence");
    }

    [Fact]
    public void Kernel_ProvisionsTheLocalRealmsTenant()
    {
        var plan = BuildPlan("--AppHost:Profile=core");

        var kernel = plan.Services["kernel"].Environment;
        kernel["ASPNETCORE_ENVIRONMENT"].Should().Be("Development", "the bootstrap refuses to run in any other environment");
        kernel["Kernel__DevelopmentTenant__Code"].Should().Be("cadence-local");
        kernel["Kernel__DevelopmentTenant__DemoData"].Should().Be("true", "the realm's users read the demo study (ADR-2543)");
    }

    [Fact]
    public void ExistingOidcAuthority_ReplacesTheKeycloakContainer()
    {
        var plan = BuildPlan("--AppHost:Profile=core", "--AppHost:OidcAuthority=https://id.example.test/realms/trial");

        plan.UsesExternalOidc.Should().BeTrue();
        plan.Containers.Should().NotContainKey("keycloak");
        var gateway = plan.Services["gateway"].Environment;
        gateway["OIDC_AUTHORITY"].Should().Be("https://id.example.test/realms/trial");
        gateway["OIDC_REQUIRE_HTTPS_METADATA"].Should().Be("true");
        gateway["OIDC_AUDIENCE"].Should().Be("cadence-api");
        var web = plan.Frontends["web"].Environment;
        web["VITE_KEYCLOAK_URL"].Should().Be("https://id.example.test");
        web["VITE_KEYCLOAK_REALM"].Should().Be("trial");
        web["VITE_KEYCLOAK_CLIENT_ID"].Should().Be("cadence-web");
        web.Keys.Should().Contain("VITE_API_BASE_URL");
    }

    [Fact]
    public void WebApp_CallsItsOwnOrigin_AndProxiesApiCallsToTheGateway()
    {
        var plan = BuildPlan("--AppHost:Profile=core");

        var web = plan.Frontends["web"].Environment;
        web["VITE_API_BASE_URL"].Should().Be("http://localhost:3000");
        web["CADENCE_GATEWAY_URL"].Should().Be($"http://localhost:{ServiceTopology.GatewayPort}");
    }

    [Theory]
    [InlineData("--AppHost:Profile=everything")]
    [InlineData("--AppHost:OidcAuthority=http://localhost:8080")]
    [InlineData("--AppHost:OidcAuthority=not a url/realms/cadence")]
    public void InvalidSettings_StopTheAppHostWithAMessage(string setting)
    {
        Action build = () => BuildPlan(setting);

        build.Should().Throw<InvalidOperationException>();
    }

    private static LocalDevPlan BuildPlan(params string[] args) =>
        LocalDevOrchestrator.BuildPlan(new LocalDevOptions
        {
            EnvironmentName = "Development",
            EnvironmentVariables = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase),
            CommandLineArgs = args,
        });
}
