using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Cadence.Cli.Services.Ci;

/// <summary>
/// Root schema for <c>packages/cli/src/Services/ci-local-overrides.json</c>, holding only genuinely local-only
/// execution metadata overlaid onto the workflow graph parsed from <c>.github/workflows/ci.yml</c>.
/// </summary>
public sealed class CiLocalOverrides
{
    public Dictionary<string, string> GitHubOnlyJobs { get; init; } = [];

    public Dictionary<string, CiJobOverride> Jobs { get; init; } = [];

    public Dictionary<string, CiStepOverride> Steps { get; init; } = [];
}

/// <summary>Local-only metadata overlaid onto a single job parsed from <c>ci.yml</c>.</summary>
public sealed class CiJobOverride
{
    public Dictionary<string, string>? NeedsStep { get; init; }

    public string? OnRequestOnly { get; init; }
}

/// <summary>Local-only metadata overlaid onto a single step (<c>job/name</c>) parsed from <c>ci.yml</c>.</summary>
public sealed class CiStepOverride
{
    public string? CoveredBy { get; init; }

    public string? RequiredTool { get; init; }

    public string? ToolHint { get; init; }

    public string? NotRunLocally { get; init; }

    public bool NeedsDocker { get; init; }

    public bool NeedsPostgres { get; init; }

    public bool ScopedDatabaseTest { get; init; }

    public string? Files { get; init; }

    public string? NoFilesMessage { get; init; }

    public List<string>? CleanDirectories { get; init; }

    public Dictionary<string, string>? Environment { get; init; }

    public List<CiEnvironmentIfPassedOverride>? EnvironmentIfPassed { get; init; }

    public List<string>? RestoreFiles { get; init; }

    public string? InProcessHandler { get; init; }

    public string? InProcessDisplay { get; init; }

    public string? InProcessCiText { get; init; }

    public bool InProcessForwardsBaseRef { get; init; }

    /// <summary>
    /// Optional container matrix expansion mode (<c>"docker-build"</c> or <c>"trivy-image"</c>) for
    /// <c>container-security</c> matrix steps.
    /// </summary>
    public string? ExpandContainerTargets { get; init; }

    /// <summary>
    /// Optional explicit command list replacing parsed workflow commands when local execution intentionally differs
    /// (for example <c>{AOT_RID}</c>, <c>-nologo</c>, or consolidated local <c>TestResults/gxp</c> paths).
    /// </summary>
    public List<CiCommandOverride>? Commands { get; init; }

    /// <summary>
    /// Optional per-index <c>CiText</c> overrides applied on top of workflow-derived commands without replacing the
    /// whole command list.
    /// </summary>
    public Dictionary<string, string>? CommandCiTextOverrides { get; init; }
}

/// <summary>Local-only conditional environment variable overlay.</summary>
public sealed class CiEnvironmentIfPassedOverride
{
    public string StepKey { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    public string Value { get; init; } = string.Empty;
}

/// <summary>Local-only command override entry.</summary>
public sealed class CiCommandOverride
{
    public string FileName { get; init; } = string.Empty;

    public List<string> Arguments { get; init; } = [];

    public string? CiText { get; init; }

    public List<int>? AllowedExitCodes { get; init; }

    public bool ForwardsBaseRef { get; init; }
}

/// <summary>Native AOT-safe source-generated JSON context for <see cref="CiLocalOverrides"/>.</summary>
[JsonSourceGenerationOptions(
    PropertyNameCaseInsensitive = false,
    ReadCommentHandling = System.Text.Json.JsonCommentHandling.Skip,
    AllowTrailingCommas = true)]
[JsonSerializable(typeof(CiLocalOverrides))]
public sealed partial class CiLocalOverridesJsonContext : JsonSerializerContext;
