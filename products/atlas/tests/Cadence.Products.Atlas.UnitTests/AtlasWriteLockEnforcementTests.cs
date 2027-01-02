using System.Net;
using System.Net.Http.Json;

using Cadence.Core.Domain;
using Cadence.Core.Domain.Audit;
using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Database.Tenancy;
using Cadence.Products.Atlas.Contracts;
using Cadence.Products.Atlas.Documents;
using Cadence.Products.Atlas.Endpoints;
using Cadence.Products.Atlas.Monitoring;
using Cadence.Products.Atlas.Persistence;
using Cadence.Products.Atlas.Startup;
using Cadence.Security.Authentication;
using Cadence.Testing.Security;
using Cadence.TestSupport.Database;
using Cadence.TestSupport.Hosting;

using FluentAssertions;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.Products.Atlas.UnitTests;

/// <summary>
/// Verifies CAD-3281 post-lock write refusal (<c>423 Locked</c> / <see cref="GxPClinicalScopeLockedException"/>)
/// with zero persisted mutations across Atlas monitoring, document filing, and site startup write paths,
/// plus HTTP 423 mapping in <see cref="SiteComplianceEndpoints.MapError"/> and HTTP pipeline translation.
/// </summary>
public sealed class AtlasWriteLockEnforcementTests
{
    private static readonly DateTimeOffset FixedNow = new(2027, 1, 2, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task MonitoringScheduleAndFileReport_WhenScopeIsLocked_ThrowScopeLockedAndPersistZeroMutations()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        (AtlasDbContext db, FakeGxPClock clock, IGxPMerkleAuditService<AtlasDbContext> audit, ServiceProvider sp) = CreateHarness();
        await using (db)
        using (sp)
        {
            var toggleLock = new AtlasTestHostHelper.ToggleableClinicalWriteLock { IsWritable = false };
            var monitoring = new AtlasMonitoringService(db, clock, audit, toggleLock);
            ClinicalTenantId tenantId = ClinicalTenantId.New();
            ClinicalStudyId studyId = ClinicalStudyId.New();
            ClinicalSiteId siteId = ClinicalSiteId.New();
            GxPCallerContext caller = StaffCaller(tenantId);

            Func<Task> scheduleAct = () => monitoring.ScheduleVisitAsync(
                caller,
                new MonitoringVisitRequest(tenantId, studyId, siteId, "IMV", "cra-01", FixedNow.AddDays(3), ["Check ICF"], "Schedule IMV"),
                ct);

            await scheduleAct.Should().ThrowAsync<GxPClinicalScopeLockedException>();
            (await db.MonitoringVisitRecords.CountAsync(ct)).Should().Be(0);
            (await audit.GetChainAsync(tenantId, cancellationToken: ct)).Should().BeEmpty();

            // Unlock to schedule visit, then lock before filing report.
            toggleLock.IsWritable = true;
            MonitoringVisitSummary visit = await monitoring.ScheduleVisitAsync(
                caller,
                new MonitoringVisitRequest(tenantId, studyId, siteId, "IMV", "cra-01", FixedNow.AddDays(3), ["Check ICF"], "Schedule IMV"),
                ct);
            int auditCountBeforeReport = (await audit.GetChainAsync(tenantId, cancellationToken: ct)).Count;

            toggleLock.IsWritable = false;
            Func<Task> reportAct = () => monitoring.FileVisitReportAsync(
                caller,
                tenantId,
                visit.VisitId,
                ["No deviations"],
                "File visit report",
                ct);

            await reportAct.Should().ThrowAsync<GxPClinicalScopeLockedException>();
            (await db.MonitoringVisitRecords.SingleAsync(v => v.Id == visit.VisitId, ct)).CompletedAtUtc.Should().BeNull();
            (await audit.GetChainAsync(tenantId, cancellationToken: ct)).Count.Should().Be(auditCountBeforeReport);
        }
    }

