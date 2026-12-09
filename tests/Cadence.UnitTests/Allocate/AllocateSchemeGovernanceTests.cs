using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

using Cadence.Core.Domain;
using Cadence.Core.Domain.Randomization;
using Cadence.Products.Allocate.Contracts;
using Cadence.Products.Allocate.Persistence;
using Cadence.Products.Allocate.Randomization;
using Cadence.Testing;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;

using Xunit;

namespace Cadence.UnitTests.Allocate;

public sealed class AllocateSchemeGovernanceTests
{
    private static readonly Dictionary<string, int> TwoArms = new() { ["Active"] = 1, ["Placebo"] = 1 };
    private static readonly Dictionary<string, List<string>> TwoFactors = new()
    {
        ["AgeGroup"] = ["<65", ">=65"],
        ["Severity"] = ["Mild", "Severe"]
    };

    [Fact]
    [GxPRequirement("PRD-SUB-003")]
    public async Task DraftSchemeAsync_PermutedBlock_StratifiesByEveryFactorLevelCombination()
    {
        await using AllocateDbContext db = AllocateTestHelper.CreateInMemoryDb();
        var service = CreateService(db);
        var caller = AllocateTestHelper.Caller("biostat-01");

        Result<RandomizationSchemeResponse> result = await service.DraftSchemeAsync(
            caller,
            new RandomizationSchemeDraftRequest(
                StudyCode: "STUDY-RAND-01",
                Method: "permuted_block",
                Arms: TwoArms,
                StratificationFactors: TwoFactors,
                BlockSizes: [4],
                SlotsPerStratum: 8),
            "Initial protocol scheme draft",
            TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Version.Should().Be(1);
        result.Value.Status.Should().Be("DRAFT");
        result.Value.CohortCount.Should().Be(2);
        result.Value.ListSize.Should().Be(32); // 4 strata * 8 slots

        string serializedScheme = JsonSerializer.Serialize(result.Value);
        serializedScheme.Should().NotContain("Active");
        serializedScheme.Should().NotContain("Placebo");

        List<string> strata = await db.ListSlots.AsNoTracking()
            .Where(s => s.SchemeId == result.Value.Id)
            .Select(s => s.StratumKey)
            .Distinct()
            .ToListAsync(TestContext.Current.CancellationToken);

        strata.Should().HaveCount(4);
        strata.Should().Contain("AgeGroup=<65|Severity=Mild");
        strata.Should().Contain("AgeGroup=>=65|Severity=Severe");
    }

    [Fact]
    public async Task DraftSchemeAsync_WithoutFactors_UsesSingleDefaultStratum()
    {
        await using AllocateDbContext db = AllocateTestHelper.CreateInMemoryDb();
        var service = CreateService(db);

        Result<RandomizationSchemeResponse> result = await service.DraftSchemeAsync(
            AllocateTestHelper.Caller("biostat-01"),
            new RandomizationSchemeDraftRequest(
                StudyCode: "STUDY-RAND-02",
                Method: "permuted_block",
                Arms: TwoArms,
                BlockSizes: [4],
                SlotsPerStratum: 4),
            "Unstratified scheme",
            TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        List<string> strata = await db.ListSlots.AsNoTracking()
            .Where(s => s.SchemeId == result.Value!.Id)
            .Select(s => s.StratumKey)
            .Distinct()
            .ToListAsync(TestContext.Current.CancellationToken);
        strata.Should().Equal("DEFAULT");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-2)]
    [InlineData(3)]
    [InlineData(5)]
    public async Task DraftSchemeAsync_RefusesBlockSizeNotMultipleOfRatioSum(int blockSize)
    {
        await using AllocateDbContext db = AllocateTestHelper.CreateInMemoryDb();
        var service = CreateService(db);

        Result<RandomizationSchemeResponse> result = await service.DraftSchemeAsync(
            AllocateTestHelper.Caller("biostat-01"),
            new RandomizationSchemeDraftRequest("STUDY-RAND-03", "permuted_block", TwoArms, BlockSizes: [blockSize], SlotsPerStratum: 4),
            "Bad block size",
            TestContext.Current.CancellationToken);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("ALLOCATE.INVALID_BLOCK_SIZE");
    }

    [Theory]
    [InlineData(0.5)]
    [InlineData(0.3)]
    public async Task DraftSchemeAsync_Minimization_RequiresFactorsAndProbabilityAboveHalf(double probability)
    {
        await using AllocateDbContext db = AllocateTestHelper.CreateInMemoryDb();
        var service = CreateService(db);
        var caller = AllocateTestHelper.Caller("biostat-01");

        Result<RandomizationSchemeResponse> noFactors = await service.DraftSchemeAsync(
            caller,
            new RandomizationSchemeDraftRequest("STUDY-MIN-01", "minimization", TwoArms, PreferredArmProbability: 0.8),
            "No factors",
            TestContext.Current.CancellationToken);
        noFactors.IsFailure.Should().BeTrue();
        noFactors.Error!.Code.Should().Be("ALLOCATE.INVALID_MINIMIZATION");

        Result<RandomizationSchemeResponse> lowProb = await service.DraftSchemeAsync(
            caller,
            new RandomizationSchemeDraftRequest("STUDY-MIN-01", "minimization", TwoArms, StratificationFactors: TwoFactors, PreferredArmProbability: probability),
            "Low probability",
            TestContext.Current.CancellationToken);
        lowProb.IsFailure.Should().BeTrue();
        lowProb.Error!.Code.Should().Be("ALLOCATE.INVALID_MINIMIZATION");
    }

    [Fact]
    [GxPRequirement("PRD-SUB-004")]
    public async Task ApproveSchemeAsync_ByDrafterRefused_AndBySecondPersonRetiresPriorVersion()
    {
        await using AllocateDbContext db = AllocateTestHelper.CreateInMemoryDb();
        var service = CreateService(db);
        var drafter = AllocateTestHelper.Caller("biostat-01");
        var approver = AllocateTestHelper.Caller("medical-lead-02");

        Result<RandomizationSchemeResponse> v1 = await service.DraftSchemeAsync(
            drafter,
            new RandomizationSchemeDraftRequest("STUDY-APP-01", "permuted_block", TwoArms, BlockSizes: [2], SlotsPerStratum: 4),
            "Draft v1",
            TestContext.Current.CancellationToken);
        v1.IsSuccess.Should().BeTrue();

        Result<RandomizationSchemeResponse> selfApprove = await service.ApproveSchemeAsync(
            drafter, v1.Value!.Id, "Self approval attempt", TestContext.Current.CancellationToken);
        selfApprove.IsFailure.Should().BeTrue();
        selfApprove.Error!.Code.Should().Be("ALLOCATE.SEPARATION_OF_DUTIES");

        Result<RandomizationSchemeResponse> approvedV1 = await service.ApproveSchemeAsync(
            approver, v1.Value.Id, "QA reviewed and approved v1", TestContext.Current.CancellationToken);
        approvedV1.IsSuccess.Should().BeTrue();
        approvedV1.Value!.Status.Should().Be("APPROVED");

        Result<RandomizationSchemeResponse> doubleApprove = await service.ApproveSchemeAsync(
            approver, v1.Value.Id, "Duplicate approval", TestContext.Current.CancellationToken);
        doubleApprove.IsFailure.Should().BeTrue();
        doubleApprove.Error!.Code.Should().Be("ALLOCATE.SCHEME_STATE_INVALID");

        Result<RandomizationSchemeResponse> v2 = await service.DraftSchemeAsync(
            drafter,
            new RandomizationSchemeDraftRequest("STUDY-APP-01", "permuted_block", TwoArms, BlockSizes: [2], SlotsPerStratum: 4),
            "Amendment v2",
            TestContext.Current.CancellationToken);
        Result<RandomizationSchemeResponse> approvedV2 = await service.ApproveSchemeAsync(
            approver, v2.Value!.Id, "Approve v2", TestContext.Current.CancellationToken);
        approvedV2.IsSuccess.Should().BeTrue();

        AllocateSchemeVersion? retiredV1 = await db.SchemeVersions.AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == v1.Value.Id, TestContext.Current.CancellationToken);
        retiredV1!.Status.Should().Be(AllocateSchemeStatus.Retired);
        retiredV1.RetiredAt.Should().NotBeNull();
    }

