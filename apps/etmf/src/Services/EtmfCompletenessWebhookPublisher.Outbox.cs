using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Etmf.Infrastructure.Persistence;
using Cadence.Core.Domain;
using Cadence.Database;
using Cadence.Database.Audit;
using Cadence.Kernel.Tenancy;
using Cadence.Security.Authentication;
using Cadence.Security.Rbac;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Cadence.Apps.Etmf.Services;

public sealed partial class HttpEtmfCompletenessWebhookPublisher
{
    public const string OutboxEventType = "etmf.completeness.webhook";
    public const int MaxDeliveryAttempts = 5;

    private static readonly JsonSerializerOptions OutboxJsonOptions = new(JsonSerializerDefaults.Web);

    public void EnqueueSiteActivationCompleteness(
        EtmfDbContext dbContext,
        string studyId,
        string? siteId,
        string? tenantId,
        string reasonForChange,
        EtmfDocumentReviewContext? reviewContext = null)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        if (string.IsNullOrWhiteSpace(studyId))
        {
            return;
        }

        Principal? ambientPrincipal = httpContextAccessor?.HttpContext?.Items[GatewayAuthenticationHandler.PrincipalItemKey] as Principal;
        if (ambientPrincipal is { TenantReadOnly: true })
        {
            logger.LogWarning(
                "Skipping eTMF completeness outbox enqueue for study {StudyId}: workspace subscription is expired (read-only).",
                studyId);
            return;
        }

        if (ambientPrincipal?.TenantId is not null && !ambientPrincipal.HasProductFamily(ProductFamily.Orbit))
        {
            logger.LogWarning(
                "Skipping eTMF completeness outbox enqueue for study {StudyId}: workspace is not entitled to Orbit.",
                studyId);
            return;
        }

        var envelope = new CompletenessOutboxEnvelope(
            StudyCode: studyId.Trim(),
            SiteCode: string.IsNullOrWhiteSpace(siteId) ? null : siteId.Trim(),
            TenantCode: string.IsNullOrWhiteSpace(tenantId) ? null : tenantId.Trim(),
            ReasonForChange: string.IsNullOrWhiteSpace(reasonForChange)
                ? "eTMF completeness evaluation sync"
                : reasonForChange.Trim(),
            CurrentArtifactType: reviewContext?.Current.ArtifactType,
            CurrentArtifactCode: reviewContext?.Current.ArtifactCode,
            PreviousArtifactType: reviewContext?.Previous?.ArtifactType,
            PreviousArtifactCode: reviewContext?.Previous?.ArtifactCode);

        var outboxMessage = new TransactionalOutboxMessage
        {
            Id = Guid.CreateVersion7(),
            EventId = Guid.CreateVersion7(),
            EventType = OutboxEventType,
            AggregateType = "TmfStudy",
            AggregateId = envelope.StudyCode,
            Payload = JsonSerializer.Serialize(envelope, OutboxJsonOptions),
            CreatedAt = clock.UtcNow,
            DispatchedAt = null,
            Attempts = 0,
            LastError = null,
        };

