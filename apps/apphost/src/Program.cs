using System;
using System.Collections.Generic;
using System.Linq;

using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.JavaScript;

using Cadence.Topology;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

var builder = DistributedApplication.CreateBuilder(args);

// Profiles (#4991). `full` (the default) runs every service. `core` runs what the Clinical Canvas calls today: the
// kernel API host, platform host, etmf, ctms, knowledge, the gateway and the web app. Choose one with `-- --AppHost:Profile=core` or
// AppHost__Profile=core.
string profile = (builder.Configuration["AppHost:Profile"] ?? "full").Trim().ToLowerInvariant();
if (profile is not ("full" or "core"))
{
    throw new InvalidOperationException($"AppHost:Profile must be 'full' or 'core' (was '{profile}').");
}

bool full = profile == "full";

// Credentials are Aspire parameters, never literals: set them with `dotnet user-secrets` on this project
// (Parameters:<name>) or as Parameters__<name> environment variables. Aspire prompts for any missing value in the
// dashboard instead of starting with a well-known default. Only the parameters the chosen resources use are
// declared, so a core run never asks for the MinIO or field-protection keys.

// Shared service secrets (Parameters:gateway-secret must be at least 32 characters).
var gatewaySecret = builder.AddParameter("gateway-secret", secret: true);
var auditLogSecretKey = builder.AddParameter("audit-log-secret-key", secret: true);
var dataProtectionKey = builder.AddParameter("data-protection-key", secret: true);
string dataProtectionKeysPath = builder.Configuration["DataProtection:KeysDirectory"]
    ?? builder.Configuration["CADENCE_DATA_PROTECTION_KEYS_PATH"]
    ?? System.IO.Path.Combine(System.IO.Path.GetTempPath(), "cadence-dataprotection-keys");

// Execution refuses to start without a base64 AES key of 16, 24 or 32 bytes (`openssl rand -base64 32`).
var demographicsEncryptionKey = builder.AddParameter("demographics-encryption-key", secret: true);
var randomizationAllocationKey = builder.AddParameter("randomization-allocation-key", secret: true);
var cgtBarcodeHmacKey = builder.AddParameter("cgt-barcode-hmac-key", secret: true);
// Kernel (biometric liveness issuance) and eConsent/Beacon (consent verification) share a 32-byte base64 HMAC key (ADR-2660).
var biometricLivenessKey = builder.AddParameter("biometric-liveness-key", secret: true);
// Beacon comprehension attestation HMAC key (32-byte base64), isolated participant-edge step-up signing secret,
// and dedicated non-staff mutual HMAC key between Cadence.Beacon.Portal and Cadence.Platform.Host.
var beaconComprehensionTokenKey = builder.AddParameter("beacon-comprehension-token-key", secret: true);
var beaconPortalSignatureSecret = builder.AddParameter("beacon-portal-signature-secret", secret: true);
var beaconEdgeInternalKey = builder.AddParameter("beacon-edge-internal-key", secret: true);

// Clinical Kernel Modular Monolith: single relational database with schema partitioning (ADR-2244, ADR-2247).
// When a cadence connection string is configured, the services use that existing PostgreSQL database and no
// container starts. Otherwise the AppHost runs PostgreSQL, with pgAdmin, in a container.
Func<IResourceBuilder<ProjectResource>, IResourceBuilder<ProjectResource>> useDatabase;
if (builder.Configuration.GetConnectionString("cadence") is { Length: > 0 })
{
    var existingDatabase = builder.AddConnectionString("cadence");
    useDatabase = project => project.WithReference(existingDatabase);
}
else
{
    // The image docker compose runs and the tests qualify (ADR-2533); PostgresVersionPinTests checks it.
    var cadenceDb = builder.AddPostgres("postgres")
        .WithImageTag("18-alpine")
        .WithImageSHA256("10a5c69a83035ab5239f5620d708520e8b28f5aa1f2b20143e6024532edadfb5") // pragma: allowlist secret
        .WithDataVolume()
        .WithPgAdmin()
        .AddDatabase("cadence");
    useDatabase = project => project.WithReference(cadenceDb).WaitFor(cadenceDb);
}

