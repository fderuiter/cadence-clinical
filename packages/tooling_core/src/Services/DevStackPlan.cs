using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Cadence.Topology;

namespace Cadence.ToolingCore.Services;

public sealed record DevContainerSpec(
    string Name,
    string ContainerName,
    string Image,
    IReadOnlyList<(int HostPort, int ContainerPort)> Ports,
    IReadOnlyDictionary<string, string> Environment,
    IReadOnlyList<string> BindMounts,
    IReadOnlyList<string> Arguments,
    string? ReadinessProbe);

public sealed record DevProjectSpec(
    string Name,
    string ProjectPath,
    int Port,
    string HealthPath,
    IReadOnlyDictionary<string, string> Environment);

public sealed record DevViteAppSpec(
    string Name,
    string FilterName,
    string WorkingDirectory,
    int Port,
    string HealthPath,
    IReadOnlyDictionary<string, string> Environment);

/// <summary>
/// Pure, reflection-free local development orchestration plan built over <see cref="ServiceTopology"/> and
/// <c>docker/docker-compose.yml</c>. Used by <c>cadence dev</c> and verified without spawning processes in unit tests.
/// </summary>
public sealed partial record DevStackPlan(
    string Profile,
    string EnvironmentName,
    bool UsesExternalDatabase,
    string DatabaseConnectionString,
    bool UsesExternalOidc,
    string OidcAuthority,
    IReadOnlyList<DevContainerSpec> Containers,
    IReadOnlyList<DevProjectSpec> Projects,
    IReadOnlyList<DevViteAppSpec> ViteApps)
{
    public const string DefaultPostgresImage = "postgres:18-alpine@sha256:10a5c69a83035ab5239f5620d708520e8b28f5aa1f2b20143e6024532edadfb5";
    public const string DefaultKeycloakImage = "quay.io/keycloak/keycloak:26.8.2-3@sha256:7e66a96e4739239070aeaf72e4c5decf0f7f682cfc725b9f7ea2b336eaba38b3";
    public const string DefaultMinioImage = "minio/minio:RELEASE.2024-05-28T17-19-04Z@sha256:648817f3b321ec7a2f86c594ba468fa19eff8ee3ac17a07c03acf7a8a35fda33";

    public const string ApiAudience = "cadence-api";
    public const int PostgresPort = 5432;
    public const int KeycloakPort = 8080;
    public const int MinioApiPort = 9000;
    public const int MinioConsolePort = 9001;
    public const int WebPort = 3000;
    public const int SubjectPortalPort = 5174;

    public IReadOnlyDictionary<string, DevContainerSpec> ContainersByName { get; } =
        Containers.ToDictionary(c => c.Name, StringComparer.Ordinal);

    public IReadOnlyDictionary<string, DevProjectSpec> ProjectsByName { get; } =
        Projects.ToDictionary(p => p.Name, StringComparer.Ordinal);

    public IReadOnlyDictionary<string, DevViteAppSpec> ViteAppsByName { get; } =
        ViteApps.ToDictionary(v => v.Name, StringComparer.Ordinal);

    public static DevStackPlan Build(
        string repoRoot,
        IReadOnlyDictionary<string, string?>? settings = null,
        bool requireSecrets = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);

        var normalized = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        if (settings is not null)
        {
            foreach (KeyValuePair<string, string?> pair in settings)
            {
                normalized[NormalizeKey(pair.Key)] = pair.Value;
            }
        }

        string? Get(params string[] keys)
        {
            foreach (string key in keys)
            {
                if (normalized.TryGetValue(NormalizeKey(key), out string? value) && !string.IsNullOrWhiteSpace(value))
                {
                    return value;
                }
            }

            return null;
        }

        var missingSecrets = new List<string>();
        string RequireSecret(string primaryEnvKey, string parameterName)
        {
            string? configured = Get(primaryEnvKey, $"Parameters:{parameterName}");
            if (!string.IsNullOrEmpty(configured))
            {
                return configured;
            }

            if (requireSecrets)
            {
                missingSecrets.Add($"{primaryEnvKey} (or Parameters__{parameterName})");
            }

            return $"<parameter:{parameterName}>";
        }

        string profile = (Get("profile", "AppHost:Profile") ?? "full").Trim().ToLowerInvariant();
        if (profile is not ("full" or "core"))
        {
            throw new InvalidOperationException($"AppHost:Profile must be 'full' or 'core' (was '{profile}').");
        }

        bool full = profile == "full";
        string environmentName = Get("ASPNETCORE_ENVIRONMENT", "DOTNET_ENVIRONMENT") ?? "Development";
        bool isDevelopment = string.Equals(environmentName, "Development", StringComparison.OrdinalIgnoreCase);

        var composeImages = ReadComposeImages(repoRoot);
        string postgresImage = composeImages.GetValueOrDefault("postgres") ?? DefaultPostgresImage;
        string keycloakImage = composeImages.GetValueOrDefault("keycloak") ?? DefaultKeycloakImage;
        string minioImage = composeImages.GetValueOrDefault("minio") ?? DefaultMinioImage;

        string gatewaySecret = RequireSecret("GATEWAY_SECRET", "gateway-secret");
        string auditLogSecretKey = RequireSecret("AUDIT_LOG_SECRET_KEY", "audit-log-secret-key");
        string dataProtectionKey = RequireSecret("CADENCE_DATA_PROTECTION_KEY", "data-protection-key");
        string demographicsEncryptionKey = RequireSecret("DemographicsEncryption:KeyBase64", "demographics-encryption-key");
        string randomizationAllocationKey = RequireSecret("RANDOMIZATION_ALLOCATION_KEY", "randomization-allocation-key");
        string cgtBarcodeHmacKey = RequireSecret("CGT_BARCODE_HMAC_KEY", "cgt-barcode-hmac-key");
        string biometricLivenessKey = RequireSecret("CADENCE_BIOMETRIC_LIVENESS_KEY", "biometric-liveness-key");

        string dataProtectionKeysPath = Get("DataProtection:KeysDirectory", "CADENCE_DATA_PROTECTION_KEYS_PATH")
            ?? Path.Combine(Path.GetTempPath(), "cadence-dataprotection-keys");
        string trustedProxies = Get("CADENCE_TRUSTED_PROXIES") ?? "127.0.0.1,::1";
        string allowedHosts = Get("CADENCE_ALLOWED_HOSTS") ?? "localhost,127.0.0.1,[::1]";
        string etmfStorageRoot = Get("Storage:RootPath")
            ?? Path.Combine(Path.GetTempPath(), "cadence-etmf-storage");

        var containers = new List<DevContainerSpec>();

        string? configuredConnection = Get("connection-string", "ConnectionStrings:cadence");
        bool usesExternalDatabase = !string.IsNullOrEmpty(configuredConnection);
        string databaseConnectionString;
        if (usesExternalDatabase)
        {
            databaseConnectionString = configuredConnection!;
        }
        else
        {
            string postgresUser = Get("POSTGRES_USER") ?? "cadence";
            string postgresPassword = Get("POSTGRES_PASSWORD", "Parameters:postgres-password") ?? EphemeralHex();
            databaseConnectionString = $"Host=127.0.0.1;Port={PostgresPort};Database=cadence;Username={postgresUser};Password={postgresPassword}";
            containers.Add(new DevContainerSpec(
                Name: "postgres",
                ContainerName: "cadence-dev-postgres",
                Image: postgresImage,
                Ports: [(PostgresPort, 5432)],
                Environment: new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["POSTGRES_USER"] = postgresUser,
                    ["POSTGRES_PASSWORD"] = postgresPassword,
                    ["POSTGRES_DB"] = "cadence",
                },
                BindMounts: [],
                Arguments: [],
                ReadinessProbe: "postgres"));
        }

        string? configuredAuthority = Get("oidc-authority", "AppHost:OidcAuthority");
        bool usesExternalOidc = !string.IsNullOrEmpty(configuredAuthority);
        string oidcAuthority;
        string oidcAudience;
        string oidcRequireHttpsMetadata;
        string webKeycloakUrl;
        string webKeycloakRealm;
        Dictionary<string, string>? kernelKeycloakAdminEnv = null;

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

            string keycloakUrl = authority[..realmStart];
            oidcAuthority = authority.TrimEnd('/');
            oidcAudience = Get("oidc-audience", "AppHost:OidcAudience") ?? ApiAudience;
            oidcRequireHttpsMetadata = (authorityUri.Scheme == "https").ToString().ToLowerInvariant();
            webKeycloakUrl = keycloakUrl;
            webKeycloakRealm = realm;

            if (Get("KeycloakAdmin:AdminPassword") is { Length: > 0 } configuredAdminPassword)
            {
                kernelKeycloakAdminEnv = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["KeycloakAdmin__BaseUrl"] = keycloakUrl,
                    ["KeycloakAdmin__Realm"] = realm,
                    ["KeycloakAdmin__AdminUsername"] = Get("KeycloakAdmin:AdminUsername") ?? "admin",
                    ["KeycloakAdmin__AdminPassword"] = configuredAdminPassword,
                };
            }
        }
        else
        {
            string keycloakAdmin = Get("KEYCLOAK_ADMIN", "KeycloakAdmin:AdminUsername", "Parameters:keycloak-admin") ?? "admin";
            string keycloakAdminPassword = Get("KEYCLOAK_ADMIN_PASSWORD", "KeycloakAdmin:AdminPassword", "Parameters:keycloak-admin-password")
                ?? EphemeralHex();
            string keycloakHttp = $"http://localhost:{KeycloakPort}";
            string realmPath = Path.Combine(repoRoot, "docker", "cadence-realm.json");
            oidcAuthority = $"{keycloakHttp}/realms/cadence";
            oidcAudience = ApiAudience;
            oidcRequireHttpsMetadata = "false";
            webKeycloakUrl = keycloakHttp;
            webKeycloakRealm = "cadence";
            kernelKeycloakAdminEnv = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["KeycloakAdmin__BaseUrl"] = keycloakHttp,
                ["KeycloakAdmin__Realm"] = "cadence",
                ["KeycloakAdmin__AdminUsername"] = keycloakAdmin,
                ["KeycloakAdmin__AdminPassword"] = keycloakAdminPassword,
            };

            containers.Add(new DevContainerSpec(
                Name: "keycloak",
                ContainerName: "cadence-dev-keycloak",
                Image: keycloakImage,
                Ports: [(KeycloakPort, 8080)],
                Environment: new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["KEYCLOAK_ADMIN"] = keycloakAdmin,
                    ["KEYCLOAK_ADMIN_PASSWORD"] = keycloakAdminPassword,
                    ["KC_DB"] = "dev-file",
                    ["KC_HEALTH_ENABLED"] = "true",
                },
                BindMounts: [$"{realmPath}:/opt/keycloak/data/import/realm.json:ro"],
                Arguments: ["start-dev", "--import-realm"],
                ReadinessProbe: $"{oidcAuthority}/.well-known/openid-configuration"));
        }

        string? fieldEncryptionKey = null;
        string? fieldLookupHashKey = null;
        string? sceSigningKey = null;
        string? imagingDeidSigningKey = null;
        string? imagingDeidPseudonymizationKey = null;

        if (full)
        {
            fieldEncryptionKey = RequireSecret("FIELD_ENCRYPTION_KEY", "field-encryption-key");
            fieldLookupHashKey = RequireSecret("FIELD_LOOKUP_HASH_KEY", "field-lookup-hash-key");
            sceSigningKey = RequireSecret("CADENCE_SCE_SIGNING_KEY", "sce-signing-key");
            imagingDeidSigningKey = RequireSecret("CADENCE_IMAGING_DEID_SIGNING_KEY", "imaging-deid-signing-key");
            imagingDeidPseudonymizationKey = RequireSecret("CADENCE_IMAGING_DEID_PSEUDONYMIZATION_KEY", "imaging-deid-pseudonymization-key");

            string minioRootUser = Get("MINIO_ROOT_USER", "Parameters:minio-root-user") ?? "minio_admin";
            string minioRootPassword = Get("MINIO_ROOT_PASSWORD", "Parameters:minio-root-password") ?? EphemeralHex();
            containers.Add(new DevContainerSpec(
                Name: "minio",
                ContainerName: "cadence-dev-minio",
                Image: minioImage,
                Ports: [(MinioApiPort, 9000), (MinioConsolePort, 9001)],
                Environment: new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["MINIO_ROOT_USER"] = minioRootUser,
                    ["MINIO_ROOT_PASSWORD"] = minioRootPassword,
                },
                BindMounts: [],
                Arguments: ["server", "/data", "--console-address", ":9001"],
                ReadinessProbe: $"http://localhost:{MinioApiPort}/minio/health/live"));
        }

        if (missingSecrets.Count > 0)
        {
            throw new InvalidOperationException(
                $"Missing required secret environment variables for profile '{profile}': {string.Join(", ", missingSecrets)}.");
        }

        var projects = new List<DevProjectSpec>();
        IEnumerable<CadenceService> selectedServices = full
            ? ServiceTopology.Services
            : ServiceTopology.Services.Where(s => s.Core);

        string kernelUrl = $"http://localhost:{ServiceTopology.Get("kernel").Port}";
        string executionUrl = $"http://localhost:{ServiceTopology.Get("execution").Port}";
        string etmfUrl = $"http://localhost:{ServiceTopology.Get("etmf").Port}";

        foreach (CadenceService service in selectedServices)
        {
            var env = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["ASPNETCORE_URLS"] = $"http://localhost:{service.Port}",
                ["GATEWAY_SECRET"] = gatewaySecret,
                ["AUDIT_LOG_SECRET_KEY"] = auditLogSecretKey,
                ["CADENCE_DATA_PROTECTION_KEY"] = dataProtectionKey,
                ["CADENCE_DATA_PROTECTION_KEYS_PATH"] = dataProtectionKeysPath,
                ["CADENCE_TRUSTED_PROXIES"] = trustedProxies,
                ["CADENCE_ALLOWED_HOSTS"] = allowedHosts,
            };

            if (service.Database)
            {
                env["ConnectionStrings__cadence"] = databaseConnectionString;
                env["Database__MigrateOnStartup"] = "true";
            }

            switch (service.Name)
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
                    if (kernelKeycloakAdminEnv is not null)
                    {
                        foreach (KeyValuePair<string, string> pair in kernelKeycloakAdminEnv)
                        {
                            env[pair.Key] = pair.Value;
                        }
                    }

                    if (isDevelopment)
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

            projects.Add(new DevProjectSpec(
                Name: service.Name,
                ProjectPath: ResolveServiceProjectPath(service),
                Port: service.Port,
                HealthPath: "/healthz/ready",
                Environment: env));
        }

        string gatewayUrl = $"http://localhost:{ServiceTopology.GatewayPort}";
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

        foreach (CadenceService service in ServiceTopology.Services)
        {
            gatewayEnv[service.UrlVariable] = $"http://localhost:{service.Port}";
        }

        projects.Add(new DevProjectSpec(
            Name: "gateway",
            ProjectPath: "apps/gateway/src/Cadence.Apps.Gateway.csproj",
            Port: ServiceTopology.GatewayPort,
            HealthPath: "/healthz/live",
            Environment: gatewayEnv));

        var viteApps = new List<DevViteAppSpec>
        {
            new(
                Name: "web",
                FilterName: "web",
                WorkingDirectory: "apps/web",
                Port: WebPort,
                HealthPath: "/cadence-clinical/",
                Environment: new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["CADENCE_GATEWAY_URL"] = gatewayUrl,
                    ["VITE_API_BASE_URL"] = $"http://localhost:{WebPort}",
                    ["VITE_KEYCLOAK_URL"] = webKeycloakUrl,
                    ["VITE_KEYCLOAK_REALM"] = webKeycloakRealm,
                    ["VITE_KEYCLOAK_CLIENT_ID"] = "cadence-web",
                }),
        };

        if (full)
        {
            viteApps.Add(new DevViteAppSpec(
                Name: "subject-portal",
                FilterName: "subject-portal",
                WorkingDirectory: "apps/subject-portal",
                Port: SubjectPortalPort,
                HealthPath: "/",
                Environment: new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["CADENCE_GATEWAY_URL"] = gatewayUrl,
                    ["VITE_API_BASE_URL"] = $"http://localhost:{SubjectPortalPort}",
                    ["VITE_KEYCLOAK_URL"] = webKeycloakUrl,
                    ["VITE_KEYCLOAK_REALM"] = webKeycloakRealm,
                    ["VITE_KEYCLOAK_CLIENT_ID"] = "cadence-web",
                }));
        }

        return new DevStackPlan(
            Profile: profile,
            EnvironmentName: environmentName,
            UsesExternalDatabase: usesExternalDatabase,
            DatabaseConnectionString: databaseConnectionString,
            UsesExternalOidc: usesExternalOidc,
            OidcAuthority: oidcAuthority,
            Containers: containers,
            Projects: projects,
            ViteApps: viteApps);
    }
}
