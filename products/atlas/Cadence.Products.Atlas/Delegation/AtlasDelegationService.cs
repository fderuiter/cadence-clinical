using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Signatures;
using Cadence.Core.GxP.Time;
using Cadence.Products.Atlas.Contracts;
using Cadence.Products.Atlas.Persistence;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Atlas.Delegation;

/// <summary>
/// Live in-process Delegation of Authority (DoA) service persisted in <see cref="AtlasDbContext"/>,
/// invoking Core <see cref="IGxPAuthorityStore"/> and <see cref="IGxPAuthorityEvaluator"/> directly
/// with sub-second propagation verification, 21 CFR Part 11 e-signature binding, and blinding isolation against <c>allocate.*</c>.
/// </summary>
public sealed class AtlasDelegationService(
    AtlasDbContext db,
    IGxPAuthorityStore authorityStore,
    IGxPAuthorityEvaluator authorityEvaluator,
    IGxPClock clock,
    IGxPMerkleAuditService<AtlasDbContext> auditService,
    IGxPESignatureService signatureService) : IAtlasDelegationService
{
    private static readonly IReadOnlySet<string> EmptySet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    private readonly AtlasDbContext _db = db ?? throw new ArgumentNullException(nameof(db));
    private readonly IGxPAuthorityStore _authorityStore = authorityStore ?? throw new ArgumentNullException(nameof(authorityStore));
    private readonly IGxPAuthorityEvaluator _authorityEvaluator = authorityEvaluator ?? throw new ArgumentNullException(nameof(authorityEvaluator));
    private readonly IGxPClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly IGxPMerkleAuditService<AtlasDbContext> _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));
    private readonly IGxPESignatureService _signatureService = signatureService ?? throw new ArgumentNullException(nameof(signatureService));

    /// <summary>
    /// Returns true when <paramref name="capability"/> targets blinding-sensitive <c>allocate.*</c> or treatment-arm scope.
    /// </summary>
    public static bool IsForbiddenAllocateCapability(string? capability)
    {
        if (string.IsNullOrWhiteSpace(capability))
        {
            return false;
        }

        string normalized = capability.Trim();
        return normalized.StartsWith("allocate.", StringComparison.OrdinalIgnoreCase)
            || normalized.StartsWith("allocate:", StringComparison.OrdinalIgnoreCase)
            || normalized.Contains("treatment_arm", StringComparison.OrdinalIgnoreCase)
            || normalized.Contains("randomization_arm", StringComparison.OrdinalIgnoreCase);
    }

    public async Task<DoaPropagationReceipt> GrantDelegationAsync(
        GxPCallerContext caller,
        DoaAssignmentRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        EnsureValidCallerAndTenant(caller, request.TenantKey);
        ValidateScopeIds(request.StudyKey, request.SiteKey);
        ValidateActorAndCapability(request.AssigneeActorId, request.Capability);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.SignerDisplayName);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.SigningIntent);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ReasonForChange);

        string assignee = request.AssigneeActorId.Trim();
        string capability = request.Capability.Trim();
        string? scopeKey = string.IsNullOrWhiteSpace(request.ScopeKey) ? null : request.ScopeKey.Trim();
        string reason = request.ReasonForChange.Trim();
        Guid recordId = Guid.CreateVersion7();
        DateTimeOffset recordedAtUtc = _clock.UtcNow;

        string digest = ComputeRecordDigest(recordId, request.TenantKey, request.StudyKey, request.SiteKey, assignee, capability, scopeKey, "Active");

        Stopwatch stopwatch = Stopwatch.StartNew();
        _authorityStore.Grant(request.TenantKey, assignee, capability, scopeKey);

        GxPCallerContext probeCaller = CreateProbeCaller(assignee, request.TenantKey);
        bool effectiveNow = await _authorityEvaluator
            .IsAuthorizedAsync(probeCaller, capability, scopeKey, cancellationToken)
            .ConfigureAwait(false);
        stopwatch.Stop();

        double latencyMs = stopwatch.Elapsed.TotalMilliseconds;

        try
        {
            return await _db.ExecuteGxPProductWriteAsync(async ct =>
            {
                GxPSignatureReceipt signature = _signatureService.Sign(new GxPSignatureRequest(
                    request.TenantKey,
                    caller.ActorId,
                    request.SignerDisplayName.Trim(),
                    request.SigningIntent.Trim(),
                    "AtlasDoaAssignmentRecord",
                    recordId.ToString("D"),
                    1,
                    digest,
                    reason,
                    request.SignatureTokenId));

                string payloadJson = JsonSerializer.Serialize(new
                {
                    assignment_record_id = recordId,
                    study_key = request.StudyKey.Value,
                    site_key = request.SiteKey.Value,
                    assignee_actor_id = assignee,
                    capability,
                    scope_key = scopeKey,
                    status = "Active",
                    effective_immediately = effectiveNow,
                    propagation_latency_ms = latencyMs,
                    signature_receipt_id = signature.SignatureId,
                    signature_token_id = signature.SignatureTokenId,
                });

                GxPAuditChainEntry audit = await _auditService.AppendAsync(new GxPAuditEntryInput(
                    request.TenantKey,
                    caller.ActorId,
                    "GRANT_DOA",
                    "AtlasDoaAssignmentRecord",
                    recordId.ToString("D"),
                    reason,
                    payloadJson,
                    recordedAtUtc), ct).ConfigureAwait(false);

                var record = new AtlasDoaAssignmentRecord
                {
                    Id = recordId,
                    TenantId = request.TenantKey,
                    StudyKey = request.StudyKey,
                    SiteKey = request.SiteKey,
                    AssigneeActorId = assignee,
                    Capability = capability,
                    ScopeKey = scopeKey,
                    Status = "Active",
                    EffectiveImmediately = effectiveNow,
                    PropagationLatencyMs = latencyMs,
                    SignatureReceiptId = signature.SignatureId.ToString("D"),
                    AuditBlockHash = audit.BlockHash,
                    RecordedAtUtc = recordedAtUtc,
                    CreatedAt = recordedAtUtc.UtcDateTime,
                    CreatedBy = caller.ActorId,
                    ReasonForChange = reason,
                    VersionIndex = 1,
                };
                await _db.DoaAssignmentRecords.AddAsync(record, ct).ConfigureAwait(false);
                return MapToReceipt(record);
            }, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            _authorityStore.Revoke(request.TenantKey, assignee, capability, scopeKey);
            throw;
        }
    }

    public async Task<DoaPropagationReceipt> RevokeDelegationAsync(
        GxPCallerContext caller,
        DoaRevocationRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        EnsureValidCallerAndTenant(caller, request.TenantKey);
        ValidateScopeIds(request.StudyKey, request.SiteKey);
        ValidateActorAndCapability(request.AssigneeActorId, request.Capability);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.SignerDisplayName);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.SigningIntent);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ReasonForChange);

        string assignee = request.AssigneeActorId.Trim();
        string capability = request.Capability.Trim();
        string? scopeKey = string.IsNullOrWhiteSpace(request.ScopeKey) ? null : request.ScopeKey.Trim();
        string reason = request.ReasonForChange.Trim();
        Guid recordId = Guid.CreateVersion7();
        DateTimeOffset recordedAtUtc = _clock.UtcNow;

        string digest = ComputeRecordDigest(recordId, request.TenantKey, request.StudyKey, request.SiteKey, assignee, capability, scopeKey, "Revoked");

        Stopwatch stopwatch = Stopwatch.StartNew();
        _authorityStore.Revoke(request.TenantKey, assignee, capability, scopeKey);

        GxPCallerContext probeCaller = CreateProbeCaller(assignee, request.TenantKey);
        bool stillAuthorized = await _authorityEvaluator
            .IsAuthorizedAsync(probeCaller, capability, scopeKey, cancellationToken)
            .ConfigureAwait(false);
        stopwatch.Stop();

        bool effectiveImmediately = !stillAuthorized;
        double latencyMs = stopwatch.Elapsed.TotalMilliseconds;

        try
        {
            return await _db.ExecuteGxPProductWriteAsync(async ct =>
            {
                GxPSignatureReceipt signature = _signatureService.Sign(new GxPSignatureRequest(
                    request.TenantKey,
                    caller.ActorId,
                    request.SignerDisplayName.Trim(),
                    request.SigningIntent.Trim(),
                    "AtlasDoaAssignmentRecord",
                    recordId.ToString("D"),
                    2,
                    digest,
                    reason,
                    request.SignatureTokenId));

                string payloadJson = JsonSerializer.Serialize(new
                {
                    assignment_record_id = recordId,
                    study_key = request.StudyKey.Value,
                    site_key = request.SiteKey.Value,
                    assignee_actor_id = assignee,
                    capability,
                    scope_key = scopeKey,
                    status = "Revoked",
                    effective_immediately = effectiveImmediately,
                    propagation_latency_ms = latencyMs,
                    signature_receipt_id = signature.SignatureId,
                    signature_token_id = signature.SignatureTokenId,
                });

                GxPAuditChainEntry audit = await _auditService.AppendAsync(new GxPAuditEntryInput(
                    request.TenantKey,
                    caller.ActorId,
                    "REVOKE_DOA",
                    "AtlasDoaAssignmentRecord",
                    recordId.ToString("D"),
                    reason,
                    payloadJson,
                    recordedAtUtc), ct).ConfigureAwait(false);

                var record = new AtlasDoaAssignmentRecord
                {
                    Id = recordId,
                    TenantId = request.TenantKey,
                    StudyKey = request.StudyKey,
                    SiteKey = request.SiteKey,
                    AssigneeActorId = assignee,
                    Capability = capability,
                    ScopeKey = scopeKey,
                    Status = "Revoked",
                    EffectiveImmediately = effectiveImmediately,
                    PropagationLatencyMs = latencyMs,
                    SignatureReceiptId = signature.SignatureId.ToString("D"),
                    AuditBlockHash = audit.BlockHash,
                    RecordedAtUtc = recordedAtUtc,
                    CreatedAt = recordedAtUtc.UtcDateTime,
                    CreatedBy = caller.ActorId,
                    ReasonForChange = reason,
                    VersionIndex = 1,
                };
                await _db.DoaAssignmentRecords.AddAsync(record, ct).ConfigureAwait(false);
                return MapToReceipt(record);
            }, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            _authorityStore.Grant(request.TenantKey, assignee, capability, scopeKey);
            throw;
        }
    }

    public async Task<IReadOnlyList<DoaPropagationReceipt>> ListDelegationsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalSiteId siteKey,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tenantKey.IsEmpty || studyKey.IsEmpty || siteKey.IsEmpty)
        {
            return [];
        }

        List<AtlasDoaAssignmentRecord> records = await _db.DoaAssignmentRecords
            .AsNoTracking()
            .Where(r => r.TenantId == tenantKey && r.StudyKey == studyKey && r.SiteKey == siteKey)
            .OrderBy(static r => r.RecordedAtUtc)
            .ThenBy(static r => r.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return records.Select(MapToReceipt).ToArray();
    }

    private static DoaPropagationReceipt MapToReceipt(AtlasDoaAssignmentRecord record) =>
        new(
            record.Id,
            record.AssigneeActorId,
            record.Capability,
            record.ScopeKey,
            record.Status,
            record.EffectiveImmediately,
            record.PropagationLatencyMs,
            record.SignatureReceiptId,
            record.AuditBlockHash,
            record.RecordedAtUtc);

    private static GxPCallerContext CreateProbeCaller(string assignee, ClinicalTenantId tenantKey) =>
        new(
            assignee,
            tenantKey,
            new HashSet<string>(["site_coordinator"], StringComparer.OrdinalIgnoreCase),
            EmptySet,
            EmptySet,
            IsParticipant: false,
            ParticipantSubject: null);

    private static void EnsureValidCallerAndTenant(GxPCallerContext caller, ClinicalTenantId tenantKey)
    {
        if (string.IsNullOrWhiteSpace(caller.ActorId)
            || string.Equals(caller.ActorId.Trim(), "system", StringComparison.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException("Authenticated non-system actor identity is required.");
        }

        if (tenantKey.IsEmpty || caller.TenantId != tenantKey)
        {
            throw new UnauthorizedAccessException("Caller tenant scope does not match the target delegation tenant.");
        }
    }

    private static void ValidateScopeIds(ClinicalStudyId studyKey, ClinicalSiteId siteKey)
    {
        if (studyKey.IsEmpty)
        {
            throw new ArgumentException("StudyKey must be non-empty.", nameof(studyKey));
        }

        if (siteKey.IsEmpty)
        {
            throw new ArgumentException("SiteKey must be non-empty.", nameof(siteKey));
        }
    }

    private static void ValidateActorAndCapability(string assigneeActorId, string capability)
    {
        if (string.IsNullOrWhiteSpace(assigneeActorId)
            || string.Equals(assigneeActorId.Trim(), "system", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("AssigneeActorId must be a verified non-system identity.", nameof(assigneeActorId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(capability);
        if (IsForbiddenAllocateCapability(capability))
        {
            throw new UnauthorizedAccessException(
                $"Atlas delegation cannot grant or access blinding-protected capability '{capability.Trim()}'.");
        }
    }

    private static string ComputeRecordDigest(
        Guid recordId,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalSiteId siteKey,
        string assignee,
        string capability,
        string? scopeKey,
        string status)
    {
        string raw = $"{recordId:D}|{tenantKey.Value:D}|{studyKey.Value:D}|{siteKey.Value:D}|{assignee}|{capability}|{scopeKey ?? string.Empty}|{status}";
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexStringLower(hash);
    }
}
