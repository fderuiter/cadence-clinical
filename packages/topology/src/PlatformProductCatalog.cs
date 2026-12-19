using System;
using System.Collections.Generic;
using System.Linq;

namespace Cadence.Topology;

/// <summary>
/// Single canonical catalog of the 2+8 product prefixes, platform contracts, and kernel module contracts
/// (ADR-PLATFORM-20261201, ADR-PLATFORM-20261204). Consumed by <see cref="ServiceTopology"/>,
/// <c>Cadence.Apps.Gateway</c>, and <c>Cadence.ToolingCore</c> so product-prefix lists are never duplicated.
/// </summary>
public static class PlatformProductCatalog
{
    /// <summary>The canonical service name of the modular monolith platform host.</summary>
    public const string PlatformHostServiceName = "platform-host";

    /// <summary>The canonical service name of the Clinical Kernel API host.</summary>
    public const string KernelHostServiceName = "kernel";

    /// <summary>The OpenAPI contract name for platform-level endpoints on <c>Cadence.Platform.Host</c>.</summary>
    public const string PlatformContractName = "platform";

    /// <summary>The core route prefix hosted alongside the 8 products on <c>Cadence.Platform.Host</c>.</summary>
    public const string CoreRoutePrefix = "core";

    /// <summary>The OpenAPI contract name for core kernel endpoints on <c>Cadence.Kernel.Host</c>.</summary>
    public const string KernelContractName = "kernel";

    /// <summary>The OpenAPI contract name for the Intelligence module hosted in <c>Cadence.Kernel.Host</c>.</summary>
    public const string IntelligenceContractName = "intelligence";

    /// <summary>The OpenAPI contract name for the Folio eCRF module hosted in <c>Cadence.Kernel.Host</c>.</summary>
    public const string ExecutionFormsContractName = "execution_forms";

    /// <summary>
    /// The 7 partitioned Kernel bounded-context OpenAPI domain contract names hosted in <c>Cadence.Kernel.Host</c>
    /// alongside the core <c>kernel</c> document.
    /// </summary>
    public static IReadOnlyList<string> KernelDomainContracts { get; } =
    [
        "kernel_governance",
        "kernel_identity",
        "kernel_locks",
        "kernel_observations",
        "kernel_proposals",
        "kernel_trust",
        "kernel_validation",
    ];

    /// <summary>
    /// All 8 Kernel-owned bounded-context OpenAPI contract names (<c>kernel</c> plus the 7 <c>kernel_*</c> domains).
    /// </summary>
    public static IReadOnlyList<string> KernelBoundedContextContracts { get; } =
    [
        KernelContractName,
        .. KernelDomainContracts,
    ];

    /// <summary>
    /// The canonical 8 product prefixes hosted in <c>Cadence.Platform.Host</c> under the locked 2+8 taxonomy:
    /// Tier 1 (<c>blueprint</c>, <c>folio</c>, <c>atlas</c>, <c>beacon</c>), Tier 2 (<c>assure</c>),
    /// and Tier 3 (<c>allocate</c>, <c>vigil</c>, <c>lens</c>).
    /// </summary>
    public static IReadOnlyList<string> ProductPrefixes { get; } =
    [
        "blueprint",
        "folio",
        "atlas",
        "beacon",
        "assure",
        "allocate",
        "vigil",
        "lens",
    ];

    /// <summary>
    /// All <c>/api/v1/&lt;prefix&gt;</c> route prefixes served by <c>Cadence.Platform.Host</c>:
    /// <c>platform</c>, <c>core</c>, and the 8 canonical products in <see cref="ProductPrefixes"/>.
    /// </summary>
    public static IReadOnlyList<string> PlatformHostRoutePrefixes { get; } =
    [
        PlatformContractName,
        CoreRoutePrefix,
        .. ProductPrefixes,
    ];

    /// <summary>
    /// All <c>/api/v1/&lt;prefix&gt;</c> route prefixes served by <c>Cadence.Kernel.Host</c>:
    /// <c>kernel</c>, <c>ai</c> (Intelligence module), and <c>execution/forms</c> (Folio eCRF module).
    /// </summary>
    public static IReadOnlyList<string> KernelHostRoutePrefixes { get; } =
    [
        "kernel",
        "ai",
        "execution/forms",
    ];

