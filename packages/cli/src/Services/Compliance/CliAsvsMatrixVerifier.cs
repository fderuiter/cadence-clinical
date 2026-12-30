using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Cadence.Cli.Services.Compliance;

/// <summary>Result returned by <see cref="CliAsvsMatrixVerifier"/>.</summary>
public sealed record AsvsMatrixVerificationResult(
    bool Verified,
    string MatrixPath,
    int ChaptersChecked,
    int ControlsChecked,
    int ExclusionsChecked,
    IReadOnlyList<string> Errors);

/// <summary>
/// Offline, DB-free Native AOT verifier for <c>docs/compliance/asvs-control-matrix.json</c>
/// (<c>PLAT-NFR-701</c>, <c>CORE-NFR-702</c>).
/// </summary>
public static class CliAsvsMatrixVerifier
{
    /// <summary>Default repository-relative path to the canonical ASVS 5.0.0 control matrix.</summary>
    public const string DefaultRelativeMatrixPath = "docs/compliance/asvs-control-matrix.json";

    /// <summary>Default repository-relative path to the JSON Schema governing the ASVS matrix.</summary>
    public const string DefaultRelativeSchemaPath = "docs/compliance/asvs-control-matrix.schema.json";

    /// <summary>All 16 applicable ASVS 5.0.0 chapters (V17 WebRTC is formally recorded in exclusions).</summary>
    public static readonly string[] RequiredChapterIds =
    [
        "V1", "V2", "V3", "V4", "V5", "V6", "V7", "V8",
        "V9", "V10", "V11", "V12", "V13", "V14", "V15", "V16",
    ];

    /// <summary>All 5 designated L3 control categories mandated by <c>PLAT-NFR-701</c>.</summary>
    public static readonly string[] RequiredDesignatedL3Categories =
    [
        "Authentication",
        "Sessions",
        "Isolation",
        "Disclosure",
        "Integrity",
    ];

    private static readonly HashSet<string> ValidAsvsLevels = new(StringComparer.Ordinal) { "L2", "L3" };

    private static readonly HashSet<string> ValidVerificationMethods = new(StringComparer.Ordinal)
    {
        "AutomatedTest",
        "ArchitectureTest",
        "IntegrationTest",
        "CliGate",
    };

    private static readonly HashSet<string> ValidL3Categories = new(RequiredDesignatedL3Categories, StringComparer.Ordinal);

    /// <summary>Verifies the ASVS 5.0.0 control matrix, exclusions, and all referenced repository evidence paths.</summary>
    public static AsvsMatrixVerificationResult Verify(string repoRoot, string? matrixPath = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        string resolvedPath = string.IsNullOrWhiteSpace(matrixPath)
            ? Path.Combine(repoRoot, DefaultRelativeMatrixPath)
            : Path.GetFullPath(matrixPath);

        var errors = new List<string>();
        if (!File.Exists(resolvedPath))
        {
            errors.Add($"ASVS control matrix file not found: {resolvedPath}");
            return new AsvsMatrixVerificationResult(false, resolvedPath, 0, 0, 0, errors);
        }

        string schemaPath = Path.Combine(repoRoot, DefaultRelativeSchemaPath);
        if (!File.Exists(schemaPath))
        {
            errors.Add($"ASVS control matrix schema file not found: {schemaPath}");
        }

        AsvsMatrixDocument? doc;
        try
        {
            string json = File.ReadAllText(resolvedPath);
            doc = JsonSerializer.Deserialize(json, CliAsvsJsonContext.Default.AsvsMatrixDocument);
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            errors.Add($"Failed to parse ASVS control matrix JSON: {ex.Message}");
            return new AsvsMatrixVerificationResult(false, resolvedPath, 0, 0, 0, errors);
        }

        if (doc is null)
        {
            errors.Add("ASVS control matrix JSON deserialized to null.");
            return new AsvsMatrixVerificationResult(false, resolvedPath, 0, 0, 0, errors);
        }

        ValidateTopLevel(doc, errors);

        int controlsChecked = 0;
        var seenChapters = new HashSet<string>(StringComparer.Ordinal);
        var seenControls = new HashSet<string>(StringComparer.Ordinal);
        var seenL3Categories = new HashSet<string>(StringComparer.Ordinal);

        if (doc.Chapters is null || doc.Chapters.Count == 0)
        {
            errors.Add("ASVS matrix must declare a non-empty 'chapters' array.");
        }
        else
        {
            foreach (AsvsChapterEntry chapter in doc.Chapters)
            {
                controlsChecked += ValidateChapter(chapter, repoRoot, seenChapters, seenControls, seenL3Categories, errors);
            }

            foreach (string requiredChapter in RequiredChapterIds)
            {
                if (!seenChapters.Contains(requiredChapter))
                {
                    errors.Add($"Missing required ASVS 5.0.0 chapter: '{requiredChapter}'.");
                }
            }

            foreach (string requiredCategory in RequiredDesignatedL3Categories)
            {
                if (!seenL3Categories.Contains(requiredCategory))
                {
                    errors.Add($"Missing required designated ASVS L3 category: '{requiredCategory}'.");
                }
            }
        }

        int exclusionsChecked = ValidateExclusions(doc.Exclusions, errors);

        return new AsvsMatrixVerificationResult(
            errors.Count == 0,
            resolvedPath,
            seenChapters.Count,
            controlsChecked,
            exclusionsChecked,
            errors);
    }