// Identity. With AppHost:OidcAuthority set to an existing Keycloak realm URL (http://host:port/realms/<realm>), the
// gateway and the web app use it and no container starts; otherwise the AppHost runs Keycloak with the same realm
// docker compose imports: clients, roles and local test users (docs/LOCAL_DEV_ENVIRONMENT.md). The gateway accepts
// only tokens with the API audience the realm gives cadence-web tokens (#5037); AppHost:OidcAudience overrides it for
// an existing realm.
const string ApiAudience = "cadence-api";
const string ParticipantPortalAudience = "cadence-beacon-portal";
Action<IResourceBuilder<ProjectResource>> useOidcOnGateway;
Action<IResourceBuilder<ProjectResource>> useOidcOnBeaconPortal;
Action<IResourceBuilder<ProjectResource>> useKeycloakAdminOnKernel;
Action<IResourceBuilder<ViteAppResource>> useOidcOnWeb;
if (builder.Configuration["AppHost:OidcAuthority"] is { Length: > 0 } authority)
{
    int realmStart = authority.IndexOf("/realms/", StringComparison.Ordinal);
    string realm = realmStart < 0 ? string.Empty : authority[(realmStart + "/realms/".Length)..].TrimEnd('/');
    if (!Uri.TryCreate(authority, UriKind.Absolute, out var authorityUri)
        || authorityUri.Scheme is not ("http" or "https")
        || realm.Length == 0
        || realm.Contains('/', StringComparison.Ordinal))
    {
        throw new InvalidOperationException(
            $"AppHost:OidcAuthority must be a Keycloak realm URL such as http://localhost:8080/realms/cadence (was '{authority}').");
    }

    string keycloakUrl = authority[..realmStart];
    useOidcOnGateway = gateway => gateway
        .WithEnvironment("OIDC_AUTHORITY", authority.TrimEnd('/'))
        .WithEnvironment("OIDC_AUDIENCE", builder.Configuration["AppHost:OidcAudience"] is { Length: > 0 } audience ? audience : ApiAudience)
        .WithEnvironment("OIDC_REQUIRE_HTTPS_METADATA", (authorityUri.Scheme == "https").ToString().ToLowerInvariant());
    useOidcOnBeaconPortal = portal => portal
        .WithEnvironment("OIDC_AUTHORITY", authority.TrimEnd('/'))
        .WithEnvironment("OIDC_AUDIENCE", ParticipantPortalAudience)
        .WithEnvironment("OIDC_REQUIRE_HTTPS_METADATA", (authorityUri.Scheme == "https").ToString().ToLowerInvariant());
    useKeycloakAdminOnKernel = kernelResource =>
    {
        if (builder.Configuration["KeycloakAdmin:AdminPassword"] is { Length: > 0 } configuredAdminPassword)
        {
            kernelResource
                .WithEnvironment("KeycloakAdmin__BaseUrl", keycloakUrl)
                .WithEnvironment("KeycloakAdmin__Realm", realm)
                .WithEnvironment("KeycloakAdmin__AdminUsername", builder.Configuration["KeycloakAdmin:AdminUsername"] ?? "admin")
                .WithEnvironment("KeycloakAdmin__AdminPassword", configuredAdminPassword);
        }
    };
    useOidcOnWeb = web => web
        .WithEnvironment("VITE_KEYCLOAK_URL", keycloakUrl)
        .WithEnvironment("VITE_KEYCLOAK_REALM", realm);
}
else
{
    var keycloakAdmin = builder.AddParameter("keycloak-admin");
    var keycloakAdminPassword = builder.AddParameter("keycloak-admin-password", secret: true);
    var keycloak = builder.AddContainer("keycloak", "quay.io/keycloak/keycloak", "26.0")
        .WithHttpEndpoint(port: 8080, targetPort: 8080, name: "http")
        .WithEnvironment("KEYCLOAK_ADMIN", keycloakAdmin)
        .WithEnvironment("KEYCLOAK_ADMIN_PASSWORD", keycloakAdminPassword)
        .WithEnvironment("KC_DB", "dev-file")
        .WithEnvironment("KC_HEALTH_ENABLED", "true")
        .WithBindMount("../../../docker/cadence-realm.json", "/opt/keycloak/data/import/realm.json", isReadOnly: true)
        .WithArgs("start-dev", "--import-realm");
    var keycloakHttp = keycloak.GetEndpoint("http");
    useOidcOnGateway = gateway => gateway
        .WithEnvironment("OIDC_AUTHORITY", ReferenceExpression.Create($"{keycloakHttp}/realms/cadence"))
        .WithEnvironment("OIDC_AUDIENCE", ApiAudience)
        .WithEnvironment("OIDC_REQUIRE_HTTPS_METADATA", "false");
    useOidcOnBeaconPortal = portal => portal
        .WithEnvironment("OIDC_AUTHORITY", ReferenceExpression.Create($"{keycloakHttp}/realms/cadence"))
        .WithEnvironment("OIDC_AUDIENCE", ParticipantPortalAudience)
        .WithEnvironment("OIDC_REQUIRE_HTTPS_METADATA", "false");
    useKeycloakAdminOnKernel = kernelResource => kernelResource
        .WithEnvironment("KeycloakAdmin__BaseUrl", keycloakHttp)
        .WithEnvironment("KeycloakAdmin__Realm", "cadence")
        .WithEnvironment("KeycloakAdmin__AdminUsername", keycloakAdmin)
        .WithEnvironment("KeycloakAdmin__AdminPassword", keycloakAdminPassword);
    useOidcOnWeb = web => web
        .WithEnvironment("VITE_KEYCLOAK_URL", keycloakHttp)
        .WithEnvironment("VITE_KEYCLOAK_REALM", "cadence");
}

