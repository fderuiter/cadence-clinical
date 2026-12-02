using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;

using Cadence.ToolingCore.Primitives;
using Cadence.Topology;

namespace Cadence.ToolingCore.Services;

public sealed partial record DevStackPlan
{
    public static DevStackPlan BuildFromArgs(
        string repoRoot,
        IReadOnlyList<string> args,
        IReadOnlyDictionary<string, string?>? baseSettings = null,
        bool requireSecrets = false)
    {
        var merged = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        if (baseSettings is not null)
        {
            foreach (KeyValuePair<string, string?> pair in baseSettings)
            {
                merged[NormalizeKey(pair.Key)] = pair.Value;
            }
        }

        int i = 0;
        while (i < args.Count)
        {
            string token = args[i];
            if (!token.StartsWith("--", StringComparison.Ordinal))
            {
                i++;
                continue;
            }

            string body = token[2..];
            int eq = body.IndexOf('=', StringComparison.Ordinal);
            if (eq > 0)
            {
                merged[NormalizeKey(body[..eq])] = body[(eq + 1)..];
                i++;
            }
            else if (i + 1 < args.Count && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                merged[NormalizeKey(body)] = args[i + 1];
                i += 2;
            }
            else
            {
                i++;
            }
        }

        return Build(repoRoot, merged, requireSecrets);
    }

    public static IReadOnlyDictionary<string, string?> ReadProcessEnvironment()
    {
        var result = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            if (entry.Key is string key)
            {
                result[key] = entry.Value as string;
            }
        }

        return result;
    }

    public static string ResolveServiceProjectPath(CadenceService service)
    {
        ArgumentNullException.ThrowIfNull(service);
        if (string.Equals(service.Name, "kernel", StringComparison.Ordinal))
        {
            return "apps/kernel-api/src/Cadence.Kernel.Host.csproj";
        }

        string pascal = $"{char.ToUpperInvariant(service.Name[0])}{service.Name[1..]}";
        return $"apps/{service.Directory}/src/Cadence.Apps.{pascal}.csproj";
    }

    private static string NormalizeKey(string key) =>
        key.Trim().Replace("__", ":", StringComparison.Ordinal);

    private static string EphemeralHex() =>
        Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));

    private static Dictionary<string, string> ReadComposeImages(string repoRoot)
    {
        var images = new Dictionary<string, string>(StringComparer.Ordinal);
        string composePath = Path.Combine(repoRoot, "docker", "docker-compose.yml");
        if (!File.Exists(composePath))
        {
            return images;
        }

        bool inServices = false;
        string? currentService = null;
        foreach (string rawLine in File.ReadLines(composePath))
        {
            string stripped = YamlPrimitives.StripLineComment(rawLine);
            if (string.IsNullOrWhiteSpace(stripped))
            {
                continue;
            }

            int indent = YamlPrimitives.CountLeadingSpaces(stripped);
            string trimmed = stripped.Trim();
            if (indent == 0)
            {
                inServices = string.Equals(trimmed, "services:", StringComparison.Ordinal);
                currentService = null;
                continue;
            }

            if (!inServices)
            {
                continue;
            }

            if (indent == 2 && trimmed.EndsWith(':'))
            {
                currentService = trimmed[..^1].Trim();
                continue;
            }

            if (indent == 4 && currentService is not null && trimmed.StartsWith("image:", StringComparison.Ordinal))
            {
                images[currentService] = YamlPrimitives.ParseScalar(trimmed["image:".Length..]);
            }
        }

        return images;
    }
}
