using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Clinical;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Modules;
using Cadence.Kernel.References;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Cadence.Kernel.Api;

/// <summary>
/// Observation reads and writes (spec §8.1, ADR-2620). Every write is a kernel command sent through
/// <see cref="IKernelCommandSender"/>: the reason comes from the signed identity, the idempotency key from the
/// <c>Idempotency-Key</c> header, and the tenant from <see cref="KernelTenantFilter"/>.
/// </summary>
public static class KernelObservationEndpoints
{
    /// <summary>The header carrying the command's idempotency key (K-TX-3).</summary>
    public const string IdempotencyKeyHeader = "Idempotency-Key";

    /// <summary>Maps <c>/observations</c> on the kernel group.</summary>
    public static RouteGroupBuilder MapKernelObservations(this RouteGroupBuilder kernel)
    {
        ArgumentNullException.ThrowIfNull(kernel);
        var group = kernel.MapGroup("/observations").AddEndpointFilter<KernelTenantFilter>().WithTags("Kernel observations");

        group.MapGet("/{observationRef}", GetAsync)
            .WithName("KernelGetObservation")
            .WithSummary("An observation with its revisions, the locks covering it, the assertions about it and its kernel audit entries.")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost(string.Empty, RecordAsync)
            .WithName("KernelRecordObservation")
            .WithSummary("Records an observation for the participant of an enrollment (observation.record).")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesKernelCommand<RecordObservation>();

        group.MapPost("/{observationRef}/corrections", CorrectAsync)
            .WithName("KernelCorrectObservation")
            .WithSummary("Corrects an observation's value with the signed reason for change (observation.correct).")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesKernelCommand<CorrectObservation>();

        group.MapPost("/{observationRef}/verifications", VerifyAsync)
            .WithName("KernelVerifyObservation")
            .WithSummary("Verifies the current revision of an observation against source with the signed reason for change (observation.verify).")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesKernelCommand<VerifyObservation>();

        group.MapPost("/{observationRef}/reviews", ReviewAsync)
            .WithName("KernelReviewObservation")
            .WithSummary("Records medical or source data review of the current revision of an observation with the signed reason for change (observation.review).")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesKernelCommand<ReviewObservation>();

        var assertions = kernel.MapGroup("/assertions").AddEndpointFilter<KernelTenantFilter>().WithTags("Kernel observations");
        assertions.MapPost("/{assertionRef}/retraction", RetractAssertionAsync)
            .WithName("KernelRetractAssertion")
            .WithSummary("Retracts a verification, review, answer or query assertion with the signed reason for change (assertion.retract).")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesKernelCommand<RetractAssertion>();

        KernelObservationHierarchyEndpoints.Map(kernel, group);
        return kernel;
    }

    internal static async Task<Results<Ok<KernelObservationResponse>, ProblemHttpResult>> GetAsync(
        string observationRef,
        HttpContext context,
        IObservationRecords observations,
        INodeVisibility visibility,
        ICurrentActor actor,
        CancellationToken cancellationToken)
    {
        if (!TryParseObservationRef(observationRef, out var observation, out var asOfRevision))
        {
            return ObservationRefInvalid(observationRef);
        }

        var (projected, error) = await LoadAuthorizedObservationAsync(
            KernelRequestTenant.Get(context),
            observation,
            asOfRevision,
            observations,
            visibility,
            actor,
            cancellationToken).ConfigureAwait(false);
        return projected is not null ? TypedResults.Ok(KernelObservationResponse.From(projected)) : error!;
    }

