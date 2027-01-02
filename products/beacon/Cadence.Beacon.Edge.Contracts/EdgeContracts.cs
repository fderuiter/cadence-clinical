using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

using Cadence.Kernel;
using Cadence.Kernel.Serialization;

namespace Cadence.Beacon.Edge.Contracts;

/// <summary>JSON converter for <see cref="EdgeTenantId"/>.</summary>
public sealed class EdgeTenantIdJsonConverter : GuidValueObjectJsonConverter<EdgeTenantId>
{
    /// <inheritdoc />
    protected override EdgeTenantId Create(Guid value) => new(value);

    /// <inheritdoc />
    protected override Guid GetValue(EdgeTenantId id) => id.Value;
}

/// <summary>JSON converter for <see cref="EdgeStudyId"/>.</summary>
public sealed class EdgeStudyIdJsonConverter : GuidValueObjectJsonConverter<EdgeStudyId>
{
    /// <inheritdoc />
    protected override EdgeStudyId Create(Guid value) => new(value);

    /// <inheritdoc />
    protected override Guid GetValue(EdgeStudyId id) => id.Value;
}

/// <summary>JSON converter for <see cref="EdgeSiteId"/>.</summary>
public sealed class EdgeSiteIdJsonConverter : GuidValueObjectJsonConverter<EdgeSiteId>
{
    /// <inheritdoc />
    protected override EdgeSiteId Create(Guid value) => new(value);

    /// <inheritdoc />
    protected override Guid GetValue(EdgeSiteId id) => id.Value;
}

/// <summary>JSON converter for <see cref="EdgeParticipantId"/>.</summary>
public sealed class EdgeParticipantIdJsonConverter : GuidValueObjectJsonConverter<EdgeParticipantId>
{
    /// <inheritdoc />
    protected override EdgeParticipantId Create(Guid value) => new(value);

    /// <inheritdoc />
    protected override Guid GetValue(EdgeParticipantId id) => id.Value;
}

/// <summary>Strongly-typed tenant wire identifier for the DB-free Beacon public edge.</summary>
/// <param name="Value">The underlying UUID value.</param>
[JsonConverter(typeof(EdgeTenantIdJsonConverter))]
public readonly record struct EdgeTenantId(Guid Value)
{
    /// <summary>Creates a new time-ordered UUIDv7 tenant identifier.</summary>
    public static EdgeTenantId New() => new(Guid.CreateVersion7());

    /// <summary>True when the identifier carries <see cref="Guid.Empty"/>.</summary>
    public bool IsEmpty => Value == Guid.Empty;

    /// <inheritdoc />
    public override string ToString() => Value.ToString("D");
}

/// <summary>Strongly-typed study wire identifier for the DB-free Beacon public edge.</summary>
/// <param name="Value">The underlying UUID value.</param>
[JsonConverter(typeof(EdgeStudyIdJsonConverter))]
public readonly record struct EdgeStudyId(Guid Value)
{
    /// <summary>Creates a new time-ordered UUIDv7 study identifier.</summary>
    public static EdgeStudyId New() => new(Guid.CreateVersion7());

    /// <summary>True when the identifier carries <see cref="Guid.Empty"/>.</summary>
    public bool IsEmpty => Value == Guid.Empty;

    /// <inheritdoc />
    public override string ToString() => Value.ToString("D");
}

/// <summary>Strongly-typed site wire identifier for the DB-free Beacon public edge.</summary>
/// <param name="Value">The underlying UUID value.</param>
[JsonConverter(typeof(EdgeSiteIdJsonConverter))]
public readonly record struct EdgeSiteId(Guid Value)
{
    /// <summary>Creates a new time-ordered UUIDv7 site identifier.</summary>
    public static EdgeSiteId New() => new(Guid.CreateVersion7());

    /// <summary>True when the identifier carries <see cref="Guid.Empty"/>.</summary>
    public bool IsEmpty => Value == Guid.Empty;

    /// <inheritdoc />
    public override string ToString() => Value.ToString("D");
}

