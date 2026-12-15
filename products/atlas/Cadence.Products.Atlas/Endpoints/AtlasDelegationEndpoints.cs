using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Products.Atlas.Contracts;
using Cadence.Products.Atlas.Delegation;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Cadence.Products.Atlas.Endpoints;

/// <summary>
/// Minimal API routes for Atlas Delegation of Authority (<c>/api/v1/atlas/delegation</c>) enforcing
/// study/site scope guards (<c>CanAccessStudy</c>/<c>CanAccessSite</c>), record-bound 21 CFR Part 11
/// <c>X-Sig-Token</c> verification, blinding denial, and clinical write-lock error mapping.
/// </summary>
public static class AtlasDelegationEndpoints
{
    /// <summary>
    /// Builds the canonical composite target action string for 21 CFR Part 11 <c>X-Sig-Token</c> binding on DoA mutations.
    /// </summary>
    public static string BuildDoaSignatureAction(
        string operation,
        ClinicalStudyId studyKey,
        ClinicalSiteId siteKey,
        string assigneeActorId,
        string capability,
        string? scopeKey) =>
        $"atlas.delegation.{operation.Trim().ToLowerInvariant()}:{studyKey.Value:D}:{siteKey.Value:D}:{assigneeActorId.Trim()}:{capability.Trim().ToLowerInvariant()}:{(scopeKey ?? string.Empty).Trim()}";

    internal static void MapAtlasDelegationRoutes(this RouteGroupBuilder atlas)
    {
        RouteGroupBuilder delegation = atlas.MapGroup("/delegation");
        delegation.MapPost("/grant", GrantDelegationAsync)
            .RequireGxPCapability("atlas.delegation.manage")
            .RequireGxPProductBoundSignature("atlas.delegation.grant", ResolveGrantSignatureAction)
            .Produces<DoaPropagationReceipt>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status423Locked);

