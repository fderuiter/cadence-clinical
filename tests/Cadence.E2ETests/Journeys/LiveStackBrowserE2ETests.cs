using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Execution;
using Cadence.Kernel.References;
using Cadence.Kernel.Time;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Security;
using Cadence.TestSupport.E2E;
using Cadence.ToolingCore.Services;

using FluentAssertions;

using Xunit;

namespace Cadence.E2ETests.Journeys;

/// <summary>
/// Real-stack Playwright E2E qualification against PostgreSQL 18 (under forced RLS), <c>Cadence.Kernel.Host</c>,
/// <c>Cadence.Platform.Host</c> (via <see cref="LiveStackSigningProxy"/>), and physically isolated DB-free
/// <c>Cadence.Beacon.Portal</c> without MSW or <c>page.route</c> stubs.
/// </summary>
[Trait("Category", "E2E")]
public sealed class LiveStackBrowserE2ETests(MultiHostLiveStackFixture fixture) : IClassFixture<MultiHostLiveStackFixture>
{
    private const string PreinstalledChromium = "/usr/bin/google-chrome";
    private const string ParticipantStepUpPassword = "Participant!StepUp#2026"; // pragma: allowlist secret

    /// <summary>
    /// Seeds a real tenant, study, protocol version, site, and Beacon participant in PostgreSQL 18,
    /// starts <see cref="LiveStackSigningProxy"/> (routing staff traffic to <c>Kernel.Host</c> + <c>Platform.Host</c>)
    /// alongside physically isolated <c>Cadence.Beacon.Portal</c>, runs all 10 Playwright workflow specs against
    /// non-demo <c>apps/web</c> and <c>apps/subject-portal</c> builds (<c>DEMO_MODE=false</c>), and verifies real
    /// PostgreSQL 18 persistence, perimeter isolation, and durable GxP audit records.
    /// @req:PRD-SYS-050
    /// </summary>
    [Fact(DisplayName = "LiveStackBrowserE2E_DrivesNonDemoWebThroughSigningProxyIntoPostgresWithoutMsw")]
    [GxPRequirement("PRD-SYS-050")]
    public async Task LiveStackBrowserE2EDrivesNonDemoWebThroughSigningProxyIntoPostgresWithoutMsw()
    {
        fixture.SkipUnlessPostgres();
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable("CADENCE_TEST_BROWSER") == "1",
            "Set CADENCE_TEST_BROWSER=1 to run the live browser E2E suite.");

        CancellationToken ct = TestContext.Current.CancellationToken;
        JourneyStudy study = await JourneyStudy.ArrangeAsync(fixture, ct);

        string studyRef = NodeRef.For(study.Study).ToString();
        string siteRef = NodeRef.For(study.StudySite).ToString();
        string studyCode = $"STUDY-{study.TenantCode["T-J-".Length..]}";

        MultiHostLiveStackFixture.SeededParticipantContext participant = await fixture.SeedParticipantAsync(
            study.Tenant,
            study.Study,
            "Live E2E Participant",
            ParticipantStepUpPassword,
            ct);

        string[] livePersonas =
        [
            JourneyStudy.DataManager,
            JourneyStudy.Coordinator,
            JourneyStudy.Monitor,
            JourneyStudy.Investigator,
            "pi.live@journeys.test",
            "auditor.live@journeys.test",
            "designer.lead",
            "crc.site101",
            "cra.monitor",
            "dm.lead",
            "safety.officer",
            "auditor.lead",
        ];
        foreach (string personaSubject in livePersonas)
        {
            await fixture.EnrollStaffPersonaAsync(study.Tenant, study.Study, study.StudySite, personaSubject, ct);
        }

        // Grant execution query capabilities for live CRA/CRC query lifecycle (raise -> answer -> close)
        DateTimeOffset grantFrom = SystemClock.Instance.UtcNow.AddHours(-2);
        await fixture.ArrangeAsync(
            new IssueGrant(study.Tenant, GrantId.New(), Actor.Person(JourneyStudy.Monitor), "execution.query.raise", null, AuthorityScope.StudySite(study.StudySite), grantFrom, null, false, JourneyStudy.Key(), "Grant CRA query raise for live E2E"),
            ct);
        await fixture.ArrangeAsync(
            new IssueGrant(study.Tenant, GrantId.New(), Actor.Person(JourneyStudy.Monitor), "execution.query.manage", null, AuthorityScope.StudySite(study.StudySite), grantFrom, null, false, JourneyStudy.Key(), "Grant CRA query close for live E2E"),
            ct);
        await fixture.ArrangeAsync(
            new IssueGrant(study.Tenant, GrantId.New(), Actor.Person(JourneyStudy.Coordinator), "execution.query.answer", null, AuthorityScope.StudySite(study.StudySite), grantFrom, null, false, JourneyStudy.Key(), "Grant CRC query answer for live E2E"),
            ct);

