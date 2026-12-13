using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Security;

namespace Cadence.Products.Beacon.Contracts;

/// <summary>Structured participant demographics input carried on screening and update requests.</summary>
/// <param name="Name">Participant name.</param>
/// <param name="Birthdate">ISO-8601 birthdate string.</param>
/// <param name="Gender">Gender string.</param>
/// <param name="Race">Race string.</param>
public sealed record DemographicsPayload(string? Name, string? Birthdate, string? Gender, string? Race);

/// <summary>Wire payload identifying a consented protocol version.</summary>
/// <param name="StudyKey">Study code.</param>
/// <param name="VersionTag">Protocol version tag.</param>
/// <param name="VersionIndex">Monotonic protocol version index.</param>
[JsonConverter(typeof(ProtocolVersionPayloadJsonConverter))]
public sealed record ProtocolVersionPayload(string StudyKey, string VersionTag, int VersionIndex);

/// <summary>Request body for <c>POST /api/v1/beacon/subjects</c>.</summary>
/// <param name="SubjectCode">Subject code.</param>
/// <param name="StudyKey">Target clinical study code.</param>
/// <param name="SiteKey">Optional target clinical site code.</param>
/// <param name="Demographics">Optional participant demographics.</param>
/// <param name="StratFactors">Optional stratification factors.</param>
/// <param name="IcfSigned">Whether informed consent is signed.</param>
/// <param name="IcfSignedDate">Timestamp when consent was signed.</param>
/// <param name="ProtocolVersion">Protocol version reference.</param>
/// <param name="ChangeReason">Audit reason for change.</param>
[JsonConverter(typeof(SubjectCreateRequestJsonConverter))]
public sealed record SubjectCreateRequest(
    string? SubjectCode,
    string? StudyKey,
    string? SiteKey,
    DemographicsPayload? Demographics = null,
    IReadOnlyDictionary<string, object?>? StratFactors = null,
    bool IcfSigned = false,
    DateTimeOffset? IcfSignedDate = null,
    ProtocolVersionPayload? ProtocolVersion = null,
    string? ChangeReason = null);

/// <summary>Request body for <c>POST /api/v1/beacon/subjects/{subjectId}/consent</c> and <c>/consents</c>.</summary>
/// <param name="ProtocolVersion">Protocol version consented to.</param>
/// <param name="IcfSigned">Whether consent is signed.</param>
/// <param name="IcfSignedDate">Timestamp when consent was signed.</param>
/// <param name="RequiresReconsent">Whether re-consent is required.</param>
/// <param name="IsPaperOverride">Whether a paper override is recorded.</param>
public sealed record SubjectConsentRequest(
    ProtocolVersionPayload ProtocolVersion,
    bool IcfSigned,
    DateTimeOffset? IcfSignedDate = null,
    bool RequiresReconsent = false,
    bool IsPaperOverride = false);

/// <summary>Request body for <c>PATCH /api/v1/beacon/subjects/{subjectId}/site</c>.</summary>
/// <param name="SiteKey">Target clinical site code.</param>
[JsonConverter(typeof(SubjectSiteAssignmentRequestJsonConverter))]
public sealed record SubjectSiteAssignmentRequest(string? SiteKey);

/// <summary>Request body for <c>PATCH /api/v1/beacon/subjects/{subjectId}/state</c>.</summary>
/// <param name="Status">Target status string.</param>
/// <param name="State">Alternative target state property.</param>
public sealed record SubjectStateUpdateRequest(string? Status, string? State)
{
    /// <summary>Resolves the requested target state using <c>Status ?? State</c>.</summary>
    public string? Target => Status ?? State;
}

/// <summary>Request body for <c>PUT /api/v1/beacon/subjects/{subjectId}/demographics</c>.</summary>
/// <param name="Demographics">Updated demographics payload.</param>
/// <param name="StratFactors">Updated stratification factors.</param>
public sealed record SubjectDemographicsUpdateRequest(
    DemographicsPayload? Demographics,
    IReadOnlyDictionary<string, object?>? StratFactors);

/// <summary>Request body for signed amendment re-consent at <c>POST /api/v1/beacon/amendments/reconsent</c>.</summary>
/// <param name="SubjectKey">Target subject identifier or code.</param>
/// <param name="StudyKey">Target study code.</param>
/// <param name="ProtocolVersion">Amended protocol version tag.</param>
/// <param name="VersionIndex">Protocol version index.</param>
/// <param name="IcfSigned">Whether re-consent was signed.</param>
/// <param name="SignatureType">Signature modality (<c>ECONSENT</c>, etc.).</param>
[JsonConverter(typeof(SubjectReconsentRequestJsonConverter))]
public sealed record SubjectReconsentRequest(
    string SubjectKey,
    string StudyKey,
    string ProtocolVersion,
    int VersionIndex = 2,
    bool IcfSigned = true,
    string SignatureType = "ECONSENT");

