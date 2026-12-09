using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Trust;
using Cadence.Modules.Intelligence.Application;
using Cadence.Modules.Intelligence.Domain;
using Cadence.Security.Authentication;
using Cadence.Security.DependencyInjection;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Cadence.Modules.Intelligence.Endpoints;

/// <summary>
/// Qualifying a task configuration version is a 21 CFR Part 11 electronic signature (ADR-2631, 11.50, 11.70, 11.200):
/// the route needs a fresh, single-use step-up token from the gateway (<c>X-Sig-Token</c>) bound to
/// <see cref="QualifySemanticAction"/> and to this version's <see cref="QualifyAction"/>, an explicit signature meaning
/// of <c>Approved</c> in the body (separate from the <c>X-Change-Reason</c> header), and a stored evaluation run this
/// server executed. It then records the kernel <c>Attest</c> over target kind <c>task_configuration</c> and the
/// version's content hash, dated by the token's re-authentication, and sends <c>QualifyTaskConfiguration</c> on that
/// attestation. Both go through the kernel command pipeline, so both are on the audit chain with actor, reason and time.
/// </summary>
public static class QualificationSigningEndpoints
{
    /// <summary>The module's route prefix.</summary>
    public const string RoutePrefix = "/api/v1/ai";

    /// <summary>The semantic action a qualification's step-up token must carry.</summary>
    public const string QualifySemanticAction = "intelligence.task_configuration.qualify";

    /// <summary>
    /// How the signer re-authenticated, recorded on the attestation: the gateway's step-up token (contract v3), issued
    /// only after the signer re-entered their password (and one-time code where the realm requires one).
    /// </summary>
    public const string StepUpMethod = "gateway-step-up:v3";

    /// <summary>The header carrying a command's idempotency key (K-TX-3).</summary>
    public const string IdempotencyKeyHeader = "Idempotency-Key";

    /// <summary>Maps the signed qualification route.</summary>
    public static IEndpointRouteBuilder MapQualificationSigningEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var signing = app.MapGroup(RoutePrefix)
            .RequireSignedInCaller("Qualifying is an electronic signature after a step-up re-authentication; the kernel authorizes the attestation and task_configuration.qualify (Approve, people only) against the caller's grants.")
            .AddEndpointFilter<KernelTenantFilter>()
            .WithTags("AI agents");

        signing.MapPost("/tasks/{key}/versions/{version:int}/qualification", QualifyAsync)
            .WithName("AiQualifyTask")
            .WithSummary("Signs an Approved attestation over a task configuration version with an X-Sig-Token step-up token and qualifies it on a server-executed, accepted evaluation run (task_configuration.qualify, ADR-2631).")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesKernelErrors([
                .. KernelErrors.CommandPipeline,
                .. RaisesKernelErrorsAttribute.Of(typeof(Attest))!,
                .. RaisesKernelErrorsAttribute.Of(typeof(QualifyTaskConfiguration))!,
            ])
            .RequireElectronicSignature(QualifySemanticAction, QualifyActionFor);

