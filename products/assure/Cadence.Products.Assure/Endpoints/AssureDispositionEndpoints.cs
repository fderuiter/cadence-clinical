using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Products.Assure.Contracts;
using Cadence.Products.Assure.Persistence;
using Cadence.Products.Assure.Quality;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Cadence.Products.Assure.Endpoints;

internal static class AssureDispositionEndpoints
{
    internal static RouteGroupBuilder MapAssureDispositionEndpoints(this RouteGroupBuilder group)
    {
        group.MapPost("/release-dispositions", RecordDispositionAsync)
            .WithName("AssureRecordReleaseDisposition")
            .RequireGxPCapability("assure.disposition.write")
            .RequireGxPProductSignature("ATTEST_RELEASE_DISPOSITION", static http => http.Request.Path.Value ?? "/api/v1/assure/release-dispositions")
            .Produces<ReleaseDispositionSummary>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status423Locked);

        group.MapGet("/release-dispositions", ListDispositionsAsync)
            .WithName("AssureListReleaseDispositions")
            .RequireGxPCapability("assure.disposition.read")
            .Produces<IReadOnlyList<ReleaseDispositionSummary>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        return group;
    }

    private static async Task<IResult> RecordDispositionAsync(
        [FromBody] ReleaseDispositionRequest request,
        [FromServices] IAssureReleaseDispositionService dispositionService,
        [FromServices] AssureDbContext db,
        [FromServices] IGxPClock clock,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (AssureEndpointGuards.ValidateTenantAndStudyScope(scopeGuard, caller, request.TenantKey, request.StudyKey) is { } scopeError)
        {
            return scopeError;
        }

        if (!AssureEndpointGuards.TryRequireChangeReason(httpContext, out string changeReason, out IResult? reasonError))
        {
            return reasonError!;
        }

        if (!AssureEndpointGuards.TryRequireIdempotencyKey(httpContext, out string idempotencyKey, out IResult? idemError))
        {
            return idemError!;
        }

        string verifiedSignerDisplayName = GxPProductSignatures.ResolveVerifiedSignerDisplayName(httpContext, caller);
        string? signatureTokenId = GxPProductSignatures.ResolveVerifiedSignatureTokenId(httpContext);
        try
        {
            ReleaseDispositionRequest effective = request with { ReasonForChange = changeReason };
            return await AssureEndpointGuards.ExecuteIdempotentAsync(
                db, clock, caller, request.StudyKey, "POST:/release-dispositions", idempotencyKey, changeReason,
                ct => dispositionService.RecordDispositionAsync(caller, effective, verifiedSignerDisplayName, signatureTokenId, ct),
                cancellationToken).ConfigureAwait(false);
        }
        catch (StudyLockActiveException ex)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status423Locked, title: ex.ErrorCode, detail: ex.Message);
        }
        catch (ArgumentException ex)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, title: "ASSURE.INVALID_DISPOSITION", detail: ex.Message);
        }
    }

    private static async Task<IResult> ListDispositionsAsync(
        [FromQuery] Guid studyKey,
        [FromServices] IAssureReleaseDispositionService dispositionService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        var studyId = new ClinicalStudyId(studyKey);
        if (AssureEndpointGuards.ValidateStudyScope(scopeGuard, caller, studyId) is { } scopeError)
        {
            return scopeError;
        }

        IReadOnlyList<ReleaseDispositionSummary> dispositions = await dispositionService
            .ListDispositionsAsync(caller.TenantId, studyId, cancellationToken)
            .ConfigureAwait(false);
        return TypedResults.Ok(dispositions);
    }
}
