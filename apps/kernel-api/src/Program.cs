using System;
using System.Security.Cryptography;
using System.Text.Json;

using Cadence.Database;
using Cadence.Ddf;
using Cadence.Kernel.Api;
using Cadence.Kernel.Api.Runtime;
using Cadence.Kernel.Application.Activity;
using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Application.Events;
using Cadence.Kernel.Application.Identity;
using Cadence.Kernel.Application.Navigation;
using Cadence.Kernel.Application.Search;
using Cadence.Kernel.Application.Simulation;
using Cadence.Kernel.Application.Standards;
using Cadence.Kernel.Application.Validation;
using Cadence.Kernel.Application.WorkQueues;
using Cadence.Kernel.Host;
using Cadence.Kernel.Host.Intelligence;
using Cadence.Kernel.Host.Onboarding;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Persistence;
using Cadence.Kernel.Persistence.Activity;
using Cadence.Kernel.Persistence.Navigation;
using Cadence.Kernel.Persistence.Runtime;
using Cadence.Kernel.Persistence.Search;
using Cadence.Kernel.Persistence.Simulation;
using Cadence.Kernel.Persistence.Standards;
using Cadence.Kernel.Persistence.Validation;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Import;
using Cadence.Kernel.Simulation;
using Cadence.Kernel.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Modules.Intelligence;
using Cadence.Modules.Intelligence.Grounding;
using Cadence.Modules.Intelligence.Mcp;
using Cadence.Modules.Intelligence.Tools;
using Cadence.Products.Folio.Ecrf;
using Cadence.Rules;
using Cadence.Security.Authentication;
using Cadence.Security.DependencyInjection;
using Cadence.Standards;
using Cadence.Telemetry;

using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

var builder = WebApplication.CreateBuilder(args);
builder.AddCadenceWebDefaults();
builder.Services.AddCadenceKernelOpenApiDocuments();
builder.Services.AddCadenceSecurity();

// snake_case on the wire, like Execution, so the generated web clients read the same way.
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower;

    // A client may send a typed value's "type" member after its other members (ADR-2623).
    options.SerializerOptions.AllowOutOfOrderMetadataProperties = true;
});

// The only host that registers kernel persistence (K-XS-2). In production it connects as the application role and
// its migrations and role grant are applied separately with KernelDatabase; a local stack that connects as the
// schema owner sets Database__MigrateOnStartup to true instead.
builder.Services.AddCadencePostgresOptions(builder.Configuration, builder.Environment);
string connectionString = CadenceDatabaseExtensions.ResolvePostgresConnectionString(builder.Configuration, builder.Environment);
KernelMigrationHostedService.Register(builder.Services, builder.Configuration, connectionString);

// A local stack's sign-ins name a tenant code (cadence-local in the local realm, ADR-2514); in Development the host can
// provision that tenant on start, as a platform operator it holds (ADR-2542). Self-service trial onboarding uses a
// dedicated host-scoped service account across environments so authenticated OIDC callers without a tenant can bootstrap
// an isolated trial workspace through the command pipeline.
string[] platformOperators =
[
    .. DevelopmentTenantBootstrap.Register(builder.Services, builder.Configuration, builder.Environment),
    KernelAuthorityOptions.TrialOnboardingOperator.Id,
    KernelAuthorityOptions.CommercialBillingOperator.Id,
    KernelAuthorityOptions.KnowledgeTrainingOperator.Id,
    KernelAuthorityOptions.ExecutionQueryProjectionOperator.Id,
    KernelAuthorityOptions.AgentPlanOperator.Id,
];
builder.Services.AddOptions<CommercialQuoteOptions>()
    .Configure<IConfiguration>((quoteOptions, configuration) =>
        quoteOptions.SigningSecret ??= configuration["CommercialQuote:SigningSecret"]
            ?? configuration["Security:GatewaySecret"]
            ?? configuration["GATEWAY_SECRET"])
    .Validate(
        quoteOptions => !string.IsNullOrWhiteSpace(quoteOptions.SigningSecret)
            && quoteOptions.SigningSecret.Trim().Length >= SubscriptionQuoteToken.MinSecretLength,
        $"CommercialQuote:SigningSecret must be set to a secret of at least {SubscriptionQuoteToken.MinSecretLength} characters (or unset when Security:GatewaySecret or GATEWAY_SECRET supplies one).")
    .ValidateOnStart();
