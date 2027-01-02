using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;

namespace Cadence.Products.Atlas.Contracts;

/// <summary>
/// Narrow storage port for Cadence Atlas eTMF/eISF essential clinical documents per
/// <c>ADR-PLATFORM-20261201-non-commercial-capability-dispositions</c>, decoupling Atlas from legacy <c>apps/fileshare/</c>.
/// </summary>
public interface IAtlasEssentialDocumentStoragePort
{
    /// <summary>
    /// Stores binary essential document content scoped to <paramref name="tenantKey"/> and returns an opaque storage key.
    /// </summary>
    /// <param name="tenantKey">Strongly-typed tenant scope identifier.</param>
    /// <param name="documentId">Unique essential document identifier.</param>
    /// <param name="contentType">MIME content type.</param>
    /// <param name="contentBytes">Raw binary document payload.</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    /// <returns>Opaque storage key and computed SHA-256 payload digest.</returns>
    Task<(string StorageKey, string Sha256Digest)> StoreAsync(
        ClinicalTenantId tenantKey,
        Guid documentId,
        string contentType,
        byte[] contentBytes,
        CancellationToken cancellationToken);

    /// <summary>
    /// Retrieves previously stored binary document content scoped to <paramref name="tenantKey"/>.
    /// </summary>
    /// <param name="tenantKey">Strongly-typed tenant scope identifier.</param>
    /// <param name="storageKey">Opaque storage locator returned by <see cref="StoreAsync"/>.</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    /// <returns>The stored document payload, or null when not found within <paramref name="tenantKey"/>.</returns>
    Task<EssentialDocumentPayload?> RetrieveAsync(
        ClinicalTenantId tenantKey,
        string storageKey,
        CancellationToken cancellationToken);
}

/// <summary>
/// Site startup greenlight readiness and activation certification service for Cadence Atlas.
/// </summary>
public interface IAtlasSiteStartupService
{
    /// <summary>
    /// Evaluates the 6-facet greenlight checklist for a site using server-side compliance and DoA verification
    /// and records an immutable Merkle audit entry without certifying activation.
    /// </summary>
    /// <param name="caller">Authenticated staff caller context.</param>
    /// <param name="request">Greenlight evaluation request.</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    /// <returns>Evaluated site greenlight status with any unfulfilled facet diagnostics.</returns>
    Task<SiteGreenlightStatus> EvaluateGreenlightAsync(
        GxPCallerContext caller,
        SiteGreenlightRequest request,
        CancellationToken cancellationToken);

    /// <summary>
    /// Certifies 6-facet site greenlight readiness under a verified 21 CFR Part 11 electronic signature,
    /// issuing an HMAC-SHA256 greenlight token sealed with <c>GATEWAY_SECRET</c> when all six facets pass server-side verification.
    /// </summary>
    /// <param name="caller">Authenticated staff caller context.</param>
    /// <param name="request">Greenlight certification request.</param>
    /// <param name="verifiedSignerDisplayName">Signer display name derived from the verified Part 11 <c>X-Sig-Token</c>.</param>
    /// <param name="signatureReceiptId">Unique single-use Part 11 signature token receipt identifier (<c>jti</c>).</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    /// <returns>Certified or unfulfilled site greenlight status.</returns>
    Task<SiteGreenlightStatus> CertifyGreenlightAsync(
        GxPCallerContext caller,
        SiteGreenlightRequest request,
        string verifiedSignerDisplayName,
        string signatureReceiptId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Retrieves the latest recorded greenlight status for a clinical site within <paramref name="tenantKey"/>.
    /// </summary>
    /// <param name="tenantKey">Strongly-typed tenant scope identifier.</param>
    /// <param name="studyKey">Strongly-typed study identifier.</param>
    /// <param name="siteKey">Strongly-typed clinical site identifier.</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    /// <returns>The recorded greenlight status, or null when not yet evaluated.</returns>
    Task<SiteGreenlightStatus?> GetGreenlightStatusAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalSiteId siteKey,
        CancellationToken cancellationToken);
}

/// <summary>
/// Live in-process Delegation of Authority (DoA) service propagating grants and revocations directly to Core RBAC.
/// </summary>
public interface IAtlasDelegationService
{
    /// <summary>
    /// Grants a delegated clinical capability, binds a 21 CFR Part 11 e-signature, and verifies immediate RBAC propagation.
    /// </summary>
    /// <param name="caller">Authenticated Principal Investigator or authorized delegator.</param>
    /// <param name="request">Delegation assignment request.</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    /// <returns>Propagation receipt including observed latency and audit proof.</returns>
    Task<DoaPropagationReceipt> GrantDelegationAsync(
        GxPCallerContext caller,
        DoaAssignmentRequest request,
        CancellationToken cancellationToken);

