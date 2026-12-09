using System;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Products.Assure.Persistence;

using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Assure.Endpoints;

internal static class AssureEndpointGuards
{
    internal const string ChangeReasonHeaderName = "X-Change-Reason";
    internal const string IdempotencyKeyHeaderName = "Idempotency-Key";
    internal const string SigTokenHeaderName = "X-Sig-Token";

    private static readonly JsonSerializerOptions WireJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    internal static IResult? ValidateTenantAndStudyScope(
        IGxPScopeGuard scopeGuard,
        GxPCallerContext caller,
        ClinicalTenantId requestedTenant,
        ClinicalStudyId requestedStudy)
    {
        if (requestedTenant != caller.TenantId)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Forbidden",
                detail: "Requested tenant scope does not match the authenticated caller tenant.");
        }

        if (requestedStudy.IsEmpty || !scopeGuard.CanAccessStudy(caller, requestedStudy.ToString()))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Forbidden",
                detail: "Authenticated caller is not authorized for the requested study scope.");
        }

        return null;
    }

    internal static IResult? ValidateStudyScope(
        IGxPScopeGuard scopeGuard,
        GxPCallerContext caller,
        ClinicalStudyId requestedStudy)
    {
        if (requestedStudy.IsEmpty || !scopeGuard.CanAccessStudy(caller, requestedStudy.ToString()))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Forbidden",
                detail: "Authenticated caller is not authorized for the requested study scope.");
        }

        return null;
    }

    internal static bool TryRequireChangeReason(
        HttpContext httpContext,
        out string reason,
        out IResult? error)
    {
        string? headerValue = httpContext.Request.Headers[ChangeReasonHeaderName].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(headerValue))
        {
            reason = string.Empty;
            error = TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "ASSURE.CHANGE_REASON_REQUIRED",
                detail: "The X-Change-Reason header is required for 21 CFR Part 11 audit compliance.");
            return false;
        }

        reason = headerValue.Trim();
        error = null;
        return true;
    }

    internal static bool TryRequireIdempotencyKey(
        HttpContext httpContext,
        out string idempotencyKey,
        out IResult? error)
    {
        string? headerValue = httpContext.Request.Headers[IdempotencyKeyHeaderName].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(headerValue))
        {
            idempotencyKey = string.Empty;
            error = TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "ASSURE.IDEMPOTENCY_KEY_REQUIRED",
                detail: "The Idempotency-Key header is required for mutating Assure commands.");
            return false;
        }

        idempotencyKey = headerValue.Trim();
        error = null;
        return true;
    }

    internal static async Task<IResult> ExecuteIdempotentAsync<TResponse>(
        AssureDbContext db,
        IGxPClock clock,
        GxPCallerContext caller,
        ClinicalStudyId studyKey,
        string endpointKey,
        string idempotencyKey,
        string changeReason,
        Func<CancellationToken, Task<TResponse>> executeCommand,
        CancellationToken cancellationToken)
    {
        AssureIdempotencyRecord? existing = await db.IdempotencyRecords.AsNoTracking()
            .SingleOrDefaultAsync(
                row => row.TenantId == caller.TenantId
                    && row.EndpointKey == endpointKey
                    && row.IdempotencyKey == idempotencyKey,
                cancellationToken)
            .ConfigureAwait(false);

        if (existing is not null)
        {
            return Results.Content(existing.ResponseBodyJson, "application/json", statusCode: existing.StatusCode);
        }

        TResponse response = await executeCommand(cancellationToken).ConfigureAwait(false);
        string bodyJson = JsonSerializer.Serialize(response, WireJson);
        DateTimeOffset nowUtc = clock.UtcNow;

        var record = new AssureIdempotencyRecord
        {
            Id = Guid.CreateVersion7(),
            TenantId = caller.TenantId,
            StudyKey = studyKey,
            EndpointKey = endpointKey,
            IdempotencyKey = idempotencyKey,
            StatusCode = StatusCodes.Status200OK,
            ResponseBodyJson = bodyJson,
            CreatedAt = nowUtc.UtcDateTime,
            CreatedBy = caller.ActorId.Trim(),
            ReasonForChange = changeReason,
            VersionIndex = 1,
        };

        await db.ExecuteGxPProductWriteAsync(async ct =>
        {
            bool alreadyRecorded = await db.IdempotencyRecords.AsNoTracking()
                .AnyAsync(
                    row => row.TenantId == caller.TenantId
                        && row.EndpointKey == endpointKey
                        && row.IdempotencyKey == idempotencyKey,
                    ct)
                .ConfigureAwait(false);
            if (!alreadyRecorded)
            {
                db.IdempotencyRecords.Add(record);
            }

            return record.Id;
        }, cancellationToken).ConfigureAwait(false);

        return TypedResults.Ok(response);
    }
}
