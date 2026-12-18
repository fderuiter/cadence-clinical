using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Time;
using Cadence.Security.Rbac;

namespace Cadence.Core.GxP.Audit;

/// <summary>Outcome of a consent-governed disclosure policy evaluation (CORE-FEAT-785, CORE-AMB-731).</summary>
public enum ConsentDisclosureOutcome
{
    /// <summary>Disclosure was permitted by active consent and policy rules.</summary>
    Permitted = 0,

    /// <summary>Disclosure was denied by consent directive, withdrawal, or policy restriction.</summary>
    Denied = 1
}

/// <summary>
/// Permitted policy context recorded alongside a consent disclosure decision.
/// Captures governance metadata without embedding restricted clinical payloads.
/// </summary>
public sealed record ConsentDisclosurePolicyContext(
    string PolicyId,
    string PolicyVersion,
    string PurposeOfUse,
    string? ConsentDirectiveId = null,
    IReadOnlyList<string>? DataCategories = null,
    string? DenialCode = null);

/// <summary>Input to record a consent-governed disclosure decision (permitted or policy-denied).</summary>
public sealed record ConsentDisclosureEvaluationRequest(
    ClinicalTenantId TenantId,
    Guid StudyKey,
    Guid? SiteKey,
    Guid ParticipantKey,
    string ActorId,
    string RecipientId,
    ConsentDisclosureOutcome Outcome,
    ConsentDisclosurePolicyContext PolicyContext,
    string ReasonForChange,
    string? DelegatedClientId = null);

/// <summary>
/// Immutable Merkle-chained audit record for a consent-governed disclosure decision.
/// </summary>
public sealed record ConsentDisclosureAuditRecord(
    Guid DecisionId,
    Guid AuditEntryId,
    ClinicalTenantId TenantId,
    Guid StudyKey,
    Guid? SiteKey,
    Guid ParticipantKey,
    string ActorId,
    string? DelegatedClientId,
    string RecipientId,
    ConsentDisclosureOutcome Outcome,
    ConsentDisclosurePolicyContext PolicyContext,
    string ReasonForChange,
    DateTimeOffset EvaluatedAtUtc,
    string PredecessorHash,
    string BlockHash);

