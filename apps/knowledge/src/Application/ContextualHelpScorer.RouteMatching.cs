using System;
using System.Collections.Generic;
using System.Linq;

using Cadence.Apps.Knowledge.Domain;

namespace Cadence.Apps.Knowledge.Application;

public static partial class ContextualHelpScorer
{
    private static (int Score, int ExactQueryMatches) ScoreRoutePatternDetailed(string route, string? rawPattern)
    {
        if (string.IsNullOrWhiteSpace(rawPattern))
        {
            return (-1, 0);
        }

        var (routePath, routeStage, routeSection) = ParseCanonicalRoute(route);
        string trimmedPattern = rawPattern.Trim();

        if (trimmedPattern is "*" or "/*")
        {
            return (1000, 0);
        }

        int hashIdx = trimmedPattern.IndexOf('#');
        if (hashIdx >= 0)
        {
            trimmedPattern = trimmedPattern[..hashIdx];
        }

        string patternPathPart = trimmedPattern;
        string? patternQueryPart = null;
        int queryIdx = trimmedPattern.IndexOf('?');
        if (queryIdx >= 0)
        {
            patternPathPart = trimmedPattern[..queryIdx];
            patternQueryPart = trimmedPattern[(queryIdx + 1)..];
        }

        var (queryBonus, exactQueryMatches, queryMatched) = EvaluatePatternQuery(
            route,
            routeStage,
            routeSection,
            patternQueryPart);
        if (!queryMatched)
        {
            return (-1, 0);
        }

        string pattern = patternPathPart.Trim();
        if (pattern is "*" or "/*")
        {
            return (1000 + queryBonus, exactQueryMatches);
        }

        if (!pattern.StartsWith('/'))
        {
            pattern = "/" + pattern;
        }

        string[] routeSegments = SplitSegments(routePath);

        // Prefix wildcard pattern: e.g. "/studies/*" or "/studies/:studyCode/*"
        if (pattern.EndsWith("/*", StringComparison.Ordinal))
        {
            string prefixPart = pattern[..^2];
            string normalizedPrefix = prefixPart.Length == 0 ? "/" : prefixPart.TrimEnd('/');
            if (normalizedPrefix.Length == 0)
            {
                return (1000 + queryBonus, exactQueryMatches);
            }

            string[] prefixSegments = SplitSegments(normalizedPrefix);
            if (routeSegments.Length < prefixSegments.Length)
            {
                return (-1, 0);
            }

            int literalMatches = 0;
            for (int i = 0; i < prefixSegments.Length; i++)
            {
                string patSeg = prefixSegments[i];
                string routeSeg = routeSegments[i];
                if (IsParameterSegment(patSeg))
                {
                    if (string.IsNullOrWhiteSpace(routeSeg))
                    {
                        return (-1, 0);
                    }
                }
                else if (string.Equals(patSeg, routeSeg, StringComparison.OrdinalIgnoreCase))
                {
                    literalMatches++;
                }
                else
                {
                    return (-1, 0);
                }
            }

            // Longer prefixes and literal prefix segments outrank shorter prefixes; exact/parameterized full matches stay in 3000+/4000+.
            return (2000 + (prefixSegments.Length * 25) + (literalMatches * 10) + queryBonus, exactQueryMatches);
        }

        string cleanPattern = pattern.TrimEnd('/');
        if (cleanPattern.Length == 0)
        {
            cleanPattern = "/";
        }

        string[] patternSegments = SplitSegments(cleanPattern);
        bool hasParameter = patternSegments.Any(IsParameterSegment);

        if (!hasParameter)
        {
            return string.Equals(routePath, cleanPattern, StringComparison.OrdinalIgnoreCase)
                ? (4000 + (routeSegments.Length * 10) + queryBonus, exactQueryMatches)
                : (-1, 0);
        }

        if (patternSegments.Length != routeSegments.Length)
        {
            return (-1, 0);
        }

        int literalSegmentCount = 0;
        for (int i = 0; i < patternSegments.Length; i++)
        {
            string patSeg = patternSegments[i];
            string routeSeg = routeSegments[i];
            if (IsParameterSegment(patSeg))
            {
                if (string.IsNullOrWhiteSpace(routeSeg))
                {
                    return (-1, 0);
                }
            }
            else if (string.Equals(patSeg, routeSeg, StringComparison.OrdinalIgnoreCase))
            {
                literalSegmentCount++;
            }
            else
            {
                return (-1, 0);
            }
        }

        return (3000 + (literalSegmentCount * 15) + routeSegments.Length + queryBonus, exactQueryMatches);
    }

