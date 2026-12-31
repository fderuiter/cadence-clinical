using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Database.Tenancy;
using Cadence.Products.Atlas.Contracts;
using Cadence.Products.Atlas.Endpoints;
using Cadence.Products.Atlas.Persistence;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Security;
using Cadence.TestSupport.Hosting;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.Products.Atlas.UnitTests;

/// <summary>
/// HTTP endpoint tests proving that Cadence Atlas monitoring and site startup routes enforce:
/// record-level study/site scope (<c>404</c> on cross-study/cross-site IDOR report filing, <c>403</c> on out-of-scope schedule/list),
/// 21 CFR Part 11 product-bound single-use <c>X-Sig-Token</c> verification with Merkle audit signer recording,
/// report immutability (<c>409 Conflict</c> on already-reported visits), and <see cref="IGxPClinicalWriteLock"/>
/// (<c>423 Locked</c>) across monitoring and greenlight mutations.
/// </summary>
[Trait("Category", "Unit")]
public sealed class AtlasMonitoringHttpEndpointTests : IAsyncLifetime
{
    private const string SchedulePath = "/api/v1/atlas/monitoring/visits";
    private const string GreenlightEvalPath = "/api/v1/atlas/startup/greenlight";
    private const string GreenlightCertifyPath = "/api/v1/atlas/startup/greenlight/certify";

    private readonly AtlasTestHostHelper.ToggleableClinicalWriteLock _writeLock = new();
    private SingleProductTestHost _host = null!;
    private ClinicalTenantId _tenantId;