    private static void ValidateTopLevel(AsvsMatrixDocument doc, List<string> errors)
    {
        if (!string.Equals(doc.SchemaVersion, "1.0.0", StringComparison.Ordinal))
        {
            errors.Add($"Unsupported schema_version '{doc.SchemaVersion}'; expected '1.0.0'.");
        }

        if (!string.Equals(doc.AsvsVersion, "5.0.0", StringComparison.Ordinal))
        {
            errors.Add($"Unsupported asvs_version '{doc.AsvsVersion}'; expected '5.0.0'.");
        }

        if (string.IsNullOrWhiteSpace(doc.MatrixId))
        {
            errors.Add("Top-level 'matrix_id' is required.");
        }

        if (string.IsNullOrWhiteSpace(doc.AdrRef))
        {
            errors.Add("Top-level 'adr_ref' is required.");
        }

        if (string.IsNullOrWhiteSpace(doc.ScopeSummary) || doc.ScopeSummary.Trim().Length < 20)
        {
            errors.Add("Top-level 'scope_summary' must describe the ASVS scope (>= 20 chars).");
        }

        if (string.IsNullOrWhiteSpace(doc.AccountableOwner))
        {
            errors.Add("Top-level 'accountable_owner' is required.");
        }

        if (!string.Equals(doc.ApprovalStatus, "Approved", StringComparison.Ordinal))
        {
            errors.Add($"Top-level 'approval_status' must be 'Approved' (found '{doc.ApprovalStatus}').");
        }

        if (string.IsNullOrWhiteSpace(doc.ApprovedBy))
        {
            errors.Add("Top-level 'approved_by' is required.");
        }

        if (!DateTimeOffset.TryParse(doc.ApprovedAtUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _))
        {
            errors.Add($"Top-level 'approved_at_utc' is not a valid ISO-8601 timestamp ('{doc.ApprovedAtUtc}').");
        }
    }

    private static int ValidateChapter(
        AsvsChapterEntry chapter,
        string repoRoot,
        HashSet<string> seenChapters,
        HashSet<string> seenControls,
        HashSet<string> seenL3Categories,
        List<string> errors)
    {
        string id = chapter.ChapterId ?? "<missing>";
        if (string.IsNullOrWhiteSpace(chapter.ChapterId))
        {
            errors.Add("Chapter entry is missing 'chapter_id'.");
        }
        else if (!seenChapters.Add(chapter.ChapterId))
        {
            errors.Add($"Duplicate chapter_id '{chapter.ChapterId}' in ASVS control matrix.");
        }

        if (string.IsNullOrWhiteSpace(chapter.ChapterName))
        {
            errors.Add($"[{id}] Missing 'chapter_name'.");
        }

        if (chapter.TargetLevels is null || chapter.TargetLevels.Count == 0 || chapter.TargetLevels.Any(l => !ValidAsvsLevels.Contains(l)))
        {
            errors.Add($"[{id}] 'target_levels' must contain valid ASVS levels ('L2', 'L3').");
        }

        if (string.IsNullOrWhiteSpace(chapter.AccountableOwner))
        {
            errors.Add($"[{id}] Missing 'accountable_owner'.");
        }

        if (!string.Equals(chapter.ApprovalStatus, "Approved", StringComparison.Ordinal))
        {
            errors.Add($"[{id}] 'approval_status' must be 'Approved' (found '{chapter.ApprovalStatus}').");
        }

        if (string.IsNullOrWhiteSpace(chapter.ApprovedBy))
        {
            errors.Add($"[{id}] Missing 'approved_by'.");
        }

        if (!DateTimeOffset.TryParse(chapter.ApprovedAtUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _))
        {
            errors.Add($"[{id}] Invalid 'approved_at_utc' timestamp ('{chapter.ApprovedAtUtc}').");
        }

        int controlsChecked = 0;
        if (chapter.Controls is null || chapter.Controls.Count == 0)
        {
            errors.Add($"[{id}] Must declare at least one mapped ASVS control.");
        }
        else
        {
            foreach (AsvsControlEntry control in chapter.Controls)
            {
                controlsChecked++;
                ValidateControl(id, control, repoRoot, seenControls, seenL3Categories, errors);
            }
        }

        return controlsChecked;
    }