    private static (int Bonus, int ExactMatches, bool IsMatch) EvaluatePatternQuery(
        string rawRoute,
        string? routeStage,
        string? routeSection,
        string? patternQueryPart)
    {
        if (string.IsNullOrWhiteSpace(patternQueryPart))
        {
            return (0, 0, true);
        }

        Dictionary<string, string>? routeQuery = null;
        int bonus = 0;
        int exactMatches = 0;

        foreach (string pair in patternQueryPart.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int eqIdx = pair.IndexOf('=');
            string rawKey = eqIdx >= 0 ? pair[..eqIdx] : pair;
            string rawVal = eqIdx >= 0 ? pair[(eqIdx + 1)..] : "*";

            string key = DecodeQueryPart(rawKey).Trim();
            string expectedVal = DecodeQueryPart(rawVal).Trim();
            if (key.Length == 0)
            {
                continue;
            }

            if (string.Equals(key, "stage", StringComparison.OrdinalIgnoreCase))
            {
                if (expectedVal.Length == 0)
                {
                    return (0, 0, false);
                }

                if (!IsWildcardOrParameterQueryValue(expectedVal))
                {
                    if (!string.Equals(routeStage, expectedVal, StringComparison.OrdinalIgnoreCase))
                    {
                        return (0, 0, false);
                    }

                    exactMatches++;
                }
                else if (string.IsNullOrWhiteSpace(routeStage))
                {
                    return (0, 0, false);
                }

                bonus += 200;
            }
            else if (string.Equals(key, "section", StringComparison.OrdinalIgnoreCase))
            {
                if (expectedVal.Length == 0)
                {
                    return (0, 0, false);
                }

                if (!IsWildcardOrParameterQueryValue(expectedVal))
                {
                    if (!string.Equals(routeSection, expectedVal, StringComparison.OrdinalIgnoreCase))
                    {
                        return (0, 0, false);
                    }

                    exactMatches++;
                }
                else if (string.IsNullOrWhiteSpace(routeSection))
                {
                    return (0, 0, false);
                }

                bonus += 400;
            }
            else if (ZoomQuerySpecificityBonuses.TryGetValue(key, out int zoomBonus))
            {
                routeQuery ??= ExtractQueryParameters(rawRoute);
                if (!routeQuery.TryGetValue(key, out string? actualVal) || string.IsNullOrWhiteSpace(actualVal))
                {
                    return (0, 0, false);
                }

                if (!IsWildcardOrParameterQueryValue(expectedVal))
                {
                    if (!string.Equals(actualVal, expectedVal, StringComparison.OrdinalIgnoreCase))
                    {
                        return (0, 0, false);
                    }

                    exactMatches++;
                }

                bonus += zoomBonus;
            }
            else
            {
                return (0, 0, false);
            }
        }

        return (bonus, exactMatches, true);
    }

