using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Ctms.Domain;
using Cadence.Apps.Ctms.Endpoints;
using Cadence.Apps.Ctms.Infrastructure.Kernel;
using Cadence.Database;
using Cadence.Database.Concurrency;
using Cadence.Database.Temporal;
using Cadence.Database.Tenancy;
using Cadence.Kernel;
using Cadence.Kernel.Tenancy;
using Cadence.Security.Rbac;

using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Cadence.Apps.Ctms.Application.Services;

public sealed partial class DoaMutationService
{
    public async Task<IResult> SignOffDelegationAsync(
        DoaSignOffRequest request,
        HttpContext httpContext,
        CancellationToken ct,
        string? studyId = null)
    {
        var (endorsement, reason, lookupError) = await ResolveEndorsementForMutationAsync(
            request?.RecordId,
            request?.Study?.TrimmedOrNull,
            studyId,
            request?.ReasonForChange,
            allowKernelGrantIdLookup: false,
            httpContext,
            ct);
        if (lookupError is not null || endorsement is null || request is null)
        {
            return lookupError!;
        }

        if (!endorsement.IsActive)
        {
            return TypedResults.Problem(
                title: "Cannot sign off revoked record",
                detail: $"Delegation record '{request.RecordId}' is revoked or inactive.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        if (endorsement.SignedOff)
        {
            return TypedResults.Problem(
                title: "Already signed off",
                detail: $"Delegation record '{request.RecordId}' has already been signed off.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        StandaloneConcurrencyTokenInterceptor.EnforceExpectedVersion(
            db,
            endorsement,
            request.ExpectedVersionIndex,
            httpContext);

        var (user, role) = CallerScope.ResolveActor(httpContext, "investigator");
        var (tenantId, tenantCode, actorRoles) = await ResolveCallerContextAsync(httpContext, role, ct);
        var now = clock.UtcNow;
        long baselineVersion = db.Entry(endorsement).Property(x => x.VersionIndex).OriginalValue;

        var taskCodes = ParseTaskCodes(endorsement.TaskCodes);
        DateTimeOffset validFrom = ParseDelegationStartDate(endorsement.StartDate, now);
        CtmsKernelGrantRecord kernelGrant;
        try
        {
            kernelGrant = await _kernelTrust.IssueOrDelegateSiteGrantAsync(
                tenantId,
                tenantCode,
                endorsement.StudyId.Raw,
                endorsement.SiteId.Raw,
                endorsement.StaffUserId,
                taskCodes,
                validFrom,
                user,
                actorRoles,
                reason,
                $"ctms-doa-signoff:{endorsement.Id}:{baselineVersion + 1}",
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

        bool grantEffective = !kernelGrant.Revoked && (kernelGrant.InEffect || validFrom > now);
        if (!grantEffective)
        {
            return TypedResults.Problem(
                title: "Delegation grant no longer in effect",
                detail: $"Kernel grant '{kernelGrant.GrantId:D}' for delegation '{endorsement.Id}' is no longer in effect (revoked or expired). Reload the delegation record before retrying.",
                statusCode: StatusCodes.Status409Conflict);
        }

        try
        {
            endorsement.KernelGrantId = kernelGrant.GrantId;
            endorsement.SignedOff = true;
            endorsement.SignedOffAt = now;
            endorsement.SignedOffBy = user;
            endorsement.ReasonForChange = reason;
            endorsement.VersionIndex = baselineVersion + 1;
            await RecordEndorsementPeriodTransitionAsync(endorsement, now, now, user, reason, ct);

            var auditEntry = new CtmsAuditLog
            {
                Timestamp = now,
                UserId = user,
                UserRole = role,
                Action = "DOA_PI_SIGN_OFF",
                Details = $"Principal Investigator sign-off endorsed for delegation {endorsement.Id} (staff {endorsement.StaffUserId}, kernel grant {kernelGrant.GrantId:D}) at site {endorsement.SiteId.Raw} in study {endorsement.StudyId.Raw}.",
                StudyId = endorsement.StudyId.Raw,
                SiteId = endorsement.SiteId.Raw,
                ReasonForChange = reason,
                CreatedAt = now.UtcDateTime,
                CreatedBy = user,
                VersionIndex = 1,
            };
            db.CtmsAuditLogs.Add(auditEntry);

            await unitOfWork.PersistAuditedChangesAsync(ct);
        }
        catch
        {
            await TryCompensateKernelGrantAsync(
                tenantId,
                tenantCode,
                kernelGrant.GrantId,
                endorsement.StudyId.Raw,
                endorsement.SiteId.Raw,
                endorsement.Id,
                validFrom,
                now,
                user,
                role,
                actorRoles);
            throw;
        }

        return TypedResults.Ok(ToResponseDto(endorsement));
    }

    private async Task TryCompensateKernelGrantAsync(
        TenantId tenantId,
        string? tenantCode,
        Guid kernelGrantId,
        string studyId,
        string siteId,
        string endorsementId,
        DateTimeOffset effectiveAt,
        DateTimeOffset recordedAt,
        string actorSubject,
        string actorRole,
        IReadOnlyList<string> actorRoles)
    {
        if (kernelGrantId == Guid.Empty)
        {
            return;
        }

        try
        {
            await _kernelTrust.RevokeSiteGrantAsync(
                tenantId,
                tenantCode,
                kernelGrantId,
                studyId,
                siteId,
                effectiveAt,
                actorSubject,
                actorRoles,
                $"Compensating revoke after CTMS DoA sign-off persistence failure for endorsement {endorsementId}.",
                $"ctms-doa-signoff-compensate:{endorsementId}:{kernelGrantId:D}",
                CancellationToken.None);
        }
        catch (Exception ex)
        {
            // Best-effort compensation: log and audit the orphaned grant for inspection and manual remediation
            // while preserving the primary persistence error.
            LogCompensatingRevokeFailed(_logger, ex, kernelGrantId, endorsementId, studyId, siteId);
            await TryAuditCompensatingRevokeFailureAsync(
                kernelGrantId,
                studyId,
                siteId,
                endorsementId,
                recordedAt,
                actorSubject,
                actorRole,
                ex);
        }
    }

    private async Task TryAuditCompensatingRevokeFailureAsync(
        Guid kernelGrantId,
        string studyId,
        string siteId,
        string endorsementId,
        DateTimeOffset recordedAt,
        string actorSubject,
        string actorRole,
        Exception compensationError)
    {
        try
        {
            // Discard uncommitted failed sign-off mutations so only the compensation-failure audit row is persisted.
            db.ChangeTracker.Clear();
            db.CtmsAuditLogs.Add(new CtmsAuditLog
            {
                Timestamp = recordedAt,
                UserId = actorSubject,
                UserRole = actorRole,
                Action = "DOA_SIGN_OFF_COMPENSATION_FAILED",
                Details = $"Compensating Kernel grant revocation failed after CTMS DoA sign-off persistence failure for endorsement {endorsementId} (orphaned kernel grant {kernelGrantId:D}) at site {siteId} in study {studyId}. Manual revocation is required. Error: {compensationError.GetType().Name}: {compensationError.Message}",
                StudyId = studyId,
                SiteId = siteId,
                ReasonForChange = $"Compensating revoke failed for endorsement {endorsementId} (grant {kernelGrantId:D}); manual revocation required.",
                CreatedAt = recordedAt.UtcDateTime,
                CreatedBy = actorSubject,
                VersionIndex = 1,
            });
            await db.PersistAuditedChangesAsync(_ => Task.FromResult(0), CancellationToken.None);
        }
        catch (Exception auditEx)
        {
            LogCompensatingRevokeAuditFailed(_logger, auditEx, kernelGrantId, endorsementId, studyId, siteId);
        }
    }

    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "Compensating Kernel grant revocation failed after CTMS DoA sign-off persistence failure. Orphaned KernelGrantId={KernelGrantId} EndorsementId={EndorsementId} StudyId={StudyId} SiteId={SiteId}. Manual revocation is required.")]
    private static partial void LogCompensatingRevokeFailed(
        ILogger logger,
        Exception ex,
        Guid kernelGrantId,
        string endorsementId,
        string studyId,
        string siteId);

    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "Failed to persist DOA_SIGN_OFF_COMPENSATION_FAILED audit row for orphaned KernelGrantId={KernelGrantId} EndorsementId={EndorsementId} StudyId={StudyId} SiteId={SiteId}.")]
    private static partial void LogCompensatingRevokeAuditFailed(
        ILogger logger,
        Exception ex,
        Guid kernelGrantId,
        string endorsementId,
        string studyId,
        string siteId);

    public static List<string> ParseTaskCodes(string taskCodesJson)
    {
        if (string.IsNullOrWhiteSpace(taskCodesJson))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<string>>(taskCodesJson) ?? [];
        }
        catch
        {
            return [];
        }
    }

