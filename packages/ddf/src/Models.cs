using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Cadence.Ddf;

/// <summary>An item's text in one language (a BCP 47 tag); the templates write one label and hint per language.</summary>
public record ItemLocalization(
    string Language,
    string Label,
    string? Description = null,
    string? Hint = null
);

[System.Diagnostics.CodeAnalysis.SuppressMessage("SonarAnalyzer.CSharp", "S101:Types should name in PascalCase", Justification = "DDF acronym naming convention")]
public record DDFItemIR(
    string Id,
    string Name,
    string Type = "string",
    string? Appearance = null,
    string? Relevant = null,
    string? Constraint = null,
    string? ConstraintMessage = null,
    string? ConstraintSeverity = null,
    string? ConstraintCode = null,
    IReadOnlyList<ItemLocalization>? Localizations = null,
    bool? Required = null,
    string? CodelistId = null,
    [property: JsonIgnore] DDFCodelistIR? Codelist = null
);

/// <summary>One choice of a codelist: the code that is recorded and the label a person reads.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("SonarAnalyzer.CSharp", "S101:Types should name in PascalCase", Justification = "DDF acronym naming convention")]
public record DDFCodeIR(
    string Code,
    string Label,
    string? SubmissionValue = null
);

/// <summary>
/// The values a coded item takes, named by code system, release and codelist. <paramref name="Codes"/> is empty when
/// the item takes any code of the codelist or release and the codes are not listed.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("SonarAnalyzer.CSharp", "S101:Types should name in PascalCase", Justification = "DDF acronym naming convention")]
public record DDFCodelistIR(
    string Id,
    string Name,
    IReadOnlyList<DDFCodeIR> Codes,
    string? Codelist = null,
    string? SystemUri = null,
    string? Version = null
);

/// <summary>One form of a study, with its items in order.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("SonarAnalyzer.CSharp", "S101:Types should name in PascalCase", Justification = "DDF acronym naming convention")]
public record DDFFormIR(
    string Id,
    string GroupId,
    string Name,
    string Title,
    bool Repeating,
    IReadOnlyList<string> ItemIds,
    [property: JsonIgnore] IReadOnlyList<DDFItemIR>? Items = null
);

/// <summary>Something the design states that the compiled forms do not carry.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("SonarAnalyzer.CSharp", "S101:Types should name in PascalCase", Justification = "DDF acronym naming convention")]
public record DDFNoteIR(
    string Source,
    string Message
);

[System.Diagnostics.CodeAnalysis.SuppressMessage("SonarAnalyzer.CSharp", "S101:Types should name in PascalCase", Justification = "DDF acronym naming convention")]
public record DDFStudyIR(
    string StudyId,
    string Name,
    IReadOnlyList<DDFItemIR>? Items = null,
    string? Version = null,
    IReadOnlyDictionary<string, object?>? Metadata = null,
    IReadOnlyList<DDFFormIR>? Forms = null,
    IReadOnlyList<DDFCodelistIR>? Codelists = null,
    IReadOnlyList<DDFNoteIR>? Notes = null
);

public record AccessibilityReport(
    string Status = "PASS",
    string FormHash = "",
    IReadOnlyList<IReadOnlyDictionary<string, object?>>? Violations = null,
    IReadOnlyList<IReadOnlyDictionary<string, object?>>? Passes = null,
    IReadOnlyList<IReadOnlyDictionary<string, object?>>? Incomplete = null,
    IReadOnlyList<IReadOnlyDictionary<string, object?>>? Inapplicable = null,
    IReadOnlyList<string>? LayoutErrors = null
);

public record CompileOptions(
    bool ValidateAccessibility = true,
    string DefaultLanguage = "en",
    bool StrictSchemaValidation = true
);

[System.Diagnostics.CodeAnalysis.SuppressMessage("SonarAnalyzer.CSharp", "S101:Types should name in PascalCase", Justification = "DDF acronym naming convention")]
public record DDFCompilationResult(
    string StudyId,
    string Name,
    string OdmXml,
    string OpenRosaXml,
    string FormHash,
    IReadOnlyList<IReadOnlyDictionary<string, object?>>? Warnings = null,
    AccessibilityReport? AccessibilityReport = null,
    string Status = "COMPLETED"
);
