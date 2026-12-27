using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Products.Assure.Contracts;
using Cadence.Products.Assure.Persistence;
using Cadence.Products.Assure.Quality;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Assure.Kri;

internal sealed class AssureKriMonitoringService(
    AssureDbContext db,
    IGxPClock clock,
    IGxPMerkleAuditService<AssureDbContext> auditService) : IAssureKriMonitoringService
{
    private static readonly JsonSerializerOptions WireJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    private static readonly HashSet<string> ValidMeasureTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "EventCount", "BinaryParticipant",
    };

    private static readonly HashSet<string> ValidGroupingLevels = new(StringComparer.OrdinalIgnoreCase)
    {
        "Site", "Country", "Study",
    };

    private static readonly HashSet<string> ValidComparisonMethods = new(StringComparer.OrdinalIgnoreCase)
    {
        "Standardized", "CountIdentity", "ExactBinary", "ExposureModel",
    };

    private readonly AssureDbContext _db = db ?? throw new ArgumentNullException(nameof(db));
    private readonly IGxPClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly IGxPMerkleAuditService<AssureDbContext> _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));

    public async Task<KriPolicySummary> CreatePolicyAsync(
        GxPCallerContext caller,
        KriPolicyRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(request);
        AssureValidation.ValidateCallerAndScope(caller, request.TenantKey, request.StudyKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.PolicyCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Title);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.DenominatorUnit);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ReasonForChange);

        ArgumentException.ThrowIfNullOrWhiteSpace(request.MeasureType);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.GroupingLevel);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ComparisonMethod);

        if (!ValidMeasureTypes.Contains(request.MeasureType))
        {
            throw new ArgumentException("MeasureType must be EventCount or BinaryParticipant.", nameof(request));
        }

        if (!ValidGroupingLevels.Contains(request.GroupingLevel))
        {
            throw new ArgumentException("GroupingLevel must be Site, Country, or Study.", nameof(request));
        }

        if (!ValidComparisonMethods.Contains(request.ComparisonMethod))
        {
            throw new ArgumentException("ComparisonMethod must be Standardized, CountIdentity, ExactBinary, or ExposureModel.", nameof(request));
        }

        if (request.SevereThreshold < request.WarningThreshold)
        {
            throw new ArgumentException("SevereThreshold must be greater than or equal to WarningThreshold.", nameof(request));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(request.MinimumAccrualSupport);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(request.Weight);

        Guid policyId = Guid.CreateVersion7();
        DateTimeOffset nowUtc = _clock.UtcNow;
        string code = request.PolicyCode.Trim();
        string reason = request.ReasonForChange.Trim();

        return await _db.ExecuteGxPProductWriteAsync(async ct =>
        {
            bool exists = await _db.KriPolicies.AsNoTracking()
                .AnyAsync(r => r.TenantId == request.TenantKey && r.StudyKey == request.StudyKey && r.PolicyCode == code, ct)
                .ConfigureAwait(false);
            if (exists)
            {
                throw new InvalidOperationException($"KRI policy '{code}' already exists for study '{request.StudyKey}'.");
            }

            GxPAuditChainEntry auditEntry = await _auditService.StageAppendAsync(
                _db,
                new GxPAuditEntryInput(
                    request.TenantKey,
                    caller.ActorId,
                    "CREATE_KRI_POLICY",
                    nameof(AssureKriPolicy),
                    policyId.ToString("D"),
                    reason,
                    JsonSerializer.Serialize(new { policy_id = policyId, study_key = request.StudyKey.Value, policy_code = code }),
                    nowUtc),
                ct).ConfigureAwait(false);

            var entity = new AssureKriPolicy
            {
                Id = policyId,
                TenantId = request.TenantKey,
                StudyKey = request.StudyKey,
                PolicyCode = code,
                Title = request.Title.Trim(),
                MeasureType = request.MeasureType.Trim(),
                DenominatorUnit = request.DenominatorUnit.Trim(),
                GroupingLevel = request.GroupingLevel.Trim(),
                ComparisonMethod = request.ComparisonMethod.Trim(),
                WarningThreshold = request.WarningThreshold,
                SevereThreshold = request.SevereThreshold,
                MinimumAccrualSupport = request.MinimumAccrualSupport,
                Weight = request.Weight,
                AuditBlockHash = auditEntry.BlockHash,
                CreatedAtUtc = nowUtc,
                CreatedAt = nowUtc.UtcDateTime,
                CreatedBy = caller.ActorId.Trim(),
                ReasonForChange = reason,
                VersionIndex = 1,
            };

            _db.KriPolicies.Add(entity);
            return ToSummary(entity);
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<KriPolicySummary>> ListPoliciesAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tenantKey.IsEmpty || studyKey.IsEmpty)
        {
            return [];
        }

        List<AssureKriPolicy> rows = await _db.KriPolicies.AsNoTracking()
            .Where(r => r.TenantId == tenantKey && r.StudyKey == studyKey)
            .OrderBy(r => r.CreatedAt)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return rows.Select(ToSummary).ToArray();
    }

    public async Task<KriMeasureMappingSummary> CreateMeasureMappingAsync(
        GxPCallerContext caller,
        KriMeasureMappingRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(request);
        AssureValidation.ValidateCallerAndScope(caller, request.TenantKey, request.StudyKey);
        if (request.PolicyId == Guid.Empty)
        {
            throw new ArgumentException("PolicyId must be non-empty.", nameof(request));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(request.MappingCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.InputDomain);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ParticipantIdField);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.GroupField);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.NumeratorExpression);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.DenominatorExpression);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ReasonForChange);

        Guid mappingId = Guid.CreateVersion7();
        DateTimeOffset nowUtc = _clock.UtcNow;
        string code = request.MappingCode.Trim();
        string reason = request.ReasonForChange.Trim();
        string transforms = string.IsNullOrWhiteSpace(request.FieldTransformationsJson) ? "{}" : request.FieldTransformationsJson.Trim();

        return await _db.ExecuteGxPProductWriteAsync(async ct =>
        {
            bool policyExists = await _db.KriPolicies.AsNoTracking()
                .AnyAsync(r => r.Id == request.PolicyId && r.TenantId == request.TenantKey && r.StudyKey == request.StudyKey, ct)
                .ConfigureAwait(false);
            if (!policyExists)
            {
                throw new InvalidOperationException($"KRI policy '{request.PolicyId:D}' was not found for study '{request.StudyKey}'.");
            }

            GxPAuditChainEntry auditEntry = await _auditService.StageAppendAsync(
                _db,
                new GxPAuditEntryInput(
                    request.TenantKey,
                    caller.ActorId,
                    "CREATE_KRI_MAPPING",
                    nameof(AssureKriMeasureMapping),
                    mappingId.ToString("D"),
                    reason,
                    JsonSerializer.Serialize(new { mapping_id = mappingId, policy_id = request.PolicyId, mapping_code = code }),
                    nowUtc),
                ct).ConfigureAwait(false);

            var entity = new AssureKriMeasureMapping
            {
                Id = mappingId,
                TenantId = request.TenantKey,
                StudyKey = request.StudyKey,
                PolicyId = request.PolicyId,
                MappingCode = code,
                InputDomain = request.InputDomain.Trim(),
                ParticipantIdField = request.ParticipantIdField.Trim(),
                GroupField = request.GroupField.Trim(),
                NumeratorExpression = request.NumeratorExpression.Trim(),
                DenominatorExpression = request.DenominatorExpression.Trim(),
                FieldTransformationsJson = transforms,
                AuditBlockHash = auditEntry.BlockHash,
                CreatedAtUtc = nowUtc,
                CreatedAt = nowUtc.UtcDateTime,
                CreatedBy = caller.ActorId.Trim(),
                ReasonForChange = reason,
                VersionIndex = 1,
            };

            _db.KriMeasureMappings.Add(entity);
            return ToSummary(entity);
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<KriMeasureMappingSummary>> ListMeasureMappingsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        Guid? policyId = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tenantKey.IsEmpty || studyKey.IsEmpty)
        {
            return [];
        }

        IQueryable<AssureKriMeasureMapping> query = _db.KriMeasureMappings.AsNoTracking()
            .Where(r => r.TenantId == tenantKey && r.StudyKey == studyKey);
        if (policyId is { } pid && pid != Guid.Empty)
        {
            query = query.Where(r => r.PolicyId == pid);
        }

        List<AssureKriMeasureMapping> rows = await query.OrderBy(r => r.CreatedAt).ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.Select(ToSummary).ToArray();
    }

    public async Task<KriSignalEvaluationSummary> EvaluateSignalsAsync(
        GxPCallerContext caller,
        KriSignalEvaluationRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(request);
        AssureValidation.ValidateCallerAndScope(caller, request.TenantKey, request.StudyKey);
        if (request.PolicyId == Guid.Empty)
        {
            throw new ArgumentException("PolicyId must be non-empty.", nameof(request));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(request.SnapshotLabel);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ReasonForChange);
        ArgumentNullException.ThrowIfNull(request.Observations);

        AssureKriPolicy? policy = await _db.KriPolicies.AsNoTracking()
            .SingleOrDefaultAsync(
                r => r.Id == request.PolicyId && r.TenantId == request.TenantKey && r.StudyKey == request.StudyKey,
                cancellationToken)
            .ConfigureAwait(false);
        if (policy is null)
        {
            throw new InvalidOperationException($"KRI policy '{request.PolicyId:D}' was not found for study '{request.StudyKey}'.");
        }

        AssureKriSignalEvaluation? prior = await _db.KriSignalEvaluations.AsNoTracking()
            .Where(r => r.TenantId == request.TenantKey && r.StudyKey == request.StudyKey && r.PolicyId == request.PolicyId)
            .OrderByDescending(r => r.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        KriScoringEngine.EvaluationComputation computed = KriScoringEngine.Evaluate(policy, request.Observations);
        decimal? delta = prior is null
            ? null
            : Math.Round(computed.CompositeRiskScore - prior.CompositeRiskScore, 4);

        Guid evaluationId = Guid.CreateVersion7();
        DateTimeOffset nowUtc = _clock.UtcNow;
        string label = request.SnapshotLabel.Trim();
        string reason = request.ReasonForChange.Trim();

        AssureKriSignalEvaluation stored = await _db.ExecuteGxPProductWriteAsync(async ct =>
        {
            GxPAuditChainEntry auditEntry = await _auditService.StageAppendAsync(
                _db,
                new GxPAuditEntryInput(
                    request.TenantKey,
                    caller.ActorId,
                    "EVALUATE_KRI_SIGNALS",
                    nameof(AssureKriSignalEvaluation),
                    evaluationId.ToString("D"),
                    reason,
                    JsonSerializer.Serialize(new
                    {
                        evaluation_id = evaluationId,
                        policy_id = policy.Id,
                        snapshot_label = label,
                        composite_risk_score = computed.CompositeRiskScore,
                        severe_groups = computed.SevereGroupCount,
                        warning_groups = computed.WarningGroupCount,
                    }),
                    nowUtc),
                ct).ConfigureAwait(false);

            var entity = new AssureKriSignalEvaluation
            {
                Id = evaluationId,
                TenantId = request.TenantKey,
                StudyKey = request.StudyKey,
                PolicyId = policy.Id,
                SnapshotLabel = label,
                StudyMeanRate = computed.StudyMeanRate,
                CompositeRiskScore = computed.CompositeRiskScore,
                WarningGroupCount = computed.WarningGroupCount,
                SevereGroupCount = computed.SevereGroupCount,
                InsufficientAccrualGroupCount = computed.InsufficientAccrualGroupCount,
                DeltaFromPriorCompositeScore = delta,
                GroupResultsJson = JsonSerializer.Serialize(computed.GroupResults, WireJson),
                AuditBlockHash = auditEntry.BlockHash,
                EvaluatedAtUtc = nowUtc,
                CreatedAt = nowUtc.UtcDateTime,
                CreatedBy = caller.ActorId.Trim(),
                ReasonForChange = reason,
                VersionIndex = 1,
            };

            _db.KriSignalEvaluations.Add(entity);
            return entity;
        }, cancellationToken).ConfigureAwait(false);

        return new KriSignalEvaluationSummary(
            stored.Id,
            stored.TenantId,
            stored.StudyKey,
            stored.PolicyId,
            stored.SnapshotLabel,
            stored.StudyMeanRate,
            stored.CompositeRiskScore,
            stored.WarningGroupCount,
            stored.SevereGroupCount,
            stored.InsufficientAccrualGroupCount,
            stored.DeltaFromPriorCompositeScore,
            computed.GroupResults,
            stored.AuditBlockHash,
            stored.EvaluatedAtUtc);
    }

    public async Task<IReadOnlyList<KriSignalEvaluationSummary>> ListSignalEvaluationsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        Guid? policyId = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tenantKey.IsEmpty || studyKey.IsEmpty)
        {
            return [];
        }

        IQueryable<AssureKriSignalEvaluation> query = _db.KriSignalEvaluations.AsNoTracking()
            .Where(r => r.TenantId == tenantKey && r.StudyKey == studyKey);
        if (policyId is { } pid && pid != Guid.Empty)
        {
            query = query.Where(r => r.PolicyId == pid);
        }

        List<AssureKriSignalEvaluation> rows = await query.OrderBy(r => r.CreatedAt).ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.Select(ToSummary).ToArray();
    }

    public async Task<KriSignalReviewSummary> RecordSignalReviewAsync(
        GxPCallerContext caller,
        KriSignalReviewRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(request);
        AssureValidation.ValidateCallerAndScope(caller, request.TenantKey, request.StudyKey);
        if (request.EvaluationId == Guid.Empty)
        {
            throw new ArgumentException("EvaluationId must be non-empty.", nameof(request));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(request.GroupCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Decision);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Rationale);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ReasonForChange);

        Guid reviewId = Guid.CreateVersion7();
        DateTimeOffset nowUtc = _clock.UtcNow;
        string reason = request.ReasonForChange.Trim();

        return await _db.ExecuteGxPProductWriteAsync(async ct =>
        {
            bool evalExists = await _db.KriSignalEvaluations.AsNoTracking()
                .AnyAsync(r => r.Id == request.EvaluationId && r.TenantId == request.TenantKey && r.StudyKey == request.StudyKey, ct)
                .ConfigureAwait(false);
            if (!evalExists)
            {
                throw new KeyNotFoundException($"KRI signal evaluation '{request.EvaluationId:D}' was not found.");
            }

            if (request.LinkedCapaId is { } capaId && capaId != Guid.Empty)
            {
                bool capaExists = await _db.CapaRecords.AsNoTracking()
                    .AnyAsync(r => r.Id == capaId && r.TenantId == request.TenantKey && r.StudyKey == request.StudyKey, ct)
                    .ConfigureAwait(false);
                if (!capaExists)
                {
                    throw new InvalidOperationException($"Linked CAPA '{capaId:D}' was not found for study '{request.StudyKey}'.");
                }
            }

            GxPAuditChainEntry auditEntry = await _auditService.StageAppendAsync(
                _db,
                new GxPAuditEntryInput(
                    request.TenantKey,
                    caller.ActorId,
                    "REVIEW_KRI_SIGNAL",
                    nameof(AssureKriSignalReview),
                    reviewId.ToString("D"),
                    reason,
                    JsonSerializer.Serialize(new
                    {
                        review_id = reviewId,
                        evaluation_id = request.EvaluationId,
                        group_code = request.GroupCode.Trim(),
                        decision = request.Decision.Trim(),
                        linked_capa_id = request.LinkedCapaId,
                    }),
                    nowUtc),
                ct).ConfigureAwait(false);

            var entity = new AssureKriSignalReview
            {
                Id = reviewId,
                TenantId = request.TenantKey,
                StudyKey = request.StudyKey,
                EvaluationId = request.EvaluationId,
                GroupCode = request.GroupCode.Trim(),
                Decision = request.Decision.Trim(),
                Rationale = request.Rationale.Trim(),
                LinkedCapaId = request.LinkedCapaId is { } cid && cid != Guid.Empty ? cid : null,
                ReviewedBy = caller.ActorId.Trim(),
                AuditBlockHash = auditEntry.BlockHash,
                ReviewedAtUtc = nowUtc,
                CreatedAt = nowUtc.UtcDateTime,
                CreatedBy = caller.ActorId.Trim(),
                ReasonForChange = reason,
                VersionIndex = 1,
            };

            _db.KriSignalReviews.Add(entity);
            return ToSummary(entity);
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<KriSignalReviewSummary>> ListSignalReviewsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        Guid evaluationId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tenantKey.IsEmpty || studyKey.IsEmpty || evaluationId == Guid.Empty)
        {
            return [];
        }

        List<AssureKriSignalReview> rows = await _db.KriSignalReviews.AsNoTracking()
            .Where(r => r.TenantId == tenantKey && r.StudyKey == studyKey && r.EvaluationId == evaluationId)
            .OrderBy(r => r.CreatedAt)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return rows.Select(ToSummary).ToArray();
    }

    private static KriPolicySummary ToSummary(AssureKriPolicy e) =>
        new(e.Id, e.TenantId, e.StudyKey, e.PolicyCode, e.Title, e.MeasureType, e.DenominatorUnit,
            e.GroupingLevel, e.ComparisonMethod, e.WarningThreshold, e.SevereThreshold,
            e.MinimumAccrualSupport, e.Weight, e.AuditBlockHash, e.CreatedAtUtc);

    private static KriMeasureMappingSummary ToSummary(AssureKriMeasureMapping e) =>
        new(e.Id, e.TenantId, e.StudyKey, e.PolicyId, e.MappingCode, e.InputDomain, e.ParticipantIdField,
            e.GroupField, e.NumeratorExpression, e.DenominatorExpression, e.FieldTransformationsJson,
            e.AuditBlockHash, e.CreatedAtUtc);

    private static KriSignalEvaluationSummary ToSummary(AssureKriSignalEvaluation e)
    {
        IReadOnlyList<KriGroupSignalResult> groups = JsonSerializer.Deserialize<List<KriGroupSignalResult>>(e.GroupResultsJson, WireJson) ?? [];
        return new KriSignalEvaluationSummary(
            e.Id, e.TenantId, e.StudyKey, e.PolicyId, e.SnapshotLabel, e.StudyMeanRate,
            e.CompositeRiskScore, e.WarningGroupCount, e.SevereGroupCount,
            e.InsufficientAccrualGroupCount, e.DeltaFromPriorCompositeScore,
            groups, e.AuditBlockHash, e.EvaluatedAtUtc);
    }

    private static KriSignalReviewSummary ToSummary(AssureKriSignalReview e) =>
        new(e.Id, e.TenantId, e.StudyKey, e.EvaluationId, e.GroupCode, e.Decision, e.Rationale,
            e.LinkedCapaId, e.ReviewedBy, e.AuditBlockHash, e.ReviewedAtUtc);
}
