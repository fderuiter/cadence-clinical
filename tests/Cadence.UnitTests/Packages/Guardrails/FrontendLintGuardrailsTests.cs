using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Cadence.Cli.Services;
using Cadence.ToolingCore.Services;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Packages.Guardrails;

[Collection(ProcessEnvironmentMutationCollection.Name)]
public sealed class FrontendLintGuardrailsTests : GuardrailsTestBase
{
    [Fact]
    public void FrontendQualityGates_FailClosedWhenWorkspaceDependenciesMissing()
    {
        Write("apps/web/src/sample.ts", "export const x = 1;\n");

        FrontendQualityGateService.CheckPrettier(_tempDir, ["apps/web/src/sample.ts"], preCommit: true).Should().Be(1);
        FrontendQualityGateService.CheckEslint(_tempDir, ["apps/web/src/sample.ts"], preCommit: true).Should().Be(1);
        FrontendQualityGateService.CheckTypecheck(_tempDir, ["apps/web/src/sample.ts"], preCommit: true).Should().Be(1);
    }

    [Fact]
    public void FrontendQualityGates_SkipEmptyTargetListWithoutFailingClosed()
    {
        FrontendQualityGateService.CheckPrettier(_tempDir, [], preCommit: true).Should().Be(0);
        FrontendQualityGateService.CheckEslint(_tempDir, [], preCommit: true).Should().Be(0);
        FrontendQualityGateService.CheckTypecheck(_tempDir, [], preCommit: true).Should().Be(0);
    }

    [Fact]
    public void CheckEslint_UnscopedRun_LintsAllTrackedJsTsVueAndMjsFilesViaRootConfig_AndRunsDuplicateIdentifierCheck()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        InitGitRepo();
        Directory.CreateDirectory(Path.Combine(_tempDir, "node_modules"));
        Write("eslint.config.mjs", "export default [];\n");
        Write(".claude/skills/run-cadence/driver.mjs", "export const ok = true;\n");
        Write("packages/usdm-schemas/src/index.ts", "export const version = 4;\n");
        Write("apps/web/src/stores/demo/clinicalEcrf.ts", "export const store = 1;\n");
        string dupLog = Path.Combine(_tempDir, "dup-check.log");
        Write("scripts/check_duplicate_identifiers.js", $"require('node:fs').writeFileSync({System.Text.Json.JsonSerializer.Serialize(dupLog)}, 'checked');\n");
        Write("docs/README.md", "# Ignored by EslintExtensions\n");
        RunGit("add", ".");
        RunGit("commit", "-q", "-m", "seed tracked files");

        // Untracked scratch JS file should not be swept when git ls-files succeeds.
        Write("untracked-scratch.js", "BROKEN_ESLINT_MARKER\n");

        string binDir = Path.Combine(_tempDir, "pnpm-stub-bin");
        Directory.CreateDirectory(binDir);
        string argsCapture = Path.Combine(_tempDir, "pnpm-eslint-args.txt");
        string pnpmStub = Path.Combine(binDir, "pnpm");
        File.WriteAllText(
            pnpmStub,
            "#!/bin/sh\n" +
            "if [ \"${1:-}\" = \"--version\" ]; then echo '10.34.6'; exit 0; fi\n" +
            $"printf '%s\\n' \"$*\" >> '{argsCapture}'\n" +
            "for arg in \"$@\"; do\n" +
            "  if [ -f \"$arg\" ] && grep -q 'BROKEN_ESLINT_MARKER' \"$arg\" 2>/dev/null; then exit 1; fi\n" +
            "done\n" +
            "exit 0\n");
        File.SetUnixFileMode(pnpmStub, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        string systemPath = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        var stubEnv = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["PATH"] = string.IsNullOrEmpty(systemPath) ? binDir : $"{binDir}{Path.PathSeparator}{systemPath}",
        };

