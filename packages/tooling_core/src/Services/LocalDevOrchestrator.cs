using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Cadence.Topology;

namespace Cadence.ToolingCore.Services;

/// <summary>
/// Options controlling how <see cref="LocalDevOrchestrator"/> builds and runs the local Cadence development stack.
/// </summary>
public sealed record LocalDevOptions
{
    public string? RepoRoot { get; init; }

    public string? Profile { get; init; }

    public string? ConnectionString { get; init; }

    public string? OidcAuthority { get; init; }

    public string? OidcAudience { get; init; }

    public string? EnvironmentName { get; init; }

    public IReadOnlyDictionary<string, string?>? EnvironmentVariables { get; init; }

    public IReadOnlyList<string>? CommandLineArgs { get; init; }
}

/// <summary>
/// Container fallback specification resolved from <c>docker/docker-compose.yml</c> for local orchestration.
/// </summary>
public sealed record LocalDevContainerSpec(
    string Name,
    string Image,
    IReadOnlyList<(int HostPort, int ContainerPort)> Ports,
    IReadOnlyDictionary<string, string> Environment,
    IReadOnlyList<string> BindMounts,
    IReadOnlyList<string> CommandArgs,
    string? ReadinessUrl);

/// <summary>
/// Backend .NET service specification resolved from <see cref="ServiceTopology"/>.
/// </summary>
public sealed record LocalDevServiceSpec(
    string Name,
    string ProjectPath,
    int Port,
    string BaseUrl,
    string HealthPath,
    bool UsesDatabase,
    IReadOnlyDictionary<string, string> Environment);

/// <summary>
/// Frontend Vite dev-server specification for local orchestration.
/// </summary>
public sealed record LocalDevFrontendSpec(
    string Name,
    string WorkingDirectory,
    int Port,
    string BaseUrl,
    string HealthPath,
    IReadOnlyList<string> Arguments,
    IReadOnlyDictionary<string, string> Environment);

/// <summary>
/// Pure, Native-AOT-compatible local orchestration plan replacing the retired <c>Cadence.AppHost</c> SDK graph.
/// </summary>
public sealed record LocalDevPlan(
    string Profile,
    string EnvironmentName,
    string DatabaseConnectionString,
    bool UsesExternalPostgres,
    string OidcAuthority,
    string OidcAudience,
    bool UsesExternalOidc,
    IReadOnlyDictionary<string, LocalDevContainerSpec> Containers,
    IReadOnlyDictionary<string, LocalDevServiceSpec> Services,
    IReadOnlyDictionary<string, LocalDevFrontendSpec> Frontends);

/// <summary>
/// Builds and executes the local development orchestration plan (<c>cadence dev</c>) directly over
/// <see cref="ServiceTopology"/> and <see cref="Primitives.ProcessPrimitives"/> without <c>Aspire.Hosting.*</c>.
/// </summary>
public static partial class LocalDevOrchestrator
{
    /// <summary>
    /// Digest-pinned PostgreSQL 18 image matching <c>PostgresTestImage.Image</c> and <c>docker/docker-compose.yml</c> (ADR-2533).
    /// </summary>
    public const string DefaultPostgresImage =
        "postgres:18-alpine@sha256:10a5c69a83035ab5239f5620d708520e8b28f5aa1f2b20143e6024532edadfb5";

    /// <summary>
    /// Digest-pinned Keycloak image matching <c>docker/docker-compose.yml</c>.
    /// </summary>
    public const string DefaultKeycloakImage =
        "quay.io/keycloak/keycloak:26.8.2-3@sha256:7e66a96e4739239070aeaf72e4c5decf0f7f682cfc725b9f7ea2b336eaba38b3";

    /// <summary>
    /// Digest-pinned MinIO image matching <c>docker/docker-compose.yml</c>.
    /// </summary>
    public const string DefaultMinioImage =
        "minio/minio:RELEASE.2024-05-28T17-19-04Z@sha256:648817f3b321ec7a2f86c594ba468fa19eff8ee3ac17a07c03acf7a8a35fda33";

    private const string DefaultApiAudience = "cadence-api";
    private const string DefaultTrustedProxies = "127.0.0.1,::1";
    private const string DefaultAllowedHosts = "localhost,127.0.0.1,[::1]";
    private const int KeycloakPort = 8080;
    private const int MinioApiPort = 9000;
    private const int MinioConsolePort = 9001;
    private const int WebPort = 3000;
    private const int SubjectPortalPort = 5174;