        delegation.MapPost("/revoke", RevokeDelegationAsync)
            .RequireGxPCapability("atlas.delegation.manage")
            .RequireGxPProductBoundSignature("atlas.delegation.revoke", ResolveRevokeSignatureAction)
            .Produces<DoaPropagationReceipt>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status423Locked);

        delegation.MapGet("/studies/{studyKey:guid}/sites/{siteKey:guid}", ListDelegationsAsync)
            .RequireGxPCapability("atlas.delegation.read")
            .Produces<IReadOnlyList<DoaPropagationReceipt>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status403Forbidden);
    }

    private static string? ResolveGrantSignatureAction(EndpointFilterInvocationContext context)
    {
        DoaAssignmentRequest? request = context.Arguments.OfType<DoaAssignmentRequest>().FirstOrDefault();
        if (request is null
            || request.StudyKey.IsEmpty
            || request.SiteKey.IsEmpty
            || string.IsNullOrWhiteSpace(request.AssigneeActorId)
            || string.IsNullOrWhiteSpace(request.Capability))
        {
            return null;
        }

        return BuildDoaSignatureAction(
            "grant",
            request.StudyKey,
            request.SiteKey,
            request.AssigneeActorId,
            request.Capability,
            request.ScopeKey);
    }

    private static string? ResolveRevokeSignatureAction(EndpointFilterInvocationContext context)
    {
        DoaRevocationRequest? request = context.Arguments.OfType<DoaRevocationRequest>().FirstOrDefault();
        if (request is null
            || request.StudyKey.IsEmpty
            || request.SiteKey.IsEmpty
            || string.IsNullOrWhiteSpace(request.AssigneeActorId)
            || string.IsNullOrWhiteSpace(request.Capability))
        {
            return null;
        }

        return BuildDoaSignatureAction(
            "revoke",
            request.StudyKey,
            request.SiteKey,
            request.AssigneeActorId,
            request.Capability,
            request.ScopeKey);
    }

    private static async Task<IResult> GrantDelegationAsync(
        [FromBody] DoaAssignmentRequest request,
        [FromServices] IAtlasDelegationService delegationService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (AtlasDelegationService.IsForbiddenAllocateCapability(request.Capability))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "ATLAS.ALLOCATE_BLINDING_DENIED",
                detail: $"Atlas roles cannot grant or access blinding-protected capability '{request.Capability}'.");
        }

        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (!CanAccessStudyAndSite(scopeGuard, caller, request.StudyKey.Value, request.SiteKey.Value))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "ATLAS.SCOPE_DENIED",
                detail: "Caller does not hold scope for the target study or site.");
        }

        string verifiedSigner = GxPProductSignatures.ResolveVerifiedSignerDisplayName(httpContext, caller);
        string? signatureTokenId = GxPProductSignatures.ResolveVerifiedSignatureTokenId(httpContext);
        if (string.IsNullOrWhiteSpace(signatureTokenId))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "REAUTHENTICATION_REQUIRED",
                detail: "A verified single-use 21 CFR Part 11 X-Sig-Token is required for Delegation of Authority grant.");
        }

        DoaAssignmentRequest verifiedRequest = request with
        {
            SignerDisplayName = verifiedSigner,
            SignatureTokenId = signatureTokenId,
        };

        try
        {
            DoaPropagationReceipt receipt = await delegationService
                .GrantDelegationAsync(caller, verifiedRequest, cancellationToken)
                .ConfigureAwait(false);
            return TypedResults.Ok(receipt);
        }
        catch (AtlasClinicalScopeLockedException ex)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status423Locked,
                title: "ATLAS.CLINICAL_SCOPE_LOCKED",
                detail: ex.Message);
        }
        catch (KeyNotFoundException ex)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "ATLAS.SCOPE_NOT_FOUND",
                detail: ex.Message);
        }
        catch (UnauthorizedAccessException ex)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "ATLAS.DELEGATION_FORBIDDEN",
                detail: ex.Message);
        }
        catch (ArgumentException ex)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "ATLAS.INVALID_DELEGATION_REQUEST",
                detail: ex.Message);
        }
    }

    private static async Task<IResult> RevokeDelegationAsync(
        [FromBody] DoaRevocationRequest request,
        [FromServices] IAtlasDelegationService delegationService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (AtlasDelegationService.IsForbiddenAllocateCapability(request.Capability))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "ATLAS.ALLOCATE_BLINDING_DENIED",
                detail: $"Atlas roles cannot revoke or access blinding-protected capability '{request.Capability}'.");
        }

        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (!CanAccessStudyAndSite(scopeGuard, caller, request.StudyKey.Value, request.SiteKey.Value))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "ATLAS.SCOPE_DENIED",
                detail: "Caller does not hold scope for the target study or site.");
        }

        string verifiedSigner = GxPProductSignatures.ResolveVerifiedSignerDisplayName(httpContext, caller);
        string? signatureTokenId = GxPProductSignatures.ResolveVerifiedSignatureTokenId(httpContext);
        if (string.IsNullOrWhiteSpace(signatureTokenId))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "REAUTHENTICATION_REQUIRED",
                detail: "A verified single-use 21 CFR Part 11 X-Sig-Token is required for Delegation of Authority revocation.");
        }

        DoaRevocationRequest verifiedRequest = request with
        {
            SignerDisplayName = verifiedSigner,
            SignatureTokenId = signatureTokenId,
        };

        try
        {
            DoaPropagationReceipt receipt = await delegationService
                .RevokeDelegationAsync(caller, verifiedRequest, cancellationToken)
                .ConfigureAwait(false);
            return TypedResults.Ok(receipt);
        }
        catch (AtlasClinicalScopeLockedException ex)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status423Locked,
                title: "ATLAS.CLINICAL_SCOPE_LOCKED",
                detail: ex.Message);
        }
        catch (AtlasDoaGrantNotFoundException ex)
        {
            return TypedResults.Problem(
                statusCode: ex.AlreadyRevoked ? StatusCodes.Status409Conflict : StatusCodes.Status404NotFound,
                title: ex.AlreadyRevoked ? "ATLAS.DELEGATION_ALREADY_REVOKED" : "ATLAS.DELEGATION_NOT_FOUND",
                detail: ex.Message);
        }
        catch (UnauthorizedAccessException ex)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "ATLAS.DELEGATION_FORBIDDEN",
                detail: ex.Message);
        }
        catch (ArgumentException ex)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "ATLAS.INVALID_DELEGATION_REQUEST",
                detail: ex.Message);
        }
    }

    private static async Task<IResult> ListDelegationsAsync(
        Guid studyKey,
        Guid siteKey,
        [FromServices] IAtlasDelegationService delegationService,
        [FromServices] IGxPScopeGuard scopeGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (!CanAccessStudyAndSite(scopeGuard, caller, studyKey, siteKey))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "ATLAS.SCOPE_DENIED",
                detail: "Caller does not hold scope for the target study or site.");
        }

        IReadOnlyList<DoaPropagationReceipt> list = await delegationService
            .ListDelegationsAsync(caller.TenantId, new ClinicalStudyId(studyKey), new ClinicalSiteId(siteKey), cancellationToken)
            .ConfigureAwait(false);
        return TypedResults.Ok(list);
    }

    private static bool CanAccessStudyAndSite(IGxPScopeGuard scopeGuard, GxPCallerContext caller, Guid studyKey, Guid siteKey) =>
        scopeGuard.CanAccessStudy(caller, studyKey.ToString("D"))
        && scopeGuard.CanAccessSite(caller, siteKey.ToString("D"));
}
