using System;
using System.Collections.Generic;

using Cadence.Core.GxP.Execution;
using Cadence.Core.GxP.Identity;

namespace Cadence.Products.Folio.Contracts;

/// <summary>Summary projection of a Folio eCRF form instance used by read-only cross-product reconciliation.</summary>
/// <param name="FormId">Unique form identifier.</param>
/// <param name="TenantKey">Owning tenant identifier.</param>
/// <param name="StudyKey">Owning study identifier.</param>
/// <param name="SiteKey">Clinical site identifier.</param>
/// <param name="ParticipantKey">Pseudonymous participant identifier.</param>
/// <param name="VisitCode">Protocol visit code.</param>
/// <param name="FormCode">eCRF form code.</param>
/// <param name="Status">Lifecycle status (<c>Draft</c>, <c>Completed</c>, <c>Signed</c>).</param>
/// <param name="Observations">Captured field values keyed by field code.</param>
/// <param name="SignatureReceiptId">21 CFR Part 11 signature receipt identifier when signed.</param>
/// <param name="AuditBlockHash">Merkle audit chain block hash of the latest mutation.</param>
/// <param name="VersionIndex">Optimistic concurrency version counter.</param>
/// <param name="UpdatedAtUtc">UTC timestamp of the latest mutation.</param>
public sealed record FolioFormSummary(
    Guid FormId,
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    ClinicalSiteId SiteKey,
    ClinicalParticipantId ParticipantKey,
    string VisitCode,
    string FormCode,
    string Status,
    IReadOnlyDictionary<string, string> Observations,
    string? SignatureReceiptId,
    string AuditBlockHash,
    long VersionIndex,
    DateTimeOffset UpdatedAtUtc);

/// <summary>Request to attest an electronic source (eSource) capture bound to a Folio form.</summary>
/// <param name="TenantKey">Owning tenant identifier.</param>
/// <param name="StudyKey">Owning study identifier.</param>
/// <param name="FormId">Associated eCRF form identifier.</param>
/// <param name="SourceSystem">Originating clinical source system (e.g. <c>FHIR_R4_CONNECTOR</c>).</param>
/// <param name="ExternalRecordId">External record identifier in the originating system.</param>
/// <param name="PayloadCanonicalJson">Canonical JSON representation of the captured eSource payload.</param>
/// <param name="SignerDisplayName">Verified display name of the attesting investigator.</param>
/// <param name="ReasonForChange">Mandatory 21 CFR Part 11 attestation reason.</param>
/// <param name="SiteCode">Optional clinical site scope identifier for site-level lock evaluation.</param>
/// <param name="SubjectCode">Optional subject/participant scope identifier for subject-level lock evaluation.</param>
/// <param name="EnrollmentId">Optional canonical enrollment identifier for enrollment-level lock evaluation.</param>
public sealed record FolioESourceAttestationRequest(
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    Guid FormId,
    string SourceSystem,
    string ExternalRecordId,
    string PayloadCanonicalJson,
    string SignerDisplayName,
    string ReasonForChange,
    string? SiteCode = null,
    string? SubjectCode = null,
    Guid? EnrollmentId = null);

/// <summary>Summary projection of a signed Folio eSource attestation.</summary>
/// <param name="AttestationId">Unique eSource attestation identifier.</param>
/// <param name="TenantKey">Owning tenant identifier.</param>
/// <param name="StudyKey">Owning study identifier.</param>
/// <param name="FormId">Associated eCRF form identifier.</param>
/// <param name="SourceSystem">Originating clinical source system.</param>
/// <param name="ExternalRecordId">External record identifier.</param>
/// <param name="PayloadSha256">SHA-256 digest of the canonical eSource payload.</param>
/// <param name="SignatureReceiptId">21 CFR Part 11 e-signature receipt identifier.</param>
/// <param name="AuditBlockHash">Merkle audit chain block hash.</param>
/// <param name="AttestedAtUtc">UTC timestamp of attestation.</param>
public sealed record FolioESourceSummary(
    Guid AttestationId,
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    Guid FormId,
    string SourceSystem,
    string ExternalRecordId,
    string PayloadSha256,
    string SignatureReceiptId,
    string AuditBlockHash,
    DateTimeOffset AttestedAtUtc);

/// <summary>Request to screen a participant in Folio and synchronize the screening enrollment to Cadence Core.</summary>
/// <param name="TenantKey">Owning tenant identifier.</param>
/// <param name="StudyKey">Owning study identifier.</param>
/// <param name="SiteKey">Clinical site identifier.</param>
/// <param name="ParticipantKey">Pseudonymous participant identifier.</param>
/// <param name="SubjectCode">Study-scoped subject code.</param>
/// <param name="ReasonForChange">Mandatory 21 CFR Part 11 reason for change.</param>
/// <param name="ScreenedAtUtc">Optional screening UTC timestamp.</param>
public sealed record FolioScreenSubjectRequest(
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    ClinicalSiteId SiteKey,
    ClinicalParticipantId ParticipantKey,
    string SubjectCode,
    string ReasonForChange,
    DateTimeOffset? ScreenedAtUtc = null);

/// <summary>Request to transition a Folio subject's lifecycle disposition and synchronize Core enrollment status (<c>1f920117</c>).</summary>
/// <param name="TenantKey">Owning tenant identifier.</param>
/// <param name="EnrollmentId">Core enrollment identifier.</param>
/// <param name="TargetStatus">Target canonical Core enrollment status.</param>
/// <param name="ReasonForChange">Mandatory 21 CFR Part 11 reason for change.</param>
/// <param name="EffectiveAtUtc">Optional effective UTC timestamp.</param>
public sealed record FolioTransitionSubjectStatusRequest(
    ClinicalTenantId TenantKey,
    Guid EnrollmentId,
    GxPEnrollmentStatus TargetStatus,
    string ReasonForChange,
    DateTimeOffset? EffectiveAtUtc = null);