/// <summary>Strongly-typed pseudonymous participant wire identifier for the DB-free Beacon public edge.</summary>
/// <param name="Value">The underlying UUID value.</param>
[JsonConverter(typeof(EdgeParticipantIdJsonConverter))]
public readonly record struct EdgeParticipantId(Guid Value)
{
    /// <summary>Creates a new time-ordered UUIDv7 participant identifier.</summary>
    public static EdgeParticipantId New() => new(Guid.CreateVersion7());

    /// <summary>True when the identifier carries <see cref="Guid.Empty"/>.</summary>
    public bool IsEmpty => Value == Guid.Empty;

    /// <inheritdoc />
    public override string ToString() => Value.ToString("D");
}

/// <summary>A localized consent clause projected across the DB-free participant edge.</summary>
/// <param name="ClauseId">Stable clause identifier.</param>
/// <param name="Title">Plain-language clause heading.</param>
/// <param name="Text">Approved localized clause text.</param>
/// <param name="VersionIndex">Clause revision number.</param>
public sealed record EdgeConsentClause(
    string ClauseId,
    string Title,
    string Text,
    int VersionIndex = 1);

/// <summary>A comprehension check question projected across the DB-free participant edge (no answer keys).</summary>
/// <param name="Id">Stable question identifier.</param>
/// <param name="Text">Localized question prompt.</param>
/// <param name="Options">Allowed selectable answer options.</param>
public sealed record EdgeConsentComprehensionQuestion(
    string Id,
    string Text,
    IReadOnlyList<string> Options);

/// <summary>Participant-safe localized consent template returned by the public participant edge.</summary>
/// <param name="TemplateCode">Canonical template identifier.</param>
/// <param name="TemplateTitle">Participant-facing localized document title.</param>
/// <param name="ConsentRevision">Pinned consent revision identifier.</param>
/// <param name="Locale">Resolved BCP-47 locale tag.</param>
/// <param name="ProtocolVersion">Protocol version bound to the consent document.</param>
/// <param name="DocumentDigestSha256">Canonical SHA-256 digest of the localized consent document.</param>
/// <param name="MinimumComprehensionScore">Minimum required comprehension score (0-100).</param>
/// <param name="RequiresReconsent">Indicates whether this revision requires amendment re-consent.</param>
/// <param name="PublishedAtUtc">UTC timestamp when this revision was published.</param>
/// <param name="SupportedLocales">BCP-47 locales available for this study's consent template.</param>
/// <param name="Clauses">Localized consent clauses.</param>
/// <param name="Questions">Localized comprehension questions (answer keys excluded).</param>
/// <param name="ChangeSummary">Optional plain-language summary of amendment changes.</param>
/// <param name="TenantId">Authoritative server-derived tenant GUID.</param>
/// <param name="StudyId">Authoritative server-derived study GUID.</param>
/// <param name="SiteId">Optional authoritative server-derived site GUID when resolved from participant scope or enrollment.</param>
public sealed record EdgeParticipantConsentTemplate(
    string TemplateCode,
    string TemplateTitle,
    string ConsentRevision,
    string Locale,
    string ProtocolVersion,
    string DocumentDigestSha256,
    int MinimumComprehensionScore,
    bool RequiresReconsent,
    DateTimeOffset PublishedAtUtc,
    IReadOnlyList<string> SupportedLocales,
    IReadOnlyList<EdgeConsentClause> Clauses,
    IReadOnlyList<EdgeConsentComprehensionQuestion> Questions,
    string? ChangeSummary = null,
    [property: JsonPropertyName("tenant_id")] TenantId? TenantId = null,
    [property: JsonPropertyName("study_id")] StudyId? StudyId = null,
    [property: JsonPropertyName("site_id")] SiteId? SiteId = null);

