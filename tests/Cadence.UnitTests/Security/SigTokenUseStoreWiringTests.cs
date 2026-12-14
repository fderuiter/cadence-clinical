using System;
using System.Linq;
using System.Threading.Tasks;

using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Security;
using Cadence.Database.Signatures;
using Cadence.Kernel.Governance;
using Cadence.Kernel.Tenancy;
using Cadence.Products.Assure.Persistence;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;
using Cadence.UnitTests.TestSupport;

using FluentAssertions;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

using Xunit;

namespace Cadence.UnitTests.Security;

/// <summary>
/// Every host that maps an e-signature route keeps token uses in a durable store, and a host that does not refuses
/// to start outside Development, so a token cannot be replayed after a restart or on a second instance (#5434,
/// ADR-2515).
/// </summary>
public sealed class SigTokenUseStoreWiringTests
{
    /// <summary>
    /// Each host's composition root registers the durable store when it maps a signed route. Execution's shared test
    /// host swaps in process memory for its in-memory database, so Execution is checked from its real composition root.
    /// </summary>
    [Theory]
    [MemberData(nameof(ServiceHosts.Names), MemberType = typeof(ServiceHosts))]
    [GxPRequirement("SRS-SYS-005")]
    public async Task EveryHostWithASignedRoute_RegistersADurableTokenUseStore(string service)
    {
        await using var host = ServiceHosts.All[service](null);
        bool mapsSignedRoute = host.Endpoints.Any(e => e.Metadata.GetMetadata<ElectronicSignatureRequired>() is not null);
        if (service is "econsent" or "safety" or "knowledge" or "platform-host" or "tickets" or "ctms" or "imaging" or "payments" or "interop")
        {
            mapsSignedRoute.Should().BeTrue("{0} maps e-signature routes", service);
        }

        if (!mapsSignedRoute)
        {
            return;
        }

        host.Services.GetRequiredService<ISigTokenUseStore>().Should().BeAssignableTo<IDurableSigTokenUseStore>();
    }

    /// <summary>
    /// Every host calling <c>AddCadenceDurableSigTokenStore</c> either resolves an <see cref="ILegalHoldGuard"/> or
    /// keeps background pruning disabled fail-closed so expired replay-token evidence is never physically deleted
    /// without a legal-hold check (<c>PLAT-FEAT-703</c> Req 8).
    /// </summary>
    [Theory]
    [InlineData("ctms")]
    [InlineData("econsent")]
    [InlineData("etmf")]
    [InlineData("imaging")]
    [InlineData("interop")]
    [InlineData("knowledge")]
    [InlineData("payments")]
    [InlineData("safety")]
    [InlineData("tickets")]
    [InlineData("platform-host")]
    [GxPRequirement("SRS-SYS-005")]
    public async Task EveryDurableSigTokenHost_EitherResolvesLegalHoldGuardOrDisablesPruningFailClosed(string service)
    {
        await using var host = ServiceHosts.All[service](null);
        ISigTokenUseStore store = host.Services.GetRequiredService<ISigTokenUseStore>();
        store.Should().BeAssignableTo<IDurableSigTokenUseStore>();
        ISigTokenPruneStatus pruneStatus = store.Should().BeAssignableTo<ISigTokenPruneStatus>().Subject;

        ILegalHoldGuard? guard = host.Services.GetService<ILegalHoldGuard>();
        ITenantDirectory? directory = host.Services.GetService<ITenantDirectory>();

        if (guard is null)
        {
            pruneStatus.HasLegalHoldGuard.Should().BeFalse(
                "{0} does not register ILegalHoldGuard so pruning must fail closed", service);
            pruneStatus.IsBackgroundPruningEnabled.Should().BeFalse(
                "{0} must keep background signature-token pruning disabled without ILegalHoldGuard", service);
        }
        else
        {
            pruneStatus.HasLegalHoldGuard.Should().BeTrue();
            pruneStatus.IsBackgroundPruningEnabled.Should().Be(directory is not null);
        }
    }