/// <summary>
/// Caller authorization scope for querying consent disclosure audit records.
/// Unrelated or unauthorized callers receive zero protected decision details, counts, or identifiers.
/// </summary>
/// <param name="TenantId">Strongly-typed tenant scope identifier.</param>
/// <param name="CallerActorId">Authenticated caller actor identifier.</param>
/// <param name="HasGovernanceAuditPrivilege">True when caller holds a canonical governance audit role.</param>
/// <param name="StudyKey">Optional study key filter.</param>
/// <param name="SiteKey">Optional site key filter.</param>
/// <param name="ParticipantKey">Optional participant key filter.</param>
/// <param name="AuthorizedStudyKeys">Study keys authorized for non-governance callers.</param>
/// <param name="AuthorizedSiteKeys">Site keys authorized for site-scoped non-governance callers.</param>
/// <param name="AuthorizedParticipantKeys">Optional participant keys authorized for caller.</param>
/// <param name="FromUtc">Optional inclusive lower UTC timestamp bound.</param>
/// <param name="ToUtc">Optional inclusive upper UTC timestamp bound.</param>
/// <param name="Limit">Maximum records to return (clamped to 1..500).</param>
/// <param name="SiteScopeUnrestricted">
/// When <c>false</c> (default, fail-closed), non-governance callers must supply explicit
/// <paramref name="AuthorizedSiteKeys"/> containing each record's non-null <c>SiteKey</c>.
/// Set to <c>true</c> only for verified study-wide all-site staff callers.
/// </param>
public sealed record ConsentDisclosureAuditQuery(
    ClinicalTenantId TenantId,
    string CallerActorId,
    bool HasGovernanceAuditPrivilege,
    Guid? StudyKey = null,
    Guid? SiteKey = null,
    Guid? ParticipantKey = null,
    IReadOnlySet<Guid>? AuthorizedStudyKeys = null,
    IReadOnlySet<Guid>? AuthorizedSiteKeys = null,
    IReadOnlySet<Guid>? AuthorizedParticipantKeys = null,
    DateTimeOffset? FromUtc = null,
    DateTimeOffset? ToUtc = null,
    int Limit = 100,
    bool SiteScopeUnrestricted = false)
{
    /// <summary>
    /// Evaluates whether <paramref name="roles"/> includes a canonical governance audit role
    /// (<c>auditor</c>, <c>inspector</c>, <c>regulatory_inspector</c>, or <c>sysadmin</c>)
    /// via <see cref="RoleNormalization.GetNormalizedRoles"/>.
    /// </summary>
    /// <param name="roles">Raw or normalized role claims held by the caller.</param>
    /// <returns><c>true</c> when any normalized role grants tenant-scoped governance audit visibility.</returns>
    public static bool HasCanonicalGovernanceAuditPrivilege(IEnumerable<string>? roles)
    {
        IReadOnlyList<string> normalizedRoles = RoleNormalization.GetNormalizedRoles(roles);
        return normalizedRoles.Any(static role =>
            RoleNormalization.AUDITOR_ROLES.Contains(role)
            || string.Equals(role, RoleNormalization.ROLE_SYSADMIN, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>
/// Result of querying consent disclosure audit records under zero-leak caller masking.
/// </summary>
public sealed record ConsentDisclosureAuditQueryResult(
    IReadOnlyList<ConsentDisclosureAuditRecord> Items,
    bool Masked);

/// <summary>
/// Append-only consent disclosure decision auditing service backed by <see cref="IGxPMerkleAuditService"/>
/// with strict zero-leak retrieval masking (CORE-FEAT-785, CORE-AMB-731).
/// </summary>
public interface IConsentDisclosureAuditService
{
    /// <summary>Asynchronously records an immutable Merkle-chained audit entry for a permitted or policy-denied disclosure decision.</summary>
    /// <param name="request">Disclosure decision evaluation inputs.</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    Task<ConsentDisclosureAuditRecord> RecordDecisionAsync(
        ConsentDisclosureEvaluationRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Asynchronously queries consent disclosure audit records visible to the caller's tenant and scope.
    /// Unrelated or unauthorized callers receive an empty result without leaking counts or identifiers.
    /// </summary>
    /// <param name="query">Caller authorization scope and filters.</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    Task<ConsentDisclosureAuditQueryResult> QueryDecisionsAsync(
        ConsentDisclosureAuditQuery query,
        CancellationToken cancellationToken = default);

    /// <summary>Asynchronously verifies Merkle chain integrity for all consent disclosure audit entries in the tenant.</summary>
    /// <param name="tenantId">Strongly-typed tenant scope identifier.</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    Task<GxPAuditVerificationResult> VerifyIntegrityAsync(
        ClinicalTenantId tenantId,
        CancellationToken cancellationToken = default);

    /// <summary>Records an immutable Merkle-chained audit entry for a permitted or policy-denied disclosure decision.</summary>
    ConsentDisclosureAuditRecord RecordDecision(ConsentDisclosureEvaluationRequest request) =>
        Task.Run(() => RecordDecisionAsync(request, CancellationToken.None)).GetAwaiter().GetResult();

    /// <summary>
    /// Queries consent disclosure audit records visible to the caller's tenant and scope.
    /// Unrelated or unauthorized callers receive an empty result without leaking counts or identifiers.
    /// </summary>
    ConsentDisclosureAuditQueryResult QueryDecisions(ConsentDisclosureAuditQuery query) =>
        Task.Run(() => QueryDecisionsAsync(query, CancellationToken.None)).GetAwaiter().GetResult();

    /// <summary>Verifies Merkle chain integrity for all consent disclosure audit entries in the tenant.</summary>
    GxPAuditVerificationResult VerifyIntegrity(ClinicalTenantId tenantId) =>
        Task.Run(() => VerifyIntegrityAsync(tenantId, CancellationToken.None)).GetAwaiter().GetResult();
}

internal sealed class ConsentDisclosureAuditService(
    IGxPMerkleAuditService merkleAudit,
    IGxPClock clock) : IConsentDisclosureAuditService
{
    public const string AuditEntityName = "ConsentDisclosureDecision";

    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    private readonly ConcurrentDictionary<ClinicalTenantId, List<ConsentDisclosureAuditRecord>> _recordsByTenant = new();
    private readonly ConcurrentDictionary<ClinicalTenantId, object> _locks = new();

    public Task<ConsentDisclosureAuditRecord> RecordDecisionAsync(
        ConsentDisclosureEvaluationRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(RecordDecision(request));
    }

    public Task<ConsentDisclosureAuditQueryResult> QueryDecisionsAsync(
        ConsentDisclosureAuditQuery query,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(QueryDecisions(query));
    }

    public Task<GxPAuditVerificationResult> VerifyIntegrityAsync(
        ClinicalTenantId tenantId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(VerifyIntegrity(tenantId));
    }

    public ConsentDisclosureAuditRecord RecordDecision(ConsentDisclosureEvaluationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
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

        DateTimeOffset evaluatedAtUtc = clock.UtcNow;
        Guid decisionId = Guid.CreateVersion7();
        string actorId = request.ActorId.Trim();
        string recipientId = request.RecipientId.Trim();
        string? delegatedClientId = string.IsNullOrWhiteSpace(request.DelegatedClientId)
            ? null
            : request.DelegatedClientId.Trim();
        string reason = request.ReasonForChange.Trim();

        IReadOnlyList<string>? normalizedCategories = request.PolicyContext.DataCategories is { Count: > 0 }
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
                policy = normalizedPolicy
            },
            SerializerOptions);

        GxPAuditChainEntry chainEntry = merkleAudit.Append(new GxPAuditEntryInput(
            TenantId: request.TenantId,
            ActorId: actorId,
            Action: action,
            EntityName: AuditEntityName,
            EntityKey: $"{request.StudyKey:D}:{request.ParticipantKey:D}:{decisionId:D}",
            ReasonForChange: reason,
            PayloadJson: payloadJson,
            OccurredAtUtc: evaluatedAtUtc));

        var record = new ConsentDisclosureAuditRecord(
            DecisionId: decisionId,
            AuditEntryId: chainEntry.EntryId,
            TenantId: request.TenantId,
            StudyKey: request.StudyKey,
            SiteKey: request.SiteKey,
            ParticipantKey: request.ParticipantKey,
            ActorId: actorId,
            DelegatedClientId: delegatedClientId,
            RecipientId: recipientId,
            Outcome: request.Outcome,
            PolicyContext: normalizedPolicy,
            ReasonForChange: reason,
            EvaluatedAtUtc: chainEntry.OccurredAtUtc,
            PredecessorHash: chainEntry.PredecessorHash,
            BlockHash: chainEntry.BlockHash);

        object gate = _locks.GetOrAdd(request.TenantId, static _ => new object());
        lock (gate)
        {
            List<ConsentDisclosureAuditRecord> list = _recordsByTenant.GetOrAdd(request.TenantId, static _ => []);
            list.Add(record);
        }

        return record;
    }

    public ConsentDisclosureAuditQueryResult QueryDecisions(ConsentDisclosureAuditQuery query)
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

        List<ConsentDisclosureAuditRecord> snapshot;
        object gate = _locks.GetOrAdd(query.TenantId, static _ => new object());
        lock (gate)
        {
            if (!_recordsByTenant.TryGetValue(query.TenantId, out List<ConsentDisclosureAuditRecord>? list) || list.Count == 0)
            {
                return new ConsentDisclosureAuditQueryResult([], Masked: false);
            }

            snapshot = [.. list];
        }

        var visible = new List<ConsentDisclosureAuditRecord>();
        bool anyMasked = false;

        foreach (ConsentDisclosureAuditRecord record in snapshot)
        {
            if (query.StudyKey is { } studyFilter && record.StudyKey != studyFilter)
            {
                continue;
            }

            if (query.SiteKey is { } siteFilter && record.SiteKey != siteFilter)
            {
                continue;
            }

            if (query.ParticipantKey is { } participantFilter && record.ParticipantKey != participantFilter)
            {
                continue;
            }

            if (query.FromUtc is { } fromUtc && record.EvaluatedAtUtc < fromUtc)
            {
                continue;
            }

            if (query.ToUtc is { } toUtc && record.EvaluatedAtUtc > toUtc)
            {
                continue;
            }

            if (!IsAuthorizedToView(query, record))
            {
                anyMasked = true;
                continue;
            }

            visible.Add(record);
        }

        IReadOnlyList<ConsentDisclosureAuditRecord> page = visible
            .OrderByDescending(static r => r.EvaluatedAtUtc)
            .ThenByDescending(static r => r.DecisionId)
            .Take(limit)
            .ToArray();

        return new ConsentDisclosureAuditQueryResult(page, Masked: anyMasked && page.Count == 0);
    }

    public GxPAuditVerificationResult VerifyIntegrity(ClinicalTenantId tenantId) =>
        merkleAudit.VerifyChain(tenantId, AuditEntityName);

    private static bool IsAuthorizedToView(ConsentDisclosureAuditQuery query, ConsentDisclosureAuditRecord record)
    {
        if (query.HasGovernanceAuditPrivilege)
        {
            return true;
        }

        bool studyAllowed = query.AuthorizedStudyKeys is not null && query.AuthorizedStudyKeys.Contains(record.StudyKey);
        if (!studyAllowed)
        {
            return false;
        }

        if (!query.SiteScopeUnrestricted)
        {
            if (record.SiteKey is not { } requiredSiteKey
                || query.AuthorizedSiteKeys is null
                || !query.AuthorizedSiteKeys.Contains(requiredSiteKey))
            {
                return false;
            }
        }
        else if (record.SiteKey is { } siteKey
            && query.AuthorizedSiteKeys is not null
            && !query.AuthorizedSiteKeys.Contains(siteKey))
        {
            return false;
        }

        if (query.AuthorizedParticipantKeys is not null
            && !query.AuthorizedParticipantKeys.Contains(record.ParticipantKey))
        {
            return false;
        }

        return true;
    }
}
