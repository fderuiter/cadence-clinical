using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text.RegularExpressions;

using Microsoft.Extensions.Options;

using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;

namespace Cadence.Telemetry;

/// <summary>Result of validating an outbound telemetry signal against the privacy policy.</summary>
/// <param name="IsValid">True when the signal satisfies allowlist and sensitive-value rules.</param>
/// <param name="Reason">Opaque suppression reason code when <paramref name="IsValid"/> is false.</param>
public readonly record struct TelemetryPrivacyValidationResult(bool IsValid, string? Reason = null)
{
    public static TelemetryPrivacyValidationResult Valid { get; } = new(true, null);

    public static TelemetryPrivacyValidationResult Invalid(string reason) => new(false, reason);
}

/// <summary>
/// Exception wrapper emitted after telemetry sanitization so raw exception messages and stack frames
/// cannot leak clinical identifiers, tokens, or connection secrets.
/// </summary>
public sealed class SanitizedTelemetryException : Exception
{
    public SanitizedTelemetryException(string exceptionType, string sanitizedMessage)
        : base(sanitizedMessage)
    {
        OriginalExceptionType = exceptionType;
    }

    /// <summary>Original CLR exception type name.</summary>
    public string OriginalExceptionType { get; }
}

/// <summary>Sanitizes free text, paths, attributes, and exceptions before telemetry egress.</summary>
public interface ITelemetryPrivacySanitizer
{
    /// <summary>Scrubs sensitive values and secrets from free text and enforces a length bound.</summary>
    string ScrubText(string? value, int? maxLength = null);

    /// <summary>Strips query strings and scrubs sensitive values from HTTP request paths.</summary>
    string ScrubPath(string? path);

    /// <summary>Sanitizes an exception into a privacy-safe summary without raw secrets or PHI.</summary>
    string ScrubExceptionSummary(Exception exception);

    /// <summary>Returns true if the key is approved for span attributes.</summary>
    bool IsSpanAttributeAllowed(string key);

    /// <summary>Returns true if the key is approved for structured log attributes or scopes.</summary>
    bool IsLogAttributeAllowed(string key);

    /// <summary>Returns true if the key is approved for metric dimensions.</summary>
    bool IsMetricDimensionAllowed(string key);

    /// <summary>Returns true if the key is approved for W3C baggage propagation.</summary>
    bool IsBaggageKeyAllowed(string key);

    /// <summary>Returns true when <paramref name="value"/> still matches a restricted secret or PHI pattern.</summary>
    bool ContainsSensitivePattern(string? value);
}

/// <summary>Validates outbound OpenTelemetry spans, logs, and metrics prior to export.</summary>
public interface ITelemetryPrivacyValidator
{
    /// <summary>Returns false when the privacy policy state is unavailable or misconfigured.</summary>
    bool IsPolicyAvailable { get; }

    /// <summary>Validates a span before export.</summary>
    TelemetryPrivacyValidationResult ValidateActivity(Activity activity);

    /// <summary>Validates a log record before export.</summary>
    TelemetryPrivacyValidationResult ValidateLogRecord(LogRecord logRecord);

    /// <summary>Validates a metric batch item before export.</summary>
    TelemetryPrivacyValidationResult ValidateMetric(Metric metric);
}

