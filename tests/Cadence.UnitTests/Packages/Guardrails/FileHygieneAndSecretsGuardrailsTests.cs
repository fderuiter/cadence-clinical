using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;

using Cadence.Cli.Services;
using Cadence.ToolingCore.Services;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Packages.Guardrails;

[Collection(ProcessEnvironmentMutationCollection.Name)]
public sealed class FileHygieneAndSecretsGuardrailsTests : GuardrailsTestBase
{
    [Fact]
    public void FileHygiene_DetectsTrailingWhitespace_AndMissingFinalNewline_WhileSkippingBinaries()
    {
        Write("clean.txt", "line one\r\nline two\r\n");
        File.WriteAllBytes(Path.Combine(_tempDir, "binary.dat"), [0x00, 0x20, 0x20]);

        FileHygieneValidatorService.ValidateTrailingWhitespace(repoRoot: _tempDir).Should().Be(0);
        FileHygieneValidatorService.ValidateEndOfFileNewline(repoRoot: _tempDir).Should().Be(0);

        Write("trailing.md", "# Heading \n");
        FileHygieneValidatorService.ValidateTrailingWhitespace(["trailing.md"], _tempDir).Should().Be(1);

        Write("no-eof.json", "{ \"ok\": true }");
        FileHygieneValidatorService.ValidateEndOfFileNewline(["no-eof.json"], _tempDir).Should().Be(1);
    }

    [Fact]
    public void SecretsBaselineCleaner_SplitsIntoConfigAndPerUnitShards_AndDeletesLegacyMonolithicBaseline()
    {
        string baselinePath = Write(".secrets.baseline",
            """
            {
              "version": "1.5.0",
              "generated_at": "2026-01-01T00:00:00Z",
              "plugins_used": [{ "name": "PrivateKeyDetector" }],
              "filters_used": [
                {
                  "path": "detect_secrets.filters.regex.should_exclude_file",
                  "pattern": ["pnpm-lock\\.yaml"]
                }
              ],
              "results": {
                "pnpm-lock.yaml": [{ "type": "Hex High Entropy String", "hashed_secret": "abc", "line_number": 10 }],
                "apps/econsent/tests/test_legacy.py": [{ "type": "Secret Keyword", "hashed_secret": "phantom", "line_number": 15 }],
                "apps/web/src/Sample.ts": [{ "type": "Hex High Entropy String", "hashed_secret": "def", "line_number": 42 }],
                "src/RootSample.cs": [{ "type": "Hex High Entropy String", "hashed_secret": "ghi", "line_number": 7 }]
              },
              "exclude": {
                "files": "legacy",
                "lines": null
              }
            }
            """);
        Write("apps/web/src/Sample.ts", "export const token = 'def';\n");
        Write("src/RootSample.cs", "internal static class RootSample {}\n");

        SecretsBaselineCleanerService.CleanSecretsBaseline(baselinePath, _tempDir).Should().Be(0);
        File.Exists(baselinePath).Should().BeFalse("legacy .secrets.baseline must be deleted after splitting into shards");
        File.Exists(Path.Combine(_tempDir, "baselines/secrets/apps/econsent.secrets.baseline.json"))
            .Should().BeFalse("missing repository files must be pruned rather than written to shards");

        string configPath = Path.Combine(_tempDir, SecretsBaselineCleanerService.ConfigFile);
        var parsedConfig = JsonNode.Parse(File.ReadAllText(configPath))!.AsObject();
        parsedConfig.ContainsKey("generated_at").Should().BeFalse();
        parsedConfig.ContainsKey("exclude").Should().BeFalse("detect-secrets v1.5.0 ignores the legacy top-level exclude key");
        parsedConfig.ContainsKey("results").Should().BeFalse("config.json stores shared metadata only");

        var filter = parsedConfig["filters_used"]!.AsArray()
            .Select(n => n!.AsObject())
            .Single(o => o["path"]?.GetValue<string>() == "detect_secrets.filters.regex.should_exclude_file");
        filter["pattern"]!.AsArray().Select(p => p!.GetValue<string>())
            .Should().Equal(SecretsBaselineCleanerService.CanonicalExcludePattern);

        string webShardPath = Path.Combine(_tempDir, "baselines/secrets/apps/web.secrets.baseline.json");
        var webShard = JsonNode.Parse(File.ReadAllText(webShardPath))!.AsObject();
        webShard["results"]!.AsObject()["apps/web/src/Sample.ts"]!.AsArray()[0]!.AsObject().ContainsKey("line_number").Should().BeFalse();

        var rootShard = JsonNode.Parse(File.ReadAllText(Path.Combine(_tempDir, "baselines/secrets/root.secrets.baseline.json")))!.AsObject();
        rootShard["results"]!.AsObject().ContainsKey("pnpm-lock.yaml").Should().BeFalse();
        rootShard["results"]!.AsObject().ContainsKey("src/RootSample.cs").Should().BeTrue();

        SecretsBaselineCleanerService.CleanSecretsBaseline(repoRoot: _tempDir, check: true).Should().Be(0);

        File.Delete(Path.Combine(_tempDir, "apps/web/src/Sample.ts"));
        SecretsBaselineCleanerService.CleanSecretsBaseline(repoRoot: _tempDir, check: true)
            .Should().Be(1, "--check mode must reject baseline shards referencing deleted files");

        SecretsBaselineCleanerService.CleanSecretsBaseline(repoRoot: _tempDir, check: false).Should().Be(0);
        File.Exists(webShardPath).Should().BeFalse("emptied shard must be deleted once its last missing file is pruned");
        SecretsBaselineCleanerService.CleanSecretsBaseline(repoRoot: _tempDir, check: true).Should().Be(0);
    }