        dbContext.TransactionalOutbox.Add(outboxMessage);
    }

    public async Task<int> DispatchPendingOutboxMessagesAsync(
        EtmfDbContext dbContext,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(dbContext);

        List<TransactionalOutboxMessage> pending = await dbContext.TransactionalOutbox
            .Where(m => m.EventType == OutboxEventType
                        && m.DispatchedAt == null
                        && m.Attempts < MaxDeliveryAttempts)
            .OrderBy(m => m.CreatedAt)
            .Take(25)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        if (pending.Count == 0)
        {
            return 0;
        }

        int deliveredCount = 0;
        foreach (TransactionalOutboxMessage message in pending)
        {
            ct.ThrowIfCancellationRequested();

            CompletenessOutboxEnvelope? envelope;
            try
            {
                envelope = JsonSerializer.Deserialize<CompletenessOutboxEnvelope>(message.Payload, OutboxJsonOptions);
            }
            catch (JsonException ex)
            {
                message.Attempts = MaxDeliveryAttempts;
                message.LastError = TruncateError($"DEAD_LETTER: Malformed outbox payload ({ex.Message})");
                logger.LogError(
                    ex,
                    "Dead-lettering eTMF completeness outbox message {OutboxId} due to malformed JSON payload.",
                    message.Id);
                continue;
            }

            if (envelope is null || string.IsNullOrWhiteSpace(envelope.StudyCode))
            {
                message.Attempts = MaxDeliveryAttempts;
                message.LastError = "DEAD_LETTER: Missing study_id in outbox payload.";
                logger.LogError(
                    "Dead-lettering eTMF completeness outbox message {OutboxId}: missing study_id.",
                    message.Id);
                continue;
            }

            EtmfArtifactTaxonomy? previousTaxonomy =
                !string.IsNullOrWhiteSpace(envelope.PreviousArtifactType)
                || !string.IsNullOrWhiteSpace(envelope.PreviousArtifactCode)
                    ? new EtmfArtifactTaxonomy(envelope.PreviousArtifactType, envelope.PreviousArtifactCode)
                    : null;

            EtmfDocumentReviewContext? reviewContext =
                !string.IsNullOrWhiteSpace(envelope.CurrentArtifactType)
                || !string.IsNullOrWhiteSpace(envelope.CurrentArtifactCode)
                    ? new EtmfDocumentReviewContext(
                        Current: new EtmfArtifactTaxonomy(envelope.CurrentArtifactType, envelope.CurrentArtifactCode),
                        Previous: previousTaxonomy)
                    : null;

            WebhookDeliveryResult outcome = await DeliverSiteActivationCompletenessAsync(
                dbContext,
                envelope.StudyCode,
                envelope.SiteCode,
                envelope.TenantCode,
                envelope.ReasonForChange,
                reviewContext,
                ct).ConfigureAwait(false);

            if (outcome.Kind is WebhookDeliveryOutcomeKind.Delivered or WebhookDeliveryOutcomeKind.NoOp)
            {
                message.DispatchedAt = clock.UtcNow;
                message.LastError = null;
                deliveredCount++;
            }
            else if (outcome.Kind == WebhookDeliveryOutcomeKind.TerminalFailure)
            {
                message.Attempts = MaxDeliveryAttempts;
                message.LastError = TruncateError($"DEAD_LETTER: {outcome.ErrorDetail}");
                logger.LogError(
                    "Dead-lettering eTMF completeness outbox message {OutboxId} for study {StudyId} site {SiteId}: {ErrorDetail}",
                    message.Id,
                    envelope.StudyCode,
                    envelope.SiteCode ?? "<study-batch>",
                    outcome.ErrorDetail);
            }
            else
            {
                message.Attempts++;
                message.LastError = TruncateError(outcome.ErrorDetail);
                if (message.Attempts >= MaxDeliveryAttempts)
                {
                    logger.LogError(
                        "eTMF completeness outbox message {OutboxId} for study {StudyId} exhausted {MaxAttempts} attempts: {ErrorDetail}",
                        message.Id,
                        envelope.StudyCode,
                        MaxDeliveryAttempts,
                        outcome.ErrorDetail);
                }
            }
        }

        using (AmbientAuditActorScope.BeginScope("svc:etmf-outbox-dispatcher", "Dispatch eTMF completeness webhook outbox"))
        {
            await dbContext.PersistAuditedChangesAsync(_ => Task.FromResult(0), ct).ConfigureAwait(false);
        }

        return deliveredCount;
    }

    private async Task<WebhookDeliveryResult> DeliverSiteActivationCompletenessAsync(
        EtmfDbContext dbContext,
        string studyId,
        string? siteId,
        string? tenantId,
        string reasonForChange,
        EtmfDocumentReviewContext? reviewContext,
        CancellationToken ct)
    {
        if (!TryEnsureWebhookConfigured(studyId, out byte[] secretBytes))
        {
            return WebhookDeliveryResult.NoOp();
        }

        if (!string.IsNullOrWhiteSpace(siteId))
        {
            var (isComplete, missingArtifacts) = await EvaluateSiteActivationCompletenessAsync(
                dbContext, studyId, siteId, ct).ConfigureAwait(false);

            return await PostWebhookAsync(
                studyId: studyId,
                siteId: siteId,
                tenantId: tenantId,
                reasonForChange: reasonForChange,
                isComplete: isComplete,
                missingArtifacts: missingArtifacts,
                secretBytes: secretBytes,
                ct: ct).ConfigureAwait(false);
        }

        List<ProjectedExpectedDoc> allExpectedDocs;
        List<ProjectedDoc> allStudyDocs;

        bool openedConnection = await OpenConnectionIfNeededAsync(dbContext, ct).ConfigureAwait(false);
        try
        {
            allExpectedDocs = await dbContext.TmfExpectedDocuments
                .AsNoTracking()
                .Where(e => e.StudyId == studyId && e.Milestone == SiteActivationMilestone)
                .OrderBy(e => e.SiteId == null || e.SiteId == string.Empty ? 0 : 1)
                .ThenBy(e => e.Zone ?? int.MaxValue)
                .ThenBy(e => e.Section)
                .ThenBy(e => e.ArtifactType)
                .ThenBy(e => e.Id)
                .Select(e => new ProjectedExpectedDoc(e.SiteId, e.ArtifactType))
                .ToListAsync(ct).ConfigureAwait(false);

            if (reviewContext is not null)
            {
                bool affectsStartupReadiness = allExpectedDocs.Any(e =>
                    string.IsNullOrWhiteSpace(e.SiteCode)
                    && (MatchesTaxonomy(reviewContext.Current, e.ArtifactType)
                        || (reviewContext.Previous is { } previous
                            && MatchesTaxonomy(previous, e.ArtifactType))));

                if (!affectsStartupReadiness)
                {
                    return WebhookDeliveryResult.NoOp();
                }
            }

            allStudyDocs = await dbContext.TmfDocuments
                .AsNoTracking()
                .Where(d => d.StudyId == studyId)
                .OrderBy(d => d.Id)
                .Select(d => new ProjectedDoc(
                    d.SiteId,
                    d.Status,
                    d.ArtifactType,
                    d.ArtifactCode,
                    d.Filename))
                .ToListAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            if (openedConnection)
            {
                await dbContext.Database.CloseConnectionAsync().ConfigureAwait(false);
            }
        }

        var targetSites = allExpectedDocs
            .Where(e => !string.IsNullOrWhiteSpace(e.SiteCode))
            .Select(e => e.SiteCode!)
            .Concat(allStudyDocs
                .Where(d => !string.IsNullOrWhiteSpace(d.SiteCode))
                .Select(d => d.SiteCode!))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (targetSites.Count == 0)
        {
            return WebhookDeliveryResult.NoOp();
        }

        var batchItems = EvaluateStudySitesInMemory(targetSites, allExpectedDocs, allStudyDocs);
        return await PostBatchWebhookAsync(
            studyId: studyId,
            tenantId: tenantId,
            reasonForChange: reasonForChange,
            targetSites: targetSites,
            sites: batchItems,
            secretBytes: secretBytes,
            ct: ct).ConfigureAwait(false);
    }

    private static string TruncateError(string? error)
    {
        if (string.IsNullOrEmpty(error))
        {
            return string.Empty;
        }

        return error.Length <= 1900 ? error : error[..1900];
    }

    private sealed record CompletenessOutboxEnvelope(
        string StudyCode,
        string? SiteCode,
        string? TenantCode,
        string ReasonForChange,
        string? CurrentArtifactType,
        string? CurrentArtifactCode,
        string? PreviousArtifactType,
        string? PreviousArtifactCode);

    internal enum WebhookDeliveryOutcomeKind
    {
        Delivered,
        NoOp,
        TransientFailure,
        TerminalFailure,
    }

    internal readonly record struct WebhookDeliveryResult(
        WebhookDeliveryOutcomeKind Kind,
        string? ErrorDetail = null)
    {
        public static WebhookDeliveryResult Delivered() => new(WebhookDeliveryOutcomeKind.Delivered);
        public static WebhookDeliveryResult NoOp() => new(WebhookDeliveryOutcomeKind.NoOp);
        public static WebhookDeliveryResult Transient(string detail) => new(WebhookDeliveryOutcomeKind.TransientFailure, detail);
        public static WebhookDeliveryResult Terminal(string detail) => new(WebhookDeliveryOutcomeKind.TerminalFailure, detail);
    }
}
