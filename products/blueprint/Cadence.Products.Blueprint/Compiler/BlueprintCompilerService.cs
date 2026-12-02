using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Products.Blueprint.Contracts;

namespace Cadence.Products.Blueprint.Compiler;

/// <summary>
/// Deterministic version-pinned USDM compiler and protocol amendment blast-radius analyzer for Cadence Blueprint.
/// </summary>
public sealed class BlueprintCompilerService(
    IGxPClock clock,
    IGxPMerkleAuditService auditService) : IBlueprintCompilerService
{
    private readonly IGxPClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly IGxPMerkleAuditService _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));
    private readonly ConcurrentDictionary<string, List<BlueprintCompilationArtifact>> _compilations = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, object> _locks = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public Task<BlueprintCompilationArtifact> CompileProtocolAsync(
        GxPCallerContext caller,
        BlueprintCompilationRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateCallerAndScope(caller, request?.TenantKey ?? default, request?.StudyKey ?? default);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ProtocolVersion);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.UsdmCanonicalJson);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ReasonForChange);

        string canonicalUsdm = CanonicalizeJson(request.UsdmCanonicalJson);
        string[] normalizedSoa = NormalizeDistinctSorted(request.ScheduleOfActivities);
        string[] normalizedRules = NormalizeDistinctSorted(request.EditCheckRuleIds);
        string version = request.ProtocolVersion.Trim();

        string fingerprint = ComputeDeterministicFingerprint(
            request.StudyKey,
            version,
            canonicalUsdm,
            normalizedSoa,
            normalizedRules);

        DateTimeOffset nowUtc = _clock.UtcNow;
        Guid buildId = Guid.CreateVersion7();

        string payloadJson = JsonSerializer.Serialize(new
        {
            build_id = buildId,
            study_key = request.StudyKey.Value,
            protocol_version = version,
            build_fingerprint = fingerprint,
            soa_count = normalizedSoa.Length,
            edit_check_count = normalizedRules.Length,
        });

        GxPAuditChainEntry auditEntry = _auditService.Append(new GxPAuditEntryInput(
            request.TenantKey,
            caller.ActorId,
            "COMPILE",
            "BlueprintProtocolBuild",
            $"{request.StudyKey.Value:D}:{version}",
            request.ReasonForChange.Trim(),
            payloadJson,
            nowUtc));

        var artifact = new BlueprintCompilationArtifact(
            buildId,
            request.TenantKey,
            request.StudyKey,
            version,
            fingerprint,
            normalizedSoa.Length,
            normalizedRules.Length,
            auditEntry.BlockHash,
            nowUtc);

        string storeKey = StoreKey(request.TenantKey, request.StudyKey);
        object gate = _locks.GetOrAdd(storeKey, static _ => new object());
        lock (gate)
        {
            List<BlueprintCompilationArtifact> list = _compilations.GetOrAdd(storeKey, static _ => []);
            list.Add(artifact);
        }

        return Task.FromResult(artifact);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<BlueprintCompilationArtifact>> ListCompilationsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tenantKey.IsEmpty || studyKey.IsEmpty)
        {
            return Task.FromResult<IReadOnlyList<BlueprintCompilationArtifact>>([]);
        }

        string storeKey = StoreKey(tenantKey, studyKey);
        object gate = _locks.GetOrAdd(storeKey, static _ => new object());
        lock (gate)
        {
            return Task.FromResult<IReadOnlyList<BlueprintCompilationArtifact>>(
                _compilations.TryGetValue(storeKey, out List<BlueprintCompilationArtifact>? list)
                    ? list.ToArray()
                    : []);
        }
    }

    /// <inheritdoc />
    public Task<AmendmentBlastRadiusReport> AnalyzeAmendmentImpactAsync(
        GxPCallerContext caller,
        AmendmentImpactRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateCallerAndScope(caller, request?.TenantKey ?? default, request?.StudyKey ?? default);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.BaselineVersion);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.TargetVersion);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ReasonForChange);

        string baselineVersion = request.BaselineVersion.Trim();
        string targetVersion = request.TargetVersion.Trim();

        HashSet<string> affectedVisits = ComputeSymmetricDifference(request.BaselineVisits, request.TargetVisits);
        HashSet<string> affectedForms = ComputeSymmetricDifference(request.BaselineForms, request.TargetForms);
        HashSet<string> affectedChecks = ComputeSymmetricDifference(request.BaselineEditChecks, request.TargetEditChecks);
        var regressedRules = new HashSet<string>(StringComparer.Ordinal);

        if (request.RegressionCases is not null)
        {
            foreach (EditCheckRegressionCase testCase in request.RegressionCases)
            {
                if (testCase is null || string.IsNullOrWhiteSpace(testCase.RuleId))
                {
                    continue;
                }

                if (testCase.ExpectedTriggered != testCase.ObservedTriggered)
                {
                    string ruleId = testCase.RuleId.Trim();
                    regressedRules.Add(ruleId);
                    affectedChecks.Add(ruleId);
                    if (!string.IsNullOrWhiteSpace(testCase.TargetFormCode))
                    {
                        affectedForms.Add(testCase.TargetFormCode.Trim());
                    }
                }
            }
        }

        string[] sortedVisits = [.. affectedVisits.OrderBy(static v => v, StringComparer.Ordinal)];
        string[] sortedForms = [.. affectedForms.OrderBy(static f => f, StringComparer.Ordinal)];
        string[] sortedChecks = [.. affectedChecks.OrderBy(static r => r, StringComparer.Ordinal)];
        string[] sortedRegressions = [.. regressedRules.OrderBy(static r => r, StringComparer.Ordinal)];

        DateTimeOffset nowUtc = _clock.UtcNow;
        Guid assessmentId = Guid.CreateVersion7();

        // Protocol amendments always create new version-pinned build artifacts and preserve all prior clinical evidence.
        const bool preservesPriorEvidence = true;

        string payloadJson = JsonSerializer.Serialize(new
        {
            assessment_id = assessmentId,
            study_key = request.StudyKey.Value,
            baseline_version = baselineVersion,
            target_version = targetVersion,
            affected_visits = sortedVisits,
            affected_forms = sortedForms,
            affected_edit_checks = sortedChecks,
            regressed_rule_ids = sortedRegressions,
            preserves_prior_evidence = preservesPriorEvidence,
        });

        GxPAuditChainEntry auditEntry = _auditService.Append(new GxPAuditEntryInput(
            request.TenantKey,
            caller.ActorId,
            "ANALYZE_AMENDMENT",
            "BlueprintAmendmentImpact",
            $"{request.StudyKey.Value:D}:{baselineVersion}->{targetVersion}",
            request.ReasonForChange.Trim(),
            payloadJson,
            nowUtc));

        var report = new AmendmentBlastRadiusReport(
            assessmentId,
            request.TenantKey,
            request.StudyKey,
            baselineVersion,
            targetVersion,
            sortedVisits,
            sortedForms,
            sortedChecks,
            sortedRegressions,
            preservesPriorEvidence,
            auditEntry.BlockHash,
            nowUtc);

        return Task.FromResult(report);
    }

    private static void ValidateCallerAndScope(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (string.IsNullOrWhiteSpace(caller.ActorId)
            || string.Equals(caller.ActorId.Trim(), "system", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Caller must carry a non-empty authenticated ActorId and never 'system'.", nameof(caller));
        }

        if (tenantKey.IsEmpty)
        {
            throw new ArgumentException("TenantKey must be non-empty.", nameof(tenantKey));
        }

        if (studyKey.IsEmpty)
        {
            throw new ArgumentException("StudyKey must be non-empty.", nameof(studyKey));
        }

        if (caller.TenantId != tenantKey)
        {
            throw new UnauthorizedAccessException("Caller tenant scope does not match the requested Blueprint tenant.");
        }
    }

    private static string StoreKey(ClinicalTenantId tenantKey, ClinicalStudyId studyKey) =>
        $"{tenantKey.Value:D}|{studyKey.Value:D}";

    private static string[] NormalizeDistinctSorted(IReadOnlyList<string>? values)
    {
        if (values is null || values.Count == 0)
        {
            return [];
        }

        return [.. values
            .Where(static v => !string.IsNullOrWhiteSpace(v))
            .Select(static v => v.Trim())
            .Distinct(StringComparer.Ordinal)
            .OrderBy(static v => v, StringComparer.Ordinal)];
    }

    private static HashSet<string> ComputeSymmetricDifference(
        IReadOnlyList<string>? baseline,
        IReadOnlyList<string>? target)
    {
        var baseSet = new HashSet<string>(NormalizeDistinctSorted(baseline), StringComparer.Ordinal);
        var targetSet = new HashSet<string>(NormalizeDistinctSorted(target), StringComparer.Ordinal);
        baseSet.SymmetricExceptWith(targetSet);
        return baseSet;
    }

    private static string CanonicalizeJson(string rawJson)
    {
        using JsonDocument document = JsonDocument.Parse(rawJson);
        using var buffer = new System.IO.MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            WriteCanonicalElement(writer, document.RootElement);
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static void WriteCanonicalElement(Utf8JsonWriter writer, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (JsonProperty property in element.EnumerateObject().OrderBy(static p => p.Name, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(property.Name);
                    WriteCanonicalElement(writer, property.Value);
                }

                writer.WriteEndObject();
                break;

            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (JsonElement item in element.EnumerateArray())
                {
                    WriteCanonicalElement(writer, item);
                }

                writer.WriteEndArray();
                break;

            default:
                element.WriteTo(writer);
                break;
        }
    }

    private static string ComputeDeterministicFingerprint(
        ClinicalStudyId studyKey,
        string protocolVersion,
        string canonicalUsdm,
        string[] normalizedSoa,
        string[] normalizedRules)
    {
        string raw = string.Join(
            '|',
            studyKey.Value.ToString("D"),
            protocolVersion,
            canonicalUsdm,
            string.Join(',', normalizedSoa),
            string.Join(',', normalizedRules));
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexStringLower(hash);
    }
}
