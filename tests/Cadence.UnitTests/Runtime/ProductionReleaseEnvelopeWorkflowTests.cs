using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Runtime;

/// <summary>
/// Workflow-level regression tests for <c>.github/workflows/production-pipeline.yml</c> and
/// <c>scripts/verify-release-envelope.mjs</c> covering qualification evidence binding and release asset completeness
/// (<c>CORE-FEAT-756</c>, <c>CORE-FEAT-757</c>, <c>CORE-NFR-707</c>).
/// </summary>
public sealed class ProductionReleaseEnvelopeWorkflowTests
{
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

    private static (int ExitCode, string StdOut, string StdErr) RunNodeVerifier(string repoRoot, params string[] arguments)
    {
        var startInfo = new ProcessStartInfo("node")
        {
            WorkingDirectory = repoRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        startInfo.ArgumentList.Add(Path.Combine(repoRoot, "scripts", "verify-release-envelope.mjs"));
        foreach (string arg in arguments)
        {
            startInfo.ArgumentList.Add(arg);
        }

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Failed to start node process for verify-release-envelope.mjs.");
        string stdOut = process.StandardOutput.ReadToEnd();
        string stdErr = process.StandardError.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, stdOut, stdErr);
    }

    private static readonly string[] CanonicalReleaseTargets =
    [
        "beacon-portal",
        "gateway",
        "kernel-api",
        "platform-host",
        "sce-python",
        "sce-r",
    ];

    private static string[] CreateCanonicalDigests(string owner = "fderuiter", char hexFill = '1') =>
        CanonicalReleaseTargets
            .Select((target, idx) => $"ghcr.io/{owner}/cadence-{target}@sha256:{new string((char)(hexFill + idx), 64)}")
            .ToArray();

    private static Dictionary<string, object> CreateValidEnvelope(
        string releaseTag = "v2.4.0",
        string? sourceCommit = null,
        string? predecessorVersion = null,
        string[]? imageDigests = null,
        string configRevisionId = "cfg-v2.4.0",
        string? configRevisionSha256 = null,
        string targetEnvironment = "production",
        string minReader = "2.3.0",
        string maxWriter = "2.4.0",
        string acceptedFormat = "kernel-v2") =>
        new()
        {
            ["release_tag"] = releaseTag,
            ["source_commit"] = sourceCommit ?? new string('1', 40),
            ["predecessor_version"] = predecessorVersion ?? minReader,
            ["image_digests"] = imageDigests ?? CreateCanonicalDigests(),
            ["config_revision_id"] = configRevisionId,
            ["config_revision_sha256"] = configRevisionSha256 ?? new string('c', 64),
            ["target_environment"] = targetEnvironment,
            ["compatibility_envelope"] = new Dictionary<string, object>
            {
                ["min_compatible_reader_version"] = minReader,
                ["max_writer_version"] = maxWriter,
                ["accepted_state_format"] = acceptedFormat,
            },
        };

    [Fact]
    public void ProductionPipeline_FetchesAttestedQualificationEnvelope_AndRequiresItDuringVerification()
    {
        string repoRoot = FindRepoRoot();
        string workflow = File.ReadAllText(Path.Combine(repoRoot, ".github", "workflows", "production-pipeline.yml"));

        int fetchIndex = workflow.IndexOf("- name: Fetch and Verify Qualified Release Envelope", StringComparison.Ordinal);
        int assembleIndex = workflow.IndexOf("- name: Assemble Release Bundle and Checksum Manifest", StringComparison.Ordinal);
        int publishIndex = workflow.IndexOf("- name: Publish Immutable GitHub Release", StringComparison.Ordinal);

        fetchIndex.Should().BeGreaterThan(0, "publish-github-release must fetch independently retained qualification evidence");
        fetchIndex.Should().BeLessThan(assembleIndex, "qualification evidence must be fetched and attested before release verification");
        assembleIndex.Should().BeLessThan(publishIndex);

        string fetchBlock = workflow[fetchIndex..assembleIndex];
        fetchBlock.Should().Contain("COMMIT_SHA: ${{ github.sha }}")
            .And.Contain("QUALIFICATION_TAG=\"qualification-${TAG_NAME}\"")
            .And.Contain("gh release download \"$QUALIFICATION_TAG\"")
            .And.Contain("--pattern \"RELEASE_ENVELOPE_MANIFEST.json\"")
            .And.Contain("gh attestation verify \"$QUALIFIED_FILE\"")
            .And.Contain("--repo \"$REPO\"")
            .And.Contain("--signer-workflow \"${REPO}/.github/workflows/qualify-release-candidate.yml\"")
            .And.Contain("--source-ref \"refs/tags/${QUALIFICATION_TAG}\"")
            .And.Contain("--source-digest \"$COMMIT_SHA\"");

        string assembleBlock = workflow[assembleIndex..publishIndex];
        assembleBlock.Should().Contain("REPO_OWNER: ${{ github.repository_owner }}")
            .And.Contain("OWNER_LC=\"$(printf '%s' \"$REPO_OWNER\" | tr '[:upper:]' '[:lower:]')\"")
            .And.Contain("^[a-z0-9][a-z0-9-]*$")
            .And.Contain("^ghcr\\.io/${OWNER_LC}/cadence-${target}@sha256:[0-9a-f]{64}$")
            .And.Contain("node scripts/verify-release-envelope.mjs --self-test")
            .And.Contain("--manifest tmp_etmf/RELEASE_ENVELOPE_MANIFEST.json")
            .And.Contain("--qualified release-staging/qualified-envelope/RELEASE_ENVELOPE_MANIFEST.json")
            .And.Contain("--owner \"$OWNER_LC\"");
    }

