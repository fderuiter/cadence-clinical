using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;

using Cadence.Cli.Services;
using Cadence.ToolingCore.Services;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Packages.Guardrails;

public sealed class SetupAndLauncherGuardrailsTests : GuardrailsTestBase
{
    [Fact]
    public void PosixProcessLauncher_ExecutesShebangLessScriptsViaShFallback()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string shimPath = Path.Combine(_tempDir, "pnpm-shim-no-shebang");
        File.WriteAllText(shimPath, "printf '%s:%s' \"$1\" \"$TEST_TOKEN\"\n");
        File.SetUnixFileMode(shimPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        var psi = new ProcessStartInfo(shimPath)
        {
            WorkingDirectory = _tempDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add("--version");
        psi.Environment["TEST_TOKEN"] = "10.28.2";

        using var process = PosixProcessLauncher.Start(psi);
        process.Should().NotBeNull();
        string stdout = process!.StandardOutput.ReadToEnd();
        string stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();

        process.ExitCode.Should().Be(0, stderr);
        stdout.Should().Be("--version:10.28.2");
    }

    [Fact]
    public void PreCommitHook_FailsClosedWhenNodeOrDotnetMissingFromPath()
    {
        if (OperatingSystem.IsWindows() || !File.Exists("/bin/sh"))
        {
            return;
        }

        string hookPath = Path.Combine(QualityGateOrchestrator.FindRepoRoot(), ".githooks", "pre-commit");
        string emptyBin = Path.Combine(_tempDir, "empty-bin");
        string isolatedHome = Path.Combine(_tempDir, "isolated-home");
        Directory.CreateDirectory(emptyBin);
        Directory.CreateDirectory(isolatedHome);

        (int noNodeExit, string noNodeErr) = RunHook(hookPath, emptyBin, isolatedHome);
        noNodeExit.Should().Be(1);
        noNodeErr.Should().Contain("node");

        string fakeNode = Path.Combine(emptyBin, "node");
        File.WriteAllText(fakeNode, "#!/bin/sh\nexit 0\n");
        File.SetUnixFileMode(fakeNode, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        (int noDotnetExit, string noDotnetErr) = RunHook(hookPath, emptyBin, isolatedHome);
        noDotnetExit.Should().Be(1);
        noDotnetErr.Should().Contain("dotnet");
    }

    [Fact]
    public void MsBuildPreCommitGates_IgnoreUnrelatedUntrackedCsharpFiles_AndRejectOverlappingProjectClosureEdits()
    {
        InitGitRepo();

        const string rootBuildProps =
            "<Project>\n  <PropertyGroup>\n    <TargetFramework>net11.0</TargetFramework>\n    <ImplicitUsings>enable</ImplicitUsings>\n    <Nullable>enable</Nullable>\n  </PropertyGroup>\n</Project>\n";
        const string coreEntityV1 = "namespace Core;\n\npublic abstract class BaseEntity\n{\n    public int Id { get; set; }\n}\n";
        const string openApiSpecJson =
            "{\n  \"openapi\": \"3.0.1\",\n  \"info\": { \"title\": \"eISF API\", \"version\": \"v1\" },\n  \"paths\": {\n    \"/api/v1/forms\": {\n      \"get\": {\n        \"summary\": \"Lists forms\",\n        \"responses\": { \"200\": { \"description\": \"OK\" } }\n      }\n    }\n  }\n}\n";
        const string schemaDocMd = "# `eisf` database schema\n\n- `forms`\n";

        Write(".gitignore", "**/bin/\n**/obj/\n");
        Write("Directory.Build.props", rootBuildProps);
        Write(".editorconfig", "root = true\n\n[*.cs]\ndotnet_style_qualification_for_field = false:warning\n");

        Write("packages/core/src/Core.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />\n");
        Write("packages/core/src/BaseEntity.cs", coreEntityV1);

        Write("packages/contracts/src/Contracts.csproj",
            "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <ItemGroup>\n    <ProjectReference Include=\"..\\..\\core\\src\\Core.csproj\" />\n  </ItemGroup>\n</Project>\n");
        Write("packages/contracts/src/FormDto.cs", "namespace Contracts;\n\npublic sealed record FormDto(int Id);\n");

        Write("apps/eisf/src/Cadence.Apps.Eisf.csproj",
            "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <ItemGroup>\n    <ProjectReference Include=\"..\\..\\..\\packages\\contracts\\src\\Contracts.csproj\" />\n  </ItemGroup>\n</Project>\n");
        Write("apps/eisf/src/Endpoints/FormEndpoints.cs",
            "namespace Eisf.Endpoints;\n\npublic static class FormEndpoints\n{\n    public static int Version => 1;\n}\n");
        Write("apps/eisf/src/Entities/FormEntity.cs",
            "using Core;\n\nnamespace Eisf.Entities;\n\npublic sealed class FormEntity : BaseEntity\n{\n    public string Title { get; set; } = string.Empty;\n}\n");

        Write("apps/safety/src/Cadence.Apps.Safety.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />\n");
        Write("apps/safety/src/SafetyEndpoints.cs", "namespace Safety;\n\npublic static class SafetyEndpoints\n{\n    public static int Version => 1;\n}\n");

        Write("apps/unrelated/src/Unrelated.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />\n");
        Write("apps/unrelated/src/Worker.cs", "namespace Unrelated;\n\npublic sealed class Worker;\n");

        Write("packages/tooling_core/src/Cadence.OpenApiExporter/Cadence.OpenApiExporter.csproj",
            "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n    <OutputType>Exe</OutputType>\n  </PropertyGroup>\n  <ItemGroup>\n    <ProjectReference Include=\"..\\..\\..\\..\\apps\\eisf\\src\\Cadence.Apps.Eisf.csproj\" />\n    <ProjectReference Include=\"..\\..\\..\\..\\apps\\safety\\src\\Cadence.Apps.Safety.csproj\" />\n  </ItemGroup>\n</Project>\n");
        Write("packages/tooling_core/src/Cadence.OpenApiExporter/Program.cs",
            "string outDir = args[Array.IndexOf(args, \"--output-dir\") + 1];\n" +
            "Directory.CreateDirectory(outDir);\n" +
            $"File.WriteAllText(Path.Combine(outDir, \"eisf_openapi.json\"), {System.Text.Json.JsonSerializer.Serialize(openApiSpecJson)});\n");

        Write("packages/tooling_core/src/Cadence.SchemaDocExporter/Cadence.SchemaDocExporter.csproj",
            "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n    <OutputType>Exe</OutputType>\n  </PropertyGroup>\n  <ItemGroup>\n    <ProjectReference Include=\"..\\..\\..\\..\\apps\\eisf\\src\\Cadence.Apps.Eisf.csproj\" />\n  </ItemGroup>\n</Project>\n");
        Write("packages/tooling_core/src/Cadence.SchemaDocExporter/Program.cs",
            "string outDir = args[Array.IndexOf(args, \"--output-dir\") + 1];\n" +
            "Directory.CreateDirectory(outDir);\n" +
            $"File.WriteAllText(Path.Combine(outDir, \"eisf.md\"), {System.Text.Json.JsonSerializer.Serialize(schemaDocMd)});\n");

        Write("docs/openapi/eisf_openapi.json", openApiSpecJson);
        ApiDocsGeneratorService.GenerateApiDocs(validate: false, repoRoot: _tempDir).Should().Be(0);
        Write("docs/schema/eisf.md", schemaDocMd);

        RunDotnetInTemp("restore", "packages/tooling_core/src/Cadence.OpenApiExporter/Cadence.OpenApiExporter.csproj");
        RunDotnetInTemp("restore", "packages/tooling_core/src/Cadence.SchemaDocExporter/Cadence.SchemaDocExporter.csproj");
        RunDotnetInTemp("restore", "apps/unrelated/src/Unrelated.csproj");

        RunGit("add", ".");
        RunGit("commit", "-q", "-m", "initial multi-project fixture");

        // Stage clean edits in eisf endpoint + EF entity.
        Write("apps/eisf/src/Endpoints/FormEndpoints.cs",
            "namespace Eisf.Endpoints;\n\npublic static class FormEndpoints\n{\n    public static int Version => 2;\n}\n");
        Write("apps/eisf/src/Entities/FormEntity.cs",
            "using Core;\n\nnamespace Eisf.Entities;\n\npublic sealed class FormEntity : BaseEntity\n{\n    public string Title { get; set; } = \"Updated\";\n}\n");
        RunGit("add", "apps/eisf/src/Endpoints/FormEndpoints.cs", "apps/eisf/src/Entities/FormEntity.cs");

        string[] stagedFiles = [.. PreCommitOpenApiService.GetStagedFiles(_tempDir)];
        using var reader = GitIndexReader.TryOpen(_tempDir);
        reader.Should().NotBeNull();
        var ctx = new GateContext(_tempDir, stagedFiles, PreCommit: true, IndexReader: reader);

        var styleGate = QualityGates.Find("dotnet-format-style")!;
        var openApiGate = QualityGates.Find("openapi")!;
        var schemaDocGate = QualityGates.Find("schema-doc")!;

        // 1. Untracked .cs files in unrelated projects (including broken syntax outside closure and WIP in another service) must be ignored.
        Write("apps/unrelated/src/BrokenScratch.cs", "namespace Unrelated { public class { broken syntax\n");
        Write("apps/safety/src/WipSafetyDraft.cs", "namespace Safety;\n\npublic sealed class WipSafetyDraft;\n");

        styleGate.Run(ctx).Should().BeTrue("dotnet-format-style must ignore untracked .cs files outside the staged project closure");
        openApiGate.Run(ctx).Should().BeTrue("openapi must ignore untracked .cs files outside the affected service's transitive closure");
        schemaDocGate.Run(ctx).Should().BeTrue("schema-doc must ignore untracked .cs files outside SchemaDocExporter's transitive closure");

        // 2. Unstaged edit in a transitive ProjectReference (apps/execution -> Contracts -> Core) must fail closed across all three gates.
        Write("packages/core/src/BaseEntity.cs", coreEntityV1 + "// unstaged transitive edit\n");
        styleGate.Run(ctx).Should().BeFalse("dotnet-format-style must reject unstaged edits in transitive ProjectReferences");
        openApiGate.Run(ctx).Should().BeFalse("openapi must reject unstaged edits in transitive ProjectReferences");
        schemaDocGate.Run(ctx).Should().BeFalse("schema-doc must reject unstaged edits in transitive ProjectReferences");
        Write("packages/core/src/BaseEntity.cs", coreEntityV1);

        // 3. Untracked .cs file inside the target project itself must fail closed across all three gates.
        string directUntracked = Write("apps/eisf/src/UntrackedDraft.cs", "namespace Eisf;\n\npublic sealed class UntrackedDraft;\n");
        styleGate.Run(ctx).Should().BeFalse("dotnet-format-style must reject untracked .cs files inside the target project");
        openApiGate.Run(ctx).Should().BeFalse("openapi must reject untracked .cs files inside the target project");
        schemaDocGate.Run(ctx).Should().BeFalse("schema-doc must reject untracked .cs files inside the target project");
        File.Delete(directUntracked);

        // 4. Unstaged edit to a root MSBuild configuration file (Directory.Build.props) must fail closed across all three gates.
        Write("Directory.Build.props", rootBuildProps + "<!-- unstaged root msbuild edit -->\n");
        styleGate.Run(ctx).Should().BeFalse("dotnet-format-style must reject unstaged edits to root MSBuild files");
        openApiGate.Run(ctx).Should().BeFalse("openapi must reject unstaged edits to root MSBuild files");
        schemaDocGate.Run(ctx).Should().BeFalse("schema-doc must reject unstaged edits to root MSBuild files");
    }

    [Fact]
    public void PreCommitHook_GuardsDotnetRootWhenDotnetHomeHasOnlySentinels_AndPreservesDotnetToolsOnPath()
    {
        if (OperatingSystem.IsWindows() || !File.Exists("/bin/sh"))
        {
            return;
        }

        string hookPath = Path.Combine(QualityGateOrchestrator.FindRepoRoot(), ".githooks", "pre-commit");
        string mockUsrBin = Path.Combine(_tempDir, "usr-bin");
        string sentinelHome = Path.Combine(_tempDir, "sentinel-home");
        Directory.CreateDirectory(mockUsrBin);
        Directory.CreateDirectory(Path.Combine(sentinelHome, ".dotnet", "tools"));
        File.WriteAllText(Path.Combine(sentinelHome, ".dotnet", "11.0.100.dotnetFirstUseSentinel"), "");
        File.WriteAllText(Path.Combine(sentinelHome, ".dotnet", "tools", "dotnet-cadence"), "#!/bin/sh\nexit 0\n");

        string envCaptureFile = Path.Combine(_tempDir, "captured-env.txt");
        string fakeDotnet = Path.Combine(mockUsrBin, "dotnet");
        File.WriteAllText(fakeDotnet, "#!/bin/sh\nexit 0\n");
        File.SetUnixFileMode(fakeDotnet, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        string fakeNode = Path.Combine(mockUsrBin, "node");
        File.WriteAllText(
            fakeNode,
            $"#!/bin/sh\nprintf 'DOTNET_ROOT=%s\\nPATH=%s\\n' \"${{DOTNET_ROOT:-<unset>}}\" \"$PATH\" > '{envCaptureFile}'\nexit 0\n");
        File.SetUnixFileMode(fakeNode, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        (int exitCode, string stderr) = RunHook(hookPath, mockUsrBin, sentinelHome);
        exitCode.Should().Be(0, stderr);
        string captured = File.ReadAllText(envCaptureFile);
        captured.Should().Contain("DOTNET_ROOT=<unset>",
            "DOTNET_ROOT must not be pointed at ~/.dotnet when dotnet is already on PATH and ~/.dotnet lacks host/fxr");
        captured.Should().Contain($"{Path.Combine(sentinelHome, ".dotnet", "tools")}",
            "~/.dotnet/tools must remain on PATH");

        // Now remove system dotnet and verify runtime-only ~/.dotnet (dotnet + host/fxr without sdk/11.*) is NOT promoted.
        File.Delete(fakeDotnet);
        string localDotnetDir = Path.Combine(sentinelHome, ".dotnet");
        Directory.CreateDirectory(Path.Combine(localDotnetDir, "host", "fxr", "11.0.0"));
        string localDotnetExe = Path.Combine(localDotnetDir, "dotnet");
        File.WriteAllText(localDotnetExe, "#!/bin/sh\nif [ \"${1:-}\" = \"--version\" ]; then echo '11.0.100'; fi\nexit 0\n");
        File.SetUnixFileMode(localDotnetExe, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        (int runtimeOnlyExit, _) = RunHook(hookPath, mockUsrBin, sentinelHome);
        runtimeOnlyExit.Should().Be(1,
            "runtime-only ~/.dotnet lacking sdk/11.* must not be promoted onto PATH");

        // Populate sdk/11.0.100 so ~/.dotnet satisfies dotnet + host/fxr + sdk/11.*.
        Directory.CreateDirectory(Path.Combine(localDotnetDir, "sdk", "11.0.100"));

        (int localExit, string localErr) = RunHook(hookPath, mockUsrBin, sentinelHome);
        localExit.Should().Be(0, localErr);
        string localCaptured = File.ReadAllText(envCaptureFile);
        localCaptured.Should().Contain($"DOTNET_ROOT={localDotnetDir}");
        localCaptured.Should().Contain($"{localDotnetDir}:");
    }

    [Fact]
    public void PreCommitHookAndRunCli_WithDotnet8FirstOnPath_PromoteVerifiedDotnet11AndExitZero()
    {
        if (OperatingSystem.IsWindows() || !File.Exists("/bin/sh"))
        {
            return;
        }

        string repoRoot = QualityGateOrchestrator.FindRepoRoot();
        string hookPath = Path.Combine(repoRoot, ".githooks", "pre-commit");
        string realNodeDir = Path.GetDirectoryName(PosixProcessLauncher.ResolveExecutablePath("node")!)!;

        // Build an isolated copy of scripts/run-cli.js + global.json so we never touch repoRoot/bin/cadence.
        string cliRepo = Path.Combine(_tempDir, "cli-repo");
        Directory.CreateDirectory(Path.Combine(cliRepo, "scripts"));
        Directory.CreateDirectory(Path.Combine(cliRepo, "packages", "cli", "src"));
        File.Copy(Path.Combine(repoRoot, "scripts", "run-cli.js"), Path.Combine(cliRepo, "scripts", "run-cli.js"));
        File.Copy(Path.Combine(repoRoot, "global.json"), Path.Combine(cliRepo, "global.json"));
        File.WriteAllText(Path.Combine(cliRepo, "packages", "cli", "src", "Cadence.Cli.csproj"), "<Project />\n");

        // System dotnet 8 first on PATH: exits 155 when global.json requires .NET 11.
        string dotnet8Dir = Path.Combine(_tempDir, "usr-dotnet8");
        Directory.CreateDirectory(Path.Combine(dotnet8Dir, "host", "fxr", "8.0.10"));
        Directory.CreateDirectory(Path.Combine(dotnet8Dir, "sdk", "8.0.404"));
        string dotnet8Exe = Path.Combine(dotnet8Dir, "dotnet");
        File.WriteAllText(
            dotnet8Exe,
            "#!/bin/sh\n" +
            "if [ -f \"global.json\" ]; then\n" +
            "  echo 'The command could not be loaded (global.json requires 11.0.100).' >&2\n" +
            "  exit 155\n" +
            "fi\n" +
            "echo '8.0.404'\n" +
            "exit 0\n");
        File.SetUnixFileMode(dotnet8Exe, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        // Verified .NET 11 SDK in $HOME/.dotnet.
        string homeDir = Path.Combine(_tempDir, "dev-home");
        string homeDotnet = Path.Combine(homeDir, ".dotnet");
        string homeTools = Path.Combine(homeDotnet, "tools");
        Directory.CreateDirectory(Path.Combine(homeDotnet, "host", "fxr", "11.0.0"));
        Directory.CreateDirectory(Path.Combine(homeDotnet, "sdk", "11.0.100"));
        Directory.CreateDirectory(homeTools);
        string homeDotnetExe = Path.Combine(homeDotnet, "dotnet");
        string cliEnvCapture = Path.Combine(_tempDir, "cli-env.txt");
        File.WriteAllText(
            homeDotnetExe,
            "#!/bin/sh\n" +
            "if [ \"${1:-}\" = \"--version\" ]; then\n" +
            "  echo '11.0.100'\n" +
            "  exit 0\n" +
            "fi\n" +
            "if [ \"${1:-}\" = \"publish\" ]; then\n" +
            "  out=''\n" +
            "  while [ \"$#\" -gt 0 ]; do\n" +
            "    if [ \"$1\" = \"-o\" ]; then out=\"$2\"; shift 2; else shift; fi\n" +
            "  done\n" +
            "  mkdir -p \"$out\"\n" +
            $"  cat << 'EOS' > \"$out/cadence\"\n#!/bin/sh\nprintf 'DOTNET_ROOT=%s\\nPATH=%s\\nARGS=%s\\n' \"${{DOTNET_ROOT:-<unset>}}\" \"$PATH\" \"$*\" > '{cliEnvCapture}'\necho '1.0.0-test'\nexit 0\nEOS\n" +
            "  chmod +x \"$out/cadence\"\n" +
            "  exit 0\n" +
            "fi\n" +
            "exit 0\n");
        File.SetUnixFileMode(homeDotnetExe, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        // 1. Verify .githooks/pre-commit with .NET 8 first on PATH (and stale DOTNET_ROOT pointing at .NET 8).
        string hookEnvCapture = Path.Combine(_tempDir, "hook-env.txt");
        string mockNodeDir = Path.Combine(_tempDir, "mock-node");
        Directory.CreateDirectory(mockNodeDir);
        string fakeNode = Path.Combine(mockNodeDir, "node");
        File.WriteAllText(
            fakeNode,
            $"#!/bin/sh\nprintf 'DOTNET_ROOT=%s\\nPATH=%s\\nACTIVE_VER=%s\\n' \"${{DOTNET_ROOT:-<unset>}}\" \"$PATH\" \"$(dotnet --version)\" > '{hookEnvCapture}'\nexit 0\n");
        File.SetUnixFileMode(fakeNode, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        (int hookExit, string hookStderr) = RunHook(
            hookPath,
            $"{dotnet8Dir}:{mockNodeDir}:{homeDotnet}",
            homeDir,
            extraEnv: new Dictionary<string, string?> { ["DOTNET_ROOT"] = dotnet8Dir });
        hookExit.Should().Be(0, hookStderr);
        string hookCaptured = File.ReadAllText(hookEnvCapture);
        hookCaptured.Should().Contain($"DOTNET_ROOT={homeDotnet}");
        hookCaptured.Should().Contain("ACTIVE_VER=11.0.100");
        hookCaptured.Should().Contain($"PATH={homeDotnet}:");

        // 2. Verify `node scripts/run-cli.js --version` with .NET 8 first on PATH exits 0 instead of 155.
        (int cliExit, string cliOut, string cliErr) = RunNodeCli(
            Path.Combine(cliRepo, "scripts", "run-cli.js"),
            ["--version"],
            $"{dotnet8Dir}:{realNodeDir}:/bin:/usr/bin",
            homeDir,
            extraEnv: new Dictionary<string, string?> { ["DOTNET_ROOT"] = dotnet8Dir });
        cliExit.Should().Be(0, cliOut + cliErr);
        cliOut.Should().Contain("1.0.0-test");
        string cliCaptured = File.ReadAllText(cliEnvCapture);
        cliCaptured.Should().Contain($"DOTNET_ROOT={homeDotnet}");
        cliCaptured.Should().Contain($"PATH={homeDotnet}:");
        cliCaptured.Should().Contain(homeTools);

        // 3. Verify `node scripts/run-cli.js --version` with .NET 11 on PATH and sentinel-only $HOME/.dotnet leaves DOTNET_ROOT unset.
        string sentinelHome = Path.Combine(_tempDir, "cli-sentinel-home");
        string sentinelTools = Path.Combine(sentinelHome, ".dotnet", "tools");
        Directory.CreateDirectory(sentinelTools);
        File.WriteAllText(Path.Combine(sentinelHome, ".dotnet", "11.0.100.dotnetFirstUseSentinel"), "");

        (int sentinelCliExit, string sentinelCliOut, string sentinelCliErr) = RunNodeCli(
            Path.Combine(cliRepo, "scripts", "run-cli.js"),
            ["--version"],
            $"{homeDotnet}:{realNodeDir}:/bin:/usr/bin",
            sentinelHome);
        sentinelCliExit.Should().Be(0, sentinelCliOut + sentinelCliErr);
        string sentinelCaptured = File.ReadAllText(cliEnvCapture);
        sentinelCaptured.Should().Contain("DOTNET_ROOT=<unset>");
        sentinelCaptured.Should().Contain(sentinelTools);

        // 4. Verify %LOCALAPPDATA%/Microsoft/dotnet fallback when $HOME/.dotnet has only sentinels.
        string localAppData = Path.Combine(_tempDir, "localappdata");
        string winStyleDotnet = Path.Combine(localAppData, "Microsoft", "dotnet");
        Directory.CreateDirectory(Path.Combine(winStyleDotnet, "host", "fxr", "11.0.0"));
        Directory.CreateDirectory(Path.Combine(winStyleDotnet, "sdk", "11.0.100"));
        File.Copy(homeDotnetExe, Path.Combine(winStyleDotnet, "dotnet"));
        File.SetUnixFileMode(Path.Combine(winStyleDotnet, "dotnet"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        (int appDataExit, string appDataOut, string appDataErr) = RunNodeCli(
            Path.Combine(cliRepo, "scripts", "run-cli.js"),
            ["--version"],
            $"{dotnet8Dir}:{realNodeDir}:/bin:/usr/bin",
            sentinelHome,
            extraEnv: new Dictionary<string, string?> { ["LOCALAPPDATA"] = localAppData });
        appDataExit.Should().Be(0, appDataOut + appDataErr);
        string appDataCaptured = File.ReadAllText(cliEnvCapture);
        appDataCaptured.Should().Contain($"DOTNET_ROOT={winStyleDotnet}");
        appDataCaptured.Should().Contain($"PATH={winStyleDotnet}:");
    }

    [Fact]
    public void SetupWizard_NonAptHost_SourcesResolveDotnetEnvSoRestoreAndDoctorRunAfterHomeDotnetInstall()
    {
        if (OperatingSystem.IsWindows() || !File.Exists("/bin/bash"))
        {
            return;
        }

        string repoRoot = QualityGateOrchestrator.FindRepoRoot();
        string wizardRepo = Path.Combine(_tempDir, "wizard-repo");
        Directory.CreateDirectory(Path.Combine(wizardRepo, "scripts"));
        Directory.CreateDirectory(Path.Combine(wizardRepo, ".githooks"));

        foreach (string scriptName in new[] { "setup_wizard.sh", "setup_dotnet_env.sh", "resolve_dotnet_env.sh" })
        {
            string dst = Path.Combine(wizardRepo, "scripts", scriptName);
            File.Copy(Path.Combine(repoRoot, "scripts", scriptName), dst);
            File.SetUnixFileMode(dst, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        string hookDst = Path.Combine(wizardRepo, ".githooks", "pre-commit");
        File.Copy(Path.Combine(repoRoot, ".githooks", "pre-commit"), hookDst);
        File.SetUnixFileMode(hookDst, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        File.Copy(Path.Combine(repoRoot, "global.json"), Path.Combine(wizardRepo, "global.json"));
        File.WriteAllText(Path.Combine(wizardRepo, ".env.example"), "ASPNETCORE_ENVIRONMENT=Development\n");
        File.WriteAllText(Path.Combine(wizardRepo, "Cadence.slnx"), "\n");

        string invocationLog = Path.Combine(_tempDir, "wizard-invocations.log");
        File.WriteAllText(
            Path.Combine(wizardRepo, "scripts", "run-cli.js"),
            $"#!/bin/sh\nprintf 'run-cli:%s|DOTNET_ROOT=%s|DOTNET=%s\\n' \"$*\" \"${{DOTNET_ROOT:-<unset>}}\" \"$(command -v dotnet || echo missing)\" >> '{invocationLog}'\nexit 0\n");

        // Initialize git repository in wizardRepo so `git config core.hooksPath .githooks` succeeds.
        var gitInit = new ProcessStartInfo("git")
        {
            WorkingDirectory = wizardRepo,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        gitInit.ArgumentList.Add("init");
        gitInit.ArgumentList.Add("-q");
        using (var gp = Process.Start(gitInit)!)
        {
            gp.WaitForExit();
            gp.ExitCode.Should().Be(0);
        }

        // Prepare local SHA-256-verified payloads for dotnet-install.sh, actionlint, and hadolint.
        string payloadDir = Path.Combine(_tempDir, "wizard-payloads");
        Directory.CreateDirectory(payloadDir);

        string fakeInstaller = Path.Combine(payloadDir, "dotnet-install.sh");
        File.WriteAllText(
            fakeInstaller,
            "#!/usr/bin/env bash\n" +
            "set -euo pipefail\n" +
            "install_dir=\"$HOME/.dotnet\"\n" +
            "while [ \"$#\" -gt 0 ]; do\n" +
            "  case \"$1\" in\n" +
            "    --install-dir) install_dir=\"$2\"; shift 2 ;;\n" +
            "    *) shift ;;\n" +
            "  esac\n" +
            "done\n" +
            "mkdir -p \"$install_dir/host/fxr/11.0.0\" \"$install_dir/sdk/11.0.100\"\n" +
            $"cat << 'EOS' > \"$install_dir/dotnet\"\n#!/bin/sh\nif [ \"${{1:-}}\" = \"--version\" ]; then echo '11.0.100'; exit 0; fi\nprintf 'dotnet:%s|DOTNET_ROOT=%s\\n' \"$*\" \"${{DOTNET_ROOT:-<unset>}}\" >> '{invocationLog}'\nexit 0\nEOS\n" +
            "chmod +x \"$install_dir/dotnet\"\n");
        File.SetUnixFileMode(fakeInstaller, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        string installerSha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(fakeInstaller)));

        string fakeActionlint = Path.Combine(payloadDir, "actionlint");
        File.WriteAllText(fakeActionlint, "#!/bin/sh\necho '1.7.12'\n");
        File.SetUnixFileMode(fakeActionlint, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        string actionlintTar = Path.Combine(payloadDir, "actionlint.tar.gz");
        var tarPsi = new ProcessStartInfo("tar")
        {
            WorkingDirectory = payloadDir,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        tarPsi.ArgumentList.Add("-czf");
        tarPsi.ArgumentList.Add(actionlintTar);
        tarPsi.ArgumentList.Add("actionlint");
        using (var tp = Process.Start(tarPsi)!)
        {
            tp.WaitForExit();
            tp.ExitCode.Should().Be(0);
        }

        string hadolintBin = Path.Combine(payloadDir, "hadolint-bin");
        File.WriteAllText(hadolintBin, "#!/bin/sh\necho 'Haskell Dockerfile Linter 2.15.1'\n");
        File.SetUnixFileMode(hadolintBin, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        string scExtractDir = Path.Combine(payloadDir, "shellcheck-v0.11.0");
        Directory.CreateDirectory(scExtractDir);
        string fakeShellcheck = Path.Combine(scExtractDir, "shellcheck");
        File.WriteAllText(fakeShellcheck, "#!/bin/sh\necho 'version: 0.11.0'\n");
        File.SetUnixFileMode(fakeShellcheck, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        string shellcheckTar = Path.Combine(payloadDir, "shellcheck.tar.xz");
        var scTarPsi = new ProcessStartInfo("tar")
        {
            WorkingDirectory = payloadDir,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        scTarPsi.ArgumentList.Add("-cJf");
        scTarPsi.ArgumentList.Add(shellcheckTar);
        scTarPsi.ArgumentList.Add("shellcheck-v0.11.0/shellcheck");
        using (var sp = Process.Start(scTarPsi)!)
        {
            sp.WaitForExit();
            sp.ExitCode.Should().Be(0);
        }

        string alSha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(actionlintTar)));
        string hlSha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(hadolintBin)));
        string scSha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(shellcheckTar)));

        // Construct a non-apt POSIX tool bin (failing apt-get/sudo, mock curl/node/pnpm/uv, plus standard POSIX utilities except dotnet).
        string mockBin = Path.Combine(_tempDir, "wizard-bin");
        Directory.CreateDirectory(mockBin);

        foreach (string util in new[] { "bash", "sh", "git", "tar", "gzip", "xz", "sha256sum", "shasum", "awk", "tr", "mktemp", "chmod", "cp", "mv", "rm", "mkdir", "cat", "id", "uname", "dirname", "pwd", "grep", "sed", "head", "tail", "cut" })
        {
            string? resolved = PosixProcessLauncher.ResolveExecutablePath(util);
            if (resolved is not null)
            {
                File.CreateSymbolicLink(Path.Combine(mockBin, util), resolved);
            }
        }

        WriteExecutable(Path.Combine(mockBin, "apt-get"), "#!/bin/sh\nexit 1\n");
        WriteExecutable(Path.Combine(mockBin, "sudo"), "#!/bin/sh\nexit 1\n");
        WriteExecutable(
            Path.Combine(mockBin, "curl"),
            "#!/bin/sh\n" +
            "out=''\nurl=''\n" +
            "while [ \"$#\" -gt 0 ]; do\n" +
            "  case \"$1\" in\n" +
            "    -o) out=\"$2\"; shift 2 ;;\n" +
            "    --connect-timeout|--retry) shift 2 ;;\n" +
            "    -*) shift ;;\n" +
            "    *) url=\"$1\"; shift ;;\n" +
            "  esac\n" +
            "done\n" +
            "case \"$url\" in\n" +
            $"  *dotnet-install.sh) cp '{fakeInstaller}' \"$out\" ;;\n" +
            "  file://*) cp \"${url#file://}\" \"$out\" ;;\n" +
            "  *) exit 1 ;;\n" +
            "esac\n");
        WriteExecutable(
            Path.Combine(mockBin, "node"),
            "#!/bin/sh\n" +
            "if [ \"${1:-}\" = \"--version\" ]; then echo 'v22.0.0'; exit 0; fi\n" +
            "script=\"$1\"; shift\n" +
            "exec /bin/sh \"$script\" \"$@\"\n");
        WriteExecutable(
            Path.Combine(mockBin, "pnpm"),
            "#!/bin/sh\n" +
            "if [ \"${1:-}\" = \"--version\" ]; then echo '10.32.1'; exit 0; fi\n" +
            "exit 0\n");

        string wizardHome = Path.Combine(_tempDir, "wizard-home");
        Directory.CreateDirectory(wizardHome);

        var wizardPsi = new ProcessStartInfo("/bin/bash")
        {
            WorkingDirectory = wizardRepo,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        wizardPsi.ArgumentList.Add(Path.Combine(wizardRepo, "scripts", "setup_wizard.sh"));
        wizardPsi.ArgumentList.Add("--minimal");
        wizardPsi.Environment["HOME"] = wizardHome;
        wizardPsi.Environment["PATH"] = mockBin;
        wizardPsi.Environment.Remove("DOTNET_ROOT");
        wizardPsi.Environment["DOTNET_INSTALL_SH_SHA256"] = installerSha;
        wizardPsi.Environment["ACTIONLINT_DOWNLOAD_URL"] = $"file://{actionlintTar}";
        wizardPsi.Environment["ACTIONLINT_SHA256"] = alSha;
        wizardPsi.Environment["HADOLINT_DOWNLOAD_URL"] = $"file://{hadolintBin}";
        wizardPsi.Environment["HADOLINT_SHA256"] = hlSha;
        wizardPsi.Environment["SHELLCHECK_DOWNLOAD_URL"] = $"file://{shellcheckTar}";
        wizardPsi.Environment["SHELLCHECK_SHA256"] = scSha;

        (int wizardExit, string combined) = RunProcessCapture(wizardPsi);
        wizardExit.Should().Be(0, combined);
        combined.Should().NotContain("Skipped 'cadence doctor'",
            "setup_wizard.sh must keep $HOME/.dotnet on PATH after setup_dotnet_env.sh finishes");

        string logged = File.ReadAllText(invocationLog);
        string expectedDotnetRoot = Path.Combine(wizardHome, ".dotnet");
        logged.Should().Contain($"dotnet:tool restore|DOTNET_ROOT={expectedDotnetRoot}");
        logged.Should().Contain($"run-cli:doctor --auto-fix --minimal|DOTNET_ROOT={expectedDotnetRoot}|DOTNET={Path.Combine(expectedDotnetRoot, "dotnet")}");
    }

    [Fact]
    public void PosixProcessLauncher_ResolvesWindowsCmdAndExeInPathOrder_AndHonorsCustomPathAndEnoexecFallback()
    {
        string dirA = Path.Combine(_tempDir, "win-a");
        string dirB = Path.Combine(_tempDir, "win-b");
        Directory.CreateDirectory(dirA);
        Directory.CreateDirectory(dirB);

        // dirA has both an extensionless POSIX corepack shim (`pnpm`) and a Windows `pnpm.cmd` wrapper.
        File.WriteAllText(Path.Combine(dirA, "pnpm"), "#!/bin/sh\necho posix\n");
        string pnpmCmdA = Path.Combine(dirA, "pnpm.cmd");
        File.WriteAllText(pnpmCmdA, "@echo off\r\n");

        // dirB has a standalone `pnpm.exe` binary.
        string pnpmExeB = Path.Combine(dirB, "pnpm.exe");
        File.WriteAllText(pnpmExeB, "MZ");

        var envCmdFirst = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["PATH"] = $"{dirA};{dirB}",
        };
        PosixProcessLauncher.ResolveExecutablePath("pnpm", _tempDir, envCmdFirst, isWindows: true)
            .Should().Be(pnpmCmdA, "dirA appears before dirB on PATH and extensionless POSIX shim must be skipped on Windows");

        var envExeFirst = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["Path"] = $"{dirB};{dirA}",
        };
        PosixProcessLauncher.ResolveExecutablePath("pnpm", _tempDir, envExeFirst, isWindows: true)
            .Should().Be(pnpmExeB, "dirB appears before dirA on case-insensitive Path override");

        // Within the same directory on Windows, .exe takes precedence over .cmd.
        string pnpmExeA = Path.Combine(dirA, "pnpm.exe");
        File.WriteAllText(pnpmExeA, "MZ");
        PosixProcessLauncher.ResolveExecutablePath("pnpm", _tempDir, envCmdFirst, isWindows: true)
            .Should().Be(pnpmExeA);

        // UseShellExecute = true must always be rejected.
        var shellPsi = new ProcessStartInfo("pnpm") { UseShellExecute = true };
        Action actShell = () => PosixProcessLauncher.Start(shellPsi);
        actShell.Should().Throw<ArgumentException>();

        // Empty custom PATH override must NOT leak parent process PATH.
        var isolatedMissingPsi = new ProcessStartInfo("pnpm")
        {
            WorkingDirectory = _tempDir,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        isolatedMissingPsi.Environment["PATH"] = Path.Combine(_tempDir, "empty-dir");
        Action actMissing = () => PosixProcessLauncher.Start(isolatedMissingPsi);
        actMissing.Should().Throw<Win32Exception>();

        if (!OperatingSystem.IsWindows() && File.Exists("/bin/sh"))
        {
            // Shebang-less POSIX pnpm script resolved via custom PATH must fall back to /bin/sh on ENOEXEC and preserve ArgumentList.
            string customPosixBin = Path.Combine(_tempDir, "posix-custom-bin");
            Directory.CreateDirectory(customPosixBin);
            string shebanglessPnpm = Path.Combine(customPosixBin, "pnpm");
            File.WriteAllText(shebanglessPnpm, "printf '%s\\n' \"$@\"\n");
            File.SetUnixFileMode(shebanglessPnpm, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

            var enoexecPsi = new ProcessStartInfo("pnpm")
            {
                WorkingDirectory = _tempDir,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            enoexecPsi.ArgumentList.Add("exec");
            enoexecPsi.ArgumentList.Add("arg with spaces & ; | $HOME");
            enoexecPsi.Environment["PATH"] = $"{customPosixBin}:/bin:/usr/bin";

            using var proc = PosixProcessLauncher.Start(enoexecPsi)!;
            string stdout = proc.StandardOutput.ReadToEnd();
            string stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit();
            proc.ExitCode.Should().Be(0, stderr);
            stdout.Replace("\r\n", "\n", StringComparison.Ordinal).Should().Be("exec\narg with spaces & ; | $HOME\n");
        }
    }

    [Fact]
    public void PosixProcessLauncher_RetriesTransientPosixEtxtbsy_AndPropagatesTerminalOrNonPosixErrors()
    {
        var recordedDelays = new List<int>();
        int transientAttempts = 0;

        int result = PosixProcessLauncher.StartWithPosixEtxtbsyRetry(
            () =>
            {
                transientAttempts++;
                if (transientAttempts <= 2)
                {
                    throw new Win32Exception(PosixProcessLauncher.PosixEtxtbsy, "Text file busy");
                }

                return 42;
            },
            isWindows: false,
            recordedDelays.Add);

        result.Should().Be(42);
        transientAttempts.Should().Be(3);
        recordedDelays.Should().Equal(1, 2);

        var exhaustedDelays = new List<int>();
        int exhaustedAttempts = 0;
        Action actExhausted = () => PosixProcessLauncher.StartWithPosixEtxtbsyRetry<int>(
            () =>
            {
                exhaustedAttempts++;
                throw new Win32Exception(PosixProcessLauncher.PosixEtxtbsy, "Text file busy");
            },
            isWindows: false,
            exhaustedDelays.Add);

        actExhausted.Should().Throw<Win32Exception>()
            .Where(ex => ex.NativeErrorCode == PosixProcessLauncher.PosixEtxtbsy);
        exhaustedAttempts.Should().Be(7);
        exhaustedDelays.Should().Equal(1, 2, 5, 10, 20, 50);

        var windowsDelays = new List<int>();
        int windowsAttempts = 0;
        Action actWindows = () => PosixProcessLauncher.StartWithPosixEtxtbsyRetry<int>(
            () =>
            {
                windowsAttempts++;
                throw new Win32Exception(PosixProcessLauncher.PosixEtxtbsy, "Windows error 26");
            },
            isWindows: true,
            windowsDelays.Add);

        actWindows.Should().Throw<Win32Exception>();
        windowsAttempts.Should().Be(1);
        windowsDelays.Should().BeEmpty();

        var enoexecDelays = new List<int>();
        int enoexecAttempts = 0;
        Action actEnoexec = () => PosixProcessLauncher.StartWithPosixEtxtbsyRetry<int>(
            () =>
            {
                enoexecAttempts++;
                throw new Win32Exception(PosixProcessLauncher.PosixEnoexec, "Exec format error");
            },
            isWindows: false,
            enoexecDelays.Add);

        actEnoexec.Should().Throw<Win32Exception>()
            .Where(ex => ex.NativeErrorCode == PosixProcessLauncher.PosixEnoexec);
        enoexecAttempts.Should().Be(1);
        enoexecDelays.Should().BeEmpty();
    }

    [Fact]
    public void SetupWizard_LintersOnly_VerifiesSha256ChecksumsAndRejectsTamperedPayloads()
    {
        if (OperatingSystem.IsWindows() || !File.Exists("/bin/bash"))
        {
            return;
        }

        string wizardPath = Path.Combine(QualityGateOrchestrator.FindRepoRoot(), "scripts", "setup_wizard.sh");
        string payloadDir = Path.Combine(_tempDir, "payloads");
        string binOut = Path.Combine(_tempDir, "cadence-bin");
        Directory.CreateDirectory(payloadDir);

        string fakeActionlint = Path.Combine(payloadDir, "actionlint");
        File.WriteAllText(fakeActionlint, "#!/bin/sh\necho '1.7.12'\n");
        File.SetUnixFileMode(fakeActionlint, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        string tarPath = Path.Combine(payloadDir, "actionlint.tar.gz");
        var tarPsi = new ProcessStartInfo("tar")
        {
            WorkingDirectory = payloadDir,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        tarPsi.ArgumentList.Add("-czf");
        tarPsi.ArgumentList.Add(tarPath);
        tarPsi.ArgumentList.Add("actionlint");
        using (var tarProc = Process.Start(tarPsi)!)
        {
            tarProc.WaitForExit();
            tarProc.ExitCode.Should().Be(0);
        }

        string hadolintPayload = Path.Combine(payloadDir, "hadolint-bin");
        File.WriteAllText(hadolintPayload, "#!/bin/sh\necho 'Haskell Dockerfile Linter 2.15.1'\n");
        File.SetUnixFileMode(hadolintPayload, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        string scExtractDir = Path.Combine(payloadDir, "shellcheck-v0.11.0");
        Directory.CreateDirectory(scExtractDir);
        string fakeShellcheck = Path.Combine(scExtractDir, "shellcheck");
        File.WriteAllText(fakeShellcheck, "#!/bin/sh\necho 'version: 0.11.0'\n");
        File.SetUnixFileMode(fakeShellcheck, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        string scTarPath = Path.Combine(payloadDir, "shellcheck.tar.xz");
        var scTarPsi = new ProcessStartInfo("tar")
        {
            WorkingDirectory = payloadDir,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        scTarPsi.ArgumentList.Add("-cJf");
        scTarPsi.ArgumentList.Add(scTarPath);
        scTarPsi.ArgumentList.Add("shellcheck-v0.11.0/shellcheck");
        using (var scTarProc = Process.Start(scTarPsi)!)
        {
            scTarProc.WaitForExit();
            scTarProc.ExitCode.Should().Be(0);
        }

        string alSha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(tarPath)));
        string hlSha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(hadolintPayload)));
        string scSha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(scTarPath)));
        string zeroSha = new('0', 64);

        (int badExit, string badOut) = RunWizardLintersOnly(
            wizardPath,
            binOut,
            $"file://{tarPath}",
            zeroSha,
            $"file://{hadolintPayload}",
            zeroSha,
            $"file://{scTarPath}",
            zeroSha);
        badExit.Should().Be(1);
        badOut.Should().Contain("Checksum verification failed for actionlint");
        badOut.Should().Contain("Checksum verification failed for hadolint");
        badOut.Should().Contain("Checksum verification failed for shellcheck");
        File.Exists(Path.Combine(binOut, "actionlint")).Should().BeFalse();
        File.Exists(Path.Combine(binOut, "hadolint")).Should().BeFalse();
        File.Exists(Path.Combine(binOut, "shellcheck")).Should().BeFalse();

        (int okExit, string okOut) = RunWizardLintersOnly(
            wizardPath,
            binOut,
            $"file://{tarPath}",
            alSha,
            $"file://{hadolintPayload}",
            hlSha,
            $"file://{scTarPath}",
            scSha);
        okExit.Should().Be(0, okOut);
        okOut.Should().Contain("actionlint 1.7.12 SHA-256 verified");
        okOut.Should().Contain("hadolint 2.15.1 SHA-256 verified");
        okOut.Should().Contain("shellcheck 0.11.0 SHA-256 verified");
        File.Exists(Path.Combine(binOut, "actionlint")).Should().BeTrue();
        File.Exists(Path.Combine(binOut, "hadolint")).Should().BeTrue();
        File.Exists(Path.Combine(binOut, "shellcheck")).Should().BeTrue();

        // Regression guard for GitHub Actions dotnet-tests runners where pnpm/corepack are absent from PATH.
        string noPnpmPathDir = Path.Combine(_tempDir, "no-pnpm-bin");
        Directory.CreateDirectory(noPnpmPathDir);
        foreach (string tool in new[]
                 {
                     "sh", "bash", "pwd", "id", "env", "uname", "dirname", "mkdir", "mktemp",
                     "rm", "mv", "cp", "chmod", "cat", "curl", "tar", "gzip", "xz", "sha256sum",
                     "shasum", "awk", "tr", "head", "node", "dotnet"
                 })
        {
            string? resolved = ResolveFromSystemPath(tool);
            if (resolved is not null)
            {
                File.CreateSymbolicLink(Path.Combine(noPnpmPathDir, tool), resolved);
            }
        }

        string noPnpmBinOut = Path.Combine(_tempDir, "no-pnpm-cadence-bin");
        (int noPnpmExit, string noPnpmOut) = RunWizardLintersOnly(
            wizardPath,
            noPnpmBinOut,
            $"file://{tarPath}",
            alSha,
            $"file://{hadolintPayload}",
            hlSha,
            $"file://{scTarPath}",
            scSha,
            noPnpmPathDir);
        noPnpmExit.Should().Be(0, noPnpmOut);
        File.Exists(Path.Combine(noPnpmBinOut, "actionlint")).Should().BeTrue();
        File.Exists(Path.Combine(noPnpmBinOut, "hadolint")).Should().BeTrue();
        File.Exists(Path.Combine(noPnpmBinOut, "shellcheck")).Should().BeTrue();
    }

    [Fact]
    public void SetupWizard_LintersOnly_FailsClosedWhenXzIsMissing()
    {
        if (OperatingSystem.IsWindows() || !File.Exists("/bin/bash"))
        {
            return;
        }

        string wizardPath = Path.Combine(QualityGateOrchestrator.FindRepoRoot(), "scripts", "setup_wizard.sh");
        string payloadDir = Path.Combine(_tempDir, "no-xz-payloads");
        Directory.CreateDirectory(payloadDir);

        string fakeActionlint = Path.Combine(payloadDir, "actionlint");
        File.WriteAllText(fakeActionlint, "#!/bin/sh\necho '1.7.12'\n");
        File.SetUnixFileMode(fakeActionlint, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        string tarPath = Path.Combine(payloadDir, "actionlint.tar.gz");
        var tarPsi = new ProcessStartInfo("tar")
        {
            WorkingDirectory = payloadDir,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        tarPsi.ArgumentList.Add("-czf");
        tarPsi.ArgumentList.Add(tarPath);
        tarPsi.ArgumentList.Add("actionlint");
        using (var tarProc = Process.Start(tarPsi)!)
        {
            tarProc.WaitForExit();
            tarProc.ExitCode.Should().Be(0);
        }

        string hadolintPayload = Path.Combine(payloadDir, "hadolint-bin");
        File.WriteAllText(hadolintPayload, "#!/bin/sh\necho 'Haskell Dockerfile Linter 2.15.1'\n");
        File.SetUnixFileMode(hadolintPayload, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        string alSha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(tarPath)));
        string hlSha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(hadolintPayload)));

        string minimalPathDir = Path.Combine(_tempDir, "no-xz-bin");
        Directory.CreateDirectory(minimalPathDir);
        foreach (string tool in new[]
                 {
                     "sh", "bash", "pwd", "id", "env", "uname", "dirname", "mkdir", "mktemp",
                     "rm", "mv", "cp", "chmod", "curl", "tar", "gzip", "sha256sum", "shasum",
                     "awk", "tr", "head", "node", "dotnet", "clang", "cc", "gcc",
                     "ld", "ld.bfd", "ld.lld", "ld.gold", "lld", "dsymutil", "as", "ar", "strip", "objcopy"
                 })
        {
            string? resolved = ResolveFromSystemPath(tool);
            if (resolved is not null)
            {
                File.CreateSymbolicLink(Path.Combine(minimalPathDir, tool), resolved);
            }
        }

        (int exitCode, string combined) = RunWizardWithCustomPath(
            wizardPath,
            minimalPathDir,
            Path.Combine(_tempDir, "no-xz-cadence-bin"),
            $"file://{tarPath}",
            alSha,
            $"file://{hadolintPayload}",
            hlSha);

        exitCode.Should().Be(1);
        combined.Should().Contain("xz is required to extract ShellCheck (.tar.xz)");
    }
}
