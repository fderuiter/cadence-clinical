using System;
using System.Collections.Generic;
using System.Threading.Tasks;

using Cadence.Core.Domain.Supply;
using Cadence.Products.Allocate.Cgt;
using Cadence.Products.Allocate.Contracts;
using Cadence.Products.Allocate.Persistence;
using Cadence.Products.Allocate.Security;
using Cadence.Testing;
using Cadence.Testing.Time;

using FluentAssertions;

using Microsoft.Extensions.Options;

using Xunit;

namespace Cadence.UnitTests.Allocate;

public sealed class AllocateCgtServiceTests
{
    [Fact]
    [GxPRequirement("PRD-SCM-006")]
    public async Task InitializeApheresisAsync_CreatesChainOfCustodyAndHarvestMilestone()
    {
        var clock = new TestGxPClock();
        await using AllocateDbContext db = AllocateTestHelper.CreateInMemoryDb(clock.Inner, "crc-01");
        AllocateCgtService service = CreateService(db, clock);
        var caller = AllocateTestHelper.Caller("crc-01");
        string validDin = Isbt128Engine.GenerateDin("W1234", 26, 123456);

        CgtChainOfCustodyResponse chain = await service.InitializeApheresisAsync(
            caller,
            new CgtApheresisCreateRequest("STUDY-CGT-01", "SITE-01", "SUBJ-01", validDin, ApheresisBagIdentifier: "BAG-01"),
            TestContext.Current.CancellationToken);

        chain.Din.Should().Be(validDin);
        chain.Status.Should().Be("ACTIVE");
        chain.CurrentStage.Should().Be("APHERESIS");

        CgtFullTraceabilityResponse trace = await service.GetFullTraceabilityAsync(
            caller, "STUDY-CGT-01", "SUBJ-01", TestContext.Current.CancellationToken);
        trace.Milestones.Should().ContainSingle(m => m.MilestoneType == "APHERESIS_COLLECTION");
    }

