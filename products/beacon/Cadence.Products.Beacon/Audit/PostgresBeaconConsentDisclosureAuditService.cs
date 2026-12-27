using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Time;
using Cadence.Products.Beacon.Persistence;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Products.Beacon.Audit;

/// <summary>
/// Durable PostgreSQL-backed <see cref="IConsentDisclosureAuditService"/> persisting append-only
/// disclosure decisions into <c>beacon.consent_disclosure_audit_records</c> and chaining Merkle audit
/// entries into <c>beacon.audit_log_entries</c> under entity <c>"ConsentDisclosureDecision"</c>
/// (CORE-FEAT-785, CORE-AMB-731).
/// </summary>
public sealed class PostgresBeaconConsentDisclosureAuditService(
    IServiceScopeFactory scopeFactory,
    IGxPMerkleAuditService<BeaconDbContext> merkleAudit,
    IGxPClock clock) : IConsentDisclosureAuditService
{
    /// <summary>Canonical Merkle audit entity name for consent disclosure decisions.</summary>
    public const string AuditEntityName = "ConsentDisclosureDecision";

    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    private readonly IServiceScopeFactory _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
    private readonly IGxPMerkleAuditService<BeaconDbContext> _merkleAudit = merkleAudit ?? throw new ArgumentNullException(nameof(merkleAudit));
    private readonly IGxPClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));

    /// <inheritdoc />
    public ConsentDisclosureAuditRecord RecordDecision(ConsentDisclosureEvaluationRequest request) =>
        Task.Run(() => RecordDecisionAsync(request, CancellationToken.None)).GetAwaiter().GetResult();

    /// <inheritdoc />
    public ConsentDisclosureAuditQueryResult QueryDecisions(ConsentDisclosureAuditQuery query) =>
        Task.Run(() => QueryDecisionsAsync(query, CancellationToken.None)).GetAwaiter().GetResult();

    /// <inheritdoc />
    public GxPAuditVerificationResult VerifyIntegrity(ClinicalTenantId tenantId) =>
        Task.Run(() => VerifyIntegrityAsync(tenantId, CancellationToken.None)).GetAwaiter().GetResult();

    /// <summary>Asynchronously persists a Merkle-chained consent disclosure decision in <see cref="BeaconDbContext"/>.</summary>
    /// <param name="request">Disclosure decision evaluation inputs.</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    public async Task<ConsentDisclosureAuditRecord> RecordDecisionAsync(
        ConsentDisclosureEvaluationRequest request,
        CancellationToken cancellationToken = default)
    {
        await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
        BeaconDbContext db = scope.ServiceProvider.GetRequiredService<BeaconDbContext>();

        return await db.ExecuteGxPProductWriteAsync(
            ct => StageDecisionAsync(db, request, ct),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Stages a consent disclosure decision and its Merkle audit entry on the caller's <paramref name="db"/>, so both commit
    /// with the transaction that evaluated the participant's consent.
    /// </summary>
    /// <param name="db">Context whose <c>ExecuteGxPProductWriteAsync</c> transaction the decision joins.</param>
    /// <param name="request">Disclosure decision evaluation inputs.</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    public async Task<ConsentDisclosureAuditRecord> StageDecisionAsync(
        BeaconDbContext db,
        ConsentDisclosureEvaluationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(request);
        ValidateRequest(request);

        DateTimeOffset evaluatedAtUtc = _clock.UtcNow;
        Guid decisionId = Guid.CreateVersion7();
        string actorId = request.ActorId.Trim();
        string recipientId = request.RecipientId.Trim();
        string? delegatedClientId = string.IsNullOrWhiteSpace(request.DelegatedClientId)
            ? null
            : request.DelegatedClientId.Trim();
        string reason = request.ReasonForChange.Trim();

        string[]? normalizedCategories = request.PolicyContext.DataCategories is { Count: > 0 }
            ? request.PolicyContext.DataCategories
                .Where(static c => !string.IsNullOrWhiteSpace(c))
                .Select(static c => c.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(static c => c, StringComparer.OrdinalIgnoreCase)
                .ToArray()
            : null;

        var normalizedPolicy = new ConsentDisclosurePolicyContext(
            PolicyId: request.PolicyContext.PolicyId.Trim(),
            PolicyVersion: request.PolicyContext.PolicyVersion.Trim(),
            PurposeOfUse: request.PolicyContext.PurposeOfUse.Trim(),
            ConsentDirectiveId: string.IsNullOrWhiteSpace(request.PolicyContext.ConsentDirectiveId)
                ? null
                : request.PolicyContext.ConsentDirectiveId.Trim(),
            DataCategories: normalizedCategories,
            DenialCode: string.IsNullOrWhiteSpace(request.PolicyContext.DenialCode)
                ? null
                : request.PolicyContext.DenialCode.Trim());

        string action = request.Outcome == ConsentDisclosureOutcome.Permitted
            ? "DISCLOSURE_PERMITTED"
            : "DISCLOSURE_DENIED";

        string payloadJson = JsonSerializer.Serialize(
            new
            {
                decisionId,
                studyKey = request.StudyKey,
                siteKey = request.SiteKey,
                participantKey = request.ParticipantKey,
                recipientId,
                delegatedClientId,
                outcome = request.Outcome.ToString(),
                policy = normalizedPolicy,
            },
            SerializerOptions);

        string? categoriesJson = normalizedCategories is { Length: > 0 }
            ? JsonSerializer.Serialize(normalizedCategories, SerializerOptions)
            : null;

        GxPAuditChainEntry chainEntry = await _merkleAudit.StageAppendAsync(
            db,
            new GxPAuditEntryInput(
                TenantId: request.TenantId,
                ActorId: actorId,
                Action: action,
                EntityName: AuditEntityName,
                EntityKey: $"{request.StudyKey:D}:{request.ParticipantKey:D}:{decisionId:D}",
                ReasonForChange: reason,
                PayloadJson: payloadJson,
                OccurredAtUtc: evaluatedAtUtc),
            cancellationToken).ConfigureAwait(false);

        var entity = new BeaconConsentDisclosureAuditRecord
        {
            Id = decisionId,
            TenantId = request.TenantId,
            StudyKey = request.StudyKey,
            SiteKey = request.SiteKey,
            ParticipantKey = request.ParticipantKey,
            AuditEntryId = chainEntry.EntryId,
            ActorId = actorId,
            DelegatedClientId = delegatedClientId,
            RecipientId = recipientId,
            Outcome = request.Outcome.ToString(),
            PolicyId = normalizedPolicy.PolicyId,
            PolicyVersion = normalizedPolicy.PolicyVersion,
            PurposeOfUse = normalizedPolicy.PurposeOfUse,
            ConsentDirectiveId = normalizedPolicy.ConsentDirectiveId,
            DataCategoriesJson = categoriesJson,
            DenialCode = normalizedPolicy.DenialCode,
            ReasonForChange = reason,
            EvaluatedAtUtc = chainEntry.OccurredAtUtc,
            PredecessorHash = chainEntry.PredecessorHash,
            BlockHash = chainEntry.BlockHash,
            CreatedAt = chainEntry.OccurredAtUtc.UtcDateTime,
            CreatedBy = actorId,
            VersionIndex = 1,
        };

        db.ConsentDisclosureAuditRecords.Add(entity);

        return new ConsentDisclosureAuditRecord(
            DecisionId: entity.Id,
            AuditEntryId: entity.AuditEntryId,
            TenantId: entity.TenantId,
            StudyKey: entity.StudyKey,
            SiteKey: entity.SiteKey,
            ParticipantKey: entity.ParticipantKey,
            ActorId: entity.ActorId,
            DelegatedClientId: entity.DelegatedClientId,
            RecipientId: entity.RecipientId,
            Outcome: request.Outcome,
            PolicyContext: normalizedPolicy,
            ReasonForChange: entity.ReasonForChange,
            EvaluatedAtUtc: entity.EvaluatedAtUtc,
            PredecessorHash: entity.PredecessorHash,
            BlockHash: entity.BlockHash);
    }

    /// <summary>Asynchronously queries consent disclosure audit records visible to the caller's tenant and scope.</summary>
    /// <param name="query">Caller authorization scope and filters.</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    public async Task<ConsentDisclosureAuditQueryResult> QueryDecisionsAsync(
        ConsentDisclosureAuditQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.TenantId.IsEmpty || string.IsNullOrWhiteSpace(query.CallerActorId))
        {
            return new ConsentDisclosureAuditQueryResult([], Masked: true);
        }

        if (query.FromUtc is { } from && query.ToUtc is { } to && from > to)
        {
            throw new ArgumentException("FromUtc must be less than or equal to ToUtc.", nameof(query));
        }

        int limit = Math.Clamp(query.Limit <= 0 ? 100 : query.Limit, 1, 500);

        await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
        BeaconDbContext db = scope.ServiceProvider.GetRequiredService<BeaconDbContext>();

        IQueryable<BeaconConsentDisclosureAuditRecord> baseQuery = db.ConsentDisclosureAuditRecords
            .AsNoTracking()
            .Where(r => r.TenantId == query.TenantId);

        if (query.StudyKey is { } studyFilter)
        {
            baseQuery = baseQuery.Where(r => r.StudyKey == studyFilter);
        }

        if (query.SiteKey is { } siteFilter)
        {
            baseQuery = baseQuery.Where(r => r.SiteKey == siteFilter);
        }

        if (query.ParticipantKey is { } participantFilter)
        {
            baseQuery = baseQuery.Where(r => r.ParticipantKey == participantFilter);
        }

        if (query.FromUtc is { } fromUtc)
        {
            baseQuery = baseQuery.Where(r => r.EvaluatedAtUtc >= fromUtc);
        }

        if (query.ToUtc is { } toUtc)
        {
            baseQuery = baseQuery.Where(r => r.EvaluatedAtUtc <= toUtc);
        }

        IQueryable<BeaconConsentDisclosureAuditRecord> authorizedQuery = baseQuery;

        if (!query.HasGovernanceAuditPrivilege)
        {
            if (query.AuthorizedStudyKeys is null || query.AuthorizedStudyKeys.Count == 0)
            {
                bool anyExists = await baseQuery.AnyAsync(cancellationToken).ConfigureAwait(false);
                return new ConsentDisclosureAuditQueryResult([], Masked: anyExists);
            }

            Guid[] allowedStudies = [.. query.AuthorizedStudyKeys];
            authorizedQuery = authorizedQuery.Where(r => allowedStudies.Contains(r.StudyKey));

            if (!query.SiteScopeUnrestricted)
            {
                if (query.AuthorizedSiteKeys is null || query.AuthorizedSiteKeys.Count == 0)
                {
                    bool anyExists = await baseQuery.AnyAsync(cancellationToken).ConfigureAwait(false);
                    return new ConsentDisclosureAuditQueryResult([], Masked: anyExists);
                }

                Guid[] allowedSites = [.. query.AuthorizedSiteKeys];
                authorizedQuery = authorizedQuery.Where(r => r.SiteKey.HasValue && allowedSites.Contains(r.SiteKey.Value));
            }
            else if (query.AuthorizedSiteKeys is { Count: > 0 })
            {
                Guid[] allowedSites = [.. query.AuthorizedSiteKeys];
                authorizedQuery = authorizedQuery.Where(r => !r.SiteKey.HasValue || allowedSites.Contains(r.SiteKey.Value));
            }
            else if (query.AuthorizedSiteKeys is { Count: 0 })
            {
                authorizedQuery = authorizedQuery.Where(r => !r.SiteKey.HasValue);
            }

            if (query.AuthorizedParticipantKeys is not null)
            {
                if (query.AuthorizedParticipantKeys.Count == 0)
                {
                    bool anyExists = await baseQuery.AnyAsync(cancellationToken).ConfigureAwait(false);
                    return new ConsentDisclosureAuditQueryResult([], Masked: anyExists);
                }

                Guid[] allowedParticipants = [.. query.AuthorizedParticipantKeys];
                authorizedQuery = authorizedQuery.Where(r => allowedParticipants.Contains(r.ParticipantKey));
            }
        }

        List<BeaconConsentDisclosureAuditRecord> rows = await authorizedQuery
            .OrderByDescending(r => r.EvaluatedAtUtc)
            .ThenByDescending(r => r.Id)
            .Take(limit)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        bool masked = rows.Count == 0
            && !query.HasGovernanceAuditPrivilege
            && await baseQuery.AnyAsync(cancellationToken).ConfigureAwait(false);

        return new ConsentDisclosureAuditQueryResult(
            rows.Select(ToContractRecord).ToArray(),
            Masked: masked);
    }

    /// <summary>Asynchronously verifies Merkle chain integrity for consent disclosure audit entries in <paramref name="tenantId"/>.</summary>
    /// <param name="tenantId">Strongly-typed tenant scope identifier.</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    public Task<GxPAuditVerificationResult> VerifyIntegrityAsync(
        ClinicalTenantId tenantId,
        CancellationToken cancellationToken = default) =>
        _merkleAudit.VerifyChainAsync(tenantId, AuditEntityName, cancellationToken);

    private static void ValidateRequest(ConsentDisclosureEvaluationRequest request)
    {
        if (request.TenantId.IsEmpty)
        {
            throw new ArgumentException("TenantId must be non-empty.", nameof(request));
        }

        if (request.StudyKey == Guid.Empty)
        {
            throw new ArgumentException("StudyKey must be non-empty.", nameof(request));
        }

        if (request.ParticipantKey == Guid.Empty)
        {
            throw new ArgumentException("ParticipantKey must be non-empty.", nameof(request));
        }

        if (string.IsNullOrWhiteSpace(request.ActorId)
            || string.Equals(request.ActorId.Trim(), "system", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("ActorId must be a non-empty authenticated identity and never 'system'.", nameof(request));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(request.RecipientId);
        ArgumentNullException.ThrowIfNull(request.PolicyContext);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.PolicyContext.PolicyId);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.PolicyContext.PolicyVersion);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.PolicyContext.PurposeOfUse);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ReasonForChange);
    }

    private static ConsentDisclosureAuditRecord ToContractRecord(BeaconConsentDisclosureAuditRecord entity)
    {
        ConsentDisclosureOutcome outcome = Enum.TryParse<ConsentDisclosureOutcome>(entity.Outcome, ignoreCase: true, out ConsentDisclosureOutcome parsed)
            ? parsed
            : ConsentDisclosureOutcome.Denied;

        IReadOnlyList<string>? dataCategories = string.IsNullOrWhiteSpace(entity.DataCategoriesJson)
            ? null
            : JsonSerializer.Deserialize<string[]>(entity.DataCategoriesJson, SerializerOptions);

        return new ConsentDisclosureAuditRecord(
            DecisionId: entity.Id,
            AuditEntryId: entity.AuditEntryId,
            TenantId: entity.TenantId,
            StudyKey: entity.StudyKey,
            SiteKey: entity.SiteKey,
            ParticipantKey: entity.ParticipantKey,
            ActorId: entity.ActorId,
            DelegatedClientId: entity.DelegatedClientId,
            RecipientId: entity.RecipientId,
            Outcome: outcome,
            PolicyContext: new ConsentDisclosurePolicyContext(
                PolicyId: entity.PolicyId,
                PolicyVersion: entity.PolicyVersion,
                PurposeOfUse: entity.PurposeOfUse,
                ConsentDirectiveId: entity.ConsentDirectiveId,
                DataCategories: dataCategories,
                DenialCode: entity.DenialCode),
            ReasonForChange: entity.ReasonForChange,
            EvaluatedAtUtc: entity.EvaluatedAtUtc,
            PredecessorHash: entity.PredecessorHash,
            BlockHash: entity.BlockHash);
    }
}
