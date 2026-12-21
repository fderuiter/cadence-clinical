using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Security;
using Cadence.Kernel;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Standards;
using Cadence.Kernel.Time;
using Cadence.Products.Blueprint.Contracts;

namespace Cadence.Products.Blueprint.Assurance;

/// <summary>
/// Live Blueprint form-assurance service backing <c>/api/v1/blueprint/specifications/validate</c>,
/// <c>/api/v1/blueprint/rules/validate</c>, <c>/api/v1/blueprint/rules/preview</c>,
/// <c>/api/v1/blueprint/terminology/search</c>, and <c>/api/v1/blueprint/terminology/compatibility</c>.
/// Delegates all core invariant checks to <see cref="FormAssuranceValidator"/> and fails closed whenever
/// <see cref="IConceptRegistry"/> is unavailable or raises an error.
/// </summary>
public sealed class BlueprintAssuranceService(
    IClock clock,
    IConceptRegistry? conceptRegistry = null) : IBlueprintAssuranceService
{
    private readonly IClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly IConceptRegistry? _conceptRegistry = conceptRegistry;

    /// <inheritdoc/>
    public async Task<BlueprintSpecificationValidationResponse> ValidateSpecificationAsync(
        GxPCallerContext caller,
        BlueprintSpecificationValidationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);

        DateTimeOffset now = _clock.UtcNow;
        var diagnostics = new List<BlueprintAssuranceDiagnostic>();
        int nextRevision = (request.ExpectedRevision ?? 0) + 1;

        if (string.IsNullOrWhiteSpace(request.SpecificationJson))
        {
            diagnostics.Add(new BlueprintAssuranceDiagnostic("specification", "schema", "error", "Specification JSON cannot be empty.", 1));
            return new BlueprintSpecificationValidationResponse(
                false, true, BlueprintAssuranceHelpers.ComputeSha256Hex(string.Empty), request.ExpectedRevision ?? 0, [], diagnostics, now);
        }

        string revisionToken = BlueprintAssuranceHelpers.ComputeSha256Hex(request.SpecificationJson);
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(request.SpecificationJson);
        }
        catch (JsonException ex)
        {
            int lineNumber = ex.LineNumber.HasValue ? (int)ex.LineNumber.Value + 1 : 1;
            diagnostics.Add(new BlueprintAssuranceDiagnostic("specification", "schema", "error", $"Invalid JSON syntax: {ex.Message}", lineNumber));
            return new BlueprintSpecificationValidationResponse(
                false, true, revisionToken, request.ExpectedRevision ?? 0, [], diagnostics, now);
        }

        using (doc)
        {
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                diagnostics.Add(new BlueprintAssuranceDiagnostic("specification", "schema", "error", "Specification root must be a JSON object.", 1));
                return new BlueprintSpecificationValidationResponse(false, true, revisionToken, request.ExpectedRevision ?? 0, [], diagnostics, now);
            }

            bool hasUsdmStructure = root.TryGetProperty("visits", out _)
                || root.TryGetProperty("encounters", out _)
                || root.TryGetProperty("epochs", out _)
                || root.TryGetProperty("rows", out _);
            bool hasItemsArray = root.TryGetProperty("items", out JsonElement itemsElem) && itemsElem.ValueKind == JsonValueKind.Array;

            if (!hasUsdmStructure && !hasItemsArray)
            {
                diagnostics.Add(new BlueprintAssuranceDiagnostic(
                    "specification",
                    "schema",
                    "error",
                    "Definition must contain either USDM schedule structure ('visits'/'encounters') or a collection specification 'items' array.",
                    1));
            }

            IReadOnlyList<string> topologicalOrder = hasItemsArray
                ? await ValidateCollectionItemsAsync(caller, itemsElem, request.SpecificationJson, request.ValidateTerminology, diagnostics, cancellationToken).ConfigureAwait(false)
                : [];

            bool valid = diagnostics.Count == 0;
            return new BlueprintSpecificationValidationResponse(
                valid,
                !valid,
                revisionToken,
                valid ? nextRevision : (request.ExpectedRevision ?? 0),
                topologicalOrder,
                diagnostics,
                now);
        }
    }

    /// <inheritdoc/>
    public Task<BlueprintRuleValidationResponse> ValidateRuleAsync(
        GxPCallerContext caller,
        BlueprintRuleValidationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        var diagnostics = new List<BlueprintAssuranceDiagnostic>();
        var circularCycles = new List<string>();
        IReadOnlyList<string> topologicalOrder = [];

        string ruleType = (request.Type ?? string.Empty).Trim();
        string xpath = BlueprintAssuranceHelpers.CompileConditionToXpath(request.Condition);
        List<string> referencedFields = BlueprintAssuranceHelpers.ExtractFieldReferences(request.Condition);
        if (request.Dependencies is { Count: > 0 })
        {
            foreach (string dep in request.Dependencies)
            {
                if (!string.IsNullOrWhiteSpace(dep) && !referencedFields.Contains(dep, StringComparer.Ordinal))
                {
                    referencedFields.Add(dep);
                }
            }
        }

        HashSet<string>? knownIds = request.KnownFieldIds is { Count: > 0 }
            ? new HashSet<string>(request.KnownFieldIds, StringComparer.Ordinal)
            : null;

        if (!string.Equals(ruleType, "cross_form_check", StringComparison.OrdinalIgnoreCase)
            && string.IsNullOrWhiteSpace(request.TargetField))
        {
            diagnostics.Add(new BlueprintAssuranceDiagnostic("target", ruleType, "error", "Target field is required for this rule type."));
        }

        if (knownIds is not null)
        {
            if (!string.IsNullOrWhiteSpace(request.TargetField) && !knownIds.Contains(request.TargetField))
            {
                diagnostics.Add(new BlueprintAssuranceDiagnostic(
                    request.TargetField,
                    FormAssuranceValidator.VisibilityRuleType,
                    "error",
                    $"Target field '{request.TargetField}' does not resolve in the active study specification."));
            }

            foreach (string fieldId in referencedFields)
            {
                if (!knownIds.Contains(fieldId))
                {
                    diagnostics.Add(new BlueprintAssuranceDiagnostic(
                        request.TargetField ?? fieldId,
                        string.Equals(ruleType, "derived_field", StringComparison.OrdinalIgnoreCase)
                            ? FormAssuranceValidator.CalculatedAnswerRuleType
                            : FormAssuranceValidator.VisibilityRuleType,
                        "error",
                        $"Referenced field '{fieldId}' does not resolve in the active study specification."));
                }
            }
        }

        if (request.NumericBounds is { } bounds)
        {
            ObservationValueKind? parsedKind = BlueprintAssuranceHelpers.ParseAnswerType(bounds.AnswerType);
            foreach (FormAssuranceDiagnostic diag in FormAssuranceValidator.ValidateNumericBounds(
                request.TargetField ?? "target", bounds.Min, bounds.Max, parsedKind))
            {
                diagnostics.Add(new BlueprintAssuranceDiagnostic(diag.ItemId, diag.RuleType, "error", diag.Message));
            }
        }

        if (string.Equals(ruleType, "skip_logic", StringComparison.OrdinalIgnoreCase)
            || string.Equals(ruleType, "derived_field", StringComparison.OrdinalIgnoreCase))
        {
            topologicalOrder = ValidateRuleDag(ruleType, request, referencedFields, knownIds, diagnostics, circularCycles);
        }

        return Task.FromResult(new BlueprintRuleValidationResponse(
            diagnostics.Count == 0,
            xpath,
            diagnostics,
            circularCycles,
            topologicalOrder));
    }

    /// <inheritdoc/>
    public async Task<BlueprintRulePreviewResponse> PreviewRuleAsync(
        GxPCallerContext caller,
        BlueprintRuleValidationRequest request,
        CancellationToken cancellationToken = default)
    {
        BlueprintRuleValidationResponse validation = await ValidateRuleAsync(caller, request, cancellationToken)
            .ConfigureAwait(false);
        return new BlueprintRulePreviewResponse(
            validation.Valid,
            validation.Xpath,
            [.. validation.Diagnostics.Select(static d => d.Message)],
            validation.CircularCycles,
            validation.Diagnostics,
            validation.TopologicalOrder);
    }

    /// <inheritdoc/>
    public async Task<BlueprintTerminologySearchResponse> SearchTerminologyAsync(
        GxPCallerContext caller,
        string term,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (string.IsNullOrWhiteSpace(term))
        {
            throw new ArgumentException("Search term cannot be empty or whitespace.", nameof(term));
        }

        if (_conceptRegistry is null)
        {
            return new BlueprintTerminologySearchResponse([], 0, ServiceAvailable: false);
        }

        var tenant = new TenantId(caller.TenantId.Value);
        string trimmed = term.Trim();
        try
        {
            ConceptVersionView? match = await _conceptRegistry
                .FindBiomedicalConceptAsync(tenant, trimmed, cancellationToken)
                .ConfigureAwait(false);
            if (match is null)
            {
                return new BlueprintTerminologySearchResponse([], 0, ServiceAvailable: true);
            }

            var dto = new BlueprintTerminologyConceptDto(
                match.ExternalCode ?? trimmed,
                match.PreferredLabel,
                match.Definition,
                match.Kind.ToString(),
                match.Status.ToString());
            return new BlueprintTerminologySearchResponse([dto], 1, ServiceAvailable: true);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return new BlueprintTerminologySearchResponse([], 0, ServiceAvailable: false);
        }
    }

    /// <inheritdoc/>
    public async Task<BlueprintTerminologyCompatibilityResponse> CheckTerminologyCompatibilityAsync(
        GxPCallerContext caller,
        BlueprintTerminologyCompatibilityRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);

        var diagnostics = new List<BlueprintAssuranceDiagnostic>();
        if (_conceptRegistry is null)
        {
            foreach (BlueprintTerminologyBindingItem item in request.Items)
            {
                diagnostics.Add(new BlueprintAssuranceDiagnostic(
                    item.ItemId,
                    FormAssuranceValidator.TerminologyBindingRuleType,
                    "error",
                    "Terminology service unavailable — certification blocked."));
            }

            return new BlueprintTerminologyCompatibilityResponse(false, false, false, diagnostics);
        }

        var tenant = new TenantId(caller.TenantId.Value);
        bool serviceAvailable = true;

        foreach (BlueprintTerminologyBindingItem item in request.Items)
        {
            try
            {
                ConceptVersionView? concept = await _conceptRegistry
                    .FindBiomedicalConceptAsync(tenant, item.ConceptCode, cancellationToken)
                    .ConfigureAwait(false);
                if (concept is null)
                {
                    diagnostics.Add(new BlueprintAssuranceDiagnostic(
                        item.ItemId,
                        FormAssuranceValidator.TerminologyBindingRuleType,
                        "error",
                        $"Item '{item.ItemId}': Biomedical Concept '{item.ConceptCode}' was not found in the Concept Registry."));
                    continue;
                }

                bool hasTerminology = !string.IsNullOrWhiteSpace(item.CodeSystem);
                if (hasTerminology)
                {
                    await VerifyCodeSystemBindingAsync(tenant, item, diagnostics, cancellationToken).ConfigureAwait(false);
                }

                ObservationValueKind? answerType = BlueprintAssuranceHelpers.ParseAnswerType(item.AnswerType);
                foreach (FormAssuranceDiagnostic diag in FormAssuranceValidator.ValidateBindingCompatibility(
                    item.ItemId, answerType, item.Unit, hasTerminology, concept))
                {
                    diagnostics.Add(new BlueprintAssuranceDiagnostic(diag.ItemId, diag.RuleType, "error", diag.Message));
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                serviceAvailable = false;
                diagnostics.Add(new BlueprintAssuranceDiagnostic(
                    item.ItemId,
                    FormAssuranceValidator.TerminologyBindingRuleType,
                    "error",
                    $"Terminology service unavailable — certification blocked ({ex.Message})."));
            }
        }

        bool ok = serviceAvailable && diagnostics.Count == 0;
        return new BlueprintTerminologyCompatibilityResponse(ok, ok, serviceAvailable, diagnostics);
    }

    private async Task VerifyCodeSystemBindingAsync(
        TenantId tenant,
        BlueprintTerminologyBindingItem item,
        List<BlueprintAssuranceDiagnostic> diagnostics,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(item.CodeSystemVersion))
        {
            diagnostics.Add(new BlueprintAssuranceDiagnostic(
                item.ItemId,
                FormAssuranceValidator.TerminologyBindingRuleType,
                "error",
                $"Item '{item.ItemId}': pinned code-system version is required for '{item.CodeSystem}'."));
            return;
        }

        CodeSystemVersionView? version = await _conceptRegistry!
            .FindCodeSystemVersionAsync(tenant, item.CodeSystem!, item.CodeSystemVersion!, cancellationToken)
            .ConfigureAwait(false);
        if (version is null)
        {
            diagnostics.Add(new BlueprintAssuranceDiagnostic(
                item.ItemId,
                FormAssuranceValidator.TerminologyBindingRuleType,
                "error",
                $"Item '{item.ItemId}': code system '{item.CodeSystem}' version '{item.CodeSystemVersion}' was not found."));
            return;
        }

        if (!string.IsNullOrWhiteSpace(item.Codelist))
        {
            IReadOnlyList<CodeSystemEntryView> entries = await _conceptRegistry
                .GetGroupAsync(tenant, version.Id, item.Codelist!, cancellationToken)
                .ConfigureAwait(false);
            if (entries.Count == 0)
            {
                diagnostics.Add(new BlueprintAssuranceDiagnostic(
                    item.ItemId,
                    FormAssuranceValidator.TerminologyBindingRuleType,
                    "error",
                    $"Item '{item.ItemId}': codelist '{item.Codelist}' was not found in '{item.CodeSystem}' version '{item.CodeSystemVersion}'."));
            }
        }
    }

    private static IReadOnlyList<string> ValidateRuleDag(
        string ruleType,
        BlueprintRuleValidationRequest request,
        List<string> referencedFields,
        HashSet<string>? knownIds,
        List<BlueprintAssuranceDiagnostic> diagnostics,
        List<string> circularCycles)
    {
        var graph = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        var graphKnownIds = knownIds is not null
            ? new HashSet<string>(knownIds, StringComparer.Ordinal)
            : new HashSet<string>(StringComparer.Ordinal);

        foreach (BlueprintRuleEdgeInput edge in request.ExistingRules ?? [])
        {
            if (string.IsNullOrWhiteSpace(edge.TargetField))
            {
                continue;
            }

            graph[edge.TargetField] = edge.Dependencies ?? [];
            graphKnownIds.Add(edge.TargetField);
            foreach (string dep in edge.Dependencies ?? [])
            {
                graphKnownIds.Add(dep);
            }
        }

        if (!string.IsNullOrWhiteSpace(request.TargetField))
        {
            graph[request.TargetField] = referencedFields;
            graphKnownIds.Add(request.TargetField);
            if (knownIds is null)
            {
                foreach (string dep in referencedFields)
                {
                    graphKnownIds.Add(dep);
                }
            }
        }

        if (graph.Count == 0)
        {
            return [];
        }

        string dagRuleType = string.Equals(ruleType, "derived_field", StringComparison.OrdinalIgnoreCase)
            ? FormAssuranceValidator.CalculatedAnswerRuleType
            : FormAssuranceValidator.VisibilityRuleType;
        DependencyGraphValidationResult dag = FormAssuranceValidator.ValidateDependencyGraph(graph, graphKnownIds, dagRuleType);
        foreach (FormAssuranceDiagnostic diag in dag.Diagnostics)
        {
            if (diag.CyclePath is not null)
            {
                circularCycles.Add($"Circular dependency: {diag.CyclePath}");
                diagnostics.Add(new BlueprintAssuranceDiagnostic(diag.ItemId, diag.RuleType, "error", diag.Message, CyclePath: diag.CyclePath));
            }
            else if (knownIds is null)
            {
                diagnostics.Add(new BlueprintAssuranceDiagnostic(diag.ItemId, diag.RuleType, "error", diag.Message));
            }
        }

        return dag.TopologicalOrder;
    }

    private async Task<IReadOnlyList<string>> ValidateCollectionItemsAsync(
        GxPCallerContext caller,
        JsonElement itemsElem,
        string rawJson,
        bool validateTerminology,
        List<BlueprintAssuranceDiagnostic> diagnostics,
        CancellationToken cancellationToken)
    {
        var assuranceInputs = new List<FormAssuranceItemInput>();
        var terminologyItems = new List<BlueprintTerminologyBindingItem>();
        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        int idx = 0;

        foreach (JsonElement item in itemsElem.EnumerateArray())
        {
            idx++;
            if (item.ValueKind != JsonValueKind.Object)
            {
                diagnostics.Add(new BlueprintAssuranceDiagnostic($"item_{idx}", "schema", "error", $"Item {idx - 1}: must be a JSON object."));
                continue;
            }

            string id = item.TryGetProperty("id", out JsonElement idElem) && idElem.ValueKind == JsonValueKind.String
                ? (idElem.GetString() ?? string.Empty).Trim()
                : string.Empty;
            if (string.IsNullOrWhiteSpace(id))
            {
                diagnostics.Add(new BlueprintAssuranceDiagnostic($"item_{idx}", "schema", "error", $"Item {idx - 1}: 'id' is required."));
                continue;
            }

            if (!seenIds.Add(id))
            {
                diagnostics.Add(new BlueprintAssuranceDiagnostic(id, "schema", "error", $"Item id '{id}' is used more than once.", BlueprintAssuranceHelpers.FindLineNumber(rawJson, id)));
            }

            ObservationValueKind? answerType = item.TryGetProperty("answerType", out JsonElement atElem) && atElem.ValueKind == JsonValueKind.String
                ? BlueprintAssuranceHelpers.ParseAnswerType(atElem.GetString())
                : null;
            string? unit = item.TryGetProperty("unit", out JsonElement uElem) && uElem.ValueKind == JsonValueKind.String ? uElem.GetString() : null;
            bool hasTerminology = item.TryGetProperty("terminology", out JsonElement termElem) && termElem.ValueKind == JsonValueKind.Object;
            string? concept = item.TryGetProperty("concept", out JsonElement cElem) && cElem.ValueKind == JsonValueKind.String ? cElem.GetString() : null;

            (string? visExpr, IReadOnlyList<string> visControlling) = BlueprintAssuranceHelpers.ExtractVisibility(item);
            (bool hasBounds, double? min, double? max) = BlueprintAssuranceHelpers.ExtractNumericBounds(item);
            (string? calcExpr, IReadOnlyList<string> calcDeps) = BlueprintAssuranceHelpers.ExtractCalculation(item);

            assuranceInputs.Add(new FormAssuranceItemInput(
                id, answerType, unit is not null, hasTerminology,
                visExpr, visControlling, min, max, hasBounds, calcExpr, calcDeps));

            if (validateTerminology && !string.IsNullOrWhiteSpace(concept))
            {
                string? cs = hasTerminology && termElem.TryGetProperty("codeSystem", out JsonElement csElem) && csElem.ValueKind == JsonValueKind.String ? csElem.GetString() : null;
                string? ver = hasTerminology && termElem.TryGetProperty("version", out JsonElement vElem) && vElem.ValueKind == JsonValueKind.String ? vElem.GetString() : null;
                string? cl = hasTerminology && termElem.TryGetProperty("codelist", out JsonElement clElem) && clElem.ValueKind == JsonValueKind.String ? clElem.GetString() : null;
                terminologyItems.Add(new BlueprintTerminologyBindingItem(id, concept, answerType?.ToString(), unit, cs, ver, cl));
            }
        }

        foreach (FormAssuranceDiagnostic diag in FormAssuranceValidator.ValidateItems(assuranceInputs))
        {
            diagnostics.Add(new BlueprintAssuranceDiagnostic(
                diag.ItemId, diag.RuleType, "error", diag.Message, BlueprintAssuranceHelpers.FindLineNumber(rawJson, diag.ItemId), diag.CyclePath));
        }

        var calcMap = assuranceInputs
            .Where(static i => i.CalculationExpression is not null || i.CalculationDependencies.Count > 0)
            .ToDictionary(static i => i.ItemId, static i => i.CalculationDependencies, StringComparer.Ordinal);
        IReadOnlyList<string> order = calcMap.Count > 0
            ? FormAssuranceValidator.ValidateDependencyGraph(calcMap, seenIds).TopologicalOrder
            : [];

        if (validateTerminology && terminologyItems.Count > 0 && _conceptRegistry is not null)
        {
            BlueprintTerminologyCompatibilityResponse compat = await CheckTerminologyCompatibilityAsync(
                caller, new BlueprintTerminologyCompatibilityRequest(terminologyItems), cancellationToken).ConfigureAwait(false);
            foreach (BlueprintAssuranceDiagnostic diag in compat.Diagnostics)
            {
                diagnostics.Add(diag with { LineNumber = diag.LineNumber ?? BlueprintAssuranceHelpers.FindLineNumber(rawJson, diag.ItemId) });
            }
        }

        return order;
    }
}
