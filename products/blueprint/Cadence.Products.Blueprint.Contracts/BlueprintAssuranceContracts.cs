using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;

namespace Cadence.Products.Blueprint.Contracts;

/// <summary>Structured assurance diagnostic returned by live Blueprint validation endpoints.</summary>
/// <param name="ItemId">Question, item, or target identifier associated with the finding.</param>
/// <param name="RuleType">Assurance rule category (<c>schema</c>, <c>visibility</c>, <c>numeric_bounds</c>, <c>calculated_answer</c>, <c>terminology_binding</c>).</param>
/// <param name="Severity">Diagnostic severity (<c>error</c> or <c>warning</c>).</param>
/// <param name="Message">Actionable human-readable diagnostic message.</param>
/// <param name="LineNumber">Optional 1-based line hint within the submitted JSON text.</param>
/// <param name="CyclePath">Optional cycle path trace when a circular dependency is detected.</param>
public sealed record BlueprintAssuranceDiagnostic(
    string ItemId,
    string RuleType,
    string Severity,
    string Message,
    int? LineNumber = null,
    string? CyclePath = null);

/// <summary>Request to validate a candidate collection specification or USDM definition text before explicit apply (<c>WORK-FEAT-720</c>).</summary>
/// <param name="SpecificationJson">Raw JSON text of the pending collection specification or USDM study definition.</param>
/// <param name="StudyKey">Optional study identifier for scoped validation.</param>
/// <param name="ExpectedRevision">Optional client-applied revision token to detect stale refreshes.</param>
/// <param name="ValidateTerminology">Whether to verify concept and terminology bindings via <c>IConceptRegistry</c>.</param>
public sealed record BlueprintSpecificationValidationRequest(
    string SpecificationJson,
    Guid? StudyKey = null,
    int? ExpectedRevision = null,
    bool ValidateTerminology = true);

/// <summary>Result of validating a pending specification candidate.</summary>
/// <param name="Valid">True when the candidate has zero blocking errors and may be applied.</param>
/// <param name="CertificationBlocked">True when any error or terminology lookup failure blocks certification.</param>
/// <param name="RevisionToken">Deterministic revision token computed from the validated payload.</param>
/// <param name="AppliedRevision">Suggested next revision number when applied.</param>
/// <param name="TopologicalOrder">Deterministic evaluation order for valid calculated items.</param>
/// <param name="Diagnostics">Structured item-scoped diagnostics; empty when valid.</param>
/// <param name="ValidatedAtUtc">Injected UTC timestamp of validation.</param>
public sealed record BlueprintSpecificationValidationResponse(
    bool Valid,
    bool CertificationBlocked,
    string RevisionToken,
    int AppliedRevision,
    IReadOnlyList<string> TopologicalOrder,
    IReadOnlyList<BlueprintAssuranceDiagnostic> Diagnostics,
    DateTimeOffset ValidatedAtUtc);

/// <summary>Numeric range constraint declared on a rule or question (<c>WORK-FEAT-728</c>).</summary>
/// <param name="Min">Optional inclusive minimum value.</param>
/// <param name="Max">Optional inclusive maximum value.</param>
/// <param name="AnswerType">Optional declared answer type name.</param>
public sealed record BlueprintNumericBoundsInput(
    double? Min = null,
    double? Max = null,
    string? AnswerType = null);

/// <summary>Existing rule edge included for multi-hop cycle analysis.</summary>
/// <param name="RuleId">Rule identifier.</param>
/// <param name="Type">Rule classification (<c>skip_logic</c>, <c>derived_field</c>, <c>constraint</c>, <c>edit_check</c>, <c>cross_form_check</c>).</param>
/// <param name="TargetField">Target field identifier.</param>
/// <param name="Dependencies">Referenced source field identifiers.</param>
public sealed record BlueprintRuleEdgeInput(
    string RuleId,
    string Type,
    string TargetField,
    IReadOnlyList<string> Dependencies);

