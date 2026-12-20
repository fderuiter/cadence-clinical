using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Cadence.Kernel.Evidence;

namespace Cadence.Products.Blueprint.Assurance;

/// <summary>
/// Pure parsing, XPath compilation, and line-location helpers shared by <see cref="BlueprintAssuranceService"/>.
/// </summary>
internal static class BlueprintAssuranceHelpers
{
    internal static (string? Expression, IReadOnlyList<string> ControllingIds) ExtractVisibility(JsonElement item)
    {
        if (!item.TryGetProperty("visibleWhen", out JsonElement vis))
        {
            return (null, []);
        }

        if (vis.ValueKind == JsonValueKind.String)
        {
            return (vis.GetString(), []);
        }

        if (vis.ValueKind != JsonValueKind.Object)
        {
            return (string.Empty, []);
        }

        string? expr = vis.TryGetProperty("expression", out JsonElement e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;
        var ids = new List<string>();
        if (vis.TryGetProperty("controllingItemIds", out JsonElement arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement el in arr.EnumerateArray())
            {
                if (el.ValueKind == JsonValueKind.String)
                {
                    ids.Add(el.GetString() ?? string.Empty);
                }
            }
        }

        return (expr, ids);
    }

    internal static (bool HasBounds, double? Min, double? Max) ExtractNumericBounds(JsonElement item)
    {
        if (!item.TryGetProperty("numericBounds", out JsonElement bounds) || bounds.ValueKind != JsonValueKind.Object)
        {
            return (false, null, null);
        }

        double? min = bounds.TryGetProperty("min", out JsonElement minEl) && minEl.ValueKind == JsonValueKind.Number && minEl.TryGetDouble(out double lo) ? lo : null;
        double? max = bounds.TryGetProperty("max", out JsonElement maxEl) && maxEl.ValueKind == JsonValueKind.Number && maxEl.TryGetDouble(out double hi) ? hi : null;
        return (true, min, max);
    }

    internal static (string? Expression, IReadOnlyList<string> Dependencies) ExtractCalculation(JsonElement item)
    {
        if (!item.TryGetProperty("calculatedAnswer", out JsonElement calc) || calc.ValueKind != JsonValueKind.Object)
        {
            return (null, []);
        }

        string? expr = calc.TryGetProperty("expression", out JsonElement e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;
        var deps = new List<string>();
        if (calc.TryGetProperty("dependencies", out JsonElement arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement el in arr.EnumerateArray())
            {
                if (el.ValueKind == JsonValueKind.String)
                {
                    deps.Add(el.GetString() ?? string.Empty);
                }
            }
        }

        return (expr, deps);
    }

    internal static ObservationValueKind? ParseAnswerType(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        return Enum.TryParse<ObservationValueKind>(raw.Trim(), ignoreCase: true, out ObservationValueKind kind)
            && kind != ObservationValueKind.Missing
            ? kind
            : null;
    }

    internal static List<string> ExtractFieldReferences(JsonElement? node)
    {
        var refs = new List<string>();
        if (node is null || node.Value.ValueKind != JsonValueKind.Object)
        {
            return refs;
        }

        CollectFieldReferences(node.Value, refs);
        return refs;
    }

    internal static string CompileConditionToXpath(JsonElement? node)
    {
        if (node is null || node.Value.ValueKind != JsonValueKind.Object)
        {
            return string.Empty;
        }

        JsonElement el = node.Value;
        string type = el.TryGetProperty("type", out JsonElement t) && t.ValueKind == JsonValueKind.String ? t.GetString() ?? string.Empty : string.Empty;
        if (string.Equals(type, "constant", StringComparison.OrdinalIgnoreCase))
        {
            if (!el.TryGetProperty("value", out JsonElement val))
            {
                return string.Empty;
            }

            return val.ValueKind == JsonValueKind.String ? $"'{val.GetString()}'" : val.GetRawText();
        }

        if (string.Equals(type, "field_ref", StringComparison.OrdinalIgnoreCase)
            && el.TryGetProperty("field_ref", out JsonElement fr) && fr.ValueKind == JsonValueKind.Object)
        {
            string? formId = fr.TryGetProperty("form_id", out JsonElement fm) && fm.ValueKind == JsonValueKind.String ? fm.GetString() : null;
            string fieldId = fr.TryGetProperty("field_id", out JsonElement fi) && fi.ValueKind == JsonValueKind.String ? fi.GetString() ?? string.Empty : string.Empty;
            return string.IsNullOrWhiteSpace(formId) ? $"/clinical_data/{fieldId}" : $"/clinical_data/{formId}/{fieldId}";
        }

        string op = el.TryGetProperty("operator", out JsonElement opEl) && opEl.ValueKind == JsonValueKind.String ? opEl.GetString() ?? string.Empty : string.Empty;
        if (el.TryGetProperty("operands", out JsonElement ops) && ops.ValueKind == JsonValueKind.Array)
        {
            List<string> compiled = [.. ops.EnumerateArray().Select(c => CompileConditionToXpath(c))];
            if (string.Equals(type, "function", StringComparison.OrdinalIgnoreCase) && compiled.Count > 0)
            {
                return string.Equals(op, "is_empty", StringComparison.OrdinalIgnoreCase)
                    ? $"empty({compiled[0]})"
                    : $"not(empty({compiled[0]}))";
            }

            if (string.Equals(type, "comparison", StringComparison.OrdinalIgnoreCase) && compiled.Count >= 2)
            {
                string xpathOp = string.Equals(op, "==", StringComparison.Ordinal) ? "=" : op;
                return $"({compiled[0]} {xpathOp} {compiled[1]})";
            }

            if (string.Equals(type, "logical", StringComparison.OrdinalIgnoreCase) && compiled.Count > 0)
            {
                return $"({string.Join($" {op.ToUpper(CultureInfo.InvariantCulture)} ", compiled)})";
            }
        }

        return string.Empty;
    }

    internal static int? FindLineNumber(string rawJson, string token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        string quoted = $"\"{token}\"";
        int index = rawJson.IndexOf(quoted, StringComparison.Ordinal);
        if (index < 0)
        {
            return null;
        }

        int line = 1;
        for (int i = 0; i < index; i++)
        {
            if (rawJson[i] == '\n')
            {
                line++;
            }
        }

        return line;
    }

    internal static string ComputeSha256Hex(string input)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexStringLower(hash);
    }

    private static void CollectFieldReferences(JsonElement node, List<string> refs)
    {
        if (node.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        string type = string.Empty;
        if (node.TryGetProperty("type", out JsonElement t) && t.ValueKind == JsonValueKind.String)
        {
            type = t.GetString() ?? string.Empty;
        }
        else if (node.TryGetProperty("node_type", out JsonElement nt) && nt.ValueKind == JsonValueKind.String)
        {
            type = nt.GetString() ?? string.Empty;
        }

        if (string.Equals(type, "field_ref", StringComparison.OrdinalIgnoreCase)
            || string.Equals(type, "XPATH", StringComparison.OrdinalIgnoreCase))
        {
            string? fieldId = null;
            if (node.TryGetProperty("field_ref", out JsonElement fr) && fr.ValueKind == JsonValueKind.Object
                && fr.TryGetProperty("field_id", out JsonElement fid) && fid.ValueKind == JsonValueKind.String)
            {
                fieldId = fid.GetString();
            }
            else if (node.TryGetProperty("value", out JsonElement val) && val.ValueKind == JsonValueKind.String)
            {
                fieldId = val.GetString()?.Split('/').LastOrDefault();
            }

            if (!string.IsNullOrWhiteSpace(fieldId) && !refs.Contains(fieldId, StringComparer.Ordinal))
            {
                refs.Add(fieldId);
            }
        }

        foreach (string childProp in new[] { "operands", "children", "args" })
        {
            if (node.TryGetProperty(childProp, out JsonElement arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement child in arr.EnumerateArray())
                {
                    CollectFieldReferences(child, refs);
                }
            }
        }
    }
}
