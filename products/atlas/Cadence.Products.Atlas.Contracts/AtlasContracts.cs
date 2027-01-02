using System;
using System.Collections.Generic;

using Cadence.Core.GxP.Identity;

namespace Cadence.Products.Atlas.Contracts;

/// <summary>
/// Request payload to evaluate or certify site greenlight activation readiness in Cadence Atlas.
/// </summary>
/// <param name="TenantKey">Strongly-typed tenant scope identifier.</param>
/// <param name="StudyKey">Strongly-typed study identifier.</param>
/// <param name="SiteKey">Strongly-typed clinical site identifier.</param>
/// <param name="CountryCode">ISO-3166 country code for regulatory readiness tracking.</param>
/// <param name="RegulatoryApproved">True when IRB/IEC and regulatory approvals are complete.</param>
/// <param name="ContractExecuted">True when the clinical trial agreement and budget are executed.</param>
/// <param name="EssentialDocumentsFiled">True when all mandatory startup eISF/eTMF documents are filed.</param>
/// <param name="StaffDelegated">True when Principal Investigator and site staff DoA entries are signed.</param>
/// <param name="TrainingComplete">True when protocol and GCP training records are verified.</param>
/// <param name="SupplyReady">True when site operational readiness prerequisites are confirmed.</param>
/// <param name="ReasonForChange">Mandatory 21 CFR Part 11 reason for greenlight evaluation or certification.</param>
/// <param name="StudyCode">Optional human-readable study code correlating with eTMF <c>SiteComplianceCache</c>.</param>
/// <param name="SiteCode">Optional human-readable site code correlating with eTMF <c>SiteComplianceCache</c>.</param>
/// <param name="IsOverridden">Optional sponsor medical/QA override flag for greenlight certification.</param>
/// <param name="OverrideJustification">Mandatory justification when <paramref name="IsOverridden"/> is true.</param>
/// <param name="ExpectedReadinessRevision">Expected readiness revision reviewed by the signer; required for greenlight certification and validated atomically against current server state.</param>
public sealed record SiteGreenlightRequest(
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    ClinicalSiteId SiteKey,
    string CountryCode,
    bool RegulatoryApproved,
    bool ContractExecuted,
    bool EssentialDocumentsFiled,
    bool StaffDelegated,
    bool TrainingComplete,
    bool SupplyReady,
    string ReasonForChange,
    string? StudyCode = null,
    string? SiteCode = null,
    bool IsOverridden = false,
    string? OverrideJustification = null,
    string? ExpectedReadinessRevision = null);

/// <summary>
/// Evaluated and audited site greenlight readiness state for a clinical site.
/// </summary>
/// <param name="GreenlightRecordId">Unique Atlas greenlight record identifier.</param>
/// <param name="TenantKey">Strongly-typed tenant scope identifier.</param>
/// <param name="StudyKey">Strongly-typed study identifier.</param>
/// <param name="SiteKey">Strongly-typed clinical site identifier.</param>
/// <param name="CountryCode">ISO-3166 country code.</param>
/// <param name="CompletedFacetCount">Number of completed greenlight checklist facets out of 6.</param>
/// <param name="IsGreenlit">True when all 6 facets are satisfied and the site is certified active.</param>
/// <param name="Status">Lifecycle status (<c>Pending</c>, <c>Ready</c>, or <c>Greenlit</c>).</param>
/// <param name="AuditBlockHash">Merkle audit chain block hash proving tamper-evident persistence.</param>
/// <param name="EvaluatedAtUtc">UTC timestamp recorded via the clinical clock.</param>
/// <param name="StudyCode">Optional human-readable study code.</param>
/// <param name="SiteCode">Optional human-readable site code.</param>
/// <param name="GreenlightToken">HMAC-SHA256 greenlight token issued upon Part 11 certification.</param>
/// <param name="CertifiedBy">Verified Part 11 signer who certified the site greenlight.</param>
/// <param name="CertifiedAtUtc">UTC timestamp when greenlight certification was completed.</param>
/// <param name="SignatureReceiptId">Verified single-use Part 11 signature token receipt identifier.</param>
/// <param name="IsOverridden">True when certified under an explicit audited override.</param>
/// <param name="UnfulfilledFacets">Structured diagnostics for any unverified or incomplete greenlight facets.</param>
/// <param name="ReadinessRevision">Opaque optimistic-concurrency revision token covering the greenlight record and all live server-verified readiness inputs.</param>
public sealed record SiteGreenlightStatus(
    Guid GreenlightRecordId,
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    ClinicalSiteId SiteKey,
    string CountryCode,
    int CompletedFacetCount,
    bool IsGreenlit,
    string Status,
    string AuditBlockHash,
    DateTimeOffset EvaluatedAtUtc,
    string? StudyCode = null,
    string? SiteCode = null,
    string? GreenlightToken = null,
    string? CertifiedBy = null,
    DateTimeOffset? CertifiedAtUtc = null,
    string? SignatureReceiptId = null,
    bool IsOverridden = false,
    IReadOnlyList<string>? UnfulfilledFacets = null,
    string? ReadinessRevision = null);

