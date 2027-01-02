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
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Cadence.Kernel.Api;

/// <summary>
/// Observation group, version-anchored history, and encounter-linked observation endpoints
/// (<c>WORK-FEAT-755</c>, <c>WORK-FEAT-756</c>, <c>WORK-FEAT-758</c>).
/// </summary>
public static class KernelObservationHierarchyEndpoints
{
    private const int DefaultPageSize = 50;
    private const int MaxPageSize = 200;

    internal static void Map(RouteGroupBuilder kernel, RouteGroupBuilder observationsGroup)
    {
        observationsGroup.MapPost("/groups", RecordGroupAsync)
            .WithName("KernelRecordObservationGroup")
            .WithSummary("Atomically records a valueless observation group and its typed child members or nested groups (observation.record).")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesKernelCommand<RecordObservationGroup>();

        observationsGroup.MapGet("/{observationRef}/members", ListGroupMembersAsync)
            .WithName("KernelListObservationGroupMembers")
            .WithSummary("Lists the descendant members and nested child groups of an observation group.")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        observationsGroup.MapGet("/{observationRef}/history", GetHistoryAsync)
            .WithName("KernelGetObservationHistory")
            .WithSummary("Returns the predecessor-only revision history of an observation, optionally anchored at revision N via @N or asOfRevision.")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        var encounters = kernel.MapGroup("/encounters").AddEndpointFilter<KernelTenantFilter>().WithTags("Kernel observations");
        encounters.MapGet("/{encounterRef}/observations", ListEncounterObservationsAsync)
            .WithName("KernelListEncounterObservations")
            .WithSummary("Lists observations associated with a persisted clinical encounter, filtered by caller visibility and blinding.")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    internal static async Task<Results<Created<KernelObservationGroupStateResponse>, ProblemHttpResult>> RecordGroupAsync(
        KernelRecordObservationGroupRequest request,
        HttpContext context,
        IKernelCommandSender sender,
        IKernelChangeReason changeReason,
        CancellationToken cancellationToken)
    {
        if (request is null
            || !NodeRef.TryParse(request.EnrollmentRef, out var enrollment) || enrollment.Kind != NodeKinds.Enrollment
            || !KernelObservationEndpoints.TryParseConcept(request.Concept, out var concept))
        {
            return KernelProblems.BadRequest(
                "Invalid observation group",
                "Name the enrollment as an enrollment NodeRef and the concept as <concept id>@<version>.");
        }

        EncounterId? encounterId = null;
        if (!string.IsNullOrWhiteSpace(request.EncounterRef))
        {
            if (!NodeRef.TryParse(request.EncounterRef, out var encounterNode) || encounterNode.Kind != NodeKinds.ClinicalEncounter)
            {
                return KernelProblems.BadRequest("Invalid encounter", "Name the encounter as an encounter NodeRef (encounter:<uuid>).");
            }

            encounterId = EncounterId.FromGuid(encounterNode.Id);
        }

        ObservationId? parentGroupId = null;
        if (!string.IsNullOrWhiteSpace(request.ParentGroupRef))
        {
            if (!NodeRef.TryParse(request.ParentGroupRef, out var parentNode) || parentNode.Kind != NodeKinds.Observation)
            {
                return KernelProblems.BadRequest("Invalid parent group", "Name the parent group as an observation NodeRef (observation:<uuid>).");
            }

            parentGroupId = ObservationId.FromGuid(parentNode.Id);
        }

        ParticipantId? submittedParticipantId = null;
        if (!string.IsNullOrWhiteSpace(request.ParticipantRef))
        {
            if (!NodeRef.TryParse(request.ParticipantRef, out var participantNode) || participantNode.Kind != NodeKinds.Participant)
            {
                return KernelProblems.BadRequest("Invalid participant", "Name the participant as a participant NodeRef (participant:<uuid>).");
            }

            submittedParticipantId = ParticipantId.FromGuid(participantNode.Id);
        }

        if (!TryMapMembers(request.Members, out var mappedMembers, out var memberError))
        {
            return KernelProblems.BadRequest("Invalid observation group member", memberError!);
        }

        var groupId = request.GroupObservationId is { } given && given != Guid.Empty
            ? ObservationId.FromGuid(given)
            : ObservationId.New();

        var result = await sender.SendAsync(
            new RecordObservationGroup(
                KernelRequestTenant.Get(context),
                groupId,
                EnrollmentId.FromGuid(enrollment.Id),
                concept,
                request.ObservedAt,
                mappedMembers,
                KernelObservationEndpoints.IdempotencyKey(context),
                changeReason.Read(context) ?? string.Empty,
                request.ObservedTimeZone,
                parentGroupId,
                encounterId,
                submittedParticipantId),
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return result.Value is { } state
            ? TypedResults.Created(
                $"{KernelApiEndpointRouteBuilderExtensions.RoutePrefix}/observations/{NodeRef.For(state.Group.ObservationId)}",
                KernelObservationGroupStateResponse.From(state))
            : KernelObservationEndpoints.Problem(result.Error!);
    }

    internal static async Task<Results<Ok<KernelObservationGroupMembersResponse>, ProblemHttpResult>> ListGroupMembersAsync(
        string observationRef,
        HttpContext context,
        IObservationRecords observations,
        INodeVisibility visibility,
        ICurrentActor actor,
        CancellationToken cancellationToken)
    {
        if (!KernelObservationEndpoints.TryParseObservationRef(observationRef, out var observation, out _))
        {
            return KernelObservationEndpoints.ObservationRefInvalid(observationRef);
        }

        var tenant = KernelRequestTenant.Get(context);
        var observationNode = NodeRef.For(observation);
        var observationMask = await KernelReadMasking.MaskAsync(visibility, actor, tenant, [observationNode], cancellationToken).ConfigureAwait(false);
        var unblinded = observationMask.For(observationNode) != MaskReason.Blinded;
        if (await observations.FindForReaderAsync(tenant, observation, unblinded, cancellationToken).ConfigureAwait(false) is not { } parent)
        {
            return KernelProblems.NotFound(observationNode);
        }

        var enrollment = NodeRef.For(parent.EnrollmentId);
        var masks = await KernelReadMasking.MaskAsync(visibility, actor, tenant, [enrollment, observationNode], cancellationToken).ConfigureAwait(false);
        if (masks.For(enrollment) == MaskReason.NotPermitted || masks.For(observationNode) == MaskReason.NotPermitted)
        {
            return KernelProblems.NotFound(observationNode);
        }

        if (masks.For(enrollment) is not null || masks.For(observationNode) is not null || parent.ObservationId.IsEmpty)
        {
            return KernelProblems.NotVisible($"You may not see {observationNode}.");
        }

        var members = await observations.ListGroupMembersAsync(tenant, observation, unblinded, cancellationToken).ConfigureAwait(false);
        var memberRefs = members
            .Where(m => !m.ObservationId.IsEmpty)
            .Select(m => NodeRef.For(m.ObservationId))
            .Distinct()
            .ToArray();
        var memberMasks = memberRefs.Length > 0
            ? await KernelReadMasking.MaskAsync(visibility, actor, tenant, memberRefs, cancellationToken).ConfigureAwait(false)
            : null;

        var visibleMembers = new List<KernelObservationGroupMemberResponse>(members.Count);
        foreach (var member in members)
        {
            if (member.ObservationId.IsEmpty)
            {
                continue;
            }

            var memberNode = NodeRef.For(member.ObservationId);
            var mask = memberMasks?.For(memberNode);
            if (mask == MaskReason.NotPermitted)
            {
                continue;
            }

            if (mask == MaskReason.Blinded)
            {
                continue;
            }

            visibleMembers.Add(KernelObservationGroupMemberResponse.From(member));
        }

        return TypedResults.Ok(new KernelObservationGroupMembersResponse(
            observationNode.ToString(),
            visibleMembers));
    }

    internal static async Task<Results<Ok<KernelObservationHistoryResponse>, ProblemHttpResult>> GetHistoryAsync(
        string observationRef,
        [FromQuery] int? asOfRevision,
        HttpContext context,
        IObservationRecords observations,
        INodeVisibility visibility,
        ICurrentActor actor,
        CancellationToken cancellationToken)
    {
        if (!KernelObservationEndpoints.TryParseObservationRef(observationRef, out var observation, out var refVersion))
        {
            return KernelObservationEndpoints.ObservationRefInvalid(observationRef);
        }

        if (asOfRevision is { } queryVersion && queryVersion < 1)
        {
            return KernelProblems.BadRequest("Invalid revision", "asOfRevision must be a positive integer starting at 1.");
        }

        if (refVersion is { } rv && asOfRevision is { } qv && rv != qv)
        {
            return KernelProblems.BadRequest("Conflicting revision anchor", "The @version in observationRef and asOfRevision query parameter must match.");
        }

        var effectiveRevision = refVersion ?? asOfRevision;
        var tenant = KernelRequestTenant.Get(context);
        var observationNode = NodeRef.For(observation);
        var observationMask = await KernelReadMasking.MaskAsync(visibility, actor, tenant, [observationNode], cancellationToken).ConfigureAwait(false);
        var unblinded = observationMask.For(observationNode) != MaskReason.Blinded;

        var record = effectiveRevision is { } rev
            ? await observations.FindAtRevisionForReaderAsync(tenant, observation, rev, unblinded, cancellationToken).ConfigureAwait(false)
            : await observations.FindForReaderAsync(tenant, observation, unblinded, cancellationToken).ConfigureAwait(false);
        if (record is null)
        {
            return KernelProblems.NotFound(observationNode);
        }

        var enrollment = NodeRef.For(record.EnrollmentId);
        var masks = await KernelReadMasking.MaskAsync(visibility, actor, tenant, [enrollment, observationNode], cancellationToken).ConfigureAwait(false);
        var enrollmentMask = masks.For(enrollment);
        var obsMask = masks.For(observationNode);
        if (enrollmentMask == MaskReason.NotPermitted || obsMask == MaskReason.NotPermitted)
        {
            return KernelProblems.NotFound(observationNode);
        }

        if (enrollmentMask is not null || obsMask is not null || record.ObservationId.IsEmpty)
        {
            return KernelProblems.NotVisible($"You may not see {observationNode}.");
        }

        var projected = actor.Actor is { } currentReader
            ? await new CompositeProjectionMasker(visibility)
                .ProjectObservationAsync(tenant, currentReader, record, cancellationToken)
                .ConfigureAwait(false)
            : record;

        return TypedResults.Ok(new KernelObservationHistoryResponse(
            NodeRef.For(projected.ObservationId).ToString(),
            NodeRef.For(projected.EnrollmentId).ToString(),
            projected.Version,
            projected.AsOfRevision ?? (projected.Revisions.Count > 0 ? projected.Revisions[^1].Number : (int)projected.Version),
            projected.Revisions.ToList()));
    }

    internal static async Task<Results<Ok<KernelEncounterObservationsResponse>, ProblemHttpResult>> ListEncounterObservationsAsync(
        string encounterRef,
        [FromQuery] int? skip,
        [FromQuery] int? take,
        HttpContext context,
        IObservationRecords observations,
        INodeVisibility visibility,
        ICurrentActor actor,
        CancellationToken cancellationToken)
    {
        if (!NodeRef.TryParse(encounterRef, out var encounterNode) || encounterNode.Kind != NodeKinds.ClinicalEncounter)
        {
            return KernelProblems.BadRequest("Invalid NodeRef", $"'{encounterRef}' is not an encounter NodeRef (encounter:<uuid>).");
        }

        var boundedSkip = Math.Max(0, skip ?? 0);
        var boundedTake = Math.Clamp(take ?? DefaultPageSize, 1, MaxPageSize);
        var tenant = KernelRequestTenant.Get(context);
        var encounterId = EncounterId.FromGuid(encounterNode.Id);

        var initialPage = await observations.ListByEncounterAsync(tenant, encounterId, unblinded: false, skip: boundedSkip, take: boundedTake, cancellationToken).ConfigureAwait(false);
        if (initialPage is null)
        {
            return KernelProblems.NotFound(encounterNode);
        }

        var enrollmentNodes = initialPage.EnrollmentCounts is { Count: > 0 } enrollmentCounts
            ? enrollmentCounts.Keys.Select(id => NodeRef.For(id)).ToList()
            : initialPage.Items.Select(i => NodeRef.For(i.EnrollmentId)).Distinct().ToList();
        var obsNodes = initialPage.Items.Where(i => !i.ObservationId.IsEmpty).Select(i => NodeRef.For(i.ObservationId)).Distinct().ToList();
        var allNodes = new List<NodeRef>(enrollmentNodes.Count + obsNodes.Count + 1)
        {
            NodeRef.For(initialPage.Encounter.ParticipantId),
        };
        allNodes.AddRange(enrollmentNodes);
        allNodes.AddRange(obsNodes);

        var masks = await KernelReadMasking.MaskAsync(visibility, actor, tenant, allNodes, cancellationToken).ConfigureAwait(false);

        // If the encounter has observations and the caller is not permitted on ANY of their enrollments, fail closed with 404 (zero count disclosure).
        if (initialPage.TotalCount > 0 && enrollmentNodes.Count > 0 && enrollmentNodes.All(en => masks.For(en) == MaskReason.NotPermitted))
        {
            return KernelProblems.NotFound(encounterNode);
        }

        var itemsSource = initialPage.Items;
        var hasBlinded = initialPage.Items.Any(i => i.IsBlindedTreatment);
        if (hasBlinded)
        {
            var canSeeAnyUnblinded = enrollmentNodes.Any(en => masks.For(en) is null);
            if (canSeeAnyUnblinded)
            {
                var unblindedPage = await observations.ListByEncounterAsync(tenant, encounterId, unblinded: true, skip: boundedSkip, take: boundedTake, cancellationToken).ConfigureAwait(false);
                if (unblindedPage is not null)
                {
                    var unblindedObsNodes = unblindedPage.Items.Select(i => NodeRef.For(i.ObservationId)).Distinct().ToArray();
                    var unblindedMasks = await KernelReadMasking.MaskAsync(visibility, actor, tenant, unblindedObsNodes, cancellationToken).ConfigureAwait(false);
                    var merged = new List<EncounterObservationSummaryView>(unblindedPage.Items.Count);
                    foreach (var item in unblindedPage.Items)
                    {
                        var enMask = masks.For(NodeRef.For(item.EnrollmentId));
                        var obsMask = unblindedMasks.For(NodeRef.For(item.ObservationId));
                        if (enMask is not null || obsMask == MaskReason.NotPermitted)
                        {
                            continue;
                        }

                        if (obsMask == MaskReason.Blinded)
                        {
                            merged.Add(item with
                            {
                                ObservationId = ObservationId.Empty,
                                Value = new MissingValue(NullFlavor.Masked),
                                IsBlindedTreatment = true,
                            });
                        }
                        else
                        {
                            merged.Add(item);
                        }
                    }

                    itemsSource = merged;
                }
            }
        }

        var visible = itemsSource
            .Where(item =>
                masks.For(NodeRef.For(item.EnrollmentId)) is null
                && (item.ObservationId.IsEmpty || masks.For(NodeRef.For(item.ObservationId)) != MaskReason.NotPermitted))
            .ToList();

        int totalCount;
        if (initialPage.EnrollmentCounts is { Count: > 0 } counts)
        {
            int permittedEnrollmentTotal = counts
                .Where(kv => masks.For(NodeRef.For(kv.Key)) is null)
                .Sum(kv => kv.Value);
            int hiddenOnPage = itemsSource.Count(item =>
                masks.For(NodeRef.For(item.EnrollmentId)) is null
                && !item.ObservationId.IsEmpty
                && masks.For(NodeRef.For(item.ObservationId)) == MaskReason.NotPermitted);
            totalCount = Math.Max(visible.Count, permittedEnrollmentTotal - hiddenOnPage);
        }
        else
        {
            totalCount = Math.Max(visible.Count, initialPage.TotalCount);
        }

        var paged = visible
            .Select(KernelEncounterObservationItemResponse.From)
            .ToList();

        return TypedResults.Ok(new KernelEncounterObservationsResponse(
            KernelObservationEncounterSummaryResponse.From(initialPage.Encounter),
            paged,
            totalCount));
    }

    private static bool TryMapMembers(
        IReadOnlyList<KernelObservationGroupMemberRequest>? members,
        out IReadOnlyList<ObservationGroupMemberInput> mapped,
        out string? error)
    {
        mapped = [];
        error = null;
        if (members is null || members.Count == 0)
        {
            return true;
        }

        var result = new List<ObservationGroupMemberInput>(members.Count);
        foreach (var member in members)
        {
            if (member is null || !KernelObservationEndpoints.TryParseConcept(member.Concept, out var concept))
            {
                error = "Each observation group member must name its concept as <concept id>@<version>.";
                return false;
            }

            ObservationId? parentGroupId = null;
            if (!string.IsNullOrWhiteSpace(member.ParentGroupRef))
            {
                if (!NodeRef.TryParse(member.ParentGroupRef, out var parentNode) || parentNode.Kind != NodeKinds.Observation)
                {
                    error = "Member parentGroupRef must be an observation NodeRef (observation:<uuid>).";
                    return false;
                }

                parentGroupId = ObservationId.FromGuid(parentNode.Id);
            }

            if (!TryMapMembers(member.Members, out var nested, out error))
            {
                return false;
            }

            var memberId = member.ObservationId is { } given && given != Guid.Empty
                ? ObservationId.FromGuid(given)
                : ObservationId.New();

            result.Add(new ObservationGroupMemberInput(
                memberId,
                concept,
                member.Value,
                member.ObservedAt,
                member.ObservedTimeZone,
                member.IsGroup || nested.Count > 0,
                parentGroupId,
                nested.Count > 0 ? nested : null));
        }

        mapped = result;
        return true;
    }
}
