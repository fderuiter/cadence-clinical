using System.Collections.Generic;

using Cadence.Core.Domain;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace Cadence.Products.Beacon.Subjects;

/// <summary>
/// Canonical <see cref="DomainError"/> factory for Beacon subject lifecycle, consent, and lock rules.
/// @req:PRD-SUB-001
/// </summary>
public static class SubjectErrors
{
    public static DomainError NotFound(string subjectIdOrCode) =>
        DomainError.NotFound("SUBJECT_NOT_FOUND", "Subject not found");

    public static DomainError DemographicsNotFound(string subjectIdOrCode) =>
        DomainError.NotFound("SUBJECT_DEMOGRAPHICS_NOT_FOUND", "Subject demographics not found");

    public static DomainError DemographicsDecryptionFailed() =>
        new("DEMOGRAPHICS_DECRYPTION_FAILED", "Subject demographics could not be decrypted.", ErrorType.Failure);

    public static DomainError InvalidStateTransition(string from, string to) =>
        DomainError.Validation("INVALID_STATE_TRANSITION", $"Transition from {from} to {to} is forbidden.");

    public static DomainError LockedFactorMutation() =>
        DomainError.Validation("LOCKED_FACTOR_MUTATION", "Stratification factors and demographics are locked post-randomization.")
            with
        { Type = ErrorType.Conflict };

    public static DomainError SoftDeleteBlocked() =>
        DomainError.Forbidden("SOFT_DELETE_BLOCKED", "Demographics cannot be deleted post-randomization.");

    public static DomainError BlockedEnrollment(BeaconSiteCode? siteCode, string? detail = null) =>
        DomainError.Validation(
            "BLOCKED_ENROLLMENT",
            string.IsNullOrWhiteSpace(detail)
                ? $"Subject enrollment blocked: Site {siteCode} is not compliant or activated."
                : detail);

    public static DomainError ReconsentRequired(string versionTag, string subjectCode, string visitId) =>
        DomainError.Conflict("RECONSENT_REQUIRED",
            $"Protocol Amendment {versionTag} is active. Subject {subjectCode} must execute re-consent before data entry on visit {visitId}.")
            with
        { Type = ErrorType.Forbidden };

    public static DomainError UnauthorizedParticipantRole(string roles) =>
        DomainError.Forbidden("UNAUTHORIZED_SUBJECT_ROLE",
            $"Role '{roles}' is not authorized to change a participant's record. Permitted roles: investigator, clinical research coordinator.");

    public static DomainError UnauthorizedUnblindRole(string roles) =>
        DomainError.Forbidden("UNAUTHORIZED_UNBLIND_ROLE",
            $"Role '{roles}' is not authorized to unblind a participant. Permitted roles: principal investigator, authorized ER physician.");

    public static DomainError UnblindingReasonTooShort(int minimumLength) =>
        DomainError.Validation("UNBLINDING_REASON_TOO_SHORT",
            $"An emergency unblinding needs a reason for change of at least {minimumLength} characters explaining the clinical necessity.");

    public static DomainError WithdrawalReasonTooShort(int minimumLength) =>
        DomainError.Validation("WITHDRAWAL_REASON_TOO_SHORT",
            $"Withdrawing a participant needs a reason for change of at least {minimumLength} characters explaining the clinical justification.");

    public static DomainError SignedConsentDateRequired() =>
        DomainError.Validation("ICF_SIGNED_DATE_REQUIRED",
            "icf_signed_date is required when icf_signed is true and no signed date is on file for this consent version.");

    public static DomainError SiteAlreadyAssigned(string currentSiteCode) =>
        DomainError.Conflict("SITE_ALREADY_ASSIGNED",
            $"Subject is already assigned to site '{currentSiteCode}'.");
}

/// <summary>HTTP status mapping for Beacon <see cref="DomainError"/> codes.</summary>
public static class DomainErrorHttpMapping
{
    private static readonly IReadOnlyDictionary<ErrorType, int> DefaultStatusByType = new Dictionary<ErrorType, int>
    {
        [ErrorType.Validation] = StatusCodes.Status400BadRequest,
        [ErrorType.NotFound] = StatusCodes.Status404NotFound,
        [ErrorType.Conflict] = StatusCodes.Status409Conflict,
        [ErrorType.Forbidden] = StatusCodes.Status403Forbidden,
        [ErrorType.Unauthorized] = StatusCodes.Status401Unauthorized,
        [ErrorType.Failure] = StatusCodes.Status500InternalServerError,
    };

    private static readonly IReadOnlyDictionary<string, int> StatusByCode = new Dictionary<string, int>
    {
        ["SUBJECT_NOT_FOUND"] = StatusCodes.Status404NotFound,
        ["DEMOGRAPHICS_DECRYPTION_FAILED"] = StatusCodes.Status422UnprocessableEntity,
        ["LOCKED_FACTOR_MUTATION"] = StatusCodes.Status422UnprocessableEntity,
        ["INVALID_STATE_TRANSITION"] = StatusCodes.Status422UnprocessableEntity,
        ["RECONSENT_REQUIRED"] = StatusCodes.Status423Locked,
        ["K.Observation.Locked"] = StatusCodes.Status423Locked,
        ["K.Assertion.Locked"] = StatusCodes.Status423Locked,
        ["KERNEL_SCOPE_LOCKED"] = StatusCodes.Status423Locked,
        ["CONCURRENCY_CONFLICT"] = StatusCodes.Status409Conflict,
    };

    public static int GetStatusCode(DomainError error) =>
        StatusByCode.TryGetValue(error.Code, out int overrideStatus)
            ? overrideStatus
            : DefaultStatusByType.GetValueOrDefault(error.Type, StatusCodes.Status500InternalServerError);

    public static void ApplyKnownCodeStatus(ProblemDetails problemDetails)
    {
        if (problemDetails.Extensions.TryGetValue("code", out object? codeValue)
            && codeValue is string code
            && StatusByCode.TryGetValue(code, out int canonicalStatus))
        {
            problemDetails.Status = canonicalStatus;
        }
    }

    public static ProblemHttpResult ToProblemResult(this DomainError error) =>
        TypedResults.Problem(
            detail: error.Description,
            statusCode: GetStatusCode(error),
            extensions: new Dictionary<string, object?> { ["code"] = error.Code });
}
