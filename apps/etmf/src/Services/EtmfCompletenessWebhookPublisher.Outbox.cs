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
using Cadence.Database.Concurrency;
using Cadence.Kernel.Tenancy;
using Cadence.Security.Authentication;
using Cadence.Security.Rbac;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Cadence.Apps.Etmf.Services;

public sealed partial class HttpEtmfCompletenessWebhookPublisher
{
    public const string OutboxEventType = "etmf.completeness.webhook";

    /// <summary>
    /// Attempts before a message is left for an operator. With <see cref="RetryDelay"/> the attempts span a little
    /// over an hour of failures. <c>etmf.pending_completeness_tenant_ids()</c> holds the same number in SQL, so a
    /// change here needs a migration.
    /// </summary>
    public const int MaxDeliveryAttempts = 12;

    /// <summary>
    /// How long a claimed message stays invisible to other workers. It outlasts <see cref="DeliveryTimeout"/>, so a
    /// live worker finishes before its lease ends and only a dead worker's message is claimed again.
    /// </summary>
    private static readonly TimeSpan LeaseDuration = TimeSpan.FromMinutes(2);

    private static readonly TimeSpan DeliveryTimeout = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan BaseRetryDelay = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromMinutes(15);
    private const int MaxMessagesPerPass = 25;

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

    /// <summary>
    /// Delivers due messages of the tenant bound to <paramref name="dbContext"/>, one at a time: claim a lease,
    /// call Atlas with no transaction open, then record the outcome. The pass ends at the first failure that will
    /// be retried, so an Atlas outage costs one attempt per pass instead of one for every queued message.
    /// </summary>
    public async Task<int> DispatchPendingOutboxMessagesAsync(
        EtmfDbContext dbContext,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(dbContext);

        using IDisposable actor = AmbientAuditActorScope.BeginScope(
            "svc:etmf-outbox-dispatcher",
            "Dispatch eTMF completeness webhook outbox");

        int deliveredCount = 0;
        for (int i = 0; i < MaxMessagesPerPass; i++)
        {
            ClaimedMessage? claimed = await ClaimNextAsync(dbContext, ct).ConfigureAwait(false);
            if (claimed is null)
            {
                break;
            }

            WebhookDeliveryResult outcome = await DeliverClaimedAsync(dbContext, claimed, ct).ConfigureAwait(false);
            if (!await RecordOutcomeAsync(dbContext, claimed, outcome, ct).ConfigureAwait(false))
            {
                logger.LogWarning(
                    "eTMF completeness outbox message {OutboxId} was claimed by another worker before attempt {Attempt} finished; its outcome was discarded.",
                    claimed.Id,
                    claimed.Attempt);
                continue;
            }

            if (outcome.Kind is WebhookDeliveryOutcomeKind.Delivered or WebhookDeliveryOutcomeKind.NoOp)
            {
                deliveredCount++;
            }
            else if (outcome.Kind == WebhookDeliveryOutcomeKind.TransientFailure)
            {
                break;
            }
        }

        return deliveredCount;
    }

    /// <summary>The wait after failed attempt number <paramref name="attempt"/>: 5 seconds, doubling up to 15 minutes.</summary>
    private static TimeSpan RetryDelay(int attempt) =>
        TimeSpan.FromSeconds(Math.Min(
            BaseRetryDelay.TotalSeconds * Math.Pow(2, Math.Max(attempt, 1) - 1),
            MaxRetryDelay.TotalSeconds));

    /// <summary>
    /// Leases the oldest due message of a study with no other delivery in flight. Two deliveries for one study could
    /// otherwise reach Atlas in the wrong order and leave its activation gate on the older result. The transaction
    /// lock makes claims of one tenant take turns, so two workers cannot both find the same study free.
    /// </summary>
    private async Task<ClaimedMessage?> ClaimNextAsync(EtmfDbContext dbContext, CancellationToken ct)
    {
        // A copy tracked since it was enqueued or last claimed would hide what other workers wrote to the row.
        DetachOutboxMessages(dbContext);
        try
        {
            TransactionalOutboxMessage? claimed = await dbContext.PersistAuditedChangesAsync(
                async token =>
                {
                    if (dbContext.Database.IsNpgsql())
                    {
                        await dbContext.Database
                            .ExecuteSqlAsync(
                                $"SELECT pg_advisory_xact_lock(hashtextextended('etmf.completeness_outbox|' || current_setting('cadence.tenant_id', true), 0))",
                                token)
                            .ConfigureAwait(false);
                    }

                    DateTimeOffset now = clock.UtcNow;
                    TransactionalOutboxMessage? next = await dbContext.TransactionalOutbox
                        .Where(m => m.EventType == OutboxEventType
                                    && m.DispatchedAt == null
                                    && m.Attempts < MaxDeliveryAttempts
                                    && (EF.Property<DateTimeOffset?>(m, EtmfDbContext.OutboxNextAttemptAt) == null
                                        || EF.Property<DateTimeOffset?>(m, EtmfDbContext.OutboxNextAttemptAt) <= now)
                                    && !dbContext.TransactionalOutbox.Any(o =>
                                        o.EventType == OutboxEventType
                                        && o.AggregateId == m.AggregateId
                                        && o.DispatchedAt == null
                                        && EF.Property<DateTimeOffset?>(o, EtmfDbContext.OutboxLeaseExpiresAt) > now))
                        .OrderBy(m => m.CreatedAt)
                        .ThenBy(m => m.Id)
                        .FirstOrDefaultAsync(token)
                        .ConfigureAwait(false);
                    if (next is null)
                    {
                        return null;
                    }

                    // The attempt counts from here, so a message that kills its worker still runs out of attempts.
                    next.Attempts++;
                    next.LastError = $"Attempt {next.Attempts} started; no outcome recorded.";
                    dbContext.Entry(next).Property<DateTimeOffset?>(EtmfDbContext.OutboxLeaseExpiresAt).CurrentValue = now + LeaseDuration;
                    dbContext.Entry(next).Property<DateTimeOffset?>(EtmfDbContext.OutboxNextAttemptAt).CurrentValue = null;
                    return next;
                },
                ct).ConfigureAwait(false);

            return claimed is null
                ? null
                : new ClaimedMessage(claimed.Id, claimed.Payload, claimed.Attempts, ReadVersion(dbContext, claimed));
        }
        catch (DbUpdateConcurrencyException)
        {
            // The previous holder recorded its outcome between the read and the write. The next pass sees the result.
            return null;
        }
        finally
        {
            DetachOutboxMessages(dbContext);
        }
    }

