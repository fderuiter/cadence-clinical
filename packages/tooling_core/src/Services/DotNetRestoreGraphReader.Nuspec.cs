#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace Cadence.ToolingCore.Services;

internal static partial class DotNetRestoreGraphReader
{
    private static readonly Dictionary<string, string> KnownLegacyLicenseUrls = new(StringComparer.OrdinalIgnoreCase)
    {
        ["http://opensource.org/licenses/mit-license.php"] = "MIT",
        ["https://opensource.org/licenses/mit-license.php"] = "MIT",
        ["https://opensource.org/licenses/MIT"] = "MIT",
        ["https://github.com/dotnet/corefx/blob/master/LICENSE.TXT"] = "MIT",
        ["https://github.com/dotnet/runtime/blob/main/LICENSE.TXT"] = "MIT",
        ["http://www.apache.org/licenses/LICENSE-2.0"] = "Apache-2.0",
        ["https://www.apache.org/licenses/LICENSE-2.0"] = "Apache-2.0",
    };

    /// <summary>
    /// SPDX <c>LicenseRef</c> reported for an embedded license file that reads as commercial, proprietary or copyleft. It
    /// is on no allowlist, so the package fails unless the policy ledger grants it a scoped exemption.
    /// </summary>
    private const string CommercialOrCopyleftLicenseFileId = "LicenseRef-Commercial-Or-Copyleft-License-File";

    /// <summary>Phrases that mark an embedded license file as commercial, proprietary or copyleft.</summary>
    private static readonly string[] RestrictiveLicenseFileMarkers =
    [
        "commercial license",
        "commercial use license",
        "proprietary license",
        "proprietary software",
        "non-commercial",
        "noncommercial",
        "GNU AFFERO GENERAL PUBLIC LICENSE",
        "GNU GENERAL PUBLIC LICENSE",
        "Server Side Public License",
        "Business Source License",
    ];

    internal static string? ResolveNugetSpdxExpression(
        string packageRelativePath,
        IReadOnlySet<string> packageFolders,
        out string? error)
    {
        error = null;
        string normalizedRel = packageRelativePath.Replace('/', Path.DirectorySeparatorChar);

        foreach (string folder in packageFolders)
        {
            string pkgDir = Path.Combine(folder, normalizedRel);
            if (!Directory.Exists(pkgDir))
            {
                continue;
            }

            string? nuspecPath = Directory.EnumerateFiles(pkgDir, "*.nuspec", SearchOption.TopDirectoryOnly).FirstOrDefault();
            if (nuspecPath is null)
            {
                error = $"Package directory '{pkgDir}' is missing a .nuspec file.";
                return null;
            }

            return ParseNuspecLicense(nuspecPath, pkgDir, out error);
        }

        error = $"NuGet package '{packageRelativePath}' was not found in local NuGet package folders.";
        return null;
    }