    [Fact]
    [GxPRequirement("PRD-SUB-001")]
    public async Task RandomizeAsync_ConsumesSlotOnce_RejectsDuplicateSubject_AndHidesArmUntilReveal()
    {
        await using AllocateDbContext db = AllocateTestHelper.CreateInMemoryDb();
        var service = CreateService(db);

        Result<RandomizationSchemeResponse> draft = await service.DraftSchemeAsync(
            AllocateTestHelper.Caller("biostat-01"),
            new RandomizationSchemeDraftRequest("STUDY-PROT-01", "permuted_block", TwoArms, StratificationFactors: TwoFactors, BlockSizes: [2], SlotsPerStratum: 4),
            "Draft",
            TestContext.Current.CancellationToken);
        await service.ApproveSchemeAsync(AllocateTestHelper.Caller("lead-02"), draft.Value!.Id, "Approved", TestContext.Current.CancellationToken);

        Result<RandomizationResponse> receipt = await service.RandomizeAsync(
            AllocateTestHelper.Caller("crc-01"),
            "SUBJ-101",
            new RandomizeSubjectRequest(
                StratificationFactors: new Dictionary<string, string> { ["Severity"] = "Mild", ["AgeGroup"] = "<65" },
                SiteCode: "SITE-01",
                StudyCode: "STUDY-PROT-01"),
            "Randomize participant",
            TestContext.Current.CancellationToken);

        receipt.IsSuccess.Should().BeTrue();
        receipt.Value!.StratumKey.Should().Be("AgeGroup=<65|Severity=Mild");
        receipt.Value.Status.Should().Be("RANDOMIZED");

        Result<RandomizationResponse> duplicate = await service.RandomizeAsync(
            AllocateTestHelper.Caller("crc-01"),
            "SUBJ-101",
            new RandomizeSubjectRequest(
                StratificationFactors: new Dictionary<string, string> { ["Severity"] = "Mild", ["AgeGroup"] = "<65" },
                SiteCode: "SITE-01",
                StudyCode: "STUDY-PROT-01"),
            "Duplicate attempt",
            TestContext.Current.CancellationToken);
        duplicate.IsFailure.Should().BeTrue();
        duplicate.Error!.Code.Should().Be("ALLOCATE.ALREADY_RANDOMIZED");

        RevealedAllocation? revealed = await service.RevealAsync(
            AllocateTestHelper.Caller("safety-01"), "SUBJ-101", TestContext.Current.CancellationToken);
        revealed.Should().NotBeNull();
        revealed!.Arm.Should().BeOneOf("Active", "Placebo");
    }

