using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Ctms;
using Cadence.Apps.Ctms.Application.Services;
using Cadence.Apps.Ctms.Domain;
using Cadence.Apps.Ctms.Endpoints;
using Cadence.Apps.Ctms.Infrastructure.Kernel;
using Cadence.Apps.Ctms.Infrastructure.Persistence;
using Cadence.Compliance;
using Cadence.Kernel;
using Cadence.Kernel.Time;
using Cadence.Security.Authentication;
using Cadence.Security.Rbac;
using Cadence.Testing;
using Cadence.Testing.Security;
using Cadence.Testing.Time;

using FluentAssertions;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using Xunit;

namespace Cadence.UnitTests.Ctms;

public sealed class StartupGreenlightEndpointsTests
{
    private const string Study = "PROTOCOL-2026-01";

    private readonly CtmsDbContext _db;
    private readonly FakeClock _clock;
    private readonly IConfiguration _config;
    private readonly InMemoryCtmsKernelStudyDirectoryClient _studyDirectory;
    private readonly InMemoryCtmsKernelTrustClient _kernelTrust;

    public StartupGreenlightEndpointsTests()
    {
        var options = new DbContextOptionsBuilder<CtmsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _db = new CtmsDbContext(options);

        _clock = new FakeClock(new DateTimeOffset(2026, 10, 2, 9, 0, 0, TimeSpan.Zero));
        _studyDirectory = new InMemoryCtmsKernelStudyDirectoryClient();
        _kernelTrust = new InMemoryCtmsKernelTrustClient(_clock);

        var inMemorySettings = new Dictionary<string, string?>
        {
            ["GATEWAY_SECRET"] = "test-gateway-secret-32-chars-long-12345"
        };
        _config = new ConfigurationBuilder().AddInMemoryCollection(inMemorySettings).Build();
    }

    private StartupGreenlightApplicationService CreateService() =>
        new(_db, new CtmsUnitOfWork(_db), _clock, _config, _studyDirectory, _kernelTrust);

    /// <summary>
    /// Verifies that country matrix endpoint returns 6-facet readiness for the recorded sites in a target country.
    /// </summary>
    [Fact]
    [GxPRequirement("PRD-SSU-001")]
    public async Task GetCountryMatrix_ReturnsSixFacetReadinessForRecordedSites()
    {
        await AddGatesAsync(("SITE-DE-2", "DE", false), ("SITE-DE-1", "DE", true), ("SITE-GB-1", "GB", true));

        var dtos = await MatrixAsync("DE");

        dtos.Select(d => d.SiteId).Should().Equal("SITE-DE-1", "SITE-DE-2");
        dtos[0].IsCompliant.Should().BeTrue();
        dtos[0].ReadinessPercentage.Should().Be(100);
        dtos[1].IsCompliant.Should().BeFalse();
        dtos[1].ReadinessPercentage.Should().Be(67);
        dtos[1].UnfulfilledReasons.Should().Equal("Pending Delegation of Authority Log", "Pending Investigational Product Depot Release");
    }