    [Fact]
    public void SecurityAuditor_FailsClosedWhenBaselineJsonIsMalformed_AndSucceedsWithoutPythonOrUvOnPath()
    {
        Write(SecretsBaselineCleanerService.ConfigFile, "{ \"version\": \"1.5.0\", \"plugins_used\": [], \"filters_used\": [] }\n");
        Write("baselines/secrets/root.secrets.baseline.json", "{ malformed json");
        string readmePath = Write("README.md", "# Clean\n");

        SecurityAuditorService.AuditSecurity([readmePath], _tempDir)
            .Should().Be(1, "malformed secret baseline shards must fail closed");

        File.Delete(Path.Combine(_tempDir, "baselines/secrets/root.secrets.baseline.json"));

        string emptyPath = Path.Combine(_tempDir, "no-python-no-uv-path");
        Directory.CreateDirectory(emptyPath);
        string? previousPath = Environment.GetEnvironmentVariable("PATH");
        try
        {
            Environment.SetEnvironmentVariable("PATH", emptyPath);
            QualityGates.Find("security")!.Run(new GateContext(_tempDir, ["README.md"], PreCommit: true))
                .Should().BeTrue("pre-commit C# secret scanning must succeed when python and uv are absent from PATH");
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", previousPath);
        }
    }

    [Fact]
    public void SecurityAuditor_BlocksUnbaselinedSecret_AndLeavesShardsUnchanged()
    {
        InitGitRepo();
        string configContent =
            "{\n  \"version\": \"1.5.0\",\n  \"plugins_used\": [\n    {\n      \"name\": \"PrivateKeyDetector\"\n    }\n  ],\n  \"filters_used\": []\n}\n";
        string baselinePath = Write(SecretsBaselineCleanerService.ConfigFile, configContent);
        Write("clean.txt", "nothing sensitive here\n");
        Write("secret.txt", $"{PrivateKeyHeader}\nMIIEvQIBADANBgkqhkiG9w0BAQEFAASCBKcwggSjAgEAAoIBAQC\n");

        SecurityAuditorService.AuditSecurity(["clean.txt"], _tempDir).Should().Be(0);
        File.ReadAllText(baselinePath).Should().Be(configContent);

        SecurityAuditorService.AuditSecurity(["secret.txt"], _tempDir).Should().Be(1);
        File.ReadAllText(baselinePath).Should().Be(configContent);
    }

