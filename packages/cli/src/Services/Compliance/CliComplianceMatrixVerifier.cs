using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Cadence.Cli.Services.Compliance;

/// <summary>Result returned by <see cref="CliComplianceMatrixVerifier"/>.</summary>
public sealed record ComplianceMatrixVerificationResult(
    bool Verified,
    string MatrixPath,
    int FrameworksChecked,
    int ControlsChecked,
    IReadOnlyList<string> Errors);

/// <summary>
/// Offline, DB-free Native AOT verifier for <c>docs/compliance/regulatory-applicability-matrix.json</c>
/// (<c>CORE-NFR-701</c>, <c>CORE-AMB-713</c>).
/// </summary>
public static class CliComplianceMatrixVerifier
{
    /// <summary>Default repository-relative path to the canonical regulatory applicability matrix.</summary>
    public const string DefaultRelativeMatrixPath = "docs/compliance/regulatory-applicability-matrix.json";

    /// <summary>Default repository-relative path to the JSON Schema governing the matrix.</summary>
    public const string DefaultRelativeSchemaPath = "docs/compliance/regulatory-applicability-matrix.schema.json";

    /// <summary>All 8 regulatory and privacy frameworks required by <c>CORE-NFR-701</c>.</summary>
    public static readonly string[] RequiredFrameworkIds =
    [
        "21-CFR-PART-11",
        "EU-ANNEX-11",
        "ALCOA-PLUS",
        "ICH-E6-R3",
        "FDA-CSA",
        "GDPR",
        "HIPAA",
        "SOC-2",
    ];

    private static readonly HashSet<string> ValidApplicabilityValues = new(StringComparer.Ordinal)
    {
        "Applicable",
        "Conditional",
        "NotApplicable",
    };

    private static readonly HashSet<string> ValidVerificationMethods = new(StringComparer.Ordinal)
    {
        "AutomatedTest",
        "ArchitectureTest",
        "IntegrationTest",
        "CliGate",
    };

    /// <summary>Verifies the regulatory applicability matrix and all referenced repository evidence paths.</summary>
    public static ComplianceMatrixVerificationResult Verify(string repoRoot, string? matrixPath = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        string resolvedPath = string.IsNullOrWhiteSpace(matrixPath)
            ? Path.Combine(repoRoot, DefaultRelativeMatrixPath)
            : Path.GetFullPath(matrixPath);

        var errors = new List<string>();
        if (!File.Exists(resolvedPath))
        {
            errors.Add($"Regulatory applicability matrix file not found: {resolvedPath}");
            return new ComplianceMatrixVerificationResult(false, resolvedPath, 0, 0, errors);
        }

        string schemaPath = Path.Combine(repoRoot, DefaultRelativeSchemaPath);
        if (!File.Exists(schemaPath))
        {
            errors.Add($"Regulatory applicability matrix schema file not found: {schemaPath}");
        }

        RegulatoryMatrixDocument? doc;
        try
        {
            string json = File.ReadAllText(resolvedPath);
            doc = JsonSerializer.Deserialize(json, CliComplianceJsonContext.Default.RegulatoryMatrixDocument);
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            errors.Add($"Failed to parse regulatory applicability matrix JSON: {ex.Message}");
            return new ComplianceMatrixVerificationResult(false, resolvedPath, 0, 0, errors);
        }

        if (doc is null)
        {
            errors.Add("Regulatory applicability matrix JSON deserialized to null.");
            return new ComplianceMatrixVerificationResult(false, resolvedPath, 0, 0, errors);
        }

        ValidateTopLevel(doc, errors);

        int controlsChecked = 0;
        var seenFrameworks = new HashSet<string>(StringComparer.Ordinal);
        if (doc.Frameworks is null || doc.Frameworks.Count == 0)
        {
            errors.Add("Matrix must declare a non-empty 'frameworks' array.");
        }
        else
        {
            foreach (RegulatoryFrameworkEntry entry in doc.Frameworks)
            {
                controlsChecked += ValidateFramework(entry, repoRoot, seenFrameworks, errors);
            }

            foreach (string requiredId in RequiredFrameworkIds)
            {
                if (!seenFrameworks.Contains(requiredId))
                {
                    errors.Add($"Missing required regulatory framework: '{requiredId}'.");
                }
            }
        }

        return new ComplianceMatrixVerificationResult(
            errors.Count == 0,
            resolvedPath,
            seenFrameworks.Count,
            controlsChecked,
            errors);
    }

