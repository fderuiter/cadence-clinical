using System;
using System.Collections.Generic;

using Cadence.Kernel.Time;
using Cadence.Security.Authentication;
using Cadence.Security.Rbac;

using Microsoft.AspNetCore.Http;

namespace Cadence.Apps.Interop.Application.Services;

/// <summary>
/// Enforces SMART on FHIR patient launch scope intersection, 1-second authority freshness checks, and
/// zero-existence-signal denial on Interop eSource endpoints (CORE-FEAT-731, PLAT-FEAT-701).
/// @req:PRD-ESR-001
/// @req:PRD-ESR-002
/// </summary>
public static class SmartLaunchScopeEvaluator
{
    /// <summary>Maximum allowed age of a Gateway-verified authority freshness timestamp.</summary>
    public static readonly TimeSpan MaxAuthorityAge = TimeSpan.FromSeconds(1);

    /// <summary>FHIR resource type governing eSource clinical observation reads and ingestion.</summary>
    public const string ObservationResource = "Observation";

    /// <summary>
    /// Validates SMART launch scope intersection and 1-second authority freshness for <paramref name="httpContext"/>.
    /// Returns <c>null</c> when permitted, or a fail-closed <see cref="IResult"/> revealing zero existence signal.
    /// </summary>
    public static IResult? Enforce(
        HttpContext httpContext,
        IClock clock,
        string resourceType,
        string action,
        string? targetSubjectId = null,
        string? targetSubjectPseudonym = null)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(clock);

        var principal = ClinicalScopeGuard.ResolvePrincipal(httpContext);
        var smart = principal?.SmartLaunch;
        if (smart is null)
        {
            return null;
        }

        if (smart.AuthorityCheckedAt.HasValue && !smart.IsAuthorityFresh(clock.UtcNow, MaxAuthorityAge))
        {
            return StaleAuthorityUnavailable();
        }

        if (!smart.HasDelegatedSmartContext)
        {
            return null;
        }

        if (!smart.HasSmartScope(resourceType, action))
        {
            return NotFoundZeroDisclosure();
        }

        // Missing patient launch context on a patient/* SMART scope fails closed.
        if (smart.RequiresPatientBinding && !smart.IsPatientBound)
        {
            return NotFoundZeroDisclosure();
        }

        if (smart.IsPatientBound
            && (!string.IsNullOrWhiteSpace(targetSubjectId) || !string.IsNullOrWhiteSpace(targetSubjectPseudonym))
            && !smart.MatchesPatient(targetSubjectId, targetSubjectPseudonym))
        {
            return NotFoundZeroDisclosure();
        }

        return null;
    }

    /// <summary>
    /// Returns the bound SMART launch patient identifier when the caller is acting under a patient-bound
    /// SMART launch context, or <c>null</c> otherwise.
    /// </summary>
    public static string? GetBoundPatientId(HttpContext httpContext)
    {
        var smart = ClinicalScopeGuard.ResolvePrincipal(httpContext)?.SmartLaunch;
        return smart is { HasDelegatedSmartContext: true, IsPatientBound: true }
            ? smart.PatientId!.Trim()
            : null;
    }

    /// <summary>True when the caller is acting under a delegated SMART launch context.</summary>
    public static bool IsDelegatedSmartCaller(HttpContext httpContext) =>
        ClinicalScopeGuard.ResolvePrincipal(httpContext)?.SmartLaunch is { HasDelegatedSmartContext: true };

    /// <summary>
    /// Uniform 404 response revealing zero restricted records, fields, counts, or identifiers so an out-of-scope
    /// caller receives no existence signal whether the target subject or candidate exists or not.
    /// </summary>
    public static IResult NotFoundZeroDisclosure() =>
        Results.Problem(
            title: "Resource not found",
            detail: "The requested clinical resource was not found or is outside the caller's authorized scope.",
            statusCode: StatusCodes.Status404NotFound);

    /// <summary>
    /// Evaluates candidate existence, study/site scope, and SMART launch write scope with zero-disclosure 404 for delegated callers.
    /// </summary>
    public static IResult? EnforceCandidateWriteAccess(
        HttpContext httpContext,
        IClock clock,
        Domain.EhrReconciliationCandidateRecord? item,
        string candidateId)
    {
        if (item == null)
        {
            return IsDelegatedSmartCaller(httpContext)
                ? NotFoundZeroDisclosure()
                : Results.Problem($"Candidate record '{candidateId}' not found.", statusCode: StatusCodes.Status404NotFound);
        }

        if (ClinicalScopeGuard.RequireStudyAndOptionalSite(httpContext, item.StudyId, item.SiteId) is not null)
        {
            return IsDelegatedSmartCaller(httpContext)
                ? NotFoundZeroDisclosure()
                : ClinicalScopeGuard.OutsideStudy();
        }

        return Enforce(httpContext, clock, ObservationResource, "write", item.SubjectId, item.SubjectPseudonym);
    }

    /// <summary>
    /// Evaluates batch candidate existence, study/site scope, and SMART launch write scope with zero-disclosure 404 for delegated callers.
    /// </summary>
    public static IResult? EnforceBatchWriteAccess(
        HttpContext httpContext,
        IClock clock,
        IReadOnlyList<Domain.EhrReconciliationCandidateRecord> items,
        IReadOnlyList<string> distinctIds)
    {
        if (items.Count != distinctIds.Count)
        {
            if (IsDelegatedSmartCaller(httpContext))
            {
                return NotFoundZeroDisclosure();
            }

            var found = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in items)
            {
                found.Add(item.Id);
            }

            var missing = new List<string>();
            foreach (var id in distinctIds)
            {
                if (!found.Contains(id))
                {
                    missing.Add(id);
                }
            }

            return Results.Problem(
                $"Batch operation aborted. Candidate record(s) not found: {string.Join(", ", missing)}",
                statusCode: StatusCodes.Status404NotFound);
        }

        foreach (var item in items)
        {
            if (ClinicalScopeGuard.RequireStudyAndOptionalSite(httpContext, item.StudyId, item.SiteId) is not null)
            {
                return IsDelegatedSmartCaller(httpContext)
                    ? NotFoundZeroDisclosure()
                    : ClinicalScopeGuard.OutsideStudy();
            }

            if (Enforce(httpContext, clock, ObservationResource, "write", item.SubjectId, item.SubjectPseudonym) is { } smartDenied)
            {
                return smartDenied;
            }
        }

        return null;
    }

    /// <summary>
    /// Fail-closed 503 response when authority freshness exceeds the 1-second bound, revealing zero protected metadata.
    /// </summary>
    public static IResult StaleAuthorityUnavailable() =>
        Results.Problem(
            title: "Authority freshness bound exceeded",
            detail: "Current grant state could not be confirmed within the 1-second freshness bound.",
            statusCode: StatusCodes.Status503ServiceUnavailable,
            extensions: new Dictionary<string, object?>
            {
                ["code"] = "K.Authority.FreshnessExceeded",
            });
}
