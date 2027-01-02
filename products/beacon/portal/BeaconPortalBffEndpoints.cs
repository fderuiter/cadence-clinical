using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Beacon.Edge.Contracts;
using Cadence.Kernel;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Cadence.Beacon.Portal;

/// <summary>
/// Stateless BFF endpoint registrations under <c>/api/v1/participant</c> forwarding validated participant requests
/// to <c>Cadence.Platform.Host</c> over the mediated internal edge channel.
/// </summary>
public static class BeaconPortalBffEndpoints
{
    /// <summary>Maps all participant BFF routes on <c>Cadence.Beacon.Portal</c>.</summary>
    public static IEndpointRouteBuilder MapBeaconPortalBffEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        RouteGroupBuilder participant = endpoints.MapGroup("/api/v1/participant")
            .WithTags("Beacon Participant");

        participant.MapGet("/context", GetParticipantContextAsync)
            .Produces<EdgeParticipantContextResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        RouteGroupBuilder studyScoped = participant.MapGroup("/studies/{studyKey:guid}")
            .AddEndpointFilter(new ParticipantStudyScopeEndpointFilter());

        studyScoped.MapGet("/eligibility", GetEligibilityAsync)
            .Produces<EdgeParticipantEligibilityStatus>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        studyScoped.MapGet("/consent/template", GetConsentTemplateAsync)
            .Produces<EdgeParticipantConsentTemplate>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        studyScoped.MapPost("/consent/comprehension-attempts", SubmitComprehensionAttemptAsync)
            .Produces<EdgeComprehensionAttemptOutcome>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        studyScoped.MapPost("/consent/comprehension", SubmitComprehensionAttemptAsync)
            .Produces<EdgeComprehensionAttemptOutcome>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        studyScoped.MapPost("/consent/liveness", VerifyLivenessAsync)
            .Produces<EdgeParticipantLivenessOutcome>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        studyScoped.MapPost("/consent/liveness/coordinator-fallback/claim", ClaimCoordinatorLivenessFallbackAsync)
            .Produces<EdgeParticipantLivenessOutcome>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        studyScoped.MapPost("/consent", SubmitConsentAsync)
            .Produces<EdgeConsentConfirmation>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        studyScoped.MapPost("/consent/withdraw", WithdrawConsentAsync)
            .Produces<EdgeParticipantEligibilityStatus>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        studyScoped.MapPost("/offline-submissions", ReplayOfflineSubmissionAsync)
            .Produces<EdgeOfflineSubmissionResult>(StatusCodes.Status200OK)
            .Produces<EdgeOfflineSubmissionResult>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        studyScoped.MapGet("/offline-submissions", ListOfflineSubmissionsAsync)
            .Produces<IReadOnlyList<EdgeOfflineSubmissionResult>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        studyScoped.MapPost("/epro/submissions", SubmitEproAsync)
            .Produces<EdgeEproIngestionResult>(StatusCodes.Status200OK)
            .Produces<EdgeEproIngestionResult>(StatusCodes.Status201Created)
            .Produces<EdgeEproIngestionResult>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        studyScoped.MapGet("/epro/submissions", ListEproAsync)
            .Produces<IReadOnlyList<EdgeEproSubmissionSummary>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        return endpoints;
    }

    private static async Task<IResult> GetParticipantContextAsync(
        [FromServices] BeaconInternalParticipantClient client,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!TryGetCaller(httpContext, out ParticipantCallerIdentity caller)
            || !Guid.TryParse(caller.ParticipantSubject, out Guid participantGuid)
            || participantGuid == Guid.Empty
            || caller.TenantId.IsEmpty)
        {
            return ForbiddenScope();
        }

        var canonicalStudies = new HashSet<Guid>();
        var canonicalSites = new HashSet<Guid>();
        bool hasWildcardStudy = false;

        foreach (string study in caller.AssignedStudies)
        {
            if (string.Equals(study, "*", StringComparison.Ordinal))
            {
                hasWildcardStudy = true;
            }
            else if (Guid.TryParse(study, out Guid studyGuid) && studyGuid != Guid.Empty)
            {
                canonicalStudies.Add(studyGuid);
            }
        }

        if (caller.AssignedSites is not null)
        {
            foreach (string site in caller.AssignedSites)
            {
                if (Guid.TryParse(site, out Guid siteGuid) && siteGuid != Guid.Empty)
                {
                    canonicalSites.Add(siteGuid);
                }
            }
        }

        IReadOnlyList<EdgeParticipantStudyAssignment>? studyAssignments = null;

        if (hasWildcardStudy
            || canonicalStudies.Count == 0
            || canonicalSites.Count == 0
            || canonicalStudies.Count > 1
            || canonicalSites.Count > 1)
        {
            EdgeParticipantContextResponse? backendContext = await client
                .FetchInternalAsync<EdgeParticipantContextResponse>(caller, "context", cancellationToken)
                .ConfigureAwait(false);
            if (backendContext is not null)
            {
                if (hasWildcardStudy || canonicalStudies.Count == 0)
                {
                    foreach (Guid studyGuid in backendContext.AssignedStudies)
                    {
                        if (studyGuid != Guid.Empty)
                        {
                            canonicalStudies.Add(studyGuid);
                        }
                    }
                }

                if (canonicalSites.Count == 0)
                {
                    foreach (Guid siteGuid in backendContext.AssignedSites)
                    {
                        if (siteGuid != Guid.Empty)
                        {
                            canonicalSites.Add(siteGuid);
                        }
                    }
                }

                if (backendContext.StudyAssignments is not null)
                {
                    studyAssignments = backendContext.StudyAssignments;
                }
            }
        }
        else if (canonicalStudies.Count == 1 && canonicalSites.Count == 1)
        {
            studyAssignments =
            [
                new EdgeParticipantStudyAssignment(
                    new StudyId(canonicalStudies.First()),
                    new SiteId(canonicalSites.First())),
            ];
        }

        return TypedResults.Ok(new EdgeParticipantContextResponse(
            TenantId: new TenantId(caller.TenantId.Value),
            ParticipantId: new ParticipantId(participantGuid),
            AssignedStudies: canonicalStudies.OrderBy(static g => g).ToArray(),
            AssignedSites: canonicalSites.OrderBy(static g => g).ToArray(),
            StudyAssignments: studyAssignments));
    }

    private static Task<IResult> GetEligibilityAsync(
        Guid studyKey,
        [FromServices] BeaconInternalParticipantClient client,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!TryGetCaller(httpContext, out ParticipantCallerIdentity caller))
        {
            return Task.FromResult(ForbiddenScope());
        }

        return client.ForwardGetAsync<EdgeParticipantEligibilityStatus>(
            caller,
            $"studies/{studyKey:D}/eligibility",
            cancellationToken);
    }

    private static Task<IResult> GetConsentTemplateAsync(
        Guid studyKey,
        string? locale,
        [FromServices] BeaconInternalParticipantClient client,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!TryGetCaller(httpContext, out ParticipantCallerIdentity caller))
        {
            return Task.FromResult(ForbiddenScope());
        }

        string subPath = string.IsNullOrWhiteSpace(locale)
            ? $"studies/{studyKey:D}/consent/template"
            : $"studies/{studyKey:D}/consent/template?locale={Uri.EscapeDataString(locale.Trim())}";

        return client.ForwardGetAsync<EdgeParticipantConsentTemplate>(
            caller,
            subPath,
            cancellationToken);
    }

    private static Task<IResult> VerifyLivenessAsync(
        Guid studyKey,
        [FromBody] EdgeParticipantLivenessRequest request,
        [FromServices] BeaconInternalParticipantClient client,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!TryGetCaller(httpContext, out ParticipantCallerIdentity caller))
        {
            return Task.FromResult(ForbiddenScope());
        }

        return client.ForwardPostAsync<EdgeParticipantLivenessRequest, EdgeParticipantLivenessOutcome>(
            caller,
            $"studies/{studyKey:D}/consent/liveness",
            request,
            verifiedDisplayNameOverride: null,
            verifiedSigTokenId: null,
            cancellationToken);
    }

    private static Task<IResult> ClaimCoordinatorLivenessFallbackAsync(
        Guid studyKey,
        [FromServices] BeaconInternalParticipantClient client,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!TryGetCaller(httpContext, out ParticipantCallerIdentity caller))
        {
            return Task.FromResult(ForbiddenScope());
        }

        return client.ForwardPostAsync<object, EdgeParticipantLivenessOutcome>(
            caller,
            $"studies/{studyKey:D}/consent/liveness/coordinator-fallback/claim",
            new { },
            verifiedDisplayNameOverride: null,
            verifiedSigTokenId: null,
            cancellationToken);
    }

    private static Task<IResult> SubmitComprehensionAttemptAsync(
        Guid studyKey,
        [FromBody] EdgeComprehensionAttemptRequest request,
        [FromServices] BeaconInternalParticipantClient client,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!TryGetCaller(httpContext, out ParticipantCallerIdentity caller))
        {
            return Task.FromResult(ForbiddenScope());
        }

        return client.ForwardPostAsync<EdgeComprehensionAttemptRequest, EdgeComprehensionAttemptOutcome>(
            caller,
            $"studies/{studyKey:D}/consent/comprehension-attempts",
            request,
            verifiedDisplayNameOverride: null,
            verifiedSigTokenId: null,
            cancellationToken);
    }

    private static async Task<IResult> SubmitConsentAsync(
        Guid studyKey,
        [FromBody] EdgeConsentSubmissionRequest request,
        [FromServices] ParticipantSigTokenVerifier sigTokenVerifier,
        [FromServices] BeaconInternalParticipantClient client,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!TryGetCaller(httpContext, out ParticipantCallerIdentity caller))
        {
            return ForbiddenScope();
        }

        string action = httpContext.Request.Path.Value ?? string.Empty;
        string? rawSigToken = httpContext.Request.Headers[ParticipantSigTokenVerifier.HeaderName].ToString();
        VerifiedParticipantSigToken? verified;
        try
        {
            verified = await sigTokenVerifier
                .VerifyAndConsumeAsync(rawSigToken, caller.TenantId, caller.ParticipantSubject, action, "beacon.consent.capture", cancellationToken)
                .ConfigureAwait(false);
        }
        catch (SigTokenStoreUnavailableException)
        {
            return SigTokenStoreUnavailableProblem();
        }

        if (verified is null)
        {
            return ReauthenticationRequiredProblem();
        }

        return await client.ForwardPostAsync<EdgeConsentSubmissionRequest, EdgeConsentConfirmation>(
            caller,
            $"studies/{studyKey:D}/consent",
            request,
            verified.VerifiedDisplayName,
            verified.TokenId,
            cancellationToken).ConfigureAwait(false);
    }

    private static async Task<IResult> WithdrawConsentAsync(
        Guid studyKey,
        [FromBody] EdgeReasonRequest request,
        [FromServices] ParticipantSigTokenVerifier sigTokenVerifier,
        [FromServices] BeaconInternalParticipantClient client,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!TryGetCaller(httpContext, out ParticipantCallerIdentity caller))
        {
            return ForbiddenScope();
        }

        string action = httpContext.Request.Path.Value ?? string.Empty;
        string? rawSigToken = httpContext.Request.Headers[ParticipantSigTokenVerifier.HeaderName].ToString();
        VerifiedParticipantSigToken? verified;
        try
        {
            verified = await sigTokenVerifier
                .VerifyAndConsumeAsync(rawSigToken, caller.TenantId, caller.ParticipantSubject, action, "beacon.consent.withdraw", cancellationToken)
                .ConfigureAwait(false);
        }
        catch (SigTokenStoreUnavailableException)
        {
            return SigTokenStoreUnavailableProblem();
        }

        if (verified is null)
        {
            return ReauthenticationRequiredProblem();
        }

        return await client.ForwardPostAsync<EdgeReasonRequest, EdgeParticipantEligibilityStatus>(
            caller,
            $"studies/{studyKey:D}/consent/withdraw",
            request,
            verified.VerifiedDisplayName,
            verified.TokenId,
            cancellationToken).ConfigureAwait(false);
    }

    private static Task<IResult> ReplayOfflineSubmissionAsync(
        Guid studyKey,
        [FromBody] EdgeOfflineSubmissionEnvelope envelope,
        [FromServices] BeaconInternalParticipantClient client,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!TryGetCaller(httpContext, out ParticipantCallerIdentity caller))
        {
            return Task.FromResult(ForbiddenScope());
        }

        return client.ForwardPostAsync<EdgeOfflineSubmissionEnvelope, EdgeOfflineSubmissionResult>(
            caller,
            $"studies/{studyKey:D}/offline-submissions",
            envelope,
            verifiedDisplayNameOverride: null,
            verifiedSigTokenId: null,
            cancellationToken);
    }

    private static Task<IResult> ListOfflineSubmissionsAsync(
        Guid studyKey,
        int? limit,
        string? cursor,
        [FromServices] BeaconInternalParticipantClient client,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!TryGetCaller(httpContext, out ParticipantCallerIdentity caller))
        {
            return Task.FromResult(ForbiddenScope());
        }

        string subPath = AppendPaginationQuery($"studies/{studyKey:D}/offline-submissions", limit, cursor);
        return client.ForwardGetAsync<IReadOnlyList<EdgeOfflineSubmissionResult>>(
            caller,
            subPath,
            cancellationToken,
            httpContext.Response);
    }

    private static async Task<IResult> SubmitEproAsync(
        Guid studyKey,
        [FromBody] EdgeEproSubmissionRequest request,
        [FromServices] ParticipantSigTokenVerifier sigTokenVerifier,
        [FromServices] BeaconInternalParticipantClient client,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!TryGetCaller(httpContext, out ParticipantCallerIdentity caller))
        {
            return ForbiddenScope();
        }

        string action = httpContext.Request.Path.Value ?? string.Empty;
        string? rawSigToken = httpContext.Request.Headers[ParticipantSigTokenVerifier.HeaderName].ToString();
        VerifiedParticipantSigToken? verified;
        try
        {
            verified = await sigTokenVerifier
                .VerifyAndConsumeAsync(rawSigToken, caller.TenantId, caller.ParticipantSubject, action, "beacon.epro.submit", cancellationToken)
                .ConfigureAwait(false);
        }
        catch (SigTokenStoreUnavailableException)
        {
            return SigTokenStoreUnavailableProblem();
        }

        if (verified is null)
        {
            return ReauthenticationRequiredProblem();
        }

        return await client.ForwardPostAsync<EdgeEproSubmissionRequest, EdgeEproIngestionResult>(
            caller,
            $"studies/{studyKey:D}/epro/submissions",
            request,
            verified.VerifiedDisplayName,
            verified.TokenId,
            cancellationToken).ConfigureAwait(false);
    }

    private static Task<IResult> ListEproAsync(
        Guid studyKey,
        int? limit,
        string? cursor,
        [FromServices] BeaconInternalParticipantClient client,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (!TryGetCaller(httpContext, out ParticipantCallerIdentity caller))
        {
            return Task.FromResult(ForbiddenScope());
        }

        string subPath = AppendPaginationQuery($"studies/{studyKey:D}/epro/submissions", limit, cursor);
        return client.ForwardGetAsync<IReadOnlyList<EdgeEproSubmissionSummary>>(
            caller,
            subPath,
            cancellationToken,
            httpContext.Response);
    }

    private static string AppendPaginationQuery(string basePath, int? limit, string? cursor)
    {
        List<string> parts = [];
        if (limit.HasValue)
        {
            parts.Add($"limit={limit.Value}");
        }

        if (!string.IsNullOrWhiteSpace(cursor))
        {
            parts.Add($"cursor={Uri.EscapeDataString(cursor.Trim())}");
        }

        return parts.Count == 0 ? basePath : $"{basePath}?{string.Join('&', parts)}";
    }

    private static bool TryGetCaller(HttpContext httpContext, out ParticipantCallerIdentity caller)
    {
        if (httpContext.Items.TryGetValue(ParticipantPortalHttpContextKeys.CallerItemKey, out object? raw)
            && raw is ParticipantCallerIdentity resolved
            && !resolved.TenantId.IsEmpty
            && !string.IsNullOrWhiteSpace(resolved.ParticipantSubject))
        {
            caller = resolved;
            return true;
        }

        caller = default!;
        return false;
    }

    private static IResult ForbiddenScope() =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status403Forbidden,
            title: "Forbidden",
            detail: "Participant portal routes require an authenticated participant-scoped identity.");

    private static IResult ReauthenticationRequiredProblem() =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status401Unauthorized,
            title: ParticipantSigTokenVerifier.ReauthenticationRequired,
            detail: "A valid single-use step-up electronic signature token is required.",
            extensions: new Dictionary<string, object?> { ["error"] = ParticipantSigTokenVerifier.ReauthenticationRequired });

    private static IResult SigTokenStoreUnavailableProblem() =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status503ServiceUnavailable,
            title: "SIG_TOKEN_STORE_UNAVAILABLE",
            detail: "Signature verification service is temporarily unavailable. Try again.",
            extensions: new Dictionary<string, object?> { ["error"] = "SIG_TOKEN_STORE_UNAVAILABLE" });
}