    public static DelegationResponseDto ToResponseDto(CtmsDoaTaskEndorsement d) =>
        new(
            RecordId: d.Id,
            Site: d.SiteId,
            StaffUserId: d.StaffUserId,
            TaskCodes: ParseTaskCodes(d.TaskCodes),
            StartDate: d.StartDate,
            EndDate: d.EndDate,
            IsActive: d.IsActive,
            SignedOff: d.SignedOff,
            ReasonForChange: d.ReasonForChange,
            CreatedBy: d.CreatedBy,
            VersionIndex: d.VersionIndex,
            KernelGrantId: d.KernelGrantId);

    internal static DateTimeOffset ParseDelegationStartDate(string startDate, DateTimeOffset fallback) =>
        DateTimeOffset.TryParse(
            startDate,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var parsed)
            ? parsed
            : fallback;

    internal static async Task<(TenantId TenantId, string? TenantCode, IReadOnlyList<string> ActorRoles)> ResolveCallerContextAsync(
        HttpContext httpContext,
        string fallbackRole,
        CancellationToken ct)
    {
        var principal = CtmsScopeGuard.ResolvePrincipal(httpContext);
        string? tenantCode = principal?.TenantId;
        IReadOnlyList<string> actorRoles;
        if (principal?.RawRoles is { Count: > 0 } rawRoles)
        {
            actorRoles = rawRoles;
        }
        else if (principal?.Roles is { Count: > 0 } normRoles)
        {
            actorRoles = normRoles;
        }
        else
        {
            actorRoles = [fallbackRole];
        }

        var accessor = httpContext.RequestServices?.GetService<ICurrentTenantAccessor>();
        if (accessor is not null)
        {
            Guid? resolved = await accessor.GetCurrentTenantIdAsync(ct).ConfigureAwait(false);
            if (resolved.HasValue && resolved.Value != Guid.Empty)
            {
                return (TenantId.FromGuid(resolved.Value), tenantCode, actorRoles);
            }
        }

        if (!string.IsNullOrWhiteSpace(tenantCode))
        {
            Guid deterministic = Guid.TryParse(tenantCode, out var parsed)
                ? parsed
                : DeterministicTenantCodeResolver.ComputeDeterministicGuid(tenantCode);
            return (TenantId.FromGuid(deterministic), tenantCode, actorRoles);
        }

        return (default, null, actorRoles);
    }

