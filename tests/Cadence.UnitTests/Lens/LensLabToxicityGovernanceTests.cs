using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Database;
using Cadence.Products.Lens.Contracts;
using Cadence.Products.Lens.Endpoints;
using Cadence.Products.Lens.Persistence;
using Cadence.Products.Lens.Toxicity;
using Cadence.Testing.Time;

using FluentAssertions;

using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

using Xunit;

namespace Cadence.UnitTests.Lens;

public sealed class LensLabToxicityGovernanceTests
{
    private static readonly ClinicalTenantId TenantId = new(Guid.Parse("33333333-4444-5555-6666-777777777777"));

    private sealed class TestClock : IGxPClock
    {
        public FakeClock Inner { get; } = new();
        public DateTimeOffset UtcNow => Inner.UtcNow;
    }

    private sealed class TestWriteLock(bool isWritable = true) : IGxPClinicalWriteLock
    {
        public Task<bool> IsWritableAsync(string studyCode, string? siteCode, string? subjectCode, CancellationToken cancellationToken) =>
            Task.FromResult(isWritable);
    }

    private sealed class TestScope : IGxPScopeGuard
    {
        public GxPCallerContext ResolveCaller(HttpContext httpContext) => throw new NotSupportedException();
        public bool CanAccessStudy(GxPCallerContext caller, string studyCode) => true;
        public bool CanAccessSite(GxPCallerContext caller, string siteCode) => true;
        public bool CanAccessParticipant(GxPCallerContext caller, string participantSubject) => true;
    }

    private sealed class SpyToxicityEventPublisher : ILensToxicityEventPublisher
    {
        public List<LensGrade3ToxicityDetected> Published { get; } = [];

        public Task PublishGrade3ToxicityDetectedAsync(LensGrade3ToxicityDetected notification, CancellationToken cancellationToken = default)
        {
            Published.Add(notification);
            return Task.CompletedTask;
        }
    }

