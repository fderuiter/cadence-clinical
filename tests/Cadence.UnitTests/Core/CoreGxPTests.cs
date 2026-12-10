using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Commands;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Signatures;
using Cadence.Core.GxP.Time;
using Cadence.Database.Tenancy;
using Cadence.Kernel;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Trust;
using Cadence.Products.Beacon;
using Cadence.Products.Beacon.Consumers;
using Cadence.Products.Lens;
using Cadence.Products.Lens.Contracts;
using Cadence.Testing;

using FluentAssertions;

using MassTransit;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.UnitTests.Core;

/// <summary>
/// Unit tests for <c>Cadence.Core.GxP</c> typed IDs, clock, Merkle audit chain, e-signatures, command pipeline,
/// live Delegation of Authority evaluation, RLS SQL parity, and module registration seam.
/// </summary>
[Trait("Category", "Unit")]
public sealed class CoreGxPTests
{
    [Fact]
    [KernelRule("K-ID-1")]
    public void TypedClinicalIds_RoundTripThroughValueConverters_AndMatchRlsSql()
    {
        var tenantId = ClinicalTenantId.New();
        var studyId = ClinicalStudyId.New();
        var siteId = ClinicalSiteId.New();
        var participantId = ClinicalParticipantId.New();

        tenantId.IsEmpty.Should().BeFalse();
        studyId.IsEmpty.Should().BeFalse();
        siteId.IsEmpty.Should().BeFalse();
        participantId.IsEmpty.Should().BeFalse();

        new ClinicalTenantIdConverter().ConvertFromProvider(tenantId.Value).Should().Be(tenantId);
        new ClinicalStudyIdConverter().ConvertFromProvider(studyId.Value).Should().Be(studyId);
        new ClinicalSiteIdConverter().ConvertFromProvider(siteId.Value).Should().Be(siteId);
        new ClinicalParticipantIdConverter().ConvertFromProvider(participantId.Value).Should().Be(participantId);

        GxPTenantRlsSql.EnableForTenantColumn("folio", "forms")
            .Should().Be(StandaloneTenantIsolationSql.EnableForTenantColumn("folio", "forms"));
        GxPTenantRlsSql.DisableForTenantColumn("folio", "forms")
            .Should().Be(StandaloneTenantIsolationSql.DisableForTenantColumn("folio", "forms"));
    }

