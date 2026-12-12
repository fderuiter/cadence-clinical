using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Ctms.Domain;
using Cadence.Apps.Ctms.Endpoints;
using Cadence.Apps.Ctms.Infrastructure.Kernel;
using Cadence.Apps.Ctms.Infrastructure.Persistence;
using Cadence.Database.Concurrency;
using Cadence.Kernel.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Security.Rbac;

using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Cadence.Apps.Ctms.Application.Services;

public interface IDoaMutationService
{
    Task<IResult> DelegateTasksAsync(
        DelegationTaskRequest request,
        HttpContext httpContext,
        CancellationToken ct,
        string? studyId = null);

    Task<IResult> RevokeDelegationAsync(
        RevokeDelegationRequest request,
        HttpContext httpContext,
        CancellationToken ct,
        string? studyId = null);

    Task<IResult> SignOffDelegationAsync(
        DoaSignOffRequest request,
        HttpContext httpContext,
        CancellationToken ct,
        string? studyId = null);
}

public sealed partial class DoaMutationService(
    CtmsDbContext db,
    ICtmsUnitOfWork unitOfWork,
    ICtmsSiteScopeService siteScope,
    IClock clock,
    ILogger<DoaMutationService> logger,
    ICtmsKernelTrustClient? kernelTrust = null) : IDoaMutationService
{
    private readonly ILogger<DoaMutationService> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    private readonly ICtmsKernelTrustClient _kernelTrust = kernelTrust ?? new InMemoryCtmsKernelTrustClient(clock);

    public async Task<IResult> DelegateTasksAsync(
        DelegationTaskRequest request,
        HttpContext httpContext,
        CancellationToken ct,
        string? studyId = null)
    {
        if (request is null)
        {
            return TypedResults.Problem(
                title: "Invalid request",
                detail: "Request payload cannot be empty.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        if (CtmsScopeGuard.RequireAnyScopeForLookup(httpContext) is { } missingScope)
        {
            return missingScope;
        }

        string? bodyStudy = request.Study?.TrimmedOrNull;
        if (!string.IsNullOrWhiteSpace(bodyStudy)
            && !string.IsNullOrWhiteSpace(studyId)
            && !string.Equals(bodyStudy, studyId.Trim(), StringComparison.Ordinal))
        {
            return TypedResults.Problem(
                title: "Conflicting study ID",
                detail: "Study ID in request body conflicts with study_id query parameter.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        string? requestedStudyId = bodyStudy ?? studyId?.Trim();
        string? requestedSiteId = request.Site.TrimmedOrNull;

        if (string.IsNullOrWhiteSpace(requestedSiteId))
        {
            return TypedResults.Problem(
                title: "Site ID required",
                detail: "Site ID is required.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var scope = await siteScope.ResolveDoaSiteScopeAsync(httpContext, requestedSiteId, requestedStudyId, ct);
        if (scope.Error is not null)
        {
            return scope.Error;
        }

        if (string.IsNullOrWhiteSpace(request.StaffUserId))
        {
            return TypedResults.Problem(
                title: "Staff User ID required",
                detail: "Staff User ID is required.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        if (request.TaskCodes is null || request.TaskCodes.Count == 0)
        {
            return TypedResults.Problem(
                title: "Task codes required",
                detail: "At least one delegated task duty must be selected.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        if (string.IsNullOrWhiteSpace(request.StartDate))
        {
            return TypedResults.Problem(
                title: "Start date required",
                detail: "Effective start date is required.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        if (!MonitoringVisitEndpoints.TryExtractReasonForChange(httpContext, request.ReasonForChange, out string reason, out var problem))
        {
            return problem!;
        }

        if (scope.AuthorizedStudies.Count != 1)
        {
            return TypedResults.Problem(
                title: "Study ID required",
                detail: $"Site '{requestedSiteId}' belongs to multiple authorized studies; specify 'study_id'.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        string resolvedStudyId = scope.AuthorizedStudies.First();
        var now = clock.UtcNow;
        var (user, role) = CallerScope.ResolveActor(httpContext, "site_coordinator");

        var endorsement = new CtmsDoaTaskEndorsement
        {
            StudyId = new KernelStudyCode(resolvedStudyId),
            SiteId = new KernelSiteCode(requestedSiteId),
            KernelGrantId = null,
            StaffUserId = request.StaffUserId.Trim(),
            TaskCodes = JsonSerializer.Serialize(request.TaskCodes),
            StartDate = request.StartDate.Trim(),
            EndDate = null,
            IsActive = true,
            SignedOff = false,
            CreatedAt = now.UtcDateTime,
            CreatedBy = user,
            ReasonForChange = reason,
            VersionIndex = 1,
        };

        db.CtmsDoaTaskEndorsements.Add(endorsement);
        DateTimeOffset initialValidFrom = ParseDelegationStartDate(endorsement.StartDate, now);
        if (initialValidFrom > now)
        {
            initialValidFrom = now;
        }

        await RecordEndorsementPeriodTransitionAsync(endorsement, now, initialValidFrom, user, reason, ct);

        var auditEntry = new CtmsAuditLog
        {
            Timestamp = now,
            UserId = user,
            UserRole = role,
            Action = "DOA_DELEGATE",
            Details = $"Delegated tasks [{string.Join(", ", request.TaskCodes)}] to staff {endorsement.StaffUserId} at site {endorsement.SiteId.Raw} in study {endorsement.StudyId.Raw}.",
            StudyId = endorsement.StudyId.Raw,
            SiteId = endorsement.SiteId.Raw,
            ReasonForChange = reason,
            CreatedAt = now.UtcDateTime,
            CreatedBy = user,
            VersionIndex = 1,
        };
        db.CtmsAuditLogs.Add(auditEntry);

        await unitOfWork.PersistAuditedChangesAsync(ct);

        return TypedResults.Created($"/api/v1/ctms/doa/sites/{endorsement.SiteId.Raw}/log", ToResponseDto(endorsement));
    }

    public async Task<IResult> RevokeDelegationAsync(
        RevokeDelegationRequest request,
        HttpContext httpContext,
        CancellationToken ct,
        string? studyId = null)
    {
        var (endorsement, reason, lookupError) = await ResolveEndorsementForMutationAsync(
            request?.RecordId,
            request?.Study?.TrimmedOrNull,
            studyId,
            request?.ReasonForChange,
            allowKernelGrantIdLookup: true,
            httpContext,
            ct);
        if (lookupError is not null || endorsement is null || request is null)
        {
            return lookupError!;
        }

        if (!endorsement.IsActive)
        {
            return TypedResults.Problem(
                title: "Already revoked",
                detail: $"Delegation record '{request.RecordId}' is already inactive or revoked.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        StandaloneConcurrencyTokenInterceptor.EnforceExpectedVersion(
            db,
            endorsement,
            request.ExpectedVersionIndex,
            httpContext);

        var now = clock.UtcNow;
        var (user, role) = CallerScope.ResolveActor(httpContext, "investigator");
        var (tenantId, tenantCode, actorRoles) = await ResolveCallerContextAsync(httpContext, role, ct);
        long baselineVersion = db.Entry(endorsement).Property(x => x.VersionIndex).OriginalValue;

        if (endorsement.KernelGrantId is { } kernelGrantId && kernelGrantId != Guid.Empty)
        {
            try
            {
                await _kernelTrust.RevokeSiteGrantAsync(
                    tenantId,
                    tenantCode,
                    kernelGrantId,
                    endorsement.StudyId.Raw,
                    endorsement.SiteId.Raw,
                    now,
                    user,
                    actorRoles,
                    reason,
                    $"ctms-doa-revoke:{endorsement.Id}:{baselineVersion + 1}",
                    ct);
            }
            catch (CtmsKernelTrustException ex)
            {
                return MapKernelTrustFailure(ex);
            }
            catch (HttpRequestException ex)
            {
                return MapKernelTrustHttpFailure(ex);
            }
        }

        endorsement.IsActive = false;
        endorsement.EndDate = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        endorsement.RevokedAt = now;
        endorsement.RevokedBy = user;
        endorsement.ReasonForChange = reason;
        endorsement.VersionIndex = baselineVersion + 1;
        await RecordEndorsementPeriodTransitionAsync(endorsement, now, now, user, reason, ct);

        var auditEntry = new CtmsAuditLog
        {
            Timestamp = now,
            UserId = user,
            UserRole = role,
            Action = "DOA_REVOKE",
            Details = $"Revoked delegation assignment {endorsement.Id} for staff {endorsement.StaffUserId} at site {endorsement.SiteId.Raw} in study {endorsement.StudyId.Raw}.",
            StudyId = endorsement.StudyId.Raw,
            SiteId = endorsement.SiteId.Raw,
            ReasonForChange = reason,
            CreatedAt = now.UtcDateTime,
            CreatedBy = user,
            VersionIndex = 1,
        };
        db.CtmsAuditLogs.Add(auditEntry);

        await unitOfWork.PersistAuditedChangesAsync(ct);

        return TypedResults.Ok(ToResponseDto(endorsement));
    }

    internal static IResult MapKernelTrustFailure(CtmsKernelTrustException ex)
    {
        int statusCode = ex.StatusCode switch
        {
            HttpStatusCode.BadRequest => StatusCodes.Status400BadRequest,
            HttpStatusCode.Forbidden => StatusCodes.Status403Forbidden,
            HttpStatusCode.NotFound => StatusCodes.Status404NotFound,
            HttpStatusCode.Conflict => StatusCodes.Status409Conflict,
            HttpStatusCode.UnprocessableEntity => StatusCodes.Status422UnprocessableEntity,
            _ => StatusCodes.Status502BadGateway,
        };

        string title = statusCode == StatusCodes.Status502BadGateway
            ? "Kernel trust service unavailable"
            : ex.Title;
        string detail = statusCode == StatusCodes.Status502BadGateway
            ? "Unable to complete delegation authority check with Kernel trust service."
            : ex.Detail;

        Dictionary<string, object?>? extensions = !string.IsNullOrWhiteSpace(ex.ErrorCode)
            && statusCode != StatusCodes.Status502BadGateway
            ? new Dictionary<string, object?> { ["code"] = ex.ErrorCode }
            : null;

        return TypedResults.Problem(
            title: title,
            detail: detail,
            statusCode: statusCode,
            extensions: extensions);
    }

    internal static IResult MapKernelTrustHttpFailure(HttpRequestException ex)
    {
        int statusCode = ex.StatusCode switch
        {
            HttpStatusCode.BadRequest => StatusCodes.Status400BadRequest,
            HttpStatusCode.Forbidden => StatusCodes.Status403Forbidden,
            HttpStatusCode.NotFound => StatusCodes.Status404NotFound,
            HttpStatusCode.Conflict => StatusCodes.Status409Conflict,
            HttpStatusCode.UnprocessableEntity => StatusCodes.Status422UnprocessableEntity,
            _ => StatusCodes.Status503ServiceUnavailable,
        };

        string title = statusCode switch
        {
            StatusCodes.Status400BadRequest => "Invalid Kernel delegation request",
            StatusCodes.Status403Forbidden => "Delegation authority denied",
            StatusCodes.Status404NotFound => "Delegation target not found",
            StatusCodes.Status409Conflict => "Delegation authority conflict",
            StatusCodes.Status422UnprocessableEntity => "Delegation authority rejected",
            _ => "Kernel trust service unavailable",
        };

        string detail = statusCode == StatusCodes.Status503ServiceUnavailable
            ? "Unable to reach Kernel trust service to authorize delegation sign-off."
            : "Kernel trust service rejected the delegation authority request.";

        return TypedResults.Problem(
            title: title,
            detail: detail,
            statusCode: statusCode);
    }
}
