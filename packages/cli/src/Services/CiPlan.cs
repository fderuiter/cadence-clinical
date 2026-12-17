using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

using Cadence.Compliance;
using Cadence.Kernel.Time;
using Cadence.ToolingCore.Services;

namespace Cadence.Cli.Services;

/// <summary>One process a CI step runs: a program and its arguments.</summary>
/// <param name="FileName">The program, for example <c>dotnet</c> or <c>pnpm</c>.</param>
/// <param name="Arguments">The arguments, passed one by one (no shell).</param>
/// <param name="CiText">
/// The text of the matching command in <c>.github/workflows/ci.yml</c>, when the local command differs from it (a
/// different runtime identifier or output folder, for example). <c>LocalCiPlanTests</c> checks that this text, or
/// <see cref="Display"/> when it is null, appears in the step's <c>run:</c> block.
/// </param>
/// <param name="AllowedExitCodes">Exit codes treated as success (defaults to <c>0</c> only when null).</param>
/// <param name="ForwardsBaseRef">Whether <c>cadence ci</c> appends <c>--base &lt;ref&gt;</c> when running this command.</param>
public sealed record CiCommand(
    string FileName,
    IReadOnlyList<string> Arguments,
    string? CiText = null,
    IReadOnlyList<int>? AllowedExitCodes = null,
    bool ForwardsBaseRef = false)
{
    /// <summary>The command as a person would type it.</summary>
    public string Display => string.Join(' ', Arguments.Select(QuoteArgument).Prepend(FileName));

    /// <summary>The text that must appear in the CI step (see <see cref="CiText"/>).</summary>
    public string MatchText => CiText ?? Display;

    public static string QuoteArgument(string argument) =>
        argument.Length > 0 && argument.IndexOfAny([' ', ';', '"']) < 0 ? argument : $"\"{argument}\"";
}

/// <summary>An environment variable a step's commands get when another step passed earlier in the same run.</summary>
/// <param name="StepKey">The step (<c>job/name</c>) that must have passed.</param>
/// <param name="Name">The variable.</param>
/// <param name="Value">Its value.</param>
public sealed record CiEnvironmentIfPassed(string StepKey, string Name, string Value);

/// <summary>Which files a step appends to its command, discovered when it runs.</summary>
public enum CiFileSource
{
    /// <summary>The step's command takes no file list.</summary>
    None,

    /// <summary>Files changed against the base ref (<c>git diff --name-only base...HEAD</c>), else the working tree changes.</summary>
    ChangedFiles,

    /// <summary>Files added, copied, modified or renamed against the base ref (<c>--diff-filter=ACMR</c>).</summary>
    ChangedFilesAcmr,

    /// <summary>Every regular file matching <c>Dockerfile*</c> outside <c>.venv</c> and <c>node_modules</c>.</summary>
    Dockerfiles,

    /// <summary>Every <c>*.sh</c> file outside <c>.venv</c> and <c>node_modules</c>.</summary>
    ShellScripts,
}

/// <summary>One step of a CI job and how <c>cadence ci</c> runs it locally.</summary>
/// <param name="Job">The job key in <c>ci.yml</c>, for example <c>style</c>.</param>
/// <param name="Name">The step name, exactly as in <c>ci.yml</c>.</param>
public sealed record CiStep(string Job, string Name)
{
    /// <summary>The processes the step runs, in order. It stops at the first one that fails.</summary>
    public IReadOnlyList<CiCommand> Commands { get; init; } = [];

    /// <summary>
    /// Work done in the CLI process instead of a child process, returning an exit code. It gets the repository root and
    /// the local CI options (including <see cref="LocalCiOptions.BaseRef"/>).
    /// </summary>
    public Func<string, LocalCiOptions, int>? InProcess { get; init; }

    /// <summary>Describes <see cref="InProcess"/> in the plan and the summary.</summary>
    public string? InProcessDisplay { get; init; }

    /// <summary>The text of the CI command that <see cref="InProcess"/> stands in for.</summary>
    public string? InProcessCiText { get; init; }

    /// <summary>Whether <see cref="InProcess"/> forwards <see cref="LocalCiOptions.BaseRef"/>, matching <c>SCOPE_ARGS</c> in CI.</summary>
    public bool InProcessForwardsBaseRef { get; init; }

    /// <summary>The step has <c>if: always()</c> in CI, so it runs after an earlier step of its job failed.</summary>
    public bool Always { get; init; }

    /// <summary>
    /// Another step (<c>job/name</c>) that runs the same check. When that step passed earlier in the same run, this one
    /// is reported as covered instead of running again; otherwise it runs.
    /// </summary>
    public string? CoveredBy { get; init; }

    /// <summary>
    /// A program the step needs on <c>PATH</c>. Without it the step fails unless <c>--allow-missing-tools</c> skips it with
    /// <see cref="ToolHint"/>.
    /// </summary>
    public string? RequiredTool { get; init; }

    /// <summary>How to install <see cref="RequiredTool"/>.</summary>
    public string? ToolHint { get; init; }

    /// <summary>Why the step never runs locally (it needs Docker, a GitHub token or a cache).</summary>
    public string? NotRunLocally { get; init; }

    /// <summary>The step builds or scans container images and needs a reachable Docker daemon.</summary>
    public bool NeedsDocker { get; init; }

    /// <summary>The step runs tests that need PostgreSQL (<c>CADENCE_TEST_POSTGRES</c> or <c>CADENCE_TEST_DOCKER=1</c>).</summary>
    public bool NeedsPostgres { get; init; }

    /// <summary>
    /// The step runs a filtered PostgreSQL test outside <c>dotnet-test-postgres</c>, so full-repository TRX and <c>*.database.txt</c>
    /// discovery stays scoped to <c>dotnet-test-postgres</c> and <c>compliance</c>.
    /// </summary>
    public bool ScopedDatabaseTest { get; init; }

    /// <summary>Files appended to the last command.</summary>
    public CiFileSource Files { get; init; }

