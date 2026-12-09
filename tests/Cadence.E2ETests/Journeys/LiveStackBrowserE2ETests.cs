using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.References;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Security;
using Cadence.TestSupport.E2E;
using Cadence.ToolingCore.Services;

using FluentAssertions;

using Xunit;

namespace Cadence.E2ETests.Journeys;

/// <summary>
/// Real-stack Playwright E2E qualification against PostgreSQL 18 (under RLS) and the live .NET hosts via
/// <see cref="LiveStackSigningProxy"/> without MSW or <c>page.route</c> stubs.
/// </summary>
[Trait("Category", "E2E")]
public sealed class LiveStackBrowserE2ETests(KernelHostJourneyFixture fixture) : IClassFixture<KernelHostJourneyFixture>
{
    private const string PreinstalledChromium = "/usr/bin/google-chrome";

    /// <summary>
    /// Seeds a real tenant, study, protocol version, and site in PostgreSQL 18 via <see cref="JourneyStudy"/>,
    /// starts <see cref="LiveStackSigningProxy"/> with persona switching and real HS256 <c>X-Sig-Token</c> issuance,
    /// runs Playwright against the non-demo <c>apps/web</c> build (<c>DEMO_MODE=false</c>), and verifies real
    /// PostgreSQL persistence and audit records.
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

        var ct = TestContext.Current.CancellationToken;
        var study = await JourneyStudy.ArrangeAsync(fixture, ct);

        string studyRef = NodeRef.For(study.Study).ToString();
        string siteRef = NodeRef.For(study.StudySite).ToString();
        string studyCode = $"STUDY-{study.TenantCode["T-J-".Length..]}";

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
        };

        await using var proxy = await fixture.StartSigningProxyAsync(
            personas["dm"],
            personas: personas,
            ct: ct);

        var (exitCode, output) = await RunLivePlaywrightAsync(proxy.BaseUri.ToString().TrimEnd('/'), studyCode, studyRef, siteRef, ct);
        exitCode.Should().Be(0, $"Live Playwright E2E failed:\n{output}");
        output.Should().Contain("passed", "live Playwright specs must execute and pass against PostgreSQL 18");
        output.Should().NotContain("skipped", "live Playwright specs must not silently skip");
        output.Should().NotContain("0 passed", "live Playwright specs must execute at least one live spec");

        // Verify the lock and/or audit trail created from the browser reached PostgreSQL 18.
        var auditRows = await fixture.AuditAsync(study.Tenant, ct);
        auditRows.Should().NotBeEmpty("real-stack browser writes must leave durable GxP audit rows in PostgreSQL 18");
    }

    private static async Task<(int ExitCode, string Output)> RunLivePlaywrightAsync(
        string proxyBaseUrl,
        string studyCode,
        string studyRef,
        string siteRef,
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
        psi.Environment["LIVE_E2E_STUDY_CODE"] = studyCode;
        psi.Environment["LIVE_E2E_STUDY_REF"] = studyRef;
        psi.Environment["LIVE_E2E_SITE_REF"] = siteRef;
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

        using var process = PosixProcessLauncher.Start(psi)!;
        var stdoutTask = process.StandardOutput.ReadToEndAsync(ct);
        var stderrTask = process.StandardError.ReadToEndAsync(ct);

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
            if (File.Exists(Path.Combine(dir, "Cadence.sln")))
            {
                return dir;
            }

            dir = Directory.GetParent(dir)?.FullName;
        }

        throw new InvalidOperationException("Could not locate Cadence.sln from test base directory.");
    }
}
