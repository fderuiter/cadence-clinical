using System;
using System.Collections.Generic;

using Cadence.Core.GxP.Identity;

namespace Cadence.Products.Blueprint.Contracts;

/// <summary>Request to compile a version-pinned CDISC USDM protocol definition into a deterministic Blueprint build artifact.</summary>
/// <param name="TenantKey">Strongly-typed tenant scope identifier.</param>
/// <param name="StudyKey">Strongly-typed study scope identifier.</param>
/// <param name="ProtocolVersion">Pinned protocol version label (e.g. <c>v1.0</c>).</param>
/// <param name="UsdmCanonicalJson">Canonical CDISC USDM JSON document to compile.</param>
/// <param name="ScheduleOfActivities">Ordered visit/activity identifiers included in the Schedule of Activities.</param>
/// <param name="EditCheckRuleIds">Ordered edit-check rule identifiers compiled with this protocol version.</param>
/// <param name="ReasonForChange">Mandatory 21 CFR Part 11 reason for compilation.</param>
/// <param name="PayloadFormat">Optional explicit format hint (<c>usdm</c>, <c>odm</c>, or <c>auto</c>).</param>
/// <param name="FileName">Optional source file name used for format detection.</param>
public sealed record BlueprintCompilationRequest(
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    string ProtocolVersion,
    string UsdmCanonicalJson,
    IReadOnlyList<string> ScheduleOfActivities,
    IReadOnlyList<string> EditCheckRuleIds,
    string ReasonForChange,
    string? PayloadFormat = null,
    string? FileName = null);

/// <summary>Immutable deterministic output of a version-pinned Blueprint protocol compilation.</summary>
/// <param name="BuildId">Unique identifier of the compilation build record.</param>
/// <param name="TenantKey">Strongly-typed tenant scope identifier.</param>
/// <param name="StudyKey">Strongly-typed study scope identifier.</param>
/// <param name="ProtocolVersion">Pinned protocol version label.</param>
/// <param name="BuildFingerprint">Deterministic lowercase SHA-256 fingerprint of the canonical build inputs.</param>
/// <param name="ScheduleOfActivitiesCount">Count of compiled Schedule of Activities entries.</param>
/// <param name="EditCheckCount">Count of compiled edit-check rules.</param>
/// <param name="AuditBlockHash">Merkle-chained audit block hash recording this compilation.</param>
/// <param name="CompiledAtUtc">Injected UTC timestamp when the build completed.</param>
/// <param name="CompiledFormId">Deterministic compiled form identifier when collection specs were compiled.</param>
/// <param name="CompiledFormHash">SHA-256 content hash of the compiled OpenRosa XForms XML snapshot.</param>
/// <param name="OpenRosaXml">Compiled accessibility-validated OpenRosa XForms XML snapshot.</param>
/// <param name="DdfIrJson">Compiled DDF intermediate representation JSON snapshot.</param>
/// <param name="OdmXml">Compiled CDISC ODM v1.3.2 XML metadata snapshot.</param>
/// <param name="ImportNotes">Semantic-loss and unmapped-concept notes emitted during USDM/ODM import.</param>
/// <param name="KernelProtocolVersionId">Core Kernel <c>ProtocolVersion</c> identifier once this build has been promoted.</param>
/// <param name="KernelProtocolVersionNumber">Core Kernel sequential protocol version number once promoted.</param>
/// <param name="PromotedAtUtc">UTC timestamp when this build was promoted to Core Kernel.</param>
/// <param name="CanonicalUsdmSha256">Lowercase hex SHA-256 digest of the persisted canonical USDM JSON payload.</param>
public sealed record BlueprintCompilationArtifact(
    Guid BuildId,
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    string ProtocolVersion,
    string BuildFingerprint,
    int ScheduleOfActivitiesCount,
    int EditCheckCount,
    string AuditBlockHash,
    DateTimeOffset CompiledAtUtc,
    string? CompiledFormId = null,
    string? CompiledFormHash = null,
    string? OpenRosaXml = null,
    string? DdfIrJson = null,
    string? OdmXml = null,
    IReadOnlyList<string>? ImportNotes = null,
    Guid? KernelProtocolVersionId = null,
    int? KernelProtocolVersionNumber = null,
    DateTimeOffset? PromotedAtUtc = null,
    string? CanonicalUsdmSha256 = null);

/// <summary>Single edit-check regression test case evaluated during protocol amendment impact analysis.</summary>
/// <param name="RuleId">Identifier of the edit-check rule under test.</param>
/// <param name="TargetFormCode">Form code targeted by the rule.</param>
/// <param name="ExpectedTriggered">Expected trigger outcome under the baseline protocol.</param>
/// <param name="ObservedTriggered">Observed trigger outcome under the target amended protocol.</param>
public sealed record EditCheckRegressionCase(
    string RuleId,
    string TargetFormCode,
    bool ExpectedTriggered,
    bool ObservedTriggered);