        // Seed an enrolled kernel participant so live Playwright can execute eCRF form capture & CRA query lifecycle
        ParticipantId kernelParticipant = await fixture.ArrangeAsync(
            new RegisterParticipant(study.Tenant, ParticipantId.New(), JourneyStudy.Key(), "Seed live E2E participant"),
            ct);
        SubjectCode.TryFrom($"E2E-{Guid.NewGuid():N}"[..12].ToUpperInvariant(), out SubjectCode subjectCode).Should().BeTrue();
        EnrollmentState screened = await fixture.ArrangeAsync(
            new ScreenParticipant(study.Tenant, EnrollmentId.New(), kernelParticipant, study.StudySite, subjectCode, SystemClock.Instance.UtcNow.AddMinutes(-30), JourneyStudy.Key(), "Screen live E2E participant"),
            ct);
        EnrollmentState enrolled = await fixture.ArrangeAsync(
            new ChangeEnrollmentStatus(study.Tenant, screened.EnrollmentId, EnrollmentStatus.Enrolled, SystemClock.Instance.UtcNow.AddMinutes(-20), JourneyStudy.Key(), "Enroll live E2E participant"),
            ct);

        // Verify physical isolation: ParticipantPortalPerimeterMiddleware on Cadence.Beacon.Portal must reject
        // staff routes (/api/v1/beacon/*) with 403 Forbidden even when carrying a valid participant bearer token.
        using (HttpClient portalCheckClient = fixture.CreateBeaconPortalClient())
        {
            portalCheckClient.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", participant.BearerToken);
            using HttpResponseMessage staffBlocked = await portalCheckClient.GetAsync("/api/v1/beacon/subjects", ct);
            staffBlocked.StatusCode.Should().Be(
                HttpStatusCode.Forbidden,
                "ParticipantPortalPerimeterMiddleware must reject staff /api/v1/beacon/* routes with 403 Forbidden");
        }

        var personas = new Dictionary<string, GatewayIdentity>(StringComparer.OrdinalIgnoreCase)
        {
            ["dm"] = new GatewayIdentity(
                JourneyStudy.DataManager,
                ["Sponsor Admin", "Data Manager", "CRC", "Site Investigator"],
                [siteRef],
                TenantId: study.TenantCode,
                StudyIds: TestSecurityContext.AllStudies,
                ProductFamilies: TestSecurityContext.AllProductFamilies),
            ["auditor"] = new GatewayIdentity(
                "auditor@live-e2e.test",
                ["Auditor", "QA Auditor"],
                [siteRef],
                TenantId: study.TenantCode,
                StudyIds: TestSecurityContext.AllStudies,
                ProductFamilies: TestSecurityContext.AllProductFamilies),
            ["crc"] = new GatewayIdentity(
                JourneyStudy.Coordinator,
                ["CRC", "Site Coordinator"],
                [siteRef],
                TenantId: study.TenantCode,
                StudyIds: TestSecurityContext.AllStudies,
                ProductFamilies: TestSecurityContext.AllProductFamilies),
            ["cra"] = new GatewayIdentity(
                JourneyStudy.Monitor,
                ["CRA", "Clinical Research Associate"],
                [siteRef],
                TenantId: study.TenantCode,
                StudyIds: TestSecurityContext.AllStudies,
                ProductFamilies: TestSecurityContext.AllProductFamilies),
        };

        // Snapshot pre-Playwright audit baselines so post-Playwright assertions prove NEW browser-triggered writes
        IReadOnlyList<KernelHostJourneyFixture.AuditRow> prePlaywrightKernelAudit = await fixture.KernelAuditAsync(study.Tenant, ct);
        IReadOnlyList<MultiHostLiveStackFixture.BeaconAuditRow> prePlaywrightBeaconAudit = await fixture.BeaconAuditAsync(study.Tenant, ct);
        HashSet<Guid> prePlaywrightBeaconAuditIds = prePlaywrightBeaconAudit.Select(static r => r.Id).ToHashSet();
        IReadOnlyList<MultiHostLiveStackFixture.BeaconAuditRow> prePlaywrightAtlasAudit = await fixture.AtlasAuditAsync(study.Tenant, ct);
        HashSet<Guid> prePlaywrightAtlasAuditIds = prePlaywrightAtlasAudit.Select(static r => r.Id).ToHashSet();

        await using LiveStackSigningProxy proxy = await fixture.StartSigningProxyAsync(
            personas["dm"],
            personas: personas,
            ct: ct);