    [Fact]
    [KernelRule("K-TIME-3")]
    [KernelRule("K-PROV-1")]
    public void MerkleAuditService_ChainsEntriesWithTenantAndReason_AndRejectsSystemActor()
    {
        var clock = new FakeGxPClock(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        using var provider = new ServiceCollection()
            .AddSingleton<IGxPClock>(clock)
            .AddCadenceCoreGxP()
            .BuildServiceProvider();

        var audit = provider.GetRequiredService<IGxPMerkleAuditService>();
        var tenantId = ClinicalTenantId.New();

        var first = audit.Append(new GxPAuditEntryInput(
            tenantId,
            "user-pi-01",
            "CREATE",
            "FormRecord",
            "form-1",
            "Initial data entry",
            "{\"value\":120}",
            clock.UtcNow));

        clock.Advance(TimeSpan.FromMinutes(5));

        var second = audit.Append(new GxPAuditEntryInput(
            tenantId,
            "user-pi-01",
            "UPDATE",
            "FormRecord",
            "form-1",
            "Corrected transcription error",
            "{\"value\":122}",
            clock.UtcNow));

        first.PredecessorHash.Should().Be(Cadence.Core.Domain.Audit.AuditLogEntry.GenesisPredecessorHash);
        second.PredecessorHash.Should().Be(first.BlockHash);
        second.BlockHash.Should().NotBe(first.BlockHash);

        var verification = audit.VerifyChain(tenantId, "FormRecord");
        verification.IsValid.Should().BeTrue();
        verification.VerifiedCount.Should().Be(2);

        Action systemActorAttempt = () => audit.Append(new GxPAuditEntryInput(
            tenantId,
            "system",
            "UPDATE",
            "FormRecord",
            "form-1",
            "Forbidden system write",
            "{}",
            clock.UtcNow));
        systemActorAttempt.Should().Throw<ArgumentException>();
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    public void ESignatureService_BindsReceiptToExactRevisionAndDigest_AndRecordsAuditEntry()
    {
        var clock = new FakeGxPClock(new DateTimeOffset(2026, 7, 1, 9, 30, 0, TimeSpan.Zero));
        using var provider = new ServiceCollection()
            .AddSingleton<IGxPClock>(clock)
            .AddCadenceCoreGxP()
            .BuildServiceProvider();

        var signatureService = provider.GetRequiredService<IGxPESignatureService>();
        var audit = provider.GetRequiredService<IGxPMerkleAuditService>();
        var tenantId = ClinicalTenantId.New();

        var receipt = signatureService.Sign(new GxPSignatureRequest(
            tenantId,
            "user-pi-01",
            "Dr. Elena Vance",
            "APPROVE",
            "CasebookForm",
            "form-42",
            3,
            "sha256:abc123",
            "Principal investigator sign-off"));

        signatureService.Verify(receipt, "sha256:abc123", 3).Should().BeTrue();
        signatureService.Verify(receipt, "sha256:tampered", 3).Should().BeFalse();
        signatureService.Verify(receipt, "sha256:abc123", 4).Should().BeFalse();

        audit.GetChain(tenantId, "CasebookForm").Should().ContainSingle(e => e.Action == "ESIGN");
        audit.VerifyChain(tenantId).IsValid.Should().BeTrue();
    }

    [Fact]
    [KernelRule("K-TX-1")]
    public async Task CommandDispatcher_RejectsSystemActorAndMissingReason_AndEnforcesIdempotency()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FakeGxPClock();
        var handler = new CountingCommandHandler();

        using var provider = new ServiceCollection()
            .AddSingleton<IGxPClock>(clock)
            .AddCadenceCoreGxP()
            .AddSingleton<IGxPCommandHandler<SampleGxPCommand, string>>(handler)
            .BuildServiceProvider();

        var dispatcher = provider.GetRequiredService<IGxPCommandDispatcher>();
        var audit = provider.GetRequiredService<IGxPMerkleAuditService>();
        var tenantId = ClinicalTenantId.New();

        var systemDenied = await dispatcher.DispatchAsync<SampleGxPCommand, string>(
            new SampleGxPCommand(tenantId, "system", "Invalid actor", "k1"),
            ct);
        systemDenied.IsSuccess.Should().BeFalse();
        systemDenied.ErrorCode.Should().Be("GXP.ACTOR_INVALID");

        var reasonDenied = await dispatcher.DispatchAsync<SampleGxPCommand, string>(
            new SampleGxPCommand(tenantId, "user-01", "   ", "k2"),
            ct);
        reasonDenied.IsSuccess.Should().BeFalse();
        reasonDenied.ErrorCode.Should().Be("GXP.REASON_REQUIRED");

        var first = await dispatcher.DispatchAsync<SampleGxPCommand, string>(
            new SampleGxPCommand(tenantId, "user-01", "Record baseline assessment", "idem-1"),
            ct);
        var replay = await dispatcher.DispatchAsync<SampleGxPCommand, string>(
            new SampleGxPCommand(tenantId, "user-01", "Record baseline assessment", "idem-1"),
            ct);

        first.IsSuccess.Should().BeTrue();
        replay.IsSuccess.Should().BeTrue();
        replay.Value.Should().Be(first.Value);
        handler.ExecutionCount.Should().Be(1);
        (await audit.GetChainAsync(tenantId, nameof(SampleGxPCommand), ct)).Should().HaveCount(1);
    }

    [Fact]
    [KernelRule("K-AUTH-1")]
    [KernelRule("K-SCOPE-1")]
    public async Task AuthorityEvaluator_SupportsLiveGrantAndImmediateRevocation()
    {
        var ct = TestContext.Current.CancellationToken;
        using var provider = new ServiceCollection()
            .AddCadenceCoreGxP()
            .BuildServiceProvider();

        var store = provider.GetRequiredService<IGxPAuthorityStore>();
        var evaluator = provider.GetRequiredService<IGxPAuthorityEvaluator>();
        var tenantId = ClinicalTenantId.New();
        var caller = new GxPCallerContext(
            "user-crc-01",
            tenantId,
            new HashSet<string>(["site_coordinator"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["SITE-101"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["CADENCE-001"], StringComparer.OrdinalIgnoreCase),
            false,
            null);

        (await evaluator.IsAuthorizedAsync(caller, "folio.form.sign", "SITE-101", ct)).Should().BeFalse();

        store.Grant(tenantId, "user-crc-01", "folio.form.sign", "SITE-101");
        (await evaluator.IsAuthorizedAsync(caller, "folio.form.sign", "SITE-101", ct)).Should().BeTrue();

        store.Revoke(tenantId, "user-crc-01", "folio.form.sign", "SITE-101");
        (await evaluator.IsAuthorizedAsync(caller, "folio.form.sign", "SITE-101", ct)).Should().BeFalse();
    }

    [Fact]
    [KernelRule("K-AUTH-4")]
    public async Task AuthorityEvaluator_RejectsServiceIdentitiesAndUnscopedGrantsForEmergencyUnblinding()
    {
        var ct = TestContext.Current.CancellationToken;
        using var provider = new ServiceCollection()
            .AddCadenceCoreGxP()
            .BuildServiceProvider();

        var store = provider.GetRequiredService<IGxPAuthorityStore>();
        var evaluator = provider.GetRequiredService<IGxPAuthorityEvaluator>();
        var tenantId = ClinicalTenantId.New();
        string studyScope = ClinicalStudyId.New().ToString();

        var serviceCaller = new GxPCallerContext(
            "svc:folio",
            tenantId,
            new HashSet<string>(["SYSTEM_SERVICE"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            false,
            null);
        store.Grant(tenantId, serviceCaller.ActorId, "allocate.unblind.emergency", studyScope);
        (await evaluator.IsAuthorizedAsync(serviceCaller, "allocate.unblind.emergency", studyScope, ct)).Should().BeFalse();

        var humanCaller = new GxPCallerContext(
            "clinician-01",
            tenantId,
            new HashSet<string>(["investigator"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            false,
            null);
        store.Grant(tenantId, humanCaller.ActorId, "allocate.unblind.emergency", studyScope);
        (await evaluator.IsAuthorizedAsync(humanCaller, "allocate.unblind.emergency", null, ct)).Should().BeFalse();
        (await evaluator.IsAuthorizedAsync(humanCaller, "allocate.unblind.emergency", studyScope, ct)).Should().BeTrue();
    }

    [Fact]
    [KernelRule("K-AUTH-1")]
    [KernelRule("K-SCOPE-1")]
    public async Task AuthorityEvaluator_DeniesStaticSysadminAndSponsorAdminWithoutExplicitGrant()
    {
        var ct = TestContext.Current.CancellationToken;
        using var provider = new ServiceCollection()
            .AddCadenceCoreGxP()
            .BuildServiceProvider();

        var evaluator = provider.GetRequiredService<IGxPAuthorityEvaluator>();
        var tenantId = ClinicalTenantId.New();

        foreach (string role in new[] { "sysadmin", "sponsor_admin" })
        {
            var caller = new GxPCallerContext(
                $"user-{role}",
                tenantId,
                new HashSet<string>([role], StringComparer.OrdinalIgnoreCase),
                new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
                new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
                false,
                null);

            (await evaluator.IsAuthorizedAsync(caller, "allocate.unblind.emergency", "STUDY-01", ct))
                .Should().BeFalse("{0} must never receive implicit DoA authority without an explicit grant", role);
            (await evaluator.IsAuthorizedAsync(caller, "assure.lock.enforce", null, ct))
                .Should().BeFalse("{0} must fail closed when no grant exists", role);
        }
    }

    [Fact]
    [KernelRule("K-AUTH-1")]
    [KernelRule("K-SCOPE-1")]
    public async Task AuthorityEvaluator_EvaluatesDurableKernelTrustGrantsAndScopeRestrictions()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FakeGxPClock(new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero));
        var tenantId = ClinicalTenantId.New();
        var studyA = new StudyId(Guid.CreateVersion7());
        var studyB = new StudyId(Guid.CreateVersion7());

        var trustReader = new StubKernelTrustReader(
        [
            new KernelGrantReadModel(
                GrantId: new GrantId(Guid.CreateVersion7()),
                VersionIndex: 1,
                ParentGrantId: null,
                GranteeKind: ActorKind.Person,
                GranteeId: "med-monitor-01",
                Capability: "allocate.unblind.emergency",
                RoleId: null,
                RoleCode: null,
                RoleName: null,
                Capabilities: ["allocate.unblind.emergency"],
                ScopeLevel: ScopeLevel.Study,
                ScopeTargetId: studyA.Value,
                ScopeCountry: null,
                StudyId: studyA,
                StudyCode: "STUDY-A",
                SiteId: null,
                SiteCode: null,
                StudySiteId: null,
                WithGrantOption: false,
                IssuedBy: "sponsor-doa-lead",
                InEffect: true,
                ValidFrom: clock.UtcNow.AddDays(-1),
                ValidTo: clock.UtcNow.AddDays(30),
                Revoked: false,
                Periods: []),
            new KernelGrantReadModel(
                GrantId: new GrantId(Guid.CreateVersion7()),
                VersionIndex: 2,
                ParentGrantId: null,
                GranteeKind: ActorKind.Person,
                GranteeId: "med-monitor-01",
                Capability: "allocate.unblind.emergency",
                RoleId: null,
                RoleCode: null,
                RoleName: null,
                Capabilities: ["allocate.unblind.emergency"],
                ScopeLevel: ScopeLevel.Study,
                ScopeTargetId: studyB.Value,
                ScopeCountry: null,
                StudyId: studyB,
                StudyCode: "STUDY-B",
                SiteId: null,
                SiteCode: null,
                StudySiteId: null,
                WithGrantOption: false,
                IssuedBy: "sponsor-doa-lead",
                InEffect: false,
                ValidFrom: clock.UtcNow.AddDays(-2),
                ValidTo: clock.UtcNow.AddDays(30),
                Revoked: true,
                Periods: []),
        ]);

        using var provider = new ServiceCollection()
            .AddSingleton<IGxPClock>(clock)
            .AddSingleton<IKernelTrustReader>(trustReader)
            .AddCadenceCoreGxP()
            .BuildServiceProvider();

        var evaluator = provider.GetRequiredService<IGxPAuthorityEvaluator>();
        var caller = new GxPCallerContext(
            "med-monitor-01",
            tenantId,
            new HashSet<string>(["medical_monitor"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            false,
            null);

        (await evaluator.IsAuthorizedAsync(caller, "allocate.unblind.emergency", studyA.Value.ToString("D"), ct)).Should().BeTrue();
        (await evaluator.IsAuthorizedAsync(caller, "allocate.unblind.emergency", "STUDY-A", ct)).Should().BeTrue();
        (await evaluator.IsAuthorizedAsync(caller, "allocate.unblind.emergency", studyB.Value.ToString("D"), ct)).Should().BeFalse();
        (await evaluator.IsAuthorizedAsync(caller, "allocate.unblind.emergency", "STUDY-OTHER", ct)).Should().BeFalse();
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public void CapabilityScopeResolver_ExtractsStudyAndSiteScopesFromQueryRouteAndBody()
    {
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalSiteId siteKey = ClinicalSiteId.New();
        var httpContext = new DefaultHttpContext();
        httpContext.Request.QueryString = new QueryString($"?studyKey={studyKey.Value:D}");
        httpContext.Request.RouteValues["siteCode"] = "SITE-042";

        var body = new ScopedBodySample(studyKey, siteKey);
        var invocationContext = new DefaultEndpointFilterInvocationContext(httpContext, body);

        IReadOnlyList<string> scopes = GxPCapabilityScopeResolver.ResolveScopeKeys(invocationContext);
        scopes.Should().Contain(studyKey.Value.ToString("D"));
        scopes.Should().Contain("SITE-042");
        scopes.Should().Contain(siteKey.Value.ToString("D"));
    }

    private sealed record ScopedBodySample(ClinicalStudyId StudyKey, ClinicalSiteId SiteKey);

    private sealed class StubKernelTrustReader(IReadOnlyList<KernelGrantReadModel> grants) : IKernelTrustReader
    {
        public Task<IReadOnlyList<KernelRoleReadModel>> ListRolesAsync(TenantId tenant, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<KernelRoleReadModel>>([]);

        public Task<KernelRoleReadModel?> FindRoleByCodeAsync(TenantId tenant, string code, CancellationToken cancellationToken = default) =>
            Task.FromResult<KernelRoleReadModel?>(null);

        public Task<IReadOnlyList<KernelGrantReadModel>> ListGrantsAsync(
            TenantId tenant,
            KernelGrantQuery query,
            CancellationToken cancellationToken = default)
        {
            var matching = new List<KernelGrantReadModel>();
            foreach (KernelGrantReadModel grant in grants)
            {
                if (!string.IsNullOrWhiteSpace(query.GranteeId)
                    && !string.Equals(grant.GranteeId, query.GranteeId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!query.IncludeInactive && (!grant.InEffect || grant.Revoked))
                {
                    continue;
                }

                matching.Add(grant);
            }

            return Task.FromResult<IReadOnlyList<KernelGrantReadModel>>(matching);
        }

        public Task<IReadOnlyList<KernelQualificationReadModel>> ListQualificationsAsync(
            TenantId tenant,
            KernelQualificationQuery query,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<KernelQualificationReadModel>>([]);

        public Task<IReadOnlyList<KernelQualificationRequirementReadModel>> ListQualificationRequirementsAsync(
            TenantId tenant,
            KernelQualificationRequirementQuery query,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<KernelQualificationRequirementReadModel>>([]);
    }

    [Fact]
    [KernelRule("K-MOD-1")]
    public void ModuleRegistry_RegistersProductModulesIdempotently()
    {
        var configuration = new ConfigurationBuilder().Build();
        var services = new ServiceCollection();
        services.AddCadenceCoreGxP();
        services.AddCadenceProductModule<StubProductModule>(configuration);
        services.AddCadenceProductModule<StubProductModule>(configuration);

        using var provider = services.BuildServiceProvider();
        var registry = provider.GetRequiredService<GxPModuleRegistry>();
        registry.Descriptors.Should().ContainSingle(d =>
            d.ModuleName == "StubProduct"
            && d.SchemaName == "stub"
            && d.RoutePrefix == "/api/v1/stub");
    }

    [Fact]
    [KernelRule("K-MOD-1")]
    public void AddCadenceProductModules_DiscoversAllProductModulesDeterministically_AndIsIdempotent()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:cadence"] = "Host=localhost;Port=5432;Database=cadence_test;Username=cadence_test",
            })
            .Build();
        var services = new ServiceCollection();
        services.AddCadenceCoreGxP();

        services.AddCadenceProductModules(configuration);
        int descriptorCountAfterFirstPass = services.Count;
        services.AddCadenceProductModules(configuration);

        services.Count.Should().Be(descriptorCountAfterFirstPass, "calling AddCadenceProductModules twice must not duplicate service registrations");

        using var provider = services.BuildServiceProvider();
        var registry = provider.GetRequiredService<GxPModuleRegistry>();
        registry.Descriptors.Select(d => d.ModuleName).Should().Equal(
            "allocate", "assure", "atlas", "beacon", "blueprint", "folio", "lens", "vigil");
    }

    [Fact]
    [KernelRule("K-MOD-1")]
    public void ConfigureCadenceProductModules_InvokesMassTransitHookForOptInModules()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:cadence"] = "Host=localhost;Port=5432;Database=cadence_test;Username=cadence_test",
            })
            .Build();
        var services = new ServiceCollection();
        services.AddCadenceCoreGxP();
        services.AddCadenceProductModule<BeaconModule>(configuration);

        services.AddMassTransit(bus =>
        {
            bus.ConfigureCadenceProductModules(services, configuration);
            bus.UsingInMemory((context, cfg) => cfg.ConfigureEndpoints(context));
        });

        services.Any(d => d.ServiceType == typeof(EConsentCompletedConsumer))
            .Should().BeTrue("BeaconModule must register its MassTransit consumer via ICadenceMassTransitModule");
        services.Any(d => d.ServiceType.FullName?.Contains("Outbox", StringComparison.Ordinal) == true)
            .Should().BeTrue("BeaconModule must configure its Entity Framework transactional outbox via ICadenceMassTransitModule");
    }

    [Fact]
    [KernelRule("K-MOD-1")]
    public void LensModule_RegistersImagingEvidenceClientOnlyWhenConfigured()
    {
        var withoutImagingConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:cadence"] = "Host=localhost;Port=5432;Database=cadence_test;Username=cadence_test",
            })
            .Build();
        var servicesWithoutImaging = new ServiceCollection();
        servicesWithoutImaging.AddCadenceCoreGxP();
        servicesWithoutImaging.AddCadenceProductModule<LensModule>(withoutImagingConfig);
        servicesWithoutImaging.Any(d => d.ServiceType == typeof(ILensImagingEvidenceSource))
            .Should().BeFalse("Lens imaging client must not be registered when IMAGING_SERVICE_URL is absent");

        var withImagingConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:cadence"] = "Host=localhost;Port=5432;Database=cadence_test;Username=cadence_test",
                ["IMAGING_SERVICE_URL"] = "https://imaging.internal.local",
            })
            .Build();
        var servicesWithImaging = new ServiceCollection();
        servicesWithImaging.AddCadenceCoreGxP();
        servicesWithImaging.AddCadenceProductModule<LensModule>(withImagingConfig);
        servicesWithImaging.Any(d => d.ServiceType == typeof(ILensImagingEvidenceSource))
            .Should().BeTrue("LensModule must register ILensImagingEvidenceSource when IMAGING_SERVICE_URL is configured");
        servicesWithImaging.Any(d => d.ServiceType == typeof(GxPProductReadCallerHandler))
            .Should().BeTrue("LensModule must attach GxPProductReadCallerHandler to the imaging evidence HTTP client");
    }

    private sealed record SampleGxPCommand(
        ClinicalTenantId TenantId,
        string ActorId,
        string ReasonForChange,
        string? IdempotencyKey) : IGxPCommand<string>;

    private sealed class CountingCommandHandler : IGxPCommandHandler<SampleGxPCommand, string>
    {
        public int ExecutionCount { get; private set; }

        public Task<GxPCommandResult<string>> HandleAsync(SampleGxPCommand command, CancellationToken cancellationToken)
        {
            ExecutionCount++;
            return Task.FromResult(GxPCommandResult<string>.Success($"ok-{ExecutionCount}"));
        }
    }

    private sealed class StubProductModule : ICadenceProductModule
    {
        public string ModuleName => "StubProduct";

        public string SchemaName => "stub";

        public string RoutePrefix => "/api/v1/stub";

        public void RegisterServices(IServiceCollection services, IConfiguration configuration)
        {
        }

        public void MapEndpoints(IEndpointRouteBuilder endpoints)
        {
        }
    }
}
