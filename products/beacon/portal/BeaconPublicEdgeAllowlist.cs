using System;
using System.Collections.Generic;
using System.Linq;

using Microsoft.AspNetCore.Http;

namespace Cadence.Beacon.Portal;

/// <summary>Outcome of evaluating a request against the declarative Beacon public edge crossing allowlist.</summary>
internal enum BeaconEdgeAllowlistOutcome
{
    /// <summary>Route is an explicitly declared anonymous public health/status probe.</summary>
    AllowedPublicHealth,

    /// <summary>Route and HTTP method are explicitly declared on the participant public edge.</summary>
    AllowedParticipant,

    /// <summary>Route path is declared, but the HTTP method is not permitted on this edge.</summary>
    MethodNotAllowed,

    /// <summary>Route path is not declared on the Beacon public edge.</summary>
    NotFound,
}

/// <summary>Decision returned by <see cref="BeaconPublicEdgeAllowlist.Evaluate"/>.</summary>
internal readonly record struct BeaconEdgeAllowlistDecision(
    BeaconEdgeAllowlistOutcome Outcome,
    string? AllowHeaderValue = null);

/// <summary>
/// Declarative public edge crossing allowlist for <c>Cadence.Beacon.Portal</c> (<c>PLAT-NFR-701</c>, ASVS 5.0.0 V4/V8).
/// Only explicitly declared public health probes, the participant step-up signature verification route, and the
/// 13 supported participant BFF routes are permitted to cross the public edge; all other subpaths or methods fail closed.
/// </summary>
internal static class BeaconPublicEdgeAllowlist
{
    private const string ParticipantStudyPrefix = "/api/v1/participant/studies/";

    private static readonly IReadOnlyDictionary<string, string[]> PublicHealthRoutes =
        new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["/healthz/live"] = [HttpMethods.Get],
            ["/healthz/ready"] = [HttpMethods.Get],
            ["/status"] = [HttpMethods.Get],
        };

    private static readonly IReadOnlyDictionary<string, string[]> ExactParticipantRoutes =
        new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["/api/v1/participant/context"] = [HttpMethods.Get],
            [ParticipantSignatureVerificationEndpoints.Path] = [HttpMethods.Post],
        };

    private static readonly IReadOnlyDictionary<string, string[]> StudyScopedParticipantSuffixes =
        new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["/eligibility"] = [HttpMethods.Get],
            ["/consent/template"] = [HttpMethods.Get],
            ["/consent/comprehension-attempts"] = [HttpMethods.Post],
            ["/consent/comprehension"] = [HttpMethods.Post],
            ["/consent/liveness"] = [HttpMethods.Post],
            ["/consent/liveness/coordinator-fallback/claim"] = [HttpMethods.Post],
            ["/consent"] = [HttpMethods.Post],
            ["/consent/withdraw"] = [HttpMethods.Post],
            ["/offline-submissions"] = [HttpMethods.Get, HttpMethods.Post],
            ["/epro/submissions"] = [HttpMethods.Get, HttpMethods.Post],
        };

    /// <summary>Returns true if <paramref name="path"/> is one of the declared public health/status probes.</summary>
    internal static bool IsPublicHealthPath(string path)
    {
        if (!TryNormalizePath(path, out string normalized))
        {
            return false;
        }

        return PublicHealthRoutes.ContainsKey(normalized);
    }

    /// <summary>Evaluates <paramref name="path"/> and <paramref name="method"/> against the declarative allowlist.</summary>
    internal static BeaconEdgeAllowlistDecision Evaluate(string path, string method)
    {
        if (!TryNormalizePath(path, out string normalized))
        {
            return new BeaconEdgeAllowlistDecision(BeaconEdgeAllowlistOutcome.NotFound);
        }

        if (PublicHealthRoutes.TryGetValue(normalized, out string[]? healthMethods))
        {
            return EvaluateMethods(healthMethods, method, BeaconEdgeAllowlistOutcome.AllowedPublicHealth);
        }

        if (ExactParticipantRoutes.TryGetValue(normalized, out string[]? exactMethods))
        {
            return EvaluateMethods(exactMethods, method, BeaconEdgeAllowlistOutcome.AllowedParticipant);
        }

        if (normalized.StartsWith(ParticipantStudyPrefix, StringComparison.OrdinalIgnoreCase))
        {
            ReadOnlySpan<char> remainder = normalized.AsSpan(ParticipantStudyPrefix.Length);
            int slashIndex = remainder.IndexOf('/');
            if (slashIndex <= 0)
            {
                return new BeaconEdgeAllowlistDecision(BeaconEdgeAllowlistOutcome.NotFound);
            }

            ReadOnlySpan<char> studyKeySegment = remainder[..slashIndex];
            if (!Guid.TryParse(studyKeySegment, out Guid studyKey) || studyKey == Guid.Empty)
            {
                return new BeaconEdgeAllowlistDecision(BeaconEdgeAllowlistOutcome.NotFound);
            }

            string suffix = remainder[slashIndex..].ToString();
            if (StudyScopedParticipantSuffixes.TryGetValue(suffix, out string[]? studyMethods))
            {
                return EvaluateMethods(studyMethods, method, BeaconEdgeAllowlistOutcome.AllowedParticipant);
            }
        }

        return new BeaconEdgeAllowlistDecision(BeaconEdgeAllowlistOutcome.NotFound);
    }

    private static BeaconEdgeAllowlistDecision EvaluateMethods(
        string[] allowedMethods,
        string method,
        BeaconEdgeAllowlistOutcome allowedOutcome)
    {
        if (allowedMethods.Any(m => string.Equals(m, method, StringComparison.OrdinalIgnoreCase)))
        {
            return new BeaconEdgeAllowlistDecision(allowedOutcome);
        }

        return new BeaconEdgeAllowlistDecision(
            BeaconEdgeAllowlistOutcome.MethodNotAllowed,
            string.Join(", ", allowedMethods));
    }

    private static bool TryNormalizePath(string? path, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(path)
            || path.Contains("..", StringComparison.Ordinal)
            || path.Contains("//", StringComparison.Ordinal)
            || path.Contains('\\', StringComparison.Ordinal))
        {
            return false;
        }

        normalized = path.Length > 1 && path.EndsWith('/') ? path[..^1] : path;
        return true;
    }
}