        var (exitCode, output) = await RunLivePlaywrightAsync(
            proxy.BaseUri.ToString().TrimEnd('/'),
            fixture.BeaconPortalBaseUri.ToString().TrimEnd('/'),
            studyCode,
            studyRef,
            siteRef,
            study.StudySite.Value.ToString("D"),
            enrolled.EnrollmentId.Value.ToString("D"),
            participant,
            ct);
        exitCode.Should().Be(0, $"Live Playwright E2E failed:\n{output}");
        output.Should().Contain("passed", "live Playwright specs must execute and pass against PostgreSQL 18");
        output.Should().NotContain("skipped", "live Playwright specs must not silently skip");
        output.Should().NotContain("0 passed", "live Playwright specs must execute at least one live spec");

        // Verify strictly NEW durable GxP audit rows written DURING Playwright by both staff Workspace (Kernel.Host)
        // and participant portal actions (Beacon.Portal -> Platform.Host).
        IReadOnlyList<KernelHostJourneyFixture.AuditRow> postPlaywrightKernelAudit = await fixture.KernelAuditAsync(study.Tenant, ct);
        IReadOnlyList<KernelHostJourneyFixture.AuditRow> newKernelAuditRows = postPlaywrightKernelAudit.Skip(prePlaywrightKernelAudit.Count).ToArray();
        newKernelAuditRows.Should().NotBeEmpty("Playwright staff mutations must append new GxP audit rows in kernel.audit_entries");
        newKernelAuditRows.Should().Contain(
            r => r.ActorId == JourneyStudy.Coordinator && r.ReasonForChange.Contains("Week 12 visit performed", StringComparison.Ordinal),
            "Playwright CRC eCRF form open must be audited under the CRC actor in kernel.audit_entries");
        newKernelAuditRows.Should().Contain(
            r => r.ActorId == JourneyStudy.Monitor && r.ReasonForChange.Contains("CRA raised systolic discrepancy query", StringComparison.Ordinal),
            "Playwright CRA query raise must be audited under the CRA actor in kernel.audit_entries");
        newKernelAuditRows.Should().Contain(
            r => r.ActorId == JourneyStudy.Coordinator && r.ReasonForChange.Contains("CRC answered discrepancy query from source", StringComparison.Ordinal),
            "Playwright CRC query answer must be audited under the CRC actor in kernel.audit_entries");
        newKernelAuditRows.Should().Contain(
            r => r.ActorId == JourneyStudy.Monitor && r.ReasonForChange.Contains("CRA verified response and closed query", StringComparison.Ordinal),
            "Playwright CRA query close must be audited under the CRA actor in kernel.audit_entries");

        string participantActorId = participant.ParticipantKey.ToString();
        IReadOnlyList<MultiHostLiveStackFixture.BeaconAuditRow> postPlaywrightBeaconAudit = await fixture.BeaconAuditAsync(study.Tenant, ct);
        IReadOnlyList<MultiHostLiveStackFixture.BeaconAuditRow> newBeaconAuditRows = postPlaywrightBeaconAudit
            .Where(r => !prePlaywrightBeaconAuditIds.Contains(r.Id))
            .ToArray();
        newBeaconAuditRows.Should().Contain(
            r => r.UserId == participantActorId && r.Action == "CAPTURE_CONSENT" && r.EntityName == "BeaconConsentRecord",
            "Playwright participant consent capture must append a new CAPTURE_CONSENT row in beacon.audit_log_entries");
        newBeaconAuditRows.Should().Contain(
            r => r.UserId == participantActorId && r.Action == "EPRO_SUBMISSION_ACCEPTED" && r.EntityName == "BeaconEproSubmission",
            "Playwright participant ePRO submission must append a new EPRO_SUBMISSION_ACCEPTED row in beacon.audit_log_entries");
        newBeaconAuditRows.Should().Contain(
            r => r.UserId == participantActorId && r.Action == "EPRO_SUBMISSION_QUARANTINED" && r.EntityName == "BeaconEproQuarantinedSubmission",
            "Playwright invalid participant ePRO submission must append a new EPRO_SUBMISSION_QUARANTINED row in beacon.audit_log_entries");
        newBeaconAuditRows.Should().Contain(
            r => r.UserId == participantActorId && r.Action == "OFFLINE_SUBMISSION_CONFIRMED" && r.EntityName == "BeaconOfflineSubmissionReceipt",
            "Playwright participant offline envelope replay must append a new OFFLINE_SUBMISSION_CONFIRMED row in beacon.audit_log_entries");