/// <summary>Default allowlist and pattern-based telemetry privacy sanitizer and validator.</summary>
public sealed partial class TelemetryPrivacySanitizer(
    IOptionsMonitor<CadenceTelemetryPrivacyOptions> optionsMonitor)
    : ITelemetryPrivacySanitizer, ITelemetryPrivacyValidator
{
    public const string RedactedMarker = "[REDACTED]";

    private CadenceTelemetryPrivacyOptions CurrentOptions => optionsMonitor.CurrentValue;

    /// <inheritdoc />
    public bool IsPolicyAvailable
    {
        get
        {
            var options = CurrentOptions;
            return options is not null && options.PolicyAvailable && options.TryValidate(out _);
        }
    }

    /// <inheritdoc />
    public string ScrubText(string? value, int? maxLength = null)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        string result = BearerTokenRegex().Replace(value, $"Bearer {RedactedMarker}");
        result = JwtRegex().Replace(result, RedactedMarker);
        result = ConnectionSecretRegex().Replace(result, $"$1={RedactedMarker}");
        result = PhiKeyValueRegex().Replace(result, $"$1={RedactedMarker}");
        result = ClinicalIdentifierRegex().Replace(result, RedactedMarker);
        result = EmailRegex().Replace(result, RedactedMarker);
        result = SsnRegex().Replace(result, RedactedMarker);
        result = ApiKeyPrefixRegex().Replace(result, RedactedMarker);

        int effectiveMax = maxLength ?? CurrentOptions.MaxMessageLength;
        if (effectiveMax > 0 && result.Length > effectiveMax)
        {
            result = result[..effectiveMax];
        }

        return result;
    }

    /// <inheritdoc />
    public string ScrubPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return "/";
        }

        int queryIndex = path.IndexOf('?', StringComparison.Ordinal);
        string withoutQuery = queryIndex >= 0 ? path[..queryIndex] : path;
        return ScrubText(withoutQuery, CurrentOptions.MaxAttributeValueLength);
    }

    /// <inheritdoc />
    public string ScrubExceptionSummary(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        string typeName = exception is SanitizedTelemetryException sanitized
            ? sanitized.OriginalExceptionType
            : exception.GetType().Name;
        string scrubbedMessage = ScrubText(exception.Message, CurrentOptions.MaxMessageLength);
        return $"{typeName}: {scrubbedMessage}";
    }

    /// <inheritdoc />
    public bool IsSpanAttributeAllowed(string key) =>
        !string.IsNullOrWhiteSpace(key) && CurrentOptions.ApprovedSpanAttributes.Contains(key);

    /// <inheritdoc />
    public bool IsLogAttributeAllowed(string key) =>
        !string.IsNullOrWhiteSpace(key) && CurrentOptions.ApprovedLogAttributes.Contains(key);

    /// <inheritdoc />
    public bool IsMetricDimensionAllowed(string key) =>
        !string.IsNullOrWhiteSpace(key) && CurrentOptions.ApprovedMetricDimensions.Contains(key);

    /// <inheritdoc />
    public bool IsBaggageKeyAllowed(string key) =>
        !string.IsNullOrWhiteSpace(key) && CurrentOptions.ApprovedBaggageKeys.Contains(key);

    /// <inheritdoc />
    public bool ContainsSensitivePattern(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        return BearerTokenRegex().IsMatch(value)
            || JwtRegex().IsMatch(value)
            || ConnectionSecretRegex().IsMatch(value)
            || PhiKeyValueRegex().IsMatch(value)
            || ClinicalIdentifierRegex().IsMatch(value)
            || EmailRegex().IsMatch(value)
            || SsnRegex().IsMatch(value)
            || ApiKeyPrefixRegex().IsMatch(value);
    }

    /// <inheritdoc />
    public TelemetryPrivacyValidationResult ValidateActivity(Activity activity)
    {
        ArgumentNullException.ThrowIfNull(activity);

        if (!IsPolicyAvailable)
        {
            return TelemetryPrivacyValidationResult.Invalid("policy_unavailable");
        }

        if (ContainsSensitivePattern(activity.DisplayName) || ContainsSensitivePattern(activity.StatusDescription))
        {
            return TelemetryPrivacyValidationResult.Invalid("sensitive_span_text");
        }

        foreach (KeyValuePair<string, object?> tag in activity.TagObjects)
        {
            if (!IsSpanAttributeAllowed(tag.Key))
            {
                return TelemetryPrivacyValidationResult.Invalid("unapproved_span_attribute");
            }

            if (ContainsSensitivePattern(tag.Value?.ToString()))
            {
                return TelemetryPrivacyValidationResult.Invalid("sensitive_span_attribute");
            }
        }

        foreach (KeyValuePair<string, string?> baggage in activity.Baggage)
        {
            if (!IsBaggageKeyAllowed(baggage.Key) || ContainsSensitivePattern(baggage.Value))
            {
                return TelemetryPrivacyValidationResult.Invalid("unapproved_baggage");
            }
        }

        foreach (ActivityEvent activityEvent in activity.Events)
        {
            if (ContainsSensitivePattern(activityEvent.Name))
            {
                return TelemetryPrivacyValidationResult.Invalid("sensitive_span_event");
            }

            foreach (KeyValuePair<string, object?> tag in activityEvent.Tags)
            {
                if (ContainsSensitivePattern(tag.Value?.ToString()))
                {
                    return TelemetryPrivacyValidationResult.Invalid("sensitive_span_event_attribute");
                }
            }
        }

        return TelemetryPrivacyValidationResult.Valid;
    }

    /// <inheritdoc />
    public TelemetryPrivacyValidationResult ValidateLogRecord(LogRecord logRecord)
    {
        ArgumentNullException.ThrowIfNull(logRecord);

        if (!IsPolicyAvailable)
        {
            return TelemetryPrivacyValidationResult.Invalid("policy_unavailable");
        }

        if (ContainsSensitivePattern(logRecord.FormattedMessage) || ContainsSensitivePattern(logRecord.Body))
        {
            return TelemetryPrivacyValidationResult.Invalid("sensitive_log_message");
        }

        if (logRecord.Exception is not null && ContainsSensitivePattern(logRecord.Exception.Message))
        {
            return TelemetryPrivacyValidationResult.Invalid("sensitive_log_exception");
        }

        if (logRecord.Attributes is not null)
        {
            foreach (KeyValuePair<string, object?> attribute in logRecord.Attributes)
            {
                if (!IsLogAttributeAllowed(attribute.Key))
                {
                    return TelemetryPrivacyValidationResult.Invalid("unapproved_log_attribute");
                }

                if (ContainsSensitivePattern(attribute.Value?.ToString()))
                {
                    return TelemetryPrivacyValidationResult.Invalid("sensitive_log_attribute");
                }
            }
        }

        return TelemetryPrivacyValidationResult.Valid;
    }

    /// <inheritdoc />
    public TelemetryPrivacyValidationResult ValidateMetric(Metric metric)
    {
        ArgumentNullException.ThrowIfNull(metric);

        if (!IsPolicyAvailable)
        {
            return TelemetryPrivacyValidationResult.Invalid("policy_unavailable");
        }

        foreach (ref readonly MetricPoint point in metric.GetMetricPoints())
        {
            foreach (KeyValuePair<string, object?> tag in point.Tags)
            {
                if (!IsMetricDimensionAllowed(tag.Key))
                {
                    return TelemetryPrivacyValidationResult.Invalid("unapproved_metric_dimension");
                }

                if (ContainsSensitivePattern(tag.Value?.ToString()))
                {
                    return TelemetryPrivacyValidationResult.Invalid("sensitive_metric_dimension");
                }
            }
        }

        return TelemetryPrivacyValidationResult.Valid;
    }

    [GeneratedRegex(@"Bearer\s+(?!\[REDACTED\])[A-Za-z0-9\-._~+/]+=*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BearerTokenRegex();

    [GeneratedRegex(@"\beyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\b", RegexOptions.CultureInvariant)]
    private static partial Regex JwtRegex();

    [GeneratedRegex(@"(?i)\b(Password|Pwd|Secret|GatewaySecret|Token|ApiKey|Api_Key|Access_Token|Refresh_Token|Client_Secret|Private_Key|ConnectionString)\s*[:=]\s*(?!\[REDACTED\])[^;\s,&""']+", RegexOptions.CultureInvariant)]
    private static partial Regex ConnectionSecretRegex();

    [GeneratedRegex(@"(?i)\b(patient_name|patient_id|subject_name|subject_id|participant_name|participant_id|mrn|medical_record_number|dob|date_of_birth|birth_date|ssn|email|phone|telephone|address|diagnosis|clinical_value|first_name|last_name|full_name)\s*[:=]\s*(?!\[REDACTED\])[^;\r\n,&""']+", RegexOptions.CultureInvariant)]
    private static partial Regex PhiKeyValueRegex();

    [GeneratedRegex(@"(?i)\b(?:MRN|SUBJ|PAT)[-_:]\d{3,12}\b", RegexOptions.CultureInvariant)]
    private static partial Regex ClinicalIdentifierRegex();

    [GeneratedRegex(@"\b[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}\b", RegexOptions.CultureInvariant)]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"\b\d{3}-\d{2}-\d{4}\b", RegexOptions.CultureInvariant)]
    private static partial Regex SsnRegex();

    [GeneratedRegex(@"\b(?:sk-|pk_|ghp_|gho_|glpat-|AKIA|xox[baprs]-)[A-Za-z0-9_-]{8,}\b", RegexOptions.CultureInvariant)]
    private static partial Regex ApiKeyPrefixRegex();
}