/// <summary>Wire response for recorded consent receipts.</summary>
/// <param name="Id">Consent record identifier.</param>
/// <param name="SubjectKey">Subject code.</param>
/// <param name="ProtocolVersion">Protocol version reference.</param>
/// <param name="IcfSigned">Whether consent is signed.</param>
/// <param name="IcfSignedDate">When consent was signed.</param>
/// <param name="RequiresReconsent">Whether re-consent is required.</param>
/// <param name="IsPaperOverride">Whether a paper override applies.</param>
/// <param name="Version">Concurrency version.</param>
[JsonConverter(typeof(SubjectConsentResponseJsonConverter))]
public sealed record SubjectConsentResponse(
    Guid Id,
    string SubjectKey,
    ProtocolVersionPayload ProtocolVersion,
    bool IcfSigned,
    DateTimeOffset? IcfSignedDate,
    bool RequiresReconsent,
    bool IsPaperOverride,
    long Version);

/// <summary>Wire summary for a participant subject record.</summary>
/// <param name="Id">Subject record UUID.</param>
/// <param name="SubjectKey">Subject code.</param>
/// <param name="StudyKey">Study code.</param>
/// <param name="SiteKey">Optional assigned site code.</param>
/// <param name="EnrollmentIndex">Per-study sequential enrollment index.</param>
/// <param name="Status">Lifecycle status code.</param>
/// <param name="Demographics">Decrypted demographics dictionary when readable.</param>
/// <param name="StratFactors">Stratification factors.</param>
/// <param name="Version">Concurrency version.</param>
/// <param name="KernelEnrollmentId">Linked kernel enrollment identifier.</param>
[JsonConverter(typeof(SubjectResponseJsonConverter))]
public sealed record SubjectResponse(
    Guid Id,
    string SubjectKey,
    string StudyKey,
    string? SiteKey,
    int EnrollmentIndex,
    string Status,
    IReadOnlyDictionary<string, object?>? Demographics,
    IReadOnlyDictionary<string, object?> StratFactors,
    long Version,
    Guid? KernelEnrollmentId = null);

/// <summary>Detailed subject view including consent history and optional unblinded treatment arm.</summary>
/// <param name="Id">Subject record UUID.</param>
/// <param name="SubjectKey">Subject code.</param>
/// <param name="StudyKey">Study code.</param>
/// <param name="SiteKey">Optional assigned site code.</param>
/// <param name="EnrollmentIndex">Per-study sequential enrollment index.</param>
/// <param name="Status">Lifecycle status code.</param>
/// <param name="Demographics">Decrypted demographics dictionary when readable.</param>
/// <param name="StratFactors">Stratification factors.</param>
/// <param name="Version">Concurrency version.</param>
/// <param name="Arm">Treatment arm when caller holds unblinding authority.</param>
/// <param name="KernelEnrollmentId">Linked kernel enrollment identifier.</param>
/// <param name="Consents">Associated consent records.</param>
[JsonConverter(typeof(SubjectDetailResponseJsonConverter))]
public sealed record SubjectDetailResponse(
    Guid Id,
    string SubjectKey,
    string StudyKey,
    string? SiteKey,
    int EnrollmentIndex,
    string Status,
    IReadOnlyDictionary<string, object?>? Demographics,
    IReadOnlyDictionary<string, object?> StratFactors,
    long Version,
    string? Arm = null,
    Guid? KernelEnrollmentId = null,
    IReadOnlyList<SubjectConsentResponse>? Consents = null);

/// <summary>Paginated subject list response.</summary>
/// <param name="Items">Page items.</param>
/// <param name="Total">Total matching count.</param>
/// <param name="Limit">Requested page limit.</param>
/// <param name="Offset">Requested page offset.</param>
public sealed record SubjectListResponse(
    IReadOnlyList<SubjectResponse> Items,
    int Total,
    int Limit,
    int Offset);

/// <summary>Aggregate counts of subjects grouped by status.</summary>
/// <param name="Counts">Map of status code to count.</param>
/// <param name="Total">Total subjects across statuses.</param>
public sealed record SubjectCountsResponse(
    IReadOnlyDictionary<string, int> Counts,
    int Total);

/// <summary>MassTransit integration event raised when eConsent completes for a participant.</summary>
/// <param name="SubjectKey">Target subject code or identifier.</param>
/// <param name="StudyKey">Study code.</param>
/// <param name="SiteKey">Optional clinical site code.</param>
/// <param name="VersionTag">Consented protocol version tag.</param>
/// <param name="VersionIndex">Consented protocol version index.</param>
/// <param name="SignedAt">Timestamp when participant signed consent.</param>
[JsonConverter(typeof(EConsentCompletedEventJsonConverter))]
public sealed record EConsentCompletedEvent(
    string SubjectKey,
    string StudyKey,
    string? SiteKey,
    string VersionTag,
    int VersionIndex,
    DateTimeOffset? SignedAt = null);

