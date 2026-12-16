using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Beacon.Edge.Contracts;
using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Commands;
using Cadence.Core.GxP.Execution;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Signatures;
using Cadence.Core.GxP.Time;
using Cadence.Database.Signatures;
using Cadence.Database.Tenancy;
using Cadence.Kernel;
using Cadence.Kernel.Persistence.Audit;
using Cadence.Products.Allocate.Persistence;
using Cadence.Products.Allocate.Security;
using Cadence.Products.Beacon;
using Cadence.Products.Beacon.Security;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;
using Cadence.UnitTests.TestSupport;

using FluentAssertions;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

using Xunit;

namespace Cadence.UnitTests.PlatformHost;

/// <summary>
/// Equivalence proofs verifying that modular Core capability registrars, slim <c>Program.cs</c> composition,
/// product middleware hooks, and declarative audit-verifier opt-out preserve exact DI, routing, middleware,
/// and audit-verification invariants on <c>Cadence.Platform.Host</c>.
/// </summary>
public sealed class PlatformHostCompositionEquivalenceTests
{
    private static readonly string[] ExpectedOrderedModules =
    [
        "allocate",
        "assure",
        "atlas",
        "beacon",
        "blueprint",
        "folio",
        "lens",
        "vigil",
    ];

    /// <summary>
    /// Verifies <c>AddCadenceCoreGxP()</c> registers all Core GxP capability ports deterministically and idempotently.
    /// </summary>
    [Fact]
    public void AddCadenceCoreGxP_RegistersAllCoreCapabilitiesDeterministically()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddCadenceCoreGxP();
        services.AddCadenceCoreGxP();

        using ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();

