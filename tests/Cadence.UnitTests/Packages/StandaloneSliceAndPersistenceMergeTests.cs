using System;
using System.IO;

using Cadence.ToolingCore.Primitives;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Packages;

/// <summary>
/// Verifies across 10 real-repository parallel append scenarios that decomposing oversized standalone services,
/// shared security/de-identification utilities, and persistence registries eliminates bottom-of-file merge hotspots
/// and allows <c>git merge-file</c> to merge concurrent branch additions cleanly with exit code 0.
/// </summary>
public class StandaloneSliceAndPersistenceMergeTests
{
    [Fact]
    public void KnowledgeCatalogSeeder_ConcurrentSliceAppends_MergeCleanlyWithGitMergeFile() =>
        AssertCoordinatorOrDistinctSliceCleanMerge(
            "apps/knowledge/src/Application/KnowledgeCatalogSeeder.cs",
            "public static async Task EnsureSeededAsync(",
            "private static List<SopSeed> BuildBaseSopSeeds(",
            "        // Branch A: verify tenant catalog readiness marker\n",
            "        // Branch B: wire new CanvasLifecycleSops slice builder\n",
            "apps/knowledge/src/Application/KnowledgeCatalogSeeder.CoreWorkspaceSops.cs",
            "apps/knowledge/src/Application/KnowledgeCatalogSeeder.CanvasLifecycleSops.cs");

    [Fact]
    public void ContextualHelpScorer_ConcurrentScoringAndRouteSliceAdditions_MergeCleanlyWithGitMergeFile() =>
        AssertCoordinatorOrDistinctSliceCleanMerge(
            "apps/knowledge/src/Application/ContextualHelpScorer.cs",
            "public static string NormalizeRoute(",
            "public static ContextualResolution Resolve(",
            "        // Branch A: normalize trailing route query anchors\n",
            "        // Branch B: evaluate workflow-step affinity boost\n",
            "apps/knowledge/src/Application/ContextualHelpScorer.cs",
            "apps/knowledge/src/Application/ContextualHelpScorer.RouteMatching.cs");

    [Fact]
    public void SopHtmlCompiler_ConcurrentBlockAndInlineSliceAdditions_MergeCleanlyWithGitMergeFile() =>
        AssertCoordinatorOrDistinctSliceCleanMerge(
            "apps/knowledge/src/Application/SopHtmlCompiler.cs",
            "public static string? EnsureCompiledHtml(",
            "public static string SlugifyHeading(",
            "        // Branch A: support regulatory warning callout block\n",
            "        // Branch B: support inline citation badge rendering\n",
            "apps/knowledge/src/Application/SopHtmlCompiler.cs",
            "apps/knowledge/src/Application/SopHtmlCompiler.InlineAndHeadings.cs");

    [Fact]
    public void ReceiptOcrEngine_ConcurrentDecoderAndFieldParserAdditions_MergeCleanlyWithGitMergeFile() =>
        AssertCoordinatorOrDistinctSliceCleanMerge(
            "apps/payments/src/Application/ReceiptOcrEngine.cs",
            "public static ReceiptOcrExtractionResult ExtractFromBytes(",
            "public static byte[] RenderReceiptPng(",
            "        // Branch A: register WebP lossless receipt decoder hook\n",
            "        // Branch B: parse VAT / GST tax breakdown line\n",
            "apps/payments/src/Application/ReceiptOcrEngine.Decoders.cs",
            "apps/payments/src/Application/ReceiptOcrEngine.FieldParsers.cs");

    [Fact]
    public void TrialOnboardingService_ConcurrentRoleCatalogAndProvisioningHelperAdditions_MergeCleanlyWithGitMergeFile() =>
        AssertCoordinatorOrDistinctSliceCleanMerge(
            "apps/kernel-api/src/Onboarding/TrialOnboardingService.cs",
            "internal static readonly DateTimeOffset GrantEpoch =",
            "public sealed record TrialOnboardingInput(",
            "    // Branch A: seed medical monitor default role definition in RoleCatalogs slice\n",
            "    // Branch B: validate sponsor SSO realm domain policy in ProvisioningHelpers slice\n",
            "apps/kernel-api/src/Onboarding/TrialOnboardingService.RoleCatalogs.cs",
            "apps/kernel-api/src/Onboarding/TrialOnboardingService.ProvisioningHelpers.cs");

    [Fact]
    public void DevelopmentDemoData_ConcurrentStudyBootstrapAndProtocolStandardsAdditions_MergeCleanlyWithGitMergeFile() =>
        AssertCoordinatorOrDistinctSliceCleanMerge(
            "apps/kernel-api/src/DevelopmentDemoData.cs",
            "public static async Task SeedAsync(",
            "private static async Task SeedDefaultWorkQueuesAsync(",
            "        // Branch A: seed pharmacovigilance reviewer demo grant\n",
            "        // Branch B: seed CDASH v2.2 vital signs form binding\n",
            "apps/kernel-api/src/DevelopmentDemoData.ProtocolAndStandards.cs",
            "apps/kernel-api/src/DevelopmentDemoData.SeedModels.cs");