/// <summary>Audited plaintext demographics response returned by <c>POST /api/v1/beacon/subjects/{subjectId}/demographics/reveal</c>.</summary>
/// <param name="SubjectId">Subject record UUID.</param>
/// <param name="SubjectKey">Subject code.</param>
/// <param name="StudyKey">Study code.</param>
/// <param name="SiteKey">Optional assigned site code.</param>
/// <param name="Demographics">Decrypted participant demographics dictionary.</param>
/// <param name="DisclosedFields">Sorted list of disclosed demographic field names.</param>
/// <param name="RevealedAt">UTC timestamp when the disclosure was audited.</param>
public sealed record SubjectDemographicsRevealResponse(
    Guid SubjectId,
    string SubjectKey,
    string StudyKey,
    string? SiteKey,
    IReadOnlyDictionary<string, object?> Demographics,
    IReadOnlyList<string> DisclosedFields,
    DateTimeOffset RevealedAt);

/// <summary>Application service contract for Beacon participant lifecycle, consent, demographics, and re-consent.</summary>
public interface IBeaconSubjectService
{
    /// <summary>Screens/registers a new clinical subject and records initial consent.</summary>
    Task<Result<SubjectResponse>> CreateAsync(GxPCallerContext caller, SubjectCreateRequest request, string? changeReason, CancellationToken ct);

    /// <summary>Records or merges consent for an existing subject and handles Rule 3 cascade.</summary>
    Task<Result<SubjectConsentResponse>> RecordConsentAsync(
        GxPCallerContext caller,
        string subjectIdOrCode,
        SubjectConsentRequest request,
        string changeReason,
        CancellationToken ct,
        string? verifiedSignerDisplayName = null,
        string? signatureTokenId = null);

    /// <summary>Assigns a clinical site to a siteless subject and synchronizes screening enrollment with Core.</summary>
    Task<Result<SubjectResponse>> AssignSiteAsync(GxPCallerContext caller, string subjectIdOrCode, SubjectSiteAssignmentRequest request, string changeReason, CancellationToken ct);

    /// <summary>Transitions a subject lifecycle state and synchronizes enrollment status with Core.</summary>
    Task<Result<SubjectResponse>> AdvanceStateAsync(GxPCallerContext caller, string subjectIdOrCode, SubjectStateUpdateRequest request, string changeReason, CancellationToken ct);

    /// <summary>Updates encrypted demographics and stratification factors (locked post-randomization).</summary>
    Task<Result<SubjectResponse>> UpdateDemographicsAsync(GxPCallerContext caller, string subjectIdOrCode, SubjectDemographicsUpdateRequest request, string changeReason, CancellationToken ct);

    /// <summary>Clears demographics fields (forbidden post-randomization).</summary>
    Task<Result<SubjectResponse>> DeleteDemographicsAsync(GxPCallerContext caller, string subjectIdOrCode, string changeReason, CancellationToken ct);

    /// <summary>Records an immutable 21 CFR Part 11 disclosure audit entry and returns decrypted participant demographics.</summary>
    Task<Result<SubjectDemographicsRevealResponse>> RevealDemographicsAsync(GxPCallerContext caller, string subjectIdOrCode, string changeReason, CancellationToken ct);

    /// <summary>Returns detailed subject state and consent history.</summary>
    Task<Result<SubjectDetailResponse>> GetDetailAsync(GxPCallerContext caller, string subjectIdOrCode, CancellationToken ct);

    /// <summary>Lists paginated subjects scoped to the caller's tenant and allowed sites.</summary>
    Task<Result<SubjectListResponse>> ListAsync(GxPCallerContext caller, string? studyKey, string? siteKey, string? status, int? limit, int? offset, string? query, CancellationToken ct);

    /// <summary>Returns per-status counts scoped to the caller's tenant and allowed sites.</summary>
    Task<Result<SubjectCountsResponse>> GetCountsAsync(GxPCallerContext caller, string? studyKey, string? siteKey, CancellationToken ct);

    /// <summary>Resolves subject study/site/code scope without mutating state or decrypting demographics.</summary>
    Task<(string StudyKey, string? SiteKey, string SubjectCode)?> GetSubjectLockScopeAsync(GxPCallerContext caller, string subjectIdOrCode, CancellationToken ct);

    /// <summary>Completes signed protocol amendment re-consent and clears re-consent holds.</summary>
    Task<Result<SubjectConsentResponse>> ReconsentAmendmentAsync(GxPCallerContext caller, SubjectReconsentRequest request, string changeReason, CancellationToken ct);
}