    private static void ValidateTopLevel(RegulatoryMatrixDocument doc, List<string> errors)
    {
        if (!string.Equals(doc.SchemaVersion, "1.0.0", StringComparison.Ordinal))
        {
            errors.Add($"Unsupported schema_version '{doc.SchemaVersion}'; expected '1.0.0'.");
        }

        if (string.IsNullOrWhiteSpace(doc.MatrixId))
        {
            errors.Add("Top-level 'matrix_id' is required.");
        }

        if (string.IsNullOrWhiteSpace(doc.AdrRef))
        {
            errors.Add("Top-level 'adr_ref' is required.");
        }

        if (string.IsNullOrWhiteSpace(doc.PlatformIntendedUse) || doc.PlatformIntendedUse.Trim().Length < 20)
        {
            errors.Add("Top-level 'platform_intended_use' must describe the regulated intended use (>= 20 chars).");
        }

        if (string.IsNullOrWhiteSpace(doc.AccountableOwner))
        {
            errors.Add("Top-level 'accountable_owner' is required.");
        }

        if (!string.Equals(doc.ApprovalStatus, "Approved", StringComparison.Ordinal))
        {
            errors.Add($"Top-level 'approval_status' must be 'Approved' for pre-deployment release gate (found '{doc.ApprovalStatus}').");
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

    private static int ValidateFramework(
        RegulatoryFrameworkEntry entry,
        string repoRoot,
        HashSet<string> seenFrameworks,
        List<string> errors)
    {
        string id = entry.FrameworkId ?? "<missing>";
        if (string.IsNullOrWhiteSpace(entry.FrameworkId))
        {
            errors.Add("Framework entry is missing 'framework_id'.");
        }
        else if (!seenFrameworks.Add(entry.FrameworkId))
        {
            errors.Add($"Duplicate framework_id '{entry.FrameworkId}' in regulatory applicability matrix.");
        }

        if (string.IsNullOrWhiteSpace(entry.FrameworkName))
        {
            errors.Add($"[{id}] Missing 'framework_name'.");
        }

        if (string.IsNullOrWhiteSpace(entry.ControllingRevision))
        {
            errors.Add($"[{id}] Missing 'controlling_revision'.");
        }

        if (string.IsNullOrWhiteSpace(entry.Applicability) || !ValidApplicabilityValues.Contains(entry.Applicability))
        {
            errors.Add($"[{id}] Invalid 'applicability' value '{entry.Applicability}'.");
        }

        if (string.IsNullOrWhiteSpace(entry.IntendedUseScope) || entry.IntendedUseScope.Trim().Length < 15)
        {
            errors.Add($"[{id}] Missing or too-short 'intended_use_scope'.");
        }

        if (entry.Jurisdictions is null || entry.Jurisdictions.Count == 0 || entry.Jurisdictions.Any(string.IsNullOrWhiteSpace))
        {
            errors.Add($"[{id}] 'jurisdictions' must contain at least one non-empty jurisdiction.");
        }

        if (string.IsNullOrWhiteSpace(entry.AccountableOwner))
        {
            errors.Add($"[{id}] Missing 'accountable_owner'.");
        }

        if (!string.Equals(entry.ApprovalStatus, "Approved", StringComparison.Ordinal))
        {
            errors.Add($"[{id}] 'approval_status' must be 'Approved' (found '{entry.ApprovalStatus}').");
        }

        if (string.IsNullOrWhiteSpace(entry.ApprovedBy))
        {
            errors.Add($"[{id}] Missing 'approved_by'.");
        }

        if (!DateTimeOffset.TryParse(entry.ApprovedAtUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _))
        {
            errors.Add($"[{id}] Invalid 'approved_at_utc' timestamp ('{entry.ApprovedAtUtc}').");
        }

        if (string.IsNullOrWhiteSpace(entry.ReviewCadence))
        {
            errors.Add($"[{id}] Missing 'review_cadence'.");
        }

        int controlsChecked = 0;
        if (entry.Controls is null || entry.Controls.Count == 0)
        {
            errors.Add($"[{id}] Must declare at least one mapped control.");
        }
        else
        {
            foreach (RegulatoryControlEntry control in entry.Controls)
            {
                controlsChecked++;
                ValidateControl(id, control, repoRoot, errors);
            }
        }

        if (entry.Deviations is not null)
        {
            foreach (RegulatoryDeviationEntry deviation in entry.Deviations)
            {
                if (string.IsNullOrWhiteSpace(deviation.DeviationId)
                    || string.IsNullOrWhiteSpace(deviation.Description)
                    || string.IsNullOrWhiteSpace(deviation.Rationale)
                    || string.IsNullOrWhiteSpace(deviation.CompensatingControl)
                    || string.IsNullOrWhiteSpace(deviation.ApprovedBy)
                    || !DateTimeOffset.TryParse(deviation.ReviewDueUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _))
                {
                    errors.Add($"[{id}] Deviation '{deviation.DeviationId ?? "<missing>"}' is missing required rationale, compensating control, approver, or review_due_utc.");
                }
            }
        }

        if (entry.ResidualGaps is not null && entry.ResidualGaps.Count > 0)
        {
            foreach (RegulatoryResidualGapEntry gap in entry.ResidualGaps)
            {
                if (string.IsNullOrWhiteSpace(gap.GapId)
                    || string.IsNullOrWhiteSpace(gap.Summary)
                    || string.IsNullOrWhiteSpace(gap.Owner)
                    || string.IsNullOrWhiteSpace(gap.Mitigation))
                {
                    errors.Add($"[{id}] Residual gap '{gap.GapId ?? "<missing>"}' is missing required owner or mitigation.");
                }
            }
        }

        return controlsChecked;
    }

    private static void ValidateControl(
        string frameworkId,
        RegulatoryControlEntry control,
        string repoRoot,
        List<string> errors)
    {
        string controlId = control.ControlId ?? "<missing>";
        if (string.IsNullOrWhiteSpace(control.ControlId))
        {
            errors.Add($"[{frameworkId}] Control is missing 'control_id'.");
        }

        if (string.IsNullOrWhiteSpace(control.Requirement))
        {
            errors.Add($"[{frameworkId}/{controlId}] Missing 'requirement'.");
        }

        if (string.IsNullOrWhiteSpace(control.TechnicalControl))
        {
            errors.Add($"[{frameworkId}/{controlId}] Missing 'technical_control'.");
        }

        if (string.IsNullOrWhiteSpace(control.VerificationMethod) || !ValidVerificationMethods.Contains(control.VerificationMethod))
        {
            errors.Add($"[{frameworkId}/{controlId}] Invalid 'verification_method' '{control.VerificationMethod}'.");
        }

        ValidateEvidencePaths(frameworkId, controlId, "code_evidence", control.CodeEvidence, repoRoot, errors);
        ValidateEvidencePaths(frameworkId, controlId, "test_evidence", control.TestEvidence, repoRoot, errors);
    }

    private static void ValidateEvidencePaths(
        string frameworkId,
        string controlId,
        string fieldName,
        IReadOnlyList<string>? paths,
        string repoRoot,
        List<string> errors)
    {
        if (paths is null || paths.Count == 0)
        {
            errors.Add($"[{frameworkId}/{controlId}] '{fieldName}' must list at least one repository file.");
            return;
        }

        foreach (string relativePath in paths)
        {
            if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath) || relativePath.Contains("..", StringComparison.Ordinal))
            {
                errors.Add($"[{frameworkId}/{controlId}] Invalid {fieldName} path '{relativePath}'.");
                continue;
            }

            string fullPath = Path.Combine(repoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(fullPath))
            {
                errors.Add($"[{frameworkId}/{controlId}] Missing {fieldName} file: '{relativePath}'.");
            }
        }
    }
}

