using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

using Cadence.Core.GxP.Security;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.UnitTests.Security;

/// <summary>Where a request can name a study or a site.</summary>
/// <param name="Source">Which part of the request carries the value.</param>
/// <param name="Name">The name the caller sends: a route or query name, or the JSON path in the body.</param>
/// <param name="IsStudy">True for a study or a scope key, false for a site.</param>
internal sealed record GuardedScopeSlot(GuardedScopeSource Source, string Name, bool IsStudy)
{
    /// <summary>True for a scope key, which can hold a study or a site.</summary>
    public bool IsGeneric => Name.Replace("_", string.Empty, StringComparison.Ordinal).EndsWith("scopeKey", StringComparison.OrdinalIgnoreCase);

    public override string ToString() => $"{Source}:{Name}";
}

internal enum GuardedScopeSource
{
    Route,
    Query,
    Body,
}

/// <summary>
/// One mapped route behind <c>RequireGxPCapability</c>, read from the handler's own signature: which places name a study
/// or site, and a request for it that binds. Tests use it to ask the same question of every product's real routes.
/// </summary>
internal sealed class GxPGuardedRoute
{
    private const int MaxBodyDepth = 4;

    private readonly RouteEndpoint _endpoint;
    private readonly JsonSerializerOptions _json;
    private readonly List<ParameterInfo> _queryParameters = [];
    private readonly Type? _bodyType;

    private GxPGuardedRoute(RouteEndpoint endpoint, string capability, JsonSerializerOptions json)
    {
        _endpoint = endpoint;
        _json = json;
        Capability = capability;
        Method = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods.FirstOrDefault() ?? HttpMethods.Get;

        var routeNames = endpoint.RoutePattern.Parameters.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (ParameterInfo parameter in endpoint.Metadata.GetMetadata<MethodInfo>()?.GetParameters() ?? [])
        {
            if (parameter.GetCustomAttributes().Any(a => a is IFromServiceMetadata or IFromHeaderMetadata)
                || routeNames.Contains(parameter.Name ?? string.Empty))
            {
                continue;
            }

            if (parameter.GetCustomAttributes().OfType<IFromBodyMetadata>().Any())
            {
                _bodyType = parameter.ParameterType;
            }
            else if (IsSimple(parameter.ParameterType))
            {
                _queryParameters.Add(parameter);
            }
            else if (endpoint.Metadata.GetMetadata<IAcceptsMetadata>()?.RequestType == parameter.ParameterType)
            {
                _bodyType = parameter.ParameterType;
            }
        }

        var slots = new List<GuardedScopeSlot>();
        foreach (string name in routeNames)
        {
            AddSlot(slots, GuardedScopeSource.Route, name, name);
        }

        foreach (ParameterInfo parameter in _queryParameters)
        {
            AddSlot(slots, GuardedScopeSource.Query, QueryName(parameter), QueryName(parameter));
        }

        if (_bodyType is not null)
        {
            CollectBodySlots(slots, _bodyType, string.Empty, 0);
        }

        Slots = slots;
    }

    public string Method { get; }

    public string Capability { get; }

    /// <summary>Every place this route's handler reads a study or a site from.</summary>
    public IReadOnlyList<GuardedScopeSlot> Slots { get; }

    public IEnumerable<GuardedScopeSlot> StudySlots => Slots.Where(static s => s.IsStudy);

    /// <summary>True when the handler acts on a named study: in the route, its query or the top level of its body.</summary>
    public bool NamesStudyDirectly => StudySlots.Any(static s => !s.Name.Contains('.', StringComparison.Ordinal));

    /// <summary>True when a later filter checks the caller against the study of the record the route names.</summary>
    public bool HasRecordCheck => _endpoint.Metadata.GetMetadata<GxPRecordScopeMetadata>() is not null;

    public string Pattern => "/" + (_endpoint.RoutePattern.RawText ?? string.Empty).Trim('/');

    /// <summary>The product segment of the path, such as <c>atlas</c>.</summary>
    public string Product => Pattern.Split('/', StringSplitOptions.RemoveEmptyEntries)[2];

    public override string ToString() => $"{Method} {Pattern}";