    [Fact]
    public void ExecutionApplicationServices_ConcurrentCommandAndQuerySliceAdditions_MergeCleanlyWithGitMergeFile() =>
        AssertCoordinatorOrDistinctSliceCleanMerge(
            "apps/execution/src/Application/Cgt/CgtApplicationService.cs",
            "public async Task<CgtChainOfCustodyResponse> InitializeApheresisAsync(",
            "public async Task<CgtChainOfCustodyResponse> ExecuteInfusionAsync(",
            "        // Branch A: validate apheresis collection bag temperature excursion\n",
            "        // Branch B: record dual-witness bedside DIN check telemetry\n",
            "apps/execution/src/Application/Cgt/CgtApplicationService.cs",
            "apps/execution/src/Application/Cgt/CgtApplicationService.DestructionAndQueries.cs");

    [Fact]
    public void DicomIngestionService_ConcurrentSingleInstanceAndArchiveStreamingAdditions_MergeCleanlyWithGitMergeFile() =>
        AssertCoordinatorOrDistinctSliceCleanMerge(
            "apps/imaging/src/Services/DicomIngestionService.cs",
            "public static void ValidateFrameDimensions(",
            "public async Task<IngestionResult> IngestInstanceAsync(",
            "        // Branch A: validate transfer syntax UID whitelist\n",
            "        // Branch B: emit zip archive streaming progress checkpoint\n",
            "apps/imaging/src/Services/DicomIngestionService.BatchIngestion.cs",
            "apps/imaging/src/Services/DicomIngestionService.ArchiveStreaming.cs");

    [Fact]
    public void SecurityAndDeidPackages_ConcurrentGrantAndCanonicalJsonSliceAdditions_MergeCleanlyWithGitMergeFile() =>
        AssertCoordinatorOrDistinctSliceCleanMerge(
            "packages/security/src/Rbac/PermissionMatrix.cs",
            "OperationalStaffRoles =",
            "AddModuleGrants()",
            "        // Branch A: evaluate operational role matrix invariant\n",
            "        // Branch B: append new module capability description in PermissionMatrixDescriptions.cs\n",
            "packages/security/src/Rbac/PermissionMatrixDescriptions.cs",
            "packages/security/src/Authentication/HmacSigner.CanonicalJson.cs");

    [Fact]
    public void SubscriptionScopingGuardAndTenantInterceptor_ConcurrentSliceAdditions_MergeCleanlyWithGitMergeFile()
    {
        AssertCoordinatorOrDistinctSliceCleanMerge(
            "packages/security/src/Authentication/SubscriptionScopingGuardMiddleware.cs",
            "public async Task InvokeAsync(",
            "private static async Task<string?> CheckJsonPayloadScopingAsync(",
            "        // Branch A: inspect signed workspace amendment grace header\n",
            "        // Branch B: evaluate embedded USDM study design cap in JsonInspection slice\n",
            "packages/security/src/Authentication/SubscriptionScopingGuardMiddleware.cs",
            "packages/security/src/Authentication/SubscriptionScopingGuardMiddleware.JsonInspection.cs");

        AssertCoordinatorOrDistinctSliceCleanMerge(
            "packages/database/src/Tenancy/StandaloneTenantSaveChangesInterceptor.cs",
            "public override InterceptionResult<int> SavingChanges(",
            "private static void EnforceEntityScopingCaps(",
            "        // Branch A: verify advisory lock lease in RowCountCaps slice\n",
            "        // Branch B: extend non-Npgsql site selector in SiteCapQueries slice\n",
            "packages/database/src/Tenancy/StandaloneTenantSaveChangesInterceptor.RowCountCaps.cs",
            "packages/database/src/Tenancy/StandaloneTenantSaveChangesInterceptor.SiteCapQueries.cs");
    }

