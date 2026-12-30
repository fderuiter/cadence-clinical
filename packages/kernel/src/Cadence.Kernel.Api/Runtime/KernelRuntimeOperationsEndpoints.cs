using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Runtime;
using Cadence.Kernel.Time;
using Cadence.Security.Rbac;
using Cadence.Telemetry;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Cadence.Kernel.Api.Runtime;

/// <summary>
/// Authorized runtime governance and operational evidence endpoints on <c>Cadence.Kernel.Host</c>
/// (<c>CORE-FEAT-750</c>, <c>CORE-FEAT-751</c>, <c>CORE-FEAT-752</c>, <c>CORE-FEAT-756</c>, <c>CORE-FEAT-758</c>).
/// Provides the operator requalification path so a latched kernel API host can recover without process restart,
/// and wires <see cref="IConfigurationActivationGuard"/>, <see cref="IReleasePromotionLedger"/>,
/// <see cref="IDestructiveDispositionGuard"/>, <see cref="IOperationalIncidentLog"/>, and <see cref="IAlertPayloadRedactor"/>.
/// </summary>
public static class KernelRuntimeOperationsEndpoints
{
    /// <summary>Maps <c>/api/v1/kernel/operations/*</c> runtime governance endpoints onto the Kernel API host.</summary>
    public static IEndpointRouteBuilder MapKernelRuntimeOperations(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        RouteGroupBuilder group = endpoints.MapGroup("/api/v1/kernel/operations")
            .RequireAuthorization(KernelApiEndpointRouteBuilderExtensions.SignedInCallerPolicy)
            .AddEndpointFilter<KernelTenantFilter>()
            .WithTags("Kernel Operations");

        group.MapGet("/readiness", GetReadinessAsync)
            .WithName("KernelGetCoreOperationalReadiness")
            .WithSummary("Returns authorized per-operation-family readiness and active deployment identity.");

        group.MapGet("/incidents", ListIncidentsAsync)
            .WithName("KernelListCoreOperationalIncidents")
            .WithSummary("Returns authorized tenant-scoped historical operational incidents with privacy-safe correlation IDs.");

        group.MapPost("/requalify", RequalifyAsync)
            .WithName("KernelRequalifyCoreOperationFamily")
            .WithSummary("Triggers fresh readiness requalification for a degraded operation family on the Kernel API host.")
            .ProducesKernelErrors(
                KernelErrors.ActorUnresolved,
                KernelErrors.AuthorizationDenied,
                KernelErrors.CommandInvalid);

        group.MapPost("/config/activate", ActivateConfigurationAsync)
            .WithName("KernelActivateConfigurationRevision")
            .WithSummary("Validates and atomically activates a controlled configuration revision.")
            .ProducesKernelErrors(
                KernelErrors.ActorUnresolved,
                KernelErrors.AuthorizationDenied,
                KernelErrors.CommandInvalid);

        group.MapPost("/releases/promote", PromoteReleaseAsync)
            .WithName("KernelPromoteRelease")
            .WithSummary("Promotes a digest-pinned release bound to retained qualification evidence.")
            .ProducesKernelErrors(
                KernelErrors.ActorUnresolved,
                KernelErrors.AuthorizationDenied,
                KernelErrors.ConcurrencyConflict,
                KernelErrors.CommandInvalid);

        group.MapPost("/disposition/evaluate", EvaluateDispositionAsync)
            .WithName("KernelEvaluateDestructiveDisposition")
            .WithSummary("Evaluates an independent, dual-authorized, Part 11 e-signed destructive disposition request.")
            .ProducesKernelErrors(
                KernelErrors.ActorUnresolved,
                KernelErrors.AuthorizationDenied,
                KernelErrors.CommandInvalid);

        group.MapNotificationAndOutboxOperations();

        return endpoints;
    }

