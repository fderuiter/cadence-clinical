using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.References;
using Cadence.Kernel.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;
using Cadence.Security.Authentication;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Kernel.Api;

/// <summary>
/// Signed study withdrawal and authorized records-custodian retention retrieval endpoints (<c>CORE-FEAT-706</c>).
/// Study withdrawal requires a fresh, single-use 21 CFR Part 11 <c>X-Sig-Token</c> and <c>protocol.withdraw</c>
/// authority. Unauthorized callers receive zero restricted records, fields, counts, or identifiers.
/// </summary>
public static class KernelStudyWithdrawalEndpoints
{
    /// <summary>The semantic action a study withdrawal step-up token must carry (21 CFR Part 11).</summary>
    public const string WithdrawStudySemanticAction = "kernel.study.withdraw";

    internal static readonly Capability WithdrawStudyCapability = new("protocol.withdraw", VerbClass.Approve);

    /// <summary>The canonical concrete action path for withdrawing a study reference.</summary>
    public static string WithdrawStudyAction(string studyRef)
    {
        var trimmed = (studyRef ?? string.Empty).Trim();
        var canonical = NodeRef.TryParse(trimmed, out var parsed) && parsed.Kind == NodeKinds.Study
            ? NodeRef.For(StudyId.FromGuid(parsed.Id)).ToString()
            : trimmed;
        return $"{KernelApiEndpointRouteBuilderExtensions.RoutePrefix}/studies/{canonical}/withdraw";
    }

    internal static void MapRoutes(RouteGroupBuilder group)
    {
        group.MapPost("/studies/{studyRef}/withdraw", WithdrawStudyAsync)
            .WithName("KernelWithdrawStudy")
            .WithSummary("Records a 21 CFR Part 11 Withdrawn attestation bound to the study state and retires an active study under legal-hold retention (protocol.withdraw, CORE-FEAT-706).")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesKernelErrors(
            [
                .. KernelErrors.CommandPipeline,
                .. RaisesKernelErrorsAttribute.Of(typeof(Attest))!,
                KernelErrors.AlreadyExists,
                StudyErrors.StudyUnknown,
                StudyErrors.AlreadyWithdrawn,
                StudyErrors.AttestationRejected,
                StudyErrors.RetentionPolicyInvalid,
            ])
            .RequireElectronicSignature(
                WithdrawStudySemanticAction,
                ctx => WithdrawStudyAction(ctx.Request.RouteValues["studyRef"]?.ToString() ?? string.Empty));

        group.MapGet("/studies/{studyRef}/retention", GetStudyRetentionAsync)
            .WithName("KernelGetStudyRetention")
            .WithSummary("Retrieves retained study withdrawal and protocol version history for authorized records custodians under retention policy (protocol.withdraw, CORE-FEAT-706).")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    internal static async Task<Results<Ok<KernelStudyWithdrawalResponse>, ProblemHttpResult>> WithdrawStudyAsync(
        string studyRef,
        KernelWithdrawStudyRequest? request,
        HttpContext context,
        IStudyDirectory directory,
        IKernelCommandSender sender,
        IAuthorizationProbe probe,
        IKernelChangeReason changeReason,
        CancellationToken cancellationToken)
    {
        if (context.VerifiedSigToken() is not { } sigToken)
        {
            return TypedResults.Problem(
                title: "Electronic signature required",
                detail: "Supply a fresh, single-use X-Sig-Token step-up header bound to this study withdrawal.",
                statusCode: StatusCodes.Status401Unauthorized);
        }

        var reason = (changeReason.Read(context) ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(reason))
        {
            return KernelErrorEndpoints.Problem(KernelErrors.ReasonForChangeRequired);
        }

        var idempotencyKey = context.Request.Headers["Idempotency-Key"].FirstOrDefault()?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return KernelErrorEndpoints.Problem(KernelErrors.IdempotencyKeyRequired);
        }

        if (request?.Meaning is { Length: > 0 } rawMeaning
            && (!Enum.TryParse<AttestationMeaning>(rawMeaning, ignoreCase: true, out var parsedMeaning)
                || parsedMeaning != AttestationMeaning.Withdrawn))
        {
            return KernelErrorEndpoints.Problem(
                StudyErrors.AttestationRejected.WithMessage("Study withdrawal requires an attestation with meaning Withdrawn."));
        }

        var tenant = KernelRequestTenant.Get(context);
        if (context.RequestServices.GetService<ITenantEntitlementReader>() is { } entitlementReader)
        {
            var clock = context.RequestServices.GetService<IClock>() ?? SystemClock.Instance;
            var entitlements = await entitlementReader.GetEntitlementsAsync(tenant, clock.UtcNow, cancellationToken).ConfigureAwait(false);
            if (entitlements.IsReadOnly)
            {
                return KernelErrorEndpoints.Problem(KernelErrors.SubscriptionExpired);
            }
        }

        var resolved = await ResolveStudyEntryAsync(tenant, studyRef, directory, cancellationToken).ConfigureAwait(false);
        if (resolved.Problem is { } resolveProblem)
        {
            return resolveProblem;
        }

        var study = resolved.Study!;
        var studyNode = NodeRef.For(study.StudyId);
        var canWithdraw = await probe.CanIAsync(tenant, WithdrawStudyCapability, studyNode, cancellationToken).ConfigureAwait(false);
        if (!canWithdraw.Permitted)
        {
            return KernelErrorEndpoints.Problem(KernelErrors.AuthorizationDenied);
        }

        if (!study.IsActive || study.Status == StudyStatus.Withdrawn)
        {
            return KernelErrorEndpoints.Problem(StudyErrors.AlreadyWithdrawn);
        }

        var contentHash = StudyContentHash.Compute(
            study.StudyId,
            tenant,
            study.SponsorId,
            study.StudyCode,
            study.Title,
            study.Phase,
            study.Status,
            study.IsActive);

        var attestationId = request?.AttestationId is { } given && given != Guid.Empty
            ? AttestationId.FromGuid(given)
            : AttestationId.FromGuid(DeriveGuid(tenant, "withdraw-study-attest", idempotencyKey));

        var attestResult = await sender.SendAsync(
            new Attest(
                tenant,
                attestationId,
                AttestationMeaning.Withdrawn,
                new AttestationTarget(NodeKinds.Study, study.StudyId.Value, contentHash),
                new DateTimeOffset(sigToken.IssuedAt, TimeSpan.Zero),
                KernelLockEndpoints.StepUpMethod,
                $"{idempotencyKey}:attest",
                reason,
                Scope: studyNode),
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!attestResult.IsSuccess && attestResult.Error?.Code != KernelErrors.AlreadyExists.Code)
        {
            return KernelErrorEndpoints.Problem(attestResult.Error!);
        }

        var withdrawResult = await sender.SendAsync(
            new WithdrawStudy(
                tenant,
                study.StudyId,
                attestationId,
                idempotencyKey,
                reason,
                LegalHoldActive: request?.LegalHoldActive ?? true,
                RetentionPolicy: request?.RetentionPolicy,
                RetentionUntil: request?.RetentionUntil),
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!withdrawResult.IsSuccess)
        {
            return KernelErrorEndpoints.Problem(withdrawResult.Error!);
        }

        var state = withdrawResult.Value!;
        var updated = await directory.FindStudyAsync(tenant, study.StudyId, cancellationToken).ConfigureAwait(false);
        var versionIndex = updated?.VersionIndex ?? study.VersionIndex + 1;

        return TypedResults.Ok(new KernelStudyWithdrawalResponse(
            NodeRef.For(state.StudyId, versionIndex).ToString(),
            study.StudyCode,
            study.Title,
            state.Status.ToString(),
            state.IsActive,
            state.WithdrawnAt,
            state.WithdrawalReason,
            NodeRef.For(state.WithdrawalAttestationId).ToString(),
            state.LegalHoldActive,
            state.RetentionPolicy,
            state.RetentionUntil));
    }