    internal static async Task<Results<Created<KernelObservationStateResponse>, ProblemHttpResult>> RecordAsync(
        KernelRecordObservationRequest request,
        HttpContext context,
        IKernelCommandSender sender,
        IKernelChangeReason changeReason,
        CancellationToken cancellationToken)
    {
        if (request is null
            || !NodeRef.TryParse(request.EnrollmentRef, out var enrollment) || enrollment.Kind != NodeKinds.Enrollment
            || !TryParseConcept(request.Concept, out var concept))
        {
            return KernelProblems.BadRequest(
                "Invalid observation", "Name the enrollment as an enrollment NodeRef and the concept as <concept id>@<version>.");
        }

        if (!TryParseOptionalObservationLinks(
            request.EncounterRef,
            request.ParentGroupRef,
            request.ParticipantRef,
            out var encounterId,
            out var parentGroupId,
            out var submittedParticipantId,
            out var linkError))
        {
            return linkError!;
        }

        var observation = request.ObservationId is { } given ? ObservationId.FromGuid(given) : ObservationId.New();
        var result = await sender.SendAsync(
            new RecordObservation(
                KernelRequestTenant.Get(context),
                observation,
                EnrollmentId.FromGuid(enrollment.Id),
                concept,
                request.Value!,
                request.ObservedAt,
                IdempotencyKey(context),
                changeReason.Read(context) ?? string.Empty,
                request.ObservedTimeZone,
                encounterId,
                parentGroupId,
                submittedParticipantId),
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.Value is { } state
            ? TypedResults.Created($"{KernelApiEndpointRouteBuilderExtensions.RoutePrefix}/observations/{NodeRef.For(state.ObservationId)}", KernelObservationStateResponse.From(state))
            : Problem(result.Error!);
    }

    internal static async Task<Results<Ok<KernelObservationStateResponse>, ProblemHttpResult>> CorrectAsync(
        string observationRef,
        KernelCorrectObservationRequest request,
        HttpContext context,
        IKernelCommandSender sender,
        IKernelChangeReason changeReason,
        CancellationToken cancellationToken)
    {
        if (ParseObservation(observationRef) is not { } observation)
        {
            return ObservationRefInvalid(observationRef);
        }

        if (request is null || !NodeRef.TryParse(request.EnrollmentRef, out var enrollment) || enrollment.Kind != NodeKinds.Enrollment)
        {
            return KernelProblems.BadRequest("Invalid correction", "Name the observation's enrollment as an enrollment NodeRef.");
        }

        var result = await sender.SendAsync(
            new CorrectObservation(
                KernelRequestTenant.Get(context),
                observation,
                EnrollmentId.FromGuid(enrollment.Id),
                request.Value!,
                request.ExpectedVersion,
                IdempotencyKey(context),
                changeReason.Read(context) ?? string.Empty),
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.Value is { } state ? TypedResults.Ok(KernelObservationStateResponse.From(state)) : Problem(result.Error!);
    }

    internal static async Task<Results<Created<KernelAssertionStateResponse>, ProblemHttpResult>> VerifyAsync(
        string observationRef,
        KernelVerifyObservationRequest request,
        HttpContext context,
        IKernelCommandSender sender,
        IKernelChangeReason changeReason,
        CancellationToken cancellationToken)
    {
        if (ParseObservation(observationRef) is not { } observation)
        {
            return ObservationRefInvalid(observationRef);
        }

        if (request is null
            || !NodeRef.TryParse(request.EnrollmentRef, out var enrollment)
            || enrollment.Kind != NodeKinds.Enrollment
            || request.Revision < 1)
        {
            return KernelProblems.BadRequest(
                "Invalid verification",
                "Name the observation's enrollment as an enrollment NodeRef and the revision verified (from 1).");
        }

        var assertion = request.AssertionId is { } given && given != Guid.Empty ? AssertionId.FromGuid(given) : AssertionId.New();
        var result = await sender.SendAsync(
            new VerifyObservation(
                KernelRequestTenant.Get(context),
                assertion,
                EnrollmentId.FromGuid(enrollment.Id),
                observation,
                request.Revision,
                IdempotencyKey(context),
                changeReason.Read(context) ?? string.Empty),
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.Value is { } state
            ? TypedResults.Created(
                $"{KernelApiEndpointRouteBuilderExtensions.RoutePrefix}/observations/{NodeRef.For(observation)}",
                KernelAssertionStateResponse.From(state))
            : Problem(result.Error!);
    }

    internal static async Task<Results<Created<KernelAssertionStateResponse>, ProblemHttpResult>> ReviewAsync(
        string observationRef,
        KernelReviewObservationRequest request,
        HttpContext context,
        IKernelCommandSender sender,
        IKernelChangeReason changeReason,
        CancellationToken cancellationToken)
    {
        if (ParseObservation(observationRef) is not { } observation)
        {
            return ObservationRefInvalid(observationRef);
        }

        if (request is null
            || !NodeRef.TryParse(request.EnrollmentRef, out var enrollment)
            || enrollment.Kind != NodeKinds.Enrollment
            || request.Revision < 1)
        {
            return KernelProblems.BadRequest(
                "Invalid review",
                "Name the observation's enrollment as an enrollment NodeRef and the revision reviewed (from 1).");
        }

        var assertion = request.AssertionId is { } given && given != Guid.Empty ? AssertionId.FromGuid(given) : AssertionId.New();
        var result = await sender.SendAsync(
            new ReviewObservation(
                KernelRequestTenant.Get(context),
                assertion,
                EnrollmentId.FromGuid(enrollment.Id),
                observation,
                request.Revision,
                IdempotencyKey(context),
                changeReason.Read(context) ?? string.Empty),
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.Value is { } state
            ? TypedResults.Created(
                $"{KernelApiEndpointRouteBuilderExtensions.RoutePrefix}/observations/{NodeRef.For(observation)}",
                KernelAssertionStateResponse.From(state))
            : Problem(result.Error!);
    }

    internal static async Task<Results<Ok<KernelAssertionStateResponse>, ProblemHttpResult>> RetractAssertionAsync(
        string assertionRef,
        KernelRetractAssertionRequest request,
        HttpContext context,
        IKernelCommandSender sender,
        IKernelChangeReason changeReason,
        CancellationToken cancellationToken)
    {
        if (ParseAssertion(assertionRef) is not { } retracted)
        {
            return AssertionRefInvalid(assertionRef);
        }

        if (request is null
            || !NodeRef.TryParse(request.EnrollmentRef, out var enrollment)
            || enrollment.Kind != NodeKinds.Enrollment)
        {
            return KernelProblems.BadRequest(
                "Invalid retraction",
                "Name the assertion's enrollment as an enrollment NodeRef.");
        }

        var assertion = request.AssertionId is { } given && given != Guid.Empty ? AssertionId.FromGuid(given) : AssertionId.New();
        var result = await sender.SendAsync(
            new RetractAssertion(
                KernelRequestTenant.Get(context),
                assertion,
                EnrollmentId.FromGuid(enrollment.Id),
                retracted,
                IdempotencyKey(context),
                changeReason.Read(context) ?? string.Empty),
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.Value is { } state ? TypedResults.Ok(KernelAssertionStateResponse.From(state)) : Problem(result.Error!);
    }

    /// <summary>A kernel error as RFC 9457 problem details, with its stable code (K-ERR-1) and any field errors.</summary>
    internal static ProblemHttpResult Problem(KernelError error) => KernelErrorEndpoints.Problem(error);

    internal static string IdempotencyKey(HttpContext context) => context.Request.Headers[IdempotencyKeyHeader].ToString().Trim();

    internal static bool TryParseObservationRef(string text, out ObservationId observationId, out int? asOfRevision)
    {
        observationId = default;
        asOfRevision = null;
        if (!NodeRef.TryParse(text, out var node) || node.Kind != NodeKinds.Observation)
        {
            return false;
        }

        if (node.Version is { } version)
        {
            if (version < 1 || version > int.MaxValue)
            {
                return false;
            }

            asOfRevision = (int)version;
        }

        observationId = ObservationId.FromGuid(node.Id);
        return true;
    }

    private static ObservationId? ParseObservation(string text) =>
        NodeRef.TryParse(text, out var node) && node.Kind == NodeKinds.Observation ? ObservationId.FromGuid(node.Id) : null;

    private static AssertionId? ParseAssertion(string text) =>
        NodeRef.TryParse(text, out var node) && node.Kind == NodeKinds.Assertion && node.Version is null ? AssertionId.FromGuid(node.Id) : null;

    internal static ProblemHttpResult ObservationRefInvalid(string text) =>
        KernelProblems.BadRequest("Invalid NodeRef", $"'{text}' is not an observation NodeRef (observation:<uuid> or observation:<uuid>@<revision>).");

    private static ProblemHttpResult AssertionRefInvalid(string text) =>
        KernelProblems.BadRequest("Invalid NodeRef", $"'{text}' is not an assertion NodeRef (assertion:<uuid>).");

    internal static bool TryParseConcept(string? text, out ConceptRef concept)
    {
        concept = default;
        var parts = (text ?? string.Empty).Split('@');
        if (parts.Length != 2 || !ConceptId.TryParse(parts[0], out var id) || id.IsEmpty
            || !int.TryParse(parts[1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var version) || version < 1)
        {
            return false;
        }

        concept = new ConceptRef(id, version);
        return true;
    }

    internal static async Task<(ObservationRecord? Record, ProblemHttpResult? Error)> LoadAuthorizedObservationAsync(
        TenantId tenant,
        ObservationId observation,
        int? asOfRevision,
        IObservationRecords observations,
        INodeVisibility visibility,
        ICurrentActor actor,
        CancellationToken cancellationToken)
    {
        var observationNode = NodeRef.For(observation);
        var observationMask = await KernelReadMasking.MaskAsync(visibility, actor, tenant, [observationNode], cancellationToken).ConfigureAwait(false);
        var unblinded = observationMask.For(observationNode) != MaskReason.Blinded;
        var record = asOfRevision is { } requestedRevision
            ? await observations.FindAtRevisionForReaderAsync(tenant, observation, requestedRevision, unblinded, cancellationToken).ConfigureAwait(false)
            : await observations.FindForReaderAsync(tenant, observation, unblinded, cancellationToken).ConfigureAwait(false);
        if (record is null)
        {
            return (null, KernelProblems.NotFound(observationNode));
        }

        // An observation requires both enrollment scope visibility (ADR-2457) and unblinded access when blinded (K-AUTH-4).
        var enrollment = NodeRef.For(record.EnrollmentId);
        var masks = await KernelReadMasking.MaskAsync(visibility, actor, tenant, [enrollment, observationNode], cancellationToken).ConfigureAwait(false);
        var enrollmentMask = masks.For(enrollment);
        var obsMask = masks.For(observationNode);
        if (enrollmentMask == MaskReason.NotPermitted || obsMask == MaskReason.NotPermitted)
        {
            return (null, KernelProblems.NotFound(observationNode));
        }

        if (enrollmentMask is not null || obsMask is not null || record.ObservationId.IsEmpty)
        {
            return (null, KernelProblems.NotVisible($"You may not see {observationNode}."));
        }

        var projected = actor.Actor is { } currentReader
            ? await new CompositeProjectionMasker(visibility)
                .ProjectObservationAsync(tenant, currentReader, record, cancellationToken)
                .ConfigureAwait(false)
            : record;
        return (projected, null);
    }

    internal static bool TryParseOptionalObservationLinks(
        string? encounterRef,
        string? parentGroupRef,
        string? participantRef,
        out EncounterId? encounterId,
        out ObservationId? parentGroupId,
        out ParticipantId? submittedParticipantId,
        out ProblemHttpResult? error)
    {
        encounterId = null;
        parentGroupId = null;
        submittedParticipantId = null;
        error = null;

        if (!string.IsNullOrWhiteSpace(encounterRef))
        {
            if (!NodeRef.TryParse(encounterRef, out var encounterNode) || encounterNode.Kind != NodeKinds.ClinicalEncounter)
            {
                error = KernelProblems.BadRequest("Invalid encounter", "Name the encounter as an encounter NodeRef (encounter:<uuid>).");
                return false;
            }

            encounterId = EncounterId.FromGuid(encounterNode.Id);
        }

        if (!string.IsNullOrWhiteSpace(parentGroupRef))
        {
            if (!NodeRef.TryParse(parentGroupRef, out var parentNode) || parentNode.Kind != NodeKinds.Observation)
            {
                error = KernelProblems.BadRequest("Invalid parent group", "Name the parent group as an observation NodeRef (observation:<uuid>).");
                return false;
            }

            parentGroupId = ObservationId.FromGuid(parentNode.Id);
        }

        if (!string.IsNullOrWhiteSpace(participantRef))
        {
            if (!NodeRef.TryParse(participantRef, out var participantNode) || participantNode.Kind != NodeKinds.Participant)
            {
                error = KernelProblems.BadRequest("Invalid participant", "Name the participant as a participant NodeRef (participant:<uuid>).");
                return false;
            }

            submittedParticipantId = ParticipantId.FromGuid(participantNode.Id);
        }

        return true;
    }
}
