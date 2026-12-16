using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

using Cadence.Cli.Services;
using Cadence.Security.Rbac;

using FluentAssertions;

using Xunit;

namespace Cadence.ArchitectureTests.Architecture;

/// <summary>
/// Verifies that the static RBAC role-to-permission grant inventory (<see cref="PermissionMatrix.ROLE_PERMISSIONS"/>)
/// matches the owner-sharded shrink-only baselines under <see cref="PermissionMatrixRatchetService.BaselineDirectory"/>,
/// that the legacy monolithic baseline no longer exists, that no shadow static role-permission lookup table exists
/// outside <see cref="PermissionMatrix"/>, and that any unbaselined grant fails both the xUnit sentinel and the
/// Native-AOT CLI gate.
/// </summary>
public class PermissionMatrixSentinelTests
{
    private const string RemediationGuidance =
        "Evaluate clinical authority and capability grants through the central kernel policy evaluator " +
        "(AuthorityEvaluator / Capability grants in the kernel command pipeline, CLINICAL_KERNEL_SPECIFICATION.md §4 " +
        "and ADR-2600) rather than adding static role-to-permission entries to PermissionMatrix.";

    private static readonly object Gate = new();

    [Fact(DisplayName = "PermissionMatrix_RoleToPermissionGrants_MustMatchShrinkOnlyBaseline")]
    [Trait("Category", "Architecture")]
    public void PermissionMatrixRoleToPermissionGrantsMustMatchShrinkOnlyBaseline()
    {
        var runtimeGrants = PermissionMatrixRatchetService.GetRuntimeGrants();
        runtimeGrants.Should().NotBeEmpty();

        string repoRoot = KernelBoundaryBaseline.RepositoryRoot();
        var inventoried = PermissionMatrixRatchetService.InventoryGrants(repoRoot);
        inventoried.Should().Equal(
            runtimeGrants,
            "source Grant(...) declarations across packages/security/src/Rbac and apps/ must match compiled PermissionMatrix.ROLE_PERMISSIONS");

        File.Exists(Path.Combine(repoRoot, PermissionMatrixRatchetService.LegacyMonolithicBaselinePath))
            .Should().BeFalse("monolithic permission-matrix.baseline.txt must not exist once sharded by resource domain");

        string shardDir = Path.Combine(repoRoot, PermissionMatrixRatchetService.BaselineDirectory);
        var comparison = VerifyShards(runtimeGrants, shardDir);
        comparison.IsClean.Should().BeTrue(
            comparison.Describe("PermissionMatrix", nameof(PermissionMatrixSentinelTests), RemediationGuidance));

        Directory.Exists(shardDir).Should().BeTrue();
        var shardFiles = Directory.GetFiles(shardDir, "*" + PermissionMatrixRatchetService.ShardExtension, SearchOption.TopDirectoryOnly);
        shardFiles.Should().NotBeEmpty();
        foreach (string shardFile in shardFiles)
        {
            string expectedDomain = Path.GetFileName(shardFile)[..^PermissionMatrixRatchetService.ShardExtension.Length];
            var lines = PermissionMatrixRatchetService.ParseBaselineLines(File.ReadAllText(shardFile));
            lines.Should().NotBeEmpty("empty resource-domain shards must be deleted automatically");
            lines.Should().BeInAscendingOrder(StringComparer.Ordinal).And.OnlyHaveUniqueItems();
            lines.Should().OnlyContain(line => line.Split('|').Length == 3, "each line is role|resource|action");
            lines.Should().OnlyContain(
                line => PermissionMatrixRatchetService.ExtractResourceDomain(line) == expectedDomain,
                "every grant must live in its owning resource-domain shard");
        }

        PermissionMatrixRatchetService.Check(repoRoot).Should().Be(0);
    }