/// <summary>
/// Request payload to grant a live Delegation of Authority (DoA) capability to a site staff member.
/// </summary>
/// <param name="TenantKey">Strongly-typed tenant scope identifier.</param>
/// <param name="StudyKey">Strongly-typed study identifier.</param>
/// <param name="SiteKey">Strongly-typed clinical site identifier.</param>
/// <param name="AssigneeActorId">Verified identity of the site staff member receiving the delegated capability.</param>
/// <param name="Capability">Delegated clinical capability token (must not target <c>allocate.*</c>).</param>
/// <param name="ScopeKey">Optional site or study scope key bound to the grant.</param>
/// <param name="SignerDisplayName">Printed name of the Principal Investigator executing the Part 11 e-signature.</param>
/// <param name="SigningIntent">Explicit 21 CFR Part 11 signing meaning.</param>
/// <param name="ReasonForChange">Mandatory reason for granting the delegation.</param>
/// <param name="SignatureTokenId">Optional verified single-use <c>X-Sig-Token</c> <c>jti</c> claim bound by the HTTP endpoint.</param>
public sealed record DoaAssignmentRequest(
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    ClinicalSiteId SiteKey,
    string AssigneeActorId,
    string Capability,
    string? ScopeKey,
    string SignerDisplayName,
    string SigningIntent,
    string ReasonForChange,
    string? SignatureTokenId = null);

/// <summary>
/// Request payload to revoke an existing Delegation of Authority (DoA) capability immediately.
/// </summary>
/// <param name="TenantKey">Strongly-typed tenant scope identifier.</param>
/// <param name="StudyKey">Strongly-typed study identifier.</param>
/// <param name="SiteKey">Strongly-typed clinical site identifier.</param>
/// <param name="AssigneeActorId">Verified identity of the site staff member whose capability is revoked.</param>
/// <param name="Capability">Delegated capability token to revoke.</param>
/// <param name="ScopeKey">Optional site or study scope key bound to the revocation.</param>
/// <param name="SignerDisplayName">Printed name of the signer authorizing the revocation.</param>
/// <param name="SigningIntent">Explicit 21 CFR Part 11 signing meaning.</param>
/// <param name="ReasonForChange">Mandatory reason for revoking the delegation.</param>
/// <param name="SignatureTokenId">Optional verified single-use <c>X-Sig-Token</c> <c>jti</c> claim bound by the HTTP endpoint.</param>
public sealed record DoaRevocationRequest(
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    ClinicalSiteId SiteKey,
    string AssigneeActorId,
    string Capability,
    string? ScopeKey,
    string SignerDisplayName,
    string SigningIntent,
    string ReasonForChange,
    string? SignatureTokenId = null);

/// <summary>
/// Receipt confirming live in-process Delegation of Authority propagation to Core RBAC with Part 11 e-signature and audit proof.
/// </summary>
/// <param name="AssignmentRecordId">Unique Atlas DoA assignment record identifier.</param>
/// <param name="AssigneeActorId">Target site staff actor identifier.</param>
/// <param name="Capability">Affected clinical capability token.</param>
/// <param name="ScopeKey">Effective scope key, if specified.</param>
/// <param name="Status">Resulting delegation state (<c>Active</c> or <c>Revoked</c>).</param>
/// <param name="EffectiveImmediately">True when the post-commit <c>IGxPAuthorityEvaluator</c> probe observed the expected RBAC decision.</param>
/// <param name="PropagationLatencyMs">Elapsed milliseconds from authority commit to observed RBAC decision.</param>
/// <param name="SignatureReceiptId">21 CFR Part 11 electronic signature receipt identifier.</param>
/// <param name="AuditBlockHash">Merkle audit chain block hash for this delegation event.</param>
/// <param name="RecordedAtUtc">UTC timestamp recorded via the clinical clock.</param>
public sealed record DoaPropagationReceipt(
    Guid AssignmentRecordId,
    string AssigneeActorId,
    string Capability,
    string? ScopeKey,
    string Status,
    bool EffectiveImmediately,
    double PropagationLatencyMs,
    string SignatureReceiptId,
    string AuditBlockHash,
    DateTimeOffset RecordedAtUtc);