    private static string LoopbackOrigin(int port) =>
        $"http://localhost:{port.ToString(CultureInfo.InvariantCulture)}";

    public static LocalDevPlan BuildPlan(params string[] args) =>
        BuildPlan(new LocalDevOptions { CommandLineArgs = args });

    public static LocalDevPlan BuildPlan(LocalDevOptions? options = null)
    {
        options ??= new LocalDevOptions();
        string repoRoot = ResolveRepoRoot(options.RepoRoot);
        var settings = MergeSettings(options);

        string rawProfile = FirstNonEmpty(
            options.Profile,
            GetSetting(settings, "AppHost:Profile", "AppHost__Profile")) ?? "full";
        string profile = rawProfile.Trim().ToLowerInvariant();
        if (profile is not ("full" or "core"))
        {
            throw new InvalidOperationException($"AppHost:Profile must be 'full' or 'core' (was '{profile}').");
        }

        bool full = profile == "full";
        string environmentName = FirstNonEmpty(
            options.EnvironmentName,
            GetSetting(settings, "ASPNETCORE_ENVIRONMENT")) ?? "Development";

        var composeImages = ReadComposeServiceImages(repoRoot);
        string postgresImage = composeImages.GetValueOrDefault("postgres", DefaultPostgresImage);
        string keycloakImage = composeImages.GetValueOrDefault("keycloak", DefaultKeycloakImage);
        string minioImage = composeImages.GetValueOrDefault("minio", DefaultMinioImage);

        var containers = new Dictionary<string, LocalDevContainerSpec>(StringComparer.Ordinal);

        string gatewaySecret = ResolveSecretOrHex(settings, "GATEWAY_SECRET", "gateway-secret", byteCount: 24);
        string auditLogSecretKey = ResolveSecretOrHex(settings, "AUDIT_LOG_SECRET_KEY", "audit-log-secret-key", byteCount: 24);
        string dataProtectionKey = ResolveSecretOrBase64(settings, "CADENCE_DATA_PROTECTION_KEY", "data-protection-key", byteCount: 32);
        string dataProtectionKeysPath = FirstNonEmpty(
            GetSetting(settings, "DataProtection:KeysDirectory", "DataProtection__KeysDirectory", "CADENCE_DATA_PROTECTION_KEYS_PATH"))
            ?? Path.Combine(Path.GetTempPath(), "cadence-dataprotection-keys");

        string demographicsEncryptionKey = ResolveSecretOrBase64(
            settings,
            "DemographicsEncryption__KeyBase64",
            "demographics-encryption-key",
            byteCount: 32);
        string randomizationAllocationKey = ResolveSecretOrBase64(
            settings,
            "RANDOMIZATION_ALLOCATION_KEY",
            "randomization-allocation-key",
            byteCount: 32);
        string cgtBarcodeHmacKey = ResolveSecretOrBase64(
            settings,
            "CGT_BARCODE_HMAC_KEY",
            "cgt-barcode-hmac-key",
            byteCount: 32);
        string biometricLivenessKey = ResolveSecretOrBase64(
            settings,
            "CADENCE_BIOMETRIC_LIVENESS_KEY",
            "biometric-liveness-key",
            byteCount: 32);

        string? externalConnectionString = FirstNonEmpty(
            options.ConnectionString,
            GetSetting(settings, "ConnectionStrings:cadence", "ConnectionStrings__cadence", "POSTGRES_CONNECTION_STRING"));

        bool usesExternalPostgres = !string.IsNullOrWhiteSpace(externalConnectionString);
        string databaseConnectionString;
        if (usesExternalPostgres)
        {
            databaseConnectionString = externalConnectionString!;
        }
        else
        {
            string postgresPassword = ResolveSecretOrHex(settings, null, "postgres-password", byteCount: 16);
            databaseConnectionString = $"Host=localhost;Port=5432;Database=cadence;Username=cadence;Password={postgresPassword}";
            containers["postgres"] = new LocalDevContainerSpec(
                Name: "postgres",
                Image: postgresImage,
                Ports: [(5432, 5432)],
                Environment: new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["POSTGRES_USER"] = "cadence",
                    ["POSTGRES_PASSWORD"] = postgresPassword,
                    ["POSTGRES_DB"] = "cadence",
                },
                BindMounts: [],
                CommandArgs: [],
                ReadinessUrl: null);
        }

