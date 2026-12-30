using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

using Xunit;

namespace Cadence.Architecture.Tests;

/// <summary>
/// Enforces <c>PLAT-NFR-701</c> and <c>CORE-NFR-702</c>: verifies that the canonical OWASP ASVS 5.0.0 L2/L3
/// control matrix (<c>docs/compliance/asvs-control-matrix.json</c>) covers all 16 applicable chapters and all
/// 5 designated L3 categories, carries valid approval metadata and complete exclusions, cites only existing
/// repository code and test evidence paths, and fails closed under tampered inputs.
/// </summary>
public sealed class AsvsComplianceMappingTests
{
    private static readonly string[] RequiredChapters =
    [
        "V1", "V2", "V3", "V4", "V5", "V6", "V7", "V8",
        "V9", "V10", "V11", "V12", "V13", "V14", "V15", "V16",
    ];

    private static readonly string[] RequiredL3Categories =
    [
        "Authentication",
        "Sessions",
        "Isolation",
        "Disclosure",
        "Integrity",
    ];

    private static readonly HashSet<string> ValidLevels = new(StringComparer.Ordinal) { "L2", "L3" };

    [Fact]
    public void AsvsControlMatrix_CoversAllRequiredChaptersL3CategoriesExclusionsAndVerifiedEvidence()
    {
        string repoRoot = FindRepoRoot();
        string schemaPath = Path.Combine(repoRoot, "docs", "compliance", "asvs-control-matrix.schema.json");
        string matrixPath = Path.Combine(repoRoot, "docs", "compliance", "asvs-control-matrix.json");

        Assert.True(File.Exists(schemaPath), $"Missing ASVS schema file: {schemaPath}");
        Assert.True(File.Exists(matrixPath), $"Missing ASVS matrix file: {matrixPath}");

        using JsonDocument schemaDoc = JsonDocument.Parse(File.ReadAllText(schemaPath));
        Assert.Equal("object", schemaDoc.RootElement.GetProperty("type").GetString());

        List<string> errors = ValidateMatrix(repoRoot, matrixPath);
        Assert.True(
            errors.Count == 0,
            "ASVS 5.0.0 control matrix validation failed:\n" + string.Join("\n", errors));
    }