/// <summary>
/// Request payload to schedule or file a risk-based clinical monitoring visit in Cadence Atlas.
/// </summary>
/// <param name="TenantKey">Strongly-typed tenant scope identifier.</param>
/// <param name="StudyKey">Strongly-typed study identifier.</param>
/// <param name="SiteKey">Strongly-typed clinical site identifier.</param>
/// <param name="VisitType">Monitoring visit classification (e.g. <c>SIV</c>, <c>IMV</c>, <c>COV</c>).</param>
/// <param name="MonitorActorId">Verified identity of the assigned Clinical Research Associate (CRA).</param>
/// <param name="ScheduledDateUtc">Planned UTC date/time for the monitoring visit.</param>
/// <param name="Findings">Optional structured monitoring findings captured during the visit.</param>
/// <param name="ReasonForChange">Mandatory 21 CFR Part 11 reason for scheduling or filing the visit.</param>
public sealed record MonitoringVisitRequest(
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    ClinicalSiteId SiteKey,
    string VisitType,
    string MonitorActorId,
    DateTimeOffset ScheduledDateUtc,
    IReadOnlyList<string>? Findings,
    string ReasonForChange);

/// <summary>
/// Summary of a scheduled or completed risk-based monitoring visit.
/// </summary>
/// <param name="VisitId">Unique Atlas monitoring visit identifier.</param>
/// <param name="TenantKey">Strongly-typed tenant scope identifier.</param>
/// <param name="StudyKey">Strongly-typed study identifier.</param>
/// <param name="SiteKey">Strongly-typed clinical site identifier.</param>
/// <param name="VisitType">Monitoring visit classification.</param>
/// <param name="MonitorActorId">Assigned CRA identity.</param>
/// <param name="Status">Lifecycle status (<c>Scheduled</c> or <c>Reported</c>).</param>
/// <param name="ScheduledDateUtc">Planned UTC visit timestamp.</param>
/// <param name="CompletedAtUtc">UTC completion timestamp when reported; otherwise null.</param>
/// <param name="Findings">Recorded monitoring findings.</param>
/// <param name="AuditBlockHash">Merkle audit chain block hash for the latest visit mutation.</param>
public sealed record MonitoringVisitSummary(
    Guid VisitId,
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    ClinicalSiteId SiteKey,
    string VisitType,
    string MonitorActorId,
    string Status,
    DateTimeOffset ScheduledDateUtc,
    DateTimeOffset? CompletedAtUtc,
    IReadOnlyList<string> Findings,
    string AuditBlockHash);

/// <summary>
/// Request payload to file an eTMF/eISF essential clinical document through <see cref="IAtlasEssentialDocumentStoragePort"/>.
/// </summary>
/// <param name="TenantKey">Strongly-typed tenant scope identifier.</param>
/// <param name="StudyKey">Strongly-typed study identifier.</param>
/// <param name="SiteKey">Strongly-typed clinical site identifier.</param>
/// <param name="TmfZoneCode">DIA TMF Reference Model zone/artifact code (e.g. <c>05.02.01</c>).</param>
/// <param name="Title">Human-readable document title.</param>
/// <param name="FileName">Original file name with extension.</param>
/// <param name="ContentType">MIME content type (e.g. <c>application/pdf</c>).</param>
/// <param name="ContentBytes">Raw binary document payload.</param>
/// <param name="ReasonForChange">Mandatory 21 CFR Part 11 reason for filing the essential document.</param>
/// <param name="Status">Optional initial staging state (<c>DRAFT</c> or <c>PENDING_QC</c>; defaults to <c>DRAFT</c>). Approval states are rejected on upload.</param>
/// <param name="Signer">Disallowed on upload; must be null. Populated exclusively via server-verified Part 11 sign-off.</param>
/// <param name="SignedAtUtc">Disallowed on upload; must be null. Populated exclusively via server-verified Part 11 sign-off.</param>
/// <param name="SignatureReceiptId">Disallowed on upload; must be null. Populated exclusively via server-verified Part 11 sign-off.</param>
/// <param name="SignatureManifestation">Disallowed on upload; must be null. Populated exclusively via server-verified Part 11 sign-off.</param>
public sealed record EssentialDocumentFilingRequest(
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    ClinicalSiteId SiteKey,
    string TmfZoneCode,
    string Title,
    string FileName,
    string ContentType,
    byte[] ContentBytes,
    string ReasonForChange,
    string? Status = null,
    string? Signer = null,
    DateTimeOffset? SignedAtUtc = null,
    string? SignatureReceiptId = null,
    string? SignatureManifestation = null);