    private static Guid? TryParseGrantGuid(string raw)
    {
        if (raw.StartsWith("grant:", StringComparison.OrdinalIgnoreCase))
        {
            string suffix = raw["grant:".Length..];
            int at = suffix.IndexOf('@', StringComparison.Ordinal);
            if (at >= 0)
            {
                suffix = suffix[..at];
            }

            if (Guid.TryParse(suffix, out var fromRef))
            {
                return fromRef;
            }
        }

        return Guid.TryParse(raw, out var parsed) ? parsed : null;
    }

    private async Task RecordEndorsementPeriodTransitionAsync(
        CtmsDoaTaskEndorsement endorsement,
        DateTimeOffset recordedAt,
        DateTimeOffset validFrom,
        string actor,
        string reason,
        CancellationToken ct)
    {
        var trackedPeriods = await db.CtmsDoaTaskEndorsementPeriods
            .Where(p => p.EndorsementId == endorsement.Id)
            .ToListAsync(ct);

        var openRows = trackedPeriods
            .Where(p => p.RecordedPeriod.UpperBoundInfinite && p.ValidPeriod.UpperBoundInfinite)
            .ToList();

        DateTimeOffset effectiveRecorded = recordedAt;
        foreach (var openRow in openRows)
        {
            var closedRecorded = StandaloneBitemporalModelExtensions.CloseRecordedAt(openRow.RecordedPeriod, recordedAt);
            openRow.RecordedPeriod = closedRecorded;
            if (closedRecorded.UpperBound > effectiveRecorded)
            {
                effectiveRecorded = closedRecorded.UpperBound;
            }
        }

        var nextRecorded = StandaloneBitemporalModelExtensions.CreateOpenPeriod(effectiveRecorded);
        foreach (var prior in openRows.Where(p => p.ValidPeriod.LowerBound < effectiveRecorded))
        {
            db.CtmsDoaTaskEndorsementPeriods.Add(new CtmsDoaTaskEndorsementPeriod
            {
                TenantId = endorsement.TenantId,
                EndorsementId = endorsement.Id,
                StudyId = prior.StudyId,
                SiteId = prior.SiteId,
                KernelGrantId = prior.KernelGrantId,
                StaffUserId = prior.StaffUserId,
                TaskCodes = prior.TaskCodes,
                StartDate = prior.StartDate,
                EndDate = prior.EndDate,
                IsActive = prior.IsActive,
                SignedOff = prior.SignedOff,
                SignedOffAt = prior.SignedOffAt,
                SignedOffBy = prior.SignedOffBy,
                PiSignatureHash = prior.PiSignatureHash,
                RevokedAt = prior.RevokedAt,
                RevokedBy = prior.RevokedBy,
                LegacySourceTable = prior.LegacySourceTable,
                LegacySourceId = prior.LegacySourceId,
                CreatedBy = prior.CreatedBy,
                ReasonForChange = prior.ReasonForChange,
                ValidPeriod = StandaloneBitemporalModelExtensions.CreateClosedPeriod(prior.ValidPeriod.LowerBound, effectiveRecorded),
                RecordedPeriod = nextRecorded,
            });
        }

        DateTimeOffset nextValidStart = openRows.Count > 0 ? effectiveRecorded : validFrom;
        db.CtmsDoaTaskEndorsementPeriods.Add(new CtmsDoaTaskEndorsementPeriod
        {
            TenantId = endorsement.TenantId,
            EndorsementId = endorsement.Id,
            StudyId = endorsement.StudyId,
            SiteId = endorsement.SiteId,
            KernelGrantId = endorsement.KernelGrantId,
            StaffUserId = endorsement.StaffUserId,
            TaskCodes = endorsement.TaskCodes,
            StartDate = endorsement.StartDate,
            EndDate = endorsement.EndDate,
            IsActive = endorsement.IsActive,
            SignedOff = endorsement.SignedOff,
            SignedOffAt = endorsement.SignedOffAt,
            SignedOffBy = endorsement.SignedOffBy,
            PiSignatureHash = endorsement.PiSignatureHash,
            RevokedAt = endorsement.RevokedAt,
            RevokedBy = endorsement.RevokedBy,
            LegacySourceTable = endorsement.LegacySourceTable,
            LegacySourceId = endorsement.LegacySourceId,
            CreatedBy = actor,
            ReasonForChange = reason,
            ValidPeriod = StandaloneBitemporalModelExtensions.CreateOpenPeriod(nextValidStart),
            RecordedPeriod = nextRecorded,
        });
    }