    [Fact]
    public void SecurityAuditor_ScansTrackedFilesOnCleanMain_AndCoversMultiCommitAndZeroShaPushes()
    {
        InitGitRepo();
        Write(".gitignore", "stub-bin/\n");
        Write(SecretsBaselineCleanerService.ConfigFile,
            "{\n  \"version\": \"1.5.0\",\n  \"plugins_used\": [{ \"name\": \"PrivateKeyDetector\" }],\n  \"filters_used\": []\n}\n");
        Write("apps/leak.txt", $"{PrivateKeyHeader}\nMIIEvQIBADANBgkqhkiG9w0BAQEFAASCBKcwggSjAgEAAoIBAQC\n");
        RunGit("add", ".");
        RunGit("commit", "-q", "-m", "initial main with leaked secret");
        RunGit("update-ref", "refs/remotes/origin/main", "HEAD");

        // Clean main (HEAD == origin/main) must fall back to git ls-files -z instead of scanning 0 files.
        SecurityAuditorService.AuditSecurity(files: null, repoRoot: _tempDir)
            .Should().Be(1, "HEAD == origin/main must scan tracked files rather than exiting 0 with 0 files");

        // Fix main, then create a 2-commit push where Commit 1 leaks a secret and Commit 2 only edits README.md.
        Write("apps/leak.txt", "clean content\n");
        RunGit("add", ".");
        RunGit("commit", "-q", "-m", "clean main");
        RunGit("update-ref", "refs/remotes/origin/main", "HEAD");
        SecurityAuditorService.AuditSecurity(files: null, repoRoot: _tempDir)
            .Should().Be(0);

        string beforeSha = CaptureGit("rev-parse", "HEAD").Trim();
        Write("apps/commit1-secret.txt", $"{PrivateKeyHeader}\nMIIEvQIBADANBgkqhkiG9w0BAQEFAASCBKcwggSjAgEAAoIBAQC\n");
        RunGit("add", ".");
        RunGit("commit", "-q", "-m", "commit 1 adds secret");

        Write("README.md", "# Commit 2 clean doc update\n");
        RunGit("add", ".");
        RunGit("commit", "-q", "-m", "commit 2 clean readme");
        RunGit("tag", "v2.0.0");

        SecurityAuditorService.AuditSecurity(files: null, repoRoot: _tempDir, pushBefore: beforeSha)
            .Should().Be(1, "multi-commit pushBefore..HEAD must catch secrets in earlier pushed commits");
        SecurityAuditorService.AuditSecurity(
                files: null,
                repoRoot: _tempDir,
                pushBefore: "0000000000000000000000000000000000000000")
            .Should().Be(1, "zero-SHA push must fall back to tracked files");
        SecurityAuditorService.AuditSecurity(files: null, repoRoot: _tempDir, pushBefore: "v2.0.0")
            .Should().Be(1, "tag push must fall back to tracked files");
    }

