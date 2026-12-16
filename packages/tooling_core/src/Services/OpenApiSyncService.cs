using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;

using Cadence.ToolingCore.Primitives;

namespace Cadence.ToolingCore.Services;

/// <summary>
/// Keeps <c>docs/openapi/*.json</c> equal to the OpenAPI documents the .NET services actually serve.
/// The specs are produced by <c>Cadence.OpenApiExporter</c>, which boots each service in memory.
/// </summary>
public static class OpenApiSyncService
{
    public const int DefaultMaxParallelism = 4;

    private const string ExporterProject = "packages/tooling_core/src/Cadence.OpenApiExporter/Cadence.OpenApiExporter.csproj";

    public static int SyncOpenApiSpec(
        bool validate = false,
        string? repoRoot = null,
        IEnumerable<string>? targetServices = null,
        string? emitUnifiedPath = null)
    {
        repoRoot ??= WorkspacePrimitives.FindRepoRoot();
        string specDir = Path.Combine(repoRoot, "docs", "openapi");
        string exportDir = Path.Combine(Path.GetTempPath(), "cadence-openapi-" + Guid.NewGuid().ToString("N"));

        var serviceList = targetServices?.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        bool isTargeted = serviceList != null && serviceList.Count > 0;

        Console.WriteLine("Exporting OpenAPI specifications from the .NET services...");
        try
        {
            if (!RunExporter(repoRoot, exportDir, serviceList, emitUnifiedPath))
            {
                return 1;
            }

            var drift = FindDrift(exportDir, specDir, isTargeted);
            if (drift.Count == 0)
            {
                Console.WriteLine("✔ docs/openapi matches the specifications the services serve.");
                return 0;
            }

            if (validate)
            {
                Console.WriteLine("[ERROR] docs/openapi differs from the specifications the services serve:");
                foreach (string line in drift)
                {
                    Console.WriteLine($"  - {line}");
                }
                Console.WriteLine("Run 'pnpm cadence sync-openapi-spec' to update docs/openapi, then 'pnpm --filter web generate:api' to update web API types.");
                return 1;
            }

            Directory.CreateDirectory(specDir);
            foreach (string file in Directory.GetFiles(exportDir, "*.json"))
            {
                File.Copy(file, Path.Combine(specDir, Path.GetFileName(file)), overwrite: true);
            }
            if (!isTargeted)
            {
                foreach (string stale in StaleSpecs(exportDir, specDir))
                {
                    File.Delete(Path.Combine(specDir, stale));
                }
            }
            foreach (string line in drift)
            {
                Console.WriteLine($"  updated {line}");
            }
            Console.WriteLine("✔ docs/openapi synchronized. Run 'pnpm cadence generate-api-docs' to refresh docs/api and 'pnpm --filter web generate:api' to refresh the web client types.");
            return 0;
        }
        finally
        {
            if (Directory.Exists(exportDir))
            {
                Directory.Delete(exportDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// Compares freshly exported specs with the committed ones. JSON is compared structurally, not textually.
    /// </summary>
    public static IReadOnlyList<string> FindDrift(string exportedDir, string committedDir, bool isTargetedExport = false)
    {
        var drift = new List<string>();
        foreach (string exported in Directory.GetFiles(exportedDir, "*.json").OrderBy(f => f, StringComparer.Ordinal))
        {
            string name = Path.GetFileName(exported);
            string committed = Path.Combine(committedDir, name);
            if (!File.Exists(committed))
            {
                drift.Add($"{name} (missing)");
            }
            else if (!JsonNode.DeepEquals(ParseOrNull(File.ReadAllText(exported)), ParseOrNull(File.ReadAllText(committed))))
            {
                drift.Add($"{name} (out of date)");
            }
        }

        if (!isTargetedExport)
        {
            drift.AddRange(StaleSpecs(exportedDir, committedDir).Select(name => $"{name} (no service serves it)"));
        }
        return drift;
    }

    public static bool TryParseMaxParallelism(string[] args, out int maxParallelism, out string? error)
    {
        ArgumentNullException.ThrowIfNull(args);

        maxParallelism = DefaultMaxParallelism;
        error = null;

        bool expectValueNext = false;
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            string? rawValue;
            if (expectValueNext)
            {
                rawValue = arg;
                expectValueNext = false;
            }
            else if (string.Equals(arg, "--max-parallelism", StringComparison.OrdinalIgnoreCase))
            {
                if (i + 1 >= args.Length)
                {
                    error = "Option '--max-parallelism' requires a positive integer value.";
                    return false;
                }

                expectValueNext = true;
                continue;
            }
            else if (arg.StartsWith("--max-parallelism=", StringComparison.OrdinalIgnoreCase))
            {
                rawValue = arg["--max-parallelism=".Length..];
            }
            else
            {
                continue;
            }

            if (!int.TryParse(rawValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) || parsed < 1)
            {
                error = $"Invalid '--max-parallelism' value '{rawValue}'. Expected an integer >= 1.";
                return false;
            }

            maxParallelism = parsed;
        }

        return true;
    }

    public static bool TryParseEmitUnified(string[] args, out string? emitUnifiedPath, out string? error)
    {
        ArgumentNullException.ThrowIfNull(args);

        emitUnifiedPath = null;
        error = null;

        bool expectValueNext = false;
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            if (expectValueNext)
            {
                if (string.IsNullOrWhiteSpace(arg) || arg.StartsWith('-'))
                {
                    error = "Option '--emit-unified' requires an output file path.";
                    return false;
                }

                emitUnifiedPath = arg.Trim();
                expectValueNext = false;
            }
            else if (string.Equals(arg, "--emit-unified", StringComparison.OrdinalIgnoreCase))
            {
                if (i + 1 >= args.Length)
                {
                    error = "Option '--emit-unified' requires an output file path.";
                    return false;
                }

                expectValueNext = true;
            }
            else if (arg.StartsWith("--emit-unified=", StringComparison.OrdinalIgnoreCase))
            {
                string rawValue = arg["--emit-unified=".Length..].Trim();
                if (string.IsNullOrWhiteSpace(rawValue))
                {
                    error = "Option '--emit-unified' requires a non-empty output file path.";
                    return false;
                }

                emitUnifiedPath = rawValue;
            }
        }

        return true;
    }

    public static JsonObject AggregateOpenApiSpecs(
        string outputDir,
        string repoRoot,
        IReadOnlyDictionary<string, JsonObject> newlyExported)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputDir);
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        ArgumentNullException.ThrowIfNull(newlyExported);

        var aggregatedPaths = new JsonObject();
        var aggregatedSchemas = new JsonObject();

        string fallbackDir = Path.Combine(repoRoot, "docs", "openapi");

        var specFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (Directory.Exists(outputDir))
        {
            foreach (string f in Directory.GetFiles(outputDir, "*_openapi.json"))
            {
                specFiles.Add(Path.GetFileName(f));
            }
        }

        if (Directory.Exists(fallbackDir))
        {
            foreach (string f in Directory.GetFiles(fallbackDir, "*_openapi.json"))
            {
                specFiles.Add(Path.GetFileName(f));
            }
        }

        foreach (string serviceName in newlyExported.Keys)
        {
            specFiles.Add($"{serviceName}_openapi.json");
        }

        var orderedFiles = specFiles
            .Where(f => !f.Equals("cadence_openapi.json", StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f, StringComparer.Ordinal)
            .ToList();

        foreach (string fileName in orderedFiles)
        {
            string serviceName = fileName.Replace("_openapi.json", "", StringComparison.OrdinalIgnoreCase);
            JsonObject? doc = null;

            if (newlyExported.TryGetValue(serviceName, out JsonObject? exportedDoc))
            {
                doc = exportedDoc;
            }
            else
            {
                string outputFilePath = Path.Combine(outputDir, fileName);
                string fallbackFilePath = Path.Combine(fallbackDir, fileName);
                string? targetReadPath = null;
                if (File.Exists(outputFilePath))
                {
                    targetReadPath = outputFilePath;
                }
                else if (File.Exists(fallbackFilePath))
                {
                    targetReadPath = fallbackFilePath;
                }

                if (targetReadPath != null)
                {
                    doc = ParseOrNull(File.ReadAllText(targetReadPath)) as JsonObject;
                }
            }

            if (doc == null)
            {
                continue;
            }

            if (doc["paths"] is JsonObject paths)
            {
                foreach (var pathKv in paths)
                {
                    if (!aggregatedPaths.ContainsKey(pathKv.Key))
                    {
                        aggregatedPaths[pathKv.Key] = pathKv.Value?.DeepClone();
                    }
                }
            }

            if (doc["components"] is JsonObject components && components["schemas"] is JsonObject schemas)
            {
                foreach (var schemaKv in schemas)
                {
                    if (!aggregatedSchemas.ContainsKey(schemaKv.Key))
                    {
                        aggregatedSchemas[schemaKv.Key] = schemaKv.Value?.DeepClone();
                    }
                }
            }
        }

        return new JsonObject
        {
            ["openapi"] = "3.1.0",
            ["info"] = new JsonObject
            {
                ["title"] = "Cadence Clinical Unified Gateway API",
                ["description"] = "Unified microservices API contract for Cadence Clinical Platform.\nEnforces OIDC/Keycloak authentication, RFC 7807 problem details, and ISO 14155:2020 regulatory compliance.",
                ["version"] = "1.0.0-PROD"
            },
            ["servers"] = BuildAggregatedServers(),
            ["paths"] = aggregatedPaths,
            ["components"] = new JsonObject
            {
                ["schemas"] = aggregatedSchemas
            }
        };
    }

    private static JsonArray BuildAggregatedServers()
    {
        string? configuredOrigin = Environment.GetEnvironmentVariable("CADENCE_OPENAPI_PUBLIC_ORIGIN");
        if (!string.IsNullOrWhiteSpace(configuredOrigin) && configuredOrigin.Trim() != "/")
        {
            return
            [
                new JsonObject
                {
                    ["url"] = configuredOrigin.Trim().TrimEnd('/'),
                    ["description"] = "Configured Public API Gateway"
                }
            ];
        }

        return
        [
            new JsonObject
            {
                ["url"] = "https://api.ccrsoft.com",
                ["description"] = "Production API Gateway"
            },
            new JsonObject
            {
                ["url"] = "http://localhost:8000",
                ["description"] = "Local Dev Gateway Proxy"
            }
        ];
    }

    /// <summary>
    /// Rewrites every CRLF or lone CR inside the document's string values as LF, in place. XML doc comments carry the
    /// checkout's line endings into descriptions, so without this a Windows <c>core.autocrlf</c> checkout exports a
    /// spec that differs from the one Linux CI exports.
    /// </summary>
    public static void NormalizeLineEndings(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (string key in obj.Select(p => p.Key).ToList())
                {
                    if (TryNormalizeString(obj[key], out JsonValue? normalized))
                    {
                        obj[key] = normalized;
                    }
                    else
                    {
                        NormalizeLineEndings(obj[key]);
                    }
                }
                break;
            case JsonArray array:
                for (int i = 0; i < array.Count; i++)
                {
                    if (TryNormalizeString(array[i], out JsonValue? normalized))
                    {
                        array[i] = normalized;
                    }
                    else
                    {
                        NormalizeLineEndings(array[i]);
                    }
                }
                break;
        }
    }