    /// <summary>
    /// Revokes a delegated clinical capability immediately, binds a 21 CFR Part 11 e-signature, and verifies immediate RBAC denial.
    /// </summary>
    /// <param name="caller">Authenticated Principal Investigator or authorized delegator.</param>
    /// <param name="request">Delegation revocation request.</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    /// <returns>Propagation receipt including observed latency and audit proof.</returns>
    Task<DoaPropagationReceipt> RevokeDelegationAsync(
        GxPCallerContext caller,
        DoaRevocationRequest request,
        CancellationToken cancellationToken);

    /// <summary>
    /// Lists recorded DoA assignment and revocation receipts for a site within <paramref name="tenantKey"/>.
    /// </summary>
    /// <param name="tenantKey">Strongly-typed tenant scope identifier.</param>
    /// <param name="studyKey">Strongly-typed study identifier.</param>
    /// <param name="siteKey">Strongly-typed clinical site identifier.</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    /// <returns>Ordered list of DoA propagation receipts.</returns>
    Task<IReadOnlyList<DoaPropagationReceipt>> ListDelegationsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalSiteId siteKey,
        CancellationToken cancellationToken);
}

/// <summary>
/// Risk-based clinical monitoring visit scheduling and report filing service for Cadence Atlas.
/// </summary>
public interface IAtlasMonitoringService
{
    /// <summary>
    /// Schedules a new monitoring visit for a site with Merkle audit evidence.
    /// </summary>
    /// <param name="caller">Authenticated monitor or CTM caller context.</param>
    /// <param name="request">Monitoring visit scheduling request.</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    /// <returns>Scheduled monitoring visit summary.</returns>
    Task<MonitoringVisitSummary> ScheduleVisitAsync(
        GxPCallerContext caller,
        MonitoringVisitRequest request,
        CancellationToken cancellationToken);

    /// <summary>
    /// Files a monitoring visit completion report with clinical findings and Merkle audit evidence.
    /// </summary>
    /// <param name="caller">Authenticated monitor caller context.</param>
    /// <param name="tenantKey">Strongly-typed tenant scope identifier.</param>
    /// <param name="visitId">Unique monitoring visit identifier.</param>
    /// <param name="findings">Recorded monitoring findings.</param>
    /// <param name="reasonForChange">Mandatory 21 CFR Part 11 reason for filing the report.</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    /// <returns>Updated monitoring visit summary.</returns>
    Task<MonitoringVisitSummary> FileVisitReportAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        Guid visitId,
        IReadOnlyList<string> findings,
        string reasonForChange,
        CancellationToken cancellationToken);

    /// <summary>
    /// Lists monitoring visits for a study and optional site within <paramref name="tenantKey"/>.
    /// </summary>
    /// <param name="tenantKey">Strongly-typed tenant scope identifier.</param>
    /// <param name="studyKey">Strongly-typed study identifier.</param>
    /// <param name="siteKey">Optional clinical site filter.</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    /// <returns>Ordered list of monitoring visit summaries.</returns>
    Task<IReadOnlyList<MonitoringVisitSummary>> ListVisitsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalSiteId? siteKey,
        CancellationToken cancellationToken);
}

/// <summary>
/// eTMF/eISF essential document filing and retrieval service backed by <see cref="IAtlasEssentialDocumentStoragePort"/>.
/// </summary>
public interface IAtlasDocumentService
{
    /// <summary>
    /// Files an essential clinical document via <see cref="IAtlasEssentialDocumentStoragePort"/> and records Merkle audit evidence.
    /// </summary>
    /// <param name="caller">Authenticated staff caller context.</param>
    /// <param name="request">Document filing request.</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    /// <returns>Immutable descriptor of the filed essential document.</returns>
    Task<EssentialDocumentDescriptor> FileDocumentAsync(
        GxPCallerContext caller,
        EssentialDocumentFilingRequest request,
        CancellationToken cancellationToken);

