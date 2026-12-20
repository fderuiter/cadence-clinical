using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using Cadence.Kernel.Evidence;
using Cadence.Kernel.Knowledge;

namespace Cadence.Kernel.Standards;

/// <summary>
/// A structured assurance diagnostic emitted when a form definition, rule, calculation graph,
/// or terminology binding violates Kernel form-assurance invariants (<c>WORK-FEAT-726</c>,
/// <c>WORK-FEAT-728</c>, <c>WORK-FEAT-729</c>, <c>WORK-FEAT-732</c>).
/// </summary>
/// <param name="ItemId">The offending question or item identifier.</param>
/// <param name="RuleType">The rule category (e.g. <c>visibility</c>, <c>numeric_bounds</c>, <c>calculated_answer</c>, <c>terminology_binding</c>).</param>
/// <param name="Message">Actionable diagnostic text identifying the exact problem.</param>
/// <param name="CyclePath">Optional cycle trace (for example <c>BMI -> Weight -> BMI</c>) when a dependency cycle is detected.</param>
public sealed record FormAssuranceDiagnostic(
    string ItemId,
    string RuleType,
    string Message,
    string? CyclePath = null);

/// <summary>
/// Result of validating a directed dependency graph of calculated answers or rules via Kahn's topological sort.
/// </summary>
/// <param name="TopologicalOrder">Deterministic evaluation order of valid acyclic nodes.</param>
/// <param name="Diagnostics">Unresolved-dependency or cycle diagnostics; empty when the graph is a valid DAG.</param>
public sealed record DependencyGraphValidationResult(
    IReadOnlyList<string> TopologicalOrder,
    IReadOnlyList<FormAssuranceDiagnostic> Diagnostics)
{
    /// <summary>True when no unresolved dependencies or cycles were found.</summary>
    public bool IsValid => Diagnostics.Count == 0;
}

/// <summary>
/// Lightweight projection of a form item's assurance metadata for cross-item validation.
/// </summary>
/// <param name="ItemId">The item identifier within the specification.</param>
/// <param name="AnswerType">Optional explicit answer type.</param>
/// <param name="HasUnit">Whether the item declares a UCUM quantity unit.</param>
/// <param name="HasTerminology">Whether the item declares a coded terminology reference.</param>
/// <param name="VisibilityExpression">Optional visibility condition expression.</param>
/// <param name="VisibilityControllingItemIds">Controlling item identifiers referenced by the visibility condition.</param>
/// <param name="Min">Optional inclusive numeric lower bound.</param>
/// <param name="Max">Optional inclusive numeric upper bound.</param>
/// <param name="HasNumericBounds">Whether numeric bounds were declared on the item.</param>
/// <param name="CalculationExpression">Optional calculated answer expression.</param>
/// <param name="CalculationDependencies">Item identifiers referenced by the calculated answer.</param>
public sealed record FormAssuranceItemInput(
    string ItemId,
    ObservationValueKind? AnswerType,
    bool HasUnit,
    bool HasTerminology,
    string? VisibilityExpression,
    IReadOnlyList<string> VisibilityControllingItemIds,
    double? Min,
    double? Max,
    bool HasNumericBounds,
    string? CalculationExpression,
    IReadOnlyList<string> CalculationDependencies);

/// <summary>
/// Pure, deterministic Kernel form-assurance validator shared by <c>Cadence.Standards</c> and
/// <c>Cadence.Products.Blueprint</c> so both enforce identical fail-closed checks on visibility conditions,
/// numeric bounds, calculated-answer DAGs, and terminology binding compatibility.
/// </summary>
public static class FormAssuranceValidator
{
    /// <summary>Rule type identifier for visibility condition diagnostics (<c>WORK-FEAT-726</c>).</summary>
    public const string VisibilityRuleType = "visibility";

    /// <summary>Rule type identifier for numeric bounds diagnostics (<c>WORK-FEAT-728</c>).</summary>
    public const string NumericBoundsRuleType = "numeric_bounds";

    /// <summary>Rule type identifier for calculated answer diagnostics (<c>WORK-FEAT-729</c>).</summary>
    public const string CalculatedAnswerRuleType = "calculated_answer";

    /// <summary>Rule type identifier for terminology binding compatibility diagnostics (<c>WORK-FEAT-732</c>).</summary>
    public const string TerminologyBindingRuleType = "terminology_binding";

