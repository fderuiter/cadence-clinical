using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;

namespace Cadence.Products.Beacon.Contracts;

/// <summary>
/// Durable ePRO diary submission payload sent by an authenticated participant.
/// </summary>
public sealed record BeaconEproSubmissionRequest(
    ClinicalParticipantId ParticipantKey,
    string DiaryId,
    string IdempotencyKey,
    string ConsentRevision,
    DateTimeOffset DeviceTimestampUtc,
    string AnswersJson,
    string? OfflineSyncMarkersJson = null,
    IReadOnlyList<string>? ValidationErrors = null);

/// <summary>
/// Outcome of durable ePRO submission ingestion (accepted, duplicate replay, quarantined, defeated, or denied).
/// </summary>
public sealed record BeaconEproIngestionResult(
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
public sealed record BeaconEproSubmissionSummary(
    Guid Id,
    ClinicalParticipantId ParticipantKey,
    string DiaryId,
    string IdempotencyKey,
    string ConsentRevision,
    DateTimeOffset DeviceTimestampUtc,
    DateTimeOffset ServerTimestampUtc,
    string AnswersJson,
    string SyncStatus);

/// <summary>
/// Summary projection of a quarantined ePRO submission awaiting triage.
/// </summary>
public sealed record BeaconEproQuarantineSummary(
    Guid Id,
    ClinicalParticipantId ParticipantKey,
    string DiaryId,
    string IdempotencyKey,
    DateTimeOffset DeviceTimestampUtc,
    string ValidationErrorsJson,
    string Status,
    DateTimeOffset UpdatedAtUtc);

/// <summary>
/// Summary projection of a defeated ePRO submission preserved for conflict-resolution auditability.
/// </summary>
public sealed record BeaconEproDefeatedSummary(
    Guid Id,
    ClinicalParticipantId ParticipantKey,
    string DiaryId,
    string IdempotencyKey,
    Guid WinningSubmissionId,
    DateTimeOffset DeviceTimestampUtc,
    string Status,
    DateTime CreatedAtUtc);

/// <summary>
/// Bounded keyset-paginated slice of Beacon records with opaque next-page cursor metadata.
/// </summary>
public sealed record BeaconPage<T>(
    IReadOnlyList<T> Items,
    string? NextCursor,
    bool HasMore);

/// <summary>
/// Public contract for durable ePRO submission ingestion, quarantine, and conflict-resolution persistence in Cadence Beacon.
/// </summary>
public interface IBeaconEproIngestionService
{
    /// <summary>
    /// Ingests a participant ePRO submission with scope, active consent, re-consent, quarantine, and conflict-resolution checks.
    /// </summary>
    Task<BeaconEproIngestionResult> IngestSubmissionAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        BeaconEproSubmissionRequest request,
        CancellationToken cancellationToken = default) =>
        IngestSubmissionAsync(caller, tenantKey, studyKey, request, verifiedSigTokenId: null, cancellationToken);

    /// <summary>
    /// Ingests a participant ePRO submission with scope, active consent, re-consent, quarantine, conflict-resolution checks,
    /// and optional verified 21 CFR Part 11 step-up signature token linkage for immutable auditability.
    /// </summary>
    Task<BeaconEproIngestionResult> IngestSubmissionAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        BeaconEproSubmissionRequest request,
        string? verifiedSigTokenId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists durable ePRO submissions for a participant within a study (bounded to default server page size).
    /// </summary>
    Task<IReadOnlyList<BeaconEproSubmissionSummary>> ListSubmissionsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists a bounded keyset-paginated page of durable ePRO submissions for a participant within a study.
    /// </summary>
    Task<BeaconPage<BeaconEproSubmissionSummary>> ListSubmissionsPageAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId participantKey,
        int? limit = null,
        string? cursor = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists quarantined ePRO submissions for a study, optionally filtered by participant (bounded to default server page size).
    /// </summary>
    Task<IReadOnlyList<BeaconEproQuarantineSummary>> ListQuarantinedAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId? participantKey = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists a bounded keyset-paginated page of quarantined ePRO submissions for a study,
    /// optionally filtered by participant and caller site scope.
    /// </summary>
    Task<BeaconPage<BeaconEproQuarantineSummary>> ListQuarantinedPageAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId? participantKey = null,
        GxPCallerContext? caller = null,
        int? limit = null,
        string? cursor = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists defeated ePRO submissions for a study, optionally filtered by participant (bounded to default server page size).
    /// </summary>
    Task<IReadOnlyList<BeaconEproDefeatedSummary>> ListDefeatedAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId? participantKey = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists a bounded keyset-paginated page of defeated ePRO submissions for a study,
    /// optionally filtered by participant and caller site scope.
    /// </summary>
    Task<BeaconPage<BeaconEproDefeatedSummary>> ListDefeatedPageAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalParticipantId? participantKey = null,
        GxPCallerContext? caller = null,
        int? limit = null,
        string? cursor = null,
        CancellationToken cancellationToken = default);
}
