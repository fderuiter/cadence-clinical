using System;
using System.Collections.Generic;
using System.Linq;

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
