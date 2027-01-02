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
using Cadence.Kernel.Commands;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Import;
using Cadence.Kernel.Simulation;
using Cadence.Products.Blueprint.Contracts;
using Cadence.Products.Blueprint.Persistence;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Blueprint.Compiler;

/// <summary>
/// Durable PostgreSQL RLS-backed USDM/ODM protocol compiler and bitemporal amendment blast-radius analyzer
/// for Cadence Blueprint (<c>blueprint</c> schema).
/// </summary>
public sealed partial class BlueprintCompilerService(
    BlueprintDbContext db,
    IGxPClock clock,
    IGxPMerkleAuditService<BlueprintDbContext> auditService,
    IGxPClinicalWriteLock writeLock,
    IProtocolDesignImporter? designImporter = null,
    IProtocolFormCompiler? formCompiler = null,
    IConceptRegistry? conceptRegistry = null,
    ISimulationEngine? simulationEngine = null,
    IAmendmentImpact? amendmentImpact = null,
    IKernelCommandSender? kernelCommands = null,
    IProtocolVersionReader? protocolVersions = null) : IBlueprintCompilerService
{
    private readonly BlueprintDbContext _db = db ?? throw new ArgumentNullException(nameof(db));
    private readonly IGxPClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly IGxPMerkleAuditService<BlueprintDbContext> _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));
    private readonly IGxPClinicalWriteLock _writeLock = writeLock ?? throw new ArgumentNullException(nameof(writeLock));
    private readonly IProtocolDesignImporter? _designImporter = designImporter;
    private readonly IProtocolFormCompiler? _formCompiler = formCompiler;
    private readonly IConceptRegistry? _conceptRegistry = conceptRegistry;
    private readonly ISimulationEngine? _simulationEngine = simulationEngine;
    private readonly IAmendmentImpact? _amendmentImpact = amendmentImpact;
    private readonly IKernelCommandSender? _kernelCommands = kernelCommands;
    private readonly IProtocolVersionReader? _protocolVersions = protocolVersions;

    /// <inheritdoc />
    public async Task<BlueprintCompilationArtifact> CompileProtocolAsync(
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

        string version = request.ProtocolVersion.Trim();
        string actorId = caller.ActorId.Trim();
        string reason = request.ReasonForChange.Trim();

        await _writeLock.EnsureWritableOrThrowAsync(
            request.StudyKey.ToString(),
            siteCode: null,
            subjectCode: null,
            enrollmentId: null,
            cancellationToken).ConfigureAwait(false);

        DateTimeOffset nowUtc = _clock.UtcNow;
        DateOnly compileDate = DateOnly.FromDateTime(nowUtc.UtcDateTime);

        BlueprintCompilationOutput compiled = await BlueprintDesignCompilationPipeline.ExecuteAsync(
            request,
            version,
            compileDate,
            _designImporter,
            _formCompiler,
            _conceptRegistry,
            cancellationToken).ConfigureAwait(false);

        Guid buildId = Guid.CreateVersion7();

        string payloadJson = JsonSerializer.Serialize(new
        {
            build_id = buildId,
            study_key = request.StudyKey.Value,
            protocol_version = version,
            build_fingerprint = compiled.Fingerprint,
            compiled_form_hash = compiled.CompiledForm?.FormHash,
            soa_count = compiled.ScheduleOfActivities.Length,
            edit_check_count = compiled.EditCheckRuleIds.Length,
            import_note_count = compiled.ImportNotes.Count,
            staged_terminology_count = compiled.StagedTerminology.Count,
        });

        var auditInput = new GxPAuditEntryInput(
            request.TenantKey,
            actorId,
            "COMPILE",
            "BlueprintProtocolBuild",
            $"{request.StudyKey.Value:D}:{version}",
            reason,
            payloadJson,
            nowUtc);

        string importNotesJson = JsonSerializer.Serialize(compiled.ImportNotes);
        string stagedConceptsJson = JsonSerializer.Serialize(compiled.StagedConcepts);
        string stagedTerminologyJson = JsonSerializer.Serialize(compiled.StagedTerminology);
        string stagedTerminologySha256 = BlueprintDesignCompilationPipeline.ComputeSha256Hex(stagedTerminologyJson);

        string auditBlockHash = await WriteWithAuditAsync(
            auditInput,
            blockHash =>
            {
                _db.ProtocolBuilds.Add(new BlueprintProtocolBuild
                {
                    Id = buildId,
                    TenantId = request.TenantKey,
                    StudyKey = request.StudyKey,
                    ProtocolVersion = version,
                    BuildFingerprint = compiled.Fingerprint,
                    ScheduleOfActivitiesCount = compiled.ScheduleOfActivities.Length,
                    EditCheckCount = compiled.EditCheckRuleIds.Length,
                    AuditBlockHash = blockHash,
                    CompiledFormId = compiled.CompiledForm?.FormId,
                    CompiledFormHash = compiled.CompiledForm?.FormHash,
                    CanonicalUsdmSha256 = compiled.Checksums.CanonicalUsdmSha256,
                    OpenRosaSha256 = compiled.Checksums.OpenRosaSha256,
                    DdfIrSha256 = compiled.Checksums.DdfIrSha256,
                    OdmXmlSha256 = compiled.Checksums.OdmXmlSha256,
                    StagedTerminologySha256 = stagedTerminologySha256,
                    CompiledAtUtc = nowUtc,
                    CreatedAt = nowUtc.UtcDateTime,
                    CreatedBy = actorId,
                    ReasonForChange = reason,
                    VersionIndex = 1,
                });
                _db.CompilationArtifacts.Add(new BlueprintCompilationArtifactRecord
                {
                    BuildId = buildId,
                    TenantId = request.TenantKey,
                    StudyKey = request.StudyKey,
                    CanonicalUsdmJson = compiled.CanonicalPayload,
                    OpenRosaXml = compiled.CompiledForm?.OpenRosaXml,
                    DdfIrJson = compiled.CompiledForm?.DdfIrJson,
                    OdmXml = compiled.CompiledForm?.OdmXml,
                    ImportNotesJson = importNotesJson,
                    StagedConceptsJson = stagedConceptsJson,
                    StagedTerminologyJson = stagedTerminologyJson,
                    CreatedAt = nowUtc.UtcDateTime,
                    CreatedBy = actorId,
                    ReasonForChange = reason,
                    VersionIndex = 1,
                });
            },
            beforeWrite: ct => _writeLock.EnsureWritableOrThrowAsync(
                request.StudyKey.ToString(),
                siteCode: null,
                subjectCode: null,
                enrollmentId: null,
                ct),
            cancellationToken).ConfigureAwait(false);

        return new BlueprintCompilationArtifact(
            buildId,
            request.TenantKey,
            request.StudyKey,
            version,
            compiled.Fingerprint,
            compiled.ScheduleOfActivities.Length,
            compiled.EditCheckRuleIds.Length,
            auditBlockHash,
            nowUtc,
            CompiledFormId: compiled.CompiledForm?.FormId,
            CompiledFormHash: compiled.CompiledForm?.FormHash,
            OpenRosaXml: compiled.CompiledForm?.OpenRosaXml,
            DdfIrJson: compiled.CompiledForm?.DdfIrJson,
            OdmXml: compiled.CompiledForm?.OdmXml,
            ImportNotes: compiled.ImportNotes.Count > 0 ? compiled.ImportNotes : null,
            CanonicalUsdmSha256: compiled.Checksums.CanonicalUsdmSha256);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<BlueprintCompilationArtifact>> ListCompilationsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tenantKey.IsEmpty || studyKey.IsEmpty)
        {
            return [];
        }

        List<BlueprintProtocolBuild> rows = await _db.ProtocolBuilds
            .AsNoTracking()
            .Where(b => b.TenantId == tenantKey && b.StudyKey == studyKey)
            .OrderBy(b => b.CompiledAtUtc)
            .ThenBy(b => b.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return [.. rows.Select(static row => new BlueprintCompilationArtifact(
            row.Id,
            row.TenantId,
            row.StudyKey,
            row.ProtocolVersion,
            row.BuildFingerprint,
            row.ScheduleOfActivitiesCount,
            row.EditCheckCount,
            row.AuditBlockHash,
            row.CompiledAtUtc,
            CompiledFormId: row.CompiledFormId,
            CompiledFormHash: row.CompiledFormHash,
            KernelProtocolVersionId: row.KernelProtocolVersionId,
            KernelProtocolVersionNumber: row.KernelProtocolVersionNumber,
            PromotedAtUtc: row.PromotedAtUtc,
            CanonicalUsdmSha256: row.CanonicalUsdmSha256))];
    }

    /// <inheritdoc />
    public async Task<AmendmentBlastRadiusReport> AnalyzeAmendmentImpactAsync(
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
        string actorId = caller.ActorId.Trim();
        string reason = request.ReasonForChange.Trim();

        await EnsureStudyWritableAsync(request.StudyKey, cancellationToken).ConfigureAwait(false);

        DateTimeOffset nowUtc = _clock.UtcNow;
        BlueprintAmendmentScope scope = await ResolveAmendmentScopeAsync(
            request,
            baselineVersion,
            targetVersion,
            cancellationToken).ConfigureAwait(false);

        BlueprintAmendmentEvaluation evaluation = await BlueprintAmendmentSimulationPipeline.EvaluateAsync(
            caller,
            request,
            baselineVersion,
            targetVersion,
            scope,
            nowUtc,
            _simulationEngine,
            _amendmentImpact,
            _protocolVersions,
            _kernelCommands,
            cancellationToken).ConfigureAwait(false);

        Guid assessmentId = Guid.CreateVersion7();

        string affectedVisitsJson = JsonSerializer.Serialize(evaluation.AffectedVisits);
        string affectedFormsJson = JsonSerializer.Serialize(evaluation.AffectedForms);
        string affectedChecksJson = JsonSerializer.Serialize(evaluation.AffectedEditChecks);
        string regressedRulesJson = JsonSerializer.Serialize(evaluation.RegressedRuleIds);

        string payloadJson = JsonSerializer.Serialize(new
        {
            assessment_id = assessmentId,
            study_key = request.StudyKey.Value,
            baseline_version = baselineVersion,
            target_version = targetVersion,
            affected_visits = evaluation.AffectedVisits,
            affected_forms = evaluation.AffectedForms,
            affected_edit_checks = evaluation.AffectedEditChecks,
            regressed_rule_ids = evaluation.RegressedRuleIds,
            preserves_prior_evidence = evaluation.PreservesPriorEvidence,
            evidence_risk_reasons = evaluation.EvidenceRiskReasons,
            simulation_report_artifact_version_id = evaluation.SimulationReportArtifactVersionId,
            simulation_result_hash = evaluation.SimulationResultHash,
        });

        var auditInput = new GxPAuditEntryInput(
            request.TenantKey,
            actorId,
            "ANALYZE_AMENDMENT",
            "BlueprintAmendmentImpact",
            $"{request.StudyKey.Value:D}:{baselineVersion}->{targetVersion}",
            reason,
            payloadJson,
            nowUtc);

        string auditBlockHash = await WriteWithAuditAsync(
            auditInput,
            blockHash =>
            {
                _db.AmendmentImpacts.Add(new BlueprintAmendmentImpact
                {
                    Id = assessmentId,
                    TenantId = request.TenantKey,
                    StudyKey = request.StudyKey,
                    BaselineVersion = baselineVersion,
                    TargetVersion = targetVersion,
                    AffectedVisitsJson = affectedVisitsJson,
                    AffectedFormsJson = affectedFormsJson,
                    AffectedEditChecksJson = affectedChecksJson,
                    RegressedRuleIdsJson = regressedRulesJson,
                    PreservesPriorEvidence = evaluation.PreservesPriorEvidence,
                    AuditBlockHash = blockHash,
                    SimulationReportArtifactId = evaluation.SimulationReportArtifactId,
                    SimulationReportArtifactVersionId = evaluation.SimulationReportArtifactVersionId,
                    SimulationResultHash = evaluation.SimulationResultHash,
                    MaskedDependentsCount = evaluation.MaskedDependentsCount,
                    StructuralDiffCount = evaluation.StructuralDiffCount,
                    AffectedParticipantCount = evaluation.AffectedParticipantCount,
                    ReconsentParticipantCount = evaluation.ReconsentParticipantCount,
                    EvaluatedAtUtc = nowUtc,
                    CreatedAt = nowUtc.UtcDateTime,
                    CreatedBy = actorId,
                    ReasonForChange = reason,
                    VersionIndex = 1,
                });
            },
            beforeWrite: ct => EnsureStudyWritableAsync(request.StudyKey, ct),
            cancellationToken).ConfigureAwait(false);

        return new AmendmentBlastRadiusReport(
            assessmentId,
            request.TenantKey,
            request.StudyKey,
            baselineVersion,
            targetVersion,
            evaluation.AffectedVisits,
            evaluation.AffectedForms,
            evaluation.AffectedEditChecks,
            evaluation.RegressedRuleIds,
            evaluation.PreservesPriorEvidence,
            auditBlockHash,
            nowUtc,
            SimulationReportArtifactId: evaluation.SimulationReportArtifactId,
            SimulationReportArtifactVersionId: evaluation.SimulationReportArtifactVersionId,
            SimulationResultHash: evaluation.SimulationResultHash,
            MaskedDependentsCount: evaluation.MaskedDependentsCount,
            StructuralDiffCount: evaluation.StructuralDiffCount,
            AffectedParticipantCount: evaluation.AffectedParticipantCount,
            ReconsentParticipantCount: evaluation.ReconsentParticipantCount,
            EvidenceRiskReasons: evaluation.EvidenceRiskReasons);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AmendmentBlastRadiusReport>> ListAmendmentImpactsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tenantKey.IsEmpty || studyKey.IsEmpty)
        {
            return [];
        }

        List<BlueprintAmendmentImpact> rows = await _db.AmendmentImpacts
            .AsNoTracking()
            .Where(i => i.TenantId == tenantKey && i.StudyKey == studyKey)
            .OrderBy(i => i.EvaluatedAtUtc)
            .ThenBy(i => i.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        Dictionary<string, IReadOnlyList<string>> recordedReasons = await ReadRecordedRiskReasonsAsync(tenantKey, rows, cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(row => ToReport(row, RiskReasonsOf(row, recordedReasons)))];
    }

    private static AmendmentBlastRadiusReport ToReport(BlueprintAmendmentImpact row, IReadOnlyList<string> riskReasons) =>
        new(
            row.Id,
            row.TenantId,
            row.StudyKey,
            row.BaselineVersion,
            row.TargetVersion,
            DeserializeStringList(row.AffectedVisitsJson),
            DeserializeStringList(row.AffectedFormsJson),
            DeserializeStringList(row.AffectedEditChecksJson),
            DeserializeStringList(row.RegressedRuleIdsJson),
            row.PreservesPriorEvidence && riskReasons.Count == 0,
            row.AuditBlockHash,
            row.EvaluatedAtUtc,
            SimulationReportArtifactId: row.SimulationReportArtifactId,
            SimulationReportArtifactVersionId: row.SimulationReportArtifactVersionId,
            SimulationResultHash: row.SimulationResultHash,
            MaskedDependentsCount: row.MaskedDependentsCount,
            StructuralDiffCount: row.StructuralDiffCount,
            AffectedParticipantCount: row.AffectedParticipantCount,
            ReconsentParticipantCount: row.ReconsentParticipantCount,
            EvidenceRiskReasons: riskReasons);

    private static IReadOnlyList<string> DeserializeStringList(string json) =>
        string.IsNullOrWhiteSpace(json)
            ? []
            : JsonSerializer.Deserialize<string[]>(json) ?? [];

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
}