    [Fact]
    [KernelRule("K-AUTH-4")]
    public async Task ListSchemesAsync_OmitsPlaintextArms_AndExposesBlindedCohortCount()
    {
        await using AllocateDbContext db = AllocateTestHelper.CreateInMemoryDb();
        var service = CreateService(db);

        await service.DraftSchemeAsync(
            AllocateTestHelper.Caller("biostat-01", "unblinded_statistician"),
            new RandomizationSchemeDraftRequest("STUDY-REDACT-01", "permuted_block", TwoArms, BlockSizes: [4], SlotsPerStratum: 4),
            "Draft scheme",
            TestContext.Current.CancellationToken);

        Result<IReadOnlyList<RandomizationSchemeResponse>> blindedResult = await service.ListSchemesAsync(
            AllocateTestHelper.Caller("dm-01", "sponsor_dm"),
            "STUDY-REDACT-01",
            TestContext.Current.CancellationToken);
        blindedResult.IsSuccess.Should().BeTrue();
        blindedResult.Value.Should().ContainSingle();
        blindedResult.Value![0].CohortCount.Should().Be(2);
        blindedResult.Value[0].ConfigurationHash.Should().NotBeNullOrWhiteSpace();
        string blindedJson = JsonSerializer.Serialize(blindedResult.Value);
        blindedJson.Should().NotContain("Active").And.NotContain("Placebo");

        Result<IReadOnlyList<RandomizationSchemeResponse>> unblindedResult = await service.ListSchemesAsync(
            AllocateTestHelper.Caller("biostat-01", "unblinded_statistician"),
            "STUDY-REDACT-01",
            TestContext.Current.CancellationToken);
        unblindedResult.IsSuccess.Should().BeTrue();
        unblindedResult.Value![0].CohortCount.Should().Be(2);
        string unblindedJson = JsonSerializer.Serialize(unblindedResult.Value);
        unblindedJson.Should().NotContain("Active").And.NotContain("Placebo");
    }

    private static AllocateSchemeGovernanceService CreateService(AllocateDbContext db) =>
        new(
            db,
            AllocateTestHelper.CreateProtector(),
            new PermissiveScopeGuard(),
            new TestGxPClock(),
            new AllowAllWriteLock());
}