/// <summary>
/// Paired canonical study and site assignment for a participant returned by <c>GET /api/v1/participant/context</c>.
/// </summary>
/// <param name="StudyId">Canonical study GUID.</param>
/// <param name="SiteId">Canonical enrolled site GUID for this study, or null when site assignment is incomplete.</param>
public sealed record EdgeParticipantStudyAssignment(
    [property: JsonPropertyName("study_id")] StudyId StudyId,
    [property: JsonPropertyName("site_id")] SiteId? SiteId = null);

/// <summary>
/// Server-derived canonical participant scope context returned by <c>GET /api/v1/participant/context</c>.
/// </summary>
/// <param name="TenantId">Authoritative canonical tenant GUID from the verified participant credential.</param>
/// <param name="ParticipantId">Authoritative canonical participant GUID from the verified participant credential.</param>
/// <param name="AssignedStudies">Canonical study GUIDs assigned to the participant.</param>
/// <param name="AssignedSites">Canonical site GUIDs assigned to the participant.</param>
/// <param name="StudyAssignments">Paired canonical <c>(study_id, site_id)</c> assignments preventing multi-study site mispairing.</param>
public sealed record EdgeParticipantContextResponse(
    [property: JsonPropertyName("tenant_id")] TenantId TenantId,
    [property: JsonPropertyName("participant_id")] ParticipantId ParticipantId,
    [property: JsonPropertyName("assigned_studies")] IReadOnlyList<Guid> AssignedStudies,
    [property: JsonPropertyName("assigned_sites")] IReadOnlyList<Guid> AssignedSites,
    [property: JsonPropertyName("study_assignments")] IReadOnlyList<EdgeParticipantStudyAssignment>? StudyAssignments = null);

/// <summary>Request payload for participant-scoped camera liveness verification on the public edge.</summary>
/// <param name="TenantKey">Typed tenant identifier.</param>
/// <param name="StudyKey">Typed study identifier.</param>
/// <param name="SiteKey">Typed site identifier.</param>
/// <param name="ParticipantKey">Typed participant identifier.</param>
/// <param name="VideoFrames">Base64-encoded PNG, JPEG, or WebP camera frames.</param>
/// <param name="ChallengeId">Optional liveness challenge identifier.</param>
public sealed record EdgeParticipantLivenessRequest(
    EdgeTenantId TenantKey,
    EdgeStudyId StudyKey,
    EdgeSiteId SiteKey,
    EdgeParticipantId ParticipantKey,
    IReadOnlyList<string> VideoFrames,
    string? ChallengeId = null);

/// <summary>Response payload from participant-scoped camera liveness verification.</summary>
/// <param name="IsLive">True when anti-spoof verification passed.</param>
/// <param name="AntiSpoofScore">Anti-spoof confidence score between 0 and 1.</param>
/// <param name="LivenessToken">Single-use HMAC-SHA256 liveness attestation token when verified.</param>
/// <param name="ExpiresAtUtc">UTC expiry timestamp (15 minutes from issue) when verified.</param>
/// <param name="Status">Machine-readable verification status (VERIFIED, REJECTED, or UNAVAILABLE).</param>
/// <param name="FailureCode">Optional machine-readable failure code.</param>
/// <param name="FailureDetail">Optional human-readable guidance when rejected or unavailable.</param>
public sealed record EdgeParticipantLivenessOutcome(
    bool IsLive,
    decimal AntiSpoofScore,
    string? LivenessToken,
    DateTimeOffset? ExpiresAtUtc,
    string Status,
    string? FailureCode = null,
    string? FailureDetail = null);

