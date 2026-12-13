using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Cadence.Telemetry;

/// <summary>Outbound operational alert payload submitted for allowlist redaction prior to on-call dispatch (<c>CORE-FEAT-758</c>).</summary>
/// <param name="AlertId">Unique alert identifier.</param>
/// <param name="CorrelationId">Privacy-safe correlation identifier linking the alert to operational telemetry.</param>
/// <param name="ServiceName">Logical host or service name emitting the alert.</param>
/// <param name="OperationFamily">Affected operation family name.</param>
/// <param name="Severity">Operational severity level.</param>
/// <param name="Category">Structured alert category.</param>
/// <param name="Summary">Operational alert summary to be scrubbed of secrets, tokens, and PHI/PII.</param>
/// <param name="OccurredAtUtc">UTC timestamp when the alert condition occurred.</param>
/// <param name="Attributes">Optional candidate metadata attributes filtered strictly against the safe allowlist.</param>
public sealed record AlertPayloadInput(
    string AlertId,
    string CorrelationId,
    string ServiceName,
    string OperationFamily,
    string Severity,
    string Category,
    string Summary,
    DateTimeOffset OccurredAtUtc,
    IReadOnlyDictionary<string, string?>? Attributes = null);

/// <summary>Allowlist-redacted operational alert payload safe for dispatch to approved on-call destinations.</summary>
/// <param name="AlertId">Unique alert identifier.</param>
/// <param name="CorrelationId">Privacy-safe correlation identifier.</param>
/// <param name="ServiceName">Logical host or service name.</param>
/// <param name="OperationFamily">Affected operation family name.</param>
/// <param name="Severity">Operational severity level.</param>
/// <param name="Category">Structured alert category.</param>
/// <param name="SafeSummary">Scrubbed summary with any secret, token, or PHI/PII pattern redacted.</param>
/// <param name="OccurredAtUtc">UTC timestamp when the alert condition occurred.</param>
/// <param name="SafeAttributes">Allowlisted non-sensitive attributes with values scrubbed.</param>
/// <param name="StrippedAttributeCount">Count of non-allowlisted attributes stripped before dispatch.</param>
public sealed record RedactedAlertPayload(
    string AlertId,
    string CorrelationId,
    string ServiceName,
    string OperationFamily,
    string Severity,
    string Category,
    string SafeSummary,
    DateTimeOffset OccurredAtUtc,
    IReadOnlyDictionary<string, string> SafeAttributes,
    int StrippedAttributeCount);

/// <summary>
/// Redacts outbound on-call alert payloads using an explicit allowlist of non-sensitive fields and pattern scrubbers
/// so clinical record content, PHI/PII, tokens, and secrets never leave the trust boundary (<c>CORE-FEAT-758</c>).
/// </summary>
public interface IAlertPayloadRedactor
{
    /// <summary>Produces a safe, allowlist-redacted alert payload for on-call dispatch.</summary>
    RedactedAlertPayload Redact(AlertPayloadInput input);
}

/// <summary>Default strict allowlist implementation of <see cref="IAlertPayloadRedactor"/>.</summary>
public sealed partial class AllowlistAlertPayloadRedactor : IAlertPayloadRedactor
{
    private const string RedactedMarker = "[REDACTED]";
    private const int MaxSummaryLength = 512;
    private const int MaxAttributeValueLength = 128;

