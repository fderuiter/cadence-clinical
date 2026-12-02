using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;

using Cadence.ToolingCore.Primitives;

namespace Cadence.ToolingCore.Services;

public static partial class LocalDevOrchestrator
{
    internal static IReadOnlyDictionary<string, string> ReadComposeServiceImages(string repoRoot)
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
            string trimmed = rawLine.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#'))
            {
                continue;
            }

            int indent = 0;
            while (indent < rawLine.Length && rawLine[indent] == ' ')
            {
                indent++;
            }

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
                string rawImage = YamlPrimitives.StripInlineComment(trimmed["image:".Length..]).Trim();
                string unquoted = YamlPrimitives.UnquoteScalar(rawImage);
                if (!string.IsNullOrWhiteSpace(unquoted))
                {
                    images[currentService] = unquoted;
                }
            }
        }

        return images;
    }

    private static string ResolveRepoRoot(string? configuredRoot)
    {
        if (!string.IsNullOrWhiteSpace(configuredRoot))
        {
            return configuredRoot;
        }

        try
        {
            return WorkspacePrimitives.FindRepoRoot();
        }
        catch (DirectoryNotFoundException)
        {
            return Directory.GetCurrentDirectory();
        }
    }

    private static Dictionary<string, string?> MergeSettings(LocalDevOptions options)
    {
        var merged = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

        if (options.EnvironmentVariables is not null)
        {
            foreach (var (key, value) in options.EnvironmentVariables)
            {
                merged[key] = value;
            }
        }
        else
        {
            foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
            {
                if (entry.Key is string key)
                {
                    merged[key] = entry.Value?.ToString();
                }
            }
        }

        if (options.CommandLineArgs is not null)
        {
            int index = 0;
            while (index < options.CommandLineArgs.Count)
            {
                string rawArg = options.CommandLineArgs[index];
                if (!rawArg.StartsWith("--", StringComparison.Ordinal) || rawArg.Length == 2)
                {
                    index++;
                    continue;
                }

                string trimmed = rawArg[2..];
                int eq = trimmed.IndexOf('=', StringComparison.Ordinal);
                if (eq > 0)
                {
                    merged[trimmed[..eq]] = trimmed[(eq + 1)..];
                    index++;
                }
                else if (index + 1 < options.CommandLineArgs.Count && !options.CommandLineArgs[index + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    merged[trimmed] = options.CommandLineArgs[index + 1];
                    index += 2;
                }
                else
                {
                    index++;
                }
            }
        }

        return merged;
    }

    private static string? GetSetting(IReadOnlyDictionary<string, string?> settings, params string[] keys)
    {
        foreach (string key in keys)
        {
            if (settings.TryGetValue(key, out string? value) && !string.IsNullOrEmpty(value))
            {
                return value;
            }
        }

        return null;
    }

    private static string? GetParameter(IReadOnlyDictionary<string, string?> settings, string parameterName) =>
        GetSetting(settings, $"Parameters:{parameterName}", $"Parameters__{parameterName}");

    private static string ResolveSecretOrHex(
        IReadOnlyDictionary<string, string?> settings,
        string? envKey,
        string parameterName,
        int byteCount)
    {
        string? configured = FirstNonEmpty(
            envKey is null ? null : GetSetting(settings, envKey),
            GetParameter(settings, parameterName));
        return !string.IsNullOrEmpty(configured)
            ? configured
            : Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(byteCount));
    }

    private static string ResolveSecretOrBase64(
        IReadOnlyDictionary<string, string?> settings,
        string envKey,
        string parameterName,
        int byteCount)
    {
        string? configured = FirstNonEmpty(
            GetSetting(settings, envKey),
            GetParameter(settings, parameterName));
        return !string.IsNullOrEmpty(configured)
            ? configured
            : Convert.ToBase64String(RandomNumberGenerator.GetBytes(byteCount));
    }

    private static string? FirstNonEmpty(params string?[] values)
    {
        foreach (string? value in values)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value;
            }
        }

        return null;
    }
}
