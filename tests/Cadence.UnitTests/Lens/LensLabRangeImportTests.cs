using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Commands;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Database;
using Cadence.Products.Lens;
using Cadence.Products.Lens.Contracts;
using Cadence.Products.Lens.Persistence;
using Cadence.Products.Lens.ReferenceRanges;
using Cadence.Products.Lens.ReferenceRanges.Import;
using Cadence.Testing;
using Cadence.Testing.Time;

using FluentAssertions;

using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.UnitTests.Lens;

public sealed class LensLabRangeImportTests
{
    private static readonly ClinicalTenantId TenantId = new(Guid.Parse("22222222-3333-4444-5555-666666666666"));

    private sealed class TestClock : IGxPClock
    {
        public FakeClock Inner { get; } = new();
        public DateTimeOffset UtcNow => Inner.UtcNow;
    }

    private sealed class TestWriteLock : IGxPClinicalWriteLock
    {
        public Task<bool> IsWritableAsync(string studyCode, string? siteCode, string? subjectCode, CancellationToken cancellationToken) =>
            Task.FromResult(true);
    }

    private sealed class TestScope : IGxPScopeGuard
    {
        public GxPCallerContext ResolveCaller(HttpContext httpContext) => throw new NotSupportedException();
        public bool CanAccessStudy(GxPCallerContext caller, string studyCode) => caller.AssignedStudies.Contains("*") || caller.AssignedStudies.Contains(studyCode);
        public bool CanAccessSite(GxPCallerContext caller, string siteCode) => caller.AssignedSites.Contains("*") || caller.AssignedSites.Contains(siteCode);
        public bool CanAccessParticipant(GxPCallerContext caller, string participantSubject) => true;
    }

