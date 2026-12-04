using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Navigation;
using Cadence.Kernel.References;
using Cadence.Kernel.Time;
using Cadence.Products.Folio.Ecrf.Application;
using Cadence.Products.Folio.Ecrf.Domain;
using Cadence.Products.Folio.Ecrf.Infrastructure;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Cadence.Products.Folio.Ecrf.Endpoints;

internal static partial class FormQueryEndpoints
{
    private static async Task<Results<Ok<IReadOnlyList<FormQueryResponse>>, ProblemHttpResult>> ListByEnrollmentAsync(
        EnrollmentId enrollment,
        ParsedQueryFilters parsedFilters,
        FormQueryListFilter filter,
        int limit,
        int offset,
        TenantId tenant,
        ICollectionInstanceRecords forms,
        IModuleTenantContextFactory<ExecutionModuleDbContext> contexts,
        IKernelReadAccess access,
        IKernelNavigator navigator,
        IClock clock,
        CancellationToken cancellationToken)
    {
        if (!await access.CanSeeAsync(tenant, NodeRef.For(enrollment), cancellationToken).ConfigureAwait(false))
        {
            return NotVisible($"enrollment {enrollment.Value:D}");
        }

        var hasContextFilter = !string.IsNullOrWhiteSpace(filter.Site) || !string.IsNullOrWhiteSpace(filter.Participant);
        if (!filter.HasTemporalCoordinate && !hasContextFilter && filter.ValueChanged is null && parsedFilters.Assignee is null)
        {
            var pagedQueries = await ReadCurrentPageAsync(
                contexts, tenant, q => q.EnrollmentId == enrollment, parsedFilters, filter.Escalated, offset, limit, cancellationToken).ConfigureAwait(false);
            var pagedStates = ProjectStates(pagedQueries, filter.Temporal, clock);
            var pagedResponses = await ShapeQueriesAsync(pagedStates, null, null, tenant, forms, access, navigator, cancellationToken).ConfigureAwait(false);
            return TypedResults.Ok<IReadOnlyList<FormQueryResponse>>(pagedResponses);
        }

        var rawQueries = filter.HasTemporalCoordinate
            ? await ReadAsync(contexts, tenant, q => q.EnrollmentId == enrollment, includePeriods: true, cancellationToken).ConfigureAwait(false)
            : await ReadCurrentAsync(contexts, tenant, q => q.EnrollmentId == enrollment, parsedFilters, filter.Escalated, cancellationToken).ConfigureAwait(false);
        var candidateStates = FilterStates(ProjectStates(rawQueries, filter.Temporal, clock), parsedFilters, filter.Escalated);
        if (candidateStates.Count == 0)
        {
            return TypedResults.Ok<IReadOnlyList<FormQueryResponse>>([]);
        }

        Dictionary<EnrollmentId, EnrollmentHeader>? knownHeaders = null;
        if (hasContextFilter)
        {
            var formHeaders = await forms.FindHeadersAsync(
                tenant,
                candidateStates.Select(s => s.FormId).Distinct().ToList(),
                cancellationToken).ConfigureAwait(false);
            var nodesToResolve = new List<NodeRef> { NodeRef.For(enrollment) };
            nodesToResolve.AddRange(formHeaders.Values
                .Where(h => !h.StudySiteId.IsEmpty)
                .Select(h => NodeRef.For(h.StudySiteId))
                .Distinct());
            var summaries = await navigator.ResolveManyAsync(tenant, nodesToResolve, cancellationToken).ConfigureAwait(false);
            var enrollmentSummary = summaries.GetValueOrDefault(NodeRef.For(enrollment));
            var subjectCode = enrollmentSummary?.Code ?? enrollmentSummary?.Title;

            candidateStates = [
                .. candidateStates.Where(s =>
                {
                    formHeaders.TryGetValue(s.FormId, out var formHeader);
                    Guid? siteId = formHeader is not null && !formHeader.StudySiteId.IsEmpty
                        ? formHeader.StudySiteId.Value
                        : null;
                    var siteSummary = formHeader is not null && !formHeader.StudySiteId.IsEmpty
                        ? summaries.GetValueOrDefault(NodeRef.For(formHeader.StudySiteId))
                        : null;
                    var header = new EnrollmentHeader(
                        formHeader?.StudyId.Value ?? Guid.Empty,
                        siteId,
                        siteSummary?.Code ?? siteSummary?.Title,
                        subjectCode);
                    if (knownHeaders is null && formHeader is not null)
                    {
                        knownHeaders = new Dictionary<EnrollmentId, EnrollmentHeader> { [enrollment] = header };
                    }

                    return MatchesSiteFilter(header, filter.Site)
                        && MatchesParticipantFilter(enrollment, header, filter.Participant);
                }),
            ];
            if (candidateStates.Count == 0)
            {
                return TypedResults.Ok<IReadOnlyList<FormQueryResponse>>([]);
            }
        }

        IReadOnlyDictionary<ObservationId, int>? preloadedRevisions = null;
        if (filter.ValueChanged is { } wantedChanged)
        {
            preloadedRevisions = await forms.FindObservationRevisionsAsync(
                tenant,
                candidateStates.Select(s => s.ObservationId).Distinct().ToList(),
                candidateStates.Select(s => s.FormId).Distinct().ToList(),
                cancellationToken).ConfigureAwait(false);
            candidateStates = [.. candidateStates.Where(s => IsValueChanged(s, preloadedRevisions) == wantedChanged)];
            if (candidateStates.Count == 0)
            {
                return TypedResults.Ok<IReadOnlyList<FormQueryResponse>>([]);
            }
        }

        if (parsedFilters.Assignee is not null)
        {
            candidateStates = await ExcludeBlindedCandidatesAsync(
                candidateStates, tenant, forms, access, cancellationToken).ConfigureAwait(false);
            if (candidateStates.Count == 0)
            {
                return TypedResults.Ok<IReadOnlyList<FormQueryResponse>>([]);
            }
        }

        var finalPage = candidateStates.Skip(offset).Take(limit).ToList();
        var responses = await ShapeQueriesAsync(
            finalPage, knownHeaders, preloadedRevisions, tenant, forms, access, navigator, cancellationToken).ConfigureAwait(false);
        return TypedResults.Ok<IReadOnlyList<FormQueryResponse>>(responses);
    }

