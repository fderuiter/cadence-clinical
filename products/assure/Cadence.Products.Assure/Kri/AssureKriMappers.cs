using System.Collections.Generic;
using System.Text.Json;

using Cadence.Products.Assure.Contracts;
using Cadence.Products.Assure.Persistence;

namespace Cadence.Products.Assure.Kri;

internal static class AssureKriMappers
{
    internal static readonly JsonSerializerOptions WireJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    internal static KriPolicySummary ToSummary(AssureKriPolicy e) =>
        new(
            e.Id,
            e.TenantId,
            e.StudyKey,
            e.PolicyCode,
            e.Title,
            e.MeasureType,
            e.DenominatorUnit,
            e.GroupingLevel,
            e.ComparisonMethod,
            e.WarningThreshold,
            e.SevereThreshold,
            e.MinimumAccrualSupport,
            e.Weight,
            e.AuditBlockHash,
            e.CreatedAtUtc);

    internal static KriMeasureMappingSummary ToSummary(AssureKriMeasureMapping e) =>
        new(
            e.Id,
            e.TenantId,
            e.StudyKey,
            e.PolicyId,
            e.MappingCode,
            e.InputDomain,
            e.ParticipantIdField,
            e.GroupField,
            e.NumeratorExpression,
            e.DenominatorExpression,
            e.FieldTransformationsJson,
            e.AuditBlockHash,
            e.CreatedAtUtc);

    internal static KriSignalEvaluationSummary ToSummary(AssureKriSignalEvaluation e)
    {
        IReadOnlyList<KriGroupSignalResult> groups =
            JsonSerializer.Deserialize<List<KriGroupSignalResult>>(e.GroupResultsJson, WireJson) ?? [];
        return new KriSignalEvaluationSummary(
            e.Id,
            e.TenantId,
            e.StudyKey,
            e.PolicyId,
            e.SnapshotLabel,
            e.StudyMeanRate,
            e.CompositeRiskScore,
            e.WarningGroupCount,
            e.SevereGroupCount,
            e.InsufficientAccrualGroupCount,
            e.DeltaFromPriorCompositeScore,
            groups,
            e.AuditBlockHash,
            e.EvaluatedAtUtc);
    }

    internal static KriSignalReviewSummary ToSummary(AssureKriSignalReview e) =>
        new(
            e.Id,
            e.TenantId,
            e.StudyKey,
            e.EvaluationId,
            e.GroupCode,
            e.Decision,
            e.Rationale,
            e.LinkedCapaId,
            e.ReviewedBy,
            e.AuditBlockHash,
            e.ReviewedAtUtc);
}
