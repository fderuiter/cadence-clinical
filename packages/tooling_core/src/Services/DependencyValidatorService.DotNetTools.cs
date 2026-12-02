using System;
using System.Collections.Generic;
using System.Text.Json;

namespace Cadence.ToolingCore.Services;

public static partial class DependencyValidatorService
{
    private static int ValidateDotnetToolsManifest(
        RepoSnapshot snapshot,
        Dictionary<string, string>? msBuildProps)
    {
        const string relativePath = ".config/dotnet-tools.json";
        if (!snapshot.TryReadText(relativePath, out string json, out string? readError))
        {
            Console.WriteLine($"[ERROR] Failed to read {relativePath}: {readError}");
            return 1;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                Console.WriteLine($"[ERROR] {relativePath} root element must be a JSON object.");
                return 1;
            }

            if (!root.TryGetProperty("tools", out var toolsObj) || toolsObj.ValueKind != JsonValueKind.Object)
            {
                Console.WriteLine($"[ERROR] {relativePath} must contain a 'tools' JSON object.");
                return 1;
            }

            int errors = 0;
            foreach (var tool in toolsObj.EnumerateObject())
            {
                if (tool.Value.ValueKind != JsonValueKind.Object ||
                    !tool.Value.TryGetProperty("version", out var versionProp) ||
                    versionProp.ValueKind != JsonValueKind.String ||
                    string.IsNullOrWhiteSpace(versionProp.GetString()))
                {
                    Console.WriteLine($"[ERROR] {relativePath} tool '{tool.Name}' must define a non-empty string 'version'.");
                    errors++;
                    continue;
                }

                if (string.Equals(tool.Name, "dotnet-ef", StringComparison.Ordinal))
                {
                    errors += ValidateDotnetEfToolEntry(relativePath, tool.Value, versionProp.GetString()!, msBuildProps);
                }
            }

            return errors;
        }
        catch (JsonException ex)
        {
            Console.WriteLine($"[ERROR] Failed to parse {relativePath}: {ex.Message}");
            return 1;
        }
    }

    private static int ValidateDotnetEfToolEntry(
        string relativePath,
        JsonElement toolObj,
        string version,
        Dictionary<string, string>? msBuildProps)
    {
        int errors = 0;
        if (!toolObj.TryGetProperty("rollForward", out var rollForward) || rollForward.ValueKind != JsonValueKind.False)
        {
            Console.WriteLine($"[DEPENDENCY VIOLATION] {relativePath} tool 'dotnet-ef' must set \"rollForward\": false.");
            errors++;
        }

        if (msBuildProps is not null &&
            msBuildProps.TryGetValue("DotNetServicingVersion", out string? servicingVersion) &&
            !string.IsNullOrWhiteSpace(servicingVersion) &&
            !string.Equals(version, servicingVersion, StringComparison.Ordinal))
        {
            Console.WriteLine(
                $"[DEPENDENCY VIOLATION] {relativePath} tool 'dotnet-ef' version ('{version}') must match $(DotNetServicingVersion) ('{servicingVersion}') in Directory.Build.props.");
            errors++;
        }

        return errors;
    }
}