    private static async Task<IResult> GetReadinessAsync(
        HttpContext httpContext,
        ICurrentActor currentActor,
        IAuthorityStore authorityStore,
        IClock clock,
        IOperationFamilyReadinessEvaluator evaluator,
        CancellationToken cancellationToken)
    {
        (IResult? denied, TenantId tenantId) = await AuthorizeOperatorAsync(
            httpContext, currentActor, authorityStore, clock, cancellationToken).ConfigureAwait(false);
        if (denied is not null)
        {
            return denied;
        }

        CapabilityReadinessSnapshot snapshot = await evaluator
            .EvaluateAsync(cancellationToken)
            .ConfigureAwait(false);
        string correlationId = System.Diagnostics.Activity.Current?.TraceId.ToString() ?? httpContext.TraceIdentifier;

        return Results.Ok(new KernelOperationalReadinessResponse(
            CorrelationId: correlationId,
            TenantScope: tenantId.Value.ToString("D"),
            HostName: snapshot.HostName,
            ActiveReleaseDigest: snapshot.ActiveReleaseDigest,
            ActiveConfigRevisionId: snapshot.ActiveConfigRevisionId,
            OverallReady: snapshot.IsOverallReady,
            EvaluatedAtUtc: snapshot.EvaluatedAtUtc,
            Families: snapshot.Families));
    }

    private static async Task<IResult> ListIncidentsAsync(
        HttpContext httpContext,
        ICurrentActor currentActor,
        IAuthorityStore authorityStore,
        IClock clock,
        IOperationalIncidentLog incidentLog,
        string? family,
        string? scopeKey,
        int? limit,
        CancellationToken cancellationToken)
    {
        (IResult? denied, TenantId tenantId) = await AuthorizeOperatorAsync(
            httpContext, currentActor, authorityStore, clock, cancellationToken).ConfigureAwait(false);
        if (denied is not null)
        {
            return denied;
        }

        Principal? principal = CallerScope.Principal(httpContext);
        if (!IsScopeKeyPermittedForCaller(principal, tenantId, scopeKey))
        {
            return Results.Problem(
                title: "Forbidden",
                detail: "The requested operational scope is outside the caller's permitted authority.",
                statusCode: StatusCodes.Status403Forbidden);
        }

        OperationFamily? parsedFamily = null;
        if (!string.IsNullOrWhiteSpace(family))
        {
            if (!Enum.TryParse<OperationFamily>(family.Trim(), ignoreCase: true, out OperationFamily parsed))
            {
                return Results.BadRequest(new { error = "Invalid operation family filter." });
            }

            parsedFamily = parsed;
        }

        int requestedLimit = Math.Clamp(limit ?? 50, 1, 200);
        var query = new OperationalIncidentQuery(
            TenantId: tenantId,
            AffectedFamily: parsedFamily,
            ScopeKey: scopeKey,
            Limit: string.IsNullOrWhiteSpace(scopeKey) ? 200 : requestedLimit);
        IReadOnlyList<OperationalIncidentRecord> records = await incidentLog
            .ListAsync(query, cancellationToken)
            .ConfigureAwait(false);

        IReadOnlyList<OperationalIncidentRecord> visibleRecords = string.IsNullOrWhiteSpace(scopeKey)
            ? records.Where(r => IsScopeKeyPermittedForCaller(principal, tenantId, r.ScopeKey)).Take(requestedLimit).ToList()
            : records;

        string correlationId = System.Diagnostics.Activity.Current?.TraceId.ToString() ?? httpContext.TraceIdentifier;
        return Results.Ok(new KernelOperationalIncidentsResponse(correlationId, visibleRecords));
    }

