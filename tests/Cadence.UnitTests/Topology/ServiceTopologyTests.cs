using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

using Cadence.Core.GxP.Modules;
using Cadence.Testing.Hosting;
using Cadence.Topology;

using FluentAssertions;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.UnitTests.Topology;

/// <summary>
/// The service topology manifest is the one list of services (#5315). The gateway and the AppHost read it; docker
/// compose and the docs that describe the topology can't, so these tests fail when one of them disagrees with it.
/// </summary>
public sealed class ServiceTopologyTests
{
    private static readonly string Root = RepositoryRoot();

    /// <summary>
    /// Validates the manifest itself: unique names, ports, address variables and route prefixes, ports after the
    /// gateway's, address variables named after the service, and a directory under <c>apps/</c> with a README.
    /// </summary>
    [Fact(DisplayName = "ServiceTopology_Manifest_IsConsistent")]
    public void ServiceTopologyManifestIsConsistent()
    {
        var services = ServiceTopology.Services;

        services.Select(s => s.Name).Should().OnlyHaveUniqueItems();
        services.Select(s => s.Port).Should().OnlyHaveUniqueItems().And.OnlyContain(p => p > ServiceTopology.GatewayPort);
        services.Select(s => s.UrlVariable).Should().OnlyHaveUniqueItems();
        services.SelectMany(s => s.RoutePrefixes).Should().OnlyHaveUniqueItems().And.OnlyContain(p => Regex.IsMatch(p, "^[a-z][a-z0-9-]*(/[a-z][a-z0-9-]*)?$"));
        foreach (var service in services)
        {
            service.UrlVariable.Should().Be($"{service.Name.Replace('-', '_').ToUpperInvariant()}_SERVICE_URL");
            service.RoutePrefixes.Should().NotBeEmpty(service.Name);
            File.Exists(Path.Combine(Root, service.EffectiveReadmePath.Replace('/', Path.DirectorySeparatorChar)))
                .Should().BeTrue($"{service.EffectiveReadmePath} is {service.Name}'s README");
        }

        ServiceTopology.Get("kernel").LocalUrl.Should().Be(new Uri("http://localhost:8018/"));
        var unknown = () => ServiceTopology.Get("nope");
        unknown.Should().Throw<ArgumentException>();

        services.Should().HaveCount(14, "Wave 1 retires eisf, org, and quality while keeping 2 CoreHost and 12 LegacyTransitional services");
        services.Where(s => s.Tier == ServiceTier.CoreHost).Select(s => s.Name)
            .Should().BeEquivalentTo(PlatformProductCatalog.KernelHostServiceName, PlatformProductCatalog.PlatformHostServiceName);
        services.Where(s => s.Tier == ServiceTier.LegacyTransitional).Should().HaveCount(12);
        services.Select(s => s.Name).Should().NotContain(["eisf", "org", "quality"]);
        services.Select(s => s.Name).Should().Contain("fileshare");
        PlatformProductCatalog.ProductPrefixes.Should().HaveCount(8);
        PlatformProductCatalog.PlatformModuleContracts.Keys.Should().BeEquivalentTo(["platform", .. PlatformProductCatalog.ProductPrefixes]);
        PlatformProductCatalog.KernelDomainContracts.Should().HaveCount(7);
        PlatformProductCatalog.KernelModuleContracts.Keys.Should().BeEquivalentTo(
            [.. PlatformProductCatalog.KernelBoundedContextContracts, "intelligence", "execution_forms"]);
    }

