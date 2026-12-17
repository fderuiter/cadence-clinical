using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Cadence.Compliance;
using Cadence.Kernel.Time;
using Cadence.ToolingCore.Services;

namespace Cadence.Cli.Services.Ci;

/// <summary>
/// Named in-process handlers invoked by <see cref="CiPlan"/> steps that run inside the CLI process instead of spawning
/// a child process. Resolved via static dictionary (zero reflection, Native AOT-safe).
/// </summary>
public static class CiInProcessHandlers
{
    public const string VerifyDatabaseEvidenceKey = "verify-database-evidence";
    public const string GenerateComplianceReportsKey = "generate-compliance-reports";
    public const string CheckGxpSnapshotPolicyKey = "check-gxp-snapshot-policy";

    private static readonly IReadOnlyDictionary<string, Func<string, LocalCiOptions, int>> Registry =
        new Dictionary<string, Func<string, LocalCiOptions, int>>(StringComparer.Ordinal)
        {
            [VerifyDatabaseEvidenceKey] = VerifyDatabaseEvidence,
            [GenerateComplianceReportsKey] = GenerateComplianceReports,
            [CheckGxpSnapshotPolicyKey] = CheckGxpSnapshotPolicy,
        };

    /// <summary>Resolves a named in-process handler key or throws if unknown.</summary>
    public static Func<string, LocalCiOptions, int> Resolve(string handlerKey) =>
        Registry.TryGetValue(handlerKey, out var handler)
            ? handler
            : throw new InvalidOperationException(
                $"Unknown CI in-process handler '{handlerKey}'. Known handlers: {string.Join(", ", Registry.Keys)}.");

    /// <summary>Returns <c>true</c> when <paramref name="handlerKey"/> is registered.</summary>
    public static bool IsRegistered(string handlerKey) => Registry.ContainsKey(handlerKey);

    /// <summary>
    /// Invokes <see cref="SyncGxPService.VerifyDatabaseEvidence"/> in-process so unit-only TRX reports or missing
    /// <c>*.database.txt</c> files fail unless <c>--allow-db-skip</c> is passed.
    /// </summary>
    public static int VerifyDatabaseEvidence(string repoRoot, LocalCiOptions options)
    {
        if (options.AllowDbSkip)
        {
            return 0;
        }

        string results = Path.Combine(repoRoot, RtmGeneratorService.DefaultResultsDir);
        return SyncGxPService.VerifyDatabaseEvidence(results, RtmGeneratorService.DefaultResultsDir, repoRoot) ? 0 : 1;
    }

    /// <summary>
    /// Merges unit and frontend evidence into <see cref="RtmGeneratorService.DefaultResultsDir"/>, generates the RTM
    /// and IQ/OQ/PQ preview (or <c>docs/SDLC</c> in snapshot mode), and validates tags, results, and PostgreSQL evidence.
    /// </summary>
    public static int GenerateComplianceReports(string repoRoot, LocalCiOptions options)
    {
        bool snapshot = GxpSnapshotPolicy.IsSnapshotMode();
        string outputDir = snapshot ? "docs/SDLC" : GxpSnapshotPolicy.PreviewDir;
        string results = Path.Combine(repoRoot, RtmGeneratorService.DefaultResultsDir);

        string dotnetUnitResults = Path.Combine(repoRoot, "TestResults", "gxp-unit");
        if (Directory.Exists(dotnetUnitResults))
        {
            string mergedDotnetUnitDir = Path.Combine(results, "dotnet-unit");
            Directory.CreateDirectory(mergedDotnetUnitDir);
            foreach (string trx in Directory.EnumerateFiles(dotnetUnitResults, "*.trx", SearchOption.AllDirectories))
            {
                File.Copy(trx, Path.Combine(mergedDotnetUnitDir, Path.GetFileName(trx)), overwrite: true);
            }
        }

        string frontendResults = Path.Combine(repoRoot, "TestResults", "gxp-frontend");
        if (Directory.Exists(frontendResults))
        {
            string mergedFrontendDir = Path.Combine(results, "frontend");
            Directory.CreateDirectory(mergedFrontendDir);
            foreach (string xml in Directory.EnumerateFiles(frontendResults, "*.xml", SearchOption.AllDirectories))
            {
                File.Copy(xml, Path.Combine(mergedFrontendDir, Path.GetFileName(xml)), overwrite: true);
            }
        }

        bool hasTrx = Directory.Exists(results) && Directory.EnumerateFiles(results, "*.trx", SearchOption.AllDirectories).Any();
        bool draft = options.AllowDbSkip && !snapshot && !hasTrx;
        int generated = RtmGeneratorService.GenerateRtm(
            outputDir: outputDir,
            draft: draft,
            validateOnly: false,
            reportPath: results,
            repoRoot: repoRoot,
            honorDraftEnvironment: false,
            evidence: RtmEvidenceContext.Capture(repoRoot, "pnpm cadence ci", SystemClock.Instance));
        if (generated != 0)
        {
            return generated;
        }

        int validated = RtmGeneratorService.GenerateRtm(
            outputDir: "docs/SDLC",
            draft: draft,
            validateOnly: true,
            reportPath: results,
            repoRoot: repoRoot,
            honorDraftEnvironment: false,
            requireCurrentSnapshot: snapshot,
            requireRecordedEvidence: true);
        if (validated != 0)
        {
            return validated;
        }

        if ((!options.AllowDbSkip || snapshot)
            && !SyncGxPService.VerifyDatabaseEvidence(results, RtmGeneratorService.DefaultResultsDir, repoRoot, requireBrowserEvidence: snapshot))
        {
            return 1;
        }

        return 0;
    }

    /// <summary>Checks the GxP snapshot policy against <see cref="LocalCiOptions.BaseRef"/>.</summary>
    public static int CheckGxpSnapshotPolicy(string repoRoot, LocalCiOptions options) =>
        GxpSnapshotGuardService.Check(repoRoot, preCommit: false, baseRef: options.BaseRef);
}
