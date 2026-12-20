using System;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Security;

namespace Cadence.Products.Blueprint.Contracts;

/// <summary>
/// Public contract for 21 CFR Part 11-governed promotion of compiled Cadence Blueprint builds
/// into Core Kernel <c>ProtocolVersion</c> records.
/// </summary>
public interface IBlueprintPromotionService
{
    /// <summary>
    /// Verifies artifact integrity and promotes a compiled Blueprint build into Core Kernel via
    /// <c>ImportProtocolDraft</c> or <c>CreateProtocolDraft</c>, persisting Kernel version linkage
    /// and Merkle audit provenance.
    /// </summary>
    /// <param name="caller">Authenticated GxP caller context.</param>
    /// <param name="buildId">Unique identifier of the Blueprint compilation build to promote.</param>
    /// <param name="request">Promotion mode, target/parent version linkage, amendment metadata, and reason for change.</param>
    /// <param name="verifiedSigner">Server-verified signer display name derived from the validated <c>X-Sig-Token</c>.</param>
    /// <param name="signatureTokenId">Server-verified single-use signature token identifier (<c>jti</c>), when present.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The audited <see cref="BlueprintPromotionResult"/> receipt.</returns>
    Task<BlueprintPromotionResult> PromoteBuildAsync(
        GxPCallerContext caller,
        Guid buildId,
        BlueprintPromotionRequest request,
        string verifiedSigner,
        string? signatureTokenId,
        CancellationToken cancellationToken = default);
}