        return app;
    }

    /// <summary>The concrete action a qualification's token is bound to, so a token for one version cannot sign another.</summary>
    public static string QualifyAction(string key, int version) =>
        $"{RoutePrefix}/tasks/{key}/versions/{version}/qualification";

    internal static async Task<Results<Ok<QualificationSignatureResponse>, ProblemHttpResult>> QualifyAsync(
        string key,
        int version,
        QualificationRequest? request,
        HttpContext context,
        IKernelCommandSender sender,
        IKernelChangeReason changeReason,
        ITaskConfigurationCatalog catalog,
        IEvaluationRuns runs,
        CancellationToken cancellationToken)
    {
        // The filter verified and spent the token; its issue time is when the signer re-authenticated.
        if (context.VerifiedSigToken() is not { } token)
        {
            return TypedResults.Problem(
                title: "Re-authentication required",
                detail: SigTokenVerifier.ReauthenticationRequired,
                statusCode: StatusCodes.Status401Unauthorized);
        }

        var result = await SignAndQualifyAsync(
            new QualificationSignature(
                KernelRequestTenant.Get(context),
                key,
                version,
                request?.ConfigurationHash,
                request?.EvaluationRunId,
                request?.Meaning,
                context.Request.Headers[IdempotencyKeyHeader].ToString(),
                changeReason.Read(context),
                new DateTimeOffset(token.IssuedAt, TimeSpan.Zero)),
            sender,
            catalog,
            runs,
            cancellationToken).ConfigureAwait(false);
        return result.Value is { } signed ? TypedResults.Ok(signed) : KernelErrorEndpoints.Problem(result.Error!);
    }

    /// <summary>
    /// Records the signer's <c>Approved</c> attestation over the version and qualifies it on the named run, after checking
    /// what can be checked before a signature is recorded: the idempotency key, the reason for change, the explicit
    /// meaning, the version and its content hash, and that the run was executed by this server, still verifies and was
    /// accepted. The qualification command checks all of it again inside its transaction.
    /// </summary>
    internal static async Task<CommandResult<QualificationSignatureResponse>> SignAndQualifyAsync(
        QualificationSignature signature,
        IKernelCommandSender sender,
        ITaskConfigurationCatalog catalog,
        IEvaluationRuns runs,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(signature.IdempotencyKey))
        {
            return KernelErrors.IdempotencyKeyRequired;
        }

        if (string.IsNullOrWhiteSpace(signature.ReasonForChange))
        {
            return KernelErrors.ReasonForChangeRequired;
        }

        if (!Enum.TryParse<AttestationMeaning>(signature.Meaning, ignoreCase: true, out var meaning)
            || !Enum.IsDefined(meaning)
            || meaning != AttestationMeaning.Approved)
        {
            return IntelligenceErrors.AttestationRejected.WithMessage(
                "Qualification is signed with the meaning Approved. Name it in the request ('meaning': 'approved'); the reason for change is not the signature's meaning.");
        }

        if (string.IsNullOrWhiteSpace(signature.ConfigurationHash) || signature.EvaluationRunId is not { } runId || runId == Guid.Empty)
        {
            return KernelErrors.CommandInvalid.WithMessage("Name the configuration's content_hash as you read it and the evaluation_run_id the qualification rests on.");
        }

        if (catalog.Find(signature.TaskKey, signature.TaskVersion) is not { } configuration)
        {
            return IntelligenceErrors.TaskUnknown;
        }

        if (!string.Equals(configuration.ContentHash, signature.ConfigurationHash.Trim(), StringComparison.Ordinal))
        {
            return IntelligenceErrors.ConfigurationChanged;
        }

        if (configuration.QualificationGaps() is { Length: > 0 } gaps)
        {
            return IntelligenceErrors.ConfigurationNotQualifiable.WithMessage(string.Join(" ", gaps));
        }

        // Nothing is signed for a run that could not back the qualification.
        if (await runs.FindAsync(signature.Tenant, runId, cancellationToken).ConfigureAwait(false) is not { } run)
        {
            return IntelligenceErrors.EvaluationRunNotFound.WithMessage($"No evaluation run {runId} is stored here. Run the evaluation on the server before qualifying on it.");
        }

        if (run.WhyNotQualifyingEvidence(configuration) is { } refusal)
        {
            return (refusal.Imported ? IntelligenceErrors.EvaluationRunImported : IntelligenceErrors.EvaluationRunIntegrity).WithMessage(refusal.Reason);
        }

        if (!run.Accepted)
        {
            return IntelligenceErrors.EvaluationNotAccepted.WithMessage($"Evaluation run {run.RunId} did not meet the acceptance criteria.");
        }

        var attestationId = AttestationId.FromGuid(AttestationGuid(signature.Tenant, signature.IdempotencyKey));
        var attested = await sender.SendAsync(
            new Attest(
                signature.Tenant,
                attestationId,
                AttestationMeaning.Approved,
                new AttestationTarget(
                    TaskConfigurationAttestationCheck.TargetKind,
                    TaskConfiguration.AttestationTargetId(configuration.Key, configuration.Version),
                    configuration.ContentHash),
                signature.AuthenticatedAt,
                StepUpMethod,
                $"{signature.IdempotencyKey}:attest",
                signature.ReasonForChange),
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!attested.IsSuccess && attested.Error?.Code != KernelErrors.AlreadyExists.Code)
        {
            return attested.Error!;
        }

        var qualified = await sender.SendAsync(
            new QualifyTaskConfiguration(
                signature.Tenant,
                configuration.Ref,
                runId,
                attestationId,
                signature.IdempotencyKey,
                signature.ReasonForChange),
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return qualified.Value is { } state
            ? CommandResult<QualificationSignatureResponse>.Success(QualificationSignatureResponse.From(state, attestationId, runId))
            : qualified.Error!;
    }

    /// <summary>The attestation id one signed qualification request records, derived so a retry signs nothing twice.</summary>
    internal static Guid AttestationGuid(TenantId tenant, string idempotencyKey)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"intelligence.TaskConfiguration.qualify:{tenant.Value:D}:{idempotencyKey}"));
        return new Guid(hash.AsSpan(0, 16));
    }

    private static string QualifyActionFor(HttpContext context) =>
        context.Request.RouteValues["key"]?.ToString() is { Length: > 0 } key
        && int.TryParse(context.Request.RouteValues["version"]?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var version)
            ? QualifyAction(key, version)
            : string.Empty;
}