// Product services, from the service topology manifest (#5315). Each one listens on the host port docker compose
// publishes it on, so the gateway's Development defaults, the web apps and docs/LOCAL_DEV_ENVIRONMENT.md hold for both.
// Every service verifies gateway-signed identity with GATEWAY_SECRET and validates AUDIT_LOG_SECRET_KEY at startup.
// Services backed by PostgreSQL get ConnectionStrings__cadence from the database reference and apply their own migrations
// on start, as in docker compose.
var routes = new List<(string Variable, IResourceBuilder<ProjectResource> Service)>();
string trustedProxies = builder.Configuration["CADENCE_TRUSTED_PROXIES"] is { Length: > 0 } configuredTrustedProxies
    ? configuredTrustedProxies
    : "127.0.0.1,::1";
string allowedHosts = builder.Configuration["CADENCE_ALLOWED_HOSTS"] is { Length: > 0 } configuredAllowedHosts
    ? configuredAllowedHosts
    : "localhost,127.0.0.1,[::1]";

// Aspire 17 obsoletes AddProject<TProject> in favour of AddDotnetProject (Aspire.Hosting.Dotnet), whose
// DotnetProjectResource is an ExecutableResource rather than a ProjectResource. The AppHost keeps its ProjectResource
// model during Aspire's staged migration (ASPIRE012, ADR-PLATFORM-20261207-dotnet-11-platform-upgrade); this is the
// only call site of the obsolete API.
IResourceBuilder<ProjectResource> Project<TProject>(string name)
    where TProject : IProjectMetadata, new()
{
#pragma warning disable CS0618 // AddProject<TProject> is obsolete in Aspire 17; see the comment above.
    return builder.AddProject<TProject>(name);
#pragma warning restore CS0618
}