        IReadOnlyList<MultiHostLiveStackFixture.BeaconAuditRow> postPlaywrightAtlasAudit = await fixture.AtlasAuditAsync(study.Tenant, ct);
        IReadOnlyList<MultiHostLiveStackFixture.BeaconAuditRow> newAtlasAuditRows = postPlaywrightAtlasAudit
            .Where(r => !prePlaywrightAtlasAuditIds.Contains(r.Id))
            .ToArray();
        newAtlasAuditRows.Should().Contain(
            r => r.Action == "FILE_ESSENTIAL_DOCUMENT" && r.EntityName == "AtlasEssentialDocumentRecord" && r.ReasonForChange.Contains("eTMF", StringComparison.OrdinalIgnoreCase),
            "Playwright eTMF document upload and signed filing must append new FILE_ESSENTIAL_DOCUMENT rows in atlas.audit_log_entries");
    }

    private static async Task<(int ExitCode, string Output)> RunLivePlaywrightAsync(
        string proxyBaseUrl,
        string beaconPortalBaseUrl,
        string studyCode,
        string studyRef,
        string siteRef,
        string siteKeyGuid,
        string enrollmentIdGuid,
        MultiHostLiveStackFixture.SeededParticipantContext participant,
        CancellationToken ct)
    {
        string repoRoot = FindRepoRoot();
        string webDir = Path.Combine(repoRoot, "apps", "web");
        string pnpmExecutable = PosixProcessLauncher.ResolveExecutablePath("pnpm", webDir) ?? "pnpm";

        var psi = new ProcessStartInfo(pnpmExecutable)
        {
            WorkingDirectory = webDir,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        psi.ArgumentList.Add("run");
        psi.ArgumentList.Add("test:e2e:workflows");

        psi.Environment["DEMO_MODE"] = "false";
        psi.Environment["E2E_PROXY_AUTH"] = "true";
        psi.Environment["CADENCE_GATEWAY_URL"] = proxyBaseUrl;
        psi.Environment["API_PROXY_TARGET"] = proxyBaseUrl;
        psi.Environment["CADENCE_BEACON_PORTAL_URL"] = beaconPortalBaseUrl;
        psi.Environment["LIVE_E2E_STUDY_CODE"] = studyCode;
        psi.Environment["LIVE_E2E_STUDY_REF"] = studyRef;
        psi.Environment["LIVE_E2E_SITE_REF"] = siteRef;
        psi.Environment["LIVE_E2E_ENROLLMENT_ID"] = enrollmentIdGuid;
        psi.Environment["LIVE_E2E_TENANT_KEY"] = participant.TenantKey.Value.ToString("D");
        psi.Environment["LIVE_E2E_STUDY_KEY"] = participant.StudyKey.Value.ToString("D");
        psi.Environment["LIVE_E2E_SITE_KEY"] = siteKeyGuid;
        psi.Environment["LIVE_E2E_PARTICIPANT_ID"] = participant.ParticipantKey.ToString();
        psi.Environment["LIVE_E2E_PARTICIPANT_TOKEN"] = participant.BearerToken;
        psi.Environment["LIVE_E2E_PARTICIPANT_PASSWORD"] = participant.StepUpPassword;
        psi.Environment["LIVE_E2E_TEMPLATE_DIGEST"] = MultiHostLiveStackFixture.SeededTemplateDigest;
        psi.Environment["CADENCE_TEST_BROWSER"] = "1";
        psi.Environment["NO_PROXY"] = "localhost,127.0.0.1";

        string? chromeOverride = Environment.GetEnvironmentVariable("PLAYWRIGHT_CHROME_EXECUTABLE");
        if (string.IsNullOrWhiteSpace(chromeOverride) && File.Exists(PreinstalledChromium))
        {
            psi.Environment["PLAYWRIGHT_CHROME_EXECUTABLE"] = PreinstalledChromium;
        }

        string? screenshotPath = Environment.GetEnvironmentVariable("LIVE_E2E_SCREENSHOT_PATH");
        if (!string.IsNullOrWhiteSpace(screenshotPath))
        {
            psi.Environment["LIVE_E2E_SCREENSHOT_PATH"] = screenshotPath;
        }

        using Process process = PosixProcessLauncher.Start(psi)!;
        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync(ct);
        Task<string> stderrTask = process.StandardError.ReadToEndAsync(ct);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));

        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        string combined = (await stdoutTask) + "\n" + (await stderrTask);
        return (process.ExitCode, combined);
    }

    private static string FindRepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "Cadence.slnx")))
            {
                return dir;
            }

            dir = Directory.GetParent(dir)?.FullName;
        }

        throw new InvalidOperationException("Could not locate Cadence.slnx from test base directory.");
    }
}