/// <summary>
/// Request payload for server-graded participant consent comprehension quiz attempts.
/// </summary>
/// <param name="TenantKey">Typed tenant identifier.</param>
/// <param name="StudyKey">Typed study identifier.</param>
/// <param name="ParticipantKey">Typed participant identifier.</param>
/// <param name="TemplateCode">Pinned template code.</param>
/// <param name="ConsentRevision">Pinned consent revision.</param>
/// <param name="Locale">BCP-47 locale tag presented to the participant.</param>
/// <param name="DocumentDigestSha256">SHA-256 digest of the exact consent document presented.</param>
/// <param name="Answers">Submitted comprehension answers keyed by question identifier.</param>
public sealed record EdgeComprehensionAttemptRequest(
    EdgeTenantId TenantKey,
    EdgeStudyId StudyKey,
    EdgeParticipantId ParticipantKey,
    string TemplateCode,
    string ConsentRevision,
    string Locale,
    string DocumentDigestSha256,
    IReadOnlyDictionary<string, string> Answers);

/// <summary>
/// Server-graded comprehension attempt result carrying a signed attestation token when the threshold is met.
/// </summary>
/// <param name="Passed">True when the server-computed score met or exceeded the template minimum.</param>
/// <param name="Score">Server-computed comprehension score between 0 and 100.</param>
/// <param name="MinimumRequiredScore">Minimum score required by the pinned consent template.</param>
/// <param name="AttestationToken">Short-lived single-use HMAC-SHA256 comprehension attestation token when passed.</param>
/// <param name="ExpiresAtUtc">UTC expiry timestamp of the attestation token when issued.</param>
/// <param name="FailureCode">Machine-readable failure code when rejected.</param>
/// <param name="FailureDetail">Human-readable remediation detail when rejected.</param>
/// <param name="RemediationRequired">True when the participant can remediate and retry the comprehension quiz.</param>
public sealed record EdgeComprehensionAttemptOutcome(
    bool Passed,
    int Score,
    int MinimumRequiredScore,
    string? AttestationToken,
    DateTimeOffset? ExpiresAtUtc,
    string? FailureCode,
    string? FailureDetail,
    bool RemediationRequired);

/// <summary>
/// Request payload for participant electronic consent submission.
/// </summary>
/// <param name="TenantKey">Typed tenant identifier.</param>
/// <param name="StudyKey">Typed study identifier.</param>
/// <param name="SiteKey">Typed site identifier.</param>
/// <param name="ParticipantKey">Typed participant identifier.</param>
/// <param name="TemplateCode">Pinned template code.</param>
/// <param name="ConsentRevision">Pinned consent revision.</param>
/// <param name="Locale">BCP-47 locale tag signed by the participant.</param>
/// <param name="ComprehensionAttestationToken">Single-use server-signed comprehension attestation token.</param>
/// <param name="LivenessAttestationToken">Single-use HMAC-SHA256 biometric liveness attestation token.</param>
/// <param name="SigningIntent">Explicit 21 CFR Part 11 signing meaning.</param>
/// <param name="DocumentDigestSha256">SHA-256 digest of the exact consent document presented.</param>
public sealed record EdgeConsentSubmissionRequest(
    EdgeTenantId TenantKey,
    EdgeStudyId StudyKey,
    EdgeSiteId SiteKey,
    EdgeParticipantId ParticipantKey,
    string TemplateCode,
    string ConsentRevision,
    string Locale,
    string ComprehensionAttestationToken,
    string LivenessAttestationToken,
    string SigningIntent,
    string DocumentDigestSha256);

/// <summary>
/// Confirmed electronic consent capture receipt bound to a 21 CFR Part 11 electronic signature.
/// </summary>
/// <param name="ConsentRecordId">Unique Beacon consent record identifier.</param>
/// <param name="ParticipantKey">Typed participant identifier.</param>
/// <param name="TemplateCode">Signed template code.</param>
/// <param name="ConsentRevision">Signed consent revision.</param>
/// <param name="Locale">Signed BCP-47 locale.</param>
/// <param name="SignatureReceiptId">Electronic signature receipt identifier.</param>
/// <param name="AuditBlockHash">Merkle audit chain block hash proving tamper-evident persistence.</param>
/// <param name="SignedAtUtc">UTC timestamp recorded via the clinical clock.</param>
/// <param name="Status">Current consent lifecycle status (Active or Withdrawn).</param>
public sealed record EdgeConsentConfirmation(
    Guid ConsentRecordId,
    EdgeParticipantId ParticipantKey,
    string TemplateCode,
    string ConsentRevision,
    string Locale,
    string SignatureReceiptId,
    string AuditBlockHash,
    DateTimeOffset SignedAtUtc,
    string Status);

