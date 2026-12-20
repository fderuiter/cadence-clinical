using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

using Cadence.Kernel.Evidence;
using Cadence.Kernel.Standards;

namespace Cadence.Standards.Blocks;

/// <summary>
/// Companion parser and cross-item validator for <see cref="CollectionSpecificationJson"/> covering
/// <c>visibleWhen</c> (<c>WORK-FEAT-726</c>), <c>numericBounds</c> (<c>WORK-FEAT-728</c>),
/// <c>calculatedAnswer</c> (<c>WORK-FEAT-729</c>), and <c>answerType</c> (<c>WORK-FEAT-732</c>).
/// </summary>
public static partial class CollectionSpecificationJson
{
    private static readonly string[] VisibilityProperties = ["expression", "controllingItemIds", "description"];
    private static readonly string[] NumericBoundsProperties = ["min", "max", "unit", "precision"];
    private static readonly string[] CalculatedAnswerProperties = ["expression", "dependencies", "description"];

    private static VisibilityCondition? ReadVisibility(JsonElement visibility, string where, List<string> problems)
    {
        if (visibility.ValueKind == JsonValueKind.String)
        {
            string? expr = visibility.GetString();
            if (string.IsNullOrWhiteSpace(expr) || expr.Trim().Length != expr.Length)
            {
                problems.Add($"{where}: 'visibleWhen' must be non-blank text with no surrounding spaces.");
                return null;
            }

            return new VisibilityCondition(expr, []);
        }

        if (visibility.ValueKind != JsonValueKind.Object)
        {
            problems.Add($"{where}: 'visibleWhen' must be a non-blank expression string or an object with 'expression'.");
            return null;
        }

        string context = $"{where} visibleWhen";
        CheckProperties(visibility, VisibilityProperties, context, problems);
        string? expression = Text(visibility, "expression", context, required: true, problems);
        string? description = Text(visibility, "description", context, required: false, problems);
        IReadOnlyList<string> controllingIds = ReadStringArray(visibility, "controllingItemIds", context, required: false, problems);

        return expression is null ? null : new VisibilityCondition(expression, controllingIds, description);
    }

    private static NumericAnswerBounds? ReadNumericBounds(JsonElement bounds, string where, List<string> problems)
    {
        if (bounds.ValueKind != JsonValueKind.Object)
        {
            problems.Add($"{where}: 'numericBounds' must be an object with 'min' and/or 'max'.");
            return null;
        }

        string context = $"{where} numericBounds";
        CheckProperties(bounds, NumericBoundsProperties, context, problems);

        double? min = ReadFiniteDouble(bounds, "min", context, problems);
        double? max = ReadFiniteDouble(bounds, "max", context, problems);
        string? unit = Text(bounds, "unit", context, required: false, problems);

        int? precision = null;
        if (bounds.TryGetProperty("precision", out JsonElement precElem))
        {
            if (precElem.ValueKind == JsonValueKind.Number && precElem.TryGetInt32(out int p) && p >= 0)
            {
                precision = p;
            }
            else
            {
                problems.Add($"{context}: 'precision' must be a non-negative integer.");
            }
        }

        if (min is null && max is null)
        {
            problems.Add($"{context}: at least one of 'min' or 'max' must be specified.");
            return null;
        }

        return new NumericAnswerBounds(min, max, unit, precision);
    }

    private static CalculatedAnswerDefinition? ReadCalculatedAnswer(JsonElement calc, string where, List<string> problems)
    {
        if (calc.ValueKind != JsonValueKind.Object)
        {
            problems.Add($"{where}: 'calculatedAnswer' must be an object with 'expression' and 'dependencies'.");
            return null;
        }

        string context = $"{where} calculatedAnswer";
        CheckProperties(calc, CalculatedAnswerProperties, context, problems);
        string? expression = Text(calc, "expression", context, required: true, problems);
        string? description = Text(calc, "description", context, required: false, problems);
        IReadOnlyList<string> dependencies = ReadStringArray(calc, "dependencies", context, required: true, problems);

        return expression is null ? null : new CalculatedAnswerDefinition(expression, dependencies, description);
    }

    private static ObservationValueKind? ReadAnswerType(JsonElement value, string where, List<string> problems)
    {
        if (value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(value.GetString()))
        {
            problems.Add($"{where}: 'answerType' must be a valid ObservationValueKind name (Quantity, Coded, Text, Boolean, DateTime).");
            return null;
        }

        string raw = value.GetString()!;
        if (!Enum.TryParse<ObservationValueKind>(raw, ignoreCase: true, out ObservationValueKind parsed)
            || parsed == ObservationValueKind.Missing)
        {
            problems.Add($"{where}: 'answerType' value '{raw}' is not a supported answer type.");
            return null;
        }

        return parsed;
    }

    private static void ValidateAssuranceRules(IReadOnlyList<CollectionItemDefinition> items, List<string> problems)
    {
        var inputs = items.Select(static item => new FormAssuranceItemInput(
            ItemId: item.Id,
            AnswerType: item.AnswerType,
            HasUnit: item.Unit is not null,
            HasTerminology: item.Terminology is not null,
            VisibilityExpression: item.VisibleWhen?.Expression,
            VisibilityControllingItemIds: item.VisibleWhen?.ControllingItemIds ?? [],
            Min: item.NumericBounds?.Min,
            Max: item.NumericBounds?.Max,
            HasNumericBounds: item.NumericBounds is not null,
            CalculationExpression: item.CalculatedAnswer?.Expression,
            CalculationDependencies: item.CalculatedAnswer?.Dependencies ?? [])).ToList();

        foreach (FormAssuranceDiagnostic diagnostic in FormAssuranceValidator.ValidateItems(inputs))
        {
            problems.Add(diagnostic.Message);
        }
    }

    private static IReadOnlyList<string> ReadStringArray(
        JsonElement element,
        string property,
        string where,
        bool required,
        List<string> problems)
    {
        if (!element.TryGetProperty(property, out JsonElement array))
        {
            if (required)
            {
                problems.Add($"{where}: '{property}' is required.");
            }

            return [];
        }

        if (array.ValueKind != JsonValueKind.Array)
        {
            problems.Add($"{where}: '{property}' must be an array of item ids.");
            return [];
        }

        var result = new List<string>();
        foreach (JsonElement entry in array.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(entry.GetString()))
            {
                problems.Add($"{where}: each entry in '{property}' must be a non-blank item id.");
                continue;
            }

            string text = entry.GetString()!;
            if (text.Trim().Length != text.Length)
            {
                problems.Add($"{where}: entry '{text}' in '{property}' has leading or trailing spaces.");
                continue;
            }

            result.Add(text);
        }

        if (required && result.Count == 0)
        {
            problems.Add($"{where}: '{property}' must contain at least one item id.");
        }

        return result;
    }

    private static double? ReadFiniteDouble(JsonElement element, string property, string where, List<string> problems)
    {
        if (!element.TryGetProperty(property, out JsonElement value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.Number || !value.TryGetDouble(out double number) || !double.IsFinite(number))
        {
            problems.Add($"{where}: '{property}' must be a finite number.");
            return null;
        }

        return number;
    }
}