    /// <summary>What happens when no file is found: the step passes with this message, as the CI script does.</summary>
    public string? NoFilesMessage { get; init; }

    /// <summary>Directories to delete before the step runs, relative to the repository root.</summary>
    public IReadOnlyList<string> CleanDirectories { get; init; } = [];

    /// <summary>Variables always set for the step's commands.</summary>
    public IReadOnlyDictionary<string, string> Environment { get; init; } = new Dictionary<string, string>();

    /// <summary>Variables set for the step's commands when another step passed first (see <see cref="CiEnvironmentIfPassed"/>).</summary>
    public IReadOnlyList<CiEnvironmentIfPassed> EnvironmentIfPassed { get; init; } = [];

    /// <summary>
    /// Tracked files the step rewrites as a side effect, relative to the repository root. They are put back as they
    /// were when the step ends, since a CI runner is thrown away but a working tree is not.
    /// </summary>
    public IReadOnlyList<string> RestoreFiles { get; init; } = [];

    /// <summary>The step's key, <c>job/name</c>.</summary>
    public string Key => $"{Job}/{Name}";
}

/// <summary>A job of <c>ci.yml</c>.</summary>
/// <param name="Key">The job key, for example <c>dotnet-test-postgres</c>.</param>
/// <param name="Name">The job's display name, exactly as in <c>ci.yml</c>.</param>
/// <param name="Steps">The job's steps that run a command, in CI order.</param>
public sealed record CiJob(string Key, string Name, IReadOnlyList<CiStep> Steps)
{
    /// <summary>Jobs that must pass first, as the job's <c>needs:</c> in CI. Selecting this job selects them too.</summary>
    public IReadOnlyList<string> Needs { get; init; } = [];

    /// <summary>
    /// For each needed job, the step whose success CI checks (<c>needs.&lt;job&gt;.outputs.test_outcome</c>). Without
    /// an entry, the whole job must pass.
    /// </summary>
    public IReadOnlyDictionary<string, string> NeedsStep { get; init; } = new Dictionary<string, string>();

    /// <summary>Why the job runs only when asked for with <c>--job</c>, or null when it runs by default.</summary>
    public string? OnRequestOnly { get; init; }
}

/// <summary>One container image built and scanned by <c>container-security</c> in <c>.github/workflows/ci.yml</c>.</summary>
public sealed record CiContainerScanTarget(string Target, string Context, string Dockerfile, string AppName)
{
    /// <summary>The local tag built and passed to Trivy (<c>cadence-&lt;target&gt;:latest</c>).</summary>
    public string ImageTag => $"cadence-{Target}:latest";
}

/// <summary>
/// The jobs and steps of <c>.github/workflows/ci.yml</c>, as <c>cadence ci</c> runs them on a developer machine while
/// GitHub Actions does not run jobs for this repository (#5017). <c>LocalCiPlanTests</c> reads <c>ci.yml</c> and fails
/// when a job or step is added, renamed, removed or changes its command without this plan following.
/// </summary>
public static class CiPlan
{
    /// <summary>The job key of the container build and Trivy scan job in <c>ci.yml</c>.</summary>
    public const string ContainerSecurityJobKey = "container-security";

    private const string Cli = "packages/cli/src/Cadence.Cli.csproj";
    private const string NativeAotPublish = "native-aot-build/Publish the CLI as Native AOT";
    private const string QualitySentinels = "repo-quality/Run repository quality sentinels";
    private const string StyleNodeInstall = "static-and-lint/Set up Node.js and pnpm";
    private const string StyleFrontendBuild = "static-and-lint/Build frontend workspace";
    private const string E2eStaticA11yJob = "e2e-static-a11y"; // deid-ignore: the ci.yml job key, not an account number
    private const string E2eLiveStackJob = "e2e-live-stack"; // deid-ignore: the ci.yml job key, not an account number
    private const string DockerBuildCiText = "docker build";
    private static readonly IReadOnlyList<CiEnvironmentIfPassed> NativeAotCacheHit =
    [
        new(NativeAotPublish, "CADENCE_CLI_CACHE_HIT", "true"),
    ];

    /// <summary>
    /// The portable runtime identifier the Native AOT publish targets: this machine's (<c>linux-x64</c> in CI), since
    /// AOT does not cross-compile. <see cref="RuntimeInformation.RuntimeIdentifier"/> can name a distribution
    /// (<c>ubuntu.24.04-x64</c>) that has no runtime pack, so the identifier is built from the OS and architecture.
    /// </summary>
    public static string AotRuntimeIdentifier
    {
        get
        {
            string os = "linux";
            if (OperatingSystem.IsWindows()) os = "win";
            else if (OperatingSystem.IsMacOS()) os = "osx";
            return $"{os}-{RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant()}";
        }
    }

    /// <summary>Jobs of <c>ci.yml</c> that act on GitHub itself and have no local meaning, with the reason.</summary>
    public static IReadOnlyDictionary<string, string> GitHubOnlyJobs { get; } = new Dictionary<string, string>
    {
        ["ci-gate"] = "aggregates pull-request and merge-group validation job outcomes into one required branch ruleset status check",
        ["classify"] = "classifies changed paths on pull requests and merge-group runs and labels same-repository pull requests through the GitHub API",
        ["release-and-archive"] = "calls the production pipeline on pushes or ref-guarded dispatches to main, release/* and v* tags",
        ["deploy-docs"] = "deploys the documentation portal to GitHub Pages on pushes or ref-guarded dispatches to main",
        ["qualify-release-candidate"] = "calls the qualification producer workflow on pushes or ref-guarded dispatches to qualification-v* tags",
    };