IResourceBuilder<ProjectResource> Service(IResourceBuilder<ProjectResource> project)
{
    var service = ServiceTopology.Get(project.Resource.Name);
    project
        .WithHttpEndpoint(port: service.Port, name: "http")
        .WithHttpHealthCheck("/healthz/ready")
        .WithEnvironment("GATEWAY_SECRET", gatewaySecret)
        .WithEnvironment("AUDIT_LOG_SECRET_KEY", auditLogSecretKey)
        .WithEnvironment("CADENCE_DATA_PROTECTION_KEY", dataProtectionKey)
        .WithEnvironment("CADENCE_DATA_PROTECTION_KEYS_PATH", dataProtectionKeysPath)
        .WithEnvironment("CADENCE_TRUSTED_PROXIES", trustedProxies)
        .WithEnvironment("CADENCE_ALLOWED_HOSTS", allowedHosts);

    if (service.Database)
    {
        useDatabase(project
            .WithEnvironment("Database__MigrateOnStartup", "true"));
    }

    routes.Add((service.UrlVariable, project));
    return project;
}

var platformHost = Service(Project<Projects.Cadence_Platform_Host>("platform-host"))
    .WithEnvironment("DemographicsEncryption__KeyBase64", demographicsEncryptionKey)
    .WithEnvironment("RANDOMIZATION_ALLOCATION_KEY", randomizationAllocationKey)
    .WithEnvironment("CGT_BARCODE_HMAC_KEY", cgtBarcodeHmacKey)
    .WithEnvironment("CADENCE_BIOMETRIC_LIVENESS_KEY", biometricLivenessKey)
    .WithEnvironment("BEACON_COMPREHENSION_TOKEN_KEY", beaconComprehensionTokenKey)
    .WithEnvironment("BEACON_EDGE_INTERNAL_KEY", beaconEdgeInternalKey);
string etmfStorageRoot = builder.Configuration["Storage:RootPath"]
    ?? System.IO.Path.Combine(System.IO.Path.GetTempPath(), "cadence-etmf-storage");
var etmf = Service(Project<Projects.Cadence_Apps_Etmf>("etmf"))
    .WithEnvironment("PLATFORM_HOST_SERVICE_URL", platformHost.GetEndpoint("http"))
    .WithEnvironment("Storage__Provider", "filesystem")
    .WithEnvironment("Storage__RootPath", etmfStorageRoot);
var ctms = Service(Project<Projects.Cadence_Apps_Ctms>("ctms"));
var knowledge = Service(Project<Projects.Cadence_Apps_Knowledge>("knowledge"));
// The local realm's users sign in with tenant code cadence-local (ADR-2514); the kernel host provisions that tenant on
// start, in Development only (ADR-2542), with the demo study and the realm users' grants (ADR-2543). A project resource
// does not inherit the AppHost's environment, so the kernel is given it, and the tenant settings only when that
// environment is Development.
var kernel = Service(Project<Projects.Cadence_Kernel_Host>("kernel"))
    .WithEnvironment("ASPNETCORE_ENVIRONMENT", builder.Environment.EnvironmentName)
    .WithEnvironment("CADENCE_BIOMETRIC_LIVENESS_KEY", biometricLivenessKey);
useKeycloakAdminOnKernel(kernel);
platformHost
    .WaitFor(kernel)
    .WithEnvironment("KERNEL_SERVICE_URL", kernel.GetEndpoint("http"));
ctms.WithEnvironment("KERNEL_SERVICE_URL", kernel.GetEndpoint("http"));
knowledge
    .WithEnvironment("KERNEL_SERVICE_URL", kernel.GetEndpoint("http"))
    .WithEnvironment("ETMF_SERVICE_URL", etmf.GetEndpoint("http"));
if (builder.Environment.IsDevelopment())
{
    kernel.WithEnvironment("Kernel__DevelopmentTenant__Code", "cadence-local");
    kernel.WithEnvironment("Kernel__DevelopmentTenant__DemoData", "true");
}