    /// <summary>Platform Host's real composition root registers the durable store across composed product modules.</summary>
    [Fact]
    public void PlatformHostCompositionRoot_RegistersTheDurableTokenUseStore()
    {
        using var host = new WebApplicationFactory<Cadence.Platform.Host.Program>().WithWebHostBuilder(builder => builder
            .UseTestGatewaySecret()
            .UseTestDemographicsKey().UseTestRandomizationKey().UseTestCgtBarcodeKey()
            .UseTestBiometricLivenessKey().UseTestBeaconComprehensionKey()
            .UseTestPostgresConnectionString()
            .UseSetting(SigTokenRetentionOptions.AuditRetentionFloorDaysEnvironmentVariable, "9125")
            .ConfigureTestServices(services => services.RemoveBackgroundHostedServices()));

        ISigTokenUseStore store = host.Services.GetRequiredService<ISigTokenUseStore>();
        store.Should().BeAssignableTo<IDurableSigTokenUseStore>();
        store.Should().BeOfType<PostgresSigTokenUseStore<CoreSignatureTokenDbContext>>(
            "Platform Host must centralize single-use signature token persistence on CoreSignatureTokenDbContext regardless of product module registration order");

        host.Services.GetService<ILegalHoldGuard>().Should().NotBeNull(
            "Platform Host registers AddKernelPersistence and therefore resolves ILegalHoldGuard");
        host.Services.GetService<ITenantDirectory>().Should().NotBeNull(
            "Platform Host registers AddKernelPersistence and therefore resolves ITenantDirectory");
        host.Services.GetService<Cadence.Kernel.Security.ISigTokenRetentionGuard>().Should().NotBeNull(
            "Platform Host registers AddCoreGxPDurableSignatureTokens and therefore resolves CoreSignatureReceiptRetentionGuard");
        ISigTokenPruneStatus pruneStatus = store.Should().BeAssignableTo<ISigTokenPruneStatus>().Subject;
        pruneStatus.HasLegalHoldGuard.Should().BeTrue();
        pruneStatus.HasRetentionGuard.Should().BeTrue();
        pruneStatus.HasAuditRetentionFloor.Should().BeTrue();
        pruneStatus.IsBackgroundPruningEnabled.Should().BeTrue();
    }

    /// <summary>Product module opt-in registration never overwrites Core's already-registered durable store.</summary>
    [Fact]
    public void ProductSignatureTokenRegistration_PreservesExistingCoreDurableStore()
    {
        var configuration = new Microsoft.Extensions.Configuration.ConfigurationBuilder()
            .AddInMemoryCollection(new System.Collections.Generic.Dictionary<string, string?>
            {
                ["ConnectionStrings:cadence"] = TestHostSettings.PostgresConnectionString,
            })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddCoreGxPDurableSignatureTokens(configuration);
        services.AddGxPProductSignatureTokens<AssureDbContext>();

        using ServiceProvider provider = services.BuildServiceProvider();
        provider.GetRequiredService<ISigTokenUseStore>()
            .Should().BeOfType<PostgresSigTokenUseStore<CoreSignatureTokenDbContext>>();
    }

    /// <summary>Outside Development, a signed route over the process-local store fails startup and names the route.</summary>
    [Fact]
    [GxPRequirement("SRS-SYS-005")]
    public async Task StartupCheck_InProductionWithASignedRouteAndTheProcessLocalStore_RefusesToStart()
    {
        var check = Check(Environments.Production, new ReplayCache(), signedRoute: true);

        var act = () => check.StartAsync(TestContext.Current.CancellationToken);

        (await act.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Contain("/sign");
    }

    /// <summary>A durable store, Development, or a host with no signed route starts.</summary>
    [Theory]
    [InlineData("Production", true, false)]
    [InlineData("Development", false, true)]
    [InlineData("Production", false, false)]
    public async Task StartupCheck_OtherwiseStarts(string environment, bool durable, bool signedRoute)
    {
        ISigTokenUseStore store = durable ? new DurableStore() : new ReplayCache();
        var check = Check(environment, store, signedRoute || durable);

        await check.StartAsync(TestContext.Current.CancellationToken);
    }

    private static SigTokenUseStoreStartupCheck Check(string environment, ISigTokenUseStore store, bool signedRoute)
    {
        var builder = new RouteEndpointBuilder(_ => Task.CompletedTask, Microsoft.AspNetCore.Routing.Patterns.RoutePatternFactory.Parse("/sign"), 0);
        if (signedRoute)
        {
            builder.Metadata.Add(ElectronicSignatureRequired.Instance);
        }

        var services = new ServiceCollection()
            .AddSingleton<EndpointDataSource>(new DefaultEndpointDataSource(builder.Build()))
            .BuildServiceProvider();
        return new SigTokenUseStoreStartupCheck(services, store, new Environment(environment));
    }

    private sealed class DurableStore : IDurableSigTokenUseStore
    {
        public Task<bool> TryRecordFirstUseAsync(string tokenId, DateTimeOffset retainUntil, System.Threading.CancellationToken cancellationToken) =>
            Task.FromResult(true);

        public Task<bool> TryRecordFirstUseBatchAsync(
            System.Collections.Generic.IReadOnlyList<(string TokenId, DateTimeOffset RetainUntil)> uses,
            System.Threading.CancellationToken cancellationToken) =>
            Task.FromResult(true);
    }

    private sealed class Environment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "test";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