/// <summary>
/// Request payload to execute a server-verified 21 CFR Part 11 electronic signature sign-off
/// on an essential clinical document.
/// </summary>
/// <param name="SigningIntent">Explicit 21 CFR Part 11 signing meaning (e.g. <c>APPROVE_ESSENTIAL_DOCUMENT</c>).</param>
/// <param name="ExpectedVersionIndex">Optional optimistic concurrency version index reviewed by the signer.</param>
public sealed record SignOffEssentialDocumentRequest(
    string SigningIntent,
    long? ExpectedVersionIndex = null);

/// <summary>
/// Immutable descriptor of a filed eTMF/eISF essential clinical document.
/// </summary>
/// <param name="DocumentId">Unique Atlas essential document identifier.</param>
/// <param name="TenantKey">Strongly-typed tenant scope identifier.</param>
/// <param name="StudyKey">Strongly-typed study identifier.</param>
/// <param name="SiteKey">Strongly-typed clinical site identifier.</param>
/// <param name="TmfZoneCode">DIA TMF Reference Model zone/artifact code.</param>
/// <param name="Title">Document title.</param>
/// <param name="FileName">Original file name.</param>
/// <param name="ContentType">MIME content type.</param>
/// <param name="SizeBytes">Payload byte length.</param>
/// <param name="Sha256Digest">Lowercase SHA-256 digest of the stored binary payload.</param>
/// <param name="StorageKey">Opaque storage locator returned by <see cref="IAtlasEssentialDocumentStoragePort"/>.</param>
/// <param name="AuditBlockHash">Merkle audit chain block hash proving filing provenance.</param>
/// <param name="FiledAtUtc">UTC timestamp when filed via the clinical clock.</param>
/// <param name="TmfZone">Validated canonical DIA TMF zone number (1–11).</param>
/// <param name="TmfSection">Validated canonical DIA TMF section code (e.g. <c>05.02</c>).</param>
/// <param name="ArtifactName">Validated canonical DIA TMF artifact name.</param>
/// <param name="Status">Document review lifecycle state.</param>
/// <param name="VersionIndex">Monotonic document version index.</param>
/// <param name="Signer">Verified 21 CFR Part 11 signer identity, if signed.</param>
/// <param name="SignedAtUtc">UTC timestamp of Part 11 signature, if signed.</param>
/// <param name="SignatureReceiptId">Verified Part 11 signature receipt identifier, if signed.</param>
/// <param name="SignatureManifestation">21 CFR Part 11 signature manifestation text, if signed.</param>
public sealed record EssentialDocumentDescriptor(
    Guid DocumentId,
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    ClinicalSiteId SiteKey,
    string TmfZoneCode,
    string Title,
    string FileName,
    string ContentType,
    long SizeBytes,
    string Sha256Digest,
    string StorageKey,
    string AuditBlockHash,
    DateTimeOffset FiledAtUtc,
    int? TmfZone = null,
    string? TmfSection = null,
    string? ArtifactName = null,
    string Status = "DRAFT",
    long VersionIndex = 1,
    string? Signer = null,
    DateTimeOffset? SignedAtUtc = null,
    string? SignatureReceiptId = null,
    string? SignatureManifestation = null);