    private static async Task<IResult> RequalifyAsync(
        HttpContext httpContext,
        ICurrentActor currentActor,
        IAuthorityStore authorityStore,
        IClock clock,
        IOperationFamilyReadinessEvaluator evaluator,
        IOperationalIncidentLog incidentLog,
        IAlertPayloadRedactor alertRedactor,
        KernelRequalifyRequest? request,
        CancellationToken cancellationToken)
    {
        (IResult? denied, TenantId tenantId) = await AuthorizeOperatorAsync(
            httpContext,
            currentActor,
            authorityStore,
            clock,
            cancellationToken,
            requiredCapability: "core.operations.manage",
            requirePlatformOperatorRole: true).ConfigureAwait(false);
        if (denied is not null)
        {
            return denied;
        }

        if (request is null || !Enum.TryParse<OperationFamily>(request.Family, ignoreCase: true, out OperationFamily family))
        {
            return Results.BadRequest(new { error = "A valid operation family is required." });
        }

        string reasonText = string.IsNullOrWhiteSpace(request.Reason)
            ? "Operator-initiated requalification."
            : request.Reason.Trim();
        OperationFamilyReadiness result = await evaluator
            .RequalifyAsync(family, currentActor.Actor!.Id, reasonText, cancellationToken)
            .ConfigureAwait(false);
        string correlationId = System.Diagnostics.Activity.Current?.TraceId.ToString() ?? httpContext.TraceIdentifier;
        DateTimeOffset now = clock.UtcNow;
        Guid incidentId = Guid.NewGuid();

        RedactedAlertPayload safeAlert = alertRedactor.Redact(new AlertPayloadInput(
            AlertId: incidentId.ToString("D"),
            CorrelationId: correlationId,
            ServiceName: "Cadence.Kernel.Host",
            OperationFamily: family.ToString(),
            Severity: result.IsAdmissible ? "Info" : "Warning",
            Category: "runtime.requalification",
            Summary: $"Actor '{currentActor.Actor!.Id}' requalified {family}: {result.Status} ({reasonText})",
            OccurredAtUtc: now));

        await incidentLog.RecordAsync(
            new OperationalIncidentRecord(
                IncidentId: incidentId,
                TenantId: tenantId,
                CorrelationId: safeAlert.CorrelationId,
                AffectedFamily: family,
                Severity: result.IsAdmissible ? OperationalIncidentSeverity.Info : OperationalIncidentSeverity.Warning,
                Category: safeAlert.Category,
                Summary: safeAlert.SafeSummary,
                ScopeKey: $"tenant:{tenantId.Value:D}",
                OccurredAtUtc: now,
                ResolvedAtUtc: result.IsAdmissible ? now : null),
            cancellationToken).ConfigureAwait(false);

        var response = new KernelRequalifyResponse(
            CorrelationId: correlationId,
            Family: result.Family.ToString(),
            Status: result.Status.ToString(),
            IsAdmissible: result.IsAdmissible,
            RequiresRequalification: result.RequiresRequalification,
            Reason: result.Reason,
            EvaluatedAtUtc: result.EvaluatedAtUtc);

        return result.IsAdmissible
            ? Results.Ok(response)
            : Results.Json(response, statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    private static async Task<IResult> ActivateConfigurationAsync(
        HttpContext httpContext,
        ICurrentActor currentActor,
        IAuthorityStore authorityStore,
        IClock clock,
        IConfigurationActivationGuard activationGuard,
        ConfigurationRevisionCandidate? candidate,
        CancellationToken cancellationToken)
    {
        (IResult? denied, TenantId tenantId) = await AuthorizeOperatorAsync(
            httpContext, currentActor, authorityStore, clock, cancellationToken).ConfigureAwait(false);
        if (denied is not null)
        {
            return denied;
        }

        if (candidate is null)
        {
            return Results.BadRequest(new { error = "A configuration revision candidate is required." });
        }

        ConfigurationActivationResult result = await activationGuard
            .ActivateAsync(tenantId, candidate with { SubmittedBy = currentActor.Actor!.Id }, cancellationToken)
            .ConfigureAwait(false);

        return result.Succeeded
            ? Results.Ok(result)
            : Results.Json(result, statusCode: StatusCodes.Status422UnprocessableEntity);
    }

    private static async Task<IResult> PromoteReleaseAsync(
        HttpContext httpContext,
        ICurrentActor currentActor,
        IAuthorityStore authorityStore,
        IClock clock,
        IReleasePromotionLedger promotionLedger,
        ReleasePromotionRequest? request,
        CancellationToken cancellationToken)
    {
        (IResult? denied, TenantId tenantId) = await AuthorizeOperatorAsync(
            httpContext, currentActor, authorityStore, clock, cancellationToken).ConfigureAwait(false);
        if (denied is not null)
        {
            return denied;
        }

        if (request is null)
        {
            return Results.BadRequest(new { error = "A release promotion request is required." });
        }

        ReleasePromotionResult result = await promotionLedger
            .PromoteAsync(tenantId, request with { PromotedBy = currentActor.Actor!.Id }, cancellationToken)
            .ConfigureAwait(false);

        return result.Succeeded
            ? Results.Ok(result)
            : Results.Json(result, statusCode: StatusCodes.Status409Conflict);
    }

    private static async Task<IResult> EvaluateDispositionAsync(
        HttpContext httpContext,
        ICurrentActor currentActor,
        IAuthorityStore authorityStore,
        IClock clock,
        IDestructiveDispositionGuard dispositionGuard,
        DestructiveDispositionRequest? request,
        CancellationToken cancellationToken)
    {
        (IResult? denied, TenantId tenantId) = await AuthorizeOperatorAsync(
            httpContext, currentActor, authorityStore, clock, cancellationToken).ConfigureAwait(false);
        if (denied is not null)
        {
            return denied;
        }

        if (request is null)
        {
            return Results.BadRequest(new { error = "A destructive disposition request is required." });
        }

        DestructiveDispositionDecision decision = await dispositionGuard
            .EvaluateAsync(request with { TenantId = tenantId, RequestedBy = currentActor.Actor!.Id }, cancellationToken)
            .ConfigureAwait(false);

        return decision.Permitted
            ? Results.Ok(decision)
            : Results.Json(decision, statusCode: StatusCodes.Status403Forbidden);
    }

    internal static async Task<(IResult? Denied, TenantId TenantId)> AuthorizeOperatorAsync(
        HttpContext httpContext,
        ICurrentActor currentActor,
        IAuthorityStore authorityStore,
        IClock clock,
        CancellationToken cancellationToken,
        string? requiredCapability = null,
        bool requirePlatformOperatorRole = false)
    {
        if (currentActor.Actor is null)
        {
            return (Results.Problem(
                title: "Unauthorized",
                detail: "Runtime operational governance endpoints require an authenticated caller.",
                statusCode: StatusCodes.Status401Unauthorized), default);
        }

        if (requirePlatformOperatorRole && !HasPlatformOperatorRole(httpContext.User))
        {
            return (Results.Problem(
                title: "Forbidden",
                detail: "Clearing a cluster-wide requalification latch requires a platform administrator role (sysadmin or platform_admin).",
                statusCode: StatusCodes.Status403Forbidden), default);
        }

        TenantId tenantId;
        try
        {
            tenantId = KernelRequestTenant.Get(httpContext);
        }
        catch (InvalidOperationException)
        {
            return (Results.Problem(
                title: "Forbidden",
                detail: "A valid tenant context is required for operational governance endpoints.",
                statusCode: StatusCodes.Status403Forbidden), default);
        }

        if (tenantId.IsEmpty)
        {
            return (Results.Problem(
                title: "Forbidden",
                detail: "A valid tenant context is required for operational governance endpoints.",
                statusCode: StatusCodes.Status403Forbidden), default);
        }

        DateTimeOffset now = clock.UtcNow;
        IReadOnlyList<Grant> grants = await authorityStore
            .GrantsHeldAsync(tenantId, currentActor.Actor, cancellationToken)
            .ConfigureAwait(false);
        List<Grant> activeGrants = grants.Where(g => g.IsInEffect(now, now)).ToList();
        if (activeGrants.Count == 0)
        {
            return (Results.Problem(
                title: "Forbidden",
                detail: "Caller lacks active governance authority in the target tenant.",
                statusCode: StatusCodes.Status403Forbidden), default);
        }

        if (!string.IsNullOrWhiteSpace(requiredCapability))
        {
            bool hasCapability = activeGrants.Any(g =>
                string.Equals(g.Capability, requiredCapability, StringComparison.OrdinalIgnoreCase));
            if (!hasCapability)
            {
                return (Results.Problem(
                    title: "Forbidden",
                    detail: $"Caller lacks required '{requiredCapability}' capability.",
                    statusCode: StatusCodes.Status403Forbidden), default);
            }
        }

        return (null, tenantId);
    }

    private static bool HasPlatformOperatorRole(ClaimsPrincipal user) =>
        user.Claims
            .Where(c => c.Type == ClaimTypes.Role || string.Equals(c.Type, "role", StringComparison.OrdinalIgnoreCase))
            .Any(c =>
                string.Equals(c.Value, "sysadmin", StringComparison.OrdinalIgnoreCase)
                || string.Equals(c.Value, "platform_admin", StringComparison.OrdinalIgnoreCase));

    private static bool IsScopeKeyPermittedForCaller(Principal? principal, TenantId tenantId, string? scopeKey)
    {
        if (string.IsNullOrWhiteSpace(scopeKey))
        {
            return true;
        }

        string trimmed = scopeKey.Trim();
        if (trimmed.StartsWith("study:", StringComparison.OrdinalIgnoreCase))
        {
            string studyCode = trimmed["study:".Length..];
            return !string.IsNullOrWhiteSpace(studyCode) && StudyAccessEvaluator.CanAccessStudy(principal, studyCode);
        }

        if (trimmed.StartsWith("site:", StringComparison.OrdinalIgnoreCase))
        {
            string siteCode = trimmed["site:".Length..];
            return !string.IsNullOrWhiteSpace(siteCode) && CanAccessSiteFailClosed(principal, siteCode);
        }

        if (trimmed.StartsWith("tenant:", StringComparison.OrdinalIgnoreCase))
        {
            string id = trimmed["tenant:".Length..];
            return string.Equals(id, tenantId.Value.ToString("D"), StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }

    private static bool CanAccessSiteFailClosed(Principal? principal, string siteCode)
    {
        if (principal is null || string.IsNullOrWhiteSpace(siteCode))
        {
            return false;
        }

        string targetSite = siteCode.Trim();
        if (principal.AssignedSites.Any(s =>
            string.Equals(s.Trim(), "*", StringComparison.Ordinal)
            || string.Equals(s.Trim(), targetSite, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        bool isParticipant = principal.Roles.Any(r =>
            string.Equals(r, "participant", StringComparison.OrdinalIgnoreCase)
            || string.Equals(r, "subject", StringComparison.OrdinalIgnoreCase));
        return principal.AssignedSites.Count == 0
            && !isParticipant
            && principal.AssignedStudies.Any(s => string.Equals(s.Trim(), StudyAccessEvaluator.AllStudies, StringComparison.Ordinal));
    }

    private sealed record KernelOperationalReadinessResponse(
        string CorrelationId,
        string TenantScope,
        string HostName,
        string? ActiveReleaseDigest,
        string? ActiveConfigRevisionId,
        bool OverallReady,
        DateTimeOffset EvaluatedAtUtc,
        IReadOnlyList<OperationFamilyReadiness> Families);

    private sealed record KernelOperationalIncidentsResponse(
        string CorrelationId,
        IReadOnlyList<OperationalIncidentRecord> Incidents);

    private sealed record KernelRequalifyRequest(string Family, string? Reason = null);

    private sealed record KernelRequalifyResponse(
        string CorrelationId,
        string Family,
        string Status,
        bool IsAdmissible,
        bool RequiresRequalification,
        string Reason,
        DateTimeOffset EvaluatedAtUtc);
}