    [Fact]
    public void AsvsControlMatrix_ValidatorFailsClosed_OnMissingEvidenceIncompleteExclusionOrOmittedChapter()
    {
        string repoRoot = FindRepoRoot();
        string canonicalPath = Path.Combine(repoRoot, "docs", "compliance", "asvs-control-matrix.json");
        string rawJson = File.ReadAllText(canonicalPath);

        string tempDir = Path.Combine(Path.GetTempPath(), $"cadence-asvs-arch-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            // 1. Missing evidence path fails closed
            JsonNode missingEvidenceDoc = JsonNode.Parse(rawJson)!;
            missingEvidenceDoc["chapters"]![0]!["controls"]![0]!["code_evidence"]![0] = "does/not/exist/File.cs";
            string missingEvidenceFile = Path.Combine(tempDir, "missing-evidence.json");
            File.WriteAllText(missingEvidenceFile, missingEvidenceDoc.ToJsonString());

            List<string> missingEvidenceErrors = ValidateMatrix(repoRoot, missingEvidenceFile);
            Assert.Contains(missingEvidenceErrors, e => e.Contains("missing code_evidence", StringComparison.Ordinal));

            // 2. Incomplete exclusion fails closed
            JsonNode incompleteExclusionDoc = JsonNode.Parse(rawJson)!;
            incompleteExclusionDoc["exclusions"]![0]!["compensating_control"] = string.Empty;
            string incompleteExclusionFile = Path.Combine(tempDir, "incomplete-exclusion.json");
            File.WriteAllText(incompleteExclusionFile, incompleteExclusionDoc.ToJsonString());

            List<string> incompleteExclusionErrors = ValidateMatrix(repoRoot, incompleteExclusionFile);
            Assert.Contains(incompleteExclusionErrors, e => e.Contains("exclusion", StringComparison.OrdinalIgnoreCase));

            // 3. Omitted required chapter fails closed
            JsonNode omittedChapterDoc = JsonNode.Parse(rawJson)!;
            omittedChapterDoc["chapters"]!.AsArray().RemoveAt(0);
            string omittedChapterFile = Path.Combine(tempDir, "omitted-chapter.json");
            File.WriteAllText(omittedChapterFile, omittedChapterDoc.ToJsonString());

            List<string> omittedChapterErrors = ValidateMatrix(repoRoot, omittedChapterFile);
            Assert.Contains(omittedChapterErrors, e => e.Contains("Missing required ASVS 5.0.0 chapter", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static List<string> ValidateMatrix(string repoRoot, string matrixPath)
    {
        var errors = new List<string>();
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(matrixPath));
        JsonElement root = doc.RootElement;

        if (!string.Equals(root.GetProperty("schema_version").GetString(), "1.0.0", StringComparison.Ordinal))
        {
            errors.Add("Unsupported schema_version.");
        }

        if (!string.Equals(root.GetProperty("asvs_version").GetString(), "5.0.0", StringComparison.Ordinal))
        {
            errors.Add("Unsupported asvs_version.");
        }

        if (!string.Equals(
            root.GetProperty("adr_ref").GetString(),
            "ADR-COMPLIANCE-20261230-asvs-5-0-control-matrix-and-public-edge-hardening",
            StringComparison.Ordinal))
        {
            errors.Add("Unexpected adr_ref.");
        }

        if (!string.Equals(root.GetProperty("approval_status").GetString(), "Approved", StringComparison.Ordinal))
        {
            errors.Add("Top-level approval_status must be Approved.");
        }

        if (!DateTimeOffset.TryParse(root.GetProperty("approved_at_utc").GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _))
        {
            errors.Add("Invalid top-level approved_at_utc.");
        }

        var seenChapters = new HashSet<string>(StringComparer.Ordinal);
        var seenControls = new HashSet<string>(StringComparer.Ordinal);
        var seenL3Categories = new HashSet<string>(StringComparer.Ordinal);

        foreach (JsonElement chapter in root.GetProperty("chapters").EnumerateArray())
        {
            string chapterId = chapter.GetProperty("chapter_id").GetString() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(chapterId) || !seenChapters.Add(chapterId))
            {
                errors.Add($"Invalid or duplicate chapter_id '{chapterId}'.");
            }

            if (!string.Equals(chapter.GetProperty("approval_status").GetString(), "Approved", StringComparison.Ordinal))
            {
                errors.Add($"[{chapterId}] approval_status must be Approved.");
            }

            JsonElement controls = chapter.GetProperty("controls");
            if (controls.GetArrayLength() == 0)
            {
                errors.Add($"[{chapterId}] must declare at least one control.");
            }

            foreach (JsonElement control in controls.EnumerateArray())
            {
                string controlId = control.GetProperty("control_id").GetString() ?? "<missing>";
                if (!seenControls.Add(controlId))
                {
                    errors.Add($"[{chapterId}] duplicate control_id '{controlId}'.");
                }

                string level = control.GetProperty("asvs_level").GetString() ?? string.Empty;
                if (!ValidLevels.Contains(level))
                {
                    errors.Add($"[{chapterId}/{controlId}] invalid asvs_level '{level}'.");
                }
                else if (string.Equals(level, "L3", StringComparison.Ordinal))
                {
                    string? category = control.GetProperty("designated_l3_category").GetString();
                    if (string.IsNullOrWhiteSpace(category))
                    {
                        errors.Add($"[{chapterId}/{controlId}] L3 control missing designated_l3_category.");
                    }
                    else
                    {
                        seenL3Categories.Add(category);
                    }
                }

                CheckEvidenceArray(repoRoot, chapterId, controlId, "code_evidence", control.GetProperty("code_evidence"), errors);
                CheckEvidenceArray(repoRoot, chapterId, controlId, "test_evidence", control.GetProperty("test_evidence"), errors);
            }
        }

        foreach (string required in RequiredChapters)
        {
            if (!seenChapters.Contains(required))
            {
                errors.Add($"Missing required ASVS 5.0.0 chapter '{required}'.");
            }
        }

        foreach (string category in RequiredL3Categories)
        {
            if (!seenL3Categories.Contains(category))
            {
                errors.Add($"Missing required designated L3 category '{category}'.");
            }
        }

        foreach (JsonElement exclusion in root.GetProperty("exclusions").EnumerateArray())
        {
            string exId = exclusion.GetProperty("exclusion_id").GetString() ?? "<missing>";
            if (string.IsNullOrWhiteSpace(exId)
                || string.IsNullOrWhiteSpace(exclusion.GetProperty("control_id").GetString())
                || string.IsNullOrWhiteSpace(exclusion.GetProperty("rationale").GetString())
                || string.IsNullOrWhiteSpace(exclusion.GetProperty("compensating_control").GetString())
                || string.IsNullOrWhiteSpace(exclusion.GetProperty("approved_by").GetString())
                || !DateTimeOffset.TryParse(exclusion.GetProperty("next_review_date_utc").GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _))
            {
                errors.Add($"Incomplete exclusion entry '{exId}'.");
            }
        }

        return errors;
    }

    private static void CheckEvidenceArray(
        string repoRoot,
        string chapterId,
        string controlId,
        string fieldName,
        JsonElement arrayElement,
        List<string> errors)
    {
        if (arrayElement.ValueKind != JsonValueKind.Array || arrayElement.GetArrayLength() == 0)
        {
            errors.Add($"[{chapterId}/{controlId}] {fieldName} cannot be empty.");
            return;
        }

        foreach (JsonElement item in arrayElement.EnumerateArray())
        {
            string? rel = item.GetString();
            if (string.IsNullOrWhiteSpace(rel) || Path.IsPathRooted(rel) || rel.Contains("..", StringComparison.Ordinal))
            {
                errors.Add($"[{chapterId}/{controlId}] invalid {fieldName}: '{rel}'");
                continue;
            }

            string full = Path.Combine(repoRoot, rel.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(full))
            {
                errors.Add($"[{chapterId}/{controlId}] missing {fieldName}: '{rel}'");
            }
        }
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Cadence.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate Cadence.slnx from test base directory.");
    }
}