    [Fact]
    public async Task InitializeApheresisAsync_ThrowsOnInvalidDin()
    {
        var clock = new TestGxPClock();
        await using AllocateDbContext db = AllocateTestHelper.CreateInMemoryDb(clock.Inner);
        AllocateCgtService service = CreateService(db, clock);

        await Assert.ThrowsAsync<ArgumentException>(() => service.InitializeApheresisAsync(
            AllocateTestHelper.Caller("crc-01"),
            new CgtApheresisCreateRequest("STUDY-CGT-01", "SITE-01", "SUBJ-01", "BAD-DIN"),
            TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task InitializeApheresisAsync_WithoutActor_ThrowsUnauthorizedAccess()
    {
        var clock = new TestGxPClock();
        await using AllocateDbContext db = AllocateTestHelper.CreateInMemoryDb(clock.Inner);
        AllocateCgtService service = CreateService(db, clock);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.InitializeApheresisAsync(
            AllocateTestHelper.Caller(string.Empty),
            new CgtApheresisCreateRequest("STUDY-CGT-01", "SITE-01", "SUBJ-01"),
            TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RecordMilestoneAsync_DetectsTemperatureExcursion_AndQuarantinesChain()
    {
        var clock = new TestGxPClock();
        await using AllocateDbContext db = AllocateTestHelper.CreateInMemoryDb(clock.Inner);
        AllocateCgtService service = CreateService(db, clock);
        var caller = AllocateTestHelper.Caller("courier-01");

        CgtChainOfCustodyResponse chain = await service.InitializeApheresisAsync(
            caller,
            new CgtApheresisCreateRequest("STUDY-CGT-02", "SITE-01", "SUBJ-02"),
            TestContext.Current.CancellationToken);

        CgtMilestoneResponse milestone = await service.RecordMilestoneAsync(
            caller,
            new CgtMilestoneCreateRequest("STUDY-CGT-02", chain.Id, "CRYO_TRANSIT", "TEMP_CHECK", TemperatureCelsius: -115.0),
            TestContext.Current.CancellationToken);

        milestone.TemperatureStatus.Should().Be("EXCURSION");
        CgtFullTraceabilityResponse trace = await service.GetFullTraceabilityAsync(
            caller, "STUDY-CGT-02", "SUBJ-02", TestContext.Current.CancellationToken);
        trace.ChainOfCustody!.CryoTempExcursionCount.Should().Be(1);
        trace.ChainOfCustody.Status.Should().Be("QUARANTINED");
    }

    [Fact]
    public async Task VerifyBedsideAsync_RejectsDuplicateVerifiers_AndProtectsPrimaryTokenOnSecondaryFailure()
    {
        var clock = new TestGxPClock();
        await using AllocateDbContext db = AllocateTestHelper.CreateInMemoryDb(clock.Inner);
        AllocateCgtService service = CreateService(db, clock);

        string din = Isbt128Engine.GenerateDin("W1234", 26, 222222);
        string barcode = AllocateTestHelper.SignCgtBarcode("STUDY-CGT", "SITE-01", "SUBJ-01", din, "BATCH-01");
        var req = new CgtBedsideVerificationRequest(
            "STUDY-CGT", "SITE-01", "SUBJ-01", din, "BATCH-01", barcode, "SUBJ-01",
            "nurse-01", PrimarySignatureToken: "t1", SecondaryVerifierId: "nurse-01", SecondarySignatureToken: "t2");

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.VerifyBedsideAsync(AllocateTestHelper.Caller("nurse-01"), req, TestContext.Current.CancellationToken));

        string binding = req.TargetRecordBindingId();
        string primaryToken = AllocateTestHelper.CreateStepUpToken(
            "nurse-01", AllocateCgtService.BedsideVerifyAction, AllocateCgtService.BedsideVerifySemanticAction, binding);

        // Unverified secondary token must fail without burning primaryToken.
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.VerifyBedsideAsync(
                AllocateTestHelper.Caller("nurse-01"),
                req with { SecondaryVerifierId = "pi-02", PrimarySignatureToken = primaryToken, SecondarySignatureToken = "bad" },
                TestContext.Current.CancellationToken));

        // Now primaryToken still succeeds with valid secondary token.
        string secondaryToken = AllocateTestHelper.CreateStepUpToken(
            "pi-02", AllocateCgtService.BedsideVerifyAction, AllocateCgtService.BedsideVerifySemanticAction, binding, "Site Investigator");

        CgtBedsideVerificationResponse verified = await service.VerifyBedsideAsync(
            AllocateTestHelper.Caller("nurse-01"),
            req with { SecondaryVerifierId = "pi-02", PrimarySignatureToken = primaryToken, SecondarySignatureToken = secondaryToken },
            TestContext.Current.CancellationToken);

        verified.IsMatch.Should().BeTrue();
        verified.Status.Should().Be("VERIFIED");
        verified.UnlockToken.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task ExecuteInfusionAsync_RequiresUnlockToken_AndCompletesAfterBedsideVerify()
    {
        var clock = new TestGxPClock();
        await using AllocateDbContext db = AllocateTestHelper.CreateInMemoryDb(clock.Inner);
        AllocateCgtService service = CreateService(db, clock);
        var nurse = AllocateTestHelper.Caller("nurse-01");

        string din = Isbt128Engine.GenerateDin("W1234", 26, 333333);
        CgtChainOfCustodyResponse chain = await service.InitializeApheresisAsync(
            nurse, new CgtApheresisCreateRequest("STUDY-INF", "SITE-01", "SUBJ-INF", din), TestContext.Current.CancellationToken);

        await service.BindManufacturingBatchAsync(
            nurse, new CgtManufacturingBindRequest("STUDY-INF", chain.Id, "BATCH-99", "MFG-01"), TestContext.Current.CancellationToken);

        string barcode = AllocateTestHelper.SignCgtBarcode("STUDY-INF", "SITE-01", "SUBJ-INF", din, "BATCH-99");
        var verifyReq = new CgtBedsideVerificationRequest(
            "STUDY-INF", "SITE-01", "SUBJ-INF", din, "BATCH-99", barcode, "SUBJ-INF",
            "nurse-01", SecondaryVerifierId: "pi-02");
        string binding = verifyReq.TargetRecordBindingId();

        CgtBedsideVerificationResponse verified = await service.VerifyBedsideAsync(
            nurse,
            verifyReq with
            {
                PrimarySignatureToken = AllocateTestHelper.CreateStepUpToken("nurse-01", AllocateCgtService.BedsideVerifyAction, AllocateCgtService.BedsideVerifySemanticAction, binding),
                SecondarySignatureToken = AllocateTestHelper.CreateStepUpToken("pi-02", AllocateCgtService.BedsideVerifyAction, AllocateCgtService.BedsideVerifySemanticAction, binding)
            },
            TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.ExecuteInfusionAsync(
            nurse, new CgtInfusionExecuteRequest("STUDY-INF", "SITE-01", "SUBJ-INF", chain.Id, "WRONG-TOKEN", "nurse-01"), TestContext.Current.CancellationToken));

        CgtChainOfCustodyResponse infused = await service.ExecuteInfusionAsync(
            nurse, new CgtInfusionExecuteRequest("STUDY-INF", "SITE-01", "SUBJ-INF", chain.Id, verified.UnlockToken, "nurse-01"), TestContext.Current.CancellationToken);

        infused.Status.Should().Be("INFUSED");
        infused.CurrentStage.Should().Be("INFUSION");
    }

    [Fact]
    public async Task GenerateDestructionCertificateAsync_EnforcesDualWitnessesAndIssuesCryptographicSeal()
    {
        var clock = new TestGxPClock();
        await using AllocateDbContext db = AllocateTestHelper.CreateInMemoryDb(clock.Inner);
        AllocateCgtService service = CreateService(db, clock);
        var pharm = AllocateTestHelper.Caller("pharm-01");

        var req = new CgtDestructionCertificateCreateRequest(
            "STUDY-DEST", "SITE-01", "LOT-77", ["KIT-01"], ["VIAL-01"],
            "Residual biohazard disposal", "AUTOCLAVE", "Site Pharmacy",
            "pharm-01", Witness2Id: "pi-02");
        string binding = req.TargetRecordBindingId();

        CgtDestructionCertificateResponse cert = await service.GenerateDestructionCertificateAsync(
            pharm,
            req with
            {
                Witness1SignatureToken = AllocateTestHelper.CreateStepUpToken("pharm-01", AllocateCgtService.DestructionCertificateAction, AllocateCgtService.DestructionCertificateSemanticAction, binding),
                Witness2SignatureToken = AllocateTestHelper.CreateStepUpToken("pi-02", AllocateCgtService.DestructionCertificateAction, AllocateCgtService.DestructionCertificateSemanticAction, binding)
            },
            TestContext.Current.CancellationToken);

        cert.Status.Should().Be("ISSUED");
        cert.CryptographicSeal.Should().HaveLength(64);
    }

    private static AllocateCgtService CreateService(AllocateDbContext db, TestGxPClock clock)
    {
        var replayStore = new AllocateDualSignatureReplayStore();
        var verifier = new AllocateDualSignatureVerifier(replayStore, AllocateTestHelper.CreateConfiguration(), clock);
        var barcodeOptions = Options.Create(new CgtBarcodeProtectionOptions
        {
            KeyBase64 = AllocateTestHelper.TestCgtBarcodeKeyBase64
        });
        return new AllocateCgtService(db, new PermissiveScopeGuard(), clock, new AllowAllWriteLock(), barcodeOptions, verifier);
    }
}
