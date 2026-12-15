using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;

namespace Cadence.Core.GxP.Security;

/// <summary>Result of evaluating whether a tenant's configured residency is served by the active deployment region.</summary>
/// <param name="IsAllowed">True only when the tenant's residency is confirmed to match (or be unrestricted for) the active vault region.</param>
/// <param name="TenantResidency">The tenant's configured residency code, if known.</param>
/// <param name="VaultRegion">The active deployment's IdentityVault region, if known.</param>
/// <param name="Reason">Explanation when <paramref name="IsAllowed"/> is false.</param>
public sealed record GxPResidencyCheckResult(
    bool IsAllowed,
    string? TenantResidency = null,
    string? VaultRegion = null,
    string? Reason = null)
{
    /// <summary>Creates an allowed residency check result.</summary>
    public static GxPResidencyCheckResult Allowed(string? tenantResidency, string? vaultRegion) =>
        new(true, tenantResidency, vaultRegion, null);

    /// <summary>Creates a denied residency check result.</summary>
    public static GxPResidencyCheckResult Denied(string reason, string? tenantResidency = null, string? vaultRegion = null) =>
        new(false, tenantResidency, vaultRegion, reason);
}

/// <summary>
/// Typed cross-module port (<c>K-XS-2</c>, <c>CORE-NFR-714</c>) verifying that a tenant's Kernel data residency
/// matches the active deployment's <c>IdentitySealer</c> region before product modules encrypt, decrypt, or mutate PII/PHI.
/// </summary>
public interface IGxPIdentityResidencyPort
{
    /// <summary>
    /// Verifies that <paramref name="tenantId"/> is permitted to process direct identifiers in this deployment region.
    /// Fails closed whenever the tenant cannot be verified or its residency does not match the active region.
    /// </summary>
    Task<GxPResidencyCheckResult> EnsureResidencyAsync(
        ClinicalTenantId tenantId,
        CancellationToken cancellationToken);
}

internal sealed class UnavailableIdentityResidencyPort : IGxPIdentityResidencyPort
{
    public Task<GxPResidencyCheckResult> EnsureResidencyAsync(
        ClinicalTenantId tenantId,
        CancellationToken cancellationToken) =>
        Task.FromResult(GxPResidencyCheckResult.Denied(
            "Identity residency enforcement port is unavailable; PII processing is blocked fail-closed."));
}