    /// <summary>Every guarded route the host maps, in a stable order.</summary>
    public static IReadOnlyList<GxPGuardedRoute> All(IEnumerable<RouteEndpoint> endpoints, IServiceProvider services)
    {
        JsonSerializerOptions json = services
            .GetRequiredService<Microsoft.Extensions.Options.IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions>>()
            .Value.SerializerOptions;
        return [.. endpoints
            .Select(e => (Endpoint: e, Guard: e.Metadata.GetMetadata<GxPCapabilityMetadata>()))
            .Where(static e => e.Guard is not null)
            .Select(e => new GxPGuardedRoute(e.Endpoint, e.Guard!.Capability, json))
            .OrderBy(static r => r.Pattern, StringComparer.Ordinal)
            .ThenBy(static r => r.Method, StringComparer.Ordinal)];
    }

    /// <summary>
    /// A request that binds, with each slot filled by <paramref name="valueFor"/> (null leaves an optional one out), plus
    /// any <paramref name="extraQuery"/> the handler does not read.
    /// </summary>
    public HttpRequestMessage Build(Func<GuardedScopeSlot, Guid?> valueFor, params (string Name, string Value)[] extraQuery)
    {
        string path = "/" + string.Join('/', _endpoint.RoutePattern.PathSegments.Select(s => string.Concat(s.Parts.Select(p => Fill(p, valueFor)))));
        var query = new List<string>();
        foreach (ParameterInfo parameter in _queryParameters)
        {
            string name = QueryName(parameter);
            string? value = IsOptional(parameter) ? null : SampleText(parameter.ParameterType);
            if (SlotAt(GuardedScopeSource.Query, name) is { } slot)
            {
                value = valueFor(slot)?.ToString("D");
            }

            if (value is not null)
            {
                query.Add($"{name}={Uri.EscapeDataString(value)}");
            }
        }

        query.AddRange(extraQuery.Select(static q => $"{q.Name}={Uri.EscapeDataString(q.Value)}"));
        var request = new HttpRequestMessage(new HttpMethod(Method), query.Count == 0 ? path : $"{path}?{string.Join('&', query)}");
        if (_bodyType is not null)
        {
            string json = BodyNode(_bodyType, string.Empty, 0, valueFor)?.ToJsonString() ?? "{}";
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }

        return request;
    }

    private static void AddSlot(List<GuardedScopeSlot> slots, GuardedScopeSource source, string name, string leaf)
    {
        switch (leaf.Replace("_", string.Empty, StringComparison.Ordinal).ToUpperInvariant())
        {
            case "STUDYKEY" or "STUDYID" or "STUDYCODE" or "SCOPEKEY":
                slots.Add(new GuardedScopeSlot(source, name, IsStudy: true));
                break;
            case "SITEKEY" or "SITEID" or "SITECODE" or "STUDYSITEID":
                slots.Add(new GuardedScopeSlot(source, name, IsStudy: false));
                break;
        }
    }

    private static string QueryName(ParameterInfo parameter) =>
        parameter.GetCustomAttributes().OfType<IFromQueryMetadata>().FirstOrDefault()?.Name ?? parameter.Name!;

    private static bool IsOptional(ParameterInfo parameter) =>
        parameter.HasDefaultValue
        || Nullable.GetUnderlyingType(parameter.ParameterType) is not null
        || new NullabilityInfoContext().Create(parameter).WriteState == NullabilityState.Nullable;

    private static bool IsSimple(Type type)
    {
        Type actual = Nullable.GetUnderlyingType(type) ?? type;
        return actual != typeof(System.Threading.CancellationToken)
            && (actual.IsPrimitive || actual.IsEnum || actual == typeof(string) || actual == typeof(Guid) || actual == typeof(decimal)
                || actual == typeof(DateTimeOffset) || actual == typeof(DateTime) || actual == typeof(DateOnly));
    }

    private string Fill(RoutePatternPart part, Func<GuardedScopeSlot, Guid?> valueFor) => part switch
    {
        RoutePatternLiteralPart literal => literal.Content,
        RoutePatternSeparatorPart separator => separator.Content,
        RoutePatternParameterPart parameter =>
            ((SlotAt(GuardedScopeSource.Route, parameter.Name) is { } slot ? valueFor(slot) : null) ?? Guid.NewGuid()).ToString("D"),
        _ => string.Empty,
    };

    private static object Sample(Type type)
    {
        if (type.IsEnum)
        {
            return Enum.GetValues(type).GetValue(0)!;
        }