    /// <summary>
    /// Retrieves both descriptor metadata and binary payload for a filed essential document.
    /// </summary>
    /// <param name="tenantKey">Strongly-typed tenant scope identifier.</param>
    /// <param name="documentId">Unique essential document identifier.</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    /// <returns>Descriptor and payload tuple, or null when not found within <paramref name="tenantKey"/>.</returns>
    Task<(EssentialDocumentDescriptor Descriptor, EssentialDocumentPayload Payload)?> RetrieveDocumentAsync(
        ClinicalTenantId tenantKey,
        Guid documentId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Retrieves descriptor metadata for a filed essential document without streaming the binary payload.
    /// </summary>
    /// <param name="tenantKey">Strongly-typed tenant scope identifier.</param>
    /// <param name="documentId">Unique essential document identifier.</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    /// <returns>Document descriptor, or null when not found within <paramref name="tenantKey"/>.</returns>
    Task<EssentialDocumentDescriptor?> RetrieveDocumentMetadataAsync(
        ClinicalTenantId tenantKey,
        Guid documentId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Executes a server-verified 21 CFR Part 11 electronic signature sign-off, binding the signature
    /// to <c>(documentId, versionIndex, sha256Digest)</c>, transitioning eligible documents to <c>APPROVED</c>,
    /// and appending a Merkle audit entry.
    /// </summary>
    /// <param name="caller">Authenticated staff caller context.</param>
    /// <param name="tenantKey">Strongly-typed tenant scope identifier.</param>
    /// <param name="documentId">Unique essential document identifier.</param>
    /// <param name="signingIntent">Explicit 21 CFR Part 11 signing meaning.</param>
    /// <param name="reasonForChange">Mandatory 21 CFR Part 11 reason for change.</param>
    /// <param name="verifiedSignerDisplayName">Signer display name derived from the verified Part 11 <c>X-Sig-Token</c>.</param>
    /// <param name="signatureReceiptId">Single-use verified Part 11 signature token receipt identifier (<c>jti</c>).</param>
    /// <param name="expectedVersionIndex">Optional optimistic concurrency version index reviewed by the signer.</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    /// <returns>Updated descriptor of the signed and approved essential document.</returns>
    Task<EssentialDocumentDescriptor> SignOffDocumentAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        Guid documentId,
        string signingIntent,
        string reasonForChange,
        string verifiedSignerDisplayName,
        string signatureReceiptId,
        long? expectedVersionIndex,
        CancellationToken cancellationToken);

    /// <summary>
    /// Lists filed essential document descriptors for a study and optional site within <paramref name="tenantKey"/>.
    /// </summary>
    /// <param name="tenantKey">Strongly-typed tenant scope identifier.</param>
    /// <param name="studyKey">Strongly-typed study identifier.</param>
    /// <param name="siteKey">Optional clinical site filter.</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    /// <returns>Ordered list of essential document descriptors.</returns>
    Task<IReadOnlyList<EssentialDocumentDescriptor>> ListDocumentsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalSiteId? siteKey,
        CancellationToken cancellationToken);

    /// <summary>
    /// Evaluates DIA TMF filing completeness for a study and optional site against expected artifact codes.
    /// </summary>
    /// <param name="tenantKey">Strongly-typed tenant scope identifier.</param>
    /// <param name="studyKey">Strongly-typed study identifier.</param>
    /// <param name="siteKey">Optional clinical site filter.</param>
    /// <param name="expectedArtifactCodes">Canonical DIA TMF artifact codes or names expected for the scope.</param>
    /// <param name="cutoffUtc">Optional UTC cutoff timestamp for point-in-time completeness evaluation.</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    /// <returns>Deterministic Atlas filing completeness report.</returns>
    Task<AtlasFilingCompletenessReport> EvaluateCompletenessAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalSiteId? siteKey,
        IReadOnlyList<string> expectedArtifactCodes,
        DateTimeOffset? cutoffUtc,
        CancellationToken cancellationToken);

    /// <summary>
    /// Retrieves immutable version and 21 CFR Part 11 electronic signature evidence for a filed essential document.
    /// </summary>
    /// <param name="tenantKey">Strongly-typed tenant scope identifier.</param>
    /// <param name="documentId">Unique essential document identifier.</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    /// <returns>Version signature evidence, or null when not found within <paramref name="tenantKey"/>.</returns>
    Task<EssentialDocumentSignatureEvidence?> GetVersionSignatureEvidenceAsync(
        ClinicalTenantId tenantKey,
        Guid documentId,
        CancellationToken cancellationToken);
}