    private static readonly HashSet<string> AllowedAttributeKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "environment",
        "host_name",
        "operation_family",
        "release_tag",
        "config_revision_id",
        "correlation_id",
        "error_code",
        "http_status",
        "dependency_name",
        "region",
        "replica_id",
        "severity",
        "category",
    };

    /// <summary>Shared singleton instance.</summary>
    public static AllowlistAlertPayloadRedactor Instance { get; } = new();

    /// <inheritdoc />
    public RedactedAlertPayload Redact(AlertPayloadInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var safeAttributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        int strippedCount = 0;

        if (input.Attributes is not null)
        {
            foreach (var pair in input.Attributes)
            {
                if (!AllowedAttributeKeys.Contains(pair.Key))
                {
                    strippedCount++;
                    continue;
                }

                if (string.IsNullOrWhiteSpace(pair.Value))
                {
                    continue;
                }

                string scrubbed = ScrubSensitivePatterns(pair.Value.Trim());
                if (scrubbed.Length > MaxAttributeValueLength)
                {
                    scrubbed = scrubbed[..MaxAttributeValueLength];
                }

                safeAttributes[pair.Key.ToLowerInvariant()] = scrubbed;
            }
        }

        string safeSummary = ScrubSensitivePatterns(input.Summary ?? string.Empty).Trim();
        if (safeSummary.Length > MaxSummaryLength)
        {
            safeSummary = safeSummary[..MaxSummaryLength];
        }

        string safeCorrelationId = SanitizeCorrelationId(input.CorrelationId);

        return new RedactedAlertPayload(
            AlertId: string.IsNullOrWhiteSpace(input.AlertId) ? "alert-unspecified" : input.AlertId.Trim(),
            CorrelationId: safeCorrelationId,
            ServiceName: ScrubSensitivePatterns(input.ServiceName ?? string.Empty).Trim(),
            OperationFamily: ScrubSensitivePatterns(input.OperationFamily ?? string.Empty).Trim(),
            Severity: ScrubSensitivePatterns(input.Severity ?? string.Empty).Trim(),
            Category: ScrubSensitivePatterns(input.Category ?? string.Empty).Trim(),
            SafeSummary: safeSummary,
            OccurredAtUtc: input.OccurredAtUtc,
            SafeAttributes: safeAttributes,
            StrippedAttributeCount: strippedCount);
    }

    private static string SanitizeCorrelationId(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "corr-unspecified";
        }

        string trimmed = value.Trim();
        return CorrelationIdRegex().IsMatch(trimmed) ? trimmed : RedactedMarker;
    }

    private static string ScrubSensitivePatterns(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        string result = BearerTokenRegex().Replace(text, $"Bearer {RedactedMarker}");
        result = JwtRegex().Replace(result, RedactedMarker);
        result = ConnectionSecretRegex().Replace(result, $"$1={RedactedMarker}");
        result = SecretKeyValueRegex().Replace(result, $"$1={RedactedMarker}");
        result = EmailRegex().Replace(result, RedactedMarker);
        result = SsnRegex().Replace(result, RedactedMarker);
        result = ApiKeyPrefixRegex().Replace(result, RedactedMarker);
        return result;
    }

    [GeneratedRegex(@"^[A-Za-z0-9._:-]{4,128}$", RegexOptions.CultureInvariant)]
    private static partial Regex CorrelationIdRegex();

    [GeneratedRegex(@"Bearer\s+[A-Za-z0-9\-._~+/]+=*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BearerTokenRegex();

    [GeneratedRegex(@"\beyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\b", RegexOptions.CultureInvariant)]
    private static partial Regex JwtRegex();

    [GeneratedRegex(@"(?i)\b(Password|Pwd|Secret|GatewaySecret|Token|ApiKey|Api_Key)\s*=\s*[^;\s,]+", RegexOptions.CultureInvariant)]
    private static partial Regex ConnectionSecretRegex();

    [GeneratedRegex(@"(?i)\b(patient_name|subject_name|mrn|dob|ssn|email|phone|diagnosis|clinical_value)\s*[:=]\s*[^;\r\n,]+", RegexOptions.CultureInvariant)]
    private static partial Regex SecretKeyValueRegex();

    [GeneratedRegex(@"\b[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}\b", RegexOptions.CultureInvariant)]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"\b\d{3}-\d{2}-\d{4}\b", RegexOptions.CultureInvariant)]
    private static partial Regex SsnRegex();

    [GeneratedRegex(@"\b(?:sk-|pk_|ghp_|gho_|glpat-|AKIA)[A-Za-z0-9_-]{8,}\b", RegexOptions.CultureInvariant)]
    private static partial Regex ApiKeyPrefixRegex();
}