        string oidcAudience = FirstNonEmpty(
            options.OidcAudience,
            GetSetting(settings, "AppHost:OidcAudience", "AppHost__OidcAudience", "OIDC_AUDIENCE")) ?? DefaultApiAudience;

        string? configuredAuthority = FirstNonEmpty(
            options.OidcAuthority,
            GetSetting(settings, "AppHost:OidcAuthority", "AppHost__OidcAuthority"));

        bool usesExternalOidc = !string.IsNullOrWhiteSpace(configuredAuthority);
        string oidcAuthority;
        string oidcRequireHttpsMetadata;
        string keycloakBaseUrl;
        string keycloakRealm;
        string? kernelKeycloakAdminUser = null;
        string? kernelKeycloakAdminPassword = null;

        if (usesExternalOidc)
        {
            string authority = configuredAuthority!;
            int realmStart = authority.IndexOf("/realms/", StringComparison.Ordinal);
            string realm = realmStart < 0 ? string.Empty : authority[(realmStart + "/realms/".Length)..].TrimEnd('/');
            if (!Uri.TryCreate(authority, UriKind.Absolute, out Uri? authorityUri)
                || authorityUri.Scheme is not ("http" or "https")
                || realm.Length == 0
                || realm.Contains('/', StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"AppHost:OidcAuthority must be a Keycloak realm URL such as http://localhost:8080/realms/cadence (was '{authority}').");
            }

            oidcAuthority = authority.TrimEnd('/');
            oidcRequireHttpsMetadata = (authorityUri.Scheme == "https").ToString().ToLowerInvariant();
            keycloakBaseUrl = authority[..realmStart];
            keycloakRealm = realm;

            string? externalAdminPw = GetSetting(settings, "KeycloakAdmin:AdminPassword", "KeycloakAdmin__AdminPassword");
            if (!string.IsNullOrEmpty(externalAdminPw))
            {
                kernelKeycloakAdminUser = GetSetting(settings, "KeycloakAdmin:AdminUsername", "KeycloakAdmin__AdminUsername") ?? "admin";
                kernelKeycloakAdminPassword = externalAdminPw;
            }
        }
        else
        {
            string keycloakAdmin = FirstNonEmpty(
                GetSetting(settings, "KeycloakAdmin:AdminUsername", "KeycloakAdmin__AdminUsername"),
                GetParameter(settings, "keycloak-admin")) ?? "admin";
            string keycloakAdminPassword = ResolveSecretOrHex(
                settings,
                "KeycloakAdmin__AdminPassword",
                "keycloak-admin-password",
                byteCount: 16);

            keycloakBaseUrl = LoopbackOrigin(KeycloakPort);
            keycloakRealm = "cadence";
            oidcAuthority = $"{keycloakBaseUrl}/realms/{keycloakRealm}";
            oidcRequireHttpsMetadata = "false";
            kernelKeycloakAdminUser = keycloakAdmin;
            kernelKeycloakAdminPassword = keycloakAdminPassword;

            string realmFile = Path.Combine(repoRoot, "docker", "cadence-realm.json");
            containers["keycloak"] = new LocalDevContainerSpec(
                Name: "keycloak",
                Image: keycloakImage,
                Ports: [(KeycloakPort, KeycloakPort)],
                Environment: new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["KEYCLOAK_ADMIN"] = keycloakAdmin,
                    ["KEYCLOAK_ADMIN_PASSWORD"] = keycloakAdminPassword,
                    ["KC_DB"] = "dev-file",
                    ["KC_HEALTH_ENABLED"] = "true",
                },
                BindMounts: [$"{realmFile}:/opt/keycloak/data/import/realm.json:ro"],
                CommandArgs: ["start-dev", "--import-realm"],
                ReadinessUrl: $"{oidcAuthority}/.well-known/openid-configuration");
        }

        string? fieldEncryptionKey = null;
        string? fieldLookupHashKey = null;
        string? sceSigningKey = null;
        string? imagingDeidSigningKey = null;
        string? imagingDeidPseudonymizationKey = null;

        if (full)
        {
            fieldEncryptionKey = ResolveSecretOrBase64(settings, "FIELD_ENCRYPTION_KEY", "field-encryption-key", byteCount: 32);
            fieldLookupHashKey = ResolveSecretOrBase64(settings, "FIELD_LOOKUP_HASH_KEY", "field-lookup-hash-key", byteCount: 32);
            sceSigningKey = ResolveSecretOrBase64(settings, "CADENCE_SCE_SIGNING_KEY", "sce-signing-key", byteCount: 32);
            imagingDeidSigningKey = ResolveSecretOrBase64(
                settings,
                "CADENCE_IMAGING_DEID_SIGNING_KEY",
                "imaging-deid-signing-key",
                byteCount: 32);
            imagingDeidPseudonymizationKey = ResolveSecretOrBase64(
                settings,
                "CADENCE_IMAGING_DEID_PSEUDONYMIZATION_KEY",
                "imaging-deid-pseudonymization-key",
                byteCount: 32);

            string minioRootUser = FirstNonEmpty(GetParameter(settings, "minio-root-user")) ?? "minio_admin";
            string minioRootPassword = ResolveSecretOrHex(settings, null, "minio-root-password", byteCount: 16);
            containers["minio"] = new LocalDevContainerSpec(
                Name: "minio",
                Image: minioImage,
                Ports: [(MinioApiPort, MinioApiPort), (MinioConsolePort, MinioConsolePort)],
                Environment: new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["MINIO_ROOT_USER"] = minioRootUser,
                    ["MINIO_ROOT_PASSWORD"] = minioRootPassword,
                },
                BindMounts: [],
                CommandArgs: ["server", "/data", "--console-address", $":{MinioConsolePort.ToString(CultureInfo.InvariantCulture)}"],
                ReadinessUrl: $"{LoopbackOrigin(MinioApiPort)}/minio/health/live");
        }

        string trustedProxies = FirstNonEmpty(GetSetting(settings, "CADENCE_TRUSTED_PROXIES")) ?? DefaultTrustedProxies;
        string allowedHosts = FirstNonEmpty(GetSetting(settings, "CADENCE_ALLOWED_HOSTS")) ?? DefaultAllowedHosts;
        string etmfStorageRoot = FirstNonEmpty(GetSetting(settings, "Storage:RootPath", "Storage__RootPath"))
            ?? Path.Combine(Path.GetTempPath(), "cadence-etmf-storage");

        var services = new Dictionary<string, LocalDevServiceSpec>(StringComparer.Ordinal);
        string executionUrl = $"http://localhost:{ServiceTopology.Get("execution").Port.ToString(CultureInfo.InvariantCulture)}";
        string etmfUrl = $"http://localhost:{ServiceTopology.Get("etmf").Port.ToString(CultureInfo.InvariantCulture)}";
        string kernelUrl = $"http://localhost:{ServiceTopology.Get("kernel").Port.ToString(CultureInfo.InvariantCulture)}";

        foreach (CadenceService topologyService in ServiceTopology.Services.Where(s => full || s.Core))
        {
            string baseUrl = $"http://localhost:{topologyService.Port.ToString(CultureInfo.InvariantCulture)}";
            var env = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["ASPNETCORE_URLS"] = baseUrl,
                ["GATEWAY_SECRET"] = gatewaySecret,
                ["AUDIT_LOG_SECRET_KEY"] = auditLogSecretKey,
                ["CADENCE_DATA_PROTECTION_KEY"] = dataProtectionKey,
                ["CADENCE_DATA_PROTECTION_KEYS_PATH"] = dataProtectionKeysPath,
                ["CADENCE_TRUSTED_PROXIES"] = trustedProxies,
                ["CADENCE_ALLOWED_HOSTS"] = allowedHosts,
            };

            if (topologyService.Database)
            {
                env["ConnectionStrings__cadence"] = databaseConnectionString;
                env["Database__MigrateOnStartup"] = "true";
            }

            switch (topologyService.Name)
            {
                case "execution":
                    env["DemographicsEncryption__KeyBase64"] = demographicsEncryptionKey;
                    env["RANDOMIZATION_ALLOCATION_KEY"] = randomizationAllocationKey;
                    env["CGT_BARCODE_HMAC_KEY"] = cgtBarcodeHmacKey;
                    env["KERNEL_SERVICE_URL"] = kernelUrl;
                    break;

                case "etmf":
                    env["EXECUTION_SERVICE_URL"] = executionUrl;
                    env["Storage__Provider"] = "filesystem";
                    env["Storage__RootPath"] = etmfStorageRoot;
                    break;

                case "ctms":
                    env["KERNEL_SERVICE_URL"] = kernelUrl;
                    break;

                case "knowledge":
                    env["KERNEL_SERVICE_URL"] = kernelUrl;
                    env["ETMF_SERVICE_URL"] = etmfUrl;
                    break;

                case "kernel":
                    env["ASPNETCORE_ENVIRONMENT"] = environmentName;
                    env["CADENCE_BIOMETRIC_LIVENESS_KEY"] = biometricLivenessKey;
                    if (kernelKeycloakAdminPassword is not null && kernelKeycloakAdminUser is not null)
                    {
                        env["KeycloakAdmin__BaseUrl"] = keycloakBaseUrl;
                        env["KeycloakAdmin__Realm"] = keycloakRealm;
                        env["KeycloakAdmin__AdminUsername"] = kernelKeycloakAdminUser;
                        env["KeycloakAdmin__AdminPassword"] = kernelKeycloakAdminPassword;
                    }

                    if (string.Equals(environmentName, "Development", StringComparison.OrdinalIgnoreCase))
                    {
                        env["Kernel__DevelopmentTenant__Code"] = "cadence-local";
                        env["Kernel__DevelopmentTenant__DemoData"] = "true";
                    }

                    break;

                case "interop":
                    env["FIELD_LOOKUP_HASH_KEY"] = fieldLookupHashKey!;
                    env["CADENCE_SCE_SIGNING_KEY"] = sceSigningKey!;
                    break;

                case "econsent":
                    env["FIELD_ENCRYPTION_KEY"] = fieldEncryptionKey!;
                    env["CADENCE_BIOMETRIC_LIVENESS_KEY"] = biometricLivenessKey;
                    break;

                case "imaging":
                    env["CADENCE_IMAGING_DEID_SIGNING_KEY"] = imagingDeidSigningKey!;
                    env["CADENCE_IMAGING_DEID_PSEUDONYMIZATION_KEY"] = imagingDeidPseudonymizationKey!;
                    break;

                case "payments":
                    env["FIELD_ENCRYPTION_KEY"] = fieldEncryptionKey!;
                    break;
            }

            services[topologyService.Name] = new LocalDevServiceSpec(
                Name: topologyService.Name,
                ProjectPath: ResolveServiceProjectPath(topologyService),
                Port: topologyService.Port,
                BaseUrl: baseUrl,
                HealthPath: "/healthz/ready",
                UsesDatabase: topologyService.Database,
                Environment: env);
        }

        string gatewayUrl = $"http://localhost:{ServiceTopology.GatewayPort.ToString(CultureInfo.InvariantCulture)}";
        var gatewayEnv = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["ASPNETCORE_URLS"] = gatewayUrl,
            ["GATEWAY_SECRET"] = gatewaySecret,
            ["CADENCE_DATA_PROTECTION_KEY"] = dataProtectionKey,
            ["CADENCE_DATA_PROTECTION_KEYS_PATH"] = dataProtectionKeysPath,
            ["CADENCE_TRUSTED_PROXIES"] = trustedProxies,
            ["CADENCE_ALLOWED_HOSTS"] = allowedHosts,
            ["OIDC_AUTHORITY"] = oidcAuthority,
            ["OIDC_AUDIENCE"] = oidcAudience,
            ["OIDC_REQUIRE_HTTPS_METADATA"] = oidcRequireHttpsMetadata,
        };

        foreach (CadenceService topologyService in ServiceTopology.Services)
        {
            gatewayEnv[topologyService.UrlVariable] =
                services.TryGetValue(topologyService.Name, out LocalDevServiceSpec? running)
                    ? running.BaseUrl
                    : $"http://localhost:{topologyService.Port.ToString(CultureInfo.InvariantCulture)}";
        }

        services["gateway"] = new LocalDevServiceSpec(
            Name: "gateway",
            ProjectPath: "apps/gateway/src/Cadence.Apps.Gateway.csproj",
            Port: ServiceTopology.GatewayPort,
            BaseUrl: gatewayUrl,
            HealthPath: "/healthz/live",
            UsesDatabase: false,
            Environment: gatewayEnv);

        var frontends = new Dictionary<string, LocalDevFrontendSpec>(StringComparer.Ordinal);
        string webBaseUrl = LoopbackOrigin(WebPort);
        frontends["web"] = new LocalDevFrontendSpec(
            Name: "web",
            WorkingDirectory: "apps/web",
            Port: WebPort,
            BaseUrl: webBaseUrl,
            HealthPath: "/cadence-clinical/",
            Arguments: ["--filter", "web", "exec", "vite", "--port", WebPort.ToString(CultureInfo.InvariantCulture), "--strictPort"],
            Environment: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["CADENCE_GATEWAY_URL"] = gatewayUrl,
                ["VITE_API_BASE_URL"] = webBaseUrl,
                ["VITE_KEYCLOAK_URL"] = keycloakBaseUrl,
                ["VITE_KEYCLOAK_REALM"] = keycloakRealm,
                ["VITE_KEYCLOAK_CLIENT_ID"] = "cadence-web",
            });

        if (full)
        {
            string portalBaseUrl = LoopbackOrigin(SubjectPortalPort);
            frontends["subject-portal"] = new LocalDevFrontendSpec(
                Name: "subject-portal",
                WorkingDirectory: "apps/subject-portal",
                Port: SubjectPortalPort,
                BaseUrl: portalBaseUrl,
                HealthPath: "/",
                Arguments: ["--filter", "subject-portal", "exec", "vite", "--port", SubjectPortalPort.ToString(CultureInfo.InvariantCulture), "--strictPort"],
                Environment: new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["CADENCE_GATEWAY_URL"] = gatewayUrl,
                    ["VITE_API_BASE_URL"] = portalBaseUrl,
                    ["VITE_KEYCLOAK_URL"] = keycloakBaseUrl,
                    ["VITE_KEYCLOAK_REALM"] = keycloakRealm,
                    ["VITE_KEYCLOAK_CLIENT_ID"] = "cadence-web",
                });
        }

        return new LocalDevPlan(
            Profile: profile,
            EnvironmentName: environmentName,
            DatabaseConnectionString: databaseConnectionString,
            UsesExternalPostgres: usesExternalPostgres,
            OidcAuthority: oidcAuthority,
            OidcAudience: oidcAudience,
            UsesExternalOidc: usesExternalOidc,
            Containers: containers,
            Services: services,
            Frontends: frontends);
    }

    public static string DescribePlan(LocalDevPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);

        var lines = new List<string>
        {
            $"Profile: {plan.Profile} (Environment={plan.EnvironmentName})",
            $"PostgreSQL: {(plan.UsesExternalPostgres ? "external ConnectionStrings:cadence" : $"container {plan.Containers["postgres"].Image}")}",
            $"OIDC: {plan.OidcAuthority} ({(plan.UsesExternalOidc ? "external" : $"container {plan.Containers["keycloak"].Image}")})",
            $"Containers ({plan.Containers.Count.ToString(CultureInfo.InvariantCulture)}): {(plan.Containers.Count == 0 ? "none" : string.Join(", ", plan.Containers.Values.Select(c => $"{c.Name} [{string.Join(",", c.Ports.Select(p => $"{p.HostPort}:{p.ContainerPort}"))}]")))}",
            $"Services ({plan.Services.Count.ToString(CultureInfo.InvariantCulture)}): {string.Join(", ", plan.Services.Values.OrderBy(s => s.Port).Select(s => $"{s.Name}:{s.Port}"))}",
            $"Frontends ({plan.Frontends.Count.ToString(CultureInfo.InvariantCulture)}): {string.Join(", ", plan.Frontends.Values.OrderBy(f => f.Port).Select(f => $"{f.Name}:{f.Port}"))}",
        };
        return string.Join(Environment.NewLine, lines);
    }

    public static string ResolveServiceProjectPath(CadenceService service)
    {
        ArgumentNullException.ThrowIfNull(service);

        if (string.Equals(service.Name, "kernel", StringComparison.Ordinal))
        {
            return "apps/kernel-api/src/Cadence.Kernel.Host.csproj";
        }

        string pascal = char.ToUpperInvariant(service.Name[0]) + service.Name[1..];
        return $"apps/{service.Directory}/src/Cadence.Apps.{pascal}.csproj";
    }
}
