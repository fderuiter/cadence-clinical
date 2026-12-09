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
    string? OverrideJustification = null);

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
    IReadOnlyList<string>? UnfulfilledFacets = null);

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
public sealed record EssentialDocumentFilingRequest(
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    ClinicalSiteId SiteKey,
    string TmfZoneCode,
    string Title,
    string FileName,
    string ContentType,
    byte[] ContentBytes,
    string ReasonForChange);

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
