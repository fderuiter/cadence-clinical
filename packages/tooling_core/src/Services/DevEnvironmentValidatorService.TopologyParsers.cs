using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace Cadence.ToolingCore.Services;

public static partial class DevEnvironmentValidatorService
{
    [GeneratedRegex(@"GetServiceUrl\s*\(\s*""([^""]+)""\s*,\s*(\d+)\s*\)")]
    private static partial Regex GatewayServiceUrlRegex();

    [GeneratedRegex(@"public\s+const\s+int\s+GatewayPort\s*=\s*(\d+)\s*;")]
    private static partial Regex TopologyGatewayPortRegex();

    [GeneratedRegex(@"new\s*\(\s*""([^""]+)""\s*,\s*""[^""]+""\s*,\s*(\d+)\s*,")]
    private static partial Regex TopologyServicePortRegex();

    [GeneratedRegex(@"public\s+const\s+int\s+(KeycloakPort|WebPort|SubjectPortalPort)\s*=\s*(\d+)\s*;")]
    private static partial Regex DevStackPortConstRegex();

    [GeneratedRegex(@"Name:\s*""([^""]+)""[\s\S]{0,160}?Port:\s*(\d+)")]
    private static partial Regex DevStackProjectLiteralPortRegex();

    [GeneratedRegex(@"\bDEV_PORT\s*=\s*(\d+)")]
    private static partial Regex ViteDevPortConstRegex();

    [GeneratedRegex(@"\bport\s*:\s*(\d+)")]
    private static partial Regex ViteServerPortLiteralRegex();

    private static readonly (string RawServiceName, string RelativeConfigPath)[] ViteApps =
    [
        ("web", Path.Combine("apps", "web", "vite.config.js")),
        ("subject-portal", Path.Combine("apps", "subject-portal", "vite.config.js")),
    ];