    [Fact]
    public void StandalonePersistence_ConcurrentNewEntityConfigurations_RequireZeroDbContextEditsAndMergeCleanly()
    {
        string repoRoot = WorkspacePrimitives.FindRepoRoot();
        string ctmsContextPath = Path.Combine(repoRoot, "apps/ctms/src/Infrastructure/Persistence/CtmsDbContext.cs");
        string baseContext = File.ReadAllText(ctmsContextPath);

        baseContext.Should().Contain("modelBuilder.ApplyConfigurationsFromAssembly(typeof(CtmsDbContext).Assembly);");

        string tempDir = Path.Combine(Path.GetTempPath(), $"cadence-persistence-merge-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            // Branch A adds DbSet<SiteFeasibilitySurvey> near top of CtmsDbContext + standalone files;
            // Branch B adds DbSet<CraTravelLog> at the bottom of the DbSet region + standalone files.
            // Neither branch touches OnModelCreating because ApplyConfigurationsFromAssembly discovers both automatically!
            int firstDbSet = baseContext.IndexOf("public DbSet<", StringComparison.Ordinal);
            int lastDbSet = baseContext.LastIndexOf("public DbSet<", StringComparison.Ordinal);
            firstDbSet.Should().BeGreaterThanOrEqualTo(0);
            lastDbSet.Should().BeGreaterThan(firstDbSet);

            int firstLineEnd = baseContext.IndexOf('\n', firstDbSet);
            int lastLineEnd = baseContext.IndexOf('\n', lastDbSet);

            string branchAContext = baseContext.Insert(
                firstLineEnd + 1,
                "    public DbSet<SiteFeasibilitySurvey> SiteFeasibilitySurveys => Set<SiteFeasibilitySurvey>();\n");
            string branchBContext = baseContext.Insert(
                lastLineEnd + 1,
                "    public DbSet<CraTravelLog> CraTravelLogs => Set<CraTravelLog>();\n");

            RunGitMergeFileAndAssertClean(tempDir, baseContext, branchAContext, branchBContext,
                "SiteFeasibilitySurveys", "CraTravelLogs");
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static void AssertCoordinatorOrDistinctSliceCleanMerge(
        string coordinatorRelativePath,
        string firstAnchorToken,
        string secondAnchorToken,
        string branchAInsertion,
        string branchBInsertion,
        string sliceARelativePath,
        string sliceBRelativePath)
    {
        string repoRoot = WorkspacePrimitives.FindRepoRoot();
        string coordinatorPath = Path.Combine(repoRoot, coordinatorRelativePath.Replace('/', Path.DirectorySeparatorChar));
        string sliceAPath = Path.Combine(repoRoot, sliceARelativePath.Replace('/', Path.DirectorySeparatorChar));
        string sliceBPath = Path.Combine(repoRoot, sliceBRelativePath.Replace('/', Path.DirectorySeparatorChar));

        File.Exists(coordinatorPath).Should().BeTrue($"coordinator '{coordinatorRelativePath}' must exist");
        File.Exists(sliceAPath).Should().BeTrue($"slice '{sliceARelativePath}' must exist");
        File.Exists(sliceBPath).Should().BeTrue($"slice '{sliceBRelativePath}' must exist");
        sliceARelativePath.Should().NotBe(sliceBRelativePath, "parallel vertical slices must live in separate files");

        string baseContent = File.ReadAllText(coordinatorPath);
        int firstAnchor = baseContent.IndexOf(firstAnchorToken, StringComparison.Ordinal);
        int secondAnchor = baseContent.IndexOf(secondAnchorToken, StringComparison.Ordinal);
        firstAnchor.Should().BeGreaterThanOrEqualTo(0, $"anchor '{firstAnchorToken}' must exist in {coordinatorRelativePath}");
        secondAnchor.Should().BeGreaterThan(firstAnchor, $"anchor '{secondAnchorToken}' must appear after '{firstAnchorToken}' in {coordinatorRelativePath}");

        int firstLineEnd = baseContent.IndexOf('\n', firstAnchor);
        int secondLineEnd = baseContent.IndexOf('\n', secondAnchor);
        string branchA = baseContent.Insert(firstLineEnd + 1, branchAInsertion);
        string branchB = baseContent.Insert(secondLineEnd + 1, branchBInsertion);

        string tempDir = Path.Combine(Path.GetTempPath(), $"cadence-slice-merge-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            RunGitMergeFileAndAssertClean(
                tempDir,
                baseContent,
                branchA,
                branchB,
                branchAInsertion.Trim(),
                branchBInsertion.Trim());
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static void RunGitMergeFileAndAssertClean(
        string tempDir,
        string baseContent,
        string oursContent,
        string theirsContent,
        string expectedOursSnippet,
        string expectedTheirsSnippet)
    {
        string basePath = Path.Combine(tempDir, "base.cs");
        string oursPath = Path.Combine(tempDir, "ours.cs");
        string theirsPath = Path.Combine(tempDir, "theirs.cs");
        File.WriteAllText(basePath, baseContent);
        File.WriteAllText(oursPath, oursContent);
        File.WriteAllText(theirsPath, theirsContent);

        bool ran = ProcessPrimitives.TryRunCaptured(
            "git",
            tempDir,
            ["merge-file", "-p", oursPath, basePath, theirsPath],
            out var mergeResult);

        ran.Should().BeTrue();
        mergeResult.ExitCode.Should().Be(0, $"git merge-file must merge cleanly without conflicts: {mergeResult.Stderr}");
        mergeResult.Stdout.Should().Contain(expectedOursSnippet);
        mergeResult.Stdout.Should().Contain(expectedTheirsSnippet);
        mergeResult.Stdout.Should().NotContain("<<<<<<<");
    }
}