    [Fact(DisplayName = "PermissionMatrix_UpdateMode_DeletesEmptyShards_AndNeverAddsUnbaselinedGrants")]
    [Trait("Category", "Architecture")]
    public void PermissionMatrixUpdateModeDeletesEmptyShardsAndNeverAddsUnbaselinedGrants()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"permission-matrix-shards-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            PermissionMatrixRatchetService.WriteShards(
                ["crc|ctms_doa|read", "crc|ctms_doa|create", "pi|legacy_dead|read"],
                tempDir);
            string legacyShard = Path.Combine(tempDir, "legacy.baseline.txt");
            string ctmsShard = Path.Combine(tempDir, "ctms.baseline.txt");
            File.Exists(legacyShard).Should().BeTrue();

            var comparison = VerifyShards(
                actual: ["crc|ctms_doa|read", "crc|shadow_new|escalate"],
                baselineDirectory: tempDir,
                updateOverride: true);

            File.Exists(legacyShard).Should().BeFalse("legacy shard reached zero entries and must be deleted");
            File.Exists(ctmsShard).Should().BeTrue();
            PermissionMatrixRatchetService.ReadBaselineShards(tempDir).Should().Equal("crc|ctms_doa|read");
            comparison.StaleEntries.Should().BeEmpty();
            comparison.NewViolations.Should().Equal("crc|shadow_new|escalate");
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact(DisplayName = "ProductionAssemblies_MustNotDeclareShadowRolePermissionMatrices")]
    [Trait("Category", "Architecture")]
    public void ProductionAssembliesMustNotDeclareShadowRolePermissionMatrices()
    {
        var shadowFields = KernelBoundaryRules.LoadAllProductionCadenceAssemblies()
            .SelectMany(KernelBoundaryRules.GetLoadableTypes)
            .Where(t => t != typeof(PermissionMatrix))
            .SelectMany(t => t.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Where(IsShadowRolePermissionField)
                .Select(f => $"{t.FullName}.{f.Name}"))
            .ToList();

        shadowFields.Should().BeEmpty(
            "all static role-to-permission dictionaries must live in Cadence.Security.Rbac.PermissionMatrix so the permission-matrix ratchet inventories 100% of grants");
    }

    [Fact(DisplayName = "PermissionMatrix_Bites_OnSyntheticUnbaselinedGrant")]
    [Trait("Category", "Architecture")]
    public void PermissionMatrixBitesOnSyntheticUnbaselinedGrant()
    {
        const string syntheticSource = """
            namespace Cadence.Security.Rbac;
            public static partial class PermissionMatrix
            {
                private static void AddShadowGrants()
                {
                    Grant(RoleNormalization.ROLE_CRC, "unblinded_arm_assignment", "read", "export");
                    Grant("shadow_admin", "audit_trail", "delete");
                }
            }
            """;

        var extracted = PermissionMatrixRatchetService.ExtractDirectSourceGrants(syntheticSource);
        extracted.Should().Equal(
            "crc|unblinded_arm_assignment|export",
            "crc|unblinded_arm_assignment|read",
            "shadow_admin|audit_trail|delete");

        var baseline = PermissionMatrixRatchetService.GetRuntimeGrants();
        var (added, stale) = PermissionMatrixRatchetService.Compare(baseline.Concat(extracted), baseline);
        added.Should().Equal(extracted);
        stale.Should().BeEmpty();

        var comparison = ShrinkOnlyBaseline.Compare(
            PermissionMatrixRatchetService.BaselineDirectory + "/",
            baseline.Concat(extracted),
            baseline);
        comparison.IsClean.Should().BeFalse();
        comparison.Describe("PermissionMatrix", nameof(PermissionMatrixSentinelTests), RemediationGuidance)
            .Should().Contain("AuthorityEvaluator");
    }

    private static ShrinkOnlyBaseline.Comparison VerifyShards(
        IReadOnlyList<string> actual,
        string baselineDirectory,
        bool? updateOverride = null)
    {
        bool shouldUpdate = updateOverride ?? KernelBoundaryBaseline.UpdateRequested;
        if (!shouldUpdate)
        {
            return ShrinkOnlyBaseline.Compare(
                PermissionMatrixRatchetService.BaselineDirectory + "/",
                actual,
                PermissionMatrixRatchetService.ReadBaselineShards(baselineDirectory));
        }

        lock (Gate)
        {
            var comparison = ShrinkOnlyBaseline.Compare(
                PermissionMatrixRatchetService.BaselineDirectory + "/",
                actual,
                PermissionMatrixRatchetService.ReadBaselineShards(baselineDirectory));

            if (Directory.Exists(baselineDirectory))
            {
                var staleByDomain = comparison.StaleEntries
                    .GroupBy(PermissionMatrixRatchetService.ExtractResourceDomain, StringComparer.Ordinal)
                    .ToDictionary(g => g.Key, g => g.ToHashSet(StringComparer.Ordinal), StringComparer.Ordinal);

                foreach (string shardPath in Directory.GetFiles(baselineDirectory, "*" + PermissionMatrixRatchetService.ShardExtension, SearchOption.TopDirectoryOnly))
                {
                    string fileName = Path.GetFileName(shardPath);
                    string domain = fileName[..^PermissionMatrixRatchetService.ShardExtension.Length];
                    var existing = PermissionMatrixRatchetService.ParseBaselineLines(File.ReadAllText(shardPath));
                    if (existing.Count == 0)
                    {
                        File.Delete(shardPath);
                        continue;
                    }

                    if (!staleByDomain.TryGetValue(domain, out var staleSet) || staleSet.Count == 0)
                    {
                        continue;
                    }

                    var kept = existing
                        .Except(staleSet, StringComparer.Ordinal)
                        .Distinct(StringComparer.Ordinal)
                        .Order(StringComparer.Ordinal)
                        .ToList();

                    if (kept.Count == 0)
                    {
                        File.Delete(shardPath);
                    }
                    else if (!existing.SequenceEqual(kept, StringComparer.Ordinal))
                    {
                        File.WriteAllText(
                            shardPath,
                            string.Join("\n", PermissionMatrixRatchetService.DefaultBaselineHeader.Concat(kept)) + "\n");
                    }
                }
            }

            return ShrinkOnlyBaseline.Compare(
                PermissionMatrixRatchetService.BaselineDirectory + "/",
                actual,
                PermissionMatrixRatchetService.ReadBaselineShards(baselineDirectory));
        }
    }

    private static bool IsShadowRolePermissionField(FieldInfo field)
    {
        var type = field.FieldType;
        if (!type.IsGenericType)
        {
            return false;
        }

        var def = type.GetGenericTypeDefinition();
        if (def != typeof(Dictionary<,>) && def != typeof(IReadOnlyDictionary<,>) && def != typeof(IDictionary<,>))
        {
            return false;
        }

        var args = type.GetGenericArguments();
        if (args[0] != typeof(string) || !args[1].IsGenericType)
        {
            return false;
        }

        var innerDef = args[1].GetGenericTypeDefinition();
        if (innerDef == typeof(Dictionary<,>) || innerDef == typeof(IReadOnlyDictionary<,>) || innerDef == typeof(IDictionary<,>))
        {
            return args[1].GetGenericArguments()[0] == typeof(string);
        }

        return args[1].GetGenericArguments().FirstOrDefault() == typeof(string) &&
               (field.Name.Contains("Permission", StringComparison.OrdinalIgnoreCase) ||
                field.Name.Contains("Grant", StringComparison.OrdinalIgnoreCase));
    }
}
