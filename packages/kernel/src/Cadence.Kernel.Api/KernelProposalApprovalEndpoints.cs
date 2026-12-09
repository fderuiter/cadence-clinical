using System;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Intelligence;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Navigation;
using Cadence.Kernel.References;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;
using Cadence.Security.Authentication;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Cadence.Kernel.Api;

/// <summary>
/// Signed approval of a proposal (ADR-2489 §4.2, ADR-2635, 21 CFR 11.50/11.70/11.200): <c>POST
/// /proposals/{proposalRef}/approval</c>. The caller steps up with a fresh, single-use X-Sig-Token bound to this exact
/// route, states the meaning <c>Approved</c> and gives a reason for change. The kernel records an <c>Approved</c>
/// attestation by the signer over the proposal's content hash, then approves the proposal with it. Approval does not
/// execute the proposal (K-SIM-5); a person still runs each requested command under their own grants (K-AI-2).
/// </summary>
public static class KernelProposalApprovalEndpoints
{
    /// <summary>The semantic action a proposal approval step-up token must carry.</summary>
    public const string ApproveProposalSemanticAction = "kernel.proposal.approve";

    /// <summary>The concrete action path a proposal approval step-up token is bound to.</summary>
    public static string ApproveProposalAction(string proposalRef)
    {
        var canonical = KernelProposalEndpoints.ParseProposal(proposalRef) is { } id ? NodeRef.For(id).ToString() : proposalRef;
        return $"{KernelApiEndpointRouteBuilderExtensions.RoutePrefix}/proposals/{canonical}/approval";
    }

    /// <summary>Maps the signed approval route on the proposal group.</summary>
    internal static RouteGroupBuilder MapProposalApproval(this RouteGroupBuilder group)
    {
        group.MapPost("/proposals/{proposalRef}/approval", ApproveAsync)
            .WithName("KernelApproveProposal")
            .WithSummary("Records a 21 CFR Part 11 Approved attestation by the signer over the proposal's content hash and approves the open proposal (proposal.approve). Approval does not execute it.")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesKernelErrors([
                .. KernelErrors.CommandPipeline,
                .. RaisesKernelErrorsAttribute.Of(typeof(Attest))!,
                KernelErrors.NotFound,
                ProposalErrors.NotOpen,
                ProposalErrors.Expired,
                ProposalErrors.SelfApproval,
                ProposalErrors.AttestationRejected,
                TrustErrors.TargetContentChanged,
            ])
            .RequireElectronicSignature(
                ApproveProposalSemanticAction,
                ctx => ApproveProposalAction(ctx.Request.RouteValues["proposalRef"]?.ToString() ?? string.Empty));
        return group;
    }

    internal static async Task<Results<Ok<KernelProposalStateResponse>, ProblemHttpResult>> ApproveAsync(
        string proposalRef,
        KernelApproveProposalRequest? request,
        HttpContext context,
        IProposalReader reader,
        INodeVisibility visibility,
        ICurrentActor actor,
        IKernelCommandSender sender,
        IKernelChangeReason changeReason,
        IClock clock,
        CancellationToken cancellationToken)
    {
        if (context.VerifiedSigToken() is not { } sigToken)
        {
            return TypedResults.Problem(
                title: "Electronic signature required",
                detail: "Supply a fresh, single-use X-Sig-Token step-up header bound to this proposal approval.",
                statusCode: StatusCodes.Status401Unauthorized);
        }

        if (KernelProposalEndpoints.ParseProposal(proposalRef) is not { } id)
        {
            return KernelProposalEndpoints.ProposalRefInvalid(proposalRef);
        }

        var (idempotencyKey, reason, headerProblem) = KernelProtocolGovernanceEndpoints.ReadMutationHeaders(context, changeReason);
        if (headerProblem is not null)
        {
            return headerProblem;
        }

        if (RequestProblem(request) is { } requestProblem)
        {
            return requestProblem;
        }

        var tenant = KernelRequestTenant.Get(context);
        var now = clock.UtcNow;
        if (await reader.GetAsync(tenant, id, now, cancellationToken).ConfigureAwait(false) is not { } proposal)
        {
            return KernelProblems.NotFound(NodeRef.For(id));
        }

        var masks = await KernelProposalEndpoints.MaskProposalsAsync(visibility, actor, tenant, [proposal], cancellationToken).ConfigureAwait(false);
        if (masks.For(NodeRef.For(proposal.Id)) is { } mask)
        {
            return KernelProblems.NotVisible($"You may not see {NodeRef.For(proposal.Id)} ({mask}).");
        }

        // The signer signs what they reviewed: a hash other than the proposal's is refused before anything is recorded.
        if (!string.Equals(
                KernelProtocolGovernanceEndpoints.NormalizeSha256(request!.ExpectedContentHash!),
                proposal.ContentHash,
                StringComparison.Ordinal))
        {
            return KernelErrorEndpoints.Problem(TrustErrors.TargetContentChanged);
        }

        // Refuse what approval would refuse before a signature is recorded for it; the handler checks again.
        if (proposal.Status != ProposalStatus.Open)
        {
            return KernelErrorEndpoints.Problem(ProposalErrors.NotOpen);
        }

        var attestationId = request.AttestationId is { } given && given != Guid.Empty
            ? AttestationId.FromGuid(given)
            : AttestationId.FromGuid(KernelProtocolGovernanceEndpoints.DeriveGuid(tenant, "approve-proposal-attest", idempotencyKey));
        var attested = await sender.SendAsync(
            new Attest(
                tenant,
                attestationId,
                AttestationMeaning.Approved,
                new AttestationTarget(NodeKinds.Proposal, id.Value, proposal.ContentHash),
                new DateTimeOffset(sigToken.IssuedAt, TimeSpan.Zero),
                KernelLockEndpoints.StepUpMethod,
                $"{idempotencyKey}:attest",
                reason),
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!attested.IsSuccess && attested.Error?.Code != KernelErrors.AlreadyExists.Code)
        {
            return KernelErrorEndpoints.Problem(attested.Error!);
        }

        var approved = await sender.SendAsync(
            new ApproveProposal(tenant, id, attestationId, idempotencyKey, reason),
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return approved.Value is { } state
            ? TypedResults.Ok(KernelProposalStateResponse.From(state))
            : KernelErrorEndpoints.Problem(approved.Error!);
    }

    /// <summary>Why the request cannot be signed, or null: the signer states the meaning and the hash they reviewed.</summary>
    internal static ProblemHttpResult? RequestProblem(KernelApproveProposalRequest? request)
    {
        if (!Enum.TryParse<AttestationMeaning>(request?.Meaning?.Trim(), ignoreCase: true, out var meaning) || meaning != AttestationMeaning.Approved)
        {
            return KernelProblems.BadRequest(
                "Signature meaning required",
                "State the meaning of the signature: a proposal approval is signed with the meaning Approved (21 CFR 11.50).");
        }

        return string.IsNullOrWhiteSpace(request!.ExpectedContentHash)
            ? KernelProblems.BadRequest("Content hash required", "Give the content hash of the proposal you reviewed (expected_content_hash).")
            : null;
    }
}

/// <summary>A signed proposal approval.</summary>
/// <param name="Meaning">The meaning of the signature; must be <c>Approved</c> (21 CFR 11.50).</param>
/// <param name="ExpectedContentHash">The content hash the signer reviewed; it must be the proposal's.</param>
/// <param name="AttestationId">An optional attestation id; by default it is derived from the idempotency key.</param>
public sealed record KernelApproveProposalRequest(string? Meaning, string? ExpectedContentHash, Guid? AttestationId = null);