    private async Task<WebhookDeliveryResult> DeliverClaimedAsync(
        EtmfDbContext dbContext,
        ClaimedMessage claimed,
        CancellationToken ct)
    {
        CompletenessOutboxEnvelope? envelope;
        try
        {
            envelope = JsonSerializer.Deserialize<CompletenessOutboxEnvelope>(claimed.Payload, OutboxJsonOptions);
        }
        catch (JsonException ex)
        {
            return WebhookDeliveryResult.Terminal($"Malformed outbox payload ({ex.Message})");
        }

        if (envelope is null || string.IsNullOrWhiteSpace(envelope.StudyCode))
        {
            return WebhookDeliveryResult.Terminal("Missing study_id in outbox payload.");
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

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(DeliveryTimeout);
        try
        {
            return await DeliverSiteActivationCompletenessAsync(
                dbContext,
                envelope.StudyCode,
                envelope.SiteCode,
                envelope.TenantCode,
                envelope.ReasonForChange,
                reviewContext,
                deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return WebhookDeliveryResult.Transient($"Timeout: no answer within {DeliveryTimeout.TotalSeconds:F0} seconds.");
        }
    }

    /// <summary>
    /// Records what happened and gives up the lease. The row version read at the claim must still be current: if the
    /// lease ran out and another worker claimed the row, this worker's outcome is dropped and the method returns false.
    /// </summary>
    private async Task<bool> RecordOutcomeAsync(
        EtmfDbContext dbContext,
        ClaimedMessage claimed,
        WebhookDeliveryResult outcome,
        CancellationToken ct)
    {
        try
        {
            return await dbContext.PersistAuditedChangesAsync(
                async token =>
                {
                    TransactionalOutboxMessage? message = await dbContext.TransactionalOutbox
                        .SingleOrDefaultAsync(
                            m => m.Id == claimed.Id
                                 && EF.Property<long>(m, StandaloneConcurrencyTokenInterceptor.ShadowVersionPropertyName) == claimed.Version,
                            token)
                        .ConfigureAwait(false);
                    if (message is null)
                    {
                        return false;
                    }

                    dbContext.Entry(message).Property<DateTimeOffset?>(EtmfDbContext.OutboxLeaseExpiresAt).CurrentValue = null;
                    ApplyOutcome(dbContext, message, outcome);
                    return true;
                },
                ct).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            return false;
        }
        finally
        {
            DetachOutboxMessages(dbContext);
        }
    }

    private void ApplyOutcome(EtmfDbContext dbContext, TransactionalOutboxMessage message, WebhookDeliveryResult outcome)
    {
        switch (outcome.Kind)
        {
            case WebhookDeliveryOutcomeKind.Delivered:
            case WebhookDeliveryOutcomeKind.NoOp:
                message.DispatchedAt = clock.UtcNow;
                message.LastError = null;
                break;

            case WebhookDeliveryOutcomeKind.TerminalFailure:
                message.Attempts = MaxDeliveryAttempts;
                message.LastError = TruncateError($"DEAD_LETTER: {outcome.ErrorDetail}");
                logger.LogError(
                    "Dead-lettering eTMF completeness outbox message {OutboxId} for study {StudyId}: {ErrorDetail}",
                    message.Id,
                    message.AggregateId,
                    outcome.ErrorDetail);
                break;

            default:
                message.LastError = TruncateError(outcome.ErrorDetail);
                dbContext.Entry(message).Property<DateTimeOffset?>(EtmfDbContext.OutboxNextAttemptAt).CurrentValue =
                    clock.UtcNow + RetryDelay(message.Attempts);
                if (message.Attempts >= MaxDeliveryAttempts)
                {
                    logger.LogError(
                        "eTMF completeness outbox message {OutboxId} for study {StudyId} exhausted {MaxAttempts} attempts: {ErrorDetail}",
                        message.Id,
                        message.AggregateId,
                        MaxDeliveryAttempts,
                        outcome.ErrorDetail);
                }

                break;
        }
    }

    private static long ReadVersion(EtmfDbContext dbContext, TransactionalOutboxMessage message) =>
        dbContext.Entry(message).Property<long>(StandaloneConcurrencyTokenInterceptor.ShadowVersionPropertyName).CurrentValue;

    private static void DetachOutboxMessages(EtmfDbContext dbContext)
    {
        foreach (var entry in dbContext.ChangeTracker.Entries<TransactionalOutboxMessage>()
                     .Where(e => e.State is EntityState.Unchanged or EntityState.Modified)
                     .ToList())
        {
            entry.State = EntityState.Detached;
        }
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

    /// <summary>A leased message. <paramref name="Version"/> is the row version the claim wrote.</summary>
    private sealed record ClaimedMessage(Guid Id, string Payload, int Attempt, long Version);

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
