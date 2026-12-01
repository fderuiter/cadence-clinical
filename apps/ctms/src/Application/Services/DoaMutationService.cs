using System;
using System.Globalization;
using System.Linq;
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
    ICtmsKernelTrustClient? kernelTrust = null) : IDoaMutationService
{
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

        await unitOfWork.CommitAsync(ct);

        return TypedResults.Created($"/api/v1/ctms/doa/sites/{endorsement.SiteId.Raw}/log", ToResponseDto(endorsement));
    }

    public async Task<IResult> RevokeDelegationAsync(
        RevokeDelegationRequest request,
        HttpContext httpContext,
        CancellationToken ct,
        string? studyId = null)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.RecordId))
        {
            return TypedResults.Problem(
                title: "Record ID required",
                detail: "Delegation record ID is required.",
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
        if (!string.IsNullOrWhiteSpace(requestedStudyId)
            && CtmsScopeGuard.RequireStudy(httpContext, requestedStudyId) is { } requestedStudyDenied)
        {
            return requestedStudyDenied;
        }

        string trimmedRecordId = request.RecordId.Trim();
        Guid? parsedGrantId = TryParseGrantGuid(trimmedRecordId);
        var endorsement = await db.CtmsDoaTaskEndorsements.FirstOrDefaultAsync(
            d => !d.IsDeleted && (d.Id == trimmedRecordId || (parsedGrantId.HasValue && d.KernelGrantId == parsedGrantId.Value)),
            ct);

        if (endorsement is null)
        {
            return TypedResults.Problem(
                title: "Delegation record not found",
                detail: $"Delegation record '{request.RecordId}' does not exist.",
                statusCode: StatusCodes.Status404NotFound);
        }

        if (CtmsScopeGuard.RequireStudyAndSite(httpContext, endorsement.StudyId.Raw, endorsement.SiteId.Raw) is { } scopeDenied)
        {
            return scopeDenied;
        }

        if (!string.IsNullOrWhiteSpace(requestedStudyId)
            && !string.Equals(endorsement.StudyId.Raw, requestedStudyId, StringComparison.Ordinal))
        {
            return TypedResults.Problem(
                title: "Delegation record not found",
                detail: $"Delegation record '{request.RecordId}' does not exist in study '{requestedStudyId}'.",
                statusCode: StatusCodes.Status404NotFound);
        }

        if (!MonitoringVisitEndpoints.TryExtractReasonForChange(httpContext, request.ReasonForChange, out string reason, out var problem))
        {
            return problem!;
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

        await unitOfWork.CommitAsync(ct);

        return TypedResults.Ok(ToResponseDto(endorsement));
    }
}