/// <summary>Request to validate or preview a study authoring rule (<c>WORK-FEAT-726</c>, <c>728</c>, <c>729</c>).</summary>
/// <param name="Type">Rule classification (<c>skip_logic</c>, <c>constraint</c>, <c>edit_check</c>, <c>derived_field</c>, <c>cross_form_check</c>).</param>
/// <param name="Condition">AST condition or calculation expression object.</param>
/// <param name="TargetField">Optional target field identifier.</param>
/// <param name="TargetForm">Optional target form identifier.</param>
/// <param name="Action">Optional visibility action (<c>show</c> or <c>hide</c>).</param>
/// <param name="QueryMessage">Optional auto-query or validation message.</param>
/// <param name="KnownFieldIds">Declared field identifiers in the active study specification.</param>
/// <param name="NumericBounds">Optional numeric bounds declared on the target field.</param>
/// <param name="Dependencies">Explicit dependency field identifiers for <c>derived_field</c> rules.</param>
/// <param name="ExistingRules">Existing active rules in the specification for multi-hop DAG cycle checks.</param>
/// <param name="SampleValues">Optional synthetic input values for non-mutating rule preview.</param>
public sealed record BlueprintRuleValidationRequest(
    string Type,
    JsonElement? Condition = null,
    string? TargetField = null,
    string? TargetForm = null,
    string? Action = null,
    string? QueryMessage = null,
    IReadOnlyList<string>? KnownFieldIds = null,
    BlueprintNumericBoundsInput? NumericBounds = null,
    IReadOnlyList<string>? Dependencies = null,
    IReadOnlyList<BlueprintRuleEdgeInput>? ExistingRules = null,
    IReadOnlyDictionary<string, JsonElement>? SampleValues = null);

/// <summary>Structured result of live rule validation.</summary>
/// <param name="Valid">True when the rule passed all assurance checks.</param>
/// <param name="Xpath">Compiled XPath representation of the rule condition.</param>
/// <param name="Diagnostics">Structured validation diagnostics.</param>
/// <param name="CircularCycles">Exact cycle path descriptions when circular dependencies are detected.</param>
/// <param name="TopologicalOrder">Deterministic evaluation order when acyclic.</param>
public sealed record BlueprintRuleValidationResponse(
    bool Valid,
    string Xpath,
    IReadOnlyList<BlueprintAssuranceDiagnostic> Diagnostics,
    IReadOnlyList<string> CircularCycles,
    IReadOnlyList<string> TopologicalOrder);

/// <summary>Deterministic, non-mutating rule preview response.</summary>
/// <param name="Valid">True when preview validation succeeded without blocking errors.</param>
/// <param name="Xpath">Compiled XPath expression.</param>
/// <param name="Failures">Human-readable failure diagnostics.</param>
/// <param name="CircularCycles">Detected cycle paths.</param>
/// <param name="Diagnostics">Structured assurance diagnostics.</param>
/// <param name="TopologicalOrder">Deterministic evaluation order.</param>
public sealed record BlueprintRulePreviewResponse(
    bool Valid,
    string Xpath,
    IReadOnlyList<string> Failures,
    IReadOnlyList<string> CircularCycles,
    IReadOnlyList<BlueprintAssuranceDiagnostic> Diagnostics,
    IReadOnlyList<string> TopologicalOrder);

/// <summary>Single concept entry returned by live Blueprint terminology search.</summary>
/// <param name="ConceptCode">CDISC or external concept code (e.g. <c>C25298</c>).</param>
/// <param name="PreferredName">Human-readable preferred label.</param>
/// <param name="Definition">Concept definition text.</param>
/// <param name="Kind">Concept kind (<c>BiomedicalConcept</c>, <c>DataElement</c>, <c>Qualifier</c>, <c>Unit</c>).</param>
/// <param name="Status">Lifecycle status (<c>Active</c> or <c>Deprecated</c>).</param>
public sealed record BlueprintTerminologyConceptDto(
    string ConceptCode,
    string PreferredName,
    string Definition,
    string Kind,
    string Status);