    /// <summary>
    /// Validates that <c>ServiceTopology.Get("platform-host").RoutePrefixes</c> (excluding <c>platform</c> and
    /// <c>core</c>) matches the normalized route prefixes of all discovered <see cref="ICadenceProductModule"/>
    /// descriptors in <see cref="GxPModuleRegistry.Descriptors"/>.
    /// </summary>
    [Fact(DisplayName = "ServiceTopology_PlatformHost_MatchesDiscoveredProductModules")]
    public void ServiceTopologyPlatformHostMatchesDiscoveredProductModules()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:cadence"] = TestHostSettings.PostgresConnectionString,
            })
            .Build();
        var services = new ServiceCollection();
        services.AddCadenceCoreGxP();
        services.AddCadenceProductModules(configuration);

        using ServiceProvider provider = services.BuildServiceProvider();
        GxPModuleRegistry registry = provider.GetRequiredService<GxPModuleRegistry>();

        string[] discoveredPrefixes = registry.Descriptors
            .Select(static descriptor => NormalizeRoutePrefix(descriptor.RoutePrefix))
            .OrderBy(static prefix => prefix, StringComparer.Ordinal)
            .ToArray();

        string[] topologyProductPrefixes = ServiceTopology.Get("platform-host").RoutePrefixes
            .Where(static prefix =>
                !string.Equals(prefix, "platform", StringComparison.Ordinal)
                && !string.Equals(prefix, "core", StringComparison.Ordinal))
            .OrderBy(static prefix => prefix, StringComparer.Ordinal)
            .ToArray();

        discoveredPrefixes.Should().NotBeEmpty();
        topologyProductPrefixes.Should().Equal(
            discoveredPrefixes,
            "ServiceTopology platform-host product route prefixes must stay in exact parity with GxPModuleRegistry.Descriptors");
    }

    private static string NormalizeRoutePrefix(string routePrefix)
    {
        string trimmed = routePrefix.Trim().Trim('/');
        const string apiPrefix = "api/v1/";
        if (trimmed.StartsWith(apiPrefix, StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[apiPrefix.Length..];
        }

        return trimmed.Trim('/').ToLowerInvariant();
    }

    /// <summary>
    /// Validates docker compose against the manifest: each service publishes its port, and the gateway is given each
    /// service's address under its variable.
    /// </summary>
    [Fact(DisplayName = "ServiceTopology_DockerCompose_Matches")]
    public void ServiceTopologyDockerComposeMatches()
    {
        var compose = File.ReadAllText(Path.Combine(Root, "docker", "docker-compose.yml"));

        Block(compose, "front-proxy").Should().Contain($"- \"{ServiceTopology.GatewayPort}:{ServiceTopology.GatewayPort}\"");
        var gateway = Block(compose, "gateway");
        foreach (var service in ServiceTopology.Services)
        {
            Block(compose, service.Name).Should().Contain($"- \"{service.Port}:8080\"", service.Name);
            gateway.Should().Contain($"{service.UrlVariable}: http://{service.Name}:8080", service.Name);
        }
    }

    /// <summary>
    /// Validates docker compose internal host allowlist and startup health dependencies: <c>x-dotnet-env</c>'s
    /// <c>CADENCE_ALLOWED_HOSTS</c> includes loopback, proxy, and every active <see cref="ServiceTopology.Services"/>
    /// hostname without retired <c>execution</c> or wildcard <c>*</c>; <c>beacon-portal</c> stays isolated from
    /// <c>*dotnet-env</c>; and <c>kernel</c> waits for both <c>postgres</c> and <c>keycloak</c> health whenever
    /// <c>KeycloakAdmin__BaseUrl</c> is configured.
    /// </summary>
    [Fact(DisplayName = "ServiceTopology_DockerCompose_AllowedHostsAndKernelDependencies_AreValid")]
    public void ServiceTopologyDockerComposeAllowedHostsAndKernelDependenciesAreValid()
    {
        var compose = File.ReadAllText(Path.Combine(Root, "docker", "docker-compose.yml"));

        var dotnetEnvBlock = TopLevelBlock(compose, "x-dotnet-env");
        var allowedHostsMatch = Regex.Match(
            dotnetEnvBlock,
            @"^\s+CADENCE_ALLOWED_HOSTS:\s*(?<hosts>[^\r\n#]+)",
            RegexOptions.Multiline);
        allowedHostsMatch.Success.Should().BeTrue("x-dotnet-env must define CADENCE_ALLOWED_HOSTS");

        string[] allowedHosts = allowedHostsMatch.Groups["hosts"].Value
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        allowedHosts.Should().OnlyHaveUniqueItems("CADENCE_ALLOWED_HOSTS should not contain duplicate entries");
        allowedHosts.Should().Contain(["localhost", "127.0.0.1", "[::1]", "front-proxy", "gateway"]);
        foreach (var service in ServiceTopology.Services)
        {
            allowedHosts.Should().Contain(
                service.Name,
                $"x-dotnet-env CADENCE_ALLOWED_HOSTS must permit internal compose requests to {service.Name}");
        }

        allowedHosts.Should().NotContain(
            "execution",
            "retired execution service hostname must not remain in CADENCE_ALLOWED_HOSTS");
        allowedHosts.Should().NotContain(
            "*",
            "CADENCE_ALLOWED_HOSTS must stay fail-closed and never use a wildcard");

        var beaconPortal = Block(compose, "beacon-portal");
        beaconPortal.Should().NotContain("*dotnet-env", "beacon-portal must remain isolated from shared *dotnet-env");
        beaconPortal.Should().NotContain("*db-env", "beacon-portal must remain DB-free and isolated from *db-env");
        var beaconAllowedHostsMatch = Regex.Match(
            beaconPortal,
            @"^\s+CADENCE_ALLOWED_HOSTS:\s*(?<hosts>[^\r\n#]+)",
            RegexOptions.Multiline);
        beaconAllowedHostsMatch.Success.Should().BeTrue("beacon-portal must declare its own explicit CADENCE_ALLOWED_HOSTS");
        string[] beaconAllowedHosts = beaconAllowedHostsMatch.Groups["hosts"].Value
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        beaconAllowedHosts.Should().Contain("beacon-portal");
        beaconAllowedHosts.Should().NotContain("*");

        var dbDependsBlock = TopLevelBlock(compose, "x-db-depends");
        dbDependsBlock.Should().MatchRegex(
            @"(?m)^\s+postgres:\s*\r?\n\s+condition:\s*service_healthy\s*$",
            "x-db-depends must wait for postgres to become healthy");

        var kernel = Block(compose, "kernel");
        if (Regex.IsMatch(kernel, @"^\s+KeycloakAdmin__BaseUrl:\s*\S+", RegexOptions.Multiline))
        {
            var dependsOnMatch = Regex.Match(
                kernel,
                @"^    depends_on:\s*$(?<body>(?:\r?\n(?:      .*|\s*))*)",
                RegexOptions.Multiline);
            dependsOnMatch.Success.Should().BeTrue(
                "kernel must declare a depends_on mapping when KeycloakAdmin__BaseUrl is configured");

            var dependsOnBody = dependsOnMatch.Groups["body"].Value;
            dependsOnBody.Should().MatchRegex(
                @"(?m)^      <<:\s*\*db-depends\s*$",
                "kernel depends_on must merge *db-depends so it waits for postgres health");
            dependsOnBody.Should().MatchRegex(
                @"(?m)^      keycloak:\s*\r?\n        condition:\s*service_healthy\s*$",
                "kernel depends_on must wait for keycloak health when KeycloakAdmin__BaseUrl is configured");
        }
    }

    /// <summary>
    /// Validates that <c>services.platform-host.depends_on</c> in <c>docker/docker-compose.yml</c> waits for both
    /// <c>postgres</c> (via <c>*db-depends</c> or an explicit mapping) and <c>kernel</c> with
    /// <c>condition: service_healthy</c>, matching AppHost startup order so <c>platform-host</c> does not probe
    /// readiness before <c>kernel</c> finishes migrating its schema.
    /// </summary>
    [Fact(DisplayName = "ServiceTopology_DockerCompose_PlatformHostDependencies_AreValid")]
    public void ServiceTopologyDockerComposePlatformHostDependenciesAreValid()
    {
        var compose = File.ReadAllText(Path.Combine(Root, "docker", "docker-compose.yml"));

        var dbDependsBlock = TopLevelBlock(compose, "x-db-depends");
        bool dbDependsWaitsForPostgres = Regex.IsMatch(
            dbDependsBlock,
            @"(?m)^\s+postgres:\s*\r?\n\s+condition:\s*service_healthy\s*$");

        var platformHost = Block(compose, "platform-host");
        var dependsOnMatch = Regex.Match(
            platformHost,
            @"^    depends_on:\s*$(?<body>(?:\r?\n(?:      .*|\s*))*)",
            RegexOptions.Multiline);
        dependsOnMatch.Success.Should().BeTrue(
            "platform-host must declare a depends_on mapping for postgres and kernel");

        var dependsOnBody = dependsOnMatch.Groups["body"].Value;
        bool waitsForPostgresViaAnchor = dbDependsWaitsForPostgres
            && Regex.IsMatch(dependsOnBody, @"(?m)^      <<:\s*\*db-depends\s*$");
        bool waitsForPostgresExplicitly = Regex.IsMatch(
            dependsOnBody,
            @"(?m)^      postgres:\s*\r?\n        condition:\s*service_healthy\s*$");

        (waitsForPostgresViaAnchor || waitsForPostgresExplicitly).Should().BeTrue(
            "platform-host depends_on must wait for postgres with condition: service_healthy (via *db-depends or explicit mapping)");
        dependsOnBody.Should().MatchRegex(
            @"(?m)^      kernel:\s*\r?\n        condition:\s*service_healthy\s*$",
            "platform-host depends_on must wait for kernel with condition: service_healthy");
    }

    /// <summary>
    /// Validates that <c>services.keycloak</c> in <c>docker/docker-compose.yml</c> probes Keycloak 26's container-internal
    /// management endpoint (<c>/health/ready</c> on <c>/dev/tcp/127.0.0.1/9000</c>, not port <c>8080</c>) with a
    /// <c>200 OK</c> check and <c>start_period: 60s</c>, publishes only host port <c>8080:8080</c> without exposing
    /// management port <c>9000</c>, and keeps <c>condition: service_healthy</c> on <c>kernel</c> and <c>gateway</c>.
    /// </summary>
    [Fact(DisplayName = "ServiceTopology_DockerCompose_KeycloakHealthcheck_IsValid")]
    public void ServiceTopologyDockerComposeKeycloakHealthcheckIsValid()
    {
        var compose = File.ReadAllText(Path.Combine(Root, "docker", "docker-compose.yml"));

        var keycloak = Block(compose, "keycloak");
        var healthcheckMatch = Regex.Match(
            keycloak,
            @"^    healthcheck:\s*$(?<body>(?:\r?\n      .*)+)",
            RegexOptions.Multiline);
        healthcheckMatch.Success.Should().BeTrue("keycloak must declare a healthcheck block");

        var healthcheckBody = healthcheckMatch.Groups["body"].Value;
        healthcheckBody.Should().Contain(
            "/dev/tcp/127.0.0.1/9000",
            "Keycloak 26 serves health endpoints on container-internal management port 9000");
        healthcheckBody.Should().Contain(
            "GET /health/ready",
            "keycloak healthcheck must probe /health/ready on the management endpoint");
        healthcheckBody.Should().Contain(
            "200 OK",
            "keycloak healthcheck must assert an HTTP 200 OK readiness response");
        healthcheckBody.Should().NotContain(
            "127.0.0.1/8080",
            "Keycloak 26 does not serve /health on HTTP port 8080");
        healthcheckBody.Should().MatchRegex(
            @"(?m)^\s+start_period:\s*60s\s*$",
            "keycloak healthcheck must allow a 60s start_period for cold Quarkus augmentation and realm import");

        var portsMatch = Regex.Match(
            keycloak,
            @"^    ports:\s*$(?<body>(?:\r?\n      .*)+)",
            RegexOptions.Multiline);
        portsMatch.Success.Should().BeTrue("keycloak must declare a ports block");

        var portsBody = portsMatch.Groups["body"].Value;
        portsBody.Should().NotContain(
            "9000",
            "keycloak management port 9000 must stay container-internal and not conflict with minio");
        string[] publishedPorts = Regex.Matches(
                portsBody,
                @"^\s+-\s+""?(?<mapping>[^""\r\n#]+)""?",
                RegexOptions.Multiline)
            .Select(static m => m.Groups["mapping"].Value.Trim())
            .ToArray();
        publishedPorts.Should().Equal(
            ["8080:8080"],
            "keycloak should publish only HTTP port 8080:8080 on the host");

        foreach (string dependentService in new[] { "kernel", "gateway" })
        {
            var serviceBlock = Block(compose, dependentService);
            var dependsOnMatch = Regex.Match(
                serviceBlock,
                @"^    depends_on:\s*$(?<body>(?:\r?\n(?:      .*|\s*))*)",
                RegexOptions.Multiline);
            dependsOnMatch.Success.Should().BeTrue($"{dependentService} must declare a depends_on block");
            dependsOnMatch.Groups["body"].Value.Should().MatchRegex(
                @"(?m)^      keycloak:\s*\r?\n        condition:\s*service_healthy\s*$",
                $"{dependentService} must continue to wait for keycloak with condition: service_healthy");
        }
    }

    /// <summary>
    /// Validates that <c>services.platform-host.environment</c> in <c>docker/docker-compose.yml</c> configures
    /// <c>CADENCE_BIOMETRIC_LIVENESS_KEY</c> and <c>BEACON_COMPREHENSION_TOKEN_KEY</c> as valid 32-byte base64 keys,
    /// and that <c>BEACON_COMPREHENSION_TOKEN_KEY</c> is distinct from the staff gateway, edge internal,
    /// participant step-up, and biometric liveness secrets.
    /// </summary>
    [Fact(DisplayName = "ServiceTopology_DockerCompose_PlatformHostBeaconKeys_AreValid")]
    public void ServiceTopologyDockerComposePlatformHostBeaconKeysAreValid()
    {
        var compose = File.ReadAllText(Path.Combine(Root, "docker", "docker-compose.yml"));

        var platformHost = Block(compose, "platform-host");
        string biometricLivenessKey = RequiredComposeEnvValue(platformHost, "CADENCE_BIOMETRIC_LIVENESS_KEY");
        string comprehensionTokenKey = RequiredComposeEnvValue(platformHost, "BEACON_COMPREHENSION_TOKEN_KEY");
        string beaconEdgeInternalKey = RequiredComposeEnvValue(platformHost, "BEACON_EDGE_INTERNAL_KEY");

        DecodeBase64Key(biometricLivenessKey, "CADENCE_BIOMETRIC_LIVENESS_KEY").Length.Should().Be(
            32,
            "CADENCE_BIOMETRIC_LIVENESS_KEY must decode to a 32-byte HMAC-SHA256 key");
        DecodeBase64Key(comprehensionTokenKey, "BEACON_COMPREHENSION_TOKEN_KEY").Length.Should().Be(
            32,
            "BEACON_COMPREHENSION_TOKEN_KEY must decode to a 32-byte HMAC-SHA256 key");

        var dotnetEnv = TopLevelBlock(compose, "x-dotnet-env");
        string gatewaySecret = RequiredComposeEnvValue(dotnetEnv, "GATEWAY_SECRET");
        var beaconPortal = Block(compose, "beacon-portal");
        string participantStepUpSecret = RequiredComposeEnvValue(beaconPortal, "BEACON_PORTAL_SIGNATURE_SECRET");

        comprehensionTokenKey.Should().NotBe(
            gatewaySecret,
            "BEACON_COMPREHENSION_TOKEN_KEY must be distinct from staff GATEWAY_SECRET");
        comprehensionTokenKey.Should().NotBe(
            beaconEdgeInternalKey,
            "BEACON_COMPREHENSION_TOKEN_KEY must be distinct from BEACON_EDGE_INTERNAL_KEY");
        comprehensionTokenKey.Should().NotBe(
            participantStepUpSecret,
            "BEACON_COMPREHENSION_TOKEN_KEY must be distinct from participant BEACON_PORTAL_SIGNATURE_SECRET");
        comprehensionTokenKey.Should().NotBe(
            biometricLivenessKey,
            "BEACON_COMPREHENSION_TOKEN_KEY must be distinct from CADENCE_BIOMETRIC_LIVENESS_KEY");
    }

    private static string RequiredComposeEnvValue(string block, string variableName)
    {
        var match = Regex.Match(
            block,
            $@"^\s+{Regex.Escape(variableName)}:\s*(?<value>[^\r\n#]+)",
            RegexOptions.Multiline);
        match.Success.Should().BeTrue($"docker compose block must define {variableName}");
        return match.Groups["value"].Value.Trim();
    }

    private static byte[] DecodeBase64Key(string value, string variableName)
    {
        byte[]? decoded = null;
        var act = () => decoded = Convert.FromBase64String(value);
        act.Should().NotThrow($"{variableName} must be valid base64");
        return decoded!;
    }

    /// <summary>
    /// Validates the docs that list the services against the manifest: the gateway's address variables
    /// (<c>docs/env/gateway-routing.json</c>, and synthesized <c>ENVIRONMENT_VARIABLES.md</c> when
    /// <c>CADENCE_ENFORCE_ENV_REGISTRY_FRESHNESS</c> is enabled), the local ports (LOCAL_DEV_ENVIRONMENT.md and the
    /// AppHost README) and the running services table (ARCHITECTURE.md §3) and the gateway's route table (its README).
    /// </summary>
    [Fact(DisplayName = "ServiceTopology_Docs_Match")]
    public void ServiceTopologyDocsMatch()
    {
        var gatewayPortsByVar = ReadGatewayRoutingShardPorts();
        var localDev = Read("docs", "LOCAL_DEV_ENVIRONMENT.md");
        var appHost = Read("apps", "apphost", "README.md");
        var architecture = Read("ARCHITECTURE.md");
        var gatewayRoutes = Read("apps", "gateway", "README.md");

        string? enforceFreshness = Environment.GetEnvironmentVariable("CADENCE_ENFORCE_ENV_REGISTRY_FRESHNESS");
        bool strictFreshness = string.Equals(enforceFreshness, "1", StringComparison.Ordinal) ||
                               string.Equals(enforceFreshness, "true", StringComparison.OrdinalIgnoreCase);
        string? variables = strictFreshness ? Read("docs", "ENVIRONMENT_VARIABLES.md") : null;

        foreach (var service in ServiceTopology.Services)
        {
            var port = service.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
            gatewayPortsByVar.Should().ContainKey(service.UrlVariable, service.Name);
            gatewayPortsByVar[service.UrlVariable].Should().Be(service.Port, service.Name);
            if (variables is not null)
            {
                variables.Should().MatchRegex($@"\|\s*`{service.UrlVariable}`\s*\|\s*{port}\s*\|", service.Name);
            }

            localDev.Should().MatchRegex($@"\|\s*(?:{Regex.Escape(service.Name)}|{Regex.Escape(service.Directory)})\b[^|]*\|\s*{port}\s*\|", service.Name);
            appHost.Should().MatchRegex($@"\|\s*{port}\s*\|\s*{Regex.Escape(service.Name)}\s*\|", service.Name);
            architecture.Should().MatchRegex(
                $@"\[{Regex.Escape(service.Directory)}\]\({Regex.Escape(service.EffectiveReadmePath)}\)\s*\|[^|]*\|\s*{port}\s*\|", service.Name);
            foreach (var prefix in service.RoutePrefixes)
            {
                gatewayRoutes.Should().MatchRegex(
                    $@"\|\s*`/api/v1/{prefix}/\*\*`\s*\|\s*{Regex.Escape(service.Name)}\b[^|]*\|\s*`{service.UrlVariable}`\s*\|", service.Name);
            }
        }
    }

    private static Dictionary<string, int> ReadGatewayRoutingShardPorts()
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Root, "docs", "env", "gateway-routing.json")));
        var ports = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (JsonElement entry in document.RootElement.GetProperty("entries").EnumerateArray())
        {
            string key = entry.GetProperty("key").GetString() ?? throw new JsonException("key");
            int defaultPort = entry.GetProperty("default_port").GetInt32();
            ports[key] = defaultPort;
        }

        return ports;
    }

    private static string TopLevelBlock(string compose, string key)
    {
        var start = Regex.Match(compose, $@"^{Regex.Escape(key)}:(?:\s+&[a-z0-9_-]+)?\s*$", RegexOptions.Multiline);
        start.Success.Should().BeTrue($"docker compose defines top-level {key}");
        var next = Regex.Match(compose[(start.Index + start.Length)..], @"^[a-z][a-z0-9_-]*:", RegexOptions.Multiline);
        return next.Success ? compose.Substring(start.Index, start.Length + next.Index) : compose[start.Index..];
    }

    private static string Block(string compose, string service)
    {
        var start = Regex.Match(compose, $@"^  {Regex.Escape(service)}:\s*$", RegexOptions.Multiline);
        start.Success.Should().BeTrue($"docker compose defines {service}");
        var next = Regex.Match(compose[(start.Index + start.Length)..], @"^  [a-z][a-z0-9_-]*:\s*$", RegexOptions.Multiline);
        return next.Success ? compose.Substring(start.Index, start.Length + next.Index) : compose[start.Index..];
    }

    private static string Read(params string[] path) => File.ReadAllText(Path.Combine([Root, .. path]));

    private static string RepositoryRoot()
    {
        var dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir) && !File.Exists(Path.Combine(dir, "Cadence.slnx")))
        {
            dir = Path.GetDirectoryName(dir);
        }

        return dir ?? throw new InvalidOperationException("Cadence.slnx not found above the test output directory.");
    }
}