    private static string? ParseNuspecLicense(string nuspecPath, string pkgDir, out string? error)
    {
        error = null;
        try
        {
            var doc = XDocument.Load(nuspecPath);
            var metadata = doc.Root?.Elements().FirstOrDefault(e => e.Name.LocalName == "metadata");
            if (metadata is null)
            {
                error = $"Missing <metadata> element in '{Path.GetFileName(nuspecPath)}'.";
                return null;
            }

            var licenseEl = metadata.Elements().FirstOrDefault(e => e.Name.LocalName == "license");
            if (licenseEl is not null)
            {
                string typeAttr = licenseEl.Attribute("type")?.Value?.Trim() ?? string.Empty;
                string value = licenseEl.Value.Trim();

                if (string.Equals(typeAttr, "expression", StringComparison.OrdinalIgnoreCase))
                {
                    return value;
                }

                if (string.Equals(typeAttr, "file", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(value))
                {
                    return ClassifyEmbeddedLicenseFile(pkgDir, value, out error);
                }
            }

            var licenseUrlEl = metadata.Elements().FirstOrDefault(e => e.Name.LocalName == "licenseUrl");
            if (licenseUrlEl is not null)
            {
                string url = licenseUrlEl.Value.Trim();
                if (KnownLegacyLicenseUrls.TryGetValue(url, out string? mappedSpdx))
                {
                    return mappedSpdx;
                }

                error = $"Unrecognized legacy <licenseUrl> '{url}' without an SPDX <license type=\"expression\">.";
                return null;
            }

            error = $"No <license> or recognized <licenseUrl> declared in '{Path.GetFileName(nuspecPath)}'.";
            return null;
        }
        catch (Exception ex) when (ex is IOException or System.Xml.XmlException)
        {
            error = $"Failed to parse '{Path.GetFileName(nuspecPath)}': {ex.Message}";
            return null;
        }
    }

    private static string? ClassifyEmbeddedLicenseFile(string pkgDir, string relativeFile, out string? error)
    {
        error = null;
        string fullPath = Path.Combine(pkgDir, relativeFile.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(fullPath))
        {
            error = $"Embedded license file '{relativeFile}' not found in NuGet package.";
            return null;
        }

        string text = File.ReadAllText(fullPath);
        if (text.Contains("SONAR Source-Available License", StringComparison.OrdinalIgnoreCase))
        {
            return "LicenseRef-Sonar-Source-Available-1.0"; // deid-ignore: SPDX LicenseRef identifier, not PHI
        }

        if (text.Contains("GNU LESSER GENERAL PUBLIC LICENSE", StringComparison.OrdinalIgnoreCase) &&
            text.Contains("Version 3", StringComparison.OrdinalIgnoreCase))
        {
            return "LGPL-3.0-only";
        }

        if (text.Contains("SQLite is Public Domain", StringComparison.OrdinalIgnoreCase))
        {
            return "Unlicense";
        }

        // A commercial, proprietary or copyleft license often carries MIT or Apache third-party notices; classify it before
        // the permissive markers so those notices cannot make the whole file read as permissive.
        if (Array.Exists(RestrictiveLicenseFileMarkers, marker => text.Contains(marker, StringComparison.OrdinalIgnoreCase)))
        {
            return CommercialOrCopyleftLicenseFileId;
        }

        if (text.Contains("Apache License", StringComparison.OrdinalIgnoreCase) &&
            text.Contains("Version 2.0", StringComparison.OrdinalIgnoreCase))
        {
            return "Apache-2.0";
        }

        if (text.Contains("Permission is hereby granted, free of charge", StringComparison.OrdinalIgnoreCase) &&
            text.Contains("THE SOFTWARE IS PROVIDED \"AS IS\"", StringComparison.OrdinalIgnoreCase))
        {
            return "MIT";
        }

        if (text.Contains("Redistribution and use in source and binary forms", StringComparison.OrdinalIgnoreCase) &&
            text.Contains("Neither the name of", StringComparison.OrdinalIgnoreCase))
        {
            return "BSD-3-Clause";
        }

        if (text.Contains("Redistribution and use in source and binary forms", StringComparison.OrdinalIgnoreCase))
        {
            return "BSD-2-Clause";
        }

        error = $"Embedded license file '{relativeFile}' could not be classified as a recognized SPDX license.";
        return null;
    }

    private static bool HasIsTestProjectTrue(string assetsOrProjectPath)
    {
        IEnumerable<string> csprojFiles;
        if (assetsOrProjectPath.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
        {
            csprojFiles = File.Exists(assetsOrProjectPath) ? [assetsOrProjectPath] : [];
        }
        else
        {
            string? objDir = Path.GetDirectoryName(assetsOrProjectPath);
            string? projectDir = objDir is not null &&
                                 string.Equals(Path.GetFileName(objDir), "obj", StringComparison.OrdinalIgnoreCase)
                ? Path.GetDirectoryName(objDir)
                : objDir;

            if (string.IsNullOrEmpty(projectDir) || !Directory.Exists(projectDir))
            {
                return false;
            }

            try
            {
                csprojFiles = Directory.EnumerateFiles(projectDir, "*.csproj", SearchOption.TopDirectoryOnly);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        foreach (string csprojPath in csprojFiles)
        {
            try
            {
                var doc = XDocument.Load(csprojPath);
                bool isTest = doc.Descendants()
                    .Where(e => string.Equals(e.Name.LocalName, "IsTestProject", StringComparison.OrdinalIgnoreCase))
                    .Any(e => string.Equals(e.Value.Trim(), "true", StringComparison.OrdinalIgnoreCase));
                if (isTest)
                {
                    return true;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException)
            {
                // Ignore unreadable project files; path heuristics and restore errors handle fail-closed behavior.
            }
        }

        return false;
    }
}
