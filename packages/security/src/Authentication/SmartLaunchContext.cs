using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Cadence.Security.Authentication;

/// <summary>
/// HMAC-signed SMART on FHIR launch and session posture claims forwarded by the API gateway alongside OIDC
/// identity headers (CORE-FEAT-731, PLAT-FEAT-701).
/// @req:PRD-SYS-053
/// </summary>
public sealed record SmartLaunchContext(
    string? Issuer = null,
    string? ClientId = null,
    IReadOnlyList<string>? Scopes = null,
    string? PatientId = null,
    DateTimeOffset? AuthenticatedAt = null,
    IReadOnlyList<string>? Amr = null,
    string? SessionId = null,
    DateTimeOffset? AuthorityCheckedAt = null)
{
    private static readonly HashSet<string> MfaMethods = new(StringComparer.OrdinalIgnoreCase)
    {
        "mfa",
        "otp",
        "totp",
        "hwk",
        "webauthn",
        "fido",
        "u2f",
        "sms",
    };

    /// <summary>True when no SMART launch or session claim is populated.</summary>
    public bool IsEmpty =>
        string.IsNullOrWhiteSpace(Issuer)
        && string.IsNullOrWhiteSpace(ClientId)
        && (Scopes is null || Scopes.Count == 0)
        && string.IsNullOrWhiteSpace(PatientId)
        && AuthenticatedAt is null
        && (Amr is null || Amr.Count == 0)
        && string.IsNullOrWhiteSpace(SessionId)
        && AuthorityCheckedAt is null;

    /// <summary>True when the caller carries a SMART on FHIR patient launch context or SMART clinical scopes.</summary>
    public bool HasDelegatedSmartContext =>
        !string.IsNullOrWhiteSpace(PatientId)
        || (Scopes is { Count: > 0 } && Scopes.Any(IsSmartClinicalScope));

    /// <summary>True when the caller carries any <c>patient/*</c> SMART scope, requiring a bound patient launch context.</summary>
    public bool RequiresPatientBinding =>
        Scopes is { Count: > 0 }
        && Scopes.Any(static s => s.StartsWith("patient/", StringComparison.OrdinalIgnoreCase));

    /// <summary>True when the launch context is bound to a specific patient/subject identifier.</summary>
    public bool IsPatientBound => !string.IsNullOrWhiteSpace(PatientId);

    /// <summary>True when <paramref name="subjectId"/> or <paramref name="subjectPseudonym"/> matches the bound patient.</summary>
    public bool MatchesPatient(string? subjectId, string? subjectPseudonym = null)
    {
        if (string.IsNullOrWhiteSpace(PatientId))
        {
            return false;
        }

        string bound = PatientId.Trim();
        if (!string.IsNullOrWhiteSpace(subjectId)
            && string.Equals(subjectId.Trim(), bound, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return !string.IsNullOrWhiteSpace(subjectPseudonym)
            && string.Equals(subjectPseudonym.Trim(), bound, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// True when the caller's SMART scopes grant <paramref name="action"/> (<c>"read"</c> or <c>"write"</c>)
    /// on <paramref name="resourceType"/> (for example <c>"Observation"</c>), supporting both SMART v1 and v2 syntax.
    /// </summary>
    public bool HasSmartScope(string resourceType, string action)
    {
        if (Scopes is null || Scopes.Count == 0 || string.IsNullOrWhiteSpace(resourceType) || string.IsNullOrWhiteSpace(action))
        {
            return false;
        }

        bool needRead = string.Equals(action, "read", StringComparison.OrdinalIgnoreCase);
        bool needWrite = string.Equals(action, "write", StringComparison.OrdinalIgnoreCase);

        foreach (string raw in Scopes)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            string scope = raw.Trim();
            int slash = scope.IndexOf('/', StringComparison.Ordinal);
            if (slash <= 0 || slash == scope.Length - 1)
            {
                continue;
            }

            string category = scope[..slash];
            if (!string.Equals(category, "patient", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(category, "user", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(category, "system", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string remainder = scope[(slash + 1)..];
            int dot = remainder.IndexOf('.', StringComparison.Ordinal);
            if (dot <= 0 || dot == remainder.Length - 1)
            {
                continue;
            }

            string resource = remainder[..dot];
            string permission = remainder[(dot + 1)..];

            if (!string.Equals(resource, "*", StringComparison.Ordinal)
                && !string.Equals(resource, resourceType, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (string.Equals(permission, "*", StringComparison.Ordinal))
            {
                return true;
            }

            // SMART v1 explicit permission tokens ('read' / 'write').
            if (string.Equals(permission, "read", StringComparison.OrdinalIgnoreCase))
            {
                if (needRead)
                {
                    return true;
                }

                continue;
            }

            if (string.Equals(permission, "write", StringComparison.OrdinalIgnoreCase))
            {
                if (needWrite)
                {
                    return true;
                }

                continue;
            }

            // SMART v2 granular permission letters (subset of c, r, u, d, s).
            if (!IsSmartV2PermissionSet(permission))
            {
                continue;
            }

            if (needRead && (permission.Contains('r', StringComparison.OrdinalIgnoreCase)
                || permission.Contains('s', StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            if (needWrite && (permission.Contains('c', StringComparison.OrdinalIgnoreCase)
                || permission.Contains('u', StringComparison.OrdinalIgnoreCase)
                || permission.Contains('d', StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>True when <see cref="Amr"/> demonstrates multi-factor authentication.</summary>
    public bool HasMfa()
    {
        if (Amr is null || Amr.Count == 0)
        {
            return false;
        }

        return Amr.Any(static method => MfaMethods.Contains(method.Trim()));
    }

    /// <summary>
    /// Maximum tolerated negative age (when a downstream host clock trails the Kernel clock slightly due to NTP skew)
    /// while still enforcing the strict upper freshness ceiling.
    /// </summary>
    public static readonly TimeSpan MaxFutureClockSkew = TimeSpan.FromMilliseconds(250);

    /// <summary>True when <see cref="AuthorityCheckedAt"/> is present and within <paramref name="maxAge"/> of <paramref name="now"/>.</summary>
    public bool IsAuthorityFresh(DateTimeOffset now, TimeSpan maxAge)
    {
        if (AuthorityCheckedAt is not { } checkedAt)
        {
            return false;
        }

        var age = now - checkedAt;
        return age >= -MaxFutureClockSkew && age <= maxAge;
    }

    /// <summary>Returns the canonical space-delimited SMART scope header value, or <c>null</c> when empty.</summary>
    public static string? FormatScopes(IReadOnlyList<string>? scopes)
    {
        if (scopes is null || scopes.Count == 0)
        {
            return null;
        }

        var normalized = scopes
            .Where(static s => !string.IsNullOrWhiteSpace(s))
            .SelectMany(static s => s.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(static s => s, StringComparer.Ordinal)
            .ToArray();

        return normalized.Length == 0 ? null : string.Join(' ', normalized);
    }

    /// <summary>Parses a space-delimited SMART scope header value into normalized scope tokens.</summary>
    public static IReadOnlyList<string> ParseScopes(string? raw) =>
        string.IsNullOrWhiteSpace(raw)
            ? []
            : raw.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.Ordinal)
                .ToArray();

    /// <summary>Returns the canonical comma-delimited AMR header value, or <c>null</c> when empty.</summary>
    public static string? FormatAmr(IReadOnlyList<string>? amr)
    {
        if (amr is null || amr.Count == 0)
        {
            return null;
        }

        var normalized = amr
            .Where(static m => !string.IsNullOrWhiteSpace(m))
            .Select(static m => m.Trim().ToLowerInvariant())
            .Distinct(StringComparer.Ordinal)
            .OrderBy(static m => m, StringComparer.Ordinal)
            .ToArray();

        return normalized.Length == 0 ? null : string.Join(',', normalized);
    }

    /// <summary>Parses a comma-delimited AMR header value.</summary>
    public static IReadOnlyList<string> ParseAmr(string? raw) =>
        string.IsNullOrWhiteSpace(raw)
            ? []
            : raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

    /// <summary>Formats a UTC timestamp in ISO-8601 round-trip format, or <c>null</c> when absent.</summary>
    public static string? FormatTimestamp(DateTimeOffset? value) =>
        value?.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture);

    /// <summary>Parses an ISO-8601 UTC timestamp header value.</summary>
    public static bool TryParseTimestamp(string? raw, out DateTimeOffset? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return true;
        }

        if (DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed))
        {
            value = parsed.ToUniversalTime();
            return true;
        }

        return false;
    }

    private static bool IsSmartV2PermissionSet(string permission)
    {
        if (string.IsNullOrWhiteSpace(permission) || permission.Length > 5)
        {
            return false;
        }

        foreach (char c in permission)
        {
            if (c is not ('c' or 'C' or 'r' or 'R' or 'u' or 'U' or 'd' or 'D' or 's' or 'S'))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsSmartClinicalScope(string scope) =>
        !string.IsNullOrWhiteSpace(scope)
        && (scope.StartsWith("patient/", StringComparison.OrdinalIgnoreCase)
            || scope.StartsWith("user/", StringComparison.OrdinalIgnoreCase)
            || scope.StartsWith("system/", StringComparison.OrdinalIgnoreCase)
            || string.Equals(scope, "launch", StringComparison.OrdinalIgnoreCase)
            || string.Equals(scope, "launch/patient", StringComparison.OrdinalIgnoreCase));
}
