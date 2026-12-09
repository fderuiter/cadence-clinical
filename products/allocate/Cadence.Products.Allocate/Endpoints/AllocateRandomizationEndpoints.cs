using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Security;
using Cadence.Products.Allocate.Contracts;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Cadence.Products.Allocate.Endpoints;

public static partial class AllocateEndpoints
{
    private sealed record ApproveSchemeHttpRequest(string? ReasonForChange = null);

    private static void MapRandomizationEndpoints(RouteGroupBuilder group)
    {
        RouteGroupBuilder randomization = group.MapGroup("/randomization/schemes");

        randomization.MapPost("", DraftRandomizationSchemeAsync)
            .WithName("AllocateDraftRandomizationScheme")
            .RequireGxPCapability("allocate.randomization.write")
            .Produces<RandomizationSchemeResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        randomization.MapPost("/{schemeId:guid}/approve", ApproveRandomizationSchemeAsync)
            .WithName("AllocateApproveRandomizationScheme")
            .RequireGxPCapability("allocate.randomization.approve")
            .RequireGxPProductSignature(
                "allocate.randomization.approve",
                ctx => $"/api/v1/allocate/randomization/schemes/{ctx.Request.RouteValues["schemeId"]}/approve")
            .Produces<RandomizationSchemeResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        randomization.MapGet("", ListRandomizationSchemesAsync)
            .WithName("AllocateListRandomizationSchemes")
            .RequireGxPCapability("allocate.randomization.read")
            .Produces<IReadOnlyList<RandomizationSchemeResponse>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapGet("/randomization/allocations", ListGovernedBlindedAllocationsAsync)
            .WithName("AllocateListBlindedAllocations")
            .RequireGxPCapability("allocate.randomization.read")
            .Produces<IReadOnlyList<RandomizationResponse>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapPost("/subjects/{subjectId}/randomize", RandomizeSubjectV2Async)
            .WithName("AllocateRandomizeSubject")
            .RequireGxPCapability("allocate.randomization.write")
            .RequireGxPProductSignature(
                "allocate.randomization.subject",
                ctx => $"/api/v1/allocate/subjects/{ctx.Request.RouteValues["subjectId"]}/randomize")
            .Produces<RandomizationResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static async Task<IResult> DraftRandomizationSchemeAsync(
        [FromBody] RandomizationSchemeDraftRequest request,
        IAllocateSchemeGovernanceService service,
        IGxPScopeGuard scope,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scope.ResolveCaller(context);
        string? headerReason = context.Request.Headers["X-Change-Reason"].FirstOrDefault();
        Result<RandomizationSchemeResponse> result = await service
            .DraftSchemeAsync(caller, request, headerReason, cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess
            ? TypedResults.Created($"/api/v1/allocate/randomization/schemes/{result.Value!.Id}", result.Value)
            : ToGovernanceProblem(result.Error!);
    }

    private static async Task<IResult> ApproveRandomizationSchemeAsync(
        [FromRoute] Guid schemeId,
        [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] ApproveSchemeHttpRequest? body,
        IAllocateSchemeGovernanceService service,
        IGxPScopeGuard scope,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scope.ResolveCaller(context);
        string reason = !string.IsNullOrWhiteSpace(body?.ReasonForChange)
            ? body.ReasonForChange
            : context.Request.Headers["X-Change-Reason"].FirstOrDefault() ?? "Approve randomization scheme";

        Result<RandomizationSchemeResponse> result = await service
            .ApproveSchemeAsync(caller, schemeId, reason, cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess ? TypedResults.Ok(result.Value) : ToGovernanceProblem(result.Error!);
    }

    private static async Task<IResult> ListRandomizationSchemesAsync(
        [FromQuery(Name = "study_code")] string? studyCode,
        [FromQuery(Name = "study_id")] string? studyId,
        IAllocateSchemeGovernanceService service,
        IGxPScopeGuard scope,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scope.ResolveCaller(context);
        string? effectiveStudy = string.IsNullOrWhiteSpace(studyCode) ? studyId : studyCode;
        Result<IReadOnlyList<RandomizationSchemeResponse>> result = await service
            .ListSchemesAsync(caller, effectiveStudy, cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess ? TypedResults.Ok(result.Value) : ToGovernanceProblem(result.Error!);
    }

    private static async Task<IResult> ListGovernedBlindedAllocationsAsync(
        [FromQuery(Name = "study_code")] string? studyCode,
        [FromQuery(Name = "study_id")] string? studyId,
        IAllocateSchemeGovernanceService service,
        IGxPScopeGuard scope,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scope.ResolveCaller(context);
        string effectiveStudy = string.IsNullOrWhiteSpace(studyCode) ? (studyId ?? string.Empty) : studyCode;
        Result<IReadOnlyList<RandomizationResponse>> result = await service
            .ListBlindedAllocationsAsync(caller, effectiveStudy, cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess ? TypedResults.Ok(result.Value) : ToGovernanceProblem(result.Error!);
    }

    private static async Task<IResult> RandomizeSubjectV2Async(
        [FromRoute] string subjectId,
        [FromBody] RandomizeSubjectRequest request,
        [FromQuery(Name = "study_code")] string? studyCode,
        [FromQuery(Name = "study_id")] string? studyId,
        IAllocateSchemeGovernanceService service,
        IGxPScopeGuard scope,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scope.ResolveCaller(context);
        string? effectiveStudy = request.StudyCode ?? (string.IsNullOrWhiteSpace(studyCode) ? studyId : studyCode);
        RandomizeSubjectRequest effectiveRequest = effectiveStudy == request.StudyCode
            ? request
            : request with { StudyCode = effectiveStudy };
        string reason = context.Request.Headers["X-Change-Reason"].FirstOrDefault()
            ?? request.ReasonForChange
            ?? "Randomize enrolled participant";

        Result<RandomizationResponse> result = await service
            .RandomizeAsync(caller, subjectId, effectiveRequest, reason, cancellationToken)
            .ConfigureAwait(false);

        return result.IsSuccess ? TypedResults.Ok(result.Value) : ToGovernanceProblem(result.Error!);
    }

    private static IResult ToGovernanceProblem(DomainError error)
    {
        int status = error.Type switch
        {
            ErrorType.Forbidden => StatusCodes.Status403Forbidden,
            ErrorType.NotFound => StatusCodes.Status404NotFound,
            ErrorType.Conflict => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest,
        };
        return TypedResults.Problem(statusCode: status, title: error.Code, detail: error.Description);
    }
}
