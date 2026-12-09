using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Execution;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;

namespace Cadence.Products.Folio.Contracts;

/// <summary>Read-only projection reader for legacy Folio form records used by Tier-3 Vigil SAE reconciliation.</summary>
public interface IFolioFormReader
{
    /// <summary>Retrieves a single tenant-scoped eCRF form summary by identifier.</summary>
    /// <param name="tenantKey">Owning tenant identifier.</param>
    /// <param name="formId">Form identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<FolioFormSummary?> GetFormAsync(
        ClinicalTenantId tenantKey,
        Guid formId,
        CancellationToken cancellationToken = default);
}

/// <summary>Manages 21 CFR Part 11 eSource origin attestations in Cadence Folio.</summary>
public interface IFolioESourceService
{
    /// <summary>Attests an electronic source capture with SHA-256 payload digest and Part 11 e-signature.</summary>
    /// <param name="caller">Authenticated GxP caller context.</param>
    /// <param name="request">eSource attestation request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<FolioESourceSummary> AttestSourceAsync(
        GxPCallerContext caller,
        FolioESourceAttestationRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Lists eSource attestations for a study.</summary>
    /// <param name="tenantKey">Owning tenant identifier.</param>
    /// <param name="studyKey">Study identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<IReadOnlyList<FolioESourceSummary>> ListAttestationsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken = default);
}

/// <summary>Synchronizes Folio participant screening and lifecycle transitions with Cadence Core (<c>1f920117</c>).</summary>
public interface IFolioEnrollmentSyncService
{
    /// <summary>Screens a participant in Folio and creates the canonical Core enrollment in <see cref="GxPEnrollmentStatus.Screening"/>.</summary>
    /// <param name="caller">Authenticated GxP caller context.</param>
    /// <param name="request">Screening request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<GxPEnrollmentRecord> ScreenSubjectAsync(
        GxPCallerContext caller,
        FolioScreenSubjectRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Transitions a participant's Core enrollment status from Folio so Core and Assure lock readiness stay synchronized.</summary>
    /// <param name="caller">Authenticated GxP caller context.</param>
    /// <param name="request">Status transition request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<GxPEnrollmentRecord> TransitionSubjectStatusAsync(
        GxPCallerContext caller,
        FolioTransitionSubjectStatusRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Lists Core enrollments visible to Folio for a study.</summary>
    /// <param name="tenantKey">Owning tenant identifier.</param>
    /// <param name="studyKey">Study identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<IReadOnlyList<GxPEnrollmentRecord>> ListEnrollmentsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken = default);
}