    private static async Task<Results<Ok<IReadOnlyList<FormQueryResponse>>, ProblemHttpResult>> ListByStudyAsync(
        StudyId study,
        ParsedQueryFilters parsedFilters,
        FormQueryListFilter filter,
        int limit,
        int offset,
        TenantId tenant,
        ICollectionInstanceRecords forms,
        IModuleTenantContextFactory<ExecutionModuleDbContext> contexts,
        IKernelReadAccess access,
        IKernelNavigator navigator,
        IClock clock,
        CancellationToken cancellationToken)
    {
        var studyEnrollments = await navigator.GetStudyEnrollmentsAsync(tenant, study, cancellationToken).ConfigureAwait(false);
        if (studyEnrollments is null)
        {
            return TypedResults.Problem(title: "Not found", detail: $"Study {study.Value:D} does not exist.", statusCode: StatusCodes.Status404NotFound);
        }

        var studyNode = NodeRef.For(study);
        List<NodeRef> nodesToCheck = [studyNode, .. studyEnrollments.Select(e => NodeRef.For(e.EnrollmentId))];
        var visibleNodes = await access.FilterVisibleAsync(tenant, nodesToCheck, cancellationToken).ConfigureAwait(false);
        if (!visibleNodes.Contains(studyNode))
        {
            return NotVisible($"study {study.Value:D}");
        }

        var visibleEnrollments = new Dictionary<EnrollmentId, EnrollmentHeader>();
        foreach (var member in studyEnrollments)
        {
            if (!visibleNodes.Contains(NodeRef.For(member.EnrollmentId)))
            {
                continue;
            }

            var header = new EnrollmentHeader(study.Value, member.StudySiteId?.Value, member.SiteCode, member.SubjectCode);
            if (!MatchesSiteFilter(header, filter.Site) || !MatchesParticipantFilter(member.EnrollmentId, header, filter.Participant))
            {
                continue;
            }

            visibleEnrollments[member.EnrollmentId] = header;
        }

        if (visibleEnrollments.Count == 0)
        {
            return TypedResults.Ok<IReadOnlyList<FormQueryResponse>>([]);
        }

        var allowed = visibleEnrollments.Keys.ToList();
        if (!filter.HasTemporalCoordinate && filter.ValueChanged is null && parsedFilters.Assignee is null)
        {
            var queries = await ReadCurrentPageAsync(
                contexts, tenant, q => allowed.Contains(q.EnrollmentId), parsedFilters, filter.Escalated, offset, limit, cancellationToken).ConfigureAwait(false);
            var states = ProjectStates(queries, filter.Temporal, clock);
            var responses = await ShapeQueriesAsync(states, visibleEnrollments, null, tenant, forms, access, navigator, cancellationToken).ConfigureAwait(false);
            return TypedResults.Ok<IReadOnlyList<FormQueryResponse>>(responses);
        }

        var rawQueries = filter.HasTemporalCoordinate
            ? await ReadAsync(contexts, tenant, q => allowed.Contains(q.EnrollmentId), includePeriods: true, cancellationToken).ConfigureAwait(false)
            : await ReadCurrentAsync(contexts, tenant, q => allowed.Contains(q.EnrollmentId), parsedFilters, filter.Escalated, cancellationToken).ConfigureAwait(false);
        var candidateStates = FilterStates(ProjectStates(rawQueries, filter.Temporal, clock), parsedFilters, filter.Escalated);
        if (candidateStates.Count == 0)
        {
            return TypedResults.Ok<IReadOnlyList<FormQueryResponse>>([]);
        }

        IReadOnlyDictionary<ObservationId, int>? preloadedRevisions = null;
        if (filter.ValueChanged is { } wantedChanged)
        {
            preloadedRevisions = await forms.FindObservationRevisionsAsync(
                tenant,
                candidateStates.Select(s => s.ObservationId).Distinct().ToList(),
                candidateStates.Select(s => s.FormId).Distinct().ToList(),
                cancellationToken).ConfigureAwait(false);
            candidateStates = [.. candidateStates.Where(s => IsValueChanged(s, preloadedRevisions) == wantedChanged)];
            if (candidateStates.Count == 0)
            {
                return TypedResults.Ok<IReadOnlyList<FormQueryResponse>>([]);
            }
        }

        if (parsedFilters.Assignee is not null)
        {
            candidateStates = await ExcludeBlindedCandidatesAsync(
                candidateStates, tenant, forms, access, cancellationToken).ConfigureAwait(false);
            if (candidateStates.Count == 0)
            {
                return TypedResults.Ok<IReadOnlyList<FormQueryResponse>>([]);
            }
        }

        var pagedStates = candidateStates.Skip(offset).Take(limit).ToList();
        var shaped = await ShapeQueriesAsync(
            pagedStates, visibleEnrollments, preloadedRevisions, tenant, forms, access, navigator, cancellationToken).ConfigureAwait(false);
        return TypedResults.Ok<IReadOnlyList<FormQueryResponse>>(shaped);
    }