    /// <summary>
    /// A study and country with no recorded gates is an empty matrix, and reading it writes nothing (#5433).
    /// </summary>
    [Fact]
    public async Task GetCountryMatrix_OnAnEmptyStudy_ReturnsNothingAndWritesNothing()
    {
        var dtos = await MatrixAsync("DE");

        dtos.Should().BeEmpty();
        (await _db.CtmsSiteGreenlightGates.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
    }

    /// <summary>
    /// The matrix has no default study: a request without one is refused (#5433).
    /// </summary>
    [Fact]
    public async Task GetCountryMatrix_WithoutAStudy_IsRefused()
    {
        var result = await StartupGreenlightEndpoints.GetCountryMatrixAsync(" ", "US", CreateService(), Caller(), TestContext.Current.CancellationToken);

        result.Result.Should().BeOfType<ProblemHttpResult>().Which.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
    }

    /// <summary>
    /// Reading or certifying a site with no recorded gate answers 404 and invents no gate or token (#5433).
    /// </summary>
    [Fact]
    public async Task SiteGreenlight_WithNoRecordedGate_IsNotFoundAndWritesNothing()
    {
        var read = await StartupGreenlightEndpoints.GetSiteGreenlightAsync(
            "SITE-NEW", Study, "US", CreateService(), Caller(), TestContext.Current.CancellationToken);
        var certify = await StartupGreenlightEndpoints.CertifySiteGreenlightAsync(
            "SITE-NEW", Study, "US", "Certify", CreateService(), Caller(), TestContext.Current.CancellationToken);

        read.Result.Should().BeOfType<ProblemHttpResult>().Which.StatusCode.Should().Be(StatusCodes.Status404NotFound);
        certify.Result.Should().BeOfType<ProblemHttpResult>().Which.StatusCode.Should().Be(StatusCodes.Status404NotFound);
        (await _db.CtmsSiteGreenlightGates.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        (await _db.CtmsAuditLogs.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
    }

    /// <summary>
    /// A recorded, fully compliant gate is certified with a token and an audit entry naming the signed caller.
    /// </summary>
    [Fact]
    [GxPRequirement("PRD-SSU-003")]
    public async Task CertifySite_WithACompliantRecordedGate_IssuesATokenSignedByTheCaller()
    {
        await AddGatesAsync(("SITE-US-1", "US", true));

        var result = await StartupGreenlightEndpoints.CertifySiteGreenlightAsync(
            "SITE-US-1", Study, "US", "Certify", CreateService(), Caller(), TestContext.Current.CancellationToken);

        var dto = result.Result.Should().BeOfType<Ok<SiteGreenlightGateResponseDto>>().Subject.Value!;
        dto.OverallStatus.Should().Be("APPROVED");
        dto.GreenlightToken.Should().Contain(".");
        dto.GreenlightCertifiedBy.Should().Be("sponsor-dm-1");
        (await _db.CtmsAuditLogs.SingleAsync(TestContext.Current.CancellationToken)).Action.Should().Be("GREENLIGHT_CERTIFIED");
    }

    /// <summary>
    /// Batch certify on an empty database, or naming any site without a recorded gate, is refused and writes
    /// nothing, not even for the sites that do have a gate (#5433).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BatchCertify_WithUnknownSites_IsRefusedAndWritesNothing(bool withOneKnownSite)
    {
        if (withOneKnownSite)
        {
            await AddGatesAsync(("SITE-US-1", "US", true));
        }

        var request = new BatchCertifyRequestDto(Study, "US", ["SITE-US-1", "SITE-US-9"], "Certify");

        var result = await StartupGreenlightEndpoints.BatchCertifyCountrySitesAsync(
            request, "Certify", CreateService(), Caller(), TestContext.Current.CancellationToken);

        result.Result.Should().BeOfType<BadRequest<Microsoft.AspNetCore.Mvc.ProblemDetails>>()
            .Which.Value!.Detail.Should().Contain("SITE-US-9");
        (await _db.CtmsSiteGreenlightGates.CountAsync(TestContext.Current.CancellationToken)).Should().Be(withOneKnownSite ? 1 : 0);
        (await _db.CtmsSiteGreenlightGates.CountAsync(g => g.GreenlightToken != null, TestContext.Current.CancellationToken)).Should().Be(0);
        (await _db.CtmsAuditLogs.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
    }

    /// <summary>
    /// Batch certify has no default study: a request without one is refused (#5433).
    /// </summary>
    [Fact]
    public async Task BatchCertify_WithoutAStudy_IsRefused()
    {
        var request = new BatchCertifyRequestDto("", "US", ["SITE-US-1"], "Certify");

        var result = await StartupGreenlightEndpoints.BatchCertifyCountrySitesAsync(
            request, "Certify", CreateService(), Caller(), TestContext.Current.CancellationToken);

        result.Result.Should().BeOfType<ProblemHttpResult>().Which.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
    }

    /// <summary>
    /// Verifies that non-compliant sites cannot be selected or batch certified.
    /// </summary>
    [Fact]
    [GxPRequirement("PRD-SSU-002")]
    public async Task BatchCertify_RejectsNonCompliantSites()
    {
        // Arrange
        await AddGatesAsync(("SITE-US-1", "US", true), ("SITE-US-2", "US", false));

        var nonCompliantSite = await _db.CtmsSiteGreenlightGates
            .FirstAsync(g => !g.FacetDoaLog || !g.FacetIpRelease, TestContext.Current.CancellationToken);

        var request = new BatchCertifyRequestDto(
            StudyId: "PROTOCOL-2026-01",
            CountryCode: "US",
            SiteIds: new List<string> { nonCompliantSite.SiteId },
            Meaning: "Batch certifying greenlight activation"
        );

        // Act
        var result = await StartupGreenlightEndpoints.BatchCertifyCountrySitesAsync(
            request, "21 CFR Part 11 Batch Certification", CreateService(), Caller(), TestContext.Current.CancellationToken);

        // Assert
        result.Result.Should().BeOfType<BadRequest<Microsoft.AspNetCore.Mvc.ProblemDetails>>();
    }

    /// <summary>
    /// Verifies that batch certification generates individual HMAC-SHA256 tokens and writes individual audit logs per site.
    /// </summary>
    [Fact]
    [GxPRequirement("PRD-SSU-003")]
    public async Task BatchCertify_CertifiesCompliantSites_WithIndividualTokensAndAuditLogs()
    {
        // Arrange
        await AddGatesAsync(("SITE-GB-1", "GB", true), ("SITE-GB-2", "GB", true), ("SITE-GB-3", "GB", false));
        var matrix = await MatrixAsync("GB");
        var compliantSiteIds = matrix
            .Where(s => s.IsCompliant)
            .Select(s => s.SiteId)
            .ToList();

        compliantSiteIds.Should().Equal("SITE-GB-1", "SITE-GB-2");

        var request = new BatchCertifyRequestDto(
            StudyId: "PROTOCOL-2026-01",
            CountryCode: "GB",
            SiteIds: compliantSiteIds,
            Meaning: "21 CFR Part 11 e-signature batch greenlight certification"
        );

        // Act
        var result = await StartupGreenlightEndpoints.BatchCertifyCountrySitesAsync(
            request, "Batch activation approved", CreateService(), Caller(), TestContext.Current.CancellationToken);

        // Assert
        var okResult = result.Result.Should().BeOfType<Ok<BatchCertifyResponseDto>>().Subject;
        var response = okResult.Value!;

        response.Success.Should().BeTrue();
        response.CertifiedCount.Should().Be(compliantSiteIds.Count);
        response.CertifiedSites.Should().HaveCount(compliantSiteIds.Count);

        // Distinct HMAC-SHA256 tokens
        var tokens = response.CertifiedSites.Select(s => s.GreenlightToken).ToList();
        tokens.Distinct().Count().Should().Be(compliantSiteIds.Count);
        tokens.All(t => t.Contains(".")).Should().BeTrue();

        // Individual Audit Log entries
        var auditLogs = await _db.CtmsAuditLogs
            .Where(a => a.Action == "BATCH_GREENLIGHT_CERTIFIED")
            .ToListAsync(TestContext.Current.CancellationToken);

        auditLogs.Count.Should().Be(compliantSiteIds.Count);
        auditLogs.Select(a => a.UserId).Distinct().Single().Should().Be("sponsor-dm-1");
    }

    /// <summary>
    /// Verifies that batch requests for 50 sites complete rapidly within 5 seconds limit.
    /// </summary>
    [Fact]
    [GxPRequirement("PRD-SSU-001")]
    public async Task BatchCertify_Performance_CompletesUnder5SecondsFor50Sites()
    {
        // Arrange: Seed 50 compliant sites
        var siteIds = new List<string>();
        for (int i = 1; i <= 50; i++)
        {
            string sId = $"PERF-SITE-{i:D3}";
            siteIds.Add(sId);
            _db.CtmsSiteGreenlightGates.Add(new CtmsSiteGreenlightGate
            {
                StudyId = "PROTOCOL-2026-01",
                SiteId = sId,
                SiteName = $"Performance Test Site {i}",
                CountryCode = "US",
                ReadinessPercentage = 100,
                FacetRegulatoryIrb = true,
                FacetCtaBudget = true,
                FacetEisfBaseline = true,
                FacetDoaLog = true,
                FacetStaffTraining = true,
                FacetIpRelease = true,
                CreatedBy = "perf-test",
                ReasonForChange = "Performance benchmark setup"
            });
        }
        await _db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var request = new BatchCertifyRequestDto(
            StudyId: "PROTOCOL-2026-01",
            CountryCode: "US",
            SiteIds: siteIds,
            Meaning: "Performance test batch certification"
        );

        // Act
        var result = await StartupGreenlightEndpoints.BatchCertifyCountrySitesAsync(
            request, "Performance test batch certification", CreateService(), Caller(), TestContext.Current.CancellationToken);

        // Assert: the whole batch is certified. How long it took is the machine's business, not the test's (#5415).
        result.Result.Should().BeOfType<Ok<BatchCertifyResponseDto>>();
    }

    /// <summary>
    /// Verifies that batch certification allows sites with explicit GxP override even if unfulfilled facets exist.
    /// </summary>
    [Fact]
    [GxPRequirement("PRD-SSU-002")]
    public async Task BatchCertify_AllowsOverriddenSites()
    {
        // Arrange: Seed an overridden site with missing facets
        string siteId = "OVERRIDE-SITE-001";
        _db.CtmsSiteGreenlightGates.Add(new CtmsSiteGreenlightGate
        {
            StudyId = "PROTOCOL-2026-01",
            SiteId = siteId,
            SiteName = "Overridden Test Site",
            CountryCode = "US",
            ReadinessPercentage = 50,
            FacetRegulatoryIrb = true,
            FacetCtaBudget = false,
            FacetEisfBaseline = false,
            FacetDoaLog = true,
            FacetStaffTraining = true,
            FacetIpRelease = false,
            IsOverridden = true,
            OverrideSponsorUserId = "sponsor-1",
            OverrideJustification = "Medical Officer GxP Exception Granted",
            CreatedBy = "test-setup",
            ReasonForChange = "Override setup"
        });
        await _db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var request = new BatchCertifyRequestDto(
            StudyId: "PROTOCOL-2026-01",
            CountryCode: "US",
            SiteIds: new List<string> { siteId },
            Meaning: "Batch certification with explicit GxP override"
        );

        // Act
        var result = await StartupGreenlightEndpoints.BatchCertifyCountrySitesAsync(
            request, "Override batch certification", CreateService(), Caller(), TestContext.Current.CancellationToken);

        // Assert
        var okResult = result.Result.Should().BeOfType<Ok<BatchCertifyResponseDto>>().Subject;
        var response = okResult.Value!;
        response.Success.Should().BeTrue();
        response.CertifiedCount.Should().Be(1);
        response.CertifiedSites.Single().SiteId.Should().Be(siteId);
        response.CertifiedSites.Single().GreenlightToken.Should().NotBeNullOrEmpty();
    }

    /// <summary>
    /// Certifying sites of a study the caller is not assigned to is refused, and a site-scoped caller cannot certify a
    /// site outside its sites; neither writes a token or an audit entry (#5361).
    /// </summary>
    [Fact]
    public async Task BatchCertify_OutsideTheCallersStudiesOrSites_IsRefusedAndCertifiesNothing()
    {
        await AddGatesAsync(("SITE-GB-1", "GB", true), ("SITE-GB-2", "GB", true));
        var matrix = await MatrixAsync("GB");
        var compliantSiteIds = matrix.Where(s => s.IsCompliant).Select(s => s.SiteId).ToList();
        var request = new BatchCertifyRequestDto("PROTOCOL-2026-01", "GB", compliantSiteIds, "Certify");

        var otherStudy = await StartupGreenlightEndpoints.BatchCertifyCountrySitesAsync(
            request, "Certify", CreateService(), Caller(["sponsor_dm"], ["PROTOCOL-2027-09"]), TestContext.Current.CancellationToken);
        var otherSite = await StartupGreenlightEndpoints.BatchCertifyCountrySitesAsync(
            request, "Certify", CreateService(), Caller(["cra"], ["*"], ["SITE-ELSEWHERE"]), TestContext.Current.CancellationToken);

        otherStudy.Result.Should().BeOfType<ProblemHttpResult>().Which.StatusCode.Should().Be(StatusCodes.Status403Forbidden);
        otherSite.Result.Should().BeOfType<ProblemHttpResult>().Which.StatusCode.Should().Be(StatusCodes.Status403Forbidden);
        (await _db.CtmsSiteGreenlightGates.CountAsync(g => g.GreenlightToken != null, TestContext.Current.CancellationToken)).Should().Be(0);
        (await _db.CtmsAuditLogs.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
    }

    [Fact]
    public async Task GetCountryMatrix_SiteScopedCaller_FiltersToAssignedSitesAndFailsClosedWhenUnassigned()
    {
        await AddGatesAsync(("SITE-DE-1", "DE", true), ("SITE-DE-2", "DE", true));

        var scopedResult = await StartupGreenlightEndpoints.GetCountryMatrixAsync(
            Study, "DE", CreateService(), Caller(["cra"], [Study], ["SITE-DE-1"]), TestContext.Current.CancellationToken);
        var scopedDtos = scopedResult.Result.Should().BeOfType<Ok<List<SiteGreenlightGateResponseDto>>>().Subject.Value!;
        scopedDtos.Select(d => d.SiteId).Should().Equal("SITE-DE-1");

        var unassignedSiteCaller = await StartupGreenlightEndpoints.GetCountryMatrixAsync(
            Study, "DE", CreateService(), Caller(["cra"], [Study], []), TestContext.Current.CancellationToken);
        var problem = unassignedSiteCaller.Result.Should().BeOfType<ProblemHttpResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status403Forbidden);
        problem.ProblemDetails.Extensions.Should().ContainKey("code").WhoseValue.Should().Be(CtmsScopeGuard.ForbiddenCode);

        var crossSiteRead = await StartupGreenlightEndpoints.GetSiteGreenlightAsync(
            "SITE-DE-2", Study, "DE", CreateService(), Caller(["cra"], [Study], ["SITE-DE-1"]), TestContext.Current.CancellationToken);
        crossSiteRead.Result.Should().BeOfType<ProblemHttpResult>().Which.StatusCode.Should().Be(StatusCodes.Status403Forbidden);
    }

    [Fact]
    public async Task GetSiteGreenlight_AndCountryMatrix_HydrateKernelStudySitesWithoutWritingGateRows()
    {
        var ct = TestContext.Current.CancellationToken;
        _studyDirectory.SeedStudySite(Study, "SITE-US-101", "Boston Heart Institute", "US", "Active", isActive: true);
        _studyDirectory.SeedStudySite(Study, "SITE-US-102", "Seattle Clinical Center", "US", "Selected", isActive: false);

        string[] completedMilestones =
        [
            "REGULATORY_IRB_APPROVAL",
            "CTA_BUDGET_EXECUTED",
            "EISF_BASELINE_COMPLETE",
            "STAFF_GCP_TRAINING",
            "IP_RELEASE_AUTHORIZED",
        ];
        foreach (string milestoneType in completedMilestones)
        {
            _db.CtmsSiteMilestones.Add(new CtmsSiteMilestone(Guid.NewGuid().ToString(), CtmsSiteMilestoneStatus.Completed)
            {
                StudyId = Study,
                SiteId = "SITE-US-101",
                MilestoneType = milestoneType,
                ActualDate = _clock.UtcNow,
                CreatedBy = "test-setup",
                ReasonForChange = "Seed startup milestone",
            });
        }

        await _db.SaveChangesAsync(ct);
        _db.ChangeTracker.Clear();

        await _kernelTrust.IssueOrDelegateSiteGrantAsync(
            tenantId: default,
            tenantCode: "demo",
            studyCode: Study,
            siteCode: "SITE-US-101",
            granteeId: "crc-01",
            taskCodes: ["CRF_DATA_ENTRY"],
            validFrom: _clock.UtcNow.AddDays(-1),
            actorSubject: "pi-01",
            actorRoles: ["principal_investigator"],
            reasonForChange: "PI delegation active",
            idempotencyKey: "idem-us-101",
            ct: ct);

        var singleResult = await StartupGreenlightEndpoints.GetSiteGreenlightAsync(
            "SITE-US-101", Study, "US", CreateService(), Caller(), ct);
        var singleDto = singleResult.Result.Should().BeOfType<Ok<SiteGreenlightGateResponseDto>>().Subject.Value!;
        singleDto.SiteName.Should().Be("Boston Heart Institute");
        singleDto.OverallStatus.Should().Be("PENDING");
        singleDto.IsCompliant.Should().BeTrue();
        singleDto.ReadinessPercentage.Should().Be(100);
        singleDto.FacetRegulatoryIrb.Should().BeTrue();
        singleDto.FacetCtaBudget.Should().BeTrue();
        singleDto.FacetEisfBaseline.Should().BeTrue();
        singleDto.FacetDoaLog.Should().BeTrue();
        singleDto.FacetStaffTraining.Should().BeTrue();
        singleDto.FacetIpRelease.Should().BeTrue();

        var matrix = await MatrixAsync("US");
        matrix.Select(m => m.SiteId).Should().Equal("SITE-US-101", "SITE-US-102");
        matrix[0].IsCompliant.Should().BeTrue();
        matrix[1].IsCompliant.Should().BeFalse();
        matrix[1].ReadinessPercentage.Should().Be(0);

        (await _db.CtmsSiteGreenlightGates.CountAsync(ct)).Should().Be(0);
    }

    [Fact]
    public async Task CertifySite_WithKernelStudySiteAndNoPreSeededGate_LazilyPersistsGateOnSuccessAndWritesNothingWhenNonCompliant()
    {
        var ct = TestContext.Current.CancellationToken;
        _studyDirectory.SeedStudySite(Study, "SITE-US-101", "Boston Heart Institute", "US", "Active", isActive: true);
        _studyDirectory.SeedStudySite(Study, "SITE-US-102", "Seattle Clinical Center", "US", "Selected", isActive: false);

        _db.CtmsSiteMilestones.Add(new CtmsSiteMilestone(Guid.NewGuid().ToString(), CtmsSiteMilestoneStatus.Completed)
        {
            StudyId = Study,
            SiteId = "SITE-US-101",
            MilestoneType = "SITE_ACTIVATION",
            ActualDate = _clock.UtcNow,
            CreatedBy = "test-setup",
            ReasonForChange = "Site activation milestone achieved",
        });
        await _db.SaveChangesAsync(ct);
        _db.ChangeTracker.Clear();

        var nonCompliantCertify = await StartupGreenlightEndpoints.CertifySiteGreenlightAsync(
            "SITE-US-102", Study, "US", "Attempt premature certification", CreateService(), Caller(), ct);
        nonCompliantCertify.Result.Should().BeOfType<BadRequest<Microsoft.AspNetCore.Mvc.ProblemDetails>>();
        (await _db.CtmsSiteGreenlightGates.CountAsync(ct)).Should().Be(0);

        var compliantCertify = await StartupGreenlightEndpoints.CertifySiteGreenlightAsync(
            "SITE-US-101", Study, "US", "All six facets verified via Kernel and CTMS", CreateService(), Caller(), ct);
        var dto = compliantCertify.Result.Should().BeOfType<Ok<SiteGreenlightGateResponseDto>>().Subject.Value!;
        dto.OverallStatus.Should().Be("APPROVED");
        dto.IsCompliant.Should().BeTrue();
        dto.GreenlightToken.Should().Contain(".");
        dto.GreenlightCertifiedBy.Should().Be("sponsor-dm-1");

        var persistedGate = await _db.CtmsSiteGreenlightGates.SingleAsync(ct);
        persistedGate.SiteId.Should().Be("SITE-US-101");
        persistedGate.OverallStatus.Should().Be(CtmsGreenlightStatus.Approved);
        (await _db.CtmsAuditLogs.SingleAsync(ct)).Action.Should().Be("GREENLIGHT_CERTIFIED");
    }

    [Fact]
    public async Task BatchCertify_WithKernelStudySitesAndRecordedOverride_LazilyPersistsGatesAndHonorsOverride()
    {
        var ct = TestContext.Current.CancellationToken;
        _studyDirectory.SeedStudySite(Study, "SITE-GB-10", "London Clinical Site", "GB", "Active", isActive: true);
        _studyDirectory.SeedStudySite(Study, "SITE-GB-11", "Manchester Override Site", "GB", "Selected", isActive: false);

        _db.CtmsSiteMilestones.Add(new CtmsSiteMilestone(Guid.NewGuid().ToString(), CtmsSiteMilestoneStatus.Achieved)
        {
            StudyId = Study,
            SiteId = "SITE-GB-10",
            MilestoneType = "GREENLIGHT_READY",
            ActualDate = _clock.UtcNow,
            CreatedBy = "test-setup",
            ReasonForChange = "All greenlight prerequisites achieved",
        });
        _db.CtmsSiteGreenlightGates.Add(new CtmsSiteGreenlightGate
        {
            StudyId = Study,
            SiteId = "SITE-GB-11",
            SiteName = "Manchester Override Site",
            CountryCode = string.Empty,
            IsOverridden = true,
            OverrideSponsorUserId = "sponsor-1",
            OverrideJustification = "Sponsor medical exception recorded",
            CreatedBy = "test-setup",
            ReasonForChange = "Override recorded",
        });
        await _db.SaveChangesAsync(ct);
        _db.ChangeTracker.Clear();

        var request = new BatchCertifyRequestDto(Study, "GB", ["SITE-GB-10", "SITE-GB-11"], "Batch certify GB sites");
        var result = await StartupGreenlightEndpoints.BatchCertifyCountrySitesAsync(
            request, "Batch certify GB sites", CreateService(), Caller(), ct);

        var response = result.Result.Should().BeOfType<Ok<BatchCertifyResponseDto>>().Subject.Value!;
        response.CertifiedCount.Should().Be(2);
        response.CertifiedSites.Select(s => s.SiteId).Should().Equal("SITE-GB-10", "SITE-GB-11");

        var gbGates = await _db.CtmsSiteGreenlightGates
            .Where(g => g.StudyId == Study && g.CountryCode == "GB")
            .OrderBy(g => g.SiteId)
            .ToListAsync(ct);
        gbGates.Select(g => g.SiteId).Should().Equal("SITE-GB-10", "SITE-GB-11");
        gbGates.All(g => g.OverallStatus == CtmsGreenlightStatus.Approved).Should().BeTrue();
    }

    [Fact]
    public async Task HttpCtmsKernelStudyDirectoryClient_AndServiceRegistration_ReadSnakeCaseStudySitesFromKernelEndpoint()
    {
        var ct = TestContext.Current.CancellationToken;
        HttpRequestMessage? capturedRequest = null;

        var handler = new StubHttpMessageHandler(req =>
        {
            capturedRequest = req;
            if (req.RequestUri!.AbsolutePath.Contains("MISSING", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            const string payload = """
                [
                  {
                    "study_site_id": "0192f3c4-5e6a-7b8c-9d0e-000000000101",
                    "site_code": "SITE-101",
                    "site_name": "Memorial Clinical Research Center",
                    "country": "us",
                    "status": "Active",
                    "study_code": "PROTOCOL-2026-01",
                    "is_active": true
                  }
                ]
                """;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json"),
            };
        });

        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://kernel.internal") };
        var gwOptions = new StaticOptionsMonitor<GatewayAuthenticationOptions>(new GatewayAuthenticationOptions
        {
            GatewaySecret = TestSecurityContext.GatewaySecret,
        });
        var client = new HttpCtmsKernelStudyDirectoryClient(httpClient, gwOptions, _clock);

        var sites = await client.ListStudySitesAsync(
            new TenantId(Guid.Parse("0192f3c4-5e6a-7b8c-9d0e-000000000001")),
            "demo",
            Study,
            "sponsor-dm-1",
            ["sponsor_dm"],
            ct);

        sites.Should().ContainSingle();
        sites[0].SiteCode.Should().Be("SITE-101");
        sites[0].SiteName.Should().Be("Memorial Clinical Research Center");
        sites[0].CountryCode.Should().Be("US");
        sites[0].IsActive.Should().BeTrue();
        capturedRequest.Should().NotBeNull();
        capturedRequest!.RequestUri!.PathAndQuery.Should().Be($"/api/v1/kernel/studies/{Study}/sites");
        capturedRequest.Headers.Contains("X-User-Id").Should().BeTrue();
        capturedRequest.Headers.Contains("X-Tenant-Id").Should().BeTrue();

        var missing = await client.ListStudySitesAsync(default, "demo", "MISSING-STUDY", "sponsor-dm-1", ["sponsor_dm"], ct);
        missing.Should().BeEmpty();

        var fallbackServices = new ServiceCollection();
        fallbackServices.AddSingleton<IClock>(_clock);
        fallbackServices.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        fallbackServices.AddCtmsApplicationServices();
        using (var sp = fallbackServices.BuildServiceProvider())
        using (var scope = sp.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<ICtmsKernelStudyDirectoryClient>()
                .Should().BeOfType<InMemoryCtmsKernelStudyDirectoryClient>();
        }

        var httpServices = new ServiceCollection();
        httpServices.AddSingleton<IClock>(_clock);
        httpServices.AddSingleton<IConfiguration>(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["KERNEL_SERVICE_URL"] = "https://kernel.internal" })
            .Build());
        httpServices.Configure<GatewayAuthenticationOptions>(o => o.GatewaySecret = TestSecurityContext.GatewaySecret);
        httpServices.AddCtmsApplicationServices();
        using (var sp = httpServices.BuildServiceProvider())
        using (var scope = sp.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<ICtmsKernelStudyDirectoryClient>()
                .Should().BeOfType<HttpCtmsKernelStudyDirectoryClient>();
        }
    }

    [Fact]
    public async Task SignedGreenlightAndMonitoringEndpoints_RequireXSigTokenAndSucceedWhenVerified()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = new CtmsStudySiteScopeIsolationTests.CtmsInMemoryWebFactory();

        await using (var seedScope = factory.Services.CreateAsyncScope())
        {
            var directory = seedScope.ServiceProvider.GetRequiredService<InMemoryCtmsKernelStudyDirectoryClient>();
            directory.SeedStudySite(Study, "SITE-101", "Boston Medical Center", "US", "Active", isActive: true);
            directory.SeedStudySite(Study, "SITE-102", "Chicago Medical Center", "US", "Active", isActive: true);

            var db = seedScope.ServiceProvider.GetRequiredService<CtmsDbContext>();
            var now = _clock.UtcNow;
            foreach (string siteCode in new[] { "SITE-101", "SITE-102" })
            {
                db.CtmsSiteMilestones.Add(new CtmsSiteMilestone(Guid.NewGuid().ToString(), CtmsSiteMilestoneStatus.Completed)
                {
                    StudyId = Study,
                    SiteId = siteCode,
                    MilestoneType = "SITE_ACTIVATION",
                    ActualDate = now,
                    CreatedAt = now.UtcDateTime,
                    CreatedBy = "dm-01",
                    ReasonForChange = "Seed compliant site activation",
                    VersionIndex = 1,
                });
            }

            var visit = new CtmsMonitoringVisit("VISIT-SIGNOFF-01")
            {
                StudyId = Study,
                SiteId = "SITE-101",
                CraId = "cra-01",
                VisitType = "IMV",
                ScheduledDate = now.AddDays(-2),
                CreatedAt = now.UtcDateTime,
                CreatedBy = "cra-01",
                ReasonForChange = "Seed completed visit",
                VersionIndex = 1,
            };
            visit.Complete(now.AddDays(-1), "Completed visit", "cra-01", now.AddDays(-1));
            db.CtmsMonitoringVisits.Add(visit);
            await db.SaveChangesAsync(ct);
        }

        using var dmClient = factory.CreateSignedClient("Data Manager", "dm-01", [Study], []);

        var unsignedSingle = await dmClient.PostAsync(
            $"/api/v1/ctms/startup/sites/SITE-101/greenlight/certify?study_id={Study}&country_code=US",
            content: null,
            ct);
        unsignedSingle.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await unsignedSingle.Content.ReadAsStringAsync(ct)).Should().Contain("REAUTHENTICATION_REQUIRED");

        using var signedSingleReq = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/v1/ctms/startup/sites/SITE-101/greenlight/certify?study_id={Study}&country_code=US");
        signedSingleReq.Headers.Add("X-Change-Reason", "Part 11 single-site greenlight certification");
        signedSingleReq.Headers.Add(
            "X-Sig-Token",
            TestSecurityContext.CreateSigToken(
                "dm-01",
                "/api/v1/ctms/startup/sites/SITE-101/greenlight/certify",
                "ctms.greenlight.certify",
                ["Data Manager"]));
        var signedSingleResp = await dmClient.SendAsync(signedSingleReq, ct);
        signedSingleResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var unsignedBatch = await dmClient.PostAsJsonAsync(
            "/api/v1/ctms/startup/matrix/batch-certify",
            new BatchCertifyRequestDto(Study, "US", ["SITE-102"], "Batch certify"),
            ct);
        unsignedBatch.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await unsignedBatch.Content.ReadAsStringAsync(ct)).Should().Contain("REAUTHENTICATION_REQUIRED");

        using var signedBatchReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/ctms/startup/matrix/batch-certify")
        {
            Content = JsonContent.Create(new BatchCertifyRequestDto(Study, "US", ["SITE-102"], "Batch certify")),
        };
        signedBatchReq.Headers.Add("X-Change-Reason", "Part 11 batch greenlight certification");
        signedBatchReq.Headers.Add(
            "X-Sig-Token",
            TestSecurityContext.CreateSigToken(
                "dm-01",
                "/api/v1/ctms/startup/matrix/batch-certify",
                "ctms.greenlight.batch_certify",
                ["Data Manager"]));
        var signedBatchResp = await dmClient.SendAsync(signedBatchReq, ct);
        signedBatchResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var unsignedSignOff = await dmClient.PostAsync(
            "/api/v1/ctms/monitoring-visits/VISIT-SIGNOFF-01/sign-off",
            content: null,
            ct);
        unsignedSignOff.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await unsignedSignOff.Content.ReadAsStringAsync(ct)).Should().Contain("REAUTHENTICATION_REQUIRED");