    internal static async Task<Results<Ok<KernelStudyRetentionResponse>, ProblemHttpResult>> GetStudyRetentionAsync(
        string studyRef,
        HttpContext context,
        IStudyDirectory directory,
        IAuthorizationProbe probe,
        INodeVisibility visibility,
        ICurrentActor actor,
        CancellationToken cancellationToken)
    {
        var tenant = KernelRequestTenant.Get(context);
        var resolved = await ResolveStudyEntryAsync(tenant, studyRef, directory, cancellationToken).ConfigureAwait(false);
        if (resolved.Problem is { } resolveProblem)
        {
            return resolveProblem;
        }

        var study = resolved.Study!;
        var studyNode = NodeRef.For(study.StudyId);
        var canInspect = await probe.CanIAsync(tenant, WithdrawStudyCapability, studyNode, cancellationToken).ConfigureAwait(false);
        if (!canInspect.Permitted)
        {
            return GenericStudyNotFound();
        }

        var masks = await KernelReadMasking.MaskAsync(visibility, actor, tenant, [studyNode], cancellationToken).ConfigureAwait(false);
        if (masks.For(studyNode) is not null)
        {
            return GenericStudyNotFound();
        }

        IReadOnlyList<KernelRetainedProtocolVersionResponse> retainedVersions = [];
        if (context.RequestServices.GetService<IProtocolVersionReader>() is { } versionReader)
        {
            var versions = await versionReader.ListForStudyAsync(tenant, study.StudyId, cancellationToken).ConfigureAwait(false);
            retainedVersions =
            [
                .. versions.Select(v => new KernelRetainedProtocolVersionResponse(
                    NodeRef.For(v.Id).ToString(),
                    v.Number,
                    v.Status.ToString(),
                    v.ContentHash,
                    v.ApprovalAttestationId is { } aa ? NodeRef.For(aa).ToString() : null,
                    v.WithdrawalReason)),
            ];
        }

        return TypedResults.Ok(new KernelStudyRetentionResponse(
            NodeRef.For(study.StudyId, study.VersionIndex).ToString(),
            study.StudyCode,
            study.Title,
            study.Phase,
            study.Status.ToString(),
            study.IsActive,
            study.WithdrawnAt,
            study.WithdrawalReason,
            study.WithdrawalAttestationId is { } attId ? NodeRef.For(attId).ToString() : null,
            study.LegalHoldActive,
            study.RetentionPolicy,
            study.RetentionUntil,
            retainedVersions));
    }

