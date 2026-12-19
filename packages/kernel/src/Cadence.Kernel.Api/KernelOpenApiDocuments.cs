using System;
using System.Collections.Generic;
using System.Linq;

namespace Cadence.Kernel.Api;

/// <summary>
/// Describes a Kernel-owned OpenAPI document served by <c>Cadence.Kernel.Host</c>.
/// </summary>
/// <param name="DocumentName">The OpenAPI document name served at <c>/openapi/{DocumentName}.json</c>.</param>
/// <param name="IncludeUngrouped">
/// When <see langword="true"/>, ungrouped host endpoints (such as <c>/healthz</c>, <c>/status</c>, and
/// <c>/api/v1/kernel/operations/*</c>) are included in this document alongside endpoints explicitly assigned to it.
/// </param>
public sealed record KernelOpenApiDocumentDescriptor(string DocumentName, bool IncludeUngrouped);

/// <summary>
/// Canonical deterministic registry of the 8 bounded-context OpenAPI documents owned by <c>Cadence.Kernel.Host</c>
/// (mirroring <c>GxPModuleRegistry</c> on <c>Cadence.Platform.Host</c>).
/// </summary>
public static class KernelOpenApiDocuments
{
    /// <summary>Core Kernel contract: host probes, runtime operations, reads, study imports, entitlements, and trial onboarding.</summary>
    public const string Core = "kernel";

    /// <summary>Protocol governance contract: protocol versions, artifacts, effectivities, study sites, withdrawals, and legal hold.</summary>
    public const string Governance = "kernel_governance";

    /// <summary>Observations and execution contract: clinical observations and participant enrollments.</summary>
    public const string Observations = "kernel_observations";

    /// <summary>Locks contract: assertion locks, SDV, and medical review.</summary>
    public const string Locks = "kernel_locks";

    /// <summary>Proposals contract: governed proposals and approvals.</summary>
    public const string Proposals = "kernel_proposals";

    /// <summary>Validation contract: standards validation findings and work queues.</summary>
    public const string Validation = "kernel_validation";

    /// <summary>Trust contract: roles, grants, qualifications, authority freshness, and authority control.</summary>
    public const string Trust = "kernel_trust";

    /// <summary>Identity contract: patient identity stewardship, identity vault, and privacy governance.</summary>
    public const string Identity = "kernel_identity";

    /// <summary>
    /// All 8 Kernel-owned bounded-context OpenAPI documents in deterministic order (<c>kernel</c> followed by the 7
    /// <c>kernel_*</c> domain contracts in ordinal order).
    /// </summary>
    public static IReadOnlyList<KernelOpenApiDocumentDescriptor> All { get; } =
    [
        new(Core, IncludeUngrouped: true),
        new(Governance, IncludeUngrouped: false),
        new(Identity, IncludeUngrouped: false),
        new(Locks, IncludeUngrouped: false),
        new(Observations, IncludeUngrouped: false),
        new(Proposals, IncludeUngrouped: false),
        new(Trust, IncludeUngrouped: false),
        new(Validation, IncludeUngrouped: false),
    ];

    /// <summary>Ordered list of all 8 Kernel-owned OpenAPI document names.</summary>
    public static IReadOnlyList<string> DocumentNames { get; } =
        All.Select(static descriptor => descriptor.DocumentName).ToArray();

    private static readonly HashSet<string> DocumentNameSet = new(DocumentNames, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="documentName"/> is one of the 8 Kernel-owned bounded-context
    /// OpenAPI documents (excluding hosted modules <c>execution_forms</c> and <c>intelligence</c>).
    /// </summary>
    /// <param name="documentName">The OpenAPI document name to test.</param>
    /// <returns><see langword="true"/> if <paramref name="documentName"/> is a Kernel bounded-context document.</returns>
    public static bool IsKernelDocument(string documentName) =>
        !string.IsNullOrWhiteSpace(documentName) && DocumentNameSet.Contains(documentName);
}