    /// <summary>Active 2+8 runtime container targets scanned by <c>.github/workflows/ci.yml</c> on pushes and default runs.</summary>
    public static IReadOnlyList<CiContainerScanTarget> ActiveContainerScanTargets { get; } =
    [
        new("gateway", ".", "docker/Dockerfile.dotnet", "gateway"),
        new("platform-host", ".", "docker/Dockerfile.dotnet", "platform-host"),
        new("beacon-portal", ".", "docker/Dockerfile.dotnet", "beacon-portal"),
        new("kernel-api", ".", "docker/Dockerfile.dotnet", "kernel-api"),
        new("sce-python", "docker/sce/python", "docker/sce/python/Dockerfile", ""),
        new("sce-r", "docker/sce/r", "docker/sce/r/Dockerfile", ""),
    ];

    /// <summary>Full container matrix targets scanned by <c>.github/workflows/nightly-assurance.yml</c> (and targeted by <c>ci.yml</c> when modified).</summary>
    public static IReadOnlyList<CiContainerScanTarget> ContainerScanTargets { get; } =
    [
        new("gateway", ".", "docker/Dockerfile.dotnet", "gateway"),
        new("designer", ".", "docker/Dockerfile.dotnet", "designer"),
        new("platform-host", ".", "docker/Dockerfile.dotnet", "platform-host"),
        new("beacon-portal", ".", "docker/Dockerfile.dotnet", "beacon-portal"),
        new("etmf", ".", "docker/Dockerfile.dotnet", "etmf"),
        new("interop", ".", "docker/Dockerfile.dotnet", "interop"),
        new("quality", ".", "docker/Dockerfile.dotnet", "quality"),
        new("notifications", ".", "docker/Dockerfile.dotnet", "notifications"),
        new("ctms", ".", "docker/Dockerfile.dotnet", "ctms"),
        new("safety", ".", "docker/Dockerfile.dotnet", "safety"),
        new("tickets", ".", "docker/Dockerfile.dotnet", "tickets"),
        new("eisf", ".", "docker/Dockerfile.dotnet", "eisf"),
        new("econsent", ".", "docker/Dockerfile.dotnet", "econsent"),
        new("org", ".", "docker/Dockerfile.dotnet", "org"),
        new("fileshare", ".", "docker/Dockerfile.dotnet", "fileshare"),
        new("imaging", ".", "docker/Dockerfile.dotnet", "imaging"),
        new("knowledge", ".", "docker/Dockerfile.dotnet", "knowledge"),
        new("payments", ".", "docker/Dockerfile.dotnet", "payments"),
        new("kernel-api", ".", "docker/Dockerfile.dotnet", "kernel-api"),
        new("sce-python", "docker/sce/python", "docker/sce/python/Dockerfile", ""),
        new("sce-r", "docker/sce/r", "docker/sce/r/Dockerfile", ""),
    ];

    /// <summary>
    /// File globs in <c>.github/workflows/ci.yml</c> (<c>classify</c>) excluded from setting <c>container_scan=true</c> on pull requests and merge-group runs.
    /// </summary>
    public static IReadOnlyList<string> ContainerScanExcludedGlobs { get; } =
    [
        "packages/cli/**/*.cs",
    ];

    /// <summary>
    /// File globs in <c>.github/workflows/ci.yml</c> (<c>classify</c>) that set <c>container_scan=true</c> on pull requests and merge-group runs.
    /// </summary>
    public static IReadOnlyList<string> ContainerScanTriggerGlobs { get; } =
    [
        "docker/Dockerfile.dotnet",
        "docker/sce/python/*",
        "docker/sce/r/*",
        "Dockerfile*",
        "*/Dockerfile*",
        ".dockerignore",
        ".github/workflows/ci.yml",
        ".config/dotnet-tools.json",
        "Cadence.slnx",
        "global.json",
        ".editorconfig",
        "BannedSymbols.txt",
        "tests/architecture/BannedSymbols.Http.txt",
        "Directory.Build.props",
        "Directory.Build.targets",
        "Directory.Packages.props",
        "NuGet.Config",
        "*.csproj",
        "apps/**/*.cs",
        "packages/**/*.cs",
        "platform/**/*.cs",
        "products/**/*.cs",
    ];

    /// <summary>Whether a repository-relative path matches <see cref="ContainerScanTriggerGlobs"/> (and not <see cref="ContainerScanExcludedGlobs"/>) as bash <c>case</c> evaluates them.</summary>
    public static bool IsContainerScanTrigger(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string normalized = path.Replace('\\', '/').Trim();
        while (normalized.StartsWith("./", StringComparison.Ordinal))
        {
            normalized = normalized[2..];
        }

        normalized = normalized.TrimStart('/');
        if (normalized.Length == 0)
        {
            return false;
        }

        if (normalized.StartsWith("packages/cli/", StringComparison.Ordinal)
            && normalized["packages/cli/".Length..].Contains('/', StringComparison.Ordinal)
            && normalized.EndsWith(".cs", StringComparison.Ordinal))
        {
            return false;
        }

        return normalized == "docker/Dockerfile.dotnet"
            || normalized.StartsWith("docker/sce/python/", StringComparison.Ordinal)
            || normalized.StartsWith("docker/sce/r/", StringComparison.Ordinal)
            || normalized.StartsWith("Dockerfile", StringComparison.Ordinal)
            || normalized.Contains("/Dockerfile", StringComparison.Ordinal)
            || normalized.EndsWith(".csproj", StringComparison.Ordinal)
            || (normalized.StartsWith("apps/", StringComparison.Ordinal)
                && normalized["apps/".Length..].Contains('/', StringComparison.Ordinal)
                && normalized.EndsWith(".cs", StringComparison.Ordinal))
            || (normalized.StartsWith("packages/", StringComparison.Ordinal)
                && normalized["packages/".Length..].Contains('/', StringComparison.Ordinal)
                && normalized.EndsWith(".cs", StringComparison.Ordinal))
            || (normalized.StartsWith("platform/", StringComparison.Ordinal)
                && normalized["platform/".Length..].Contains('/', StringComparison.Ordinal)
                && normalized.EndsWith(".cs", StringComparison.Ordinal))
            || (normalized.StartsWith("products/", StringComparison.Ordinal)
                && normalized["products/".Length..].Contains('/', StringComparison.Ordinal)
                && normalized.EndsWith(".cs", StringComparison.Ordinal))
            || normalized is ".dockerignore"
                or ".github/workflows/ci.yml"
                or ".config/dotnet-tools.json"
                or "Cadence.slnx"
                or "global.json"
                or ".editorconfig"
                or "BannedSymbols.txt"
                or "tests/architecture/BannedSymbols.Http.txt"
                or "Directory.Build.props"
                or "Directory.Build.targets"
                or "Directory.Packages.props"
                or "NuGet.Config";
    }

