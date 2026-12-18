using System;
using System.Collections.Generic;
using System.IO;

using Cadence.Topology;

namespace Cadence.ToolingCore.Services;

public static partial class PreCommitOpenApiService
{
    private const string KernelApiDirectoryPrefix = "packages/kernel/src/Cadence.Kernel.Api/";
    private const string KernelHostDirectoryPrefix = "apps/kernel-api/src/";

    private static bool IsKernelDomainContractService(string service) =>
        PlatformProductCatalog.IsKernelDomainContract(service);

    /// <summary>
    /// Resolves a repository-relative C# or project path under <c>packages/kernel/src/Cadence.Kernel.Api/</c>
    /// or <c>apps/kernel-api/src/</c> to the exact Kernel bounded-context OpenAPI contract(s) affected by the change.
    /// Domain-specific endpoint/response files isolate to their single bounded-context contract, whereas shared
    /// Kernel API/host composition files fall back to all 8 Kernel bounded-context contracts.
    /// </summary>
    private static bool TryResolveKernelBoundedContextContracts(
        string normalizedRelativePath,
        out IReadOnlyList<string> contracts)
    {
        if (normalizedRelativePath.StartsWith(KernelApiDirectoryPrefix, StringComparison.OrdinalIgnoreCase))
        {
            string relativeInsideApi = normalizedRelativePath[KernelApiDirectoryPrefix.Length..];
            string? singleContract = ResolveKernelApiFileToSingleContract(relativeInsideApi);
            contracts = singleContract is not null
                ? [singleContract]
                : PlatformProductCatalog.KernelBoundedContextContracts;
            return true;
        }

        if (normalizedRelativePath.StartsWith(KernelHostDirectoryPrefix, StringComparison.OrdinalIgnoreCase))
        {
            string relativeInsideHost = normalizedRelativePath[KernelHostDirectoryPrefix.Length..];
            if (relativeInsideHost.StartsWith("Onboarding/", StringComparison.OrdinalIgnoreCase))
            {
                contracts = [PlatformProductCatalog.KernelContractName];
                return true;
            }

            if (string.Equals(relativeInsideHost, "Program.cs", StringComparison.OrdinalIgnoreCase)
                || string.Equals(relativeInsideHost, "KernelOpenApiExtensions.cs", StringComparison.OrdinalIgnoreCase)
                || relativeInsideHost.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            {
                contracts = PlatformProductCatalog.KernelBoundedContextContracts;
                return true;
            }
        }

        contracts = [];
        return false;
    }

    private static string? ResolveKernelApiFileToSingleContract(string relativeInsideApi)
    {
        if (relativeInsideApi.StartsWith("Runtime/", StringComparison.OrdinalIgnoreCase))
        {
            return PlatformProductCatalog.KernelContractName;
        }

        string fileName = Path.GetFileName(relativeInsideApi);
        if (!fileName.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (StartsWithAny(fileName, "KernelProtocolGovernance"))
        {
            return "kernel_governance";
        }

        if (StartsWithAny(fileName, "KernelObservation", "KernelExecution"))
        {
            return "kernel_observations";
        }

        if (StartsWithAny(fileName, "KernelLock"))
        {
            return "kernel_locks";
        }

        if (StartsWithAny(fileName, "KernelProposal"))
        {
            return "kernel_proposals";
        }

        if (StartsWithAny(fileName, "KernelValidation", "KernelWorkQueue"))
        {
            return "kernel_validation";
        }

        if (StartsWithAny(fileName, "KernelTrust", "KernelAuthority"))
        {
            return "kernel_trust";
        }

        if (StartsWithAny(fileName, "KernelPatientIdentity", "KernelIdentityVault"))
        {
            return "kernel_identity";
        }

        if (StartsWithAny(
                fileName,
                "KernelReadEndpoints",
                "KernelReadResponses",
                "KernelLineage",
                "KernelActivity",
                "KernelEvidenceAudit",
                "KernelAuditCheckpoint",
                "KernelLegalHold",
                "KernelNotificationSubscription",
                "KernelSimulation",
                "KernelExport",
                "KernelSchedule",
                "KernelStudyImport",
                "KernelStudyWithdrawal",
                "KernelSiteTimeZone",
                "KernelEntitlement"))
        {
            return PlatformProductCatalog.KernelContractName;
        }

        // Shared core files (e.g., KernelApiEndpointRouteBuilderExtensions.cs, KernelProblems.cs,
        // KernelOpenApiDocuments.cs, KernelReadAccess.cs, KernelReadMasking.cs, KernelStudyLookup.cs)
        // affect all 8 Kernel bounded-context contracts.
        return null;
    }

    private static bool StartsWithAny(string value, params string[] prefixes)
    {
        foreach (string prefix in prefixes)
        {
            if (value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
