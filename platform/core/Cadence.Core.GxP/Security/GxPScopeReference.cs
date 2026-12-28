using System;

namespace Cadence.Core.GxP.Security;

/// <summary>What a scope name in a request stands for.</summary>
public enum GxPScopeKind
{
    /// <summary>A generic scope key, which may name a study, a site or a study's site.</summary>
    Any = 0,

    /// <summary>A study, by identifier or study code.</summary>
    Study = 1,

    /// <summary>A site, by identifier or site code. A site can serve several studies.</summary>
    Site = 2,

    /// <summary>One study's use of a site, by study-site identifier. It implies the study.</summary>
    StudySite = 3,
}

/// <summary>One study or site that a request names.</summary>
/// <param name="Kind">What the name stands for.</param>
/// <param name="Value">The identifier or code, trimmed. Identifiers use the canonical hyphenated form.</param>
public readonly record struct GxPScopeReference(GxPScopeKind Kind, string Value)
{
    /// <summary>Creates a reference with a normalized value, or null when the value names nothing.</summary>
    /// <param name="kind">What the name stands for.</param>
    /// <param name="value">The identifier or code as the request carries it.</param>
    public static GxPScopeReference? Create(GxPScopeKind kind, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (!Guid.TryParse(value, out Guid id))
        {
            return new GxPScopeReference(kind, value.Trim());
        }

        return id == Guid.Empty ? null : new GxPScopeReference(kind, id.ToString("D"));
    }
}