    /// <summary>The jobs, in the order <c>cadence ci</c> runs them.</summary>
    public static IReadOnlyList<CiJob> Jobs { get; } = BuildJobs();

    private static CiCommand Dotnet(params string[] args) => new("dotnet", args);

    private static CiCommand Pnpm(params string[] args) => new("pnpm", args)
    {
        CiText = string.Join(' ', args.Prepend("pnpm")),
    };

    /// <summary><c>dotnet run --no-build --configuration Release --project packages/cli/... -- args</c>, as <c>dotnet-quality</c> calls the CLI.</summary>
    private static CiCommand CadenceCliNoBuild(params string[] args) =>
        Dotnet(["run", "--no-build", "--configuration", "Release", "--project", Cli, "--", .. args]);

    /// <summary><c>node scripts/run-cli.js args</c>, as the Node-equipped CI steps call the CLI.</summary>
    private static CiCommand NodeCli(params string[] args) =>
        new("node", ["scripts/run-cli.js", .. args]);

    private static List<CiJob> BuildJobs()
    {
        var nativeAotBuild = new CiJob("native-aot-build", "Native AOT Compilation",
        [
            new("native-aot-build", "Publish the CLI as Native AOT")
            {
                Commands =
                [
                    Dotnet("publish", Cli, "-c", "Release", "-r", AotRuntimeIdentifier, "-o", "./bin")
                        with { CiText = $"dotnet publish {Cli} -c Release -r linux-x64 -o ./bin" },
                ],
            },
        ]);

        var staticAndLint = new CiJob("static-and-lint", "Static and Lint Verification",
        [
            new("static-and-lint", "Set up Node.js and pnpm") { Commands = [Pnpm("install", "--frozen-lockfile")] },
            new("static-and-lint", "Run actionlint")
            {
                RequiredTool = "actionlint",
                ToolHint = $"provision actionlint {CliLinterGateService.ActionlintVersion} into .cadence/bin via 'pnpm cadence doctor --auto-fix'",
                EnvironmentIfPassed = NativeAotCacheHit,
                Commands = [NodeCli("check", "actionlint")],
            },
            new("static-and-lint", "Build frontend workspace") { Commands = [Pnpm("build")] },
            new("static-and-lint", "Run frontend style and lint")
            {
                EnvironmentIfPassed = NativeAotCacheHit,
                Commands =
                [
                    Pnpm("exec", "prettier", "--check", "--ignore-path", ".prettierignore", "**/*.{js,jsx,ts,tsx,mjs,cjs,mts,cts,vue,json,css,md,yaml,yml}")
                        with { CiText = "pnpm exec prettier --check --ignore-path .prettierignore \"**/*.{js,jsx,ts,tsx,mjs,cjs,mts,cts,vue,json,css,md,yaml,yml}\"" },
                    NodeCli("check", "eslint"),
                    Pnpm("-r", "typecheck"),
                ],
            },
            new("static-and-lint", "Run frontend constitution policy and dependency gates")
            {
                Commands =
                [
                    Pnpm("frontend:policy"),
                    Pnpm("frontend:dependencies"),
                ],
            },
            new("static-and-lint", "Run frontend constitution RuleTester and component tests")
            {
                Commands =
                [
                    Pnpm("frontend:test-rules"),
                    Pnpm("--filter", "ui", "exec", "vitest", "run", "tests/clinical-primitives.test.ts", "tests/clinical-workflows.test.ts"),
                    Pnpm("--filter", "web", "exec", "vitest", "run", "src/modules/_reference/pages/VisitNotesReferencePage.test.ts"),
                ],
            },
            new("static-and-lint", "Build and enforce initial JavaScript budget")
            {
                Commands = [Pnpm("frontend:bundle")],
            },
            new("static-and-lint", "Run Hadolint on Dockerfiles")
            {
                RequiredTool = "hadolint",
                ToolHint = $"provision hadolint {CliLinterGateService.HadolintVersion} into .cadence/bin via 'pnpm cadence doctor --auto-fix'",
                EnvironmentIfPassed = NativeAotCacheHit,
                Commands = [NodeCli("check", "hadolint")],
            },
            new("static-and-lint", "Validate Docker Compose configuration")
            {
                RequiredTool = "docker",
                NeedsDocker = false,
                ToolHint = "install Docker CLI to validate Docker Compose files (docs/LOCAL_DEV_ENVIRONMENT.md)",
                Commands = [new CiCommand("docker", ["compose", "-f", "docker/docker-compose.yml", "config", "-q"])],
            },
            new("static-and-lint", "Run ShellCheck on shell scripts")
            {
                RequiredTool = "shellcheck",
                ToolHint = $"provision shellcheck {CliLinterGateService.ShellcheckVersion} into .cadence/bin via 'pnpm cadence doctor --auto-fix' (or pass --allow-missing-tools to skip)",
                EnvironmentIfPassed = NativeAotCacheHit,
                Commands = [NodeCli("check", "shellcheck")],
            },
            new("static-and-lint", "Run installer checksum tests")
            {
                RequiredTool = "bash",
                ToolHint = "install bash (Git for Windows includes it)",
                Commands = [new CiCommand("bash", ["scripts/test_installer_checksums.sh"])],
            },
            new("static-and-lint", "Run Markdown validation")
            {
                EnvironmentIfPassed = NativeAotCacheHit,
                Commands = [NodeCli("check", "markdown")],
            },
            new("static-and-lint", "Validate web API clients against OpenAPI types")
            {
                EnvironmentIfPassed = NativeAotCacheHit,
                Commands = [NodeCli("check", "api-clients")],
            },
        ])
        {
            Needs = ["classify", "native-aot-build"],
        };

        var repoQuality = new CiJob("repo-quality", "Repository Quality & Sentinel Checks",
        [
            new("repo-quality", "Guard against dirty derived governance artifacts")
            {
                NotRunLocally = "pull_request-only GitHub guard inspects github.base_ref and github.head_ref against derived governance outputs",
            },
            new("repo-quality", "Run repository quality sentinels")
            {
                EnvironmentIfPassed = NativeAotCacheHit,
                Commands =
                [
                    NodeCli(
                        "check",
                        "--exclude", "prettier",
                        "--exclude", "eslint",
                        "--exclude", "typecheck",
                        "--exclude", "actionlint",
                        "--exclude", "hadolint",
                        "--exclude", "shellcheck",
                        "--exclude", "api-clients",
                        "--exclude", "vulnerabilities",
                        "--exclude", "public-bundle",
                        "--exclude", "architecture-tests",
                        "--exclude", "unit-tests",
                        "--exclude", "dotnet-format",
                        "--exclude", "dotnet-format-style",
                        "--exclude", "openapi",
                        "--exclude", "schema-doc") with { ForwardsBaseRef = true },
                ],
            },
        ])
        {
            Needs = ["native-aot-build"],
        };

        var dotnetBuild = new CiJob("dotnet-build", ".NET 11 Solution Build",
        [
            new("dotnet-build", "Restore NuGet Packages") { Commands = [Dotnet("restore", "Cadence.slnx")] },
            new("dotnet-build", "Build .NET 11 Solution") { Commands = [Dotnet("build", "Cadence.slnx", "--configuration", "Release", "--no-restore")] },
        ])
        {
            Needs = ["classify"],
        };

        var dotnetQuality = new CiJob("dotnet-quality", ".NET Quality & Sentinel Checks",
        [
            new("dotnet-quality", "Run .NET quality sentinels")
            {
                Commands =
                [
                    CadenceCliNoBuild("check", "dotnet-format"),
                    CadenceCliNoBuild("check", "dotnet-format-style"),
                    CadenceCliNoBuild("check", "openapi"),
                    CadenceCliNoBuild("check", "schema-doc"),
                ],
            },
        ])
        {
            Needs = ["classify", "dotnet-build"],
        };

        var docsBuild = new CiJob("docs-build", "Documentation Compilation",
        [
            new("docs-build", "Set up Node.js and pnpm") { CoveredBy = StyleNodeInstall, Commands = [Pnpm("install", "--frozen-lockfile")] },
            new("docs-build", "Build UI package") { CoveredBy = StyleFrontendBuild, Commands = [Pnpm("--filter", "ui", "build")] },
            new("docs-build", "Run documentation compilation") { Commands = [Pnpm("docs:build")] },
            new("docs-build", "Build and stage co-hosted interactive demos") { Commands = [Pnpm("docs:stage-demos")] },
            new("docs-build", "Verify public bundles")
            {
                EnvironmentIfPassed = NativeAotCacheHit,
                Commands = [NodeCli("check", "public-bundle")],
            },
        ])
        {
            Needs = ["classify", "native-aot-build"],
        };

        var security = new CiJob("security", "Security and Vulnerability Audit",
        [
            new("security", "Run dependency audit")
            {
                Always = true,
                EnvironmentIfPassed = NativeAotCacheHit,
                Commands = [Dotnet("restore", "Cadence.slnx"), NodeCli("check", "vulnerabilities")],
            },
            new("security", "Run secret detection")
            {
                Always = true,
                CoveredBy = QualitySentinels,
                EnvironmentIfPassed = NativeAotCacheHit,
                Commands =
                [
                    NodeCli("check", "clean-secrets"),
                    NodeCli("check", "security") with { ForwardsBaseRef = true },
                ],
            },
            new("security", "Run DEID compliance scan")
            {
                Always = true,
                CoveredBy = QualitySentinels,
                EnvironmentIfPassed = NativeAotCacheHit,
                Commands = [NodeCli("check", "deid") with { ForwardsBaseRef = true }],
            },
        ])
        {
            Needs = ["native-aot-build"],
        };

        var containerSecurity = new CiJob(ContainerSecurityJobKey, "Container Build & Vulnerability Scan",
        [
            new(ContainerSecurityJobKey, "Build container image for security scan")
            {
                NeedsDocker = true,
                Commands =
                [
                    .. ContainerScanTargets.Select(t => new CiCommand(
                        "docker",
                        string.IsNullOrEmpty(t.AppName)
                            ? ["build", "-t", t.ImageTag, "-f", t.Dockerfile, t.Context]
                            : ["build", "-t", t.ImageTag, "-f", t.Dockerfile, "--target", "runtime", "--build-arg", $"APP_NAME={t.AppName}", t.Context],
                        CiText: DockerBuildCiText)),
                ],
            },
            new(ContainerSecurityJobKey, "Run container vulnerability scan")
            {
                RequiredTool = "trivy",
                NeedsDocker = true,
                ToolHint = "install Trivy on PATH (for example 'brew install trivy' or your system package manager)",
                Commands =
                [
                    .. ContainerScanTargets.Select(t => new CiCommand(
                        "trivy",
                        ["image", "--exit-code", "1", "--ignore-unfixed", "--pkg-types", "os,library", "--severity", "CRITICAL,HIGH", t.ImageTag],
                        CiText: "trivy image")),
                ],
            },
            new(ContainerSecurityJobKey, "Upload Trivy scan results to GitHub Security tab")
            {
                NotRunLocally = "uploads Trivy SARIF files to GitHub Code Scanning",
            },
        ])
        {
            Needs = ["classify"],
        };

        var frontend = new CiJob("unit-tests", "Frontend Unit Tests",
        [
            new("unit-tests", "Set up Node.js and pnpm") { CoveredBy = StyleNodeInstall, Commands = [Pnpm("install", "--frozen-lockfile")] },
            new("unit-tests", "Build UI package") { CoveredBy = StyleFrontendBuild, Commands = [Pnpm("--filter", "ui", "build")] },
            new("unit-tests", "Run frontend unit tests")
            {
                Always = true,
                CleanDirectories = ["TestResults/gxp-frontend"],
                Environment = new Dictionary<string, string>
                {
                    ["CADENCE_TEST_EVIDENCE_DIR"] = "TestResults/gxp-frontend",
                },
                Commands =
                [
                    Pnpm("-r", "test"),
                    Pnpm("exec", "vitest", "run", "--config", "vitest.config.mjs"),
                ],
            },
        ])
        {
            Needs = ["classify"],
        };

        var dotnetTestUnit = new CiJob("dotnet-test-unit", ".NET 11 Unit & Architecture xUnit Tests",
        [
            new("dotnet-test-unit", "Run Cadence.UnitTests")
            {
                Always = true,
                CleanDirectories = ["TestResults/gxp-unit"],
                Environment = new Dictionary<string, string>
                {
                    ["CADENCE_TEST_EVIDENCE_DIR"] = "TestResults/gxp-unit",
                },
                Commands =
                [
                    Dotnet("test", "tests/Cadence.UnitTests/Cadence.UnitTests.csproj", "--configuration", "Release", "--no-build", "--blame-hang-timeout", "3m",
                        "--results-directory", "TestResults/gxp-unit", "--logger", "trx;LogFilePrefix=gxp_unit"),
                ],
            },
            new("dotnet-test-unit", "Run Cadence.ArchitectureTests")
            {
                Always = true,
                Environment = new Dictionary<string, string>
                {
                    ["CADENCE_TEST_EVIDENCE_DIR"] = "TestResults/gxp-unit",
                },
                Commands =
                [
                    Dotnet("test", "tests/Cadence.ArchitectureTests/Cadence.ArchitectureTests.csproj", "--configuration", "Release", "--no-build", "--blame-hang-timeout", "3m",
                        "--results-directory", "TestResults/gxp-unit", "--logger", "trx;LogFilePrefix=gxp_arch"),
                ],
            },
            new("dotnet-test-unit", "Run Cadence.Architecture.Tests")
            {
                Always = true,
                Environment = new Dictionary<string, string>
                {
                    ["CADENCE_TEST_EVIDENCE_DIR"] = "TestResults/gxp-unit",
                },
                Commands =
                [
                    Dotnet("test", "tests/architecture/Cadence.Architecture.Tests.csproj", "--configuration", "Release", "--no-build", "--blame-hang-timeout", "3m",
                        "--results-directory", "TestResults/gxp-unit", "--logger", "trx;LogFilePrefix=gxp_arch_mod"),
                ],
            },
            new("dotnet-test-unit", "Run Cadence.Kernel.ConsumerTests")
            {
                Always = true,
                Environment = new Dictionary<string, string>
                {
                    ["CADENCE_TEST_EVIDENCE_DIR"] = "TestResults/gxp-unit",
                },
                Commands =
                [
                    Dotnet("test", "packages/kernel/consumer-tests/Cadence.Kernel.ConsumerTests/Cadence.Kernel.ConsumerTests.csproj", "--configuration", "Release", "--no-build", "--blame-hang-timeout", "3m",
                        "--results-directory", "TestResults/gxp-unit", "--logger", "trx;LogFilePrefix=gxp_kernel_consumer"),
                ],
            },
            new("dotnet-test-unit", "Verify .NET Unit TRX Evidence")
            {
                RequiredTool = "bash",
                ToolHint = "install bash to verify unit/architecture/consumer TRX evidence",
                Commands =
                [
                    new CiCommand("bash", ["scripts/test-check-dotnet-unit-test-results.sh"]),
                    new CiCommand("bash", ["scripts/check-dotnet-unit-test-results.sh", "TestResults/gxp-unit"]),
                ],
            },
        ])
        {
            Needs = ["classify", "dotnet-build"],
        };

        var dotnetTestPostgres = new CiJob("dotnet-test-postgres", ".NET 11 PostgreSQL Integration & E2E Tests",
        [
            new("dotnet-test-postgres", "Run Cadence.IntegrationTests")
            {
                // The TRX files go where 'gxp sync' writes them, so the compliance job builds the RTM from this run
                // instead of running every test a second time.
                Always = true,
                NeedsPostgres = true,
                CleanDirectories = [RtmGeneratorService.DefaultResultsDir],
                Commands =
                [
                    Dotnet("test", "tests/Cadence.IntegrationTests/Cadence.IntegrationTests.csproj", "--configuration", "Release", "-nologo", "--no-build", "--blame-hang-timeout", "3m",
                        "--results-directory", RtmGeneratorService.DefaultResultsDir, "--logger", "trx;LogFilePrefix=gxp_integration")
                        with
                        {
                            CiText = $"dotnet test tests/Cadence.IntegrationTests/Cadence.IntegrationTests.csproj --configuration Release --no-build --blame-hang-timeout 3m --results-directory {RtmGeneratorService.DefaultResultsDir} --logger \"trx;LogFilePrefix=gxp_integration\"",
                        },
                ],
            },
            new("dotnet-test-postgres", "Run Cadence.E2ETests")
            {
                Always = true,
                NeedsPostgres = true,
                Commands =
                [
                    Dotnet("test", "tests/Cadence.E2ETests/Cadence.E2ETests.csproj", "--configuration", "Release", "-nologo", "--no-build", "--blame-hang-timeout", "3m",
                        "--results-directory", RtmGeneratorService.DefaultResultsDir, "--logger", "trx;LogFilePrefix=gxp_e2e")
                        with
                        {
                            CiText = $"dotnet test tests/Cadence.E2ETests/Cadence.E2ETests.csproj --configuration Release --no-build --blame-hang-timeout 3m --results-directory {RtmGeneratorService.DefaultResultsDir} --logger \"trx;LogFilePrefix=gxp_e2e\"",
                        },
                ],
            },
            new("dotnet-test-postgres", "Fail the run when a PostgreSQL test did not execute")
            {
                // Runs the shell gate self-test and invokes SyncGxPService.VerifyDatabaseEvidence in-process so unit-only
                // TRX reports or missing *.database.txt files fail unless --allow-db-skip (or --allow-skip) is passed.
                NeedsPostgres = true,
                RequiredTool = "bash",
                ToolHint = "install bash to run the shell gate self-test; SyncGxPService.VerifyDatabaseEvidence checks TRX and *.database.txt reports",
                Commands = [new CiCommand("bash", ["scripts/test-check-database-test-results.sh"])],
                InProcess = (repoRoot, options) =>
                {
                    if (options.AllowDbSkip)
                    {
                        return 0;
                    }

                    string results = Path.Combine(repoRoot, RtmGeneratorService.DefaultResultsDir);
                    return SyncGxPService.VerifyDatabaseEvidence(results, RtmGeneratorService.DefaultResultsDir, repoRoot) ? 0 : 1;
                },
                InProcessDisplay = $"verify no PostgreSQL test in {RtmGeneratorService.DefaultResultsDir} was skipped and *.database.txt evidence was recorded",
                InProcessCiText = "bash scripts/check-database-test-results.sh",
            },
        ])
        {
            Needs = ["classify", "dotnet-build"],
        };

        var e2eStaticA11y = new CiJob(E2eStaticA11yJob, "Static & Accessibility E2E Testing",
        [
            new(E2eStaticA11yJob, "Set up Node.js and pnpm") { CoveredBy = StyleNodeInstall, Commands = [Pnpm("install", "--frozen-lockfile")] },
            new(E2eStaticA11yJob, "Install Playwright Browsers")
            {
                NotRunLocally = "cadence ci does not download browsers; run 'pnpm --filter web exec playwright install chromium' once yourself",
            },
            new(E2eStaticA11yJob, "Build UI package") { CoveredBy = StyleFrontendBuild, Commands = [Pnpm("--filter", "ui", "build")] },
            new(E2eStaticA11yJob, "Run Documentation Portal E2E Accessibility Tests")
            {
                Environment = new Dictionary<string, string>
                {
                    ["CADENCE_TEST_EVIDENCE_DIR"] = RtmGeneratorService.DefaultResultsDir,
                },
                Commands = [Pnpm("--filter", "subject-portal", "test:e2e:docs-portal")],
            },
            new(E2eStaticA11yJob, "Run Subject Portal E2E Accessibility Tests")
            {
                Environment = new Dictionary<string, string>
                {
                    ["CADENCE_TEST_EVIDENCE_DIR"] = RtmGeneratorService.DefaultResultsDir,
                },
                Commands = [Pnpm("--filter", "subject-portal", "test:e2e")],
            },
            new(E2eStaticA11yJob, "Run Web Application E2E Accessibility Tests")
            {
                Environment = new Dictionary<string, string>
                {
                    ["CADENCE_TEST_BROWSER"] = "1",
                    ["CADENCE_TEST_EVIDENCE_DIR"] = RtmGeneratorService.DefaultResultsDir,
                },
                Commands = [Pnpm("--filter", "web", "test:e2e")],
            },
        ])
        {
            Needs = ["classify", "docs-build"],
        };

        var e2eLiveStack = new CiJob(E2eLiveStackJob, "Live Stack & Workflow E2E Testing",
        [
            new(E2eLiveStackJob, "Set up Node.js and pnpm") { CoveredBy = StyleNodeInstall, Commands = [Pnpm("install", "--frozen-lockfile")] },
            new(E2eLiveStackJob, "Install Playwright Browsers")
            {
                NotRunLocally = "cadence ci does not download browsers; run 'pnpm --filter web exec playwright install chromium' once yourself",
            },
            new(E2eLiveStackJob, "Build UI package") { CoveredBy = StyleFrontendBuild, Commands = [Pnpm("--filter", "ui", "build")] },
            new(E2eLiveStackJob, "Run Browser-to-Database Correction Integration Test")
            {
                NeedsPostgres = true,
                ScopedDatabaseTest = true,
                Environment = new Dictionary<string, string> { ["CADENCE_TEST_BROWSER"] = "1" },
                Commands =
                [
                    Dotnet("test", "tests/Cadence.IntegrationTests/Cadence.IntegrationTests.csproj", "--configuration", "Release",
                        "--blame-hang-timeout", "3m",
                        "--filter", "FullyQualifiedName~BrowserCorrectionReachesTheDatabaseWithItsReason",
                        "--results-directory", RtmGeneratorService.DefaultResultsDir, "--logger", "trx;LogFilePrefix=gxp_browser")
                        with
                        {
                            CiText = "dotnet test tests/Cadence.IntegrationTests/Cadence.IntegrationTests.csproj --configuration Release --blame-hang-timeout 3m --filter FullyQualifiedName~BrowserCorrectionReachesTheDatabaseWithItsReason --results-directory TestResults/gxp-browser --logger \"trx;LogFilePrefix=gxp_browser\"",
                        },
                ],
            },
            new(E2eLiveStackJob, "Run Live Postgres SigningProxy E2E Workflow Tests")
            {
                NeedsPostgres = true,
                ScopedDatabaseTest = true,
                Environment = new Dictionary<string, string> { ["CADENCE_TEST_BROWSER"] = "1" },
                Commands =
                [
                    Dotnet("test", "tests/Cadence.E2ETests/Cadence.E2ETests.csproj", "--configuration", "Release",
                        "--blame-hang-timeout", "5m",
                        "--filter", "FullyQualifiedName~LiveStackBrowserE2ETests",
                        "--results-directory", RtmGeneratorService.DefaultResultsDir, "--logger", "trx;LogFilePrefix=gxp_live_browser")
                        with
                        {
                            CiText = "dotnet test tests/Cadence.E2ETests/Cadence.E2ETests.csproj --configuration Release --blame-hang-timeout 5m --filter FullyQualifiedName~LiveStackBrowserE2ETests --results-directory TestResults/gxp-browser --logger \"trx;LogFilePrefix=gxp_live_browser\"",
                        },
                ],
            },
        ])
        {
            Needs = ["classify"],
        };

        var compliance = new CiJob("compliance", "GxP Compliance & Qualification Reporting",
        [
            new("compliance", "Set up Node.js and pnpm") { CoveredBy = StyleNodeInstall, Commands = [Pnpm("install", "--frozen-lockfile")] },
            new("compliance", "Verify Downloaded .NET TRX Evidence")
            {
                NeedsPostgres = true,
                RequiredTool = "bash",
                ToolHint = "install bash to verify .NET unit and PostgreSQL TRX evidence before compliance reporting",
                Commands =
                [
                    new CiCommand("bash", ["scripts/check-dotnet-unit-test-results.sh", "TestResults/gxp-unit"],
                        CiText: "bash scripts/check-dotnet-unit-test-results.sh TestResults/gxp/dotnet-unit"),
                    new CiCommand("bash", ["scripts/check-database-test-results.sh"]),
                ],
            },
            new("compliance", "Generate Compliance Reports")
            {
                // A feature branch writes a preview and validates its tags, results, and PostgreSQL evidence; only snapshot
                // mode writes docs/SDLC (ADR-2532). Unknown requirement IDs, failing tagged tests, skipped database tests,
                // and missing *.database.txt files fail unless --allow-db-skip is set outside snapshot mode.
                InProcess = (repoRoot, options) =>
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
                        outputDir: outputDir, draft: draft, validateOnly: false, reportPath: results, repoRoot: repoRoot,
                        honorDraftEnvironment: false, evidence: RtmEvidenceContext.Capture(repoRoot, "pnpm cadence ci", SystemClock.Instance));
                    if (generated != 0)
                    {
                        return generated;
                    }

                    int validated = RtmGeneratorService.GenerateRtm(
                        outputDir: "docs/SDLC", draft: draft, validateOnly: true, reportPath: results, repoRoot: repoRoot, honorDraftEnvironment: false,
                        requireCurrentSnapshot: snapshot, requireRecordedEvidence: true);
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
                },
                InProcessDisplay = $"generate the RTM and IQ/OQ/PQ report from {RtmGeneratorService.DefaultResultsDir} into {GxpSnapshotPolicy.PreviewDir} " +
                    $"(docs/SDLC with {GxpSnapshotPolicy.SnapshotEnvironmentVariable}=1) and validate tags, results, and PostgreSQL evidence; nothing is staged",
                InProcessCiText = "node scripts/run-cli.js gxp sync --results-dir TestResults/gxp",
            },
            new("compliance", "Check GxP Snapshot Policy")
            {
                // A feature branch must not change the snapshot. In snapshot mode the regenerated documents are compared
                // with the snapshot instead, ignoring the evidence block, and a match is put back to the staged copy.
                InProcess = (repoRoot, options) => GxpSnapshotGuardService.Check(repoRoot, preCommit: false, baseRef: options.BaseRef),
                InProcessDisplay = $"refuse branch changes to the generated GxP snapshot ({GxpSnapshotPolicy.SnapshotEnvironmentVariable}=1: compare the regenerated documents with it)",
                InProcessCiText = "node scripts/run-cli.js check gxp-snapshot",
                InProcessForwardsBaseRef = true,
            },
        ])
        {
            Needs = ["classify", "native-aot-build", "unit-tests", "dotnet-test-unit", "dotnet-test-postgres", E2eStaticA11yJob, E2eLiveStackJob],
            NeedsStep = new Dictionary<string, string>
            {
                ["unit-tests"] = "unit-tests/Run frontend unit tests",
            },
        };

        return [nativeAotBuild, staticAndLint, repoQuality, dotnetBuild, dotnetQuality, docsBuild, security, containerSecurity, frontend, dotnetTestUnit, dotnetTestPostgres, e2eStaticA11y, e2eLiveStack, compliance];
    }

    /// <summary>
    /// The jobs to run for the given <c>--job</c> keys, in plan order: every job that is not on request only when none
    /// is given, and each named job's <see cref="CiJob.Needs"/> otherwise.
    /// </summary>
    /// <exception cref="ArgumentException">A key names no job.</exception>
    public static IReadOnlyList<CiJob> Select(IReadOnlyCollection<string> jobKeys)
    {
        if (jobKeys.Count == 0)
        {
            return [.. Jobs.Where(j => j.OnRequestOnly is null)];
        }

        var wanted = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Queue<string>();
        foreach (var key in jobKeys)
        {
            var job = Jobs.FirstOrDefault(j => j.Key == key)
                ?? throw new ArgumentException(GitHubOnlyJobs.TryGetValue(key, out var why)
                    ? $"Job '{key}' {why}, so it has no local equivalent."
                    : $"Unknown job '{key}'. Jobs: {string.Join(", ", Jobs.Select(j => j.Key))}.");
            if (wanted.Add(job.Key))
            {
                pending.Enqueue(job.Key);
            }
        }

        while (pending.Count > 0)
        {
            string currentKey = pending.Dequeue();
            var current = Jobs.First(j => j.Key == currentKey);
            foreach (string need in current.Needs.Where(need => !GitHubOnlyJobs.ContainsKey(need)))
            {
                if (wanted.Add(need))
                {
                    pending.Enqueue(need);
                }
            }
        }

        return [.. Jobs.Where(j => wanted.Contains(j.Key))];
    }
}