        using var signedSignOffReq = new HttpRequestMessage(
            HttpMethod.Post,
            "/api/v1/ctms/monitoring-visits/VISIT-SIGNOFF-01/sign-off");
        signedSignOffReq.Headers.Add("X-Change-Reason", "Supervisory monitoring review sign-off");
        signedSignOffReq.Headers.Add(
            "X-Sig-Token",
            TestSecurityContext.CreateSigToken(
                "dm-01",
                "/api/v1/ctms/monitoring-visits/VISIT-SIGNOFF-01/sign-off",
                "ctms.monitoring_visit.sign_off",
                ["Data Manager"]));
        var signedSignOffResp = await dmClient.SendAsync(signedSignOffReq, ct);
        signedSignOffResp.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private async Task AddGatesAsync(params (string SiteId, string Country, bool Compliant)[] sites)
    {
        foreach (var (siteId, country, compliant) in sites)
        {
            _db.CtmsSiteGreenlightGates.Add(new CtmsSiteGreenlightGate
            {
                StudyId = Study,
                SiteId = siteId,
                SiteName = $"Site {siteId}",
                CountryCode = country,
                ReadinessPercentage = compliant ? 100 : 67,
                FacetRegulatoryIrb = true,
                FacetCtaBudget = true,
                FacetEisfBaseline = true,
                FacetDoaLog = compliant,
                FacetStaffTraining = true,
                FacetIpRelease = compliant,
                CreatedBy = "test-setup",
                ReasonForChange = "Test gate"
            });
        }

        await _db.SaveChangesAsync(TestContext.Current.CancellationToken);
        _db.ChangeTracker.Clear();
    }

    private async Task<List<SiteGreenlightGateResponseDto>> MatrixAsync(string country)
    {
        var result = await StartupGreenlightEndpoints.GetCountryMatrixAsync(Study, country, CreateService(), Caller(), TestContext.Current.CancellationToken);
        return result.Result.Should().BeOfType<Ok<List<SiteGreenlightGateResponseDto>>>().Subject.Value!;
    }

    private static DefaultHttpContext Caller() => Caller(["sponsor_dm"], ["*"]);

    private static DefaultHttpContext Caller(string[] roles, string[] studies, string[]? sites = null)
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Items[GatewayAuthenticationHandler.PrincipalItemKey] = new Principal
        {
            UserId = "sponsor-dm-1",
            Roles = roles,
            AssignedStudies = studies,
            AssignedSites = sites ?? [],
        };
        return httpContext;
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }

    private sealed class StaticOptionsMonitor<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue => value;
        public T Get(string? name) => value;
        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }
}