    private static Dictionary<string, string> ExtractQueryParameters(string? rawRoute)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(rawRoute))
        {
            return result;
        }

        string trimmed = rawRoute.Trim();
        int hashIdx = trimmed.IndexOf('#', StringComparison.Ordinal);
        if (hashIdx >= 0)
        {
            trimmed = trimmed[..hashIdx];
        }

        int queryIdx = trimmed.IndexOf('?', StringComparison.Ordinal);
        if (queryIdx < 0 || queryIdx == trimmed.Length - 1)
        {
            return result;
        }

        string queryString = trimmed[(queryIdx + 1)..];
        foreach (string pair in queryString.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int eqIdx = pair.IndexOf('=', StringComparison.Ordinal);
            string rawKey = eqIdx >= 0 ? pair[..eqIdx] : pair;
            string rawValue = eqIdx >= 0 ? pair[(eqIdx + 1)..] : string.Empty;

            string key = DecodeQueryPart(rawKey).Trim();
            if (key.Length == 0)
            {
                continue;
            }

            string value = DecodeQueryPart(rawValue).Trim();
            result[key] = value;
        }

        return result;
    }

    private static bool IsWildcardOrParameterQueryValue(string expectedValue) =>
        string.Equals(expectedValue, "*", StringComparison.Ordinal)
        || IsParameterSegment(expectedValue);

    private static (string Path, string? Stage, string? Section) ParseCanonicalRoute(string? route)
    {
        if (string.IsNullOrWhiteSpace(route))
        {
            return ("/", null, null);
        }

        string clean = route.Trim();
        int hashIdx = clean.IndexOf('#');
        if (hashIdx >= 0)
        {
            clean = clean[..hashIdx];
        }

        string rawPath = clean;
        string? rawQuery = null;
        int queryIdx = clean.IndexOf('?');
        if (queryIdx >= 0)
        {
            rawPath = clean[..queryIdx];
            rawQuery = clean[(queryIdx + 1)..];
        }

        const char RouteDelimiter = '/';
        string normalizedPath = rawPath.Trim();
        if (!normalizedPath.StartsWith(RouteDelimiter))
        {
            normalizedPath = string.Concat(RouteDelimiter, normalizedPath);
        }

        normalizedPath = normalizedPath.TrimEnd(RouteDelimiter);
        if (normalizedPath.Length == 0)
        {
            normalizedPath = RouteDelimiter.ToString();
        }

        var (stage, section) = ParseQueryStageAndSection(rawQuery);
        return (normalizedPath, stage, section);
    }

    private static string FormatCanonicalRoute(string path, string? stage, string? section)
    {
        if (stage is not null && section is not null)
        {
            return $"{path}?stage={stage}&section={section}";
        }

        if (stage is not null)
        {
            return $"{path}?stage={stage}";
        }

        if (section is not null)
        {
            return $"{path}?section={section}";
        }

        return path;
    }

    private static (string? Stage, string? Section) ParseQueryStageAndSection(string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return (null, null);
        }

        string? stage = null;
        string? section = null;

        foreach (string pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int eqIdx = pair.IndexOf('=');
            string rawKey = eqIdx >= 0 ? pair[..eqIdx] : pair;
            string rawVal = eqIdx >= 0 ? pair[(eqIdx + 1)..] : string.Empty;

            string key = DecodeQueryPart(rawKey).Trim();
            string val = DecodeQueryPart(rawVal).Trim().ToLowerInvariant();
            if (key.Length == 0 || val.Length == 0)
            {
                continue;
            }

            if (string.Equals(key, "stage", StringComparison.OrdinalIgnoreCase))
            {
                stage = val;
            }
            else if (string.Equals(key, "section", StringComparison.OrdinalIgnoreCase))
            {
                section = val;
            }
        }

        return (stage, section);
    }

    private static string DecodeQueryPart(string value)
    {
        if (value.Length == 0)
        {
            return string.Empty;
        }

        try
        {
            return Uri.UnescapeDataString(value.Replace('+', ' '));
        }
        catch (UriFormatException)
        {
            return value;
        }
    }

    private static string[] SplitSegments(string normalizedPath) =>
        normalizedPath == "/"
            ? []
            : normalizedPath.Split('/', StringSplitOptions.RemoveEmptyEntries);

    private static bool IsParameterSegment(string segment) =>
        segment.StartsWith(':')
        || (segment.StartsWith('{') && segment.EndsWith('}'));
}