    private static List<FormQueryState> ProjectStates(
        IReadOnlyList<FormQuery> queries,
        FormQueryTemporalFilter temporal,
        IClock clock)
    {
        if (!temporal.HasCoordinate)
        {
            return [.. queries.Select(q => FormQueryState.Of(q, q.VersionIndex))];
        }

        var now = clock.UtcNow;
        var validAt = temporal.ValidAt ?? temporal.AsOf ?? now;
        var knownAt = temporal.KnownAt ?? temporal.AsOf ?? now;
        var projected = new List<FormQueryState>(queries.Count);
        foreach (var query in queries)
        {
            if (query.StateAsOf(validAt, knownAt) is { } snapshot)
            {
                projected.Add(FormQueryState.OfSnapshot(query, snapshot));
            }
        }

        return projected;
    }

    private static async Task<List<FormQueryResponse>> ShapeQueriesAsync(
        IReadOnlyList<FormQueryState> queries,
        IReadOnlyDictionary<EnrollmentId, EnrollmentHeader>? knownHeaders,
        IReadOnlyDictionary<ObservationId, int>? preloadedRevisions,
        TenantId tenant,
        ICollectionInstanceRecords forms,
        IKernelReadAccess access,
        IKernelNavigator navigator,
        CancellationToken cancellationToken)
    {
        if (queries.Count == 0)
        {
            return [];
        }

        var distinctFormIds = queries.Select(q => q.FormId).Distinct().ToList();
        var targetsById = await forms.FindQueryTargetsAsync(
            tenant,
            distinctFormIds,
            FrozenSet<EnrollmentId>.Empty,
            cancellationToken).ConfigureAwait(false);

        var blindedQueryIds = queries
            .Where(q => targetsById.TryGetValue(q.FormId, out var target) && target.IsQueryBlinded(q.ItemId, q.ObservationId))
            .Select(q => q.QueryId)
            .ToHashSet();
        var blindedEnrollmentIds = queries
            .Where(q => blindedQueryIds.Contains(q.QueryId))
            .Select(q => q.EnrollmentId)
            .Distinct()
            .ToList();
        var unblindedEnrollments = blindedEnrollmentIds.Count > 0
            ? await access.CanUnblindManyAsync(tenant, blindedEnrollmentIds, cancellationToken).ConfigureAwait(false)
            : FrozenSet<EnrollmentId>.Empty;

        var revisions = preloadedRevisions is not null
            ? new Dictionary<ObservationId, int>(preloadedRevisions)
            : new Dictionary<ObservationId, int>();
        var itemRevisions = new Dictionary<(CollectionInstanceId FormId, string ItemId), int>();
        var unresolvedNodes = new List<NodeRef>();
        foreach (var target in targetsById.Values)
        {
            foreach (var (observation, revision) in target.ObservationRevisions)
            {
                revisions[observation] = revision;
            }

            foreach (var (itemId, revision) in target.ItemRevisions)
            {
                itemRevisions[(target.CollectionInstanceId, itemId)] = revision;
            }

            if (knownHeaders is null || !knownHeaders.ContainsKey(target.EnrollmentId))
            {
                if (!target.StudySiteId.IsEmpty)
                {
                    unresolvedNodes.Add(NodeRef.For(target.StudySiteId));
                }

                unresolvedNodes.Add(NodeRef.For(target.EnrollmentId));
            }
        }

        var resolvedSummaries = unresolvedNodes.Count > 0
            ? await navigator.ResolveManyAsync(tenant, unresolvedNodes, cancellationToken).ConfigureAwait(false)
            : new Dictionary<NodeRef, NodeSummary>();

        var formContexts = new Dictionary<CollectionInstanceId, FormQueryContext>(targetsById.Count);
        foreach (var (formId, target) in targetsById)
        {
            Guid? studySiteId = target.StudySiteId.IsEmpty ? null : target.StudySiteId.Value;
            if (knownHeaders is not null && knownHeaders.TryGetValue(target.EnrollmentId, out var header))
            {
                formContexts[formId] = new FormQueryContext(
                    target.StudyId.Value,
                    studySiteId ?? header.StudySiteId,
                    header.SiteCode,
                    header.SubjectCode,
                    target.CollectionSpecId,
                    target.PlannedActivityId);
            }
            else
            {
                var siteSummary = target.StudySiteId.IsEmpty
                    ? null
                    : resolvedSummaries.GetValueOrDefault(NodeRef.For(target.StudySiteId));
                var enrollmentSummary = resolvedSummaries.GetValueOrDefault(NodeRef.For(target.EnrollmentId));
                formContexts[formId] = new FormQueryContext(
                    target.StudyId.Value,
                    studySiteId,
                    siteSummary?.Code ?? siteSummary?.Title,
                    enrollmentSummary?.Code ?? enrollmentSummary?.Title,
                    target.CollectionSpecId,
                    target.PlannedActivityId);
            }
        }

        return [
            .. queries.Select(q =>
            {
                var maskBlinded = blindedQueryIds.Contains(q.QueryId)
                    && !unblindedEnrollments.Contains(q.EnrollmentId);
                int? itemRev = itemRevisions.TryGetValue((q.FormId, q.ItemId), out var foundRev) ? foundRev : null;
                return FormQueryResponse.From(q, revisions, formContexts.GetValueOrDefault(q.FormId), maskBlinded, itemRev);
            }),
        ];
    }
}