        provider.GetRequiredService<IGxPClock>().Should().NotBeNull();
        provider.GetRequiredService<IGxPScopeGuard>().Should().NotBeNull();
        provider.GetRequiredService<IGxPClinicalWriteLock>().Should().NotBeNull();
        provider.GetRequiredService<IGxPIdentityResidencyPort>().Should().NotBeNull();
        provider.GetRequiredService<IGxPKernelLockClient>().Should().NotBeNull();
        provider.GetRequiredService<IGxPAuthorityStore>().Should().NotBeNull();
        provider.GetRequiredService<IGxPAuthorityEvaluator>().Should().NotBeNull();
        scope.ServiceProvider.GetRequiredService<IGxPAuthorityMutationPort>().Should().NotBeNull();
        provider.GetRequiredService<IGxPMerkleAuditService>().Should().NotBeNull();
        provider.GetRequiredService<IConsentDisclosureAuditService>().Should().NotBeNull();
        provider.GetRequiredService<IGxPDurableAuditVerifier>().Should().NotBeNull();
        provider.GetRequiredService<IGxPSignatureKeyProvider>().Should().NotBeNull();
        provider.GetRequiredService<IGxPSignatureReceiptStore>().Should().NotBeNull();
        provider.GetRequiredService<IGxPESignatureService>().Should().NotBeNull();
        scope.ServiceProvider.GetRequiredService<IGxPCommandDispatcher>().Should().NotBeNull();
        provider.GetRequiredService<IGxPEnrollmentService>().Should().NotBeNull();
        scope.ServiceProvider.GetRequiredService<IGxPCommandHandler<ScreenEnrollmentCommand, GxPEnrollmentRecord>>().Should().NotBeNull();
        scope.ServiceProvider.GetRequiredService<IGxPCommandHandler<ChangeEnrollmentStatusCommand, GxPEnrollmentRecord>>().Should().NotBeNull();
        provider.GetRequiredService<GxPModuleRegistry>().Should().NotBeNull();
    }

    /// <summary>
    /// Verifies DI container invariants across both <c>EnableKernelPersistence=false</c> and <c>true</c>:
    /// Core durable signature store, sole <see cref="AllocateProductAuditVerifier"/> for <c>allocate</c>,
    /// deterministic 8-module order, and expected <see cref="IGxPDurableAuditVerifier"/> implementation.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PlatformHost_DiContainer_PreservesCoreDurableStoresAuditVerifiersAndModuleOrder(bool enableKernelPersistence)
    {
        using WebApplicationFactory<Cadence.Platform.Host.Program> factory = CreateHostFactory(enableKernelPersistence);

        ISigTokenUseStore store = factory.Services.GetRequiredService<ISigTokenUseStore>();
        store.Should().BeOfType<PostgresSigTokenUseStore<CoreSignatureTokenDbContext>>();

        GxPModuleRegistry registry = factory.Services.GetRequiredService<GxPModuleRegistry>();
        registry.Descriptors.Select(static d => d.ModuleName).Should().Equal(ExpectedOrderedModules);

        IGxPProductAuditVerifier[] verifiers = factory.Services.GetServices<IGxPProductAuditVerifier>().ToArray();
        IGxPProductAuditVerifier[] allocateVerifiers = verifiers
            .Where(static v => string.Equals(v.SchemaName, "allocate", StringComparison.Ordinal))
            .ToArray();
        allocateVerifiers.Should().ContainSingle();
        allocateVerifiers[0].Should().BeOfType<AllocateProductAuditVerifier>();
        verifiers.Should().NotContain(static v => v is PostgresGxPProductAuditVerifier<AllocateDbContext>);

        IGxPDurableAuditVerifier durableVerifier = factory.Services.GetRequiredService<IGxPDurableAuditVerifier>();
        string expectedVerifierTypeName = enableKernelPersistence
            ? "PlatformDurableAuditVerifier"
            : "FallbackGxPDurableAuditVerifier";
        durableVerifier.GetType().Name.Should().Be(expectedVerifierTypeName);
    }

    /// <summary>
    /// Verifies that <c>EndpointDataSource</c> preserves Core endpoints, all 8 product route prefixes,
    /// Beacon internal participant routes, <see cref="GxPCapabilityMetadata"/>, and <see cref="ElectronicSignatureRequired"/> metadata.
    /// </summary>
    [Fact]
    public void PlatformHost_HttpRoutesAndMetadata_ExposeExpectedCoreAndSignedProductEndpoints()
    {
        using WebApplicationFactory<Cadence.Platform.Host.Program> factory = CreateHostFactory(enableKernelPersistence: false);
        EndpointDataSource dataSource = factory.Services.GetRequiredService<EndpointDataSource>();
        RouteEndpoint[] routes = dataSource.Endpoints.OfType<RouteEndpoint>().ToArray();

        RouteEndpoint modulesRoute = routes.Single(static e =>
            string.Equals(e.RoutePattern.RawText, "/api/v1/core/modules", StringComparison.Ordinal));
        modulesRoute.Metadata.GetMetadata<GxPCapabilityMetadata>()?.Capability.Should().Be("core.modules.read");

        RouteEndpoint auditIntegrityRoute = routes.Single(static e =>
            string.Equals(e.RoutePattern.RawText, "/api/v1/core/audit/integrity", StringComparison.Ordinal));
        auditIntegrityRoute.Metadata.GetMetadata<GxPCapabilityMetadata>()?.Capability.Should().Be("core.audit.verify");

        foreach (string module in ExpectedOrderedModules)
        {
            routes.Should().Contain(
                e => e.RoutePattern.RawText != null
                    && e.RoutePattern.RawText.StartsWith($"/api/v1/{module}", StringComparison.OrdinalIgnoreCase),
                "product module '{0}' must map HTTP routes under /api/v1/{0}",
                module);
        }

        routes.Should().Contain(static e =>
            e.RoutePattern.RawText != null
            && e.RoutePattern.RawText.StartsWith(BeaconInternalEdgeProtocol.InternalRoutePrefix, StringComparison.OrdinalIgnoreCase));
        routes.Should().Contain(static e => e.Metadata.GetMetadata<ElectronicSignatureRequired>() != null);
    }

    /// <summary>
    /// Verifies <c>UseCadenceProductModules()</c> invokes <see cref="ICadenceProductMiddlewareModule.ConfigureMiddleware"/>
    /// strictly in <see cref="GxPModuleRegistry.Modules"/> registration order.
    /// </summary>
    [Fact]
    public void UseCadenceProductModules_InvokesProductMiddlewareInDeterministicRegistryOrder()
    {
        var invocationOrder = new List<string>();
        var services = new ServiceCollection();
        services.AddCadenceCoreGxP();

        var first = new RecordingMiddlewareModule("alpha", invocationOrder);
        var noMiddleware = new NonMiddlewareModule("beta");
        var second = new RecordingMiddlewareModule("gamma", invocationOrder);

        GxPModuleRegistry registry = services
            .Select(static d => d.ImplementationInstance)
            .OfType<GxPModuleRegistry>()
            .Single();
        typeof(GxPModuleRegistry)
            .GetMethod("TryRegister", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(registry, [first]);
        typeof(GxPModuleRegistry)
            .GetMethod("TryRegister", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(registry, [noMiddleware]);
        typeof(GxPModuleRegistry)
            .GetMethod("TryRegister", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(registry, [second]);

        using ServiceProvider provider = services.BuildServiceProvider();
        var app = new ApplicationBuilder(provider);
        app.UseCadenceProductModules();

        invocationOrder.Should().Equal("alpha", "gamma");
    }

    /// <summary>
    /// Verifies <see cref="BeaconModule.ConfigureMiddleware"/> binds <see cref="ITenantScope"/> exclusively for
    /// requests under <c>/internal/v1/beacon/participant</c> authenticated under <c>BeaconInternalEdge</c> with a
    /// valid non-empty <c>tenant_id</c> claim, and leaves all other requests unbound.
    /// </summary>
    [Theory]
    [InlineData("/internal/v1/beacon/participant/studies/S1/eligibility", BeaconInternalEdgeDefaults.Scheme, "11111111-1111-1111-1111-111111111111", true)]
    [InlineData("/internal/v1/beacon/participant/studies/S1/eligibility", null, "11111111-1111-1111-1111-111111111111", false)]
    [InlineData("/internal/v1/beacon/participant/studies/S1/eligibility", "Bearer", "11111111-1111-1111-1111-111111111111", false)]
    [InlineData("/internal/v1/beacon/participant/studies/S1/eligibility", BeaconInternalEdgeDefaults.Scheme, "00000000-0000-0000-0000-000000000000", false)]
    [InlineData("/internal/v1/beacon/participant/studies/S1/eligibility", BeaconInternalEdgeDefaults.Scheme, "not-a-guid", false)]
    [InlineData("/api/v1/beacon/subjects", BeaconInternalEdgeDefaults.Scheme, "11111111-1111-1111-1111-111111111111", false)]
    public async Task BeaconModule_TenantScopeMiddleware_BindsOnlyForAuthenticatedBeaconInternalEdgeRequests(
        string requestPath,
        string? authScheme,
        string? tenantClaim,
        bool shouldBind)
    {
        var recordingScope = new RecordingTenantScope();
        Guid? observedDuringRequest = null;

        using IHost host = new HostBuilder()
            .ConfigureWebHost(webBuilder => webBuilder
                .UseTestServer()
                .ConfigureServices(services =>
                {
                    services.AddSingleton<ITenantScope>(recordingScope);
                })
                .Configure(app =>
                {
                    app.Use(async (context, next) =>
                    {
                        if (!string.IsNullOrEmpty(authScheme))
                        {
                            var claims = new List<Claim>();
                            if (tenantClaim is not null)
                            {
                                claims.Add(new Claim("tenant_id", tenantClaim));
                            }

                            context.User = new ClaimsPrincipal(new ClaimsIdentity(claims, authScheme));
                        }

                        await next(context).ConfigureAwait(false);
                    });

                    new BeaconModule().ConfigureMiddleware(app);

                    app.Run(context =>
                    {
                        observedDuringRequest = recordingScope.Current;
                        context.Response.StatusCode = StatusCodes.Status200OK;
                        return Task.CompletedTask;
                    });
                }))
            .Build();

        await host.StartAsync(TestContext.Current.CancellationToken);
        using HttpClient client = host.GetTestClient();
        using HttpResponseMessage response = await client.GetAsync(requestPath, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        if (shouldBind)
        {
            observedDuringRequest.Should().Be(Guid.Parse(tenantClaim!));
            recordingScope.BindCount.Should().Be(1);
            recordingScope.Current.Should().BeNull("tenant scope binding must be disposed after the request completes");
        }
        else
        {
            observedDuringRequest.Should().BeNull();
            recordingScope.BindCount.Should().Be(0);
        }
    }

    /// <summary>
    /// Verifies <c>PlatformDurableAuditVerifier</c> derives <c>AssureEntriesVerified</c> cleanly from
    /// <c>SchemaResults</c> without hardcoding schema branches in the verification loop.
    /// </summary>
    [Theory]
    [InlineData(true, 7)]
    [InlineData(false, 0)]
    public async Task PlatformDurableAuditVerifier_DerivesAssureEntriesVerifiedFromSchemaResults(
        bool includeAssureSchema,
        long expectedAssureCount)
    {
        using WebApplicationFactory<Cadence.Platform.Host.Program> factory = new WebApplicationFactory<Cadence.Platform.Host.Program>()
            .WithWebHostBuilder(builder => builder
                .UseTestGatewaySecret()
                .UseTestDemographicsKey().UseTestRandomizationKey().UseTestCgtBarcodeKey()
                .UseTestBiometricLivenessKey().UseTestBeaconComprehensionKey()
                .UseTestPostgresConnectionString()
                .UseSetting("PlatformHost:EnableKernelPersistence", "true")
                .ConfigureTestServices(services =>
                {
                    services.RemoveBackgroundHostedServices();
                    services.RemoveAll<IKernelAuditChainInspectionService>();
                    services.RemoveAll<IGxPProductAuditVerifier>();
                    services.AddSingleton<IGxPProductAuditVerifier>(new StubSchemaAuditVerifier("beacon", 3));
                    if (includeAssureSchema)
                    {
                        services.AddSingleton<IGxPProductAuditVerifier>(new StubSchemaAuditVerifier("assure", 7));
                    }
                }));

        IGxPDurableAuditVerifier verifier = factory.Services.GetRequiredService<IGxPDurableAuditVerifier>();
        GxPDurableAuditVerificationResult result = await verifier.VerifyAsync(
            new ClinicalTenantId(Guid.Parse("22222222-2222-2222-2222-222222222222")),
            cancellationToken: TestContext.Current.CancellationToken);

        result.Verified.Should().BeTrue();
        result.Status.Should().Be(GxPAuditVerificationStatus.Verified);
        result.AssureEntriesVerified.Should().Be(expectedAssureCount);
        result.VerifiedCount.Should().Be(3 + expectedAssureCount);
    }

    private static WebApplicationFactory<Cadence.Platform.Host.Program> CreateHostFactory(bool enableKernelPersistence) =>
        new WebApplicationFactory<Cadence.Platform.Host.Program>().WithWebHostBuilder(builder => builder
            .UseTestGatewaySecret()
            .UseTestDemographicsKey().UseTestRandomizationKey().UseTestCgtBarcodeKey()
            .UseTestBiometricLivenessKey().UseTestBeaconComprehensionKey()
            .UseTestPostgresConnectionString()
            .UseSetting("PlatformHost:EnableKernelPersistence", enableKernelPersistence ? "true" : "false")
            .UseSetting(SigTokenRetentionOptions.AuditRetentionFloorDaysEnvironmentVariable, "9125")
            .ConfigureTestServices(services => services.RemoveBackgroundHostedServices()));

    private sealed class RecordingMiddlewareModule(string name, List<string> log)
        : ICadenceProductModule, ICadenceProductMiddlewareModule
    {
        public string ModuleName => name;
        public string SchemaName => name;
        public string RoutePrefix => $"/api/v1/{name}";
        public void RegisterServices(IServiceCollection services, IConfiguration configuration) { }
        public void MapEndpoints(IEndpointRouteBuilder endpoints) { }
        public void ConfigureMiddleware(IApplicationBuilder app) => log.Add(name);
    }

    private sealed class NonMiddlewareModule(string name) : ICadenceProductModule
    {
        public string ModuleName => name;
        public string SchemaName => name;
        public string RoutePrefix => $"/api/v1/{name}";
        public void RegisterServices(IServiceCollection services, IConfiguration configuration) { }
        public void MapEndpoints(IEndpointRouteBuilder endpoints) { }
    }

    private sealed class RecordingTenantScope : ITenantScope
    {
        public Guid? Current { get; private set; }
        public int BindCount { get; private set; }

        public IDisposable Bind(Guid tenantId)
        {
            BindCount++;
            Guid? previous = Current;
            Current = tenantId;
            return new RestoreScope(this, previous);
        }

        public IDisposable Bind(string tenantCode) => NoOpDisposable.Instance;

        public IDisposable BindScoping(TenantScopingCaps? scoping) => NoOpDisposable.Instance;

        public IDisposable Suppress() => NoOpDisposable.Instance;

        private sealed class RestoreScope(RecordingTenantScope owner, Guid? previous) : IDisposable
        {
            public void Dispose() => owner.Current = previous;
        }

        private sealed class NoOpDisposable : IDisposable
        {
            public static readonly NoOpDisposable Instance = new();
            public void Dispose() { }
        }
    }

    private sealed class StubSchemaAuditVerifier(string schemaName, long verifiedCount) : IGxPProductAuditVerifier
    {
        public string SchemaName => schemaName;

        public Task<GxPSchemaAuditVerificationResult> VerifySchemaAsync(
            ClinicalTenantId tenantId,
            string? entityName = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new GxPSchemaAuditVerificationResult(
                SchemaName: schemaName,
                Verified: true,
                Status: GxPAuditVerificationStatus.Verified,
                VerifiedCount: verifiedCount,
                SchemaMerkleRootSha256: Rfc6962MerkleTree.ComputeRoot([$"{schemaName}:leaf"])));
    }
}
