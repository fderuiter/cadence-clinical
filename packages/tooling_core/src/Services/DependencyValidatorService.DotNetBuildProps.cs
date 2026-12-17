using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Cadence.ToolingCore.Services;

public static partial class DependencyValidatorService
{
    // The solution-wide .NET major (ADR-PLATFORM-20261207-dotnet-11-platform-upgrade). Framework packages from a later major
    // are rejected at compile time by CADDEP001 in Directory.Build.targets.
    private const int TargetDotNetMajor = 11;
    private const string TargetFrameworkMoniker = "net11.0";

    private static readonly string[] RequiredMsBuildCohortProperties =
    [
        "DotNetServicingVersion",
        "AspireHostingVersion",
        "IdentityModelVersion",
        "DotNetAiVersion",
        "OpenTelemetryVersion",
        "OpenTelemetryInstrumentationVersion",
        "MassTransitVersion",
        "FluentValidationVersion",
        "NpgsqlVersion",
    ];

    [GeneratedRegex(@"dotnet-ef\s+--version\s+(?<version>\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?)\b", RegexOptions.CultureInvariant)]
    private static partial Regex DockerfileDotnetEfRegex();

    [GeneratedRegex(@"^\s*COPY\s+[^\r\n]*\.config/dotnet-tools\.json\b", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex DockerfileCopyDotnetToolsRegex();

    [GeneratedRegex(@"dotnet\s+tool\s+install\s+--global\s+dotnet-ef\s+--version\s+", RegexOptions.CultureInvariant)]
    private static partial Regex DockerfileDotnetEfInstallRegex();

    private static int ValidateDirectoryBuildProps(
        RepoSnapshot snapshot,
        out Dictionary<string, string>? properties)
    {
        const string relativePath = "Directory.Build.props";
        properties = null;

        if (!TryLoadXmlDocument(snapshot, relativePath, out var doc))
        {
            return 1;
        }

        var props = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var element in doc.Root!.Elements("PropertyGroup").SelectMany(pg => pg.Elements()))
        {
            if (element.Attribute("Condition") is null)
            {
                props[element.Name.LocalName] = element.Value.Trim();
            }
        }

        int errors = 0;
        if (!props.TryGetValue("TargetFramework", out string? tfm) || !string.Equals(tfm, TargetFrameworkMoniker, StringComparison.Ordinal))
        {
            Console.WriteLine($"[DEPENDENCY VIOLATION] {relativePath} must keep <TargetFramework>{TargetFrameworkMoniker}</TargetFramework> (ADR-2233, ADR-PLATFORM-20261207-dotnet-11-platform-upgrade).");
            errors++;
        }

        foreach (string requiredProp in RequiredMsBuildCohortProperties)
        {
            if (!props.TryGetValue(requiredProp, out string? val) ||
                string.IsNullOrWhiteSpace(val) ||
                val.Contains("$(", StringComparison.Ordinal))
            {
                Console.WriteLine($"[DEPENDENCY VIOLATION] {relativePath} must define a concrete non-empty <{requiredProp}> cohort version (ADR-2527).");
                errors++;
            }
        }

        errors += ValidateMsBuildCohortVersionBounds(relativePath, props);
        errors += ValidateAppHostSdkAlignment(snapshot);
        errors += ValidateDockerfileDotnetEfAlignment(snapshot, props);

        properties = props;
        return errors;
    }

    private static int ValidateMsBuildCohortVersionBounds(string relativePath, Dictionary<string, string> props)
    {
        int errors = 0;

        if (props.TryGetValue("DotNetServicingVersion", out string? servicing) &&
            !string.IsNullOrWhiteSpace(servicing) &&
            !servicing.StartsWith($"{TargetDotNetMajor}.0.", StringComparison.Ordinal))
        {
            Console.WriteLine($"[DEPENDENCY VIOLATION] {relativePath} <DotNetServicingVersion> ('{servicing}') must stay on the {TargetDotNetMajor}.0.x servicing line for {TargetFrameworkMoniker}.");
            errors++;
        }

        if (props.TryGetValue("DotNetAiVersion", out string? aiVersion) &&
            !string.IsNullOrWhiteSpace(aiVersion) &&
            IsVersionAtLeast(aiVersion, TargetDotNetMajor + 1, 0))
        {
            Console.WriteLine($"[DEPENDENCY VIOLATION] {relativePath} <DotNetAiVersion> ('{aiVersion}') must stay below {TargetDotNetMajor + 1}.0 while targeting {TargetFrameworkMoniker}.");
            errors++;
        }

        if (props.TryGetValue("MassTransitVersion", out string? mtVersion) &&
            !string.IsNullOrWhiteSpace(mtVersion) &&
            !mtVersion.StartsWith("8.", StringComparison.Ordinal))
        {
            Console.WriteLine($"[DEPENDENCY VIOLATION] {relativePath} <MassTransitVersion> ('{mtVersion}') must stay on Apache-2.0 8.x (ADR-2524).");
            errors++;
        }

        return errors;
    }

    private static int ValidateAppHostSdkAlignment(RepoSnapshot snapshot)
    {
        const string appHostPath = "apps/apphost/src/Cadence.AppHost.csproj";
        if (!snapshot.Exists(appHostPath))
        {
            return 0;
        }

        if (!TryLoadXmlDocument(snapshot, appHostPath, out var doc))
        {
            return 1;
        }

        string? sdkVersion = doc.Descendants("Sdk")
            .FirstOrDefault(e => string.Equals(e.Attribute("Name")?.Value, "Aspire.AppHost.Sdk", StringComparison.Ordinal))
            ?.Attribute("Version")?.Value;

        if (!string.Equals(sdkVersion, "$(AspireHostingVersion)", StringComparison.Ordinal))
        {
            Console.WriteLine(
                $"[DEPENDENCY VIOLATION] {appHostPath} must set <Sdk Name=\"Aspire.AppHost.Sdk\" Version=\"$(AspireHostingVersion)\" /> (found '{sdkVersion ?? "<missing>"}').");
            return 1;
        }

        return 0;
    }

    private static int ValidateDockerfileDotnetEfAlignment(RepoSnapshot snapshot, Dictionary<string, string> props)
    {
        const string dockerfilePath = "docker/Dockerfile.dotnet";
        if (!snapshot.Exists(dockerfilePath) ||
            !props.TryGetValue("DotNetServicingVersion", out string? servicingVersion) ||
            string.IsNullOrWhiteSpace(servicingVersion))
        {
            return 0;
        }

        if (!snapshot.TryReadText(dockerfilePath, out string dockerfile, out string? readError))
        {
            Console.WriteLine($"[ERROR] Failed to read {dockerfilePath}: {readError}");
            return 1;
        }

        var hardcodedMatch = DockerfileDotnetEfRegex().Match(dockerfile);
        if (hardcodedMatch.Success)
        {
            Console.WriteLine(
                $"[DEPENDENCY VIOLATION] {dockerfilePath} must derive the dotnet-ef version from .config/dotnet-tools.json instead of hardcoding '--version {hardcodedMatch.Groups["version"].Value}'.");
            return 1;
        }

        if (!DockerfileCopyDotnetToolsRegex().IsMatch(dockerfile) ||
            !DockerfileDotnetEfInstallRegex().IsMatch(dockerfile))
        {
            Console.WriteLine(
                $"[DEPENDENCY VIOLATION] {dockerfilePath} must copy .config/dotnet-tools.json and install global dotnet-ef using the version derived from that manifest (aligned with $(DotNetServicingVersion) '{servicingVersion}').");
            return 1;
        }

        return 0;
    }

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

    private static bool TryLoadXmlDocument(RepoSnapshot snapshot, string relativePath, out XDocument doc)
    {
        doc = null!;
        if (!snapshot.TryReadText(relativePath, out string xml, out string? readError))
        {
            Console.WriteLine($"[ERROR] Failed to read {relativePath}: {readError}");
            return false;
        }

        try
        {
            doc = XDocument.Parse(xml, LoadOptions.SetLineInfo);
            if (doc.Root is null || !string.Equals(doc.Root.Name.LocalName, "Project", StringComparison.Ordinal))
            {
                Console.WriteLine($"[ERROR] {relativePath} root XML element must be <Project>.");
                return false;
            }

            return true;
        }
        catch (XmlException ex)
        {
            Console.WriteLine($"[ERROR] Failed to parse XML in {relativePath}: {ex.Message}");
            return false;
        }
    }

    private static bool IsVersionAtLeast(string? rawVersion, int minMajor, int minMinor)
    {
        if (string.IsNullOrWhiteSpace(rawVersion))
        {
            return false;
        }

        string core = rawVersion.Split('-')[0];
        string[] parts = core.Split('.');
        if (parts.Length < 2 ||
            !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int major) ||
            !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int minor))
        {
            return false;
        }

        return major > minMajor || (major == minMajor && minor >= minMinor);
    }
}