    [Fact]
    public async Task DocumentFile_WhenScopeIsLocked_ThrowsScopeLockedBeforeBlobWriteAndPersistsZeroMutations()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        (AtlasDbContext db, FakeGxPClock clock, IGxPMerkleAuditService<AtlasDbContext> audit, ServiceProvider sp) = CreateHarness();
        await using (db)
        using (sp)
        {
            var storage = new RecordingDocumentStoragePort();
            var locked = new AtlasTestHostHelper.ToggleableClinicalWriteLock { IsWritable = false };
            var documents = new AtlasDocumentService(db, storage, clock, audit, locked);

            ClinicalTenantId tenantId = ClinicalTenantId.New();
            ClinicalStudyId studyId = ClinicalStudyId.New();
            ClinicalSiteId siteId = ClinicalSiteId.New();
            GxPCallerContext caller = StaffCaller(tenantId);

            Func<Task> fileAct = () => documents.FileDocumentAsync(
                caller,
                new EssentialDocumentFilingRequest(
                    tenantId,
                    studyId,
                    siteId,
                    TmfZoneCode: "05.02.02",
                    Title: "FDA Form 1572",
                    FileName: "1572.pdf",
                    ContentType: "application/pdf",
                    ContentBytes: [0x25, 0x50, 0x44, 0x46],
                    ReasonForChange: "File essential document"),
                ct);

            await fileAct.Should().ThrowAsync<GxPClinicalScopeLockedException>();
            storage.StoreCalls.Should().Be(0);
            (await db.EssentialDocumentRecords.CountAsync(ct)).Should().Be(0);
            (await audit.GetChainAsync(tenantId, cancellationToken: ct)).Should().BeEmpty();
        }
    }

    [Fact]
    public async Task DocumentFile_WhenLockedBetweenPreCheckAndTransaction_ThrowsScopeLockedAndPersistsZeroRows()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        (AtlasDbContext db, FakeGxPClock clock, IGxPMerkleAuditService<AtlasDbContext> audit, ServiceProvider sp) = CreateHarness();
        await using (db)
        using (sp)
        {
            var storage = new RecordingDocumentStoragePort();
            var raceLock = new LockAfterFirstCallWriteLock();
            var documents = new AtlasDocumentService(db, storage, clock, audit, raceLock);

            ClinicalTenantId tenantId = ClinicalTenantId.New();
            ClinicalStudyId studyId = ClinicalStudyId.New();
            ClinicalSiteId siteId = ClinicalSiteId.New();
            GxPCallerContext caller = StaffCaller(tenantId);

            Func<Task> fileAct = () => documents.FileDocumentAsync(
                caller,
                new EssentialDocumentFilingRequest(
                    tenantId,
                    studyId,
                    siteId,
                    TmfZoneCode: "05.02.02",
                    Title: "FDA Form 1572",
                    FileName: "1572.pdf",
                    ContentType: "application/pdf",
                    ContentBytes: [0x25, 0x50, 0x44, 0x46],
                    ReasonForChange: "Verify transactional lock check"),
                ct);

            await fileAct.Should().ThrowAsync<GxPClinicalScopeLockedException>();
            raceLock.Calls.Should().Be(2);
            (await db.EssentialDocumentRecords.CountAsync(ct)).Should().Be(0);
            (await audit.GetChainAsync(tenantId, cancellationToken: ct)).Should().BeEmpty();
        }
    }

    [Fact]
    public async Task SiteStartupEvaluateAndCertifyGreenlight_WhenScopeIsLocked_ThrowScopeLockedAndPersistZeroMutations()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        (AtlasDbContext db, FakeGxPClock clock, IGxPMerkleAuditService<AtlasDbContext> audit, ServiceProvider sp) = CreateHarness();
        await using (db)
        using (sp)
        {
            IConfiguration config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["GATEWAY_SECRET"] = TestSecurityContext.GatewaySecret })
                .Build();
            var toggleLock = new AtlasTestHostHelper.ToggleableClinicalWriteLock { IsWritable = false };
            var startup = new AtlasSiteStartupService(db, clock, audit, config, toggleLock);

            ClinicalTenantId tenantId = ClinicalTenantId.New();
            ClinicalStudyId studyId = ClinicalStudyId.New();
            ClinicalSiteId siteId = ClinicalSiteId.New();
            GxPCallerContext caller = StaffCaller(tenantId);

            var request = new SiteGreenlightRequest(
                tenantId,
                studyId,
                siteId,
                "US",
                RegulatoryApproved: true,
                ContractExecuted: true,
                EssentialDocumentsFiled: true,
                StaffDelegated: true,
                TrainingComplete: true,
                SupplyReady: true,
                ReasonForChange: "Evaluate greenlight readiness",
                StudyCode: "STUDY-LOCK-01",
                SiteCode: "SITE-LOCK-01");

            Func<Task> evalAct = () => startup.EvaluateGreenlightAsync(caller, request, ct);
            await evalAct.Should().ThrowAsync<GxPClinicalScopeLockedException>();
            (await db.SiteGreenlightRecords.CountAsync(ct)).Should().Be(0);
            (await audit.GetChainAsync(tenantId, cancellationToken: ct)).Should().BeEmpty();

            Func<Task> certifyAct = () => startup.CertifyGreenlightAsync(
                caller, request with { ExpectedReadinessRevision = "rev-001" }, verifiedSignerDisplayName: "CTM Lock Test", signatureReceiptId: "sig-001", ct);
            await certifyAct.Should().ThrowAsync<GxPClinicalScopeLockedException>();
            (await db.SiteGreenlightRecords.CountAsync(ct)).Should().Be(0);
            (await audit.GetChainAsync(tenantId, cancellationToken: ct)).Should().BeEmpty();
        }
    }

    [Theory]
    [InlineData("KERNEL_LOCK_ACTIVE")]
    [InlineData("KERNEL_SCOPE_LOCKED")]
    public void SiteComplianceEndpointsMapError_MapsKernelLockCodesTo423Locked(string errorCode)
    {
        IResult result = SiteComplianceEndpoints.MapError(DomainError.Conflict(errorCode, "Clinical scope is locked."));
        result.Should().BeOfType<ProblemHttpResult>()
            .Which.StatusCode.Should().Be(StatusCodes.Status423Locked);
    }

    [Fact]
    public async Task AtlasHttpEndpoint_WhenScopeIsLocked_TranslatesToHttp423Locked()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var locked = new AtlasTestHostHelper.ToggleableClinicalWriteLock { IsWritable = false };
        await using SingleProductTestHost host = await AtlasTestHostHelper.StartAtlasHostAsync(
            $"atlas-http-lock-{Guid.NewGuid():N}",
            writeLock: locked,
            cancellationToken: ct);

        IGxPAuthorityStore store = host.Services.GetRequiredService<IGxPAuthorityStore>();
        var tenantId = new ClinicalTenantId(StandaloneTenantModelExtensions.ParseOrEmpty(TestSecurityContext.TenantCode));
        store.Grant(tenantId, "ctm-lock-http", "atlas.monitoring.write");

        var studyId = ClinicalStudyId.New();
        var siteId = ClinicalSiteId.New();
        using HttpClient client = host.CreateSignedClient(new GatewayIdentity(
            UserId: "ctm-lock-http",
            Roles: ["CTM"],
            SiteIds: [siteId.Value.ToString("D")],
            TenantId: TestSecurityContext.TenantCode,
            ChangeReason: "Verify HTTP 423 Locked response on locked monitoring visit schedule",
            StudyIds: [studyId.Value.ToString("D")]));

        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/v1/atlas/monitoring/visits",
            new MonitoringVisitRequest(
                tenantId,
                studyId,
                siteId,
                "IMV",
                "cra-lock-01",
                FixedNow.AddDays(5),
                ["Initial review"],
                "Verify HTTP 423 Locked response"),
            SingleProductTestHost.PlatformJsonOptions,
            ct);

        string body = await response.Content.ReadAsStringAsync(ct);
        response.StatusCode.Should().Be(HttpStatusCode.Locked, body);
    }

    private static (AtlasDbContext Db, FakeGxPClock Clock, IGxPMerkleAuditService<AtlasDbContext> Audit, ServiceProvider Services) CreateHarness()
    {
        var clock = new FakeGxPClock(FixedNow);
        var services = new ServiceCollection();
        services.AddSingleton<IGxPClock>(clock);
        services.AddCadenceCoreGxP();
        ServiceProvider sp = services.BuildServiceProvider();

        DbContextOptions<AtlasDbContext> options = new DbContextOptionsBuilder<AtlasDbContext>()
            .UseInMemoryDatabase($"atlas-lock-{Guid.NewGuid():N}")
            .UseInternalServiceProvider(TestEfServiceProviders.InMemoryIgnoringTransactions)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        return (new AtlasDbContext(options), clock, sp.GetRequiredService<IGxPMerkleAuditService<AtlasDbContext>>(), sp);
    }

    private static GxPCallerContext StaffCaller(ClinicalTenantId tenantId) =>
        new(
            "ctm-lock-test",
            tenantId,
            new HashSet<string>(["CTM"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            IsParticipant: false,
            ParticipantSubject: null,
            DisplayName: "CTM Lock Test");

    private sealed class RecordingDocumentStoragePort : IAtlasEssentialDocumentStoragePort
    {
        public int StoreCalls { get; private set; }

        public Task<(string StorageKey, string Sha256Digest)> StoreAsync(
            ClinicalTenantId tenantKey,
            Guid documentId,
            string contentType,
            byte[] contentBytes,
            CancellationToken cancellationToken)
        {
            StoreCalls++;
            return Task.FromResult(($"key/{documentId:D}", "sha256-stub"));
        }

        public Task<EssentialDocumentPayload?> RetrieveAsync(
            ClinicalTenantId tenantKey,
            string storageKey,
            CancellationToken cancellationToken) =>
            Task.FromResult<EssentialDocumentPayload?>(null);
    }

    private sealed class LockAfterFirstCallWriteLock : IGxPClinicalWriteLock
    {
        public int Calls { get; private set; }

        public Task<bool> IsWritableAsync(string studyCode, string? siteCode, string? subjectCode, CancellationToken cancellationToken) =>
            Task.FromResult(++Calls == 1);
    }
}