    private static bool TryNormalizeString(JsonNode? node, out JsonValue? normalized)
    {
        normalized = null;
        if (node is not JsonValue value || !value.TryGetValue(out string? text) || !text.Contains('\r', StringComparison.Ordinal))
        {
            return false;
        }

        normalized = JsonValue.Create(text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n'));
        return true;
    }

    private static IEnumerable<string> StaleSpecs(string exportedDir, string committedDir)
    {
        if (!Directory.Exists(committedDir))
        {
            return [];
        }

        var exported = Directory.GetFiles(exportedDir, "*.json").Select(Path.GetFileName).ToHashSet(StringComparer.Ordinal);
        return Directory.GetFiles(committedDir, "*.json")
            .Select(f => Path.GetFileName(f))
            .Where(name => !exported.Contains(name))
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();
    }

    private static JsonNode? ParseOrNull(string json)
    {
        try
        {
            return JsonNode.Parse(json);
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    private static bool RunExporter(
        string repoRoot,
        string exportDir,
        IReadOnlyList<string>? targetServices = null,
        string? emitUnifiedPath = null)
    {
        var exporterArgs = new List<string> { "--output-dir", exportDir };
        if (targetServices != null && targetServices.Count > 0)
        {
            exporterArgs.Add("--services");
            exporterArgs.Add(string.Join(",", targetServices));
        }

        if (!string.IsNullOrWhiteSpace(emitUnifiedPath))
        {
            exporterArgs.Add("--emit-unified");
            exporterArgs.Add(emitUnifiedPath);
        }

        return ExporterBinaryResolver.RunExporter(repoRoot, ExporterProject, exporterArgs, "OpenAPI exporter");
    }
}
