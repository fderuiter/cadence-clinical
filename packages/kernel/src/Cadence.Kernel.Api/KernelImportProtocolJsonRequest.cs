namespace Cadence.Kernel.Api;

/// <summary>JSON request body option for <c>POST /api/v1/kernel/studies/{studyRef}/protocol-imports</c>.</summary>
/// <param name="Format">Optional format hint (<c>auto</c>, <c>odm_xml</c>, <c>usdm_json</c>).</param>
/// <param name="FileName">Optional uploaded file name.</param>
/// <param name="Content">Raw ODM v1.3.2 XML or USDM v4 JSON text, when sending JSON instead of multipart upload.</param>
/// <param name="TemplateIds">Selected bundled CDISC Library template identifiers.</param>
/// <param name="ReplaceForms">True to replace existing draft forms instead of merging into an existing draft.</param>
/// <param name="TemplateAssignments">Optional designer-specified planned activity assignments per selected template.</param>
/// <param name="AmendmentClassification">Optional amendment classification (<c>Substantial</c>, <c>NonSubstantial</c>, or <c>UrgentSafetyMeasure</c>) when importing onto or forking an amended protocol version.</param>
/// <param name="TransitionPolicy">Optional participant transition policy (<c>NewParticipantsOnly</c>, <c>RequiresReconsent</c>, <c>Automatic</c>, or <c>ByCohort</c>) when importing onto or forking an amended protocol version.</param>
/// <param name="ExpectedVersionRef">Optional protocol version the caller had loaded, pinned to its revision (<c>protocol_version:&lt;uuid&gt;@&lt;revision&gt;</c>); the import is refused with 409 when the study has moved on since.</param>
public sealed record KernelImportProtocolJsonRequest(
    string? Format = null,
    string? FileName = null,
    string? Content = null,
    IReadOnlyList<string>? TemplateIds = null,
    bool ReplaceForms = false,
    IReadOnlyList<KernelTemplateActivityAssignmentRequest>? TemplateAssignments = null,
    string? AmendmentClassification = null,
    string? TransitionPolicy = null,
    string? ExpectedVersionRef = null);