        FrontendQualityGateService.CheckEslint(_tempDir, getEnvironmentVariable: k => stubEnv.GetValueOrDefault(k))
            .Should().Be(0);

        File.Exists(dupLog).Should().BeTrue("unscoped CheckEslint must run check_duplicate_identifiers.js when clinicalEcrf.ts is tracked");
        string captured = File.ReadAllText(argsCapture);
        captured.Should().StartWith("exec eslint --no-warn-ignored --max-warnings 0 -- ");
        captured.Should().NotContain("-r lint");
        captured.Should().Contain(".claude/skills/run-cadence/driver.mjs");
        captured.Should().Contain("eslint.config.mjs");
        captured.Should().Contain("packages/usdm-schemas/src/index.ts");
        captured.Should().Contain("apps/web/src/stores/demo/clinicalEcrf.ts");
        captured.Should().NotContain("untracked-scratch.js");
        captured.Should().NotContain("docs/README.md");

        Write(".claude/skills/run-cadence/driver.mjs", "BROKEN_ESLINT_MARKER\n");
        FrontendQualityGateService.CheckEslint(_tempDir, getEnvironmentVariable: k => stubEnv.GetValueOrDefault(k))
            .Should().Be(1, "unscoped CheckEslint must fail when a tracked root/skill .mjs file has an ESLint error");
    }

    [Fact]
    public void FrontendEslintGate_ValidatesDuplicateIdentifiersInStagedClinicalEcrfSlice()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string realRepoRoot = QualityGateOrchestrator.FindRepoRoot();
        string realScript = Path.Combine(realRepoRoot, "scripts", "check_duplicate_identifiers.js");
        Write("scripts/check_duplicate_identifiers.js", File.ReadAllText(realScript));
        string realNodeModules = Path.Combine(realRepoRoot, "node_modules");
        string symlinkNodeModules = Path.Combine(_tempDir, "node_modules");
        bool createdSymlink = Directory.Exists(realNodeModules);
        if (createdSymlink)
        {
            Directory.CreateSymbolicLink(symlinkNodeModules, realNodeModules);
        }
        else
        {
            Directory.CreateDirectory(symlinkNodeModules);
        }

        Directory.CreateDirectory(Path.Combine(_tempDir, "apps", "web"));

        string stubBin = Path.Combine(_tempDir, "pnpm-stub-bin");
        Directory.CreateDirectory(stubBin);
        string pnpmStub = Path.Combine(stubBin, "pnpm");
        File.WriteAllText(
            pnpmStub,
            "#!/bin/sh\ncase \" $* \" in\n  *\" --stdin \"*) cat >/dev/null || true ;;\nesac\nexit 0\n");
        File.SetUnixFileMode(pnpmStub, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        InitGitRepo();
        const string slicePath = "apps/web/src/stores/demo/clinicalEcrf.ts";
        const string cleanSlice =
            """
            export function createClinicalEcrfState() {
              return {
                ecrfFields: [
                  { id: "vssbp", label: "Systolic BP", type: "number" },
                  { id: "vsdbp", label: "Diastolic BP", type: "number" },
                ],
              };
            }
            """;
        const string duplicateSlice =
            """
            export function createClinicalEcrfState() {
              return {
                ecrfFields: [
                  { id: "vssbp", label: "Systolic BP", type: "number" },
                  { id: "vssbp", label: "Duplicate Systolic BP", type: "number" },
                ],
              };
            }
            """;

        string? originalPath = Environment.GetEnvironmentVariable("PATH");
        try
        {
            Environment.SetEnvironmentVariable("PATH", $"{stubBin}{Path.PathSeparator}/tmp/bin{Path.PathSeparator}{originalPath}");

            Write(slicePath, cleanSlice);
            RunGit("add", slicePath);
            FrontendQualityGateService.CheckEslint(_tempDir, targetFiles: null, preCommit: true).Should().Be(0);

            Write(slicePath, duplicateSlice);
            RunGit("add", slicePath);
            // Even when the working tree looks clean, the staged git index duplicate must fail closed.
            Write(slicePath, cleanSlice);
            FrontendQualityGateService.CheckEslint(_tempDir, targetFiles: null, preCommit: true).Should().Be(1);
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", originalPath);
            if (Directory.Exists(symlinkNodeModules))
            {
                Directory.Delete(symlinkNodeModules, recursive: false);
            }
        }
    }

    [Fact]
    public void FrontendEslintGate_BuildsZeroMaxWarningsArguments_ForStdinBatchAndWorkspaceModes()
    {
        var stdinArgs = FrontendQualityGateService.BuildEslintArgs(["--stdin", "--stdin-filename", "apps/web/src/App.vue"]);
        stdinArgs.Should().Equal(
            "exec",
            "eslint",
            "--no-warn-ignored",
            "--max-warnings",
            "0",
            "--stdin",
            "--stdin-filename",
            "apps/web/src/App.vue");

        var batchArgs = FrontendQualityGateService.BuildEslintArgs(["--", "apps/web/src/App.vue"]);
        batchArgs.Should().Equal(
            "exec",
            "eslint",
            "--no-warn-ignored",
            "--max-warnings",
            "0",
            "--",
            "apps/web/src/App.vue");

        var workspaceArgs = FrontendQualityGateService.BuildEslintArgs(["."]);
        workspaceArgs.Should().Equal(
            "exec",
            "eslint",
            "--no-warn-ignored",
            "--max-warnings",
            "0",
            ".");
    }

    [Fact]
    public void FrontendEslintGate_IncludesCssExtension_AndRoutesStagedCssThroughPreCommitStdinLinting()
    {
        FrontendQualityGateService.SupportedEslintExtensions.Should().Contain(".css");

        if (OperatingSystem.IsWindows())
        {
            return;
        }

        InitGitRepo();
        Directory.CreateDirectory(Path.Combine(_tempDir, "node_modules"));
        string cleanCss = Write("apps/web/src/style.css", ".app-shell { color: var(--text-main); }\n");
        _ = cleanCss;
        RunGit("add", "apps/web/src/style.css");

        string logFile = Path.Combine(_tempDir, "pnpm-eslint-invocations.log");
        string stubBinDir = Path.Combine(_tempDir, "eslint-pnpm-bin");
        Directory.CreateDirectory(stubBinDir);
        string pnpmStub = Path.Combine(stubBinDir, "pnpm");
        WriteExecutable(
            pnpmStub,
            "#!/bin/sh\n" +
            "set -eu\n" +
            "if [ \"${1:-}\" = \"--version\" ]; then\n" +
            "    echo \"10.28.2\"\n" +
            "    exit 0\n" +
            "fi\n" +
            $"printf '%s\\n' \"$*\" >> \"{logFile}\"\n" +
            "stdin_body=$(cat)\n" +
            "case \"$stdin_body\" in\n" +
            "    *\"#ff0000\"*)\n" +
            "        echo \"error Hardcoded color literal '#ff0000' is prohibited\" >&2\n" +
            "        exit 1\n" +
            "        ;;\n" +
            "esac\n" +
            "exit 0\n");

        string? originalPath = Environment.GetEnvironmentVariable("PATH");
        try
        {
            Environment.SetEnvironmentVariable(
                "PATH",
                string.IsNullOrEmpty(originalPath) ? stubBinDir : $"{stubBinDir}{Path.PathSeparator}{originalPath}");

            FrontendQualityGateService.CheckEslint(_tempDir, targetFiles: null, preCommit: true)
                .Should().Be(0, "staged token-clean .css files must pass ESLint stdin pre-commit validation");

            File.ReadAllText(logFile).Should().Contain(
                "exec eslint --no-warn-ignored --max-warnings 0 --stdin --stdin-filename apps/web/src/style.css");

            Write("apps/web/src/style.css", ".app-shell { color: #ff0000; }\n");
            RunGit("add", "apps/web/src/style.css");

            FrontendQualityGateService.CheckEslint(_tempDir, targetFiles: null, preCommit: true)
                .Should().Be(1, "staged .css files with hardcoded color literals must fail closed in pre-commit mode");
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", originalPath);
        }
    }

    [Fact]
    public void FrontendGates_IncludeMtsAndCtsExtensions_AndRouteStagedDmtsAndVitePressCssInPreCommitMode()
    {
        FrontendQualityGateService.SupportedPrettierExtensions.Should().Contain([".mts", ".cts"]);
        FrontendQualityGateService.SupportedEslintExtensions.Should().Contain([".mts", ".cts", ".css"]);
        FrontendQualityGateService.SupportedTypecheckExtensions.Should().Contain([".mts", ".cts"]);

        if (OperatingSystem.IsWindows())
        {
            return;
        }

        InitGitRepo();
        Directory.CreateDirectory(Path.Combine(_tempDir, "node_modules"));
        Write(
            "scripts/playwright-chromium-launcher.d.mts",
            "export declare function resolveChromiumLaunchOptions(): Record<string, unknown>;\n");
        Write(
            "scripts/helper.cts",
            "export const retries: number = 2;\n");
        Write(
            "docs/.vitepress/theme/custom.css",
            ":root { --vp-layout-top-height: 0px; }\n.mermaid-btn:hover:not(:disabled) { color: var(--vp-c-bg); }\n");
        RunGit(
            "add",
            "scripts/playwright-chromium-launcher.d.mts",
            "scripts/helper.cts",
            "docs/.vitepress/theme/custom.css");

        string logFile = Path.Combine(_tempDir, "pnpm-mts-cts-invocations.log");
        string stubBinDir = Path.Combine(_tempDir, "mts-cts-pnpm-bin");
        Directory.CreateDirectory(stubBinDir);
        string pnpmStub = Path.Combine(stubBinDir, "pnpm");
        WriteExecutable(
            pnpmStub,
            "#!/bin/sh\n" +
            "set -eu\n" +
            "if [ \"${1:-}\" = \"--version\" ]; then\n" +
            "    echo \"10.34.6\"\n" +
            "    exit 0\n" +
            "fi\n" +
            $"printf '%s\\n' \"$*\" >> \"{logFile}\"\n" +
            "if [ \"${1:-}\" = \"exec\" ]; then\n" +
            "    cat >/dev/null\n" +
            "fi\n" +
            "exit 0\n");

        string? originalPath = Environment.GetEnvironmentVariable("PATH");
        try
        {
            Environment.SetEnvironmentVariable(
                "PATH",
                string.IsNullOrEmpty(originalPath) ? stubBinDir : $"{stubBinDir}{Path.PathSeparator}{originalPath}");

            FrontendQualityGateService.CheckPrettier(_tempDir, targetFiles: null, preCommit: true)
                .Should().Be(0);
            FrontendQualityGateService.CheckEslint(_tempDir, targetFiles: null, preCommit: true)
                .Should().Be(0);
            FrontendQualityGateService.CheckTypecheck(_tempDir, targetFiles: null, preCommit: true)
                .Should().Be(0);

            string invocations = File.ReadAllText(logFile);
            invocations.Should().Contain("--stdin-filepath scripts/playwright-chromium-launcher.d.mts");
            invocations.Should().Contain("--stdin-filepath scripts/helper.cts");
            invocations.Should().Contain("--stdin-filename scripts/playwright-chromium-launcher.d.mts");
            invocations.Should().Contain("--stdin-filename scripts/helper.cts");
            invocations.Should().Contain("--stdin-filename docs/.vitepress/theme/custom.css");
            invocations.Should().Contain("-r typecheck");
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", originalPath);
        }
    }
}
