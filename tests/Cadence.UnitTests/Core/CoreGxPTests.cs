using System;
using System.Collections.Generic;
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
using Cadence.Testing;

using FluentAssertions;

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

        first.PredecessorHash.Should().Be("GENESIS");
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
        audit.GetChain(tenantId, nameof(SampleGxPCommand)).Should().HaveCount(1);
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