builder.Services.AddKernelLockCertificateSigner(builder.Configuration);
builder.Services.AddAuditCheckpointSigning(builder.Configuration);
builder.Services.AddProtectedExportSigning(builder.Configuration);
builder.Services.AddSingleton<InMemoryScopeLockEventSink>();
builder.Services.AddSingleton<IScopeLockEventSink>(sp => sp.GetRequiredService<InMemoryScopeLockEventSink>());
builder.Services.AddSingleton<IClock>(SystemClock.Instance);
builder.Services.AddHttpContextAccessor();
string vaultMasterKeyBase64 = builder.Configuration["IDENTITY_VAULT_MASTER_KEY_BASE64"]
    ?? string.Empty;
if (string.IsNullOrWhiteSpace(vaultMasterKeyBase64))
{
    if (builder.Environment.IsDevelopment() || builder.Environment.IsEnvironment("Testing"))
    {
        vaultMasterKeyBase64 = Convert.ToBase64String(SHA256.HashData("cadence-dev-identity-vault-master-key-v1"u8));
    }
    else
    {
        throw new InvalidOperationException(
            "IDENTITY_VAULT_MASTER_KEY_BASE64 must be configured in non-Development environments to enable the IdentityVault.");
    }
}

string? vaultRegion = builder.Configuration["IDENTITY_VAULT_REGION"];

builder.Services
    .AddKernelPersistence(connectionString)
    .AddKernelScopeGraph()
    .AddKernelNavigation()
    .AddKernelSearchStore()
    .AddKernelSearch()
    .AddKernelAuthorization()

    // Decisions come from the caller's grants, roles and delegations (ADR-2455). Platform operators are host-scoped
    // service accounts (development bootstrap when configured, plus self-service trial onboarding); callers never act as them.
    .AddKernelAuthorityEvaluator(platformOperators)
    .AddKernelIdentityVault()
    .AddKernelIdentityVaultPersistence(vaultMasterKeyBase64.Trim(), vaultRegion)
    .AddKernelPatientIdentityStewardship()

    // The activity stream (ADR-2485). This is the one host with kernel persistence, so it also runs the projector
    // that copies committed events into the stream (ADR-2540 §4.7).
    .AddKernelActivityProjection()
    .AddKernelActivityStream()

    // Simulation engine and persistence inputs (ADR-2480)
    .AddKernelSimulationInputs()
    .AddKernelSimulation()

    // Standards registry, validation findings ledger, and rule evaluation (spec §6.3, §10, K-RULE-3, K-FIND-1)
    .AddKernelStandardsPersistence()
    .AddKernelStandards()
    .AddKernelValidationPersistence()
    .AddKernelValidation()
    .AddKernelWorkQueues()
    .AddCadenceRules()
    .AddCadenceCollectionValidation()
    .AddCadenceStandards()

    // Writes: the kernel command pipeline (ADR-2449). Observation reads and writes are the first module writes it serves
    // (ADR-2620); every write is authorized by the authority evaluator above and commits state, audit and outbox together.
    .AddKernelCommandPipeline()

    // After commit (ADR-2601): the outbox relay delivers committed events to the consumers registered in this host,
    // and the audit chains are verified and sealed. Each job takes a PostgreSQL leader lock per pass, so with several
    // replicas one runs it at a time.
    .AddKernelInProcessEvents()
    .AddKernelEventConsumer<PublishScopeLockEventsConsumer>(PublishScopeLockEventsConsumer.Name)
    .AddKernelBackgroundJobs();
builder.Services.AddScoped<ServiceActorScope>();
builder.Services.AddScoped<ICurrentActor, ClaimsCurrentActor>();
builder.Services.AddSingleton<IKernelChangeReason, SignedChangeReason>();
builder.Services.AddScoped<IKernelReadAccess, KernelReadAccess>();
builder.Services.AddSingleton<IProtocolDesignImporter, ProtocolDesignImporterService>();
builder.Services.AddSingleton<IProtocolFormCompiler, ProtocolFormCompiler>();

// A reader sees what its grants in effect cover (ADR-2457) and what treatment blinding permits (K-AUTH-4); everything
// else is masked in place (ADR-2471). The IdentityVault (#4782) is not decided here yet.
builder.Services.AddKernelGrantVisibility();

// Modules in this host (ADR-2601). The Intelligence module is the governed AI agent runtime (ADR-2630): agents read and
// propose, a person approves, and AI is never required for clinical work (K-AI-8).
builder.Services.AddCadenceBiometricLiveness();
builder.Services.AddCadenceIntelligenceModule(builder.Configuration, builder.Environment, connectionString);

// Cadence Folio eCRF (retired apps/execution/module): forms over kernel form instances (ADR-2622), same routes and schema.
builder.Services.AddCadenceFolioEcrfModule(connectionString);