    /// <summary>
    /// Validates cross-item visibility targets, numeric bounds compatibility, and calculated-answer DAGs
    /// across all items in a specification.
    /// </summary>
    public static IReadOnlyList<FormAssuranceDiagnostic> ValidateItems(IReadOnlyList<FormAssuranceItemInput> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        var diagnostics = new List<FormAssuranceDiagnostic>();
        var declaredIds = new HashSet<string>(
            items.Select(static i => i.ItemId),
            StringComparer.Ordinal);

        var calcDependencies = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);

        foreach (FormAssuranceItemInput item in items)
        {
            ValidateVisibility(item, declaredIds, diagnostics);
            ValidateNumericBounds(item, diagnostics);

            if (item.CalculationExpression is not null || item.CalculationDependencies.Count > 0)
            {
                if (string.IsNullOrWhiteSpace(item.CalculationExpression))
                {
                    diagnostics.Add(new FormAssuranceDiagnostic(
                        item.ItemId,
                        CalculatedAnswerRuleType,
                        $"Item '{item.ItemId}': 'calculatedAnswer.expression' must be non-blank text."));
                }

                calcDependencies[item.ItemId] = item.CalculationDependencies;
            }
        }

        if (calcDependencies.Count > 0)
        {
            DependencyGraphValidationResult dag = ValidateDependencyGraph(
                calcDependencies,
                declaredIds,
                CalculatedAnswerRuleType);
            diagnostics.AddRange(dag.Diagnostics);
        }