IResourceBuilder<ProjectResource>? imaging = null;
if (full)
{
    // Secrets at rest, per ADR-2494. Econsent and payments encrypt fields with the field encryption key, and
    // interop hashes device-token lookups with the lookup hash key. Both are base64 of 32 random bytes.
    var fieldEncryptionKey = builder.AddParameter("field-encryption-key", secret: true);
    var fieldLookupHashKey = builder.AddParameter("field-lookup-hash-key", secret: true);
    var sceSigningKey = builder.AddParameter("sce-signing-key", secret: true);
    // Imaging signs de-identification certificates with one key and pseudonymizes DICOM UIDs with another (#5399).
    var imagingDeidSigningKey = builder.AddParameter("imaging-deid-signing-key", secret: true);
    var imagingDeidPseudonymizationKey = builder.AddParameter("imaging-deid-pseudonymization-key", secret: true);

    // Images are pinned to explicit release tags (same MinIO release as docker/docker-compose.yml). No service
    // reads MinIO yet; it runs for storage work in progress, as in docker compose's storage profile.
    var minioRootUser = builder.AddParameter("minio-root-user");
    var minioRootPassword = builder.AddParameter("minio-root-password", secret: true);
    builder.AddContainer("minio", "minio/minio", "RELEASE.2024-05-28T17-19-04Z")
        .WithHttpEndpoint(port: 9000, targetPort: 9000, name: "api")
        .WithHttpEndpoint(port: 9001, targetPort: 9001, name: "console")
        .WithEnvironment("MINIO_ROOT_USER", minioRootUser)
        .WithEnvironment("MINIO_ROOT_PASSWORD", minioRootPassword)
        .WithArgs("server", "/data", "--console-address", ":9001");

    Service(Project<Projects.Cadence_Apps_Designer>("designer"));
    Service(Project<Projects.Cadence_Apps_Interop>("interop"))
        .WithEnvironment("FIELD_LOOKUP_HASH_KEY", fieldLookupHashKey)
        .WithEnvironment("CADENCE_SCE_SIGNING_KEY", sceSigningKey);
    Service(Project<Projects.Cadence_Apps_Quality>("quality"));
    Service(Project<Projects.Cadence_Apps_Notifications>("notifications"));
    Service(Project<Projects.Cadence_Apps_Safety>("safety"));
    Service(Project<Projects.Cadence_Apps_Tickets>("tickets"));
    Service(Project<Projects.Cadence_Apps_Eisf>("eisf"));
    Service(Project<Projects.Cadence_Apps_Econsent>("econsent"))
        .WithEnvironment("FIELD_ENCRYPTION_KEY", fieldEncryptionKey)
        .WithEnvironment("CADENCE_BIOMETRIC_LIVENESS_KEY", biometricLivenessKey);
    Service(Project<Projects.Cadence_Apps_Org>("org"));
    Service(Project<Projects.Cadence_Apps_Fileshare>("fileshare"));
    imaging = Service(Project<Projects.Cadence_Apps_Imaging>("imaging"))
        .WithEnvironment("CADENCE_IMAGING_DEID_SIGNING_KEY", imagingDeidSigningKey)
        .WithEnvironment("CADENCE_IMAGING_DEID_PSEUDONYMIZATION_KEY", imagingDeidPseudonymizationKey);
    Service(Project<Projects.Cadence_Apps_Payments>("payments"))
        .WithEnvironment("FIELD_ENCRYPTION_KEY", fieldEncryptionKey);
}

// The gateway is the API entry point the web apps call, through the web dev server's /api proxy. Outside
// Development it refuses to start without every *_SERVICE_URL, so it is told where each running service is, and a
// service the profile leaves out gets its usual host port, where nothing listens: its routes answer as that
// service being down.
var gateway = Project<Projects.Cadence_Apps_Gateway>("gateway")
    .WithHttpEndpoint(port: ServiceTopology.GatewayPort, name: "http")
    .WithHttpHealthCheck("/healthz/live")
    .WithEnvironment("GATEWAY_SECRET", gatewaySecret)
    .WithEnvironment("CADENCE_DATA_PROTECTION_KEY", dataProtectionKey)
    .WithEnvironment("CADENCE_DATA_PROTECTION_KEYS_PATH", dataProtectionKeysPath)
    .WithEnvironment("CADENCE_TRUSTED_PROXIES", trustedProxies)
    .WithEnvironment("CADENCE_ALLOWED_HOSTS", allowedHosts);
