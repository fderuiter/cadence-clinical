using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Execution;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;

namespace Cadence.Products.Folio.Contracts;

/// <summary>Manages eCRF form opening, observation capture, and 21 CFR Part 11 signing in Cadence Folio.</summary>
public interface IFolioFormService
{
    /// <summary>Opens a new eCRF form instance for a participant visit.</summary>
    /// <param name="caller">Authenticated GxP caller context.</param>
    /// <param name="request">Form opening request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<FolioFormSummary> OpenFormAsync(
        GxPCallerContext caller,
        FolioOpenFormRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Records or updates a clinical field observation on an eCRF form with optimistic concurrency.</summary>
    /// <param name="caller">Authenticated GxP caller context.</param>
    /// <param name="request">Observation update request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<FolioFormSummary> RecordObservationAsync(
        GxPCallerContext caller,
        FolioRecordObservationRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Binds a 21 CFR Part 11 investigator e-signature to the current revision of an eCRF form.</summary>
    /// <param name="caller">Authenticated GxP caller context.</param>
    /// <param name="request">Form signing request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<FolioFormSummary> SignFormAsync(
        GxPCallerContext caller,
        FolioSignFormRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Retrieves a single tenant-scoped eCRF form by identifier.</summary>
    /// <param name="tenantKey">Owning tenant identifier.</param>
    /// <param name="formId">Form identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<FolioFormSummary?> GetFormAsync(
        ClinicalTenantId tenantKey,
        Guid formId,
        CancellationToken cancellationToken = default);

    /// <summary>Lists eCRF forms for a study within a tenant.</summary>
    /// <param name="tenantKey">Owning tenant identifier.</param>
    /// <param name="studyKey">Study identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<IReadOnlyList<FolioFormSummary>> ListFormsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken = default);
}

/// <summary>Executes deterministic edit-check rules against Folio eCRF forms.</summary>
public interface IFolioEditCheckService
{
    /// <summary>Evaluates an edit-check rule against a Folio eCRF form and records the audited result.</summary>
    /// <param name="caller">Authenticated GxP caller context.</param>
    /// <param name="request">Edit-check evaluation request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<FolioEditCheckSummary> EvaluateAsync(
        GxPCallerContext caller,
        FolioEvaluateEditCheckRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Lists recorded edit-check results for a study.</summary>
    /// <param name="tenantKey">Owning tenant identifier.</param>
    /// <param name="studyKey">Study identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<IReadOnlyList<FolioEditCheckSummary>> ListResultsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken = default);
}

/// <summary>Manages discrepancy query raise, answer, and close workflows in Cadence Folio.</summary>
public interface IFolioQueryService
{
    /// <summary>Raises a new discrepancy query against an eCRF form field.</summary>
    /// <param name="caller">Authenticated GxP caller context.</param>
    /// <param name="request">Query creation request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<FolioQuerySummary> RaiseQueryAsync(
        GxPCallerContext caller,
        FolioRaiseQueryRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Records a site answer for an open discrepancy query.</summary>
    /// <param name="caller">Authenticated GxP caller context.</param>
    /// <param name="request">Query answer request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<FolioQuerySummary> AnswerQueryAsync(
        GxPCallerContext caller,
        FolioAnswerQueryRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Closes an answered discrepancy query.</summary>
    /// <param name="caller">Authenticated GxP caller context.</param>
    /// <param name="request">Query closure request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<FolioQuerySummary> CloseQueryAsync(
        GxPCallerContext caller,
        FolioCloseQueryRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Lists discrepancy queries for a study.</summary>
    /// <param name="tenantKey">Owning tenant identifier.</param>
    /// <param name="studyKey">Study identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<IReadOnlyList<FolioQuerySummary>> ListQueriesAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken = default);
}

/// <summary>Manages Source Data Verification (SDV) records in Cadence Folio.</summary>
public interface IFolioSdvService
{
    /// <summary>Records a Source Data Verification attestation against the current revision of a Folio eCRF form.</summary>
    /// <param name="caller">Authenticated GxP caller context.</param>
    /// <param name="request">SDV verification request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<FolioSdvSummary> RecordVerificationAsync(
        GxPCallerContext caller,
        FolioRecordSdvRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Lists SDV verifications for a study.</summary>
    /// <param name="tenantKey">Owning tenant identifier.</param>
    /// <param name="studyKey">Study identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<IReadOnlyList<FolioSdvSummary>> ListVerificationsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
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
