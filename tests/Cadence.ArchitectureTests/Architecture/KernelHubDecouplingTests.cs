using System;
using System.IO;
using System.Linq;

using FluentAssertions;

using Xunit;

namespace Cadence.ArchitectureTests.Architecture;

/// <summary>
/// Architecture guards ensuring the decoupled kernel hubs (<c>KernelCommandPipeline.cs</c>,
/// <c>KernelCommandTransaction.cs</c>, <c>KernelPersistenceServiceCollectionExtensions.cs</c>, and
/// <c>apps/kernel-api/src/Program.cs</c>) never regress back into hardcoded domain command switches, inline
/// transaction sidecars, hardcoded multi-aggregate rules, or central endpoint/operator registration lists.
/// </summary>
public sealed class KernelHubDecouplingTests
{
    [Fact(DisplayName = "KernelCommandPipeline_MustNotContainHardcodedDomainCommandSwitches")]
    [Trait("Category", "Architecture")]
    public void KernelCommandPipelineMustNotContainHardcodedDomainCommandSwitches()
    {
        string repoRoot = KernelBoundaryBaseline.RepositoryRoot();
        string path = Path.Combine(
            repoRoot,
            "packages/kernel/src/Cadence.Kernel.Application/Commands/KernelCommandPipeline.cs");
        string source = File.ReadAllText(path);

        string[] forbiddenTokens =
        [
            "ResolveRequiredCommandFamilies",
            "CheckSubscriptionScopingCapsAsync",
            "ImportProtocolDraft",
            "RegisterStudy",
            "AddSiteToStudy",
            "EnrollParticipant",
            "PublishProtocolVersion",
            "ProvisionTenant",
            "Cadence.Products.Folio.Ecrf",
            "Cadence.Kernel.Standards",
        ];

        foreach (string token in forbiddenTokens)
        {
            source.Should().NotContain(
                token,
                $"KernelCommandPipeline.cs must resolve command policies, scoping guards, target resolvers, and legacy request hashes polymorphically via DI rather than referencing '{token}' directly.");
        }
    }

    [Fact(DisplayName = "KernelCommandTransaction_MustNotContainHardcodedDomainSidecarsOrMultiAggregateRules")]
    [Trait("Category", "Architecture")]
    public void KernelCommandTransactionMustNotContainHardcodedDomainSidecarsOrMultiAggregateRules()
    {
        string repoRoot = KernelBoundaryBaseline.RepositoryRoot();
        string path = Path.Combine(
            repoRoot,
            "packages/kernel/src/Cadence.Kernel.Persistence/Commands/KernelCommandTransaction.cs");
        string source = File.ReadAllText(path);

        string[] forbiddenTokens =
        [
            "BiostatExportAuditLogs",
            "LockCertificates",
            "IdentityVaultSql",
            "kernel.legal_holds",
            "SigTokenTransactionAmbient",
            "RegisterStudyWithInitialProtocol",
            "ImportProtocolDraft",
            "FormVersionSnapshot",
            "OrderAtomicStudyRegistration",
            "OrderProtocolDraftImport",
            "OrderSignedLockAssertion",
            "OrderFormSave",
            "OrderProtocolApprovalSnapshots",
        ];

        foreach (string token in forbiddenTokens)
        {
            source.Should().NotContain(
                token,
                $"KernelCommandTransaction.cs must compose sidecars, multi-aggregate rules, and domain SQL error classifiers via DI rather than hardcoding '{token}'.");
        }
    }

    [Fact(DisplayName = "KernelApiHostProgram_MustComposeViaSelfRegisteringHostAndEndpointSlices")]
    [Trait("Category", "Architecture")]
    public void KernelApiHostProgramMustComposeViaSelfRegisteringHostAndEndpointSlices()
    {
        string repoRoot = KernelBoundaryBaseline.RepositoryRoot();
        string path = Path.Combine(repoRoot, "apps/kernel-api/src/Program.cs");
        string source = File.ReadAllText(path);

        source.Should().Contain("AddKernelHostSlices", "apps/kernel-api/src/Program.cs must compose services via self-registering host slices.");
        source.Should().Contain("MapKernelHostSlices", "apps/kernel-api/src/Program.cs must map endpoints via self-registering host and endpoint slices.");

        string[] forbiddenTokens =
        [
            "TrialOnboardingOperator",
            "CommercialBillingOperator",
            "AgentPlanOperator",
            "MapKernelReads",
            "MapKernelProtocolGovernance",
            "MapKernelObservations",
            "MapKernelLocks",
            "MapKernelProposals",
            "MapKernelValidation",
            "MapKernelTrust",
            "MapKernelIdentityVault",
        ];

        foreach (string token in forbiddenTokens)
        {
            source.Should().NotContain(
                token,
                $"apps/kernel-api/src/Program.cs must delegate '{token}' to self-registering IKernelHostSlice / IKernelEndpointSlice / IKernelPlatformOperatorContributor implementations.");
        }
    }

    [Theory(DisplayName = "RefactoredKernelHubs_MustStayAtOrBelow500NonEmptyLines")]
    [Trait("Category", "Architecture")]
    [InlineData("packages/kernel/src/Cadence.Kernel.Application/Commands/KernelCommandPipeline.cs")]
    [InlineData("packages/kernel/src/Cadence.Kernel.Persistence/Commands/KernelCommandTransaction.cs")]
    [InlineData("packages/kernel/src/Cadence.Kernel.Persistence/KernelPersistenceServiceCollectionExtensions.cs")]
    [InlineData("apps/kernel-api/src/Program.cs")]
    public void RefactoredKernelHubsMustStayAtOrBelow500NonEmptyLines(string relativePath)
    {
        string repoRoot = KernelBoundaryBaseline.RepositoryRoot();
        string fullPath = Path.Combine(repoRoot, relativePath);
        int nonEmptyLines = File.ReadAllLines(fullPath).Count(line => !string.IsNullOrWhiteSpace(line));

        nonEmptyLines.Should().BeLessThanOrEqualTo(
            PackageFileSizeSentinelTests.MaxNonEmptyLines,
            $"{relativePath} was decomposed below the 500 non-empty-line ceiling and must not grow back.");
    }
}