    private static GxPCallerContext Caller() => new(
        ActorId: "pi-01",
        TenantId: TenantId,
        Roles: new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Site Investigator" },
        AssignedSites: new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "*" },
        AssignedStudies: new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "*" },
        IsParticipant: false,
        ParticipantSubject: null);

    private static LensDbContext CreateDb(FakeClock clock) =>
        new(new DbContextOptionsBuilder<LensDbContext>()
            .UseInMemoryDatabase($"LensToxicity_{Guid.NewGuid():N}")
            .UseInternalServiceProvider(TestSupport.TestEfServiceProviders.InMemoryIgnoringTransactions)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .AddInterceptors(new GxPAuditInterceptor(() => "pi-01", clock))
            .Options);

    [Fact(DisplayName = "ToxicityReviewActionPath_FormatsCanonicalEndpointPath")]
    public void ToxicityReviewActionPath_FormatsCanonicalEndpointPath()
    {
        LensEndpoints.ToxicityReviewActionPath("rev-123")
            .Should().Be("/api/v1/lens/labs/toxicity/review/rev-123/action");
        LensEndpoints.ToxicityReviewActionSemanticAction
            .Should().Be("lens.labs.toxicity.review");
    }

    [Fact(DisplayName = "ExecuteActionAsync_Confirm_PublishesToxicityNotification")]
    public async Task ExecuteActionAsync_Confirm_PublishesToxicityNotification()
    {
        var clock = new TestClock();
        await using LensDbContext db = CreateDb(clock.Inner);
        var publisher = new SpyToxicityEventPublisher();
        var service = new LabToxicityGovernanceService(db, new TestScope(), clock, new TestWriteLock(), publisher);
        ClinicalStudyId study = ClinicalStudyId.New();

        Result<StagedAdverseEventReviewResponse> staged = await service.StageReviewAsync(
            Caller(),
            new StageAdverseEventReviewRequest(
                study, ClinicalSiteId.New(), ClinicalParticipantId.New(), "V3", null,
                "ALT", "Alanine Aminotransferase", 350.0, "U/L", 3, "CTCAE_V5",
                "Alanine aminotransferase increased", "Grade 3 elevation", true, false, null, "Stage toxicity"),
            TestContext.Current.CancellationToken);

        staged.IsSuccess.Should().BeTrue();

        Result<StagedAdverseEventActionResponse> action = await service.ExecuteActionAsync(
            Caller(),
            staged.Value!.Id,
            new StagedAdverseEventActionRequest("CONFIRM", "Investigator confirmed Grade 3 ALT elevation"),
            TestContext.Current.CancellationToken);

        action.IsSuccess.Should().BeTrue();
        action.Value!.ReviewStatus.Should().Be("CONFIRMED");
        publisher.Published.Should().ContainSingle(e => e.TestCode == "ALT" && e.CtcaeGrade == 3 && e.IsHysLawWarning);
    }

    [Fact(DisplayName = "ExecuteActionAsync_Dismiss_WithoutNotificationPublish")]
    public async Task ExecuteActionAsync_Dismiss_WithoutNotificationPublish()
    {
        var clock = new TestClock();
        await using LensDbContext db = CreateDb(clock.Inner);
        var publisher = new SpyToxicityEventPublisher();
        var service = new LabToxicityGovernanceService(db, new TestScope(), clock, new TestWriteLock(), publisher);

        Result<StagedAdverseEventReviewResponse> staged = await service.StageReviewAsync(
            Caller(),
            new StageAdverseEventReviewRequest(
                ClinicalStudyId.New(), ClinicalSiteId.New(), ClinicalParticipantId.New(), "V4", null,
                "K", "Potassium", 6.2, "mmol/L", 3, "CTCAE_V5",
                "Hyperkalemia", "Hemolyzed sample", false, true, 40.0, "Stage sample"),
            TestContext.Current.CancellationToken);

        Result<StagedAdverseEventActionResponse> action = await service.ExecuteActionAsync(
            Caller(),
            staged.Value!.Id,
            new StagedAdverseEventActionRequest("DISMISS", "Hemolyzed specimen recollected"),
            TestContext.Current.CancellationToken);

        action.IsSuccess.Should().BeTrue();
        action.Value!.ReviewStatus.Should().Be("DISMISSED");
        publisher.Published.Should().BeEmpty();
    }

    [Fact(DisplayName = "ExecuteActionAsync_EscalateSae_PublishesWithGrade4")]
    public async Task ExecuteActionAsync_EscalateSae_PublishesWithGrade4()
    {
        var clock = new TestClock();
        await using LensDbContext db = CreateDb(clock.Inner);
        var publisher = new SpyToxicityEventPublisher();
        var service = new LabToxicityGovernanceService(db, new TestScope(), clock, new TestWriteLock(), publisher);

        Result<StagedAdverseEventReviewResponse> staged = await service.StageReviewAsync(
            Caller(),
            new StageAdverseEventReviewRequest(
                ClinicalStudyId.New(), ClinicalSiteId.New(), ClinicalParticipantId.New(), "V5", null,
                "TBILI", "Total Bilirubin", 8.5, "mg/dL", 4, "CTCAE_V5",
                "Blood bilirubin increased", "Severe hyperbilirubinemia", true, false, null, "Stage Grade 4"),
            TestContext.Current.CancellationToken);

        Result<StagedAdverseEventActionResponse> action = await service.ExecuteActionAsync(
            Caller(),
            staged.Value!.Id,
            new StagedAdverseEventActionRequest("ESCALATE_SAE", "Hospitalization required"),
            TestContext.Current.CancellationToken);

        action.IsSuccess.Should().BeTrue();
        action.Value!.ReviewStatus.Should().Be("ESCALATED_SAE");
        publisher.Published.Should().ContainSingle(e => e.CtcaeGrade == 4 && e.IsHysLawWarning);
    }

    [Fact(DisplayName = "EvaluateAsync_ReturnsCtcaeGradeAndHysLawStatus")]
    public async Task EvaluateAsync_ReturnsCtcaeGradeAndHysLawStatus()
    {
        var clock = new TestClock();
        await using LensDbContext db = CreateDb(clock.Inner);
        var service = new LabToxicityGovernanceService(db, new TestScope(), clock, new TestWriteLock(), new SpyToxicityEventPublisher());

        Result<LabToxicityEvaluateResponse> result = await service.EvaluateAsync(
            new LabToxicityEvaluateRequest("ALT", 240.0, "U/L", RefLow: 7.0, RefHigh: 40.0, BaselineValue: 25.0),
            TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value!.CtcaeGrade.Should().BeGreaterThanOrEqualTo(3);
        result.Value.IsCriticalAeTrigger.Should().BeTrue();
        result.Value.IsHysLawWarning.Should().BeFalse();
        result.Value.IsDeltaCheckAlert.Should().BeTrue();
    }
}