    private static void ValidateControl(
        string chapterId,
        AsvsControlEntry control,
        string repoRoot,
        HashSet<string> seenControls,
        HashSet<string> seenL3Categories,
        List<string> errors)
    {
        string controlId = control.ControlId ?? "<missing>";
        if (string.IsNullOrWhiteSpace(control.ControlId))
        {
            errors.Add($"[{chapterId}] Control is missing 'control_id'.");
        }
        else if (!seenControls.Add(control.ControlId))
        {
            errors.Add($"[{chapterId}] Duplicate control_id '{control.ControlId}'.");
        }

        if (string.IsNullOrWhiteSpace(control.AsvsLevel) || !ValidAsvsLevels.Contains(control.AsvsLevel))
        {
            errors.Add($"[{chapterId}/{controlId}] Invalid 'asvs_level' '{control.AsvsLevel}'.");
        }
        else if (string.Equals(control.AsvsLevel, "L3", StringComparison.Ordinal))
        {
            if (string.IsNullOrWhiteSpace(control.DesignatedL3Category) || !ValidL3Categories.Contains(control.DesignatedL3Category))
            {
                errors.Add($"[{chapterId}/{controlId}] L3 control must specify a valid 'designated_l3_category'.");
            }
            else
            {
                seenL3Categories.Add(control.DesignatedL3Category);
            }
        }

        if (string.IsNullOrWhiteSpace(control.Requirement))
        {
            errors.Add($"[{chapterId}/{controlId}] Missing 'requirement'.");
        }

        if (string.IsNullOrWhiteSpace(control.TechnicalControl))
        {
            errors.Add($"[{chapterId}/{controlId}] Missing 'technical_control'.");
        }

        if (string.IsNullOrWhiteSpace(control.VerificationMethod) || !ValidVerificationMethods.Contains(control.VerificationMethod))
        {
            errors.Add($"[{chapterId}/{controlId}] Invalid 'verification_method' '{control.VerificationMethod}'.");
        }

        ValidateEvidencePaths(chapterId, controlId, "code_evidence", control.CodeEvidence, repoRoot, errors);
        ValidateEvidencePaths(chapterId, controlId, "test_evidence", control.TestEvidence, repoRoot, errors);
    }

    private static int ValidateExclusions(IReadOnlyList<AsvsExclusionEntry>? exclusions, List<string> errors)
    {
        if (exclusions is null)
        {
            errors.Add("Top-level 'exclusions' array is required.");
            return 0;
        }

        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (AsvsExclusionEntry exclusion in exclusions)
        {
            string exId = exclusion.ExclusionId ?? "<missing>";
            if (string.IsNullOrWhiteSpace(exclusion.ExclusionId))
            {
                errors.Add("Exclusion entry is missing 'exclusion_id'.");
            }
            else if (!seenIds.Add(exclusion.ExclusionId))
            {
                errors.Add($"Duplicate exclusion_id '{exclusion.ExclusionId}'.");
            }

            if (string.IsNullOrWhiteSpace(exclusion.ControlId)
                || string.IsNullOrWhiteSpace(exclusion.AsvsLevel)
                || !ValidAsvsLevels.Contains(exclusion.AsvsLevel)
                || string.IsNullOrWhiteSpace(exclusion.Rationale)
                || string.IsNullOrWhiteSpace(exclusion.CompensatingControl)
                || string.IsNullOrWhiteSpace(exclusion.ApprovedBy)
                || !DateTimeOffset.TryParse(exclusion.NextReviewDateUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _))
            {
                errors.Add($"Exclusion '{exId}' is missing required control_id, asvs_level, rationale, compensating_control, approved_by, or valid next_review_date_utc.");
            }
        }

        return exclusions.Count;
    }

    private static void ValidateEvidencePaths(
        string chapterId,
        string controlId,
        string fieldName,
        IReadOnlyList<string>? paths,
        string repoRoot,
        List<string> errors)
    {
        if (paths is null || paths.Count == 0)
        {
            errors.Add($"[{chapterId}/{controlId}] '{fieldName}' must list at least one repository file.");
            return;
        }

        foreach (string relativePath in paths)
        {
            if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath) || relativePath.Contains("..", StringComparison.Ordinal))
            {
                errors.Add($"[{chapterId}/{controlId}] Invalid {fieldName} path '{relativePath}'.");
                continue;
            }

            string fullPath = Path.Combine(repoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(fullPath))
            {
                errors.Add($"[{chapterId}/{controlId}] Missing {fieldName} file: '{relativePath}'.");
            }
        }
    }
}

