using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Logging;

namespace Cadence.Beacon.Portal;

/// <summary>
/// Sanitizes non-2xx responses and transport failures from the internal Beacon host so that
/// <c>Cadence.Beacon.Portal</c> never discloses raw stack traces, SQL errors, or internal implementation details
/// (<c>BEAC-NFR-714</c>).
/// </summary>
internal static class BeaconInternalErrorSanitizer
{
    public const string UpstreamUnavailableCode = "BEACON.UPSTREAM_UNAVAILABLE";
    public const string LivenessUnavailableCode = "BEACON.LIVENESS_UNAVAILABLE";

    private const int MaxErrorBodyChars = 64 * 1024;
    private const int MaxDetailLength = 512;
    private const int MaxTitleLength = 200;

    private static readonly HashSet<string> AllowedClientErrorExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "error",
        "code",
        "errors",
        "traceId",
        "retryAfter",
        "retry_after",
        "remaining_attempts",
        "remainingAttempts",
        "attempts_remaining",
        "attemptsRemaining",
        "cooldown_seconds",
        "cooldownSeconds",
        "locked_until",
        "lockedUntil",
        "next_allowed_at",
        "nextAllowedAt",
        "required_version",
        "requiredVersion",
        "current_version",
        "currentVersion",
        "comprehension_passed",
        "comprehensionPassed",
        "score",
        "minimum_required_score",
        "minimumRequiredScore",
        "remediation_required",
        "remediationRequired",
        "liveness_required",
        "livenessRequired",
    };

    private static readonly string[] ForbiddenInternalMarkers =
    [
        "   at ",
        "Exception:",
        "Npgsql",
        "PostgreSQL",
        "PostgresException",
        "System.Data",
        "Microsoft.EntityFrameworkCore",
        "SELECT ",
        "INSERT INTO ",
        "UPDATE ",
        "DELETE FROM ",
    ];

    public static async Task<IResult> SanitizeResponseAsync(
        HttpResponseMessage response,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        int statusCode = (int)response.StatusCode;
        string correlationId = Guid.NewGuid().ToString("N");

        string rawBody = await ReadBoundedStringAsync(response.Content, cancellationToken).ConfigureAwait(false);

        if (statusCode is >= 400 and <= 499)
        {
            return SanitizeClientError(statusCode, rawBody, correlationId);
        }

        if (statusCode >= 500)
        {
            logger.LogError(
                "Internal Beacon host returned HTTP {StatusCode} (correlationId={CorrelationId}).",
                statusCode,
                correlationId);

            if (statusCode == StatusCodes.Status503ServiceUnavailable
                && TryReadAllowlistedCode(rawBody, LivenessUnavailableCode))
            {
                return BuildStaticProblem(
                    StatusCodes.Status503ServiceUnavailable,
                    LivenessUnavailableCode,
                    "Biometric liveness verification is temporarily unavailable. Try again.",
                    LivenessUnavailableCode,
                    correlationId);
            }

            int mappedStatus = statusCode is StatusCodes.Status503ServiceUnavailable or StatusCodes.Status504GatewayTimeout
                ? StatusCodes.Status503ServiceUnavailable
                : StatusCodes.Status502BadGateway;

            return BuildStaticProblem(
                mappedStatus,
                UpstreamUnavailableCode,
                "The participant service encountered an upstream error. Try again later.",
                UpstreamUnavailableCode,
                correlationId);
        }

        // Unexpected 3xx (AllowAutoRedirect is false) or other non-2xx status.
        logger.LogWarning(
            "Internal Beacon host returned unexpected non-2xx HTTP {StatusCode} (correlationId={CorrelationId}).",
            statusCode,
            correlationId);

        return BuildStaticProblem(
            StatusCodes.Status502BadGateway,
            UpstreamUnavailableCode,
            "The participant service received an unexpected upstream response.",
            UpstreamUnavailableCode,
            correlationId);
    }

    public static IResult CreateTransportUnavailableResult(ILogger logger, Exception exception)
    {
        string correlationId = Guid.NewGuid().ToString("N");
        logger.LogError(
            exception,
            "Internal Beacon host transport failure (correlationId={CorrelationId}).",
            correlationId);

        return BuildStaticProblem(
            StatusCodes.Status503ServiceUnavailable,
            UpstreamUnavailableCode,
            "The participant service is temporarily unavailable. Try again later.",
            UpstreamUnavailableCode,
            correlationId);
    }

    private static IResult SanitizeClientError(int statusCode, string rawBody, string correlationId)
    {
        string defaultTitle = ReasonPhrases.GetReasonPhrase(statusCode);
        if (string.IsNullOrWhiteSpace(defaultTitle))
        {
            defaultTitle = "Request Error";
        }

        if (!string.IsNullOrWhiteSpace(rawBody))
        {
            try
            {
                using JsonDocument doc = JsonDocument.Parse(rawBody);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    var sanitized = new Dictionary<string, object?>(StringComparer.Ordinal)
                    {
                        ["status"] = statusCode,
                    };

                    if (TryGetSafeString(doc.RootElement, "type", MaxTitleLength, out string? type))
                    {
                        sanitized["type"] = type;
                    }

                    sanitized["title"] = TryGetSafeString(doc.RootElement, "title", MaxTitleLength, out string? title)
                        ? title
                        : defaultTitle;

                    if (TryGetSafeString(doc.RootElement, "detail", MaxDetailLength, out string? detail))
                    {
                        sanitized["detail"] = detail;
                    }

                    if (TryGetSafeString(doc.RootElement, "instance", MaxTitleLength, out string? instance))
                    {
                        sanitized["instance"] = instance;
                    }

                    foreach (JsonProperty property in doc.RootElement.EnumerateObject())
                    {
                        if (!AllowedClientErrorExtensions.Contains(property.Name))
                        {
                            continue;
                        }

                        object? safeValue = SanitizeExtensionValue(property.Value);
                        if (safeValue is not null)
                        {
                            sanitized[property.Name] = safeValue;
                        }
                    }

                    string json = JsonSerializer.Serialize(sanitized);
                    return Results.Content(json, "application/problem+json", Encoding.UTF8, statusCode);
                }
            }
            catch (JsonException)
            {
                // Fall through to generic sanitized client problem.
            }
        }

        return BuildStaticProblem(
            statusCode,
            defaultTitle,
            "The request could not be processed.",
            errorCode: null,
            correlationId);
    }

    private static IResult BuildStaticProblem(
        int statusCode,
        string title,
        string detail,
        string? errorCode,
        string correlationId)
    {
        var payload = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["title"] = title,
            ["status"] = statusCode,
            ["detail"] = detail,
            ["correlationId"] = correlationId,
        };
        if (!string.IsNullOrWhiteSpace(errorCode))
        {
            payload["error"] = errorCode;
        }

        string json = JsonSerializer.Serialize(payload);
        return Results.Content(json, "application/problem+json", Encoding.UTF8, statusCode);
    }

    private static bool TryReadAllowlistedCode(string rawBody, string expectedCode)
    {
        if (string.IsNullOrWhiteSpace(rawBody))
        {
            return false;
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(rawBody);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            foreach (string propertyName in (ReadOnlySpan<string>)["title", "error", "code"])
            {
                if (doc.RootElement.TryGetProperty(propertyName, out JsonElement element)
                    && element.ValueKind == JsonValueKind.String
                    && string.Equals(element.GetString()?.Trim(), expectedCode, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }
        catch (JsonException)
        {
            return false;
        }

        return false;
    }

    private static bool TryGetSafeString(JsonElement root, string name, int maxLength, out string? value)
    {
        value = null;
        if (!root.TryGetProperty(name, out JsonElement element) || element.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        string? candidate = element.GetString();
        if (string.IsNullOrWhiteSpace(candidate) || candidate.Length > maxLength || ContainsForbiddenMarker(candidate))
        {
            return false;
        }

        value = candidate.Trim();
        return true;
    }

    private static object? SanitizeExtensionValue(JsonElement element) =>
        element.ValueKind switch
        {
            JsonValueKind.String => element.GetString() is { Length: <= MaxDetailLength } s && !ContainsForbiddenMarker(s)
                ? s
                : null,
            JsonValueKind.Number => element.Clone(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Object => SanitizeValidationErrorsObject(element),
            _ => null,
        };

    private static Dictionary<string, string[]>? SanitizeValidationErrorsObject(JsonElement element)
    {
        var result = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (JsonProperty prop in element.EnumerateObject())
        {
            if (prop.Value.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            var messages = new List<string>();
            foreach (JsonElement item in prop.Value.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String
                    && item.GetString() is { Length: > 0 and <= MaxDetailLength } msg
                    && !ContainsForbiddenMarker(msg))
                {
                    messages.Add(msg);
                }
            }

            if (messages.Count > 0)
            {
                result[prop.Name] = [.. messages];
            }
        }

        return result.Count > 0 ? result : null;
    }

    private static bool ContainsForbiddenMarker(string text)
    {
        foreach (string marker in ForbiddenInternalMarkers)
        {
            if (text.Contains(marker, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static async Task<string> ReadBoundedStringAsync(HttpContent content, CancellationToken cancellationToken)
    {
        string raw = await content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        return raw.Length <= MaxErrorBodyChars ? raw : raw[..MaxErrorBodyChars];
    }
}