    private static Dictionary<string, ServicePortMapping> ParseDocMappings(string filePath, string repoRoot)
    {
        var result = new Dictionary<string, ServicePortMapping>(StringComparer.OrdinalIgnoreCase);
        string relativePath = Path.GetRelativePath(repoRoot, filePath);
        string[] lines = File.ReadAllLines(filePath);

        for (int i = 0; i < lines.Length; i++)
        {
            int lineNumber = i + 1;
            string line = lines[i].Trim();
            if (!line.StartsWith('|') || !line.EndsWith('|')) continue;

            if (line.Contains("---", StringComparison.Ordinal) ||
                (line.Contains("service", StringComparison.OrdinalIgnoreCase) && line.Contains("host port", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            string[] parts = line.Split('|', StringSplitOptions.None);
            ExtractAndAddDocPair(parts, 1, 2, 3, relativePath, lineNumber, result);
            ExtractAndAddDocPair(parts, 4, 5, 6, relativePath, lineNumber, result);
        }

        return result;
    }

    private static void ExtractAndAddDocPair(
        string[] parts,
        int nameIdx,
        int portIdx,
        int schemaIdx,
        string relativePath,
        int lineNumber,
        Dictionary<string, ServicePortMapping> result)
    {
        if (nameIdx >= parts.Length || portIdx >= parts.Length) return;

        string nameCell = parts[nameIdx].Trim();
        string portCell = parts[portIdx].Trim().Trim('`');
        string schemaCell = schemaIdx < parts.Length ? parts[schemaIdx].Trim() : "";

        if (string.IsNullOrWhiteSpace(nameCell) || string.IsNullOrWhiteSpace(portCell)) return;

        if (portCell.Contains('/', StringComparison.Ordinal) && nameCell.Contains('/', StringComparison.Ordinal))
        {
            string[] nameParts = nameCell.Split('/', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            string[] portParts = portCell.Split('/', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (nameParts.Length == portParts.Length)
            {
                for (int i = 0; i < nameParts.Length; i++)
                {
                    if (int.TryParse(portParts[i].Trim('`'), out int splitPort))
                    {
                        string canonical = NormalizeServiceName(nameParts[i]);
                        if (!string.IsNullOrEmpty(canonical) && !result.ContainsKey(canonical))
                        {
                            result[canonical] = new ServicePortMapping(nameParts[i], canonical, splitPort, relativePath, lineNumber, schemaCell);
                        }
                    }
                }
                return;
            }
        }

        if (int.TryParse(portCell, out int port))
        {
            string canonical = NormalizeServiceName(nameCell);
            if (!string.IsNullOrEmpty(canonical) && !result.ContainsKey(canonical))
            {
                result[canonical] = new ServicePortMapping(nameCell, canonical, port, relativePath, lineNumber, schemaCell);
            }
        }
    }

    private static Dictionary<string, ServicePortMapping> ParseGatewayMappings(string filePath, string repoRoot)
    {
        var result = new Dictionary<string, ServicePortMapping>(StringComparer.OrdinalIgnoreCase);
        string relativePath = Path.GetRelativePath(repoRoot, filePath);
        string[] lines = File.ReadAllLines(filePath);

        for (int i = 0; i < lines.Length; i++)
        {
            int lineNumber = i + 1;
            string line = lines[i];

            var match = GatewayServiceUrlRegex().Match(line);
            if (match.Success)
            {
                string rawName = match.Groups[1].Value;
                if (int.TryParse(match.Groups[2].Value, out int port))
                {
                    string canonical = NormalizeServiceName(rawName);
                    if (!string.IsNullOrEmpty(canonical) && !result.ContainsKey(canonical))
                    {
                        result[canonical] = new ServicePortMapping(rawName, canonical, port, relativePath, lineNumber);
                    }
                }
            }
        }

        return result;
    }

    private static Dictionary<string, ServicePortMapping> ParseOrchestratorMappings(string devStackPlanPath, string repoRoot)
    {
        var result = new Dictionary<string, ServicePortMapping>(StringComparer.OrdinalIgnoreCase);

        string topologyPath = Path.Combine(repoRoot, "packages", "topology", "src", "ServiceTopology.cs");
        if (File.Exists(topologyPath))
        {
            string topologyRelPath = Path.GetRelativePath(repoRoot, topologyPath);
            string[] topologyLines = File.ReadAllLines(topologyPath);
            for (int i = 0; i < topologyLines.Length; i++)
            {
                int lineNumber = i + 1;
                string line = topologyLines[i];

                var gwMatch = TopologyGatewayPortRegex().Match(line);
                if (gwMatch.Success && int.TryParse(gwMatch.Groups[1].Value, out int gwPort) && !result.ContainsKey("gateway"))
                {
                    result["gateway"] = new ServicePortMapping("gateway", "gateway", gwPort, topologyRelPath, lineNumber);
                }

                var svcMatch = TopologyServicePortRegex().Match(line);
                if (svcMatch.Success && int.TryParse(svcMatch.Groups[2].Value, out int svcPort))
                {
                    string rawName = svcMatch.Groups[1].Value;
                    string canonical = NormalizeServiceName(rawName);
                    if (!string.IsNullOrEmpty(canonical) && !result.ContainsKey(canonical))
                    {
                        result[canonical] = new ServicePortMapping(rawName, canonical, svcPort, topologyRelPath, lineNumber);
                    }
                }
            }
        }

        string relativePath = Path.GetRelativePath(repoRoot, devStackPlanPath);
        string content = File.ReadAllText(devStackPlanPath);
        string[] lines = content.Split('\n');

        for (int i = 0; i < lines.Length; i++)
        {
            int lineNumber = i + 1;
            var constMatch = DevStackPortConstRegex().Match(lines[i]);
            if (!constMatch.Success || !int.TryParse(constMatch.Groups[2].Value, out int port))
            {
                continue;
            }

            (string rawName, string canonical) = constMatch.Groups[1].Value switch
            {
                "KeycloakPort" => ("Keycloak", "keycloak"),
                "WebPort" => ("web", "web"),
                "SubjectPortalPort" => ("subject-portal", "subject_portal"),
                _ => ("", ""),
            };

            if (canonical.Length > 0 && !result.ContainsKey(canonical))
            {
                result[canonical] = new ServicePortMapping(rawName, canonical, port, relativePath, lineNumber);
            }
        }

        foreach (Match projectMatch in DevStackProjectLiteralPortRegex().Matches(content))
        {
            string rawName = projectMatch.Groups[1].Value;
            if (int.TryParse(projectMatch.Groups[2].Value, out int port))
            {
                string canonical = NormalizeServiceName(rawName);
                int lineNumber = 1 + content[..projectMatch.Index].Count(c => c == '\n');
                if (!string.IsNullOrEmpty(canonical))
                {
                    result[canonical] = new ServicePortMapping(rawName, canonical, port, relativePath, lineNumber);
                }
            }
        }

        return result;
    }

    private static Dictionary<string, ServicePortMapping> ParseViteMappings(string repoRoot)
    {
        var result = new Dictionary<string, ServicePortMapping>(StringComparer.OrdinalIgnoreCase);

        foreach (var (rawName, relativeConfigPath) in ViteApps)
        {
            string fullPath = Path.Combine(repoRoot, relativeConfigPath);
            if (!File.Exists(fullPath))
            {
                continue;
            }

            string relativePath = Path.GetRelativePath(repoRoot, fullPath);
            string[] lines = File.ReadAllLines(fullPath);
            string canonical = NormalizeServiceName(rawName);
            if (string.IsNullOrEmpty(canonical))
            {
                continue;
            }

            bool matched = false;
            for (int i = 0; i < lines.Length; i++)
            {
                var constMatch = ViteDevPortConstRegex().Match(lines[i]);
                if (constMatch.Success && int.TryParse(constMatch.Groups[1].Value, out int constPort))
                {
                    result[canonical] = new ServicePortMapping(rawName, canonical, constPort, relativePath, i + 1);
                    matched = true;
                    break;
                }
            }

            if (!matched)
            {
                for (int i = 0; i < lines.Length; i++)
                {
                    var portMatch = ViteServerPortLiteralRegex().Match(lines[i]);
                    if (portMatch.Success && int.TryParse(portMatch.Groups[1].Value, out int literalPort))
                    {
                        result[canonical] = new ServicePortMapping(rawName, canonical, literalPort, relativePath, i + 1);
                        break;
                    }
                }
            }
        }

        return result;
    }
}