/// <summary>
/// Request body carrying a reason for consent withdrawal.
/// </summary>
/// <param name="Reason">Recorded reason for consent withdrawal.</param>
public sealed record EdgeReasonRequest(string Reason);

/// <summary>
/// Envelope representing an offline eCOA/ePRO or consent submission replayed by the participant portal.
/// </summary>
/// <param name="IdempotencyKey">Client-generated stable idempotency key for deduplication.</param>
/// <param name="ConsentRevision">Consent revision under which the offline payload was captured.</param>
/// <param name="ParticipantKey">Typed participant identifier.</param>
/// <param name="CapturedAtUtc">UTC timestamp when the offline entry was captured on device.</param>
/// <param name="PayloadHash">Deterministic hash of the canonical clinical payload.</param>
/// <param name="Locale">BCP-47 locale tag active during capture.</param>
public sealed record EdgeOfflineSubmissionEnvelope(
    string IdempotencyKey,
    string ConsentRevision,
    EdgeParticipantId ParticipantKey,
    DateTimeOffset CapturedAtUtc,
    string PayloadHash,
    string Locale);

/// <summary>
/// Server confirmation or rejection result for a replayed offline submission envelope.
/// </summary>
/// <param name="Accepted">True when the submission was recorded or matched an existing idempotent receipt.</param>
/// <param name="WasDuplicateReplay">True when an existing attributable receipt was returned without creating a duplicate.</param>
/// <param name="ReceiptId">Unique receipt identifier for the attributable record.</param>
/// <param name="IdempotencyKey">Echoed idempotency key.</param>
/// <param name="ConsentRevision">Echoed consent revision.</param>
/// <param name="ConfirmedAtUtc">UTC timestamp when the server confirmed the submission.</param>
/// <param name="StatusCode">HTTP status semantic (200, 201, 403, or 409).</param>
/// <param name="DenialCode">Machine-readable denial reason when not accepted.</param>
/// <param name="DenialDetail">Human-readable denial explanation when not accepted.</param>
public sealed record EdgeOfflineSubmissionResult(
    bool Accepted,
    bool WasDuplicateReplay,
    Guid? ReceiptId,
    string IdempotencyKey,
    string ConsentRevision,
    DateTimeOffset ConfirmedAtUtc,
    int StatusCode,
    string? DenialCode,
    string? DenialDetail);

/// <summary>
/// Current participant consent and eligibility status evaluated per request.
/// </summary>
/// <param name="ParticipantKey">Typed participant identifier.</param>
/// <param name="IsEligible">True when the participant remains eligible for study participation.</param>
/// <param name="HasActiveConsent">True when an active non-withdrawn consent exists.</param>
/// <param name="IsWithdrawn">True when consent has been withdrawn.</param>
/// <param name="ActiveConsentRevision">Latest signed consent revision, if any.</param>
/// <param name="PendingReconsentRevisions">Amendment revisions requiring re-consent before further clinical writes.</param>
/// <param name="PriorSignedEvidenceCount">Count of preserved historical signed consent records.</param>
public sealed record EdgeParticipantEligibilityStatus(
    EdgeParticipantId ParticipantKey,
    bool IsEligible,
    bool HasActiveConsent,
    bool IsWithdrawn,
    string? ActiveConsentRevision,
    IReadOnlyList<string> PendingReconsentRevisions,
    int PriorSignedEvidenceCount);

