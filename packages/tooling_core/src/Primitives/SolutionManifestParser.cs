using System;
using System.Collections.Generic;
using System.IO;
using System.Xml.Linq;

namespace Cadence.ToolingCore.Primitives;

/// <summary>
/// Shared AOT-safe XML reader for <c>.slnx</c> solution manifests.
/// </summary>
internal static class SolutionManifestParser
{
    public const string DefaultSolutionFileName = "Cadence.slnx";

    public const string LegacySolutionFileName = "Cadence.sln";

    /// <summary>
    /// Reads all normalized <c>.csproj</c> paths declared in a <c>.slnx</c> manifest file.
    /// </summary>
    public static List<string> ReadProjectPathsFromFile(string solutionPath) =>
        ParseProjectPaths(File.ReadAllText(solutionPath));

    /// <summary>
    /// Parses all normalized <c>.csproj</c> paths declared in <c>.slnx</c> XML content.
    /// </summary>
    public static List<string> ParseProjectPaths(string slnxContent)
    {
        var document = XDocument.Parse(slnxContent);
        var paths = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var element in document.Descendants())
        {
            if (!string.Equals(element.Name.LocalName, "Project", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string? rawPath = element.Attribute("Path")?.Value?.Trim();
            if (string.IsNullOrWhiteSpace(rawPath) ||
                !rawPath.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string normalized = rawPath.Replace('\\', '/');
            if (seen.Add(normalized))
            {
                paths.Add(normalized);
            }
        }

        return paths;
    }
}