useOidcOnGateway(gateway);
var routed = new HashSet<string>(StringComparer.Ordinal);
foreach (var (variable, service) in routes)
{
    gateway.WithEnvironment(variable, service.GetEndpoint("http"));
    routed.Add(variable);
}

foreach (var service in ServiceTopology.Services.Where(s => !routed.Contains(s.UrlVariable)))
{
    string url = $"http://localhost:{service.Port}";
    gateway.WithEnvironment(service.UrlVariable, url);
}

// The Clinical Canvas web app (Vite dev server) on port 3000, the redirect URI the cadence-web Keycloak client
// allows. Run `pnpm install` at the repository root first; the AppHost does not install packages.
// The browser calls the web app's own origin and Vite's /api proxy forwards to the gateway (CADENCE_GATEWAY_URL):
// the gateway sends no CORS headers, so a page on :3000 calling :8000 directly is blocked by the browser (#5429).
var web = builder.AddViteApp("web", "../../web")
    .WithPnpm(install: false)
    .WithEndpoint("http", endpoint => endpoint.Port = 3000)
    .WithEnvironment("CADENCE_GATEWAY_URL", gateway.GetEndpoint("http"))
    .WithEnvironment("VITE_KEYCLOAK_CLIENT_ID", "cadence-web");
web.WithEnvironment("VITE_API_BASE_URL", web.GetEndpoint("http"));
useOidcOnWeb(web);

// Phase 4 modular monolith spine and physically isolated, DB-free public Beacon participant edge (ADR-PLATFORM-20261201).
if (imaging is not null)
{
    platformHost.WithEnvironment("IMAGING_SERVICE_URL", imaging.GetEndpoint("http"));
}

var beaconPortal = Project<Projects.Cadence_Beacon_Portal>("beacon-portal")
    .WithHttpEndpoint(port: 8021, name: "http")
    .WithHttpHealthCheck("/healthz/ready")
    .WithEnvironment("BEACON_INTERNAL_URL", platformHost.GetEndpoint("http"))
    .WithEnvironment("BeaconPortal__SigTokenStoreEndpoint", ReferenceExpression.Create($"{platformHost.GetEndpoint("http")}/internal/v1/beacon/participant/sig-tokens/consume"))
    .WithEnvironment("BEACON_EDGE_INTERNAL_KEY", beaconEdgeInternalKey)
    .WithEnvironment("BEACON_PORTAL_SIGNATURE_SECRET", beaconPortalSignatureSecret)
    .WithEnvironment("CADENCE_TRUSTED_PROXIES", trustedProxies)
    .WithEnvironment("CADENCE_ALLOWED_HOSTS", allowedHosts);
useOidcOnBeaconPortal(beaconPortal);

// The participant-facing subject portal (Vite dev server) on port 5174, as in docker compose, in the full profile only.
// Routes exclusively to the physically isolated DB-free Beacon participant edge (:8021) using cadence-participant OIDC.
if (full)
{
    var subjectPortal = builder.AddViteApp("subject-portal", "../../subject-portal")
        .WithPnpm(install: false)
        .WithEndpoint("http", endpoint => endpoint.Port = 5174)
        .WithEnvironment("CADENCE_BEACON_PORTAL_URL", beaconPortal.GetEndpoint("http"))
        .WithEnvironment("VITE_KEYCLOAK_CLIENT_ID", "cadence-participant");
    subjectPortal.WithEnvironment("VITE_API_BASE_URL", subjectPortal.GetEndpoint("http"));
    useOidcOnWeb(subjectPortal);
}

await builder.Build().RunAsync();
