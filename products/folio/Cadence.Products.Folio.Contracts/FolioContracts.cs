using System;
using System.Collections.Generic;

using Cadence.Core.GxP.Execution;
using Cadence.Core.GxP.Identity;

namespace Cadence.Products.Folio.Contracts;

/// <summary>Request to open a new eCRF form instance for a participant visit in Cadence Folio.</summary>
/// <param name="TenantKey">Owning tenant identifier.</param>
/// <param name="StudyKey">Owning study identifier.</param>
/// <param name="SiteKey">Clinical site identifier.</param>
/// <param name="ParticipantKey">Pseudonymous participant identifier.</param>
/// <param name="VisitCode">Protocol visit code (e.g. <c>VISIT-1</c>).</param>
/// <param name="FormCode">eCRF form template code (e.g. <c>VITALS</c>).</param>
/// <param name="ReasonForChange">Mandatory 21 CFR Part 11 reason for change.</param>
public sealed record FolioOpenFormRequest(
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    ClinicalSiteId SiteKey,
    ClinicalParticipantId ParticipantKey,
    string VisitCode,
    string FormCode,
    string ReasonForChange);

/// <summary>Request to record or update a field observation on an open Folio eCRF form.</summary>
/// <param name="TenantKey">Owning tenant identifier.</param>
/// <param name="FormId">Target eCRF form identifier.</param>
/// <param name="FieldCode">Observation field code (e.g. <c>SYSBP</c>).</param>
/// <param name="FieldValue">Observed value serialized as text.</param>
/// <param name="ExpectedVersionIndex">Expected optimistic concurrency version of the form.</param>
/// <param name="ReasonForChange">Mandatory 21 CFR Part 11 reason for change.</param>
public sealed record FolioRecordObservationRequest(
    ClinicalTenantId TenantKey,
    Guid FormId,
    string FieldCode,
    string FieldValue,
    long ExpectedVersionIndex,
    string ReasonForChange);

/// <summary>Request to apply a 21 CFR Part 11 investigator e-signature to a Folio eCRF form.</summary>
/// <param name="TenantKey">Owning tenant identifier.</param>
/// <param name="FormId">Target eCRF form identifier.</param>
/// <param name="SignerDisplayName">Verified display name of the signing investigator.</param>
/// <param name="ReasonForChange">Mandatory 21 CFR Part 11 signing reason.</param>
public sealed record FolioSignFormRequest(
    ClinicalTenantId TenantKey,
    Guid FormId,
    string SignerDisplayName,
    string ReasonForChange);

/// <summary>Summary projection of a Folio eCRF form instance.</summary>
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

/// <summary>Request to evaluate deterministic edit-check rules against a Folio eCRF form.</summary>
/// <param name="TenantKey">Owning tenant identifier.</param>
/// <param name="StudyKey">Owning study identifier.</param>
/// <param name="FormId">Target eCRF form identifier.</param>
/// <param name="RuleCode">Edit-check rule code (e.g. <c>EC-RANGE-01</c>).</param>
/// <param name="FieldCode">Target field code to validate.</param>
/// <param name="MinNumericValue">Optional inclusive minimum numeric bound.</param>
/// <param name="MaxNumericValue">Optional inclusive maximum numeric bound.</param>
/// <param name="RequireNonEmpty">When true, a missing or blank value fails the edit check.</param>
/// <param name="ReasonForChange">Mandatory 21 CFR Part 11 reason for change.</param>
public sealed record FolioEvaluateEditCheckRequest(
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    Guid FormId,
    string RuleCode,
    string FieldCode,
    decimal? MinNumericValue,
    decimal? MaxNumericValue,
    bool RequireNonEmpty,
    string ReasonForChange);

/// <summary>Outcome of evaluating an edit-check rule against a Folio eCRF form.</summary>
/// <param name="CheckResultId">Unique edit-check execution identifier.</param>
/// <param name="TenantKey">Owning tenant identifier.</param>
/// <param name="StudyKey">Owning study identifier.</param>
/// <param name="FormId">Evaluated eCRF form identifier.</param>
/// <param name="RuleCode">Executed rule code.</param>
/// <param name="FieldCode">Evaluated field code.</param>
/// <param name="Passed">True when the observation satisfied the rule.</param>
/// <param name="Severity">Finding severity (<c>Info</c>, <c>Warning</c>, <c>Error</c>).</param>
/// <param name="Message">Deterministic evaluation message.</param>
/// <param name="AuditBlockHash">Merkle audit chain block hash.</param>
/// <param name="EvaluatedAtUtc">UTC timestamp of evaluation.</param>
public sealed record FolioEditCheckSummary(
    Guid CheckResultId,
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    Guid FormId,
    string RuleCode,
    string FieldCode,
    bool Passed,
    string Severity,
    string Message,
    string AuditBlockHash,
    DateTimeOffset EvaluatedAtUtc);

/// <summary>Request to raise a discrepancy query on a Folio eCRF form field.</summary>
/// <param name="TenantKey">Owning tenant identifier.</param>
/// <param name="StudyKey">Owning study identifier.</param>
/// <param name="FormId">Target eCRF form identifier.</param>
/// <param name="FieldCode">Target field code.</param>
/// <param name="QuestionText">Discrepancy query question.</param>
/// <param name="ReasonForChange">Mandatory 21 CFR Part 11 reason for change.</param>
public sealed record FolioRaiseQueryRequest(
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    Guid FormId,
    string FieldCode,
    string QuestionText,
    string ReasonForChange);