        return Type.GetTypeCode(type) switch
        {
            TypeCode.String => "sweep",
            TypeCode.Boolean => false,
            TypeCode.DateTime => new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc),
            TypeCode.Object when type == typeof(DateTimeOffset) => new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero),
            TypeCode.Object when type == typeof(DateOnly) => new DateOnly(2026, 12, 1),
            TypeCode.Object => Guid.NewGuid(),
            _ => Convert.ChangeType(1, type, CultureInfo.InvariantCulture),
        };
    }

    private static string SampleText(Type type) => Sample(Nullable.GetUnderlyingType(type) ?? type) switch
    {
        DateTime time => time.ToString("O", CultureInfo.InvariantCulture),
        DateTimeOffset time => time.ToString("O", CultureInfo.InvariantCulture),
        IFormattable value => value.ToString(null, CultureInfo.InvariantCulture),
        object value => value.ToString()!,
    };

    private GuardedScopeSlot? SlotAt(GuardedScopeSource source, string name) =>
        Slots.FirstOrDefault(s => s.Source == source && s.Name == name);

    private void CollectBodySlots(List<GuardedScopeSlot> slots, Type type, string path, int depth)
    {
        foreach ((PropertyInfo property, string name) in BodyProperties(type))
        {
            string child = path.Length == 0 ? name : $"{path}.{name}";
            Type actual = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            AddSlot(slots, GuardedScopeSource.Body, child, property.Name);
            Type? nested = ItemType(actual) ?? actual;
            if (depth < MaxBodyDepth && IsContract(nested))
            {
                CollectBodySlots(slots, nested, child, depth + 1);
            }
        }
    }

    private JsonNode? BodyNode(Type type, string path, int depth, Func<GuardedScopeSlot, Guid?> valueFor)
    {
        var body = new JsonObject();
        foreach ((PropertyInfo property, string name) in BodyProperties(type))
        {
            string child = path.Length == 0 ? name : $"{path}.{name}";
            if (SlotAt(GuardedScopeSource.Body, child) is { } slot)
            {
                body[name] = valueFor(slot)?.ToString("D");
                continue;
            }

            body[name] = ValueNode(property, child, depth, valueFor);
        }

        return body;
    }

    private JsonNode? ValueNode(PropertyInfo property, string path, int depth, Func<GuardedScopeSlot, Guid?> valueFor)
    {
        Type actual = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
        if (ItemType(actual) is { } item)
        {
            return IsContract(item) && depth < MaxBodyDepth ? new JsonArray(BodyNode(item, path, depth + 1, valueFor)) : new JsonArray();
        }

        if (IsContract(actual))
        {
            return depth < MaxBodyDepth ? BodyNode(actual, path, depth + 1, valueFor) : null;
        }

        if (new NullabilityInfoContext().Create(property).ReadState == NullabilityState.Nullable)
        {
            return null;
        }

        if (actual == typeof(JsonElement) || IsDictionary(actual))
        {
            return new JsonObject();
        }

        object sample = Sample(actual);
        return sample is Guid id ? id.ToString("D") : JsonSerializer.SerializeToNode(sample, sample.GetType(), _json);
    }

    private static bool IsDictionary(Type type) => type.Name.Contains("Dictionary", StringComparison.Ordinal);

    private static bool IsContract(Type type) =>
        !type.IsValueType && type != typeof(string) && !typeof(IEnumerable).IsAssignableFrom(type)
        && type.Namespace?.StartsWith("Cadence.", StringComparison.Ordinal) == true;

    private static Type? ItemType(Type type)
    {
        if (type == typeof(string) || IsDictionary(type) || !typeof(IEnumerable).IsAssignableFrom(type))
        {
            return null;
        }

        return type.IsArray ? type.GetElementType() : type.GetGenericArguments().FirstOrDefault();
    }

    private IEnumerable<(PropertyInfo Property, string Name)> BodyProperties(Type type) =>
        type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(static p => p.GetIndexParameters().Length == 0
                && p.GetMethod is not null
                && p.SetMethod is not null
                && p.GetCustomAttribute<JsonIgnoreAttribute>() is not { Condition: JsonIgnoreCondition.Always })
            .Select(p => (p, p.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name
                ?? _json.PropertyNamingPolicy?.ConvertName(p.Name)
                ?? p.Name));
}
