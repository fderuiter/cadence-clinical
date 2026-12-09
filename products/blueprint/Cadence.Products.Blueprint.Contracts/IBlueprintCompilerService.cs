using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;

namespace Cadence.Products.Blueprint.Contracts;

/// <summary>
/// Public contract for Cadence Blueprint deterministic USDM protocol compilation and amendment impact analysis.
/// </summary>
public interface IBlueprintCompilerService
{
    /// <summary>Compiles a version-pinned USDM protocol request into a deterministic build artifact with Merkle audit provenance.</summary>
    /// <param name="caller">Authenticated GxP caller context.</param>
    /// <param name="request">Version-pinned compilation request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The deterministic <see cref="BlueprintCompilationArtifact"/>.</returns>
    Task<BlueprintCompilationArtifact> CompileProtocolAsync(
        GxPCallerContext caller,
        BlueprintCompilationRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Lists recorded compilation artifacts for the specified tenant and study.</summary>
    /// <param name="tenantKey">Strongly-typed tenant scope identifier.</param>
    /// <param name="studyKey">Strongly-typed study scope identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Ordered list of compiled protocol build artifacts.</returns>
    Task<IReadOnlyList<BlueprintCompilationArtifact>> ListCompilationsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken = default);

    /// <summary>Evaluates amendment blast radius and edit-check regressions using real structural, schedule, and validation findings.</summary>
    /// <param name="caller">Authenticated GxP caller context.</param>
    /// <param name="request">Amendment impact evaluation request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The audited <see cref="AmendmentBlastRadiusReport"/>.</returns>
    Task<AmendmentBlastRadiusReport> AnalyzeAmendmentImpactAsync(
        GxPCallerContext caller,
        AmendmentImpactRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Lists recorded amendment blast-radius impact assessments for the specified tenant and study.</summary>
    /// <param name="tenantKey">Strongly-typed tenant scope identifier.</param>
    /// <param name="studyKey">Strongly-typed study scope identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Ordered list of persisted amendment blast-radius reports.</returns>
    Task<IReadOnlyList<AmendmentBlastRadiusReport>> ListAmendmentImpactsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken = default);
}