/// <summary>Root JSON model for <c>docs/compliance/asvs-control-matrix.json</c>.</summary>
public sealed class AsvsMatrixDocument
{
    [JsonPropertyName("schema_version")]
    public string SchemaVersion { get; set; } = string.Empty;

    [JsonPropertyName("matrix_id")]
    public string MatrixId { get; set; } = string.Empty;

    [JsonPropertyName("asvs_version")]
    public string AsvsVersion { get; set; } = string.Empty;

    [JsonPropertyName("adr_ref")]
    public string AdrRef { get; set; } = string.Empty;

    [JsonPropertyName("effective_date_utc")]
    public string EffectiveDateUtc { get; set; } = string.Empty;

    [JsonPropertyName("scope_summary")]
    public string ScopeSummary { get; set; } = string.Empty;

    [JsonPropertyName("accountable_owner")]
    public string AccountableOwner { get; set; } = string.Empty;

    [JsonPropertyName("approval_status")]
    public string ApprovalStatus { get; set; } = string.Empty;

    [JsonPropertyName("approved_by")]
    public string ApprovedBy { get; set; } = string.Empty;

    [JsonPropertyName("approved_at_utc")]
    public string ApprovedAtUtc { get; set; } = string.Empty;

    [JsonPropertyName("chapters")]
    public List<AsvsChapterEntry>? Chapters { get; set; }

    [JsonPropertyName("exclusions")]
    public List<AsvsExclusionEntry>? Exclusions { get; set; }
}

/// <summary>Per-chapter entry in the ASVS 5.0.0 control matrix.</summary>
public sealed class AsvsChapterEntry
{
    [JsonPropertyName("chapter_id")]
    public string ChapterId { get; set; } = string.Empty;

    [JsonPropertyName("chapter_name")]
    public string ChapterName { get; set; } = string.Empty;

    [JsonPropertyName("target_levels")]
    public List<string>? TargetLevels { get; set; }

    [JsonPropertyName("accountable_owner")]
    public string AccountableOwner { get; set; } = string.Empty;

    [JsonPropertyName("approval_status")]
    public string ApprovalStatus { get; set; } = string.Empty;

    [JsonPropertyName("approved_by")]
    public string ApprovedBy { get; set; } = string.Empty;

    [JsonPropertyName("approved_at_utc")]
    public string ApprovedAtUtc { get; set; } = string.Empty;

    [JsonPropertyName("controls")]
    public List<AsvsControlEntry>? Controls { get; set; }
}

/// <summary>Mapped ASVS 5.0.0 control entry with repository code and test evidence.</summary>
public sealed class AsvsControlEntry
{
    [JsonPropertyName("control_id")]
    public string ControlId { get; set; } = string.Empty;

    [JsonPropertyName("asvs_level")]
    public string AsvsLevel { get; set; } = string.Empty;

    [JsonPropertyName("designated_l3_category")]
    public string? DesignatedL3Category { get; set; }

    [JsonPropertyName("requirement")]
    public string Requirement { get; set; } = string.Empty;

    [JsonPropertyName("technical_control")]
    public string TechnicalControl { get; set; } = string.Empty;

    [JsonPropertyName("verification_method")]
    public string VerificationMethod { get; set; } = string.Empty;

    [JsonPropertyName("code_evidence")]
    public List<string>? CodeEvidence { get; set; }

    [JsonPropertyName("test_evidence")]
    public List<string>? TestEvidence { get; set; }
}

/// <summary>Approved ASVS 5.0.0 control exclusion record.</summary>
public sealed class AsvsExclusionEntry
{
    [JsonPropertyName("exclusion_id")]
    public string ExclusionId { get; set; } = string.Empty;

    [JsonPropertyName("control_id")]
    public string ControlId { get; set; } = string.Empty;

    [JsonPropertyName("asvs_level")]
    public string AsvsLevel { get; set; } = string.Empty;

    [JsonPropertyName("rationale")]
    public string Rationale { get; set; } = string.Empty;

    [JsonPropertyName("compensating_control")]
    public string CompensatingControl { get; set; } = string.Empty;

    [JsonPropertyName("approved_by")]
    public string ApprovedBy { get; set; } = string.Empty;

    [JsonPropertyName("next_review_date_utc")]
    public string NextReviewDateUtc { get; set; } = string.Empty;
}

/// <summary>Source-generated JSON context for Native AOT ASVS control matrix verification.</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true)]
[JsonSerializable(typeof(AsvsMatrixDocument))]
[JsonSerializable(typeof(AsvsMatrixVerificationResult))]
internal sealed partial class CliAsvsJsonContext : JsonSerializerContext;