    [Fact]
    public void GetStagedFiles_DuringMergeCommit_ExcludesVerbatimUpstreamFilesAndKeepsMergedEdits()
    {
        InitGitRepo();
        Write("shared.txt", "base\n");
        RunGit("add", ".");
        RunGit("commit", "-q", "-m", "init");

        RunGit("checkout", "-q", "-b", "feature");
        Write("feature-only.txt", "feature\n");
        Write("shared.txt", "feature-change\n");
        RunGit("add", ".");
        RunGit("commit", "-q", "-m", "feature work");

        RunGit("checkout", "-q", "main");
        Write("upstream-only.txt", "upstream\n");
        Write("shared.txt", "upstream-change\n");
        RunGit("add", ".");
        RunGit("commit", "-q", "-m", "upstream work");

        RunGit("checkout", "-q", "feature");
        var psi = new ProcessStartInfo("git")
        {
            WorkingDirectory = _tempDir,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        psi.ArgumentList.Add("merge");
        psi.ArgumentList.Add("--no-commit");
        psi.ArgumentList.Add("main");
        using (var mergeProc = Process.Start(psi)!)
        {
            mergeProc.StandardOutput.ReadToEnd();
            mergeProc.StandardError.ReadToEnd();
            mergeProc.WaitForExit();
        }

        Write("shared.txt", "resolved-both-sides\n");
        RunGit("add", "shared.txt");

        var staged = PreCommitOpenApiService.GetStagedFiles(_tempDir);
        staged.Should().Equal("shared.txt");

        var changedSinceBase = PreCommitOpenApiService.TryGetChangedFilesSinceBase(_tempDir, "main");
        changedSinceBase.Should().Equal("feature-only.txt", "shared.txt");
    }

    [Fact]
    public void CanonicalExcludePattern_ExcludesGeneratedEfMigrationMetadata_WhileScanningMigrationCode()
    {
        SecretsBaselineCleanerService.IsExcludedFile(
            "packages/kernel/src/Cadence.Kernel.Persistence/Migrations/20261120152149_CommercialSubscriptionsAndEntitlements.Designer.cs")
            .Should().BeTrue();
        SecretsBaselineCleanerService.IsExcludedFile(
            "packages/kernel/src/Cadence.Kernel.Persistence/Migrations/idempotent_migration.sql")
            .Should().BeFalse("retired idempotent SQL dumps are no longer excluded from secret scanning");
        SecretsBaselineCleanerService.IsExcludedFile(
            "packages/kernel/src/Cadence.Kernel.Persistence/Migrations/20261120152149_CommercialSubscriptionsAndEntitlements.cs")
            .Should().BeFalse();
        SecretsBaselineCleanerService.IsExcludedFile("apps/web/dist/assets/index.js")
            .Should().BeFalse("ADR-2497 keeps dist/ unexcluded from secret baseline scanning");
    }

    [Fact]
    public void GitIndexReader_StreamsStagedBlobsViaCatFileBatch_WithoutIndexLock_AndMaterializesWorkspace()
    {
        InitGitRepo();
        Write("src/App.cs", "namespace Demo;\npublic static class App { public const int Version = 1; }\n");
        string scriptDiskPath = Write("scripts/run.sh", "#!/bin/sh\necho staged-v1\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(scriptDiskPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        RunGit("add", ".");

        // Mutate working tree and delete script on disk to verify reader serves strictly from the Git index.
        Write("src/App.cs", "namespace Demo;\npublic static class App { public const int Version = 999; }\n");
        File.Delete(scriptDiskPath);

        string workspaceRoot;
        using (var reader = GitIndexReader.TryOpen(_tempDir))
        {
            reader.Should().NotBeNull();
            reader!.HasAuthoritativeIndex.Should().BeTrue();
            File.Exists(Path.Combine(_tempDir, ".git", "index.lock")).Should().BeFalse(
                "GitIndexReader must use --no-optional-locks without acquiring .git/index.lock");

            reader.FileExists("src/App.cs").Should().BeTrue();
            reader.FileExists("scripts/run.sh").Should().BeTrue("deleted working-tree file remains staged in index");
            reader.DirectoryExists("scripts").Should().BeTrue();

            reader.TryReadText("src/App.cs", out string appText).Should().BeTrue();
            appText.Should().Contain("Version = 1").And.NotContain("999");

            reader.TryReadLines("scripts/run.sh", out string[] scriptLines).Should().BeTrue();
            scriptLines.Should().Equal("#!/bin/sh", "echo staged-v1");

            using var workspace = reader.Materialize(["src/App.cs", "scripts/run.sh"], createGitMarker: true);
            workspaceRoot = workspace.RootPath;
            Directory.Exists(Path.Combine(workspaceRoot, ".git")).Should().BeTrue();
            File.ReadAllText(Path.Combine(workspaceRoot, "src", "App.cs")).Should().Contain("Version = 1");
            File.ReadAllText(Path.Combine(workspaceRoot, "scripts", "run.sh")).Should().Contain("staged-v1");
        }

        Directory.Exists(workspaceRoot).Should().BeFalse("StagedBlobWorkspace.Dispose must remove temporary files");
    }

    [Fact]
    public void FileScopedPreCommitGates_BlockStagedViolations_WhenUnstagedWorkingTreeEditsMaskThem()
    {
        InitGitRepo();

        const string baselineJson =
            "{\n  \"version\": \"1.5.0\",\n  \"plugins_used\": [{ \"name\": \"PrivateKeyDetector\" }],\n  \"filters_used\": []\n}\n";
        string dupBody = string.Join("\n", Enumerable.Range(1, 20).Select(i => $"        int item{i} = Calculate({i}, {i + 3});"));
        string boolLiteralExpr = "== " + "true";

        Write(SecretsBaselineCleanerService.ConfigFile, baselineJson);
        Write("baselines/deid/root.baseline.txt", "# header\nREADME.md|dates|0123456789abcdef\n");
        Write("docs/trailing.txt", "staged trailing space   \n");
        Write("docs/no-eof.txt", "staged missing newline");
        Write(".github/workflows/ci.yml",
            "name: \"unterminated\non: push\njobs:\n  build:\n    runs-on: ubuntu-latest\n    steps:\n      - uses: actions/checkout@v4\n");
        Write("config/secret.txt", $"{PrivateKeyHeader}\nMIIEvQIBADANBgkqhkiG9w0BAQEFAASCBKcwggSjAgEAAoIBAQC\n");
        Write("apps/alpha/src/Phi.cs", "namespace Alpha;\npublic static class Phi { public static string Ssn => \"000-12-3456\"; }\n");
        Write("apps/alpha/src/Query.cs", $"namespace Alpha;\npublic static class Query {{ public static bool Bad(bool x) => x {boolLiteralExpr}; }}\n");
        Write("apps/alpha/src/DupOne.cs", $"namespace Alpha;\nclass DupOne {{\n    void Run() {{\n{dupBody}\n    }}\n}}\n");
        Write("apps/beta/src/DupTwo.cs", $"namespace Beta;\nclass DupTwo {{\n    void Go() {{\n{dupBody}\n    }}\n}}\n");
        Write("tmp/forbidden.txt", "staged forbidden path\n");
        string reqDocPath = Write("docs/req.md", "# Requirements\n\nCovers @req:prd-sys-001 and [missing](nope.md).\n");

        RunGit("add", ".");

        // Now overwrite EVERY working-tree file with completely clean content (and delete tmp/forbidden.txt from disk)!
        const string cleanWorkingTreeReqDoc = "# Requirements\n\nCovers @req:PRD-SYS-001 cleanly.\n";
        Write("docs/trailing.txt", "clean working tree\n");
        Write("docs/no-eof.txt", "clean working tree\n");
        Write(".github/workflows/ci.yml",
            "name: CI\non: push\npermissions:\n  contents: read\njobs:\n  build:\n    runs-on: ubuntu-latest\n    steps:\n      - uses: actions/checkout@3d3c42e5aac5ba805825da76410c181273ba90b1 # v7\n        with:\n          persist-credentials: false\n");
        Write("config/secret.txt", "clean placeholder\n");
        Write("apps/alpha/src/Phi.cs", "namespace Alpha;\npublic static class Phi { public static string Safe => \"ok\"; }\n");
        Write("apps/alpha/src/Query.cs", "namespace Alpha;\npublic static class Query { public static bool Ok(bool x) => x; }\n");
        Write("apps/alpha/src/DupOne.cs", "namespace Alpha;\nclass DupOne { }\n");
        Write("apps/beta/src/DupTwo.cs", "namespace Beta;\nclass DupTwo { }\n");
        Write("docs/req.md", cleanWorkingTreeReqDoc);
        File.Delete(Path.Combine(_tempDir, "tmp", "forbidden.txt"));
        Directory.Delete(Path.Combine(_tempDir, "tmp"));

        string[] stagedFiles = [.. PreCommitOpenApiService.GetStagedFiles(_tempDir)];
        using var reader = GitIndexReader.TryOpen(_tempDir);
        reader.Should().NotBeNull();
        var ctx = new GateContext(_tempDir, stagedFiles, PreCommit: true, IndexReader: reader);

        QualityGates.Find("trailing-whitespace")!.Run(ctx).Should().BeFalse();
        QualityGates.Find("end-of-file")!.Run(ctx).Should().BeFalse();
        QualityGates.Find("yaml")!.Run(ctx).Should().BeFalse();
        QualityGates.Find("workflow-security")!.Run(ctx).Should().BeFalse();
        QualityGates.Find("security")!.Run(ctx).Should().BeFalse();
        QualityGates.Find("detect-secrets")!.Run(ctx).Should().BeFalse("detect-secrets alias must inspect staged blobs via SecurityAuditorService");
        QualityGates.Find("deid")!.Run(ctx).Should().BeFalse();
        QualityGates.Find("query-linter")!.Run(ctx).Should().BeFalse();
        QualityGates.Find("duplication")!.Run(ctx).Should().BeFalse();
        QualityGates.Find("path-patterns")!.Run(ctx).Should().BeFalse();
        QualityGates.Find("markdown")!.Run(ctx).Should().BeFalse();
        QualityGates.Find("sanitizer")!.Run(ctx).Should().BeFalse();

        File.ReadAllText(reqDocPath).Should().Be(cleanWorkingTreeReqDoc,
            "sanitizer in pre-commit mode must report lowercase requirement tags without mutating working-tree Markdown");
    }

    [Fact]
    public void DeletionOnlyAndCleanMergeCommits_PreserveEmptyTargetFiles_AndLeaveUnstagedDocsUntouched()
    {
        InitGitRepo();
        Write("obsolete.txt", "delete me\n");
        string guidePath = Write("docs/guide.md", "# Guide\n\nClean committed doc.\n");
        RunGit("add", ".");
        RunGit("commit", "-q", "-m", "initial");

        // Create an upstream branch commit for a clean merge test later.
        RunGit("checkout", "-q", "-b", "upstream");
        Write("upstream-note.txt", "from upstream\n");
        RunGit("add", "upstream-note.txt");
        RunGit("commit", "-q", "-m", "upstream addition");

        // Back on main: stage only a deletion (`git rm`), while leaving unstaged lowercase @req tag in docs/guide.md.
        RunGit("checkout", "-q", "main");
        RunGit("rm", "-q", "obsolete.txt");
        const string dirtyUnstagedDoc = "# Guide\n\nUnstaged draft tag @req:prd-sys-001   \n";
        File.WriteAllText(guidePath, dirtyUnstagedDoc);

        PreCommitOpenApiService.GetStagedFiles(_tempDir).Should().BeEmpty();
        QualityGateOrchestrator.RunQualityGates(gateName: "sanitizer", preCommit: true, repoRoot: _tempDir).Should().Be(0);
        QualityGateOrchestrator.RunQualityGates(gateName: "path-patterns", preCommit: true, repoRoot: _tempDir).Should().Be(0);
        QualityGateOrchestrator.RunQualityGates(gateName: "markdown", preCommit: true, repoRoot: _tempDir).Should().Be(0);
        File.ReadAllText(guidePath).Should().Be(dirtyUnstagedDoc,
            "git rm commits must not scan or rewrite unstaged docs/**/*.md files");

        // Commit the deletion and start a clean --no-commit merge (`MERGE_HEAD` with only verbatim upstream changes).
        File.WriteAllText(guidePath, "# Guide\n\nClean committed doc.\n");
        RunGit("commit", "-q", "-m", "remove obsolete");
        RunGit("merge", "--no-commit", "--no-ff", "upstream");
        File.Exists(Path.Combine(_tempDir, ".git", "MERGE_HEAD")).Should().BeTrue();

        File.WriteAllText(guidePath, dirtyUnstagedDoc);
        PreCommitOpenApiService.GetStagedFiles(_tempDir).Should().BeEmpty();
        QualityGateOrchestrator.RunQualityGates(gateName: "sanitizer", preCommit: true, repoRoot: _tempDir).Should().Be(0);
        QualityGateOrchestrator.RunQualityGates(gateName: "trailing-whitespace", preCommit: true, repoRoot: _tempDir).Should().Be(0);
        File.ReadAllText(guidePath).Should().Be(dirtyUnstagedDoc,
            "clean merge commits must treat empty staged file list as a no-op and leave unstaged docs untouched");
    }

    [Fact]
    public void SecretsBaselineCleaner_CheckMode_DetectsUnnormalizedBaselineWithoutMutatingDisk()
    {
        const string unnormalized =
            """
            {
              "version": "1.5.0",
              "generated_at": "2026-01-01T00:00:00Z",
              "plugins_used": [{ "name": "PrivateKeyDetector" }],
              "filters_used": [],
              "results": {
                "src/Sample.cs": [{ "type": "Hex High Entropy String", "hashed_secret": "def", "line_number": 42 }]
              }
            }
            """;
        Write("src/Sample.cs", "internal static class Sample {}\n");
        string baselinePath = Write(".secrets.baseline", unnormalized);

        SecretsBaselineCleanerService.CleanSecretsBaseline(baselinePath, _tempDir, check: true).Should().Be(1);
        File.ReadAllText(baselinePath).Should().Be(unnormalized, "--check mode must never write to .secrets.baseline");

        SecretsBaselineCleanerService.CleanSecretsBaseline(baselinePath, _tempDir, check: false).Should().Be(0);
        SecretsBaselineCleanerService.CleanSecretsBaseline(baselinePath, _tempDir, check: true).Should().Be(0);
    }

    [Fact]
    public void SecurityAuditor_ScansLargeFileBatchesWithoutMutatingCommittedBaseline()
    {
        InitGitRepo();
        const string baselineJson =
            """
            {
              "version": "1.5.0",
              "plugins_used": [{ "name": "PrivateKeyDetector" }],
              "filters_used": [],
              "results": {}
            }
            """;
        string baselinePath = Write(".secrets.baseline", baselineJson);
        SecretsBaselineCleanerService.CleanSecretsBaseline(baselinePath, _tempDir, check: false).Should().Be(0);
        string configPath = Path.Combine(_tempDir, SecretsBaselineCleanerService.ConfigFile);
        string committedConfig = File.ReadAllText(configPath);

        string[] files = new string[215];
        for (int i = 0; i < files.Length; i++)
        {
            string rel = $"src/batch_item_{i:D3}.txt";
            Write(rel, $"safe content {i}\n");
            files[i] = rel;
        }

        SecurityAuditorService.AuditSecurity(files, _tempDir)
            .Should().Be(0, "215 clean files must pass without mutating committed baselines");
        File.ReadAllText(configPath).Should().Be(committedConfig, "committed baselines/secrets/config.json must never be mutated");

        Write("src/batch_item_205.txt", $"{PrivateKeyHeader}\nMIIB\n");
        SecurityAuditorService.AuditSecurity(files, _tempDir)
            .Should().Be(1, "an unbaselined secret in any file must fail closed");
        File.ReadAllText(configPath).Should().Be(committedConfig);
    }

    [Fact]
    public void ConcurrentShardPaydowns_AcrossAssembliesRuleAreasDeidUnitsAndSecretsUnits_MergeCleanlyViaGitMergeFileAndMergeTree()
    {
        InitGitRepo();

        // Seed initial per-owner shards across all four baseline gates with zero .gitattributes merge drivers.
        Write("tests/Cadence.ArchitectureTests/ArchitectureBaselines/kernel-boundaries/Cadence.Apps.Execution.baseline.txt",
            "# boundary\nK-MOD-1|Cadence.Apps.Execution|ExecEntity.StudyId\nK-XS-1|Cadence.Apps.Execution|ExecDto.StudyId\n");
        Write("tests/Cadence.ArchitectureTests/ArchitectureBaselines/kernel-boundaries/Cadence.Apps.Ctms.baseline.txt",
            "# boundary\nK-MOD-1|Cadence.Apps.Ctms|CtmsEntity.SiteId\n");
        Write("tests/Cadence.ArchitectureTests/ArchitectureBaselines/kernel-rule-coverage/MOD.baseline.txt",
            "# coverage\nK-MOD-2\nK-MOD-3\n");
        Write("tests/Cadence.ArchitectureTests/ArchitectureBaselines/kernel-rule-coverage/SIM.baseline.txt",
            "# coverage\nK-SIM-1\n");
        Write("baselines/deid/apps/web.baseline.txt",
            "# deid\napps/web/src/View.vue|dates|0011223344556677\napps/web/src/Store.ts|dates|8899aabbccddeeff\n");
        Write("baselines/deid/packages/ui.baseline.txt",
            "# deid\npackages/ui/src/Badge.vue|dates|fedcba9876543210\n");
        Write(SecretsBaselineCleanerService.ConfigFile,
            "{\n  \"version\": \"1.5.0\",\n  \"plugins_used\": [],\n  \"filters_used\": []\n}\n");
        Write("baselines/secrets/apps/execution.secrets.baseline.json",
            "{\n  \"results\": {\n    \"apps/execution/src/Auth.cs\": [\n      {\n        \"hashed_secret\": \"aaa\",\n        \"type\": \"Secret Keyword\"\n      },\n      {\n        \"hashed_secret\": \"bbb\",\n        \"type\": \"Secret Keyword\"\n      }\n    ]\n  }\n}\n");
        Write("baselines/secrets/packages/auth.secrets.baseline.json",
            "{\n  \"results\": {\n    \"packages/auth/src/Jwt.cs\": [\n      {\n        \"hashed_secret\": \"ccc\",\n        \"type\": \"Secret Keyword\"\n      }\n    ]\n  }\n}\n");

        RunGit("add", ".");
        RunGit("commit", "-q", "-m", "seed sharded baselines");

        // Verify git merge-file directly on disjoint shard updates vs base (Branch A updates its shards while Branch B leaves them at base, and vice versa).
        string mergeSimDir = Path.Combine(_tempDir, "merge-file-sim");
        Directory.CreateDirectory(mergeSimDir);
        string baseFile = Path.Combine(mergeSimDir, "base.txt");
        string oursFile = Path.Combine(mergeSimDir, "ours.txt");
        string theirsFile = Path.Combine(mergeSimDir, "theirs.txt");
        File.WriteAllText(baseFile, "# boundary\nK-MOD-1|Cadence.Apps.Execution|ExecEntity.StudyId\nK-XS-1|Cadence.Apps.Execution|ExecDto.StudyId\n");
        File.WriteAllText(oursFile, "# boundary\nK-XS-1|Cadence.Apps.Execution|ExecDto.StudyId\n");
        File.WriteAllText(theirsFile, File.ReadAllText(baseFile));
        RunGit("merge-file", "-p", oursFile, baseFile, theirsFile);
        Directory.Delete(mergeSimDir, recursive: true);

        // Branch A pays down Execution boundary, MOD rule, apps/web DEID, and apps/execution secret.
        RunGit("checkout", "-q", "-b", "branch-a");
        Write("tests/Cadence.ArchitectureTests/ArchitectureBaselines/kernel-boundaries/Cadence.Apps.Execution.baseline.txt",
            "# boundary\nK-XS-1|Cadence.Apps.Execution|ExecDto.StudyId\n");
        Write("tests/Cadence.ArchitectureTests/ArchitectureBaselines/kernel-rule-coverage/MOD.baseline.txt",
            "# coverage\nK-MOD-3\n");
        Write("baselines/deid/apps/web.baseline.txt",
            "# deid\napps/web/src/Store.ts|dates|8899aabbccddeeff\n");
        Write("baselines/secrets/apps/execution.secrets.baseline.json",
            "{\n  \"results\": {\n    \"apps/execution/src/Auth.cs\": [\n      {\n        \"hashed_secret\": \"bbb\",\n        \"type\": \"Secret Keyword\"\n      }\n    ]\n  }\n}\n");
        RunGit("add", "-A");
        RunGit("commit", "-q", "-m", "branch A paydown");

        // Branch B concurrently deletes empty Ctms boundary shard, SIM rule shard, packages/ui DEID shard, and packages/auth secret shard!
        RunGit("checkout", "-q", "main");
        RunGit("checkout", "-q", "-b", "branch-b");
        File.Delete(Path.Combine(_tempDir, "tests/Cadence.ArchitectureTests/ArchitectureBaselines/kernel-boundaries/Cadence.Apps.Ctms.baseline.txt"));
        File.Delete(Path.Combine(_tempDir, "tests/Cadence.ArchitectureTests/ArchitectureBaselines/kernel-rule-coverage/SIM.baseline.txt"));
        File.Delete(Path.Combine(_tempDir, "baselines/deid/packages/ui.baseline.txt"));
        File.Delete(Path.Combine(_tempDir, "baselines/secrets/packages/auth.secrets.baseline.json"));
        RunGit("add", "-A");
        RunGit("commit", "-q", "-m", "branch B paydown");

        // Merge Branch A and Branch B with standard Git 3-way merge (zero custom merge drivers): must succeed with exit code 0!
        var mergeResult = GitRevisionScopeService.PreviewMergeTree(_tempDir, "branch-a");
        mergeResult.Succeeded.Should().BeTrue();
        mergeResult.HasConflicts.Should().BeFalse();
        mergeResult.ConflictingFiles.Should().BeEmpty();
    }
}
