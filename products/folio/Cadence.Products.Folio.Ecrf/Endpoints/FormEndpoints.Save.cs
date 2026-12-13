using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.References;
using Cadence.Products.Folio.Ecrf.Domain;
using Cadence.Products.Folio.Ecrf.Infrastructure;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Products.Folio.Ecrf.Endpoints;

internal static partial class FormEndpoints
{
    internal static async Task<Results<Ok<FormSavedResponse>, ProblemHttpResult>> SaveAsync(
        Guid formId,
        SaveFormValuesRequest request,
        HttpContext context,
        ICollectionInstanceRecords forms,
        IKernelCommandSender sender,
        IKernelChangeReason changeReason,
        CancellationToken cancellationToken,
        [FromServices] IModuleTenantContextFactory<ExecutionModuleDbContext>? contexts = null,
        [FromServices] IKernelReadAccess? access = null)
    {
        if (request?.Values is not { Count: > 0 } values
            || values.Any(v => v is null || string.IsNullOrWhiteSpace(v.ItemId) || v.Value is null || v.ExpectedRevision < 0))
        {
            return BadRequest("Invalid save", "Send at least one value, each naming its item, its value and the revision it was edited from.");
        }

        var tenant = KernelRequestTenant.Get(context);
        var id = CollectionInstanceId.FromGuid(formId);

        // The save is authorized against the form's enrollment, which the client does not send.
        if (await forms.FindHeaderAsync(tenant, id, cancellationToken).ConfigureAwait(false) is not { } header)
        {
            return NotFound(formId);
        }

        ProtocolDesign? governingDesign = null;
        CommandResult<CollectedValuesState> result;
        using (ProtocolDesignDocument.OnRead(design => governingDesign ??= design))
        {
            result = await sender.SendAsync(
                new RecordCollectedValues(
                    tenant,
                    id,
                    header.EnrollmentId,
                    [.. values.Select(v => new CollectedValue(
                        v.ItemId,
                        v.Value!,
                        v.ExpectedRevision,
                        v.ObservationId is { } observation ? ObservationId.FromGuid(observation) : null,
                        v.ObservedAt,
                        v.ObservedTimeZone))],
                    IdempotencyKey(context),
                    changeReason.Read(context) ?? string.Empty),
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        if (result.Value is not { } state)
        {
            return KernelErrorEndpoints.Problem(result.Error!);
        }

        FormResponse? hydrated = null;
        HashSet<string>? blindedItemIds = null;
        HashSet<ObservationId>? blindedObservationIds = null;
        var canUnblindSave = false;
        var evaluatedSaveUnblind = false;
        var updatedRecord = access is null
            ? await forms.FindForReaderAsync(
                tenant,
                id,
                governingDesign,
                (_, _) => ValueTask.FromResult(false),
                cancellationToken).ConfigureAwait(false)
            : await forms.FindForReaderAsync(
                tenant,
                id,
                governingDesign,
                async (enrollmentId, ct) =>
                {
                    canUnblindSave = await access.CanUnblindAsync(tenant, enrollmentId, ct).ConfigureAwait(false);
                    evaluatedSaveUnblind = true;
                    return canUnblindSave;
                },
                cancellationToken).ConfigureAwait(false);
        if (updatedRecord is { } updated)
        {
            string[]? layout = null;
            int? openQueryCount = null;
            int? answeredQueryCount = null;
            if (contexts is not null)
            {
                await using var db = contexts.Create(tenant);
                layout = await db.FormInstances
                    .Where(f => f.Id == formId)
                    .Select(f => EF.Property<string[]>(f, ExecutionModuleDbContext.ItemOrderField))
                    .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
                var rawQueries = await db.FormQueries.AsNoTracking()
                    .Where(q => q.FormId == updated.CollectionInstanceId)
                    .Select(q => new { q.KernelQueryId, q.Status })
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);
                var execQueries = rawQueries.Select(q => (q.KernelQueryId.Value, q.Status)).ToList();
                (openQueryCount, answeredQueryCount) = ExecutionQueryMerger.Merge(updated.Assertions, execQueries);
            }

            var enrollmentNode = NodeRef.For(updated.EnrollmentId);
            var canSign = access is not null
                && await access.CanExerciseAsync(
                    tenant,
                    SignFormCapability,
                    enrollmentNode,
                    cancellationToken).ConfigureAwait(false);
            var (canRecord, captureExplanation) = access is null
                ? (true, null)
                : await access.ExplainExerciseAsync(
                    tenant,
                    RecordFormCapability,
                    enrollmentNode,
                    cancellationToken).ConfigureAwait(false);
            if (access is not null)
            {
                if (!evaluatedSaveUnblind)
                {
                    canUnblindSave = await access.CanUnblindAsync(tenant, updated.EnrollmentId, cancellationToken).ConfigureAwait(false);
                }

                var classifier = context.RequestServices?.GetService<IBlindedTreatmentClassifier>()
                    ?? BlindedTreatmentClassifier.Instance;
                if (ReferenceEquals(classifier, BlindedTreatmentClassifier.Instance)
                    && updated.BlindedItemIds is not null
                    && updated.BlindedObservationIds is not null)
                {
                    if (canUnblindSave)
                    {
                        blindedItemIds = [];
                        blindedObservationIds = [];
                    }
                    else
                    {
                        blindedItemIds = new HashSet<string>(updated.BlindedItemIds, StringComparer.Ordinal);
                        blindedObservationIds = new HashSet<ObservationId>(updated.BlindedObservationIds);
                    }
                }
                else
                {
                    var masks = await access.MaskAsync(tenant, CollectFormNodes(updated), cancellationToken).ConfigureAwait(false);
                    (blindedItemIds, blindedObservationIds) = await ResolveBlindedFormTargetsAsync(
                        tenant,
                        updated,
                        masks,
                        canUnblindSave,
                        context.RequestServices,
                        cancellationToken).ConfigureAwait(false);
                }
            }
            else if (updated.BlindedItemIds is { Count: > 0 })
            {
                blindedItemIds = new HashSet<string>(updated.BlindedItemIds, StringComparer.Ordinal);
            }

            var saveAssessment = await ResolveVisitTimingAsync(
                tenant,
                updated,
                updated.ProtocolVersionId,
                updated.PlannedActivityId,
                updated.CollectedAt,
                governingDesign,
                context.RequestServices,
                cancellationToken).ConfigureAwait(false);

            hydrated = FormResponse.From(
                updated,
                layout,
                canSign,
                blindedItemIds,
                blindedObservationIds,
                openQueryCount,
                answeredQueryCount,
                saveAssessment,
                canRecord,
                captureExplanation);
        }

        return TypedResults.Ok(FormSavedResponse.From(state, hydrated, blindedItemIds, blindedObservationIds));
    }

    private static ValueTask<VisitTimingAssessment?> ResolveVisitTimingAsync(
        TenantId tenant,
        CollectionInstanceRecord record,
        ProtocolVersionId protocolVersionId,
        string? plannedActivityId,
        DateTimeOffset collectedAt,
        ProtocolDesign? governingDesign,
        IServiceProvider? services,
        CancellationToken cancellationToken)
    {
        if (record.VisitTimingEvaluated)
        {
            return ValueTask.FromResult(record.VisitTimingAssessment);
        }

        if (governingDesign is not null)
        {
            return ValueTask.FromResult(VisitTimingEvaluator.Assess(
                governingDesign,
                plannedActivityId,
                collectedAt,
                record.EnrollmentReferenceAt));
        }

        return new ValueTask<VisitTimingAssessment?>(VisitTimingEvaluator.AssessAsync(
            tenant,
            protocolVersionId,
            plannedActivityId,
            collectedAt,
            record.EnrollmentReferenceAt,
            services?.GetService<IProtocolVersionReader>(),
            cancellationToken));
    }
}
