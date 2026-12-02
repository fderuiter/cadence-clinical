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
public sealed record BlueprintCompilationRequest(
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    string ProtocolVersion,
    string UsdmCanonicalJson,
    IReadOnlyList<string> ScheduleOfActivities,
    IReadOnlyList<string> EditCheckRuleIds,
    string ReasonForChange);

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
public sealed record BlueprintCompilationArtifact(
    Guid BuildId,
    ClinicalTenantId TenantKey,
    ClinicalStudyId StudyKey,
    string ProtocolVersion,
    string BuildFingerprint,
    int ScheduleOfActivitiesCount,
    int EditCheckCount,
    string AuditBlockHash,
    DateTimeOffset CompiledAtUtc);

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
    string ReasonForChange);

/// <summary>Result of protocol amendment blast-radius analysis and edit-check regression verification.</summary>
/// <param name="AssessmentId">Unique identifier of the amendment impact assessment.</param>
/// <param name="TenantKey">Strongly-typed tenant scope identifier.</param>
/// <param name="StudyKey">Strongly-typed study scope identifier.</param>
/// <param name="BaselineVersion">Baseline approved protocol version label.</param>
/// <param name="TargetVersion">Proposed target protocol amendment version label.</param>
/// <param name="AffectedVisits">Deterministic sorted list of added or removed visit codes.</param>
/// <param name="AffectedForms">Deterministic sorted list of added or removed form codes.</param>
/// <param name="AffectedEditChecks">Deterministic sorted list of added, removed, or regressed edit-check rule IDs.</param>
/// <param name="RegressedRuleIds">Deterministic sorted list of rule IDs whose observed regression outcome diverged from expected.</param>
/// <param name="PreservesPriorEvidence">True when prior clinical evidence remains immutable and preserved across the amendment.</param>
/// <param name="AuditBlockHash">Merkle-chained audit block hash recording this assessment.</param>
/// <param name="EvaluatedAtUtc">Injected UTC timestamp when the assessment completed.</param>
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
    DateTimeOffset EvaluatedAtUtc);