    private static async Task<(StudyDirectoryEntry? Study, ProblemHttpResult? Problem)> ResolveStudyEntryAsync(
        TenantId tenant,
        string studyRef,
        IStudyDirectory directory,
        CancellationToken cancellationToken)
    {
        var trimmed = (studyRef ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return (null, KernelProblems.BadRequest("Invalid study reference", "Provide a study NodeRef or study code."));
        }

        if (trimmed.Contains(':', StringComparison.Ordinal))
        {
            if (!NodeRef.TryParse(trimmed, out var parsed) || parsed.Kind != NodeKinds.Study)
            {
                return (null, KernelProblems.BadRequest("Invalid NodeRef", $"'{studyRef}' is not a study NodeRef (study:<uuid>)."));
            }

            var byId = await directory.FindStudyAsync(tenant, StudyId.FromGuid(parsed.Id), cancellationToken).ConfigureAwait(false);
            return byId is null ? (null, GenericStudyNotFound()) : (byId, null);
        }

        var byCode = await directory.FindStudyByCodeAsync(tenant, trimmed, cancellationToken).ConfigureAwait(false);
        return byCode is null ? (null, GenericStudyNotFound()) : (byCode, null);
    }

    private static ProblemHttpResult GenericStudyNotFound() =>
        TypedResults.Problem(
            title: "Study not found",
            detail: "The requested study is not available in your current scope.",
            statusCode: StatusCodes.Status404NotFound);

    private static Guid DeriveGuid(TenantId tenant, string purpose, string idempotencyKey)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"cadence:kernel:study:{tenant}:{purpose}:{idempotencyKey}"));
        Span<byte> guidBytes = stackalloc byte[16];
        bytes.AsSpan(0, 16).CopyTo(guidBytes);
        guidBytes[6] = (byte)((guidBytes[6] & 0x0F) | 0x50);
        guidBytes[8] = (byte)((guidBytes[8] & 0x3F) | 0x80);
        return new Guid(guidBytes);
    }
}

/// <summary>Request body for <c>POST /api/v1/kernel/studies/{studyRef}/withdraw</c> (<c>CORE-FEAT-706</c>).</summary>
/// <param name="Meaning">Attestation meaning (defaults to <c>Withdrawn</c>).</param>
/// <param name="AttestationId">Optional caller-assigned attestation UUID; derived deterministically when omitted.</param>
/// <param name="LegalHoldActive">True to preserve the retired study under an active legal hold (defaults to <c>true</c>).</param>
/// <param name="RetentionPolicy">Optional regulatory retention policy identifier (defaults to <c>GCP-ICH-E6-25Y</c>).</param>
/// <param name="RetentionUntil">Optional UTC retention floor timestamp.</param>
public sealed record KernelWithdrawStudyRequest(
    string? Meaning = null,
    Guid? AttestationId = null,
    bool LegalHoldActive = true,
    string? RetentionPolicy = null,
    DateTimeOffset? RetentionUntil = null);

/// <summary>Response returned by <c>POST /api/v1/kernel/studies/{studyRef}/withdraw</c> (<c>CORE-FEAT-706</c>).</summary>
public sealed record KernelStudyWithdrawalResponse(
    string Ref,
    string Code,
    string Title,
    string Status,
    bool IsActive,
    DateTimeOffset WithdrawnAt,
    string WithdrawalReason,
    string WithdrawalAttestationRef,
    bool LegalHoldActive,
    string RetentionPolicy,
    DateTimeOffset? RetentionUntil);

/// <summary>Retained protocol version summary included in custodian retention reads (<c>CORE-FEAT-706</c>).</summary>
public sealed record KernelRetainedProtocolVersionResponse(
    string Ref,
    int Number,
    string Status,
    string? ContentHash,
    string? ApprovalAttestationRef,
    string? WithdrawalReason);

/// <summary>Response returned by <c>GET /api/v1/kernel/studies/{studyRef}/retention</c> (<c>CORE-FEAT-706</c>).</summary>
public sealed record KernelStudyRetentionResponse(
    string Ref,
    string Code,
    string Title,
    string Phase,
    string Status,
    bool IsActive,
    DateTimeOffset? WithdrawnAt,
    string? WithdrawalReason,
    string? WithdrawalAttestationRef,
    bool LegalHoldActive,
    string? RetentionPolicy,
    DateTimeOffset? RetentionUntil,
    IReadOnlyList<KernelRetainedProtocolVersionResponse> ProtocolVersions);
