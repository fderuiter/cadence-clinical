using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Navigation;
using Cadence.Kernel.References;
using Cadence.Kernel.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Products.Folio.Ecrf.Application;
using Cadence.Products.Folio.Ecrf.Domain;
using Cadence.Products.Folio.Ecrf.Infrastructure;
using Cadence.Security.DependencyInjection;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Folio.Ecrf.Endpoints;

/// <summary>
/// Data queries about eCRF values (#5461, <c>PRD-QRY-001</c>, <c>PRD-QRY-002</c>): raise a query on the current revision
/// of a form's value or on a blank item, list a form's, an enrollment's or a study's visible queries (including point-in-time
/// <c>as_of</c> bitemporal reconstruction and owner/origin/priority/escalated filters), answer, reopen, close or cancel one,
/// run 14-day SLA escalations, and read de-identified daily aging digests.
/// </summary>
internal static partial class FormQueryEndpoints
{
    internal const int DefaultQueryLimit = 500;
    internal const int MaxQueryLimit = 1000;

    private static readonly Capability QueryManageCapability = new("execution.query.manage", VerbClass.Execute);

    public static IEndpointRouteBuilder MapFormQueryEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(FormEndpoints.RoutePrefix)
            .RequireSignedInCaller("Every read checks the caller may see the enrollment; every write is a module command authorized against the caller's grants.")
            .AddEndpointFilter<KernelTenantFilter>()
            .WithTags("Execution queries");

        group.MapGet("/queries", ListQueriesAsync)
            .WithName("ExecutionListEnrollmentQueries")
            .WithSummary("Lists the queries on every form of an enrollment or across visible enrollments of a study, oldest first.")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/queries/digests", ListAgingDigestsAsync)
            .WithName("ExecutionListFormQueryAgingDigests")
            .WithSummary("Lists daily de-identified query aging digests for visible scopes of a study.")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/queries/escalate", EscalateOverdueQueriesAsync)
            .WithName("ExecutionEscalateOverdueFormQueries")
            .WithSummary("Escalates open queries past their 14-day SLA on IClock and emits daily aging digests (execution.query.manage).")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesKernelCommand<EscalateFormQuery>();

        group.MapGet("/{formId:guid}/queries", ListForFormAsync)
            .WithName("ExecutionListFormQueries")
            .WithSummary("Lists a form's queries, oldest first, each with whether its value changed since it was raised.")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/{formId:guid}/queries", RaiseAsync)
            .WithName("ExecutionRaiseFormQuery")
            .WithSummary("Raises a query on the current revision of one of the form's values or on a blank item (execution.query.raise).")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesKernelCommand<RecordUnaskedCollectionItem>()
            .ProducesKernelCommand<RaiseFormQuery>();

        group.MapPost("/{formId:guid}/queries/{queryId:guid}/answer", AnswerAsync)
            .WithName("ExecutionAnswerFormQuery")
            .WithSummary("Answers an open query (execution.query.answer).")
            .ProducesKernelCommand<AnswerFormQuery>();

        group.MapPost("/{formId:guid}/queries/{queryId:guid}/reopen", ReopenAsync)
            .WithName("ExecutionReopenFormQuery")
            .WithSummary("Reopens an answered or closed query with why it is not settled (execution.query.manage).")
            .ProducesKernelCommand<ReopenFormQuery>();

        group.MapPost("/{formId:guid}/queries/{queryId:guid}/reassign", ReassignAsync)
            .WithName("ExecutionReassignFormQuery")
            .WithSummary("Reassigns an open or answered query's assignee or responsible role with audited bitemporal history (execution.query.manage).")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesKernelCommand<ReassignFormQuery>();

        group.MapPost("/{formId:guid}/queries/{queryId:guid}/close", CloseAsync)
            .WithName("ExecutionCloseFormQuery")
            .WithSummary("Closes an answered manual query (separation of duties) or system query (execution.query.manage).")
            .Accepts<FormQueryNoteRequest>(isOptional: true, contentType: "application/json")
            .ProducesKernelCommand<CloseFormQuery>();

        group.MapPost("/{formId:guid}/queries/{queryId:guid}/cancel", CancelAsync)
            .WithName("ExecutionCancelFormQuery")
            .WithSummary("Cancels an open or answered query raised in error (execution.query.manage).")
            .Accepts<FormQueryNoteRequest>(isOptional: true, contentType: "application/json")
            .ProducesKernelCommand<CancelFormQuery>();