/// <summary>Response for live Blueprint terminology search (<c>WORK-FEAT-732</c>).</summary>
/// <param name="Results">Matching concepts resolved from the tenant Concept Registry.</param>
/// <param name="TotalCount">Total number of returned matches.</param>
/// <param name="ServiceAvailable">True when the Concept Registry responded cleanly.</param>
public sealed record BlueprintTerminologySearchResponse(
    IReadOnlyList<BlueprintTerminologyConceptDto> Results,
    int TotalCount,
    bool ServiceAvailable);

/// <summary>Single item binding to verify for answer-type vs. resolved-term compatibility.</summary>
/// <param name="ItemId">Question identifier.</param>
/// <param name="ConceptCode">CDISC Biomedical Concept C-code.</param>
/// <param name="AnswerType">Configured answer type (<c>Quantity</c>, <c>Coded</c>, <c>Text</c>, <c>Boolean</c>, <c>DateTime</c>).</param>
/// <param name="Unit">Optional UCUM unit.</param>
/// <param name="CodeSystem">Optional pinned code-system URI.</param>
/// <param name="CodeSystemVersion">Optional pinned code-system version.</param>
/// <param name="Codelist">Optional codelist C-code.</param>
public sealed record BlueprintTerminologyBindingItem(
    string ItemId,
    string ConceptCode,
    string? AnswerType = null,
    string? Unit = null,
    string? CodeSystem = null,
    string? CodeSystemVersion = null,
    string? Codelist = null);

/// <summary>Request to verify answer-type vs. resolved-term compatibility (<c>WORK-FEAT-732</c>).</summary>
/// <param name="Items">Question bindings to check.</param>
public sealed record BlueprintTerminologyCompatibilityRequest(
    IReadOnlyList<BlueprintTerminologyBindingItem> Items);

/// <summary>Fail-closed result of terminology binding compatibility verification.</summary>
/// <param name="Compatible">True only when every binding resolved and passed compatibility checks.</param>
/// <param name="Certified">True only when the Concept Registry succeeded and zero blockers were found.</param>
/// <param name="ServiceAvailable">False when the Concept Registry was unavailable or threw an error.</param>
/// <param name="Diagnostics">Item-scoped compatibility or lookup-failure diagnostics.</param>
public sealed record BlueprintTerminologyCompatibilityResponse(
    bool Compatible,
    bool Certified,
    bool ServiceAvailable,
    IReadOnlyList<BlueprintAssuranceDiagnostic> Diagnostics);

/// <summary>Service contract for live Blueprint specification, rule, and terminology assurance.</summary>
public interface IBlueprintAssuranceService
{
    /// <summary>Validates pending collection specification or USDM JSON text before explicit apply.</summary>
    Task<BlueprintSpecificationValidationResponse> ValidateSpecificationAsync(
        GxPCallerContext caller,
        BlueprintSpecificationValidationRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Validates a visibility, numeric-bounds, edit-check, or calculated-answer rule.</summary>
    Task<BlueprintRuleValidationResponse> ValidateRuleAsync(
        GxPCallerContext caller,
        BlueprintRuleValidationRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Runs a deterministic, non-mutating rule preview.</summary>
    Task<BlueprintRulePreviewResponse> PreviewRuleAsync(
        GxPCallerContext caller,
        BlueprintRuleValidationRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Queries the tenant Concept Registry for terminology concepts; fails closed when unavailable.</summary>
    Task<BlueprintTerminologySearchResponse> SearchTerminologyAsync(
        GxPCallerContext caller,
        string term,
        CancellationToken cancellationToken = default);

    /// <summary>Verifies answer-type vs. resolved-term compatibility; fails closed on mismatch or lookup failure.</summary>
    Task<BlueprintTerminologyCompatibilityResponse> CheckTerminologyCompatibilityAsync(
        GxPCallerContext caller,
        BlueprintTerminologyCompatibilityRequest request,
        CancellationToken cancellationToken = default);
}