/// <summary>Root JSON model for <c>docs/compliance/regulatory-applicability-matrix.json</c>.</summary>
public sealed class RegulatoryMatrixDocument
{
    [JsonPropertyName("schema_version")]
    public string SchemaVersion { get; set; } = string.Empty;

    [JsonPropertyName("matrix_id")]
    public string MatrixId { get; set; } = string.Empty;

    [JsonPropertyName("adr_ref")]
    public string AdrRef { get; set; } = string.Empty;

    [JsonPropertyName("effective_date_utc")]
    public string EffectiveDateUtc { get; set; } = string.Empty;

    [JsonPropertyName("platform_intended_use")]
    public string PlatformIntendedUse { get; set; } = string.Empty;

    [JsonPropertyName("accountable_owner")]
    public string AccountableOwner { get; set; } = string.Empty;

    [JsonPropertyName("approval_status")]
    public string ApprovalStatus { get; set; } = string.Empty;

    [JsonPropertyName("approved_by")]
    public string ApprovedBy { get; set; } = string.Empty;

    [JsonPropertyName("approved_at_utc")]
    public string ApprovedAtUtc { get; set; } = string.Empty;

    [JsonPropertyName("frameworks")]
    public List<RegulatoryFrameworkEntry>? Frameworks { get; set; }
}