// The agents' read tools over the kernel reads above, and the MCP server that serves them to outside agents (ADR-2633).
builder.Services.AddIntelligenceTools().AddIntelligenceMcp();

// An agent run ends in a kernel Proposal only (ADR-2633 §4.7): the plan operator stores the plan and registers its artifact
// version, then the Proposal is sent as the agent acting for its requester (ADR-2632). A person approves it with a signature.
builder.Services.AddKernelPlanArtifactStore().AddKernelAgentProposalGateway().AddIntelligenceProposalWriter();

// The kernel tenant comes from the tenant code the gateway signs, through the kernel's tenant directory (ADR-2540).
builder.Services.AddSingleton<IKernelTenantResolver, DirectoryTenantResolver>();
builder.Services.AddKeycloakOnboarding(builder.Configuration);
builder.Services.AddScoped<TrialOnboardingService>();

builder.Services.AddSingleton<IAlertPayloadRedactor>(AllowlistAlertPayloadRedactor.Instance);
builder.Services.AddSingleton(new RuntimeHostIdentity(
    HostName: "Cadence.Kernel.Host",
    ActiveReleaseDigest: builder.Configuration["RELEASE_IMAGE_DIGEST"],
    ActiveConfigRevisionId: builder.Configuration["CONFIG_REVISION_ID"]));
builder.Services.AddSingleton(sp =>
    new KernelValidationReadinessDependency(
        KernelValidationReadinessDependency.CreateLiveRegistryProbe(
            sp.GetService<Cadence.Kernel.Knowledge.IConceptRegistry>(),
            sp.GetService<Cadence.Kernel.Standards.IStandardsRegistry>(),
            sp.GetService<Cadence.Kernel.Validation.IValidationFindings>()),
        sp.GetRequiredService<IClock>()));
builder.Services.TryAddEnumerable(
    ServiceDescriptor.Singleton<Cadence.Kernel.Runtime.IOperationFamilyReadinessDependency, KernelValidationReadinessDependency>(
        sp => sp.GetRequiredService<KernelValidationReadinessDependency>()));
builder.Services.AddSingleton(sp =>
    new KernelDatabaseHealthCheck(
        connectionString,
        sp.GetRequiredService<Cadence.Kernel.Recovery.IKernelWriteAuthorityGuard>()));
builder.Services.AddSingleton<OperationFamilyReadinessHealthCheck>();
builder.Services.AddHealthChecks()
    .AddCheck<KernelDatabaseHealthCheck>("kernel-database", tags: [CadenceTelemetryExtensions.ReadinessTag])
    .AddCheck<OperationFamilyReadinessHealthCheck>("operation-family-readiness", tags: [CadenceTelemetryExtensions.ReadinessTag]);

var app = builder.Build();
app.UseCadenceWebDefaults();
app.UseCadenceSecurity();
app.UseCadenceOperationAdmissionGate();
app.MapCadenceHealthAndStatusEndpoints(
    "Cadence.Kernel.Host",
    "kernel",
    "Clinical Kernel API health probe.",
    "Returns the Clinical Kernel API's operational status.");
app.MapKernelRuntimeOperations();
app.MapKernelApi(KernelOpenApiDocuments.Core)
    .MapKernelReads()
    .MapKernelStudyImports()
    .MapKernelEntitlements()
    .MapTrialOnboarding();
app.MapKernelApi(KernelOpenApiDocuments.Governance)
    .MapKernelProtocolGovernance();
app.MapKernelApi(KernelOpenApiDocuments.Observations)
    .MapKernelObservations()
    .MapKernelExecution();
app.MapKernelApi(KernelOpenApiDocuments.Locks)
    .MapKernelLocks();
app.MapKernelApi(KernelOpenApiDocuments.Proposals)
    .MapKernelProposals();
app.MapKernelApi(KernelOpenApiDocuments.Validation)
    .MapKernelValidation()
    .MapKernelWorkQueues();
app.MapKernelApi(KernelOpenApiDocuments.Trust)
    .MapKernelTrust();
app.MapKernelApi(KernelOpenApiDocuments.Identity)
    .MapKernelPatientIdentity()
    .MapKernelIdentityVault();
app.MapIntelligenceModule();
app.MapFolioEcrfModule();
app.MapIntelligenceMcp();

await app.RunAsync();

namespace Cadence.Kernel.Host
{
    /// <summary>The kernel API host's entry point, visible to test and export hosts.</summary>
    public partial class Program
    {
        protected Program()
        {
        }
    }
}
