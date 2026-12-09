using System;
using System.Collections.Generic;
using System.Reflection;

using Cadence.Core.GxP.Identity;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;

namespace Cadence.Core.GxP.Security;

/// <summary>
/// Resolves study or site scope keys from Minimal API route values, query parameters, or bound request payloads
/// so <see cref="IGxPAuthorityEvaluator"/> enforces study- and site-scoped Delegation of Authority grants and revocations.
/// </summary>
public static class GxPCapabilityScopeResolver
{
    private static readonly string[] RouteAndQueryKeys =
    [
        "scopeKey",
        "scope_key",
        "siteKey",
        "site_key",
        "siteId",
        "site_id",
        "siteCode",
        "site_code",
        "studyKey",
        "study_key",
        "studyId",
        "study_id",
        "studyCode",
        "study_code",
        "studySiteId",
        "study_site_id",
    ];

    private static readonly string[] PayloadPropertyNames =
    [
        "ScopeKey",
        "SiteKey",
        "SiteId",
        "SiteCode",
        "StudyKey",
        "StudyId",
        "StudyCode",
        "StudySiteId",
    ];

    /// <summary>
    /// Extracts ordered, deduplicated study and site scope keys from route values, query parameters,
    /// and bound Minimal API handler arguments for scoped DoA evaluation.
    /// </summary>
    /// <param name="context">The endpoint filter invocation context.</param>
    /// <returns>The deduplicated scope keys discovered on the request, if any.</returns>
    public static IReadOnlyList<string> ResolveScopeKeys(EndpointFilterInvocationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var resolved = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddIfPresent(string? candidate)
        {
            if (string.IsNullOrWhiteSpace(candidate))
            {
                return;
            }

            string trimmed = candidate.Trim();
            if (Guid.TryParse(trimmed, out Guid parsed) && parsed == Guid.Empty)
            {
                return;
            }

            if (seen.Add(trimmed))
            {
                resolved.Add(trimmed);
            }
        }

        HttpRequest request = context.HttpContext.Request;
        foreach (string key in RouteAndQueryKeys)
        {
            if (request.RouteValues.TryGetValue(key, out object? routeValue) && routeValue is not null)
            {
                AddIfPresent(FormatScopeValue(routeValue));
            }
        }

        foreach (string key in RouteAndQueryKeys)
        {
            if (request.Query.TryGetValue(key, out StringValues queryValue) && queryValue.Count > 0)
            {
                AddIfPresent(queryValue[0]);
            }
        }

        foreach (object? arg in context.Arguments)
        {
            if (arg is null or HttpContext or string or ValueType)
            {
                if (arg is ClinicalSiteId siteId && !siteId.IsEmpty)
                {
                    AddIfPresent(siteId.ToString());
                }
                else if (arg is ClinicalStudyId studyId && !studyId.IsEmpty)
                {
                    AddIfPresent(studyId.ToString());
                }

                continue;
            }

            Type argType = arg.GetType();
            if (argType.Namespace is not null
                && (argType.Namespace.StartsWith("Microsoft.", StringComparison.Ordinal)
                    || argType.Namespace.StartsWith("System.", StringComparison.Ordinal)))
            {
                continue;
            }

            foreach (string propertyName in PayloadPropertyNames)
            {
                PropertyInfo? prop = argType.GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance);
                if (prop is null || !prop.CanRead || prop.GetIndexParameters().Length != 0)
                {
                    continue;
                }

                object? value = prop.GetValue(arg);
                AddIfPresent(FormatScopeValue(value));
            }
        }

        return resolved;
    }

    private static string? FormatScopeValue(object? value) =>
        value switch
        {
            null => null,
            ClinicalStudyId studyId => studyId.IsEmpty ? null : studyId.ToString(),
            ClinicalSiteId siteId => siteId.IsEmpty ? null : siteId.ToString(),
            Guid guid => guid == Guid.Empty ? null : guid.ToString("D"),
            string text => text,
            _ => value.ToString(),
        };
}