/// <summary>Request to answer an open Folio discrepancy query.</summary>
/// <param name="TenantKey">Owning tenant identifier.</param>
/// <param name="QueryId">Target query identifier.</param>
/// <param name="ResponseText">Site response text.</param>
/// <param name="ReasonForChange">Mandatory 21 CFR Part 11 reason for change.</param>
public sealed record FolioAnswerQueryRequest(
    ClinicalTenantId TenantKey,
    Guid QueryId,
    string ResponseText,
    string ReasonForChange);

/// <summary>Request to close an answered Folio discrepancy query.</summary>
/// <param name="TenantKey">Owning tenant identifier.</param>
/// <param name="QueryId">Target query identifier.</param>
/// <param name="ResolutionNote">Monitor or data manager closure note.</param>
/// <param name="ReasonForChange">Mandatory 21 CFR Part 11 reason for change.</param>
public sealed record FolioCloseQueryRequest(
    ClinicalTenantId TenantKey,
    Guid QueryId,
    string ResolutionNote,
    string ReasonForChange);

/// <summary>Summary projection of a Folio discrepancy query.</summary>
/// <param name="QueryId">Unique query identifier.</param>
/// <param name="TenantKey">Owning tenant identifier.</param>
/// <param name="StudyKey">Owning study identifier.</param>
/// <param name="FormId">Associated eCRF form identifier.</param>
/// <param name="FieldCode">Associated field code.</param>
/// <param name="Status">Lifecycle status (<c>Open</c>, <c>Answered</c>, <c>Closed</c>).</param>
/// <param name="QuestionText">Original query question.</param>
/// <param name="ResponseText">Site response when answered.</param>
/// <param name="ResolutionNote">Closure note when closed.</param>
/// <param name="AuditBlockHash">Merkle audit chain block hash.</param>
/// <param name="VersionIndex">Optimistic concurrency version counter.</param>
/// <param name="UpdatedAtUtc">UTC timestamp of the latest transition.</param>
public sealed record FolioQuerySummary(
    Guid QueryId,
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    Guid FormId,
    string FieldCode,
    string Status,
    string QuestionText,
    string? ResponseText,
    string? ResolutionNote,
    string AuditBlockHash,
    long VersionIndex,
    DateTimeOffset UpdatedAtUtc);

/// <summary>Request to record Source Data Verification (SDV) against a Folio eCRF form revision.</summary>
/// <param name="TenantKey">Owning tenant identifier.</param>
/// <param name="StudyKey">Owning study identifier.</param>
/// <param name="FormId">Verified eCRF form identifier.</param>
/// <param name="SourceReference">Clinical source document reference (e.g. EHR chart accession).</param>
/// <param name="VerificationOutcome">Outcome (<c>Verified</c> or <c>DiscrepancyFound</c>).</param>
/// <param name="ReasonForChange">Mandatory 21 CFR Part 11 reason for change.</param>
public sealed record FolioRecordSdvRequest(
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    Guid FormId,
    string SourceReference,
    string VerificationOutcome,
    string ReasonForChange);

/// <summary>Summary projection of a Folio Source Data Verification record.</summary>
/// <param name="VerificationId">Unique verification identifier.</param>
/// <param name="TenantKey">Owning tenant identifier.</param>
/// <param name="StudyKey">Owning study identifier.</param>
/// <param name="FormId">Verified eCRF form identifier.</param>
/// <param name="FormVersionIndex">Exact form revision verified.</param>
/// <param name="SourceReference">Clinical source document reference.</param>
/// <param name="VerificationOutcome">Verification outcome.</param>
/// <param name="VerifiedBy">Authenticated monitor actor identifier.</param>
/// <param name="AuditBlockHash">Merkle audit chain block hash.</param>
/// <param name="VerifiedAtUtc">UTC timestamp of verification.</param>
public sealed record FolioSdvSummary(
    Guid VerificationId,
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    Guid FormId,
    long FormVersionIndex,
    string SourceReference,
    string VerificationOutcome,
    string VerifiedBy,
    string AuditBlockHash,
    DateTimeOffset VerifiedAtUtc);

/// <summary>Request to attest an electronic source (eSource) capture bound to a Folio form.</summary>
/// <param name="TenantKey">Owning tenant identifier.</param>
/// <param name="StudyKey">Owning study identifier.</param>
/// <param name="FormId">Associated eCRF form identifier.</param>
/// <param name="SourceSystem">Originating clinical source system (e.g. <c>FHIR_R4_CONNECTOR</c>).</param>
/// <param name="ExternalRecordId">External record identifier in the originating system.</param>
/// <param name="PayloadCanonicalJson">Canonical JSON representation of the captured eSource payload.</param>
/// <param name="SignerDisplayName">Verified display name of the attesting investigator.</param>
/// <param name="ReasonForChange">Mandatory 21 CFR Part 11 attestation reason.</param>
public sealed record FolioESourceAttestationRequest(
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    Guid FormId,
    string SourceSystem,
    string ExternalRecordId,
    string PayloadCanonicalJson,
    string SignerDisplayName,
    string ReasonForChange);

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
