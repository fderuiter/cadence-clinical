using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

using Cadence.Core.GxP.Identity;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Core.GxP.Security;

/// <summary>The studies and sites one request names.</summary>
/// <param name="Bound">
/// Those the handler itself acts on: in the route, in a query parameter it declares, or at the top level of the body.
/// </param>
/// <param name="All">
/// Every one named anywhere, including where the handler never looks and inside nested body entries. The extra names can
/// narrow what the caller needs but never supply it.
/// </param>
public sealed record GxPRequestScopes(IReadOnlyList<GxPScopeReference> Bound, IReadOnlyList<GxPScopeReference> All);

/// <summary>
/// Finds the studies and sites a Minimal API request names in its route, query and body, so that
/// <see cref="IGxPAuthorityEvaluator"/> can decide on all of them together. Built once per route from the handler's
/// signature.
/// </summary>
public sealed class GxPCapabilityScopeResolver
{
    private static readonly Dictionary<string, GxPScopeKind> RouteAndQueryNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["scopeKey"] = GxPScopeKind.Any,
        ["scope_key"] = GxPScopeKind.Any,
        ["siteKey"] = GxPScopeKind.Site,
        ["site_key"] = GxPScopeKind.Site,
        ["siteId"] = GxPScopeKind.Site,
        ["site_id"] = GxPScopeKind.Site,
        ["siteCode"] = GxPScopeKind.Site,
        ["site_code"] = GxPScopeKind.Site,
        ["studyKey"] = GxPScopeKind.Study,
        ["study_key"] = GxPScopeKind.Study,
        ["studyId"] = GxPScopeKind.Study,
        ["study_id"] = GxPScopeKind.Study,
        ["studyCode"] = GxPScopeKind.Study,
        ["study_code"] = GxPScopeKind.Study,
        ["studySiteId"] = GxPScopeKind.StudySite,
        ["study_site_id"] = GxPScopeKind.StudySite,
    };

    private static readonly Dictionary<string, GxPScopeKind> PayloadNames = new(StringComparer.Ordinal)
    {
        ["ScopeKey"] = GxPScopeKind.Any,
        ["SiteKey"] = GxPScopeKind.Site,
        ["SiteId"] = GxPScopeKind.Site,
        ["SiteCode"] = GxPScopeKind.Site,
        ["StudyKey"] = GxPScopeKind.Study,
        ["StudyId"] = GxPScopeKind.Study,
        ["StudyCode"] = GxPScopeKind.Study,
        ["StudySiteId"] = GxPScopeKind.StudySite,
    };

    private static readonly ConcurrentDictionary<Type, PayloadShape> Shapes = new();

    private readonly HashSet<string> _declaredQueryNames = new(StringComparer.OrdinalIgnoreCase);
    private readonly int _bodyIndex = -1;

    /// <summary>Reads which scope names the handler binds from its signature.</summary>
    /// <param name="handler">The route handler's method.</param>
    /// <param name="services">Tells injected services from an inferred request body.</param>
    public GxPCapabilityScopeResolver(MethodInfo handler, IServiceProviderIsService? services = null)
    {
        ArgumentNullException.ThrowIfNull(handler);
        ParameterInfo[] parameters = handler.GetParameters();
        for (int index = 0; index < parameters.Length; index++)
        {
            ParameterInfo parameter = parameters[index];
            object[] sources = parameter.GetCustomAttributes(inherit: true);
            if (sources.OfType<AsParametersAttribute>().Any())
            {
                _declaredQueryNames.UnionWith(parameter.ParameterType.GetProperties().Select(static p => QueryName(p, p.Name)));
            }
            else if (sources.OfType<IFromBodyMetadata>().Any())
            {
                _bodyIndex = index;
            }
            else if (!sources.Any(static s => s is IFromServiceMetadata or IFromHeaderMetadata or IFromRouteMetadata or IFromFormMetadata))
            {
                _declaredQueryNames.Add(QueryName(parameter, parameter.Name));
                if (_bodyIndex < 0 && IsPayload(parameter.ParameterType) && services?.IsService(parameter.ParameterType) != true)
                {
                    _bodyIndex = index;
                }
            }
        }
    }

    /// <summary>Collects every study and site <paramref name="context"/> names.</summary>
    /// <param name="context">The endpoint filter invocation context.</param>
    public GxPRequestScopes Resolve(EndpointFilterInvocationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var bound = new List<GxPScopeReference>();
        var all = new List<GxPScopeReference>();

        void Add(GxPScopeKind kind, string? value, bool handlerReads)
        {
            if (GxPScopeReference.Create(kind, value) is { } reference)
            {
                AddOnce(all, reference);
                if (handlerReads)
                {
                    AddOnce(bound, reference);
                }
            }
        }

        HttpRequest request = context.HttpContext.Request;
        foreach ((string name, GxPScopeKind kind) in RouteAndQueryNames)
        {
            if (request.RouteValues.TryGetValue(name, out object? routeValue))
            {
                Add(kind, routeValue?.ToString(), handlerReads: true);
            }

            foreach (string? queryValue in request.Query[name])
            {
                Add(kind, queryValue, _declaredQueryNames.Contains(name));
            }
        }

        for (int index = 0; index < context.Arguments.Count; index++)
        {
            switch (context.Arguments[index])
            {
                case ClinicalStudyId study:
                    Add(GxPScopeKind.Study, study.ToString(), handlerReads: true);
                    break;
                case ClinicalSiteId site:
                    Add(GxPScopeKind.Site, site.ToString(), handlerReads: true);
                    break;
                case { } body when index == _bodyIndex:
                    AddPayload(body, isTopLevel: true, Add);
                    break;
            }
        }

        return new GxPRequestScopes(WithoutRepeats(bound), WithoutRepeats(all));
    }

    /// <summary>
    /// Drops a generic scope key that repeats a study or site the request also names as such, because the named one says
    /// what the value is.
    /// </summary>
    private static List<GxPScopeReference> WithoutRepeats(List<GxPScopeReference> references) =>
        [.. references.Where(r => r.Kind != GxPScopeKind.Any
            || !references.Exists(n => n.Kind != GxPScopeKind.Any && string.Equals(n.Value, r.Value, StringComparison.OrdinalIgnoreCase)))];

    private static void AddOnce(List<GxPScopeReference> references, GxPScopeReference reference)
    {
        if (!references.Exists(r => r.Kind == reference.Kind && string.Equals(r.Value, reference.Value, StringComparison.OrdinalIgnoreCase)))
        {
            references.Add(reference);
        }
    }

    private static string QueryName(ICustomAttributeProvider member, string? declaredName) =>
        member.GetCustomAttributes(inherit: true).OfType<IFromQueryMetadata>().FirstOrDefault()?.Name ?? declaredName ?? string.Empty;

    private static void AddPayload(object payload, bool isTopLevel, Action<GxPScopeKind, string?, bool> add)
    {
        if (payload is IEnumerable items and not string)
        {
            foreach (object? item in items)
            {
                if (item is not null && IsPayload(item.GetType()))
                {
                    AddPayload(item, isTopLevel: false, add);
                }
            }

            return;
        }

        PayloadShape shape = Shapes.GetOrAdd(payload.GetType(), PayloadShape.Of);
        foreach ((PropertyInfo property, GxPScopeKind kind) in shape.Scopes)
        {
            add(kind, property.GetValue(payload)?.ToString(), isTopLevel);
        }

        foreach (PropertyInfo property in shape.Nested)
        {
            if (property.GetValue(payload) is { } nested)
            {
                AddPayload(nested, isTopLevel: false, add);
            }
        }
    }

    /// <summary>True for a request contract or a list of them, and false for framework, scalar and identifier types.</summary>
    private static bool IsPayload(Type type)
    {
        if (type.IsValueType || type.IsInterface && !typeof(IEnumerable).IsAssignableFrom(type) || type == typeof(string))
        {
            return false;
        }

        if (typeof(IEnumerable).IsAssignableFrom(type))
        {
            Type? item = type.IsArray ? type.GetElementType() : type.GetGenericArguments().FirstOrDefault();
            return item is not null && IsPayload(item);
        }

        return type.Namespace is not { } name
            || !(name.StartsWith("System", StringComparison.Ordinal) || name.StartsWith("Microsoft.", StringComparison.Ordinal));
    }

    private sealed record PayloadShape(
        IReadOnlyList<(PropertyInfo Property, GxPScopeKind Kind)> Scopes,
        IReadOnlyList<PropertyInfo> Nested)
    {
        public static PayloadShape Of(Type type)
        {
            PropertyInfo[] readable = [.. type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(static p => p.CanRead && p.GetIndexParameters().Length == 0)];
            return new PayloadShape(
                [.. readable.Where(static p => PayloadNames.ContainsKey(p.Name)).Select(static p => (p, PayloadNames[p.Name]))],
                [.. readable.Where(static p => IsPayload(p.PropertyType))]);
        }
    }
}
