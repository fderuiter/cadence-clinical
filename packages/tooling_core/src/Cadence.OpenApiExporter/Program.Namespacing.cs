using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

using Cadence.ToolingCore.Services;

namespace Cadence.OpenApiExporter;

public static partial class Program
{
    public static string ToSchemaPrefix(string contractName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contractName);
        var sb = new StringBuilder(contractName.Length + 1);
        foreach (string segment in contractName.Split('_', StringSplitOptions.RemoveEmptyEntries))
        {
            sb.Append(char.ToUpperInvariant(segment[0]));
            if (segment.Length > 1)
            {
                sb.Append(segment.AsSpan(1));
            }
        }

        sb.Append('_');
        return sb.ToString();
    }

    public static void ApplyNamespacing(JsonObject docObj, string prefix)
    {
        if (string.IsNullOrEmpty(prefix)) return;

        // 1. Rename all schema definitions in components.schemas
        if (docObj["components"] is JsonObject components &&
            components["schemas"] is JsonObject schemas)
        {
            var schemaKeys = schemas.Select(kv => kv.Key).ToList();
            var renamedMap = new Dictionary<string, (string NewKey, JsonNode? Node)>();

            foreach (var key in schemaKeys)
            {
                string newKey = key.StartsWith(prefix, StringComparison.Ordinal) ? key : $"{prefix}{key}";
                var val = schemas[key];
                renamedMap[key] = (newKey, val?.DeepClone());
            }

            schemas.Clear();
            foreach (var item in renamedMap.Values)
            {
                schemas[item.NewKey] = item.Node;
            }
        }

        // 2. Recursively update all $ref strings pointing to #/components/schemas/
        RewriteRefPointers(docObj, prefix);
    }

    private static void RewriteRefPointers(JsonNode? node, string prefix)
    {
        if (node is JsonObject obj)
        {
            if (obj.ContainsKey("$ref") && obj["$ref"]?.GetValue<string>() is string refVal)
            {
                obj["$ref"] = PrefixedRef(refVal, prefix);
            }

            // A polymorphic schema's discriminator maps each type value to a schema by reference too.
            if (obj["discriminator"] is JsonObject { } discriminator && discriminator["mapping"] is JsonObject mapping)
            {
                foreach (var (key, value) in mapping.ToList())
                {
                    if (value?.GetValue<string>() is string mapped)
                    {
                        mapping[key] = PrefixedRef(mapped, prefix);
                    }
                }
            }

            foreach (var kv in obj.ToList())
            {
                RewriteRefPointers(kv.Value, prefix);
            }
        }
        else if (node is JsonArray arr)
        {
            foreach (var item in arr)
            {
                RewriteRefPointers(item, prefix);
            }
        }
    }

    private static string PrefixedRef(string refVal, string prefix)
    {
        const string targetPrefix = "#/components/schemas/";
        if (!refVal.StartsWith(targetPrefix, StringComparison.Ordinal))
        {
            return refVal;
        }

        string schemaName = refVal.Substring(targetPrefix.Length);
        return schemaName.StartsWith(prefix, StringComparison.Ordinal) ? refVal : $"{targetPrefix}{prefix}{schemaName}";
    }

    public static JsonObject AggregateOpenApiSpecs(
        string outputDir,
        string repoRoot,
        IReadOnlyDictionary<string, JsonObject> newlyExported) =>
        OpenApiSyncService.AggregateOpenApiSpecs(outputDir, repoRoot, newlyExported);

    private static async Task WriteJsonToFileAsync(JsonObject obj, string filePath)
    {
        var options = new JsonSerializerOptions
        {
            WriteIndented = true
        };
        OpenApiSyncService.NormalizeLineEndings(obj);
        string json = obj.ToJsonString(options) + "\n";
        await File.WriteAllTextAsync(filePath, json);
    }
}