    [Fact]
    public void ProductionPipeline_Verifier_RejectsMissingOrMismatchedQualificationEvidence_AndAcceptsMatchingEvidence()
    {
        string repoRoot = FindRepoRoot();
        string tempDir = Path.Combine(Path.GetTempPath(), $"cadence-envelope-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            string manifestPath = Path.Combine(tempDir, "manifest.json");
            string qualifiedPath = Path.Combine(tempDir, "qualified.json");

            var baseline = CreateValidEnvelope();
            File.WriteAllText(manifestPath, JsonSerializer.Serialize(baseline));
            File.WriteAllText(qualifiedPath, JsonSerializer.Serialize(baseline));

            var matching = RunNodeVerifier(repoRoot, "--manifest", manifestPath, "--qualified", qualifiedPath, "--owner", "fderuiter");
            matching.ExitCode.Should().Be(0, $"matching manifest and qualification envelope must pass: {matching.StdErr}");

            var missingOwner = RunNodeVerifier(repoRoot, "--manifest", manifestPath, "--qualified", qualifiedPath);
            missingOwner.ExitCode.Should().NotBe(0, "omitting --owner must fail closed");
            missingOwner.StdErr.Should().Contain("--owner");

            var blankOwner = RunNodeVerifier(repoRoot, "--manifest", manifestPath, "--qualified", qualifiedPath, "--owner", "   ");
            blankOwner.ExitCode.Should().NotBe(0, "blank --owner must fail closed");
            blankOwner.StdErr.Should().Contain("--owner");

            var mismatchedOwner = RunNodeVerifier(repoRoot, "--manifest", manifestPath, "--qualified", qualifiedPath, "--owner", "other-org");
            mismatchedOwner.ExitCode.Should().NotBe(0, "mismatched --owner must fail closed");
            mismatchedOwner.StdErr.Should().Contain("other-org");

            var missingFlag = RunNodeVerifier(repoRoot, "--manifest", manifestPath, "--owner", "fderuiter");
            missingFlag.ExitCode.Should().NotBe(0, "omitting --qualified must fail closed");
            missingFlag.StdErr.Should().Contain("--qualified");

            var missingFile = RunNodeVerifier(repoRoot, "--manifest", manifestPath, "--qualified", Path.Combine(tempDir, "does-not-exist.json"), "--owner", "fderuiter");
            missingFile.ExitCode.Should().NotBe(0, "missing qualification file must fail closed");

            var mismatchedDigest = CreateValidEnvelope(
                imageDigests: CreateCanonicalDigests()
                    .Select(d => d.Contains("/cadence-gateway@", StringComparison.Ordinal)
                        ? "ghcr.io/fderuiter/cadence-gateway@sha256:" + new string('f', 64)
                        : d)
                    .ToArray());
            File.WriteAllText(manifestPath, JsonSerializer.Serialize(mismatchedDigest));
            var digestResult = RunNodeVerifier(repoRoot, "--manifest", manifestPath, "--qualified", qualifiedPath, "--owner", "fderuiter");
            digestResult.ExitCode.Should().NotBe(0, "post-qualification image digest drift must fail closed");
            digestResult.StdErr.Should().Contain("container image digests changed");

            foreach (string requiredHost in new[] { "platform-host", "beacon-portal" })
            {
                string[] missingHostDigests = CreateCanonicalDigests()
                    .Where(d => !d.Contains($"/cadence-{requiredHost}@", StringComparison.Ordinal))
                    .ToArray();
                var missingHostEnvelope = CreateValidEnvelope(imageDigests: missingHostDigests);
                File.WriteAllText(manifestPath, JsonSerializer.Serialize(missingHostEnvelope));
                File.WriteAllText(qualifiedPath, JsonSerializer.Serialize(missingHostEnvelope));
                var missingHostResult = RunNodeVerifier(repoRoot, "--manifest", manifestPath, "--qualified", qualifiedPath, "--owner", "fderuiter");
                missingHostResult.ExitCode.Should().NotBe(0, $"omitting required 2+8 host '{requiredHost}' must fail closed");
                missingHostResult.StdErr.Should().Contain(requiredHost);
            }

            string[] extraUncataloguedDigests =
            [
                .. CreateCanonicalDigests(),
                "ghcr.io/fderuiter/cadence-rogue-service@sha256:" + new string('a', 64),
            ];
            var extraUncataloguedEnvelope = CreateValidEnvelope(imageDigests: extraUncataloguedDigests);
            File.WriteAllText(manifestPath, JsonSerializer.Serialize(extraUncataloguedEnvelope));
            File.WriteAllText(qualifiedPath, JsonSerializer.Serialize(extraUncataloguedEnvelope));
            var extraUncataloguedResult = RunNodeVerifier(repoRoot, "--manifest", manifestPath, "--qualified", qualifiedPath, "--owner", "fderuiter");
            extraUncataloguedResult.ExitCode.Should().NotBe(0, "extra uncatalogued cadence-* digests must fail closed");
            extraUncataloguedResult.StdErr.Should().Contain("cadence-rogue-service");

            var omittedPredecessorEnvelope = CreateValidEnvelope();
            omittedPredecessorEnvelope.Remove("predecessor_version");
            File.WriteAllText(manifestPath, JsonSerializer.Serialize(omittedPredecessorEnvelope));
            File.WriteAllText(qualifiedPath, JsonSerializer.Serialize(omittedPredecessorEnvelope));
            var omittedPredecessorResult = RunNodeVerifier(repoRoot, "--manifest", manifestPath, "--qualified", qualifiedPath, "--owner", "fderuiter");
            omittedPredecessorResult.ExitCode.Should().NotBe(0, "omitting predecessor_version must fail closed");
            omittedPredecessorResult.StdErr.Should().Contain("predecessor_version");

            var emptyPredecessorEnvelope = CreateValidEnvelope(predecessorVersion: string.Empty);
            File.WriteAllText(manifestPath, JsonSerializer.Serialize(emptyPredecessorEnvelope));
            File.WriteAllText(qualifiedPath, JsonSerializer.Serialize(emptyPredecessorEnvelope));
            var emptyPredecessorResult = RunNodeVerifier(repoRoot, "--manifest", manifestPath, "--qualified", qualifiedPath, "--owner", "fderuiter");
            emptyPredecessorResult.ExitCode.Should().NotBe(0, "empty predecessor_version must fail closed");
            emptyPredecessorResult.StdErr.Should().Contain("predecessor_version");

            File.WriteAllText(qualifiedPath, JsonSerializer.Serialize(baseline));

            var driftedPredecessor = CreateValidEnvelope(predecessorVersion: "2.3.1");
            File.WriteAllText(manifestPath, JsonSerializer.Serialize(driftedPredecessor));
            var driftedPredecessorResult = RunNodeVerifier(repoRoot, "--manifest", manifestPath, "--qualified", qualifiedPath, "--owner", "fderuiter");
            driftedPredecessorResult.ExitCode.Should().NotBe(0, "post-qualification predecessor_version drift must fail closed");
            driftedPredecessorResult.StdErr.Should().Contain("predecessor_version")
                .And.Contain("2.3.1")
                .And.Contain("2.3.0");

            var mismatchedConfig = CreateValidEnvelope(configRevisionSha256: new string('d', 64));
            File.WriteAllText(manifestPath, JsonSerializer.Serialize(mismatchedConfig));
            var configResult = RunNodeVerifier(repoRoot, "--manifest", manifestPath, "--qualified", qualifiedPath, "--owner", "fderuiter");
            configResult.ExitCode.Should().NotBe(0, "post-qualification config digest drift must fail closed");
            configResult.StdErr.Should().Contain("configuration revision or digest changed");

            var mismatchedEnv = CreateValidEnvelope(targetEnvironment: "staging");
            File.WriteAllText(manifestPath, JsonSerializer.Serialize(mismatchedEnv));
            var envResult = RunNodeVerifier(repoRoot, "--manifest", manifestPath, "--qualified", qualifiedPath, "--owner", "fderuiter");
            envResult.ExitCode.Should().NotBe(0, "mismatched target_environment must fail closed");
            envResult.StdErr.Should().Contain("target_environment does not match");

            var mismatchedCompat = CreateValidEnvelope(acceptedFormat: "kernel-v3");
            File.WriteAllText(manifestPath, JsonSerializer.Serialize(mismatchedCompat));
            var compatResult = RunNodeVerifier(repoRoot, "--manifest", manifestPath, "--qualified", qualifiedPath, "--owner", "fderuiter");
            compatResult.ExitCode.Should().NotBe(0, "mismatched compatibility_envelope must fail closed");
            compatResult.StdErr.Should().Contain("compatibility_envelope changed");

            var mismatchedTag = CreateValidEnvelope(releaseTag: "v2.4.1", maxWriter: "2.4.1");
            File.WriteAllText(manifestPath, JsonSerializer.Serialize(mismatchedTag));
            var tagResult = RunNodeVerifier(repoRoot, "--manifest", manifestPath, "--qualified", qualifiedPath, "--owner", "fderuiter");
            tagResult.ExitCode.Should().NotBe(0, "replaying a qualification envelope for a different release_tag must fail closed");
            tagResult.StdErr.Should().Contain("release_tag");

            var mismatchedCommit = CreateValidEnvelope(sourceCommit: new string('2', 40));
            File.WriteAllText(manifestPath, JsonSerializer.Serialize(mismatchedCommit));
            var commitResult = RunNodeVerifier(repoRoot, "--manifest", manifestPath, "--qualified", qualifiedPath, "--owner", "fderuiter");
            commitResult.ExitCode.Should().NotBe(0, "promoting a qualification envelope from a different source_commit must fail closed");
            commitResult.StdErr.Should().Contain("source_commit");
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void ProductionPipeline_PublishesEveryChecksummedFileInSha256Sums_IncludingReleaseEnvelopeManifest()
    {
        string repoRoot = FindRepoRoot();
        string workflow = File.ReadAllText(Path.Combine(repoRoot, ".github", "workflows", "production-pipeline.yml"));

        int assembleIndex = workflow.IndexOf("- name: Assemble Release Bundle and Checksum Manifest", StringComparison.Ordinal);
        int publishIndex = workflow.IndexOf("- name: Publish Immutable GitHub Release", StringComparison.Ordinal);
        string assembleBlock = workflow[assembleIndex..publishIndex];
        string publishBlock = workflow[publishIndex..];

        Match sha256Match = Regex.Match(
            assembleBlock,
            @"sha256sum\s*\\\r?\n(?<files>[\s\S]*?)>\s*SHA256SUMS",
            RegexOptions.CultureInvariant);
        sha256Match.Success.Should().BeTrue("Assemble step must generate SHA256SUMS");

        string[] checksummedFiles = sha256Match.Groups["files"].Value
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => line.TrimEnd('\\').Trim().Trim('"'))
            .Where(token => !string.IsNullOrWhiteSpace(token))
            .ToArray();

        checksummedFiles.Should().Contain("RELEASE_ENVELOPE_MANIFEST.json");

        Match releaseAssetsMatch = Regex.Match(
            publishBlock,
            @"RELEASE_ASSETS=\(\r?\n(?<assets>[\s\S]*?)\r?\n\s*\)",
            RegexOptions.CultureInvariant);
        releaseAssetsMatch.Success.Should().BeTrue("Publish step must define RELEASE_ASSETS");

        string[] publishedAssetNames = releaseAssetsMatch.Groups["assets"].Value
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => line.Trim().Trim('"'))
            .Select(pathToken => pathToken.Contains('/', StringComparison.Ordinal)
                ? pathToken[(pathToken.LastIndexOf('/') + 1)..]
                : pathToken)
            .Select(name => name.Replace("${CLI_ARCHIVE}", "$CLI_ARCHIVE", StringComparison.Ordinal))
            .ToArray();

        foreach (string checksummedFile in checksummedFiles)
        {
            publishedAssetNames.Should().Contain(
                checksummedFile,
                $"every file listed in SHA256SUMS ('{checksummedFile}') must be published in RELEASE_ASSETS");
        }

        publishBlock.Should().Contain("--verify-release-assets tmp_etmf/SHA256SUMS")
            .And.Contain("\"${RELEASE_ASSETS[@]}\"")
            .And.Contain("gh attestation verify RELEASE_ENVELOPE_MANIFEST.json --repo ${REPO} --signer-workflow \\\"${REPO}/.github/workflows/production-pipeline.yml\\\" --source-ref \\\"refs/tags/${TAG_NAME}\\\" --source-digest \\\"${COMMIT_SHA}\\\"");

        string tempDir = Path.Combine(Path.GetTempPath(), $"cadence-assets-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string digestFile = Path.Combine(tempDir, "GHCR_IMAGE_DIGESTS.txt");
            string manifestFile = Path.Combine(tempDir, "RELEASE_ENVELOPE_MANIFEST.json");
            string sumsFile = Path.Combine(tempDir, "SHA256SUMS");
            File.WriteAllText(digestFile, "ghcr.io/fderuiter/cadence-gateway@sha256:" + new string('a', 64) + "\n");
            File.WriteAllText(manifestFile, "{}\n");
            File.WriteAllText(
                sumsFile,
                $"{new string('1', 64)}  GHCR_IMAGE_DIGESTS.txt\n{new string('2', 64)}  RELEASE_ENVELOPE_MANIFEST.json\n");

            var missingManifest = RunNodeVerifier(repoRoot, "--verify-release-assets", sumsFile, digestFile);
            missingManifest.ExitCode.Should().NotBe(0, "omitting a file listed in SHA256SUMS must fail release asset verification");
            missingManifest.StdErr.Should().Contain("RELEASE_ENVELOPE_MANIFEST.json");

            var complete = RunNodeVerifier(repoRoot, "--verify-release-assets", sumsFile, digestFile, manifestFile);
            complete.ExitCode.Should().Be(0, $"complete release assets must pass verification: {complete.StdErr}");
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void ProductionPipeline_ReleaseEnvelopeInputs_FailClosedWithoutSilentFallbacks()
    {
        string repoRoot = FindRepoRoot();
        string workflow = File.ReadAllText(Path.Combine(repoRoot, ".github", "workflows", "production-pipeline.yml"));

        int assembleIndex = workflow.IndexOf("- name: Assemble Release Bundle and Checksum Manifest", StringComparison.Ordinal);
        int publishIndex = workflow.IndexOf("- name: Publish Immutable GitHub Release", StringComparison.Ordinal);
        assembleIndex.Should().BeGreaterThan(0);
        publishIndex.Should().BeGreaterThan(assembleIndex);

        string assembleBlock = workflow[assembleIndex..publishIndex];

        // Must NOT silently invent defaults from .env.example or TAG_NAME when release envelope vars are unset.
        assembleBlock.Should().NotContain(".env.example", "production release config digest must never fall back to .env.example");
        assembleBlock.Should().NotContain("cfg-${TAG_NAME}", "config revision ID must not silently default to cfg-$TAG_NAME");
        assembleBlock.Should().NotContain("${TAG_NAME#v}", "compatibility versions must not silently default to TAG_NAME");
        assembleBlock.Should().NotContain("kernel-v1", "accepted_state_format must not silently default to kernel-v1");

        string[] requiredVars =
        [
            "CONFIG_REVISION_ID",
            "CONFIG_REVISION_SHA256",
            "RELEASE_PREDECESSOR_VERSION",
            "RELEASE_MIN_COMPATIBLE_READER_VERSION",
            "RELEASE_MAX_WRITER_VERSION",
            "RELEASE_ACCEPTED_STATE_FORMAT",
        ];

        foreach (string requiredVar in requiredVars)
        {
            assembleBlock.Should().Contain(requiredVar, $"workflow must explicitly require {requiredVar}");
        }

        assembleBlock.Should().Contain("Missing required release envelope input");
        assembleBlock.Should().Contain("exit 1");
    }

    [Fact]
    public void ProductionPipeline_WiresRequiredReleaseInputsEndToEnd_AndFailsClosedWhenAnyIsOmitted()
    {
        string repoRoot = FindRepoRoot();
        string ciWorkflow = File.ReadAllText(Path.Combine(repoRoot, ".github", "workflows", "ci.yml"));
        string prodWorkflow = File.ReadAllText(Path.Combine(repoRoot, ".github", "workflows", "production-pipeline.yml"));

        (string InputName, string EnvVar)[] requiredMappings =
        [
            ("config_revision_id", "CONFIG_REVISION_ID"),
            ("config_revision_sha256", "CONFIG_REVISION_SHA256"),
            ("release_predecessor_version", "RELEASE_PREDECESSOR_VERSION"),
            ("release_min_compatible_reader_version", "RELEASE_MIN_COMPATIBLE_READER_VERSION"),
            ("release_max_writer_version", "RELEASE_MAX_WRITER_VERSION"),
            ("release_accepted_state_format", "RELEASE_ACCEPTED_STATE_FORMAT"),
        ];

        int ciCallIndex = ciWorkflow.IndexOf("uses: ./.github/workflows/production-pipeline.yml", StringComparison.Ordinal);
        ciCallIndex.Should().BeGreaterThan(0);
        int ciNextJobIndex = ciWorkflow.IndexOf("deploy-docs:", ciCallIndex, StringComparison.Ordinal);
        string ciCallBlock = ciWorkflow[ciCallIndex..ciNextJobIndex];

        int workflowCallEnd = prodWorkflow.IndexOf("permissions:", StringComparison.Ordinal);
        string workflowCallInputsBlock = prodWorkflow[..workflowCallEnd];

        int assembleIndex = prodWorkflow.IndexOf("- name: Assemble Release Bundle and Checksum Manifest", StringComparison.Ordinal);
        int assembleRunIndex = prodWorkflow.IndexOf("run: |", assembleIndex, StringComparison.Ordinal);
        string assembleEnvBlock = prodWorkflow[assembleIndex..assembleRunIndex];

        foreach ((string inputName, string envVar) in requiredMappings)
        {
            ciCallBlock.Should().Contain(
                $"{inputName}: ${{{{ vars.{envVar} }}}}",
                $"ci.yml must forward approved repository variable vars.{envVar} as {inputName} to production-pipeline.yml");
            workflowCallInputsBlock.Should().Contain(
                $"{inputName}:",
                $"production-pipeline.yml workflow_call must declare {inputName}");
            assembleEnvBlock.Should().Contain(
                $"{envVar}: ${{{{ inputs.{inputName} }}}}",
                $"Assemble Release Bundle step must map inputs.{inputName} to {envVar}");
        }

        // Extract and execute the fail-closed bash preflight loop directly from production-pipeline.yml.
        int publishIndex = prodWorkflow.IndexOf("- name: Publish Immutable GitHub Release", StringComparison.Ordinal);
        string assembleBlock = prodWorkflow[assembleIndex..publishIndex];
        Match loopMatch = Regex.Match(
            assembleBlock,
            @"for required_var in[\s\S]*?done",
            RegexOptions.CultureInvariant);
        loopMatch.Success.Should().BeTrue("Assemble step must contain the fail-closed required_var loop");
        string checkScript = "set -euo pipefail\n" + loopMatch.Value;

        Dictionary<string, string> completeEnv = new()
        {
            ["CONFIG_REVISION_ID"] = "cfg-v2.4.0",
            ["CONFIG_REVISION_SHA256"] = new string('c', 64),
            ["RELEASE_PREDECESSOR_VERSION"] = "2.3.0",
            ["RELEASE_MIN_COMPATIBLE_READER_VERSION"] = "2.3.0",
            ["RELEASE_MAX_WRITER_VERSION"] = "2.4.0",
            ["RELEASE_ACCEPTED_STATE_FORMAT"] = "kernel-v2",
        };

        (int ExitCode, string StdOut, string StdErr) RunPreflight(IDictionary<string, string> env)
        {
            var psi = new ProcessStartInfo("bash")
            {
                WorkingDirectory = repoRoot,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(checkScript);
            foreach ((string _, string envVar) in requiredMappings)
            {
                psi.Environment.Remove(envVar);
            }

            foreach (KeyValuePair<string, string> kvp in env)
            {
                psi.Environment[kvp.Key] = kvp.Value;
            }

            using var proc = Process.Start(psi)
                ?? throw new InvalidOperationException("Failed to start bash for preflight check.");
            string stdout = proc.StandardOutput.ReadToEnd();
            string stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit();
            return (proc.ExitCode, stdout, stderr);
        }

        var allPresent = RunPreflight(completeEnv);
        allPresent.ExitCode.Should().Be(0, $"preflight must succeed when all six inputs are supplied: {allPresent.StdOut}{allPresent.StdErr}");

        foreach ((string _, string envVar) in requiredMappings)
        {
            var missingOne = new Dictionary<string, string>(completeEnv);
            missingOne.Remove(envVar);
            var result = RunPreflight(missingOne);
            result.ExitCode.Should().NotBe(0, $"omitting {envVar} must stop bundle assembly");
            (result.StdOut + result.StdErr).Should().Contain($"Missing required release envelope input '{envVar}'");
        }
    }

    [Fact]
    public void QualificationWorkflow_Exists_IsCalledByCiOnQualificationTags_AndPublishesAttestedPrereleaseEnvelope()
    {
        string repoRoot = FindRepoRoot();
        string qualPath = Path.Combine(repoRoot, ".github", "workflows", "qualify-release-candidate.yml");
        File.Exists(qualPath).Should().BeTrue("a dedicated qualification producer workflow must exist");

        string qualWorkflow = File.ReadAllText(qualPath);
        string ciWorkflow = File.ReadAllText(Path.Combine(repoRoot, ".github", "workflows", "ci.yml"));

        qualWorkflow.Should().Contain("workflow_call:")
            .And.NotContain("workflow_dispatch:", "qualification workflow must be callable only via ci.yml after all CI gates pass")
            .And.Contain("permissions:\n  contents: read");

        ciWorkflow.Should().Contain("tags: [\"v*\", \"qualification-v*\"]");

        int qualCallIndex = ciWorkflow.IndexOf("qualify-release-candidate:", StringComparison.Ordinal);
        qualCallIndex.Should().BeGreaterThan(0, "ci.yml must declare a qualify-release-candidate caller job");
        string qualCallBlock = ciWorkflow[qualCallIndex..];
        qualCallBlock.Should().Contain("startsWith(github.ref, 'refs/tags/qualification-v')")
            .And.Contain("uses: ./.github/workflows/qualify-release-candidate.yml");

        (string InputName, string EnvVar)[] requiredMappings =
        [
            ("config_revision_id", "CONFIG_REVISION_ID"),
            ("config_revision_sha256", "CONFIG_REVISION_SHA256"),
            ("release_predecessor_version", "RELEASE_PREDECESSOR_VERSION"),
            ("release_min_compatible_reader_version", "RELEASE_MIN_COMPATIBLE_READER_VERSION"),
            ("release_max_writer_version", "RELEASE_MAX_WRITER_VERSION"),
            ("release_accepted_state_format", "RELEASE_ACCEPTED_STATE_FORMAT"),
        ];

        foreach ((string inputName, string envVar) in requiredMappings)
        {
            qualCallBlock.Should().Contain($"{inputName}: ${{{{ vars.{envVar} }}}}");
            qualWorkflow.Should().Contain($"{inputName}:")
                .And.Contain($"{envVar}: ${{{{ inputs.{inputName} }}}}");
        }

        int preflightIdx = qualWorkflow.IndexOf("preflight-qualification:", StringComparison.Ordinal);
        int rehearsalIdx = qualWorkflow.IndexOf("annex11-recovery-rehearsal:", StringComparison.Ordinal);
        int prewarmIdx = qualWorkflow.IndexOf("prewarm-dotnet-restore:", StringComparison.Ordinal);
        int buildIdx = qualWorkflow.IndexOf("build-qualified-images:", StringComparison.Ordinal);
        int publishIdx = qualWorkflow.IndexOf("publish-qualification-envelope:", StringComparison.Ordinal);

        preflightIdx.Should().BeGreaterThan(0);
        rehearsalIdx.Should().BeGreaterThan(preflightIdx);
        prewarmIdx.Should().BeGreaterThan(rehearsalIdx);
        buildIdx.Should().BeGreaterThan(prewarmIdx);
        publishIdx.Should().BeGreaterThan(buildIdx);

        string catalogPath = Path.Combine(repoRoot, "scripts", "release-container-targets.json");
        File.Exists(catalogPath).Should().BeTrue("canonical release container targets catalog must exist");
        using (JsonDocument catalogDoc = JsonDocument.Parse(File.ReadAllText(catalogPath)))
        {
            string[] catalogTargets = catalogDoc.RootElement
                .EnumerateArray()
                .Select(e => e.GetProperty("target").GetString() ?? string.Empty)
                .ToArray();
            catalogTargets.Should().Equal(CanonicalReleaseTargets);
        }

        string preflightBlock = qualWorkflow[preflightIdx..rehearsalIdx];
        preflightBlock.Should().Contain("TARGET_RELEASE_TAG=\"${QUALIFICATION_TAG#qualification-}\"")
            .And.Contain("scripts/release-container-targets.json")
            .And.Contain("container_matrix:")
            .And.Contain("Missing required release envelope input")
            .And.Contain("gh release view \"qualification-${TARGET_RELEASE_TAG}\"")
            .And.Contain("gh release view \"$TARGET_RELEASE_TAG\"")
            .And.NotContain(".env.example")
            .And.NotContain("kernel-v1");

        string prewarmBlock = qualWorkflow[prewarmIdx..buildIdx];
        prewarmBlock.Should().Contain("needs: [preflight-qualification]")
            .And.Contain("if: startsWith(github.ref, 'refs/tags/qualification-v')")
            .And.Contain("persist-credentials: false")
            .And.Contain("uses: ./.github/actions/docker-buildx-cached")
            .And.Contain("mode: preflight-restore")
            .And.NotContain("packages: write")
            .And.NotContain("attestations: write");

        string buildBlock = qualWorkflow[buildIdx..publishIdx];
        buildBlock.Should().Contain("preflight-qualification,")
            .And.Contain("annex11-recovery-rehearsal,")
            .And.Contain("prewarm-dotnet-restore,")
            .And.Contain("matrix: ${{ fromJson(needs.preflight-qualification.outputs.container_matrix) }}")
            .And.Contain("uses: ./.github/actions/docker-buildx-cached")
            .And.Contain("mode: build")
            .And.Contain("target-name: ${{ matrix.target }}")
            .And.Contain("push: \"true\"")
            .And.Contain("provenance: \"false\"")
            .And.Contain("steps.build_push.outputs.digest")
            .And.Contain("actions/attest-build-provenance@")
            .And.Contain("push-to-registry: true")
            .And.NotContain("docker/setup-buildx-action@")
            .And.NotContain("docker/build-push-action@")
            .And.NotContain("mode=max")
            .And.NotContain("docker build ")
            .And.NotContain("docker push ");

        string publishBlock = qualWorkflow[publishIdx..];
        publishBlock.Should().Contain("REPO_OWNER: ${{ github.repository_owner }}")
            .And.Contain("OWNER_LC=\"$(printf '%s' \"$REPO_OWNER\" | tr '[:upper:]' '[:lower:]')\"")
            .And.Contain("^[a-z0-9][a-z0-9-]*$")
            .And.Contain("^ghcr\\.io/${OWNER_LC}/cadence-${target}@sha256:[0-9a-f]{64}$")
            .And.Contain("scripts/release-container-targets.json")
            .And.Contain("node scripts/verify-release-envelope.mjs --self-test")
            .And.Contain("--manifest tmp_qualification/RELEASE_ENVELOPE_MANIFEST.json")
            .And.Contain("--owner \"$OWNER_LC\"")
            .And.Contain("--verify-release-assets tmp_qualification/SHA256SUMS")
            .And.Contain("actions/attest-build-provenance@")
            .And.Contain("gh release create \"$QUALIFICATION_TAG\"")
            .And.Contain("--prerelease")
            .And.Contain("--verify-tag");
    }

    [Fact]
    public void QualificationWorkflow_PrereleaseNotes_PinSignerWorkflowAndSourceRef()
    {
        string repoRoot = FindRepoRoot();
        string qualWorkflow = File.ReadAllText(Path.Combine(repoRoot, ".github", "workflows", "qualify-release-candidate.yml"));

        int publishStepIdx = qualWorkflow.IndexOf("- name: Publish Immutable Qualification Prerelease", StringComparison.Ordinal);
        publishStepIdx.Should().BeGreaterThan(0);
        string publishStep = qualWorkflow[publishStepIdx..];

        Match notesBlockMatch = Regex.Match(
            publishStep,
            @"PROVENANCE_DOC=""\$RUNNER_TEMP/QUALIFICATION_PROVENANCE\.md""[\s\S]*?\}\s*>\s*""\$PROVENANCE_DOC""",
            RegexOptions.CultureInvariant);
        notesBlockMatch.Success.Should().BeTrue("qualification publish step must generate QUALIFICATION_PROVENANCE.md");

        string tempDir = Path.Combine(Path.GetTempPath(), $"cadence-qual-notes-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string tmpQualification = Path.Combine(tempDir, "tmp_qualification");
        Directory.CreateDirectory(tmpQualification);

        try
        {
            string gatewayRef = "ghcr.io/fderuiter/cadence-gateway@sha256:" + new string('1', 64);
            string kernelRef = "ghcr.io/fderuiter/cadence-kernel-api@sha256:" + new string('2', 64);
            File.WriteAllText(
                Path.Combine(tmpQualification, "GHCR_IMAGE_DIGESTS.txt"),
                $"{gatewayRef}\n{kernelRef}\n");
            File.WriteAllText(
                Path.Combine(tmpQualification, "SHA256SUMS"),
                $"{new string('a', 64)}  GHCR_IMAGE_DIGESTS.txt\n{new string('b', 64)}  RELEASE_ENVELOPE_MANIFEST.json\n");

            var psi = new ProcessStartInfo("bash")
            {
                WorkingDirectory = tempDir,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add("set -euo pipefail\n" + notesBlockMatch.Value);
            psi.Environment["RUNNER_TEMP"] = tempDir;
            psi.Environment["REPO"] = "fderuiter/cadence-clinical";
            psi.Environment["QUALIFICATION_TAG"] = "qualification-v2.4.0";
            psi.Environment["TARGET_RELEASE_TAG"] = "v2.4.0";
            psi.Environment["COMMIT_SHA"] = new string('a', 40);
            psi.Environment["ATTESTATION_ID"] = "att-123";
            psi.Environment["ATTESTATION_URL"] = "https://github.com/fderuiter/cadence-clinical/attestations/123";

            using var proc = Process.Start(psi)
                ?? throw new InvalidOperationException("Failed to start bash for qualification notes dry-run.");
            string stdout = proc.StandardOutput.ReadToEnd();
            string stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit();
            proc.ExitCode.Should().Be(0, $"qualification notes dry-run must succeed: {stdout}{stderr}");

            string notes = File.ReadAllText(Path.Combine(tempDir, "QUALIFICATION_PROVENANCE.md"));
            string commitSha = new string('a', 40);
            string expectedFlags = $"--repo fderuiter/cadence-clinical --signer-workflow \"fderuiter/cadence-clinical/.github/workflows/qualify-release-candidate.yml\" --source-ref \"refs/tags/qualification-v2.4.0\" --source-digest \"{commitSha}\"";

            notes.Should().Contain($"gh attestation verify RELEASE_ENVELOPE_MANIFEST.json {expectedFlags}")
                .And.Contain($"gh attestation verify GHCR_IMAGE_DIGESTS.txt {expectedFlags}")
                .And.Contain($"gh attestation verify oci://{gatewayRef} {expectedFlags}")
                .And.Contain($"gh attestation verify oci://{kernelRef} {expectedFlags}");

            string[] verifyLines = notes
                .Split('\n', StringSplitOptions.TrimEntries)
                .Where(line => line.StartsWith("gh attestation verify ", StringComparison.Ordinal))
                .ToArray();
            verifyLines.Should().HaveCount(4);
            foreach (string verifyLine in verifyLines)
            {
                verifyLine.Should().Contain($"--source-digest \"{commitSha}\"", $"qualification verification command must pin --source-digest: {verifyLine}");
            }
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void ProductionPipeline_ReleaseNotes_PinSignerWorkflowAndSourceRef()
    {
        string repoRoot = FindRepoRoot();
        string prodWorkflow = File.ReadAllText(Path.Combine(repoRoot, ".github", "workflows", "production-pipeline.yml"));

        int publishStepIdx = prodWorkflow.IndexOf("- name: Publish Immutable GitHub Release", StringComparison.Ordinal);
        publishStepIdx.Should().BeGreaterThan(0);
        string publishStep = prodWorkflow[publishStepIdx..];

        Match notesBlockMatch = Regex.Match(
            publishStep,
            @"PROVENANCE_DOC=""\$RUNNER_TEMP/SLSA_PROVENANCE\.md""[\s\S]*?\}\s*>\s*""\$PROVENANCE_DOC""",
            RegexOptions.CultureInvariant);
        notesBlockMatch.Success.Should().BeTrue("production publish step must generate SLSA_PROVENANCE.md");

        string tempDir = Path.Combine(Path.GetTempPath(), $"cadence-prod-notes-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string tmpEtmf = Path.Combine(tempDir, "tmp_etmf");
        Directory.CreateDirectory(tmpEtmf);

        try
        {
            string cliArchive = "cadence-cli-v2.4.0-linux-x64.tar.gz";
            string gatewayRef = "ghcr.io/fderuiter/cadence-gateway@sha256:" + new string('1', 64);
            string kernelRef = "ghcr.io/fderuiter/cadence-kernel-api@sha256:" + new string('2', 64);
            File.WriteAllText(
                Path.Combine(tmpEtmf, "GHCR_IMAGE_DIGESTS.txt"),
                $"{gatewayRef}\n{kernelRef}\n\n");
            File.WriteAllText(
                Path.Combine(tmpEtmf, "SHA256SUMS"),
                string.Join(
                    '\n',
                    $"{new string('a', 64)}  Requirements_Traceability_Matrix.md",
                    $"{new string('b', 64)}  IQ_OQ_PQ_Execution_Report.md",
                    $"{new string('c', 64)}  {cliArchive}",
                    $"{new string('d', 64)}  GHCR_IMAGE_DIGESTS.txt",
                    $"{new string('e', 64)}  RELEASE_ENVELOPE_MANIFEST.json") + "\n");

            var psi = new ProcessStartInfo("bash")
            {
                WorkingDirectory = tempDir,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add("set -euo pipefail\n" + notesBlockMatch.Value);
            psi.Environment["RUNNER_TEMP"] = tempDir;
            psi.Environment["REPO"] = "fderuiter/cadence-clinical";
            psi.Environment["TAG_NAME"] = "v2.4.0";
            psi.Environment["COMMIT_SHA"] = new string('a', 40);
            psi.Environment["CLI_ARCHIVE"] = cliArchive;
            psi.Environment["ATTESTATION_ID"] = "att-456";
            psi.Environment["ATTESTATION_URL"] = "https://github.com/fderuiter/cadence-clinical/attestations/456";

            using var proc = Process.Start(psi)
                ?? throw new InvalidOperationException("Failed to start bash for production release notes dry-run.");
            string stdout = proc.StandardOutput.ReadToEnd();
            string stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit();
            proc.ExitCode.Should().Be(0, $"production release notes dry-run must succeed: {stdout}{stderr}");

            string notes = File.ReadAllText(Path.Combine(tempDir, "SLSA_PROVENANCE.md"));
            string commitSha = new string('a', 40);
            string expectedProductionFlags = $"--repo fderuiter/cadence-clinical --signer-workflow \"fderuiter/cadence-clinical/.github/workflows/production-pipeline.yml\" --source-ref \"refs/tags/v2.4.0\" --source-digest \"{commitSha}\"";
            string expectedQualificationFlags = $"--repo fderuiter/cadence-clinical --signer-workflow \"fderuiter/cadence-clinical/.github/workflows/qualify-release-candidate.yml\" --source-ref \"refs/tags/qualification-v2.4.0\" --source-digest \"{commitSha}\"";

            notes.Should().Contain($"gh attestation verify {cliArchive} {expectedProductionFlags}")
                .And.Contain($"gh attestation verify Requirements_Traceability_Matrix.md {expectedProductionFlags}")
                .And.Contain($"gh attestation verify IQ_OQ_PQ_Execution_Report.md {expectedProductionFlags}")
                .And.Contain($"gh attestation verify GHCR_IMAGE_DIGESTS.txt {expectedProductionFlags}")
                .And.Contain($"gh attestation verify RELEASE_ENVELOPE_MANIFEST.json {expectedProductionFlags}")
                .And.Contain($"gh attestation verify oci://{gatewayRef} {expectedQualificationFlags}")
                .And.Contain($"gh attestation verify oci://{kernelRef} {expectedQualificationFlags}");

            string[] verifyLines = notes
                .Split('\n', StringSplitOptions.TrimEntries)
                .Where(line => line.StartsWith("gh attestation verify ", StringComparison.Ordinal))
                .ToArray();

            verifyLines.Should().HaveCount(7, "five release assets and two promoted OCI images must emit verification commands without blank entries");
            foreach (string verifyLine in verifyLines)
            {
                verifyLine.Should().Contain("--signer-workflow \"", $"verification command must pin --signer-workflow: {verifyLine}")
                    .And.Contain("--source-ref \"", $"verification command must pin --source-ref: {verifyLine}")
                    .And.Contain($"--source-digest \"{commitSha}\"", $"verification command must pin --source-digest: {verifyLine}")
                    .And.NotContain("oci:// ", "empty lines in GHCR_IMAGE_DIGESTS.txt must not emit malformed oci:// commands");
            }
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void ProductionPipeline_RunsPreflightBeforeContainerPromotion_AndPromotesVerifiedDigestsWithoutRebuild()
    {
        string repoRoot = FindRepoRoot();
        string workflow = File.ReadAllText(Path.Combine(repoRoot, ".github", "workflows", "production-pipeline.yml"));

        int preflightIdx = workflow.IndexOf("  preflight-release-envelope:", StringComparison.Ordinal);
        int promoteIdx = workflow.IndexOf("  publish-container-images:", StringComparison.Ordinal);
        int releaseIdx = workflow.IndexOf("  publish-github-release:", StringComparison.Ordinal);

        preflightIdx.Should().BeGreaterThan(0, "production-pipeline.yml must declare preflight-release-envelope");
        promoteIdx.Should().BeGreaterThan(preflightIdx, "preflight-release-envelope must execute before publish-container-images");
        releaseIdx.Should().BeGreaterThan(promoteIdx);

        string preflightBlock = workflow[preflightIdx..promoteIdx];
        preflightBlock.Should().Contain("if: startsWith(github.ref, 'refs/tags/v')")
            .And.Contain("contents: read")
            .And.Contain("attestations: read")
            .And.NotContain("packages: write", "preflight must not hold registry write permissions")
            .And.NotContain("contents: write", "preflight must not hold release write permissions")
            .And.Contain("COMMIT_SHA: ${{ github.sha }}")
            .And.Contain("Missing required release envelope input")
            .And.Contain("gh release view \"$TAG_NAME\" --repo \"$REPO\"")
            .And.Contain("gh release download \"$QUALIFICATION_TAG\"")
            .And.Contain("gh attestation verify \"$QUALIFIED_FILE\"")
            .And.Contain("--signer-workflow \"${REPO}/.github/workflows/qualify-release-candidate.yml\"")
            .And.Contain("--source-ref \"refs/tags/${QUALIFICATION_TAG}\"")
            .And.Contain("--source-digest \"$COMMIT_SHA\"")
            .And.Contain("scripts/release-container-targets.json")
            .And.Contain("promote_matrix:")
            .And.Contain("node scripts/verify-release-envelope.mjs")
            .And.Contain("--owner \"$OWNER_LC\"");

        string promoteBlock = workflow[promoteIdx..releaseIdx];
        promoteBlock.Should().MatchRegex(
                @"needs:\s*\[\s*preflight-release-envelope,\s*release-and-archive,\s*annex11-recovery-rehearsal,?\s*\]")
            .And.Contain("matrix: ${{ fromJson(needs.preflight-release-envelope.outputs.promote_matrix) }}")
            .And.NotContain("docker build ", "publish-container-images must promote qualified digests without rebuilding containers")
            .And.NotContain("docker push ", "publish-container-images must promote via imagetools rather than pushing rebuilt images")
            .And.Contain("COMMIT_SHA: ${{ github.sha }}")
            .And.Contain("QUALIFICATION_TAG=\"qualification-${TAG_NAME}\"")
            .And.Contain("gh attestation verify \"oci://${QUALIFIED_REF}\"")
            .And.Contain("--signer-workflow \"${REPO}/.github/workflows/qualify-release-candidate.yml\"")
            .And.Contain("--source-ref \"refs/tags/${QUALIFICATION_TAG}\"")
            .And.Contain("--source-digest \"$COMMIT_SHA\"")
            .And.Contain("docker buildx imagetools create")
            .And.Contain("docker buildx imagetools inspect")
            .And.Contain("ghcr-digests/ghcr-digest-${TARGET}.txt");
    }

    [Fact]
    public void ProductionPipeline_Preflight_RefusesMismatchedQualificationCommit()
    {
        string repoRoot = FindRepoRoot();
        string qualWorkflow = File.ReadAllText(Path.Combine(repoRoot, ".github", "workflows", "qualify-release-candidate.yml"));
        string prodWorkflow = File.ReadAllText(Path.Combine(repoRoot, ".github", "workflows", "production-pipeline.yml"));

        qualWorkflow.Should().Contain("source_commit: process.env.COMMIT_SHA");
        qualWorkflow.Should().Contain("source_commit: process.env.EXPECTED_SHA");
        prodWorkflow.Should().Contain("source_commit: process.env.COMMIT_SHA");
        prodWorkflow.Should().Contain("source_commit: process.env.EXPECTED_SHA");

        int preflightIdx = prodWorkflow.IndexOf("  preflight-release-envelope:", StringComparison.Ordinal);
        int promoteIdx = prodWorkflow.IndexOf("  publish-container-images:", StringComparison.Ordinal);
        string preflightBlock = prodWorkflow[preflightIdx..promoteIdx];

        Match nodeBlockMatch = Regex.Match(
            preflightBlock,
            @"node <<'NODE'\r?\n(?<script>[\s\S]*?)\r?\n\s*NODE",
            RegexOptions.CultureInvariant);
        nodeBlockMatch.Success.Should().BeTrue("preflight-release-envelope must contain the candidate manifest assembly node block");
        string candidateAssemblyScript = nodeBlockMatch.Groups["script"].Value;

        string tempDir = Path.Combine(Path.GetTempPath(), $"cadence-preflight-commit-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            string qualifiedPath = Path.Combine(tempDir, "qualified.json");
            string candidatePath = Path.Combine(tempDir, "candidate.json");
            string qualifiedCommit = new string('a', 40);
            string mismatchedReleaseCommit = new string('b', 40);

            string[] sixDigests = CreateCanonicalDigests();

            (int ExitCode, string StdOut, string StdErr) RunPreflightCandidateAndVerify(string releaseCommitSha, string owner = "fderuiter")
            {
                var assemblyPsi = new ProcessStartInfo("node")
                {
                    WorkingDirectory = repoRoot,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                };
                assemblyPsi.ArgumentList.Add("-e");
                assemblyPsi.ArgumentList.Add(candidateAssemblyScript);
                assemblyPsi.Environment["OWNER_LC"] = owner;
                assemblyPsi.Environment["QUALIFIED_FILE"] = qualifiedPath;
                assemblyPsi.Environment["CANDIDATE_FILE"] = candidatePath;
                assemblyPsi.Environment["TAG_NAME"] = "v2.4.0";
                assemblyPsi.Environment["COMMIT_SHA"] = releaseCommitSha;
                assemblyPsi.Environment["CONFIG_REVISION_ID"] = "cfg-v2.4.0";
                assemblyPsi.Environment["CONFIG_REVISION_SHA256"] = new string('c', 64);
                assemblyPsi.Environment["RELEASE_PREDECESSOR_VERSION"] = "2.3.0";
                assemblyPsi.Environment["RELEASE_MIN_COMPATIBLE_READER_VERSION"] = "2.3.0";
                assemblyPsi.Environment["RELEASE_MAX_WRITER_VERSION"] = "2.4.0";
                assemblyPsi.Environment["RELEASE_ACCEPTED_STATE_FORMAT"] = "kernel-v2";

                using var assemblyProc = Process.Start(assemblyPsi)
                    ?? throw new InvalidOperationException("Failed to start node for preflight candidate assembly.");
                string assemblyOut = assemblyProc.StandardOutput.ReadToEnd();
                string assemblyErr = assemblyProc.StandardError.ReadToEnd();
                assemblyProc.WaitForExit();
                if (assemblyProc.ExitCode != 0)
                {
                    return (assemblyProc.ExitCode, assemblyOut, assemblyErr);
                }

                return RunNodeVerifier(repoRoot, "--manifest", candidatePath, "--qualified", qualifiedPath, "--owner", owner);
            }

            var qualifiedEnvelope = CreateValidEnvelope(
                sourceCommit: qualifiedCommit,
                imageDigests: sixDigests);
            File.WriteAllText(qualifiedPath, JsonSerializer.Serialize(qualifiedEnvelope));

            var matching = RunPreflightCandidateAndVerify(qualifiedCommit);
            matching.ExitCode.Should().Be(0, $"matching release and qualification commit must pass preflight: {matching.StdErr}");

            var mismatchedOwner = RunPreflightCandidateAndVerify(qualifiedCommit, owner: "unexpected-owner");
            mismatchedOwner.ExitCode.Should().NotBe(0, "preflight must refuse digests outside the repository owner namespace");
            mismatchedOwner.StdErr.Should().Contain("unexpected-owner");

            var mismatched = RunPreflightCandidateAndVerify(mismatchedReleaseCommit);
            mismatched.ExitCode.Should().NotBe(0, "preflight must refuse promotion when v* commit differs from qualification-v* commit");
            mismatched.StdErr.Should().Contain("source_commit");

            var missingPlatformHost = CreateValidEnvelope(
                sourceCommit: qualifiedCommit,
                imageDigests: sixDigests.Where(d => !d.Contains("/cadence-platform-host@", StringComparison.Ordinal)).ToArray());
            File.WriteAllText(qualifiedPath, JsonSerializer.Serialize(missingPlatformHost));
            var missingPlatformHostResult = RunPreflightCandidateAndVerify(qualifiedCommit);
            missingPlatformHostResult.ExitCode.Should().NotBe(0, "preflight must refuse promotion when platform-host is missing");
            missingPlatformHostResult.StdErr.Should().Contain("platform-host");

            var missingBeaconPortal = CreateValidEnvelope(
                sourceCommit: qualifiedCommit,
                imageDigests: sixDigests.Where(d => !d.Contains("/cadence-beacon-portal@", StringComparison.Ordinal)).ToArray());
            File.WriteAllText(qualifiedPath, JsonSerializer.Serialize(missingBeaconPortal));
            var missingBeaconPortalResult = RunPreflightCandidateAndVerify(qualifiedCommit);
            missingBeaconPortalResult.ExitCode.Should().NotBe(0, "preflight must refuse promotion when beacon-portal is missing");
            missingBeaconPortalResult.StdErr.Should().Contain("beacon-portal");

            File.WriteAllText(qualifiedPath, JsonSerializer.Serialize(qualifiedEnvelope));
            qualifiedEnvelope.Remove("source_commit");
            File.WriteAllText(qualifiedPath, JsonSerializer.Serialize(qualifiedEnvelope));
            var missingCommit = RunPreflightCandidateAndVerify(qualifiedCommit);
            missingCommit.ExitCode.Should().NotBe(0, "preflight must refuse qualification manifests missing source_commit");
            missingCommit.StdErr.Should().Contain("source_commit");
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void VersionTagsRuleset_ProtectsBothReleaseAndQualificationTags()
    {
        string repoRoot = FindRepoRoot();
        using JsonDocument protectionDoc = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(repoRoot, ".github", "rulesets", "version_tags.json")));

        protectionDoc.RootElement.GetProperty("name").GetString().Should().Be("version-tags-protection");
        protectionDoc.RootElement.GetProperty("bypass_actors").GetArrayLength()
            .Should().Be(0, "immutability and cryptographic signing rules must apply to all actors with zero bypass");

        string[] protectionIncludes = protectionDoc.RootElement
            .GetProperty("conditions")
            .GetProperty("ref_name")
            .GetProperty("include")
            .EnumerateArray()
            .Select(e => e.GetString() ?? string.Empty)
            .ToArray();

        protectionIncludes.Should().Contain("refs/tags/v*")
            .And.Contain("refs/tags/qualification-v*");

        string[] protectionRuleTypes = protectionDoc.RootElement
            .GetProperty("rules")
            .EnumerateArray()
            .Select(e => e.GetProperty("type").GetString() ?? string.Empty)
            .ToArray();

        protectionRuleTypes.Should().BeEquivalentTo("required_signatures", "deletion", "non_fast_forward");

        using JsonDocument creationDoc = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(repoRoot, ".github", "rulesets", "version_tags_creation.json")));

        creationDoc.RootElement.GetProperty("name").GetString().Should().Be("version-tags-creation-gate");
        JsonElement creationBypassActors = creationDoc.RootElement.GetProperty("bypass_actors");
        creationBypassActors.GetArrayLength().Should().Be(1);
        creationBypassActors[0].GetProperty("actor_id").GetInt64().Should().Be(5);
        creationBypassActors[0].GetProperty("actor_type").GetString().Should().Be("RepositoryRole");
        creationBypassActors[0].GetProperty("bypass_mode").GetString().Should().Be("always");

        string[] creationIncludes = creationDoc.RootElement
            .GetProperty("conditions")
            .GetProperty("ref_name")
            .GetProperty("include")
            .EnumerateArray()
            .Select(e => e.GetString() ?? string.Empty)
            .ToArray();

        creationIncludes.Should().Contain("refs/tags/v*")
            .And.Contain("refs/tags/qualification-v*");

        string[] creationRuleTypes = creationDoc.RootElement
            .GetProperty("rules")
            .EnumerateArray()
            .Select(e => e.GetProperty("type").GetString() ?? string.Empty)
            .ToArray();

        creationRuleTypes.Should().Equal("creation");
    }

    [Fact]
    public void ReleaseWorkflows_GenerateVerifyAndAttestCycloneDxSbomsAndSpdxLicenseCompliance()
    {
        string repoRoot = FindRepoRoot();
        string qualifyWorkflow = File.ReadAllText(Path.Combine(repoRoot, ".github", "workflows", "qualify-release-candidate.yml"));
        string prodWorkflow = File.ReadAllText(Path.Combine(repoRoot, ".github", "workflows", "production-pipeline.yml"));

        qualifyWorkflow.Should().Contain("format: \"cyclonedx\"")
            .And.Contain("sboms/sbom-image-${{ matrix.target }}.cdx.json")
            .And.Contain("uses: actions/attest-sbom@c604332985a26aa8cf1bdc465b92731239ec6b9e # v4.1.0");

        prodWorkflow.Should().Contain("node scripts/run-cli.js check licenses | tee tmp_etmf/LICENSE_COMPLIANCE_REPORT.txt")
            .And.Contain("node scripts/run-cli.js gxp sbom --ecosystem dotnet --output tmp_etmf/sbom-source-dotnet.cdx.json")
            .And.Contain("tmp_etmf/sbom-source-dotnet.cdx.json")
            .And.Contain("tmp_etmf/sbom-source-pnpm.cdx.json")
            .And.Contain("scan-ref: \"pnpm-lock.yaml\"")
            .And.Contain("node scripts/verify-release-envelope.mjs --verify-sboms tmp_etmf --packages-props Directory.Packages.props")
            .And.Contain("--predicate-type https://cyclonedx.org/bom")
            .And.Contain("uses: actions/attest-sbom@c604332985a26aa8cf1bdc465b92731239ec6b9e # v4.1.0");

        prodWorkflow.Should().NotContain(
            "scan-ref: \".\"",
            "production-pipeline.yml must generate the .NET source SBOM via Cadence.Cli from obj/project.assets.json rather than scanning the repo root with Trivy");

        Regex.Matches(
            prodWorkflow,
            @"node scripts/verify-release-envelope\.mjs --verify-sboms tmp_etmf --packages-props Directory\.Packages\.props")
            .Count.Should().BeGreaterThanOrEqualTo(
                2,
                "both release-and-archive and publish-github-release must fail closed on incomplete or contaminated source SBOMs");
    }

    [Fact]
    public void ReleaseWorkflows_NeverAttestAnSbomAgainstAQualificationReport()
    {
        string repoRoot = FindRepoRoot();
        foreach (string workflowName in new[] { "production-pipeline.yml", "qualify-release-candidate.yml" })
        {
            string workflow = File.ReadAllText(Path.Combine(repoRoot, ".github", "workflows", workflowName));
            MatchCollection sbomSteps = Regex.Matches(
                workflow,
                @"uses: actions/attest-sbom@[^\n]*\n\s*with:\n(?<with>(?:\s{10,}[^\n]*\n)+)");

            sbomSteps.Count.Should().BePositive($"{workflowName} attests at least one CycloneDX SBOM");
            foreach (Match step in sbomSteps)
            {
                string withBlock = step.Groups["with"].Value;
                withBlock.Should().NotContain(
                    ".md\"",
                    $"{workflowName} must not bind an SBOM attestation to a markdown report such as the RTM or the IQ/OQ/PQ report; attest it against the release manifest or the image it describes");
            }
        }

        string prodWorkflow = File.ReadAllText(Path.Combine(repoRoot, ".github", "workflows", "production-pipeline.yml"));
        prodWorkflow.Should().NotContain("subject-path: \"tmp_etmf/Requirements_Traceability_Matrix.md\"")
            .And.NotContain("subject-path: \"tmp_etmf/IQ_OQ_PQ_Execution_Report.md\"");
    }
}