    /// <summary>
    /// OpenAPI contracts served by <c>Cadence.Kernel.Host</c> (all 8 Kernel bounded-context documents plus
    /// <c>intelligence</c> and <c>execution_forms</c>), keyed by contract name and mapped to the topology service name
    /// and upstream OpenAPI document name.
    /// </summary>
    public static IReadOnlyDictionary<string, (string ServiceName, string UpstreamDocument)> KernelModuleContracts { get; } =
        BuildKernelModuleContracts();

    /// <summary>
    /// OpenAPI contracts served by <c>Cadence.Platform.Host</c> (<c>platform</c> plus all 8 products),
    /// keyed by contract name and mapped to the topology service name and upstream OpenAPI document name.
    /// </summary>
    public static IReadOnlyDictionary<string, (string ServiceName, string UpstreamDocument)> PlatformModuleContracts { get; } =
        BuildPlatformModuleContracts();

    private static readonly HashSet<string> ProductPrefixSet = new(ProductPrefixes, StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> KernelDomainContractSet = new(KernelDomainContracts, StringComparer.OrdinalIgnoreCase);

    /// <summary>Returns <see langword="true"/> when <paramref name="name"/> is one of the 8 canonical 2+8 product prefixes.</summary>
    /// <param name="name">The module or route prefix name to test (case-insensitive).</param>
    /// <returns><see langword="true"/> if <paramref name="name"/> matches a canonical product prefix; otherwise <see langword="false"/>.</returns>
    public static bool IsProductModule(string name) =>
        !string.IsNullOrEmpty(name) && ProductPrefixSet.Contains(name);

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="name"/> is one of the 7 partitioned <c>kernel_*</c>
    /// bounded-context domain contracts hosted inside <c>Cadence.Kernel.Host</c>.
    /// </summary>
    /// <param name="name">The contract name to test (case-insensitive).</param>
    /// <returns><see langword="true"/> if <paramref name="name"/> is a Kernel bounded-context domain contract; otherwise <see langword="false"/>.</returns>
    public static bool IsKernelDomainContract(string name) =>
        !string.IsNullOrEmpty(name) && KernelDomainContractSet.Contains(name);

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="name"/> is a module hosted inside
    /// <c>Cadence.Kernel.Host</c> (<c>execution_forms</c> or <c>intelligence</c>).
    /// </summary>
    /// <param name="name">The module contract name to test (case-insensitive).</param>
    /// <returns><see langword="true"/> if <paramref name="name"/> is a kernel-hosted module; otherwise <see langword="false"/>.</returns>
    public static bool IsKernelHostedModule(string name) =>
        string.Equals(name, ExecutionFormsContractName, StringComparison.OrdinalIgnoreCase)
        || string.Equals(name, IntelligenceContractName, StringComparison.OrdinalIgnoreCase);

    private static Dictionary<string, (string ServiceName, string UpstreamDocument)> BuildKernelModuleContracts()
    {
        var contracts = new Dictionary<string, (string ServiceName, string UpstreamDocument)>(StringComparer.Ordinal);
        foreach (string kernelContract in KernelBoundedContextContracts)
        {
            contracts[kernelContract] = (KernelHostServiceName, kernelContract);
        }

        contracts[IntelligenceContractName] = (KernelHostServiceName, IntelligenceContractName);
        contracts[ExecutionFormsContractName] = (KernelHostServiceName, ExecutionFormsContractName);
        return contracts;
    }

    private static Dictionary<string, (string ServiceName, string UpstreamDocument)> BuildPlatformModuleContracts()
    {
        var contracts = new Dictionary<string, (string ServiceName, string UpstreamDocument)>(StringComparer.Ordinal)
        {
            [PlatformContractName] = (PlatformHostServiceName, PlatformContractName),
        };

        foreach (string product in ProductPrefixes.OrderBy(static p => p, StringComparer.Ordinal))
        {
            contracts[product] = (PlatformHostServiceName, product);
        }

        return contracts;
    }
}