/// <summary>Per-framework entry in the regulatory applicability matrix.</summary>
public sealed class RegulatoryFrameworkEntry
{
    [JsonPropertyName("framework_id")]
    public string FrameworkId { get; set; } = string.Empty;

    [JsonPropertyName("framework_name")]
    public string FrameworkName { get; set; } = string.Empty;

    [JsonPropertyName("controlling_revision")]
    public string ControllingRevision { get; set; } = string.Empty;

    [JsonPropertyName("applicability")]
    public string Applicability { get; set; } = string.Empty;

    [JsonPropertyName("intended_use_scope")]
    public string IntendedUseScope { get; set; } = string.Empty;

    [JsonPropertyName("jurisdictions")]
    public List<string>? Jurisdictions { get; set; }

    [JsonPropertyName("accountable_owner")]
    public string AccountableOwner { get; set; } = string.Empty;

    [JsonPropertyName("approval_status")]
    public string ApprovalStatus { get; set; } = string.Empty;

    [JsonPropertyName("approved_by")]
    public string ApprovedBy { get; set; } = string.Empty;

    [JsonPropertyName("approved_at_utc")]
    public string ApprovedAtUtc { get; set; } = string.Empty;

    [JsonPropertyName("review_cadence")]
    public string ReviewCadence { get; set; } = string.Empty;

    [JsonPropertyName("controls")]
    public List<RegulatoryControlEntry>? Controls { get; set; }

    [JsonPropertyName("deviations")]
    public List<RegulatoryDeviationEntry>? Deviations { get; set; }

    [JsonPropertyName("residual_gaps")]
    public List<RegulatoryResidualGapEntry>? ResidualGaps { get; set; }
}

/// <summary>Control mapping entry with repository code and test evidence.</summary>
public sealed class RegulatoryControlEntry
{
    [JsonPropertyName("control_id")]
    public string ControlId { get; set; } = string.Empty;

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

/// <summary>Approved regulatory deviation entry.</summary>
public sealed class RegulatoryDeviationEntry
{
    [JsonPropertyName("deviation_id")]
    public string DeviationId { get; set; } = string.Empty;

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [JsonPropertyName("rationale")]
    public string Rationale { get; set; } = string.Empty;

    [JsonPropertyName("compensating_control")]
    public string CompensatingControl { get; set; } = string.Empty;

    [JsonPropertyName("approved_by")]
    public string ApprovedBy { get; set; } = string.Empty;

    [JsonPropertyName("review_due_utc")]
    public string ReviewDueUtc { get; set; } = string.Empty;
}

/// <summary>Residual compliance gap entry.</summary>
public sealed class RegulatoryResidualGapEntry
{
    [JsonPropertyName("gap_id")]
    public string GapId { get; set; } = string.Empty;

    [JsonPropertyName("summary")]
    public string Summary { get; set; } = string.Empty;

    [JsonPropertyName("owner")]
    public string Owner { get; set; } = string.Empty;

    [JsonPropertyName("mitigation")]
    public string Mitigation { get; set; } = string.Empty;
}

/// <summary>Source-generated JSON context for Native AOT compliance matrix verification.</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true)]
[JsonSerializable(typeof(RegulatoryMatrixDocument))]
[JsonSerializable(typeof(ComplianceMatrixVerificationResult))]
internal sealed partial class CliComplianceJsonContext : JsonSerializerContext;