/// <summary>A signed qualification request, after the step-up token was verified.</summary>
/// <param name="Tenant">The caller's tenant.</param>
/// <param name="TaskKey">The task.</param>
/// <param name="TaskVersion">The version qualified.</param>
/// <param name="ConfigurationHash">The content hash the signer read.</param>
/// <param name="EvaluationRunId">The server-executed run the qualification rests on.</param>
/// <param name="Meaning">The signature's meaning as the signer named it; only <c>Approved</c> qualifies.</param>
/// <param name="IdempotencyKey">The request's idempotency key.</param>
/// <param name="ReasonForChange">The verified reason for change.</param>
/// <param name="AuthenticatedAt">When the signer re-authenticated: the step-up token's issue time.</param>
internal sealed record QualificationSignature(
    TenantId Tenant,
    string TaskKey,
    int TaskVersion,
    string? ConfigurationHash,
    Guid? EvaluationRunId,
    string? Meaning,
    string IdempotencyKey,
    string? ReasonForChange,
    DateTimeOffset AuthenticatedAt);

/// <summary>A qualification to sign: the content hash read, the server-executed evaluation run and the signature's meaning.</summary>
/// <param name="ConfigurationHash">The content hash of the version being qualified, as the signer read it.</param>
/// <param name="EvaluationRunId">The stored, server-executed evaluation run it rests on.</param>
/// <param name="Meaning">The signature's meaning; must be <c>approved</c>. Required, and separate from the reason for change.</param>
public sealed record QualificationRequest(string? ConfigurationHash, Guid? EvaluationRunId, string? Meaning);

/// <summary>A configuration version's qualification and the signature it rests on.</summary>
/// <param name="TaskKey">The task.</param>
/// <param name="TaskVersion">The version.</param>
/// <param name="ConfigurationHash">The content hash qualified and signed.</param>
/// <param name="Status">Qualified.</param>
/// <param name="RiskClass">The risk class.</param>
/// <param name="VersionIndex">The qualification record's version.</param>
/// <param name="AttestationId">The signer's Approved attestation.</param>
/// <param name="Meaning">The signature's meaning.</param>
/// <param name="EvaluationRunId">The evaluation run it rests on.</param>
public sealed record QualificationSignatureResponse(
    string TaskKey,
    int TaskVersion,
    string ConfigurationHash,
    string Status,
    string RiskClass,
    long VersionIndex,
    Guid AttestationId,
    string Meaning,
    Guid EvaluationRunId)
{
    internal static QualificationSignatureResponse From(TaskQualificationState s, AttestationId attestation, Guid runId) =>
        new(s.TaskKey, s.TaskVersion, s.ConfigurationHash, s.Status.ToString(), s.RiskClass.ToString(), s.VersionIndex, attestation.Value, nameof(AttestationMeaning.Approved), runId);
}
