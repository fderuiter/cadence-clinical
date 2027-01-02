using System;
using System.Threading;
using System.Threading.Tasks;

namespace Cadence.Kernel.Execution;

/// <summary>
/// Canonical clinical scope resolved for an eCRF form instance from <c>Cadence.Products.Folio.Ecrf</c>
/// and the Clinical Kernel enrollment/site graph (<c>K-XS-2</c>).
/// </summary>
/// <param name="FormId">Canonical eCRF form (collection instance) identifier.</param>
/// <param name="TenantId">Owning tenant identifier.</param>
/// <param name="StudyId">Owning clinical study identifier.</param>
/// <param name="EnrollmentId">Owning participant enrollment identifier.</param>
/// <param name="SiteCode">Resolved canonical site code when the enrollment is assigned to a study site; otherwise <c>null</c>.</param>
/// <param name="SubjectCode">Resolved canonical study-scoped subject code when available; otherwise <c>null</c>.</param>
/// <param name="StudySiteId">Resolved canonical study-site identifier when the enrollment is assigned to a study site; otherwise <c>null</c>.</param>
/// <param name="SiteId">Resolved canonical physical site identifier when the enrollment is assigned to a study site; otherwise <c>null</c>.</param>
public sealed record ClinicalFormScope(
    Guid FormId,
    Guid TenantId,
    Guid StudyId,
    Guid EnrollmentId,
    string? SiteCode,
    string? SubjectCode,
    Guid? StudySiteId = null,
    Guid? SiteId = null);

/// <summary>
/// Read-only cross-boundary port resolving a canonical eCRF form's authoritative clinical scope
/// (<see cref="ClinicalFormScope"/>) without coupling product modules directly to
/// <c>Cadence.Products.Folio.Ecrf</c> or <c>Cadence.Kernel.Persistence</c> (<c>K-XS-2</c>).
/// </summary>
public interface IClinicalFormScopeResolver
{
    /// <summary>
    /// Resolves the canonical clinical scope for <paramref name="formId"/> within <paramref name="tenantId"/>,
    /// or returns <c>null</c> when no matching canonical eCRF form exists in the tenant.
    /// </summary>
    Task<ClinicalFormScope?> ResolveAsync(
        TenantId tenantId,
        Guid formId,
        CancellationToken cancellationToken = default);
}