    private async Task<(CtmsDoaTaskEndorsement? Endorsement, string Reason, IResult? Error)> ResolveEndorsementForMutationAsync(
        string? rawRecordId,
        string? bodyStudy,
        string? queryStudyId,
        string? rawReasonForChange,
        bool allowKernelGrantIdLookup,
        HttpContext httpContext,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(rawRecordId))
        {
            return (null, string.Empty, TypedResults.Problem(
                title: "Record ID required",
                detail: "Delegation record ID is required.",
                statusCode: StatusCodes.Status400BadRequest));
        }

        if (CtmsScopeGuard.RequireAnyScopeForLookup(httpContext) is { } missingScope)
        {
            return (null, string.Empty, missingScope);
        }

        if (!string.IsNullOrWhiteSpace(bodyStudy)
            && !string.IsNullOrWhiteSpace(queryStudyId)
            && !string.Equals(bodyStudy, queryStudyId.Trim(), StringComparison.Ordinal))
        {
            return (null, string.Empty, TypedResults.Problem(
                title: "Conflicting study ID",
                detail: "Study ID in request body conflicts with study_id query parameter.",
                statusCode: StatusCodes.Status400BadRequest));
        }

        string? requestedStudyId = bodyStudy ?? queryStudyId?.Trim();
        if (!string.IsNullOrWhiteSpace(requestedStudyId)
            && CtmsScopeGuard.RequireStudy(httpContext, requestedStudyId) is { } requestedStudyDenied)
        {
            return (null, string.Empty, requestedStudyDenied);
        }

        string trimmedRecordId = rawRecordId.Trim();
        Guid? parsedGrantId = allowKernelGrantIdLookup ? TryParseGrantGuid(trimmedRecordId) : null;
        var endorsement = allowKernelGrantIdLookup
            ? await db.CtmsDoaTaskEndorsements.FirstOrDefaultAsync(
                d => !d.IsDeleted && (d.Id == trimmedRecordId || (parsedGrantId.HasValue && d.KernelGrantId == parsedGrantId.Value)),
                ct)
            : await db.CtmsDoaTaskEndorsements.FirstOrDefaultAsync(
                d => !d.IsDeleted && d.Id == trimmedRecordId,
                ct);

        if (endorsement is null)
        {
            return (null, string.Empty, TypedResults.Problem(
                title: "Delegation record not found",
                detail: $"Delegation record '{rawRecordId}' does not exist.",
                statusCode: StatusCodes.Status404NotFound));
        }

        if (CtmsScopeGuard.RequireStudyAndSite(httpContext, endorsement.StudyId.Raw, endorsement.SiteId.Raw) is { } scopeDenied)
        {
            return (null, string.Empty, scopeDenied);
        }

        if (!string.IsNullOrWhiteSpace(requestedStudyId)
            && !string.Equals(endorsement.StudyId.Raw, requestedStudyId, StringComparison.Ordinal))
        {
            return (null, string.Empty, TypedResults.Problem(
                title: "Delegation record not found",
                detail: $"Delegation record '{rawRecordId}' does not exist in study '{requestedStudyId}'.",
                statusCode: StatusCodes.Status404NotFound));
        }

        if (!MonitoringVisitEndpoints.TryExtractReasonForChange(httpContext, rawReasonForChange, out string reason, out var problem))
        {
            return (null, string.Empty, problem!);
        }

        return (endorsement, reason, null);
    }
}