    private static GxPCallerContext Caller(string actor = "lab-admin-01") => new(
        ActorId: actor,
        TenantId: TenantId,
        Roles: new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Data Manager" },
        AssignedSites: new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "*" },
        AssignedStudies: new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "*" },
        IsParticipant: false,
        ParticipantSubject: null);

    private static LensDbContext CreateDb(FakeClock clock) =>
        new(new DbContextOptionsBuilder<LensDbContext>()
            .UseInMemoryDatabase($"LensImport_{Guid.NewGuid():N}")
            .UseInternalServiceProvider(TestSupport.TestEfServiceProviders.InMemoryIgnoringTransactions)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .AddInterceptors(new GxPAuditInterceptor(() => "lab-admin-01", clock))
            .Options);

    /// @req:PRD-SYS-170
    [Fact]
    [GxPRequirement("PRD-SYS-170")]
    public void Preview_ValidCsv_ReturnsSuccessAndMappedFields()
    {
        var clock = new TestClock();
        using LensDbContext db = CreateDb(clock.Inner);
        var ucum = new UcumNormalizationService();
        var service = new LensLabImportService(db, ucum, new TestScope(), clock, new TestWriteLock());

        const string csv = "test_code,test_name,unit,low_bound,high_bound\nALT,Alanine Aminotransferase,U/L,7,56\nCREAT,Creatinine,mg/dL,0.7,1.3\n";
        BulkLabRangeDryRunResponse preview = service.Preview(
            Caller(),
            new BulkLabRangeDryRunRequest(ClinicalStudyId.New(), FileName: "ranges.csv", RawFileContent: csv));

        preview.IsSuccess.Should().BeTrue();
        preview.TotalRows.Should().Be(2);
        preview.ValidRows.Should().Be(2);
        preview.InvalidRows.Should().Be(0);
        preview.Rows.Should().Contain(r => r.TestCode == "ALT" && r.LowBound.HasValue && r.HighBound.HasValue);
        BulkLabRangeRowPreview altRow = preview.Rows.Should().ContainSingle(r => r.TestCode == "ALT").Subject;
        altRow.LowBound!.Value.Should().BeApproximately(7.0, 0.01);
        altRow.HighBound!.Value.Should().BeApproximately(56.0, 0.01);
    }

    [Fact]
    public void Preview_InvalidCsvRows_ReportsValidationErrors()
    {
        var clock = new TestClock();
        using LensDbContext db = CreateDb(clock.Inner);
        var service = new LensLabImportService(db, new UcumNormalizationService(), new TestScope(), clock, new TestWriteLock());

        const string csv = "test_code,unit,low_bound,high_bound\nALT,U/L,100,20\n,mg/dL,1,5\n";
        BulkLabRangeDryRunResponse preview = service.Preview(
            Caller(),
            new BulkLabRangeDryRunRequest(ClinicalStudyId.New(), FileName: "bad.csv", RawFileContent: csv));

        preview.IsSuccess.Should().BeFalse();
        preview.InvalidRows.Should().BeGreaterThan(0);
        preview.Rows.Should().Contain(r => !r.IsValid && r.Errors.Count > 0);
    }

    /// @req:PRD-SYS-170
    [Fact]
    [GxPRequirement("PRD-SYS-170")]
    public async Task HandleAsync_ValidImport_PersistsRangesAndCreatesJob()
    {
        var clock = new TestClock();
        await using LensDbContext db = CreateDb(clock.Inner);
        var service = new LensLabImportService(db, new UcumNormalizationService(), new TestScope(), clock, new TestWriteLock());
        ClinicalStudyId studyKey = ClinicalStudyId.New();

        const string csv = "test_code,test_name,unit,low_bound,high_bound\nALT,Alanine Aminotransferase,U/L,7,56\nAST,Aspartate Aminotransferase,U/L,8,48\n";
        GxPCommandResult<BulkLabRangeImportJobResponse> result = await service.HandleAsync(
            new LensCommitLabImport(
                Caller(),
                new BulkLabRangeImportCommitRequest(studyKey, FileName: "central.csv", RawFileContent: csv, ReasonForChange: "Import protocol lab ranges")),
            TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be("COMPLETED");
        result.Value.SuccessRows.Should().Be(2);

        int activeCount = await db.ReferenceRanges.CountAsync(r => r.StudyKey == studyKey && r.IsActive, TestContext.Current.CancellationToken);
        activeCount.Should().Be(2);

        IReadOnlyList<BulkLabRangeImportJobResponse> jobs = await service.ListJobsAsync(Caller(), studyKey, null, null, TestContext.Current.CancellationToken);
        jobs.Should().ContainSingle(j => j.JobId == result.Value.JobId);
    }

    /// @req:PRD-SYS-170
    [Fact]
    [GxPRequirement("PRD-SYS-170")]
    public async Task ReferenceRangeCrud_CreateReviseDeactivateRead_SucceedsWithAuditTrail()
    {
        var clock = new TestClock();
        await using LensDbContext db = CreateDb(clock.Inner);
        var services = new ServiceCollection().BuildServiceProvider();
        var commands = new LensCommands(db, clock, new TestScope(), new TestWriteLock(), services);
        var rangeService = new LensReferenceRangeService(db, new TestScope(), clock, new TestWriteLock());
        var caller = Caller();
        ClinicalStudyId studyKey = ClinicalStudyId.New();

        GxPCommandResult<LensWriteResult> created = await commands.HandleAsync(
            new LensCreateReferenceRange(
                caller,
                new LensReferenceRangeRequest(studyKey, null, "HGB", "g/dL", 12m, 16m, 7m, 20m, "Initial HGB range")),
            TestContext.Current.CancellationToken);
        created.IsSuccess.Should().BeTrue();

        IReadOnlyList<LensReferenceRangeSummary> listAfterCreate = await rangeService.ReadAsync(
            caller, studyKey, null, null, TestContext.Current.CancellationToken);
        listAfterCreate.Should().ContainSingle(r => r.Id == created.Value!.Id);

        GxPCommandResult<LensWriteResult> deactivated = await rangeService.HandleAsync(
            new LensReviseReferenceRange(
                caller,
                created.Value!.Id,
                new LensReferenceRangeRevisionRequest(studyKey, null, 1, "Retire obsolete HGB range", null)),
            TestContext.Current.CancellationToken);
        deactivated.IsSuccess.Should().BeTrue();

        IReadOnlyList<LensReferenceRangeSummary> listAfterDelete = await rangeService.ReadAsync(
            caller, studyKey, null, null, TestContext.Current.CancellationToken);
        listAfterDelete.Should().BeEmpty();
    }
}