/// <summary>Request to evaluate protocol amendment blast radius and edit-check regressions between two versions.</summary>
/// <param name="TenantKey">Strongly-typed tenant scope identifier.</param>
/// <param name="StudyKey">Strongly-typed study scope identifier.</param>
/// <param name="BaselineVersion">Baseline approved protocol version label.</param>
/// <param name="TargetVersion">Proposed target protocol amendment version label.</param>
/// <param name="BaselineVisits">Visit codes present in the baseline protocol.</param>
/// <param name="TargetVisits">Visit codes present in the target amended protocol.</param>
/// <param name="BaselineForms">Form codes present in the baseline protocol.</param>
/// <param name="TargetForms">Form codes present in the target amended protocol.</param>
/// <param name="BaselineEditChecks">Edit-check rule IDs present in the baseline protocol.</param>
/// <param name="TargetEditChecks">Edit-check rule IDs present in the target amended protocol.</param>
/// <param name="RegressionCases">Edit-check regression evaluation cases.</param>
/// <param name="ReasonForChange">Mandatory 21 CFR Part 11 reason for the amendment assessment.</param>
/// <param name="KernelProtocolVersionId">Optional Kernel forked protocol version identifier for real bitemporal simulation.</param>
/// <param name="ValidAt">Optional valid-time timestamp for bitemporal simulation.</param>
/// <param name="KnownAt">Optional knowledge-time timestamp for bitemporal simulation.</param>
/// <param name="SaveSimulationReport">When true and <paramref name="KernelProtocolVersionId"/> is set, persists an unmasked <c>SimulationReport</c> artifact in Kernel.</param>
/// <param name="IdempotencyKey">Optional idempotency key used when persisting a Kernel <c>SimulationReport</c>.</param>
/// <param name="TargetBuildId">Optional Blueprint build identifier used to automatically resolve a promoted <c>KernelProtocolVersionId</c> when omitted.</param>
public sealed record AmendmentImpactRequest(
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    string BaselineVersion,
    string TargetVersion,
    IReadOnlyList<string> BaselineVisits,
    IReadOnlyList<string> TargetVisits,
    IReadOnlyList<string> BaselineForms,
    IReadOnlyList<string> TargetForms,
    IReadOnlyList<string> BaselineEditChecks,
    IReadOnlyList<string> TargetEditChecks,
    IReadOnlyList<EditCheckRegressionCase> RegressionCases,
    string ReasonForChange,
    Guid? KernelProtocolVersionId = null,
    DateTimeOffset? ValidAt = null,
    DateTimeOffset? KnownAt = null,
    bool SaveSimulationReport = false,
    string? IdempotencyKey = null,
    Guid? TargetBuildId = null);

/// <summary>Result of protocol amendment blast-radius analysis and edit-check regression verification.</summary>
/// <param name="AssessmentId">Unique identifier of the amendment impact assessment.</param>
/// <param name="TenantKey">Strongly-typed tenant scope identifier.</param>
/// <param name="StudyKey">Strongly-typed study scope identifier.</param>
/// <param name="BaselineVersion">Baseline approved protocol version label.</param>
/// <param name="TargetVersion">Proposed target protocol amendment version label.</param>
/// <param name="AffectedVisits">Deterministic sorted list of added, removed, or moved visit codes.</param>
/// <param name="AffectedForms">Deterministic sorted list of added, removed, or changed form codes.</param>
/// <param name="AffectedEditChecks">Deterministic sorted list of added, removed, or regressed edit-check rule IDs.</param>
/// <param name="RegressedRuleIds">Deterministic sorted list of rule IDs whose observed regression outcome diverged from expected.</param>
/// <param name="PreservesPriorEvidence">Computed from actual structural, schedule, and validation findings; false when prior evidence is threatened or masked.</param>
/// <param name="AuditBlockHash">Merkle-chained audit block hash recording this assessment.</param>
/// <param name="EvaluatedAtUtc">Injected UTC timestamp when the assessment completed.</param>
/// <param name="SimulationReportArtifactId">Kernel <c>ArtifactId</c> of the saved unmasked <c>SimulationReport</c>, when persisted.</param>
/// <param name="SimulationReportArtifactVersionId">Kernel <c>ArtifactVersionId</c> of the saved unmasked <c>SimulationReport</c> for Part 11 <c>Reviewed</c> attestation.</param>
/// <param name="SimulationResultHash">Canonical SHA-256 content hash of the Kernel simulation result, when executed.</param>
/// <param name="MaskedDependentsCount">Count of masked downstream dependents reported by Kernel lineage/simulation.</param>
/// <param name="StructuralDiffCount">Count of structural protocol element changes reported by Kernel simulation.</param>
/// <param name="AffectedParticipantCount">Count of visible participants impacted by the simulated amendment.</param>
/// <param name="ReconsentParticipantCount">Count of visible participants requiring re-consent under the simulated amendment.</param>
/// <param name="EvidenceRiskReasons">Why prior evidence is not reported as preserved, as sorted reason codes; empty when it is.</param>
public sealed record AmendmentBlastRadiusReport(
    Guid AssessmentId,
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    string BaselineVersion,
    string TargetVersion,
    IReadOnlyList<string> AffectedVisits,
    IReadOnlyList<string> AffectedForms,
    IReadOnlyList<string> AffectedEditChecks,
    IReadOnlyList<string> RegressedRuleIds,
    bool PreservesPriorEvidence,
    string AuditBlockHash,
    DateTimeOffset EvaluatedAtUtc,
    Guid? SimulationReportArtifactId = null,
    Guid? SimulationReportArtifactVersionId = null,
    string? SimulationResultHash = null,
    int? MaskedDependentsCount = null,
    int? StructuralDiffCount = null,
    int? AffectedParticipantCount = null,
    int? ReconsentParticipantCount = null,
    IReadOnlyList<string>? EvidenceRiskReasons = null);