/// <summary>
/// Durable ePRO diary submission payload sent by an authenticated participant.
/// </summary>
/// <param name="ParticipantKey">Typed participant identifier.</param>
/// <param name="DiaryId">Diary identifier.</param>
/// <param name="IdempotencyKey">Client-generated idempotency key.</param>
/// <param name="ConsentRevision">Consent revision active during capture.</param>
/// <param name="DeviceTimestampUtc">Device capture timestamp in UTC.</param>
/// <param name="AnswersJson">Serialized diary answers.</param>
/// <param name="OfflineSyncMarkersJson">Optional offline sync metadata.</param>
/// <param name="ValidationErrors">Optional client-detected validation errors.</param>
public sealed record EdgeEproSubmissionRequest(
    EdgeParticipantId ParticipantKey,
    string DiaryId,
    string IdempotencyKey,
    string ConsentRevision,
    DateTimeOffset DeviceTimestampUtc,
    string AnswersJson,
    string? OfflineSyncMarkersJson = null,
    IReadOnlyList<string>? ValidationErrors = null);

/// <summary>
/// Outcome of durable ePRO submission ingestion.
/// </summary>
/// <param name="Accepted">True when accepted or deduplicated.</param>
/// <param name="WasDuplicateReplay">True when a duplicate replay matched an existing receipt.</param>
/// <param name="Outcome">Machine-readable outcome status.</param>
/// <param name="RecordId">Persisted record identifier.</param>
/// <param name="DiaryId">Diary identifier.</param>
/// <param name="IdempotencyKey">Echoed idempotency key.</param>
/// <param name="RecordedAtUtc">UTC timestamp recorded on server.</param>
/// <param name="StatusCode">HTTP status semantic.</param>
/// <param name="DenialCode">Optional denial code.</param>
/// <param name="DenialDetail">Optional denial detail.</param>
public sealed record EdgeEproIngestionResult(
    bool Accepted,
    bool WasDuplicateReplay,
    string Outcome,
    Guid? RecordId,
    string DiaryId,
    string IdempotencyKey,
    DateTimeOffset RecordedAtUtc,
    int StatusCode,
    string? DenialCode,
    string? DenialDetail);

/// <summary>
/// Summary projection of a persisted durable ePRO submission.
/// </summary>
/// <param name="Id">Submission identifier.</param>
/// <param name="ParticipantKey">Typed participant identifier.</param>
/// <param name="DiaryId">Diary identifier.</param>
/// <param name="IdempotencyKey">Idempotency key.</param>
/// <param name="ConsentRevision">Consent revision.</param>
/// <param name="DeviceTimestampUtc">Device timestamp in UTC.</param>
/// <param name="ServerTimestampUtc">Server receipt timestamp in UTC.</param>
/// <param name="AnswersJson">Serialized diary answers.</param>
/// <param name="SyncStatus">Synchronization status.</param>
public sealed record EdgeEproSubmissionSummary(
    Guid Id,
    EdgeParticipantId ParticipantKey,
    string DiaryId,
    string IdempotencyKey,
    string ConsentRevision,
    DateTimeOffset DeviceTimestampUtc,
    DateTimeOffset ServerTimestampUtc,
    string AnswersJson,
    string SyncStatus);

/// <summary>Single participant step-up signature token use record sent to the internal durable replay store.</summary>
/// <param name="TokenId">Single-use signature token identifier (<c>jti</c>).</param>
/// <param name="RetainUntil">UTC timestamp until which replay protection must retain this token identifier.</param>
public sealed record EdgeSigTokenConsumeItem(
    [property: JsonPropertyName("token_id")] string TokenId,
    [property: JsonPropertyName("retain_until")] DateTimeOffset RetainUntil);

/// <summary>Atomic batch request to record first use of one or more participant signature tokens.</summary>
/// <param name="Uses">Non-empty bounded list of signature token uses to record atomically.</param>
public sealed record EdgeSigTokenConsumeRequest(
    [property: JsonPropertyName("uses")] IReadOnlyList<EdgeSigTokenConsumeItem> Uses);