        return diagnostics;
    }

    /// <summary>
    /// Validates numeric answer bounds (<paramref name="min"/> and <paramref name="max"/>) for finiteness,
    /// non-inversion (<c>min &lt;= max</c>), and answer-type compatibility (<c>WORK-FEAT-728</c>).
    /// </summary>
    public static IReadOnlyList<FormAssuranceDiagnostic> ValidateNumericBounds(
        string itemId,
        double? min,
        double? max,
        ObservationValueKind? effectiveKind)
    {
        var diagnostics = new List<FormAssuranceDiagnostic>();
        if (effectiveKind is { } kind && kind != ObservationValueKind.Quantity)
        {
            diagnostics.Add(new FormAssuranceDiagnostic(
                itemId,
                NumericBoundsRuleType,
                $"Item '{itemId}': 'numericBounds' is incompatible with non-numeric answer type '{kind}'."));
        }

        if (min is { } minVal && (!double.IsFinite(minVal)))
        {
            diagnostics.Add(new FormAssuranceDiagnostic(
                itemId,
                NumericBoundsRuleType,
                $"Item '{itemId}': 'numericBounds.min' must be a finite number."));
        }

        if (max is { } maxVal && (!double.IsFinite(maxVal)))
        {
            diagnostics.Add(new FormAssuranceDiagnostic(
                itemId,
                NumericBoundsRuleType,
                $"Item '{itemId}': 'numericBounds.max' must be a finite number."));
        }

        if (min is { } lo && max is { } hi && double.IsFinite(lo) && double.IsFinite(hi) && lo > hi)
        {
            diagnostics.Add(new FormAssuranceDiagnostic(
                itemId,
                NumericBoundsRuleType,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Item '{0}': numericBounds minimum ({1}) exceeds maximum ({2}).",
                    itemId,
                    lo,
                    hi)));
        }

        return diagnostics;
    }

    /// <summary>
    /// Runs Kahn's topological sort across <paramref name="nodeDependencies"/> (mapping target item id to its
    /// referenced dependency item ids), rejecting unresolved dependencies and direct or multi-hop cycles with
    /// the exact cycle path (<c>WORK-FEAT-729</c>).
    /// </summary>
    public static DependencyGraphValidationResult ValidateDependencyGraph(
        IReadOnlyDictionary<string, IReadOnlyList<string>> nodeDependencies,
        IReadOnlySet<string> knownItemIds,
        string ruleType = CalculatedAnswerRuleType)
    {
        ArgumentNullException.ThrowIfNull(nodeDependencies);
        ArgumentNullException.ThrowIfNull(knownItemIds);

        var diagnostics = new List<FormAssuranceDiagnostic>();
        var nodes = new SortedSet<string>(nodeDependencies.Keys, StringComparer.Ordinal);
        var inDegree = new Dictionary<string, int>(StringComparer.Ordinal);
        var dependents = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var resolvedDeps = new Dictionary<string, List<string>>(StringComparer.Ordinal);

        foreach (string node in nodes)
        {
            inDegree[node] = 0;
            dependents[node] = [];
            resolvedDeps[node] = [];
        }

        foreach (string target in nodes)
        {
            IReadOnlyList<string> deps = nodeDependencies[target];
            var seenForTarget = new HashSet<string>(StringComparer.Ordinal);
            foreach (string dep in deps)
            {
                if (string.IsNullOrWhiteSpace(dep))
                {
                    diagnostics.Add(new FormAssuranceDiagnostic(
                        target,
                        ruleType,
                        $"Item '{target}': dependency reference must be non-blank."));
                    continue;
                }

                if (!knownItemIds.Contains(dep))
                {
                    diagnostics.Add(new FormAssuranceDiagnostic(
                        target,
                        ruleType,
                        $"Item '{target}': dependency '{dep}' does not resolve to any declared item in the specification."));
                    continue;
                }

                if (!seenForTarget.Add(dep))
                {
                    continue;
                }

                if (nodes.Contains(dep))
                {
                    dependents[dep].Add(target);
                    resolvedDeps[target].Add(dep);
                    inDegree[target] = inDegree[target] + 1;
                }
            }
        }

        // Kahn's topological sort with deterministic lexicographical ordering
        var ready = new SortedSet<string>(
            nodes.Where(n => inDegree[n] == 0),
            StringComparer.Ordinal);
        var order = new List<string>(nodes.Count);

        while (ready.Count > 0)
        {
            string current = ready.Min!;
            ready.Remove(current);
            order.Add(current);

            foreach (string next in dependents[current])
            {
                inDegree[next]--;
                if (inDegree[next] == 0)
                {
                    ready.Add(next);
                }
            }
        }

        if (order.Count < nodes.Count)
        {
            var cycleNodes = new HashSet<string>(
                nodes.Where(n => inDegree[n] > 0),
                StringComparer.Ordinal);
            var reportedCycles = new HashSet<string>(StringComparer.Ordinal);

            foreach (string start in cycleNodes.OrderBy(static n => n, StringComparer.Ordinal))
            {
                string? cyclePath = FindCyclePath(start, resolvedDeps, cycleNodes);
                if (cyclePath is not null && reportedCycles.Add(cyclePath))
                {
                    diagnostics.Add(new FormAssuranceDiagnostic(
                        start,
                        ruleType,
                        $"Item '{start}': circular dependency detected: {cyclePath}.",
                        cyclePath));
                }
            }
        }

        return new DependencyGraphValidationResult(order, diagnostics);
    }

    /// <summary>
    /// Validates compatibility between an item's effective answer type (<see cref="ObservationValueKind"/>),
    /// its UCUM unit or terminology binding, and the resolved <see cref="ConceptVersionView"/>
    /// (<c>WORK-FEAT-732</c>).
    /// </summary>
    public static IReadOnlyList<FormAssuranceDiagnostic> ValidateBindingCompatibility(
        string itemId,
        ObservationValueKind? explicitAnswerType,
        string? unit,
        bool hasTerminology,
        ConceptVersionView resolvedConcept)
    {
        ArgumentNullException.ThrowIfNull(resolvedConcept);

        var diagnostics = new List<FormAssuranceDiagnostic>();
        ObservationValueKind? effectiveKind = InferEffectiveKind(explicitAnswerType, unit is not null, hasTerminology);

        if (explicitAnswerType == ObservationValueKind.Quantity && hasTerminology)
        {
            diagnostics.Add(new FormAssuranceDiagnostic(
                itemId,
                TerminologyBindingRuleType,
                $"Item '{itemId}': answer type 'Quantity' is incompatible with a coded terminology binding."));
        }

        if (explicitAnswerType == ObservationValueKind.Coded && unit is not null)
        {
            diagnostics.Add(new FormAssuranceDiagnostic(
                itemId,
                TerminologyBindingRuleType,
                $"Item '{itemId}': answer type 'Coded' is incompatible with a physical UCUM unit ('{unit}')."));
        }

        if (explicitAnswerType is ObservationValueKind.Text or ObservationValueKind.Boolean or ObservationValueKind.DateTime
            && unit is not null)
        {
            diagnostics.Add(new FormAssuranceDiagnostic(
                itemId,
                TerminologyBindingRuleType,
                $"Item '{itemId}': answer type '{explicitAnswerType}' is incompatible with a physical UCUM unit ('{unit}')."));
        }

        if (resolvedConcept.Kind is ConceptKind.Qualifier or ConceptKind.Unit
            && effectiveKind is ObservationValueKind.Quantity or ObservationValueKind.Boolean or ObservationValueKind.DateTime)
        {
            string codeLabel = resolvedConcept.ExternalCode ?? resolvedConcept.PreferredLabel;
            diagnostics.Add(new FormAssuranceDiagnostic(
                itemId,
                TerminologyBindingRuleType,
                $"Item '{itemId}': answer type '{effectiveKind}' is incompatible with resolved concept '{codeLabel}' of kind '{resolvedConcept.Kind}'."));
        }

        if (resolvedConcept.Status == ConceptStatus.Deprecated)
        {
            string codeLabel = resolvedConcept.ExternalCode ?? resolvedConcept.PreferredLabel;
            diagnostics.Add(new FormAssuranceDiagnostic(
                itemId,
                TerminologyBindingRuleType,
                $"Item '{itemId}': resolved concept '{codeLabel}' is deprecated and cannot be certified for new bindings."));
        }

        return diagnostics;
    }

    /// <summary>Infers the effective <see cref="ObservationValueKind"/> from explicit type, unit, and terminology.</summary>
    public static ObservationValueKind? InferEffectiveKind(
        ObservationValueKind? explicitAnswerType,
        bool hasUnit,
        bool hasTerminology)
    {
        if (explicitAnswerType is not null)
        {
            return explicitAnswerType;
        }

        if (hasUnit)
        {
            return ObservationValueKind.Quantity;
        }

        return hasTerminology ? ObservationValueKind.Coded : null;
    }

    private static void ValidateVisibility(
        FormAssuranceItemInput item,
        HashSet<string> declaredIds,
        List<FormAssuranceDiagnostic> diagnostics)
    {
        if (item.VisibilityExpression is null && item.VisibilityControllingItemIds.Count == 0)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(item.VisibilityExpression))
        {
            diagnostics.Add(new FormAssuranceDiagnostic(
                item.ItemId,
                VisibilityRuleType,
                $"Item '{item.ItemId}': 'visibleWhen.expression' must be non-blank text."));
        }

        foreach (string controllingId in item.VisibilityControllingItemIds)
        {
            if (string.IsNullOrWhiteSpace(controllingId))
            {
                diagnostics.Add(new FormAssuranceDiagnostic(
                    item.ItemId,
                    VisibilityRuleType,
                    $"Item '{item.ItemId}': 'visibleWhen' controlling item id must be non-blank."));
            }
            else if (!declaredIds.Contains(controllingId))
            {
                diagnostics.Add(new FormAssuranceDiagnostic(
                    item.ItemId,
                    VisibilityRuleType,
                    $"Item '{item.ItemId}': 'visibleWhen' references unresolved controlling item '{controllingId}'."));
            }
        }
    }

    private static void ValidateNumericBounds(
        FormAssuranceItemInput item,
        List<FormAssuranceDiagnostic> diagnostics)
    {
        if (!item.HasNumericBounds)
        {
            return;
        }

        ObservationValueKind? effectiveKind = InferEffectiveKind(item.AnswerType, item.HasUnit, item.HasTerminology);
        diagnostics.AddRange(ValidateNumericBounds(item.ItemId, item.Min, item.Max, effectiveKind));
    }

    private static string? FindCyclePath(
        string start,
        Dictionary<string, List<string>> resolvedDeps,
        HashSet<string> cycleNodes)
    {
        var path = new List<string> { start };
        var onPath = new HashSet<string>(StringComparer.Ordinal) { start };

        if (DfsFindCycle(start, start, resolvedDeps, cycleNodes, path, onPath))
        {
            return string.Join(" -> ", path);
        }

        return null;
    }

    private static bool DfsFindCycle(
        string current,
        string targetStart,
        Dictionary<string, List<string>> resolvedDeps,
        HashSet<string> cycleNodes,
        List<string> path,
        HashSet<string> onPath)
    {
        if (!resolvedDeps.TryGetValue(current, out List<string>? neighbors))
        {
            return false;
        }

        foreach (string next in neighbors.OrderBy(static n => n, StringComparer.Ordinal))
        {
            if (!cycleNodes.Contains(next))
            {
                continue;
            }

            if (string.Equals(next, targetStart, StringComparison.Ordinal))
            {
                path.Add(next);
                return true;
            }

            if (onPath.Add(next))
            {
                path.Add(next);
                if (DfsFindCycle(next, targetStart, resolvedDeps, cycleNodes, path, onPath))
                {
                    return true;
                }

                path.RemoveAt(path.Count - 1);
                onPath.Remove(next);
            }
        }

        return false;
    }
}