    public async ValueTask InitializeAsync()
    {
        _host = await AtlasTestHostHelper.StartAtlasHostAsync(
            $"atlas-monitoring-http-{Guid.NewGuid():N}",
            writeLock: _writeLock,
            useInMemorySignatureReceipts: true);

        IGxPAuthorityStore store = _host.Services.GetRequiredService<IGxPAuthorityStore>();
        _tenantId = new ClinicalTenantId(StandaloneTenantModelExtensions.ParseOrEmpty(TestSecurityContext.TenantCode));

        store.Grant(_tenantId, "cra-site-a", "atlas.monitoring.write");
        store.Grant(_tenantId, "cra-site-a", "atlas.monitoring.read");
        store.Grant(_tenantId, "cra-site-b", "atlas.monitoring.write");
        store.Grant(_tenantId, "cra-site-b", "atlas.monitoring.read");
        store.Grant(_tenantId, "dm-startup", "atlas.startup.write");
        store.Grant(_tenantId, "dm-startup", "atlas.startup.read");
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    [Fact]
    [GxPRequirement("SRS-SYS-005")]
    public async Task MonitoringEndpoints_EnforceStudyAndSiteScope_Returning404OnCrossSiteReportAnd403OnOutOfScopeScheduleOrList()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var studyA = ClinicalStudyId.New();
        var siteA = ClinicalSiteId.New();
        var studyB = ClinicalStudyId.New();
        var siteB = ClinicalSiteId.New();

        GatewayIdentity callerA = CreateIdentity("cra-site-a", studyA, siteA);
        GatewayIdentity callerB = CreateIdentity("cra-site-b", studyB, siteB);

        // 1. Caller B schedules a visit in Study B / Site B -> 201 Created.
        MonitoringVisitSummary visitB = await ScheduleVisitAsync(callerB, studyB, siteB, ct);

        // 2. Caller A attempts to schedule in Study B / Site B -> 403 Forbidden (ATLAS.SCOPE_DENIED).
        using (HttpClient clientA = _host.CreateSignedClient(callerA))
        {
            var outOfScopeReq = new MonitoringVisitRequest(
                _tenantId,
                studyB,
                siteB,
                "IMV",
                "cra-site-a",
                new DateTimeOffset(2026, 12, 20, 9, 0, 0, TimeSpan.Zero),
                null,
                "Attempt cross-study schedule");
            HttpResponseMessage scheduleResp = await clientA.PostAsJsonAsync(SchedulePath, outOfScopeReq, SingleProductTestHost.PlatformJsonOptions, ct);
            scheduleResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await scheduleResp.Content.ReadAsStringAsync(ct)).Should().Contain("ATLAS.SCOPE_DENIED");

            // 3. Caller A attempts to list Study B visits -> 403 Forbidden.
            HttpResponseMessage listStudyResp = await clientA.GetAsync($"/api/v1/atlas/monitoring/studies/{studyB.Value:D}/visits", ct);
            listStudyResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

            // 4. Caller A attempts to list Study A visits filtered to Site B -> 403 Forbidden.
            HttpResponseMessage listSiteResp = await clientA.GetAsync($"/api/v1/atlas/monitoring/studies/{studyA.Value:D}/visits?siteKey={siteB.Value:D}", ct);
            listSiteResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        // 5. Caller A attempts to file report on Visit B (even with a valid sig token) -> 404 Not Found (no IDOR leak).
        string reportAction = AtlasEndpoints.BuildMonitoringReportSignatureAction(visitB.VisitId);
        string sigTokenA = TestSecurityContext.CreateSigToken(
            userId: callerA.UserId,
            action: reportAction,
            semanticAction: "atlas.monitoring.report.file",
            roles: ["cra_monitor"]);
        using HttpClient signedClientA = _host.CreateSignedClient(callerA with { SigToken = sigTokenA });
        var reportBody = new AtlasEndpoints.FileMonitoringReportRequest(["Unauthorized finding"], "Cross-site attempt");
        HttpResponseMessage idorResp = await signedClientA.PostAsJsonAsync(
            $"/api/v1/atlas/monitoring/visits/{visitB.VisitId:D}/report",
            reportBody,
            SingleProductTestHost.PlatformJsonOptions,
            ct);
        idorResp.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await idorResp.Content.ReadAsStringAsync(ct)).Should().Contain("ATLAS.MONITORING_VISIT_NOT_FOUND");
    }

    [Fact]
    [GxPRequirement("SRS-SYS-005")]
    public async Task FileVisitReport_EnforcesPart11Signature_PreventsReplay_AndRejectsOverwriteWith409()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var studyA = ClinicalStudyId.New();
        var siteA = ClinicalSiteId.New();
        GatewayIdentity callerA = CreateIdentity("cra-site-a", studyA, siteA);

        MonitoringVisitSummary scheduled = await ScheduleVisitAsync(callerA, studyA, siteA, ct);
        string reportPath = $"/api/v1/atlas/monitoring/visits/{scheduled.VisitId:D}/report";
        var reportBody = new AtlasEndpoints.FileMonitoringReportRequest(
            ["MINOR: Consent date formatting verified"],
            "Complete interim monitoring visit report");

        // 1. Missing X-Sig-Token -> 401 REAUTHENTICATION_REQUIRED.
        using (HttpClient unsignedClient = _host.CreateSignedClient(callerA))
        {
            HttpResponseMessage resp = await unsignedClient.PostAsJsonAsync(reportPath, reportBody, SingleProductTestHost.PlatformJsonOptions, ct);
            resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await resp.Content.ReadAsStringAsync(ct)).Should().Contain(SigTokenVerifier.ReauthenticationRequired);
        }

        // 2. Action-mismatched X-Sig-Token -> 401 REAUTHENTICATION_REQUIRED.
        string wrongVisitToken = TestSecurityContext.CreateSigToken(
            userId: callerA.UserId,
            action: AtlasEndpoints.BuildMonitoringReportSignatureAction(Guid.NewGuid()),
            semanticAction: "atlas.monitoring.report.file",
            roles: ["cra_monitor"]);
        using (HttpClient mismatchClient = _host.CreateSignedClient(callerA with { SigToken = wrongVisitToken }))
        {
            HttpResponseMessage resp = await mismatchClient.PostAsJsonAsync(reportPath, reportBody, SingleProductTestHost.PlatformJsonOptions, ct);
            resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await resp.Content.ReadAsStringAsync(ct)).Should().Contain(SigTokenVerifier.ReauthenticationRequired);
        }

        // 3. Valid X-Sig-Token -> 200 OK with server-verified signer and signature receipt ID recorded.
        string validAction = AtlasEndpoints.BuildMonitoringReportSignatureAction(scheduled.VisitId);
        string validToken = TestSecurityContext.CreateSigToken(
            userId: callerA.UserId,
            action: validAction,
            semanticAction: "atlas.monitoring.report.file",
            roles: ["cra_monitor"]);

        MonitoringVisitSummary? filed;
        using (HttpClient signedClient = _host.CreateSignedClient(callerA with { SigToken = validToken }))
        {
            HttpResponseMessage resp = await signedClient.PostAsJsonAsync(reportPath, reportBody, SingleProductTestHost.PlatformJsonOptions, ct);
            resp.StatusCode.Should().Be(HttpStatusCode.OK);
            filed = await resp.Content.ReadFromJsonAsync<MonitoringVisitSummary>(SingleProductTestHost.PlatformJsonOptions, ct);
            filed.Should().NotBeNull();
            filed!.Status.Should().Be("Reported");
            filed.CompletedAtUtc.Should().NotBeNull();
            filed.ReportedBy.Should().Be(callerA.UserId);
            filed.SignatureReceiptId.Should().NotBeNullOrWhiteSpace();
            filed.Findings.Should().ContainSingle().Which.Should().Be("MINOR: Consent date formatting verified");

            // 4. Replayed X-Sig-Token -> 401 Unauthorized (token already consumed).
            HttpResponseMessage replayResp = await signedClient.PostAsJsonAsync(reportPath, reportBody, SingleProductTestHost.PlatformJsonOptions, ct);
            replayResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        // 5. Fresh valid X-Sig-Token attempting to overwrite already-Reported visit -> 409 Conflict without mutating record.
        string secondToken = TestSecurityContext.CreateSigToken(
            userId: callerA.UserId,
            action: validAction,
            semanticAction: "atlas.monitoring.report.file",
            roles: ["cra_monitor"]);
        using (HttpClient secondClient = _host.CreateSignedClient(callerA with { SigToken = secondToken }))
        {
            var overwriteBody = new AtlasEndpoints.FileMonitoringReportRequest(
                ["MAJOR: Mutated finding"],
                "Attempt to overwrite reported visit");
            HttpResponseMessage conflictResp = await secondClient.PostAsJsonAsync(reportPath, overwriteBody, SingleProductTestHost.PlatformJsonOptions, ct);
            conflictResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
            (await conflictResp.Content.ReadAsStringAsync(ct)).Should().Contain("ATLAS.MONITORING_REPORT_ALREADY_FILED");
        }

        // Verify persisted visit record and Merkle audit chain remain intact and contain signer metadata.
        using IServiceScope scope = _host.Services.CreateScope();
        AtlasDbContext db = scope.ServiceProvider.GetRequiredService<AtlasDbContext>();
        AtlasMonitoringVisitRecord? persisted = await db.MonitoringVisitRecords
            .AsNoTracking()
            .FirstOrDefaultAsync(v => v.Id == scheduled.VisitId, ct);
        persisted.Should().NotBeNull();
        persisted!.CompletedAtUtc.Should().Be(filed!.CompletedAtUtc);
        persisted.AuditBlockHash.Should().Be(filed.AuditBlockHash);
        persisted.ReportedBy.Should().Be(callerA.UserId);
        persisted.SignatureReceiptId.Should().Be(filed.SignatureReceiptId);
        persisted.FindingsJson.Should().Contain("Consent date formatting verified");
        persisted.FindingsJson.Should().NotContain("Mutated finding");

        IGxPMerkleAuditService<AtlasDbContext> audit = scope.ServiceProvider.GetRequiredService<IGxPMerkleAuditService<AtlasDbContext>>();
        GxPAuditVerificationResult chain = await audit.VerifyChainAsync(_tenantId, "AtlasMonitoringVisitRecord", ct);
        chain.IsValid.Should().BeTrue();
        chain.VerifiedCount.Should().Be(2);

        List<Cadence.Core.Domain.Audit.AuditLogEntry> auditEntries = await db.AuditLogEntries
            .AsNoTracking()
            .Where(e => e.EntityId == scheduled.VisitId.ToString("D") && e.Action == "FILE_MONITORING_REPORT")
            .ToListAsync(ct);
        auditEntries.Should().ContainSingle();
        auditEntries[0].ChangesJson.Should().Contain(callerA.UserId);
        auditEntries[0].ChangesJson.Should().Contain(filed.SignatureReceiptId!);
    }

    [Fact]
    [GxPRequirement("SRS-SYS-005")]
    public async Task FileVisitReport_RejectsStaleExpectedVersionIndexWith409_AndAcceptsMatchingVersion()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var studyA = ClinicalStudyId.New();
        var siteA = ClinicalSiteId.New();
        GatewayIdentity callerA = CreateIdentity("cra-site-a", studyA, siteA);

        MonitoringVisitSummary scheduled = await ScheduleVisitAsync(callerA, studyA, siteA, ct);
        string reportPath = $"/api/v1/atlas/monitoring/visits/{scheduled.VisitId:D}/report";

        // 1. Stale ExpectedVersionIndex (scheduled visit starts at VersionIndex = 1) -> 409 Conflict.
        string staleAction = AtlasEndpoints.BuildMonitoringReportSignatureAction(scheduled.VisitId, expectedVersionIndex: 99);
        staleAction.Should().Be($"atlas.monitoring.report.file:{scheduled.VisitId:D}:v99");
        string staleToken = TestSecurityContext.CreateSigToken(
            userId: callerA.UserId,
            action: staleAction,
            semanticAction: "atlas.monitoring.report.file",
            roles: ["cra_monitor"]);
        using (HttpClient staleClient = _host.CreateSignedClient(callerA with { SigToken = staleToken }))
        {
            var staleBody = new AtlasEndpoints.FileMonitoringReportRequest(
                ["Stale version finding"],
                "Attempt report with stale version",
                ExpectedVersionIndex: 99);
            HttpResponseMessage resp = await staleClient.PostAsJsonAsync(reportPath, staleBody, SingleProductTestHost.PlatformJsonOptions, ct);
            resp.StatusCode.Should().Be(HttpStatusCode.Conflict);
            (await resp.Content.ReadAsStringAsync(ct)).Should().Contain("ATLAS.MONITORING_VISIT_VERSION_CONFLICT");
        }

        // 2. Matching ExpectedVersionIndex (VersionIndex = 1) -> 200 OK.
        string matchingAction = AtlasEndpoints.BuildMonitoringReportSignatureAction(scheduled.VisitId, expectedVersionIndex: 1);
        matchingAction.Should().Be($"atlas.monitoring.report.file:{scheduled.VisitId:D}:v1");
        string matchingToken = TestSecurityContext.CreateSigToken(
            userId: callerA.UserId,
            action: matchingAction,
            semanticAction: "atlas.monitoring.report.file",
            roles: ["cra_monitor"]);
        using (HttpClient matchingClient = _host.CreateSignedClient(callerA with { SigToken = matchingToken }))
        {
            var matchingBody = new AtlasEndpoints.FileMonitoringReportRequest(
                ["Verified finding at version 1"],
                "File report with matching expected version",
                ExpectedVersionIndex: 1);
            HttpResponseMessage resp = await matchingClient.PostAsJsonAsync(reportPath, matchingBody, SingleProductTestHost.PlatformJsonOptions, ct);
            resp.StatusCode.Should().Be(HttpStatusCode.OK);
            MonitoringVisitSummary? filed = await resp.Content.ReadFromJsonAsync<MonitoringVisitSummary>(SingleProductTestHost.PlatformJsonOptions, ct);
            filed.Should().NotBeNull();
            filed!.Status.Should().Be("Reported");
        }
    }

    [Fact]
    [GxPRequirement("SRS-SYS-005")]
    public async Task ClinicalWriteLock_Returns423Locked_AcrossMonitoringAndSiteStartupMutations()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var studyId = ClinicalStudyId.New();
        var siteId = ClinicalSiteId.New();
        GatewayIdentity cra = CreateIdentity("cra-site-a", studyId, siteId);
        GatewayIdentity dm = CreateIdentity("dm-startup", studyId, siteId, role: "sponsor_dm");

        // Prepare an existing scheduled visit and evaluated greenlight while unlocked.
        _writeLock.IsWritable = true;
        MonitoringVisitSummary scheduled = await ScheduleVisitAsync(cra, studyId, siteId, ct);

        SiteGreenlightRequest greenlightReq = new(
            _tenantId,
            studyId,
            siteId,
            "US",
            RegulatoryApproved: true,
            ContractExecuted: true,
            EssentialDocumentsFiled: true,
            StaffDelegated: true,
            TrainingComplete: true,
            SupplyReady: true,
            ReasonForChange: "Evaluate startup readiness",
            StudyCode: "STUDY-LOCK-01",
            SiteCode: "SITE-LOCK-01");

        SiteGreenlightStatus? evaluated;
        using (HttpClient dmClient = _host.CreateSignedClient(dm))
        {
            HttpResponseMessage evalResp = await dmClient.PostAsJsonAsync(GreenlightEvalPath, greenlightReq, SingleProductTestHost.PlatformJsonOptions, ct);
            evalResp.StatusCode.Should().Be(HttpStatusCode.OK);
            evaluated = await evalResp.Content.ReadFromJsonAsync<SiteGreenlightStatus>(SingleProductTestHost.PlatformJsonOptions, ct);
            evaluated.Should().NotBeNull();
        }

        // Engage clinical write lock -> all 4 write endpoints must reject with 423 Locked (ATLAS.CLINICAL_SCOPE_LOCKED).
        _writeLock.IsWritable = false;

        // 1. ScheduleVisitAsync -> 423 Locked.
        using (HttpClient craClient = _host.CreateSignedClient(cra))
        {
            var req = new MonitoringVisitRequest(
                _tenantId,
                studyId,
                siteId,
                "COV",
                cra.UserId,
                new DateTimeOffset(2026, 12, 22, 9, 0, 0, TimeSpan.Zero),
                null,
                "Schedule while locked");
            HttpResponseMessage resp = await craClient.PostAsJsonAsync(SchedulePath, req, SingleProductTestHost.PlatformJsonOptions, ct);
            resp.StatusCode.Should().Be(HttpStatusCode.Locked);
            (await resp.Content.ReadAsStringAsync(ct)).Should().Contain("ATLAS.CLINICAL_SCOPE_LOCKED");
        }

        // 2. FileVisitReportAsync -> 423 Locked.
        string reportSig = TestSecurityContext.CreateSigToken(
            userId: cra.UserId,
            action: AtlasEndpoints.BuildMonitoringReportSignatureAction(scheduled.VisitId),
            semanticAction: "atlas.monitoring.report.file",
            roles: ["cra_monitor"]);
        using (HttpClient signedCraClient = _host.CreateSignedClient(cra with { SigToken = reportSig }))
        {
            var body = new AtlasEndpoints.FileMonitoringReportRequest(["Locked finding"], "File report while locked");
            HttpResponseMessage resp = await signedCraClient.PostAsJsonAsync(
                $"/api/v1/atlas/monitoring/visits/{scheduled.VisitId:D}/report",
                body,
                SingleProductTestHost.PlatformJsonOptions,
                ct);
            resp.StatusCode.Should().Be(HttpStatusCode.Locked);
            (await resp.Content.ReadAsStringAsync(ct)).Should().Contain("ATLAS.CLINICAL_SCOPE_LOCKED");
        }

        // 3. EvaluateGreenlightAsync -> 423 Locked.
        using (HttpClient dmClient = _host.CreateSignedClient(dm))
        {
            HttpResponseMessage resp = await dmClient.PostAsJsonAsync(GreenlightEvalPath, greenlightReq, SingleProductTestHost.PlatformJsonOptions, ct);
            resp.StatusCode.Should().Be(HttpStatusCode.Locked);
            (await resp.Content.ReadAsStringAsync(ct)).Should().Contain("ATLAS.CLINICAL_SCOPE_LOCKED");
        }

        // 4. CertifyGreenlightAsync -> 423 Locked.
        string expectedRevision = evaluated!.ReadinessRevision!;
        string certifySig = TestSecurityContext.CreateSigToken(
            userId: dm.UserId,
            action: AtlasEndpoints.BuildGreenlightCertifySignatureAction(studyId, siteId, expectedRevision),
            semanticAction: "atlas.greenlight.certify",
            roles: ["sponsor_dm"]);
        using (HttpClient signedDmClient = _host.CreateSignedClient(dm with { SigToken = certifySig }))
        {
            SiteGreenlightRequest certifyReq = greenlightReq with { ExpectedReadinessRevision = expectedRevision };
            HttpResponseMessage resp = await signedDmClient.PostAsJsonAsync(GreenlightCertifyPath, certifyReq, SingleProductTestHost.PlatformJsonOptions, ct);
            resp.StatusCode.Should().Be(HttpStatusCode.Locked);
            (await resp.Content.ReadAsStringAsync(ct)).Should().Contain("ATLAS.CLINICAL_SCOPE_LOCKED");
        }
    }

    private async Task<MonitoringVisitSummary> ScheduleVisitAsync(
        GatewayIdentity identity,
        ClinicalStudyId studyId,
        ClinicalSiteId siteId,
        CancellationToken ct)
    {
        using HttpClient client = _host.CreateSignedClient(identity);
        var req = new MonitoringVisitRequest(
            _tenantId,
            studyId,
            siteId,
            "IMV",
            identity.UserId,
            new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero),
            null,
            "Schedule interim monitoring visit");
        HttpResponseMessage resp = await client.PostAsJsonAsync(SchedulePath, req, SingleProductTestHost.PlatformJsonOptions, ct);
        resp.StatusCode.Should().Be(HttpStatusCode.Created);
        MonitoringVisitSummary? summary = await resp.Content.ReadFromJsonAsync<MonitoringVisitSummary>(SingleProductTestHost.PlatformJsonOptions, ct);
        summary.Should().NotBeNull();
        return summary!;
    }

    private static GatewayIdentity CreateIdentity(
        string userId,
        ClinicalStudyId studyId,
        ClinicalSiteId siteId,
        string role = "cra_monitor") =>
        new(
            UserId: userId,
            Roles: [role],
            SiteIds: [siteId.Value.ToString("D")],
            TenantId: TestSecurityContext.TenantCode,
            ChangeReason: "21 CFR Part 11 Atlas monitoring and startup verification",
            StudyIds: [studyId.Value.ToString("D")]);
}