        return endpoints;
    }

    internal static async Task<Results<Ok<IReadOnlyList<FormQueryResponse>>, ProblemHttpResult>> ListForFormAsync(
        Guid formId,
        [AsParameters] FormQueryTemporalFilter temporalFilter,
        HttpContext context,
        ICollectionInstanceRecords forms,
        IModuleTenantContextFactory<ExecutionModuleDbContext> contexts,
        IKernelReadAccess access,
        IKernelNavigator navigator,
        IClock clock,
        CancellationToken cancellationToken)
    {
        var tenant = KernelRequestTenant.Get(context);
        var form = CollectionInstanceId.FromGuid(formId);
        if (await forms.FindHeaderAsync(tenant, form, cancellationToken).ConfigureAwait(false) is not { } header)
        {
            return FormNotFound(formId);
        }

        if (!await access.CanSeeAsync(tenant, NodeRef.For(header.EnrollmentId), cancellationToken).ConfigureAwait(false))
        {
            return NotVisible($"form {formId:D}");
        }

        var queries = await ReadAsync(contexts, tenant, q => q.FormId == form, temporalFilter.HasCoordinate, cancellationToken).ConfigureAwait(false);
        var states = ProjectStates(queries, temporalFilter, clock);
        if (states.Count == 0)
        {
            return TypedResults.Ok<IReadOnlyList<FormQueryResponse>>([]);
        }

        var canUnblind = await access.CanUnblindAsync(tenant, header.EnrollmentId, cancellationToken).ConfigureAwait(false);
        IReadOnlySet<EnrollmentId> unblindedSet = canUnblind
            ? new HashSet<EnrollmentId> { header.EnrollmentId }
            : FrozenSet<EnrollmentId>.Empty;
        var targets = await forms.FindQueryTargetsAsync(tenant, [form], unblindedSet, cancellationToken).ConfigureAwait(false);
        targets.TryGetValue(form, out var target);

        var revisions = target?.ObservationRevisions ?? new Dictionary<ObservationId, int>();
        var itemRevisions = target?.ItemRevisions ?? new Dictionary<string, int>(StringComparer.Ordinal);
        var queryContext = await BuildFormContextAsync(
            navigator,
            tenant,
            header.StudyId,
            header.StudySiteId,
            header.EnrollmentId,
            header.CollectionSpecId,
            header.PlannedActivityId,
            cancellationToken).ConfigureAwait(false);
        return TypedResults.Ok<IReadOnlyList<FormQueryResponse>>([
            .. states.Select(s => FormQueryResponse.From(
                s,
                revisions,
                queryContext,
                maskBlinded: !canUnblind && (target?.IsQueryBlinded(s.ItemId, s.ObservationId) ?? false),
                currentRevisionOverride: itemRevisions.TryGetValue(s.ItemId, out var itemRev) ? itemRev : null)),
        ]);
    }

    internal static async Task<Results<Ok<IReadOnlyList<FormQueryResponse>>, ProblemHttpResult>> ListQueriesAsync(
        [AsParameters] FormQueryListFilter filter,
        HttpContext context,
        ICollectionInstanceRecords forms,
        IModuleTenantContextFactory<ExecutionModuleDbContext> contexts,
        IKernelReadAccess access,
        IKernelNavigator navigator,
        IClock clock,
        CancellationToken cancellationToken)
    {
        var hasEnrollment = filter.EnrollmentId is { } enrollmentGuid && enrollmentGuid != Guid.Empty;
        var hasStudy = filter.StudyId is { } studyGuid && studyGuid != Guid.Empty;
        if (!hasEnrollment && !hasStudy)
        {
            return BadRequest("Name the enrollment with enrollment_id or the study with study_id.");
        }

        if (hasEnrollment && hasStudy)
        {
            return BadRequest("Specify either enrollment_id or study_id, not both.");
        }

        var limit = filter.Limit ?? DefaultQueryLimit;
        if (limit is <= 0 or > MaxQueryLimit)
        {
            return BadRequest($"limit must be between 1 and {MaxQueryLimit}.");
        }

        var offset = filter.Offset ?? 0;
        if (offset < 0)
        {
            return BadRequest("offset must be zero or greater.");
        }

        if (!TryParseFilters(filter, out var parsedFilters, out var filterError))
        {
            return BadRequest(filterError!);
        }

        var tenant = KernelRequestTenant.Get(context);
        return hasEnrollment
            ? await ListByEnrollmentAsync(EnrollmentId.FromGuid(filter.EnrollmentId!.Value), parsedFilters, filter, limit, offset, tenant, forms, contexts, access, navigator, clock, cancellationToken).ConfigureAwait(false)
            : await ListByStudyAsync(StudyId.FromGuid(filter.StudyId!.Value), parsedFilters, filter, limit, offset, tenant, forms, contexts, access, navigator, clock, cancellationToken).ConfigureAwait(false);
    }

    internal static async Task<Results<Ok<IReadOnlyList<FormQueryAgingDigestResponse>>, ProblemHttpResult>> ListAgingDigestsAsync(
        [FromQuery(Name = "study_id")] Guid? studyId,
        [FromQuery(Name = "site")] string? site,
        [FromQuery(Name = "recipient_role")] string? recipientRole,
        HttpContext context,
        ICollectionInstanceRecords forms,
        IModuleTenantContextFactory<ExecutionModuleDbContext> contexts,
        IKernelReadAccess access,
        IKernelNavigator navigator,
        CancellationToken cancellationToken)
    {
        if (studyId is not { } studyGuid || studyGuid == Guid.Empty)
        {
            return BadRequest("Specify study_id to list query aging digests.");
        }

        var tenant = KernelRequestTenant.Get(context);
        var study = StudyId.FromGuid(studyGuid);
        var studyNode = NodeRef.For(study);
        if (await navigator.ResolveAsync(tenant, studyNode, cancellationToken).ConfigureAwait(false) is null)
        {
            return TypedResults.Problem(title: "Not found", detail: $"Study {studyGuid:D} does not exist.", statusCode: StatusCodes.Status404NotFound);
        }

        if (!await access.CanSeeAsync(tenant, studyNode, cancellationToken).ConfigureAwait(false))
        {
            return NotVisible($"study {studyGuid:D}");
        }

        List<FormQueryAgingDigest> digests;
        await using (var db = contexts.Create(tenant))
        {
            digests = await db.FormQueryAgingDigests.AsNoTracking()
                .Where(d => d.StudyId == study)
                .OrderByDescending(d => d.DigestDate)
                .ThenBy(d => d.ScopeKey)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        var hasStudyWideVisibility = await access.CoversScopeAsync(tenant, studyNode, cancellationToken).ConfigureAwait(false);
        var siteNodes = digests
            .Where(d => d.StudySiteId.HasValue)
            .Select(d => NodeRef.For(d.StudySiteId!.Value))
            .Distinct()
            .ToList();
        var visibleSites = siteNodes.Count > 0
            ? await access.FilterVisibleAsync(tenant, siteNodes, cancellationToken).ConfigureAwait(false)
            : new HashSet<NodeRef>();

        var scopedDigests = new List<FormQueryAgingDigest>();
        foreach (var digest in digests)
        {
            if (digest.StudySiteId is null && !hasStudyWideVisibility)
            {
                continue;
            }

            if (digest.StudySiteId is { } siteId && !visibleSites.Contains(NodeRef.For(siteId)))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(site)
                && !string.Equals(digest.SiteCode, site.Trim(), StringComparison.OrdinalIgnoreCase)
                && !(digest.StudySiteId is { } sId && string.Equals(sId.Value.ToString("D"), site.Trim(), StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(recipientRole)
                && !string.Equals(digest.RecipientRole, recipientRole.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            scopedDigests.Add(digest);
        }

        var redactedEntryLists = await FormQueryDigestBlinding.RedactBatchAsync(
                tenant,
                [.. scopedDigests.Select(static d => d.Entries)],
                forms,
                contexts,
                access,
                alwaysMaskBlinded: false,
                cancellationToken)
            .ConfigureAwait(false);
        var visible = new List<FormQueryAgingDigestResponse>(scopedDigests.Count);
        for (var i = 0; i < scopedDigests.Count; i++)
        {
            visible.Add(FormQueryAgingDigestResponse.From(scopedDigests[i], redactedEntryLists[i]));
        }

        return TypedResults.Ok<IReadOnlyList<FormQueryAgingDigestResponse>>(visible);
    }

    internal static async Task<Results<Ok<FormQueryEscalationPassResponse>, ProblemHttpResult>> EscalateOverdueQueriesAsync(
        [FromQuery(Name = "study_id")] Guid? studyId,
        HttpContext context,
        IFormQueryEscalationService escalation,
        ICollectionInstanceRecords forms,
        IModuleTenantContextFactory<ExecutionModuleDbContext> contexts,
        IKernelReadAccess access,
        IKernelChangeReason changeReason,
        IKernelNavigator navigator,
        IClock clock,
        CancellationToken cancellationToken,
        [FromServices] ITenantEntitlementReader? entitlements = null)
    {
        if (studyId is not { } studyGuid || studyGuid == Guid.Empty)
        {
            return BadRequest("Specify study_id to run query escalation.");
        }

        var idempotencyKey = FormEndpoints.IdempotencyKey(context);
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return KernelErrorEndpoints.Problem(KernelErrors.IdempotencyKeyRequired);
        }

        var reason = changeReason.Read(context);
        if (string.IsNullOrWhiteSpace(reason))
        {
            return KernelErrorEndpoints.Problem(KernelErrors.ReasonForChangeRequired);
        }

        var tenant = KernelRequestTenant.Get(context);
        var study = StudyId.FromGuid(studyGuid);
        var studyNode = NodeRef.For(study);
        if (await navigator.ResolveAsync(tenant, studyNode, cancellationToken).ConfigureAwait(false) is null)
        {
            return TypedResults.Problem(title: "Not found", detail: $"Study {studyGuid:D} does not exist.", statusCode: StatusCodes.Status404NotFound);
        }

        if (!await access.CanSeeAsync(tenant, studyNode, cancellationToken).ConfigureAwait(false))
        {
            return NotVisible($"study {studyGuid:D}");
        }

        if (!await access.CanExerciseAsync(tenant, QueryManageCapability, studyNode, cancellationToken).ConfigureAwait(false))
        {
            return KernelErrorEndpoints.Problem(KernelErrors.AuthorizationDenied);
        }

        if (entitlements is not null)
        {
            var snapshot = await entitlements.GetEntitlementsAsync(tenant, clock.UtcNow, cancellationToken).ConfigureAwait(false);
            if (snapshot.IsReadOnly)
            {
                return KernelErrorEndpoints.Problem(KernelErrors.SubscriptionExpired);
            }

            if (!snapshot.ProductFamilies.Contains(ProductFamily.Capture))
            {
                return KernelErrorEndpoints.Problem(
                    CommercialErrors.ProductFamilyNotEntitled.WithMessage(
                        $"{CommercialErrors.ProductFamilyNotEntitled.Message} Required product family: {ProductFamily.Capture}."));
            }
        }

        var result = await escalation.RunStudyPassAsync(tenant, study, reason, cancellationToken).ConfigureAwait(false);
        if (result.Value is not { } outcome)
        {
            return KernelErrorEndpoints.Problem(result.Error!);
        }

        var hasStudyWideVisibility = await access.CoversScopeAsync(tenant, studyNode, cancellationToken).ConfigureAwait(false);
        var siteNodes = outcome.Digests
            .Where(d => d.StudySiteId.HasValue)
            .Select(d => NodeRef.For(d.StudySiteId!.Value))
            .Distinct()
            .ToList();
        var visibleSites = siteNodes.Count > 0
            ? await access.FilterVisibleAsync(tenant, siteNodes, cancellationToken).ConfigureAwait(false)
            : new HashSet<NodeRef>();

        var scopedDigests = outcome.Digests
            .Where(d => d.StudySiteId is { } siteId
                ? visibleSites.Contains(NodeRef.For(siteId))
                : hasStudyWideVisibility)
            .ToList();
        var redactedEntryLists = await FormQueryDigestBlinding.RedactBatchAsync(
                tenant,
                [.. scopedDigests.Select(static d => d.Entries)],
                forms,
                contexts,
                access,
                alwaysMaskBlinded: false,
                cancellationToken)
            .ConfigureAwait(false);
        var shapedDigests = new List<FormQueryAgingDigestResponse>(scopedDigests.Count);
        for (var i = 0; i < scopedDigests.Count; i++)
        {
            shapedDigests.Add(FormQueryAgingDigestResponse.From(scopedDigests[i], redactedEntryLists[i]));
        }

        return TypedResults.Ok(new FormQueryEscalationPassResponse(outcome.EscalatedQueries, shapedDigests));
    }

    private static ProblemHttpResult BadRequest(string detail) =>
        TypedResults.Problem(title: "Invalid request", detail: detail, statusCode: StatusCodes.Status400BadRequest);

    private static ProblemHttpResult FormNotFound(Guid formId) =>
        TypedResults.Problem(title: "Not found", detail: $"Form {formId:D} does not exist.", statusCode: StatusCodes.Status404NotFound);

    private static ProblemHttpResult NotVisible(string what) =>
        TypedResults.Problem(title: "Not visible", detail: $"You may not see {what}.", statusCode: StatusCodes.Status403Forbidden);

    private readonly record struct ParsedQueryFilters(
        FormQueryStatus? Status,
        FormQueryOwnerRole? OwnerRole,
        FormQueryOrigin? Origin,
        FormQueryPriority? Priority,
        string? Assignee);

    private sealed record EnrollmentHeader(Guid StudyId, Guid? StudySiteId, string? SiteCode, string? SubjectCode);
}

/// <summary>Bitemporal query-string parameters for point-in-time query reads.</summary>
internal sealed record FormQueryTemporalFilter(
    [FromQuery(Name = "as_of")] DateTimeOffset? AsOf = null,
    [FromQuery(Name = "valid_at")] DateTimeOffset? ValidAt = null,
    [FromQuery(Name = "known_at")] DateTimeOffset? KnownAt = null)
{
    public bool HasCoordinate => AsOf.HasValue || ValidAt.HasValue || KnownAt.HasValue;
}

/// <summary>Query-string parameters for <c>GET /api/v1/execution/forms/queries</c>.</summary>
/// <param name="EnrollmentId">Lists queries for one enrollment.</param>
/// <param name="StudyId">Lists queries across visible enrollments of one study.</param>
/// <param name="Status">Optional status filter (<c>open</c>, <c>answered</c>, <c>closed</c>, <c>cancelled</c>).</param>
/// <param name="Owner">Optional owner role filter (<c>site</c>, <c>monitor</c>, <c>data_manager</c>).</param>
/// <param name="Origin">Optional query origin filter (<c>manual</c>, <c>system</c>).</param>
/// <param name="Priority">Optional query priority filter (<c>low</c>, <c>normal</c>, <c>high</c>).</param>
/// <param name="Escalated">Optional filter for whether the query has been escalated past its 14-day SLA.</param>
/// <param name="Assignee">Optional assignee identifier filter.</param>
/// <param name="Site">Optional study site code or id filter.</param>
/// <param name="Participant">Optional participant subject code or enrollment id filter.</param>
/// <param name="ValueChanged">Optional filter for whether the value changed after the query opened.</param>
/// <param name="AsOf">Optional point-in-time coordinate applied to both valid and recorded time.</param>
/// <param name="ValidAt">Optional valid-time coordinate for bitemporal query reconstruction.</param>
/// <param name="KnownAt">Optional recorded-time coordinate for bitemporal query reconstruction.</param>
/// <param name="Limit">Optional page size between 1 and 1000 (defaults to 500).</param>
/// <param name="Offset">Optional zero-based page offset (defaults to 0).</param>
internal sealed record FormQueryListFilter(
    [FromQuery(Name = "enrollment_id")] Guid? EnrollmentId = null,
    [FromQuery(Name = "study_id")] Guid? StudyId = null,
    [FromQuery(Name = "status")] string? Status = null,
    [FromQuery(Name = "owner")] string? Owner = null,
    [FromQuery(Name = "origin")] string? Origin = null,
    [FromQuery(Name = "priority")] string? Priority = null,
    [FromQuery(Name = "escalated")] bool? Escalated = null,
    [FromQuery(Name = "assignee")] string? Assignee = null,
    [FromQuery(Name = "site")] string? Site = null,
    [FromQuery(Name = "participant")] string? Participant = null,
    [FromQuery(Name = "value_changed")] bool? ValueChanged = null,
    [FromQuery(Name = "as_of")] DateTimeOffset? AsOf = null,
    [FromQuery(Name = "valid_at")] DateTimeOffset? ValidAt = null,
    [FromQuery(Name = "known_at")] DateTimeOffset? KnownAt = null,
    [FromQuery(Name = "limit")] int? Limit = null,
    [FromQuery(Name = "offset")] int? Offset = null)
{
    public FormQueryTemporalFilter Temporal => new(AsOf, ValidAt, KnownAt);

    public bool HasTemporalCoordinate => Temporal.HasCoordinate;
}

/// <summary>The services a query step needs, bound from DI as one parameter.</summary>
/// <param name="Forms">The kernel's form records, for the value's current revision.</param>
/// <param name="Contexts">The module's tenant-scoped reads.</param>
/// <param name="Sender">The kernel command path.</param>
/// <param name="ChangeReason">The signed change reason.</param>
/// <param name="Navigator">Kernel navigation, for site and subject codes.</param>
/// <param name="Access">Read-access and unblinding probe for masking responses.</param>
internal sealed record FormQueryCommandServices(
    [FromServices] ICollectionInstanceRecords Forms,
    [FromServices] IModuleTenantContextFactory<ExecutionModuleDbContext> Contexts,
    [FromServices] IKernelCommandSender Sender,
    [FromServices] IKernelChangeReason ChangeReason,
    [FromServices] IKernelNavigator Navigator,
    [FromServices] IKernelReadAccess Access);
