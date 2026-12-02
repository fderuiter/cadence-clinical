using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Cadence.ToolingCore.Primitives;
using Cadence.ToolingCore.Services;
using Cadence.Topology;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.AppHost;

/// <summary>
/// Builds the pure CLI <see cref="DevStackPlan"/> (no containers or processes start, and no Aspire SDK is referenced)
/// and checks it can run the platform: every service resolves an existing project on its compose port, gets the secrets
/// and database settings it refuses to start without, and the gateway is told where each service is. The <c>core</c>
/// profile and the existing-PostgreSQL and existing-OIDC switches (#4991) are checked the same way.
/// </summary>
public sealed class AppHostModelTests
{
    private static readonly string RepoRoot = WorkspacePrimitives.FindRepoRoot();

    // From the topology manifest; ServiceTopologyTests pins the manifest to docker compose and the docs.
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

        plan.ProjectsByName.Keys.Should().BeEquivalentTo(ServicePorts.Keys);
        foreach (var (name, project) in plan.ProjectsByName)
        {
            project.Port.Should().Be(ServicePorts[name], name);
            project.Environment["ASPNETCORE_URLS"].Should().Be($"http://localhost:{ServicePorts[name]}", name);
            File.Exists(Path.Combine(RepoRoot, project.ProjectPath)).Should().BeTrue(project.ProjectPath);
        }
    }

    [Fact]
    public void EveryService_GetsTheSettingsItRefusesToStartWithout()
    {
        var plan = BuildPlan();

        foreach (var (name, project) in plan.ProjectsByName)
        {
            var environment = project.Environment;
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
                environment["Database__MigrateOnStartup"].Should().Be("true", name);
            }
            else
            {
                variables.Should().NotContain(["ConnectionStrings__cadence", "Database__MigrateOnStartup"], name);
            }
        }

        plan.ProjectsByName["execution"].Environment.Keys
            .Should().Contain(["DemographicsEncryption__KeyBase64", "RANDOMIZATION_ALLOCATION_KEY", "CGT_BARCODE_HMAC_KEY"]);
        plan.ProjectsByName["econsent"].Environment.Keys
            .Should().Contain(["FIELD_ENCRYPTION_KEY", "CADENCE_BIOMETRIC_LIVENESS_KEY"]);
        plan.ProjectsByName["kernel"].Environment.Keys
            .Should().Contain("CADENCE_BIOMETRIC_LIVENESS_KEY");
        plan.ProjectsByName["payments"].Environment.Keys
            .Should().Contain("FIELD_ENCRYPTION_KEY");
        plan.ProjectsByName["interop"].Environment.Keys
            .Should().Contain(["FIELD_LOOKUP_HASH_KEY", "CADENCE_SCE_SIGNING_KEY"]);
        plan.ProjectsByName["imaging"].Environment.Keys
            .Should().Contain(["CADENCE_IMAGING_DEID_SIGNING_KEY", "CADENCE_IMAGING_DEID_PSEUDONYMIZATION_KEY"]);
    }

    [Fact]
    public void Gateway_IsToldWhereEveryServiceIs()
    {
        var plan = BuildPlan();
        var gateway = plan.ProjectsByName["gateway"];

        gateway.HealthPath.Should().Be("/healthz/live");
        gateway.Environment.Keys.Should().Contain("OIDC_AUTHORITY").And.Contain("OIDC_AUDIENCE");
        gateway.Environment.Keys.Should().Contain(ServiceTopology.Services.Select(s => s.UrlVariable));
        foreach (CadenceService service in ServiceTopology.Services)
        {
            gateway.Environment[service.UrlVariable].Should().Be($"http://localhost:{service.Port}", service.Name);
        }
    }

    [Fact]
    public void FullProfile_RunsTheWebAppAndEveryContainer()
    {
        var plan = BuildPlan();

        plan.ViteAppsByName.Should().ContainKey("web");
        plan.ContainersByName.Keys.Should().BeEquivalentTo("postgres", "keycloak", "minio");
        plan.ContainersByName["postgres"].Image.Should().Be(DevStackPlan.DefaultPostgresImage);
        plan.ContainersByName["keycloak"].Image.Should().Be(DevStackPlan.DefaultKeycloakImage);
        plan.ContainersByName["minio"].Image.Should().Be(DevStackPlan.DefaultMinioImage);
    }

    /// <summary>
    /// The subject portal runs beside the web app on its compose port (#5335) and, like the web app, calls its own origin
    /// while its dev server's /api proxy forwards to the gateway, which sends no CORS headers (#5451).
    /// </summary>
    [Fact]
    public void FullProfile_RunsTheSubjectPortalOnItsComposePort()
    {
        var plan = BuildPlan();

        var portal = plan.ViteAppsByName.Should().ContainKey("subject-portal").WhoseValue;
        portal.Port.Should().Be(5174);
        portal.Environment["VITE_API_BASE_URL"].Should().Be("http://localhost:5174");
        portal.Environment["CADENCE_GATEWAY_URL"].Should().Be("http://localhost:8000");
        portal.Environment.Keys.Should().Contain(["VITE_KEYCLOAK_URL", "VITE_KEYCLOAK_REALM", "VITE_KEYCLOAK_CLIENT_ID"]);
    }

    [Fact]
    public void CoreProfile_RunsOnlyWhatTheCanvasCalls()
    {
        var plan = BuildPlan("--AppHost:Profile=core");

        plan.ProjectsByName.Keys.Should().BeEquivalentTo(["gateway", .. ServiceTopology.Services.Where(s => s.Core).Select(s => s.Name)]);
        plan.ViteAppsByName.Should().ContainKey("web");
        plan.ViteAppsByName.Should().NotContainKey("subject-portal");
        plan.ContainersByName.Should().NotContainKey("minio");
        foreach (var (name, project) in plan.ProjectsByName)
        {
            project.Port.Should().Be(ServicePorts[name], name);
        }

        // The gateway refuses to start outside Development without every service URL; a service left out points
        // at its usual host port, where nothing listens.
        var gateway = plan.ProjectsByName["gateway"].Environment;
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

        plan.ProjectsByName["execution"].Environment.Keys
            .Should().Contain(["GATEWAY_SECRET", "AUDIT_LOG_SECRET_KEY", "CADENCE_DATA_PROTECTION_KEY", "CADENCE_DATA_PROTECTION_KEYS_PATH", "ConnectionStrings__cadence", "DemographicsEncryption__KeyBase64", "RANDOMIZATION_ALLOCATION_KEY", "CGT_BARCODE_HMAC_KEY"]);
        plan.ProjectsByName["kernel"].Environment.Keys
            .Should().Contain("CADENCE_BIOMETRIC_LIVENESS_KEY");
        plan.ProjectsByName["etmf"].Environment["EXECUTION_SERVICE_URL"]
            .Should().Be("http://localhost:8002");
    }

    [Fact]
    public void ExistingPostgres_ReplacesThePostgresContainer()
    {
        const string externalConn = "Host=localhost;Port=5433;Database=cadence;Username=postgres";
        var plan = BuildPlan("--AppHost:Profile=core", $"--ConnectionStrings:cadence={externalConn}");

        plan.UsesExternalDatabase.Should().BeTrue();
        plan.ContainersByName.Should().NotContainKey("postgres");
        plan.ProjectsByName["kernel"].Environment["ConnectionStrings__cadence"].Should().Be(externalConn);
    }

    /// <summary>
    /// The kernel host provisions the tenant the local realm's users sign in with (ADR-2514, ADR-2542), so the Canvas's
    /// kernel reads are served instead of refused as "not an active kernel tenant" (#5430), and seeds the demo study the
    /// realm's users are granted (ADR-2543, #5452).
    /// </summary>
    [Fact]
    public void Kernel_ProvisionsTheLocalRealmsTenant()
    {
        var plan = BuildPlan("--AppHost:Profile=core");

        var kernel = plan.ProjectsByName["kernel"].Environment;
        kernel["ASPNETCORE_ENVIRONMENT"].Should().Be("Development", "the bootstrap refuses to run in any other environment");
        kernel["Kernel__DevelopmentTenant__Code"].Should().Be("cadence-local");
        kernel["Kernel__DevelopmentTenant__DemoData"].Should().Be("true", "the realm's users read the demo study (ADR-2543)");
    }

    [Fact]
    public void Kernel_OmitsDevelopmentTenantOutsideDevelopment()
    {
        var plan = BuildPlan("--AppHost:Profile=core", "--ASPNETCORE_ENVIRONMENT=Staging");

        var kernel = plan.ProjectsByName["kernel"].Environment;
        kernel["ASPNETCORE_ENVIRONMENT"].Should().Be("Staging");
        kernel.Keys.Should().NotContain(["Kernel__DevelopmentTenant__Code", "Kernel__DevelopmentTenant__DemoData"]);
    }

    [Fact]
    public void ExistingOidcAuthority_ReplacesTheKeycloakContainer()
    {
        var plan = BuildPlan("--AppHost:Profile=core", "--AppHost:OidcAuthority=https://id.example.test/realms/trial");

        plan.UsesExternalOidc.Should().BeTrue();
        plan.ContainersByName.Should().NotContainKey("keycloak");
        var gateway = plan.ProjectsByName["gateway"].Environment;
        gateway["OIDC_AUTHORITY"].Should().Be("https://id.example.test/realms/trial");
        gateway["OIDC_REQUIRE_HTTPS_METADATA"].Should().Be("true");
        gateway["OIDC_AUDIENCE"].Should().Be("cadence-api");
        var web = plan.ViteAppsByName["web"].Environment;
        web["VITE_KEYCLOAK_URL"].Should().Be("https://id.example.test");
        web["VITE_KEYCLOAK_REALM"].Should().Be("trial");
        web["VITE_KEYCLOAK_CLIENT_ID"].Should().Be("cadence-web");
        web.Keys.Should().Contain("VITE_API_BASE_URL");
    }

    /// <summary>
    /// The web app calls its own origin and Vite's /api proxy forwards to the gateway: the gateway sends no CORS
    /// headers, so a browser page on the web port calling the gateway's port directly is blocked (#5429).
    /// </summary>
    [Fact]
    public void WebApp_CallsItsOwnOrigin_AndProxiesApiCallsToTheGateway()
    {
        var plan = BuildPlan("--AppHost:Profile=core");

        var web = plan.ViteAppsByName["web"].Environment;
        web["VITE_API_BASE_URL"].Should().Be("http://localhost:3000");
        web["CADENCE_GATEWAY_URL"].Should().Be("http://localhost:8000");
    }

    [Theory]
    [InlineData("--AppHost:Profile=everything")]
    [InlineData("--profile=invalid")]
    [InlineData("--AppHost:OidcAuthority=http://localhost:8080")]
    [InlineData("--AppHost:OidcAuthority=not a url/realms/cadence")]
    public void InvalidSettings_StopTheOrchestratorWithAMessage(string setting)
    {
        Action build = () => BuildPlan(setting);

        build.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void LiveMode_FailsClosedWhenRequiredSecretsAreMissing()
    {
        Action buildCore = () => DevStackPlan.Build(RepoRoot, new Dictionary<string, string?> { ["profile"] = "core" }, requireSecrets: true);

        buildCore.Should().Throw<InvalidOperationException>()
            .WithMessage("*GATEWAY_SECRET*")
            .And.Message.Should().NotContain("FIELD_ENCRYPTION_KEY", "core profile only demands core host secrets");
    }

    private static DevStackPlan BuildPlan(params string[] args) =>
        DevStackPlan.BuildFromArgs(RepoRoot, args, baseSettings: null, requireSecrets: false);
}
