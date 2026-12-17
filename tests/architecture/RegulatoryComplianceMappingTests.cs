using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

using Xunit;

namespace Cadence.Architecture.Tests;

/// <summary>
/// Enforces <c>CORE-NFR-701</c> and <c>CORE-AMB-713</c>: verifies that the canonical regulatory applicability matrix
/// (<c>docs/compliance/regulatory-applicability-matrix.json</c>) covers all 8 required frameworks, carries valid
/// owner/approval metadata and deviation rationales, and cites only existing repository code and test evidence paths.
/// </summary>
public sealed class RegulatoryComplianceMappingTests
{
    private static readonly string[] RequiredFrameworks =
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

    private static readonly HashSet<string> ValidApplicability = new(StringComparer.Ordinal)
    {
        "Applicable",
        "Conditional",
        "NotApplicable",
    };

    [Fact]
    public void RegulatoryApplicabilityMatrix_CoversAllEightFrameworksWithVerifiedEvidence()
    {
        string repoRoot = FindRepoRoot();
        string schemaPath = Path.Combine(repoRoot, "docs", "compliance", "regulatory-applicability-matrix.schema.json");
        string matrixPath = Path.Combine(repoRoot, "docs", "compliance", "regulatory-applicability-matrix.json");

        Assert.True(File.Exists(schemaPath), $"Missing schema file: {schemaPath}");
        Assert.True(File.Exists(matrixPath), $"Missing matrix file: {matrixPath}");

        using JsonDocument schemaDoc = JsonDocument.Parse(File.ReadAllText(schemaPath));
        Assert.Equal("object", schemaDoc.RootElement.GetProperty("type").GetString());

        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(matrixPath));
        JsonElement root = doc.RootElement;

        Assert.Equal("1.0.0", root.GetProperty("schema_version").GetString());
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("matrix_id").GetString()));
        Assert.Equal(
            "ADR-COMPLIANCE-20261213-core-regulatory-applicability-control-mapping-and-pre-deployment-gate",
            root.GetProperty("adr_ref").GetString());
        Assert.Equal("Approved", root.GetProperty("approval_status").GetString());
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("accountable_owner").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("approved_by").GetString()));
        Assert.True(DateTimeOffset.TryParse(root.GetProperty("approved_at_utc").GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _));

        JsonElement frameworks = root.GetProperty("frameworks");
        Assert.Equal(JsonValueKind.Array, frameworks.ValueKind);

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var missingPaths = new List<string>();

        foreach (JsonElement fw in frameworks.EnumerateArray())
        {
            string frameworkId = fw.GetProperty("framework_id").GetString() ?? string.Empty;
            Assert.False(string.IsNullOrWhiteSpace(frameworkId));
            Assert.True(seen.Add(frameworkId), $"Duplicate framework_id '{frameworkId}'");

            string applicability = fw.GetProperty("applicability").GetString() ?? string.Empty;
            Assert.Contains(applicability, ValidApplicability);
            Assert.Equal("Approved", fw.GetProperty("approval_status").GetString());
            Assert.False(string.IsNullOrWhiteSpace(fw.GetProperty("controlling_revision").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(fw.GetProperty("intended_use_scope").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(fw.GetProperty("accountable_owner").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(fw.GetProperty("approved_by").GetString()));
            Assert.True(DateTimeOffset.TryParse(fw.GetProperty("approved_at_utc").GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _));
            Assert.True(fw.GetProperty("jurisdictions").GetArrayLength() > 0, $"[{frameworkId}] must declare jurisdictions.");

            JsonElement controls = fw.GetProperty("controls");
            Assert.True(controls.GetArrayLength() > 0, $"[{frameworkId}] must declare at least one control.");

            foreach (JsonElement control in controls.EnumerateArray())
            {
                string controlId = control.GetProperty("control_id").GetString() ?? "<missing>";
                Assert.False(string.IsNullOrWhiteSpace(control.GetProperty("requirement").GetString()));
                Assert.False(string.IsNullOrWhiteSpace(control.GetProperty("technical_control").GetString()));

                CheckEvidenceArray(repoRoot, frameworkId, controlId, "code_evidence", control.GetProperty("code_evidence"), missingPaths);
                CheckEvidenceArray(repoRoot, frameworkId, controlId, "test_evidence", control.GetProperty("test_evidence"), missingPaths);
            }

            foreach (JsonElement deviation in fw.GetProperty("deviations").EnumerateArray())
            {
                Assert.False(string.IsNullOrWhiteSpace(deviation.GetProperty("deviation_id").GetString()));
                Assert.False(string.IsNullOrWhiteSpace(deviation.GetProperty("rationale").GetString()));
                Assert.False(string.IsNullOrWhiteSpace(deviation.GetProperty("compensating_control").GetString()));
                Assert.False(string.IsNullOrWhiteSpace(deviation.GetProperty("approved_by").GetString()));
                Assert.True(DateTimeOffset.TryParse(deviation.GetProperty("review_due_utc").GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _));
            }
        }

        foreach (string required in RequiredFrameworks)
        {
            Assert.Contains(required, seen);
        }

        Assert.True(
            missingPaths.Count == 0,
            "Regulatory applicability matrix cites missing repository evidence files:\n" + string.Join("\n", missingPaths));
    }

    private static void CheckEvidenceArray(
        string repoRoot,
        string frameworkId,
        string controlId,
        string fieldName,
        JsonElement arrayElement,
        List<string> missingPaths)
    {
        Assert.Equal(JsonValueKind.Array, arrayElement.ValueKind);
        Assert.True(arrayElement.GetArrayLength() > 0, $"[{frameworkId}/{controlId}] {fieldName} cannot be empty.");

        foreach (JsonElement item in arrayElement.EnumerateArray())
        {
            string? rel = item.GetString();
            if (string.IsNullOrWhiteSpace(rel) || Path.IsPathRooted(rel) || rel.Contains("..", StringComparison.Ordinal))
            {
                missingPaths.Add($"[{frameworkId}/{controlId}] invalid {fieldName}: '{rel}'");
                continue;
            }

            string full = Path.Combine(repoRoot, rel.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(full))
            {
                missingPaths.Add($"[{frameworkId}/{controlId}] missing {fieldName}: '{rel}'");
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