/// <summary>
/// Per-artifact completeness status entry within an Atlas filing completeness report.
/// </summary>
/// <param name="ArtifactCode">Canonical DIA TMF artifact code.</param>
/// <param name="ArtifactName">Canonical DIA TMF artifact name.</param>
/// <param name="Scope">Expected scope (<c>study</c> or <c>site</c>).</param>
/// <param name="Status">Evaluation status (<c>SIGNED</c>, <c>PRESENT</c>, <c>PENDING</c>, or <c>ABSENT</c>).</param>
/// <param name="DocumentId">Matched essential document ID, if present.</param>
/// <param name="VersionIndex">Matched document version index, if present.</param>
public sealed record AtlasArtifactCompletenessItem(
    string? ArtifactCode,
    string ArtifactName,
    string Scope,
    string Status,
    Guid? DocumentId,
    long? VersionIndex);

/// <summary>
/// Native Atlas DIA TMF filing completeness report for a study and optional site.
/// </summary>
/// <param name="TenantKey">Strongly-typed tenant scope identifier.</param>
/// <param name="StudyKey">Strongly-typed study identifier.</param>
/// <param name="SiteKey">Optional clinical site filter.</param>
/// <param name="TaxonomyEdition">DIA TMF Reference Model edition used for evaluation.</param>
/// <param name="IsComplete">True when all expected artifacts are satisfied by eligible approved/filed documents.</param>
/// <param name="ExpectedCount">Total active expected artifact slots.</param>
/// <param name="PresentCount">Count of expected slots satisfied by eligible documents.</param>
/// <param name="CompletenessPercentage">Percentage of expected slots satisfied (0–100).</param>
/// <param name="PresentArtifacts">Names/codes of satisfied expected artifacts.</param>
/// <param name="MissingArtifacts">Names/codes of unsatisfied expected artifacts.</param>
/// <param name="Items">Per-artifact completeness details.</param>
/// <param name="EvaluatedAtUtc">UTC timestamp when completeness was evaluated.</param>
public sealed record AtlasFilingCompletenessReport(
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    ClinicalSiteId? SiteKey,
    string TaxonomyEdition,
    bool IsComplete,
    int ExpectedCount,
    int PresentCount,
    double CompletenessPercentage,
    IReadOnlyList<string> PresentArtifacts,
    IReadOnlyList<string> MissingArtifacts,
    IReadOnlyList<AtlasArtifactCompletenessItem> Items,
    DateTimeOffset EvaluatedAtUtc);

/// <summary>
/// Immutable version and 21 CFR Part 11 electronic signature evidence for an Atlas essential document.
/// </summary>
/// <param name="DocumentId">Unique Atlas essential document identifier.</param>
/// <param name="TmfZoneCode">Validated canonical DIA TMF artifact code.</param>
/// <param name="ArtifactName">Validated canonical DIA TMF artifact name.</param>
/// <param name="VersionIndex">Document version number.</param>
/// <param name="Status">Lifecycle review status.</param>
/// <param name="Sha256Digest">Immutable SHA-256 content digest.</param>
/// <param name="AuditBlockHash">Merkle audit chain block hash.</param>
/// <param name="IsSigned">True when verified Part 11 signer and timestamp are recorded.</param>
/// <param name="Signer">Verified Part 11 signer identity, if signed.</param>
/// <param name="SignedAtUtc">UTC signing timestamp, if signed.</param>
/// <param name="SignatureReceiptId">Single-use signature token receipt identifier, if signed.</param>
/// <param name="SignatureManifestation">Human-readable Part 11 signature manifestation, if signed.</param>
/// <param name="FiledAtUtc">UTC filing timestamp.</param>
public sealed record EssentialDocumentSignatureEvidence(
    Guid DocumentId,
    string TmfZoneCode,
    string ArtifactName,
    long VersionIndex,
    string Status,
    string Sha256Digest,
    string AuditBlockHash,
    bool IsSigned,
    string? Signer,
    DateTimeOffset? SignedAtUtc,
    string? SignatureReceiptId,
    string? SignatureManifestation,
    DateTimeOffset FiledAtUtc);

/// <summary>
/// Retrieved binary payload and integrity metadata for an essential document from <see cref="IAtlasEssentialDocumentStoragePort"/>.
/// </summary>
/// <param name="StorageKey">Opaque storage locator.</param>
/// <param name="ContentType">MIME content type.</param>
/// <param name="Sha256Digest">Lowercase SHA-256 digest of <paramref name="ContentBytes"/>.</param>
/// <param name="ContentBytes">Stored binary payload.</param>
public sealed record EssentialDocumentPayload(
    string StorageKey,
    string ContentType,
    string Sha256Digest,
    byte[] ContentBytes);
