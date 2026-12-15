using System;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Cadence.Kernel.Diagnostics;

/// <summary>
/// Shared OpenTelemetry <see cref="ActivitySource"/> and W3C trace-context propagation helpers for
/// Clinical Kernel asynchronous outbox, event publisher, and background job paths (<c>PLAT-FEAT-707</c>, <c>CORE-NFR-709</c>).
/// </summary>
public static partial class KernelTelemetryDiagnostics
{
    public const string ActivitySourceName = "Cadence.Kernel";
    private const string RedactedMarker = "[REDACTED]";

    /// <summary>Dedicated kernel <see cref="ActivitySource"/> registered by <c>Cadence.Telemetry</c>.</summary>
    public static ActivitySource ActivitySource { get; } = new(ActivitySourceName);

    /// <summary>
    /// Starts a child span linked to <paramref name="traceParent"/>/<paramref name="traceState"/> when a valid W3C
    /// parent context is supplied and no active span already belongs to that trace.
    /// </summary>
    public static System.Diagnostics.Activity? StartRestoredActivity(
        string name,
        ActivityKind kind,
        string? traceParent,
        string? traceState = null)
    {
        if (!string.IsNullOrWhiteSpace(traceParent)
            && ActivityContext.TryParse(traceParent.Trim(), traceState, isRemote: true, out ActivityContext parentContext))
        {
            if (System.Diagnostics.Activity.Current is { } current && current.TraceId == parentContext.TraceId)
            {
                return ActivitySource.StartActivity(name, kind);
            }

            return ActivitySource.StartActivity(name, kind, parentContext);
        }

        return ActivitySource.StartActivity(name, kind);
    }

    /// <summary>
    /// Produces a bounded, privacy-safe exception summary with secrets, tokens, connection strings, and
    /// clinical identifiers redacted before persistence or logging.
    /// </summary>
    public static string SanitizeErrorSummary(Exception exception, int maxLength = 2000)
    {
        ArgumentNullException.ThrowIfNull(exception);

        string scrubbedMessage = ScrubSensitivePatterns(exception.Message);
        string summary = string.IsNullOrEmpty(scrubbedMessage)
            ? exception.GetType().Name
            : $"{exception.GetType().Name}: {scrubbedMessage}";

        return summary.Length <= maxLength ? summary : summary[..maxLength];
    }

    /// <summary>
    /// Redacts sensitive secrets, tokens, connection strings, and clinical identifiers from free text.
    /// </summary>
    public static string ScrubSensitivePatterns(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        string result = BearerTokenRegex().Replace(text, $"Bearer {RedactedMarker}");
        result = JwtRegex().Replace(result, RedactedMarker);
        result = ConnectionSecretRegex().Replace(result, $"$1={RedactedMarker}");
        result = PhiKeyValueRegex().Replace(result, $"$1={RedactedMarker}");
        result = ClinicalIdentifierRegex().Replace(result, RedactedMarker);
        result = EmailRegex().Replace(result, RedactedMarker);
        result = SsnRegex().Replace(result, RedactedMarker);
        result = ApiKeyPrefixRegex().Replace(result, RedactedMarker);
        return result;
    }

    /// <summary>
    /// Returns true when <paramref name="value"/> matches any restricted secret or clinical identifier pattern.
    /// </summary>
    public static bool ContainsSensitivePattern(string? value)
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

    [GeneratedRegex(@"Bearer\s+(?!\[REDACTED\])[A-Za-z0-9\-._~+/]+=*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BearerTokenRegex();

    [GeneratedRegex(@"\beyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\b", RegexOptions.CultureInvariant)]
    private static partial Regex JwtRegex();

    [GeneratedRegex(@"(?i)[""']?\b(Password|Pwd|Secret|GatewaySecret|Token|ApiKey|Api_Key|Access_Token|Refresh_Token|Client_Secret|Private_Key|ConnectionString)[""']?\s*[:=]\s*(?:""(?!\[REDACTED\]"")(?:\\.|[^""\\])+""|'(?!\[REDACTED\]')(?:\\.|[^'\\])+'|(?!\[REDACTED\])[^;\s,&""'}\]]+)", RegexOptions.CultureInvariant)]
    private static partial Regex ConnectionSecretRegex();

    [GeneratedRegex(@"(?i)[""']?\b(patient_name|patient_id|subject_name|subject_id|participant_name|participant_id|mrn|medical_record_number|dob|date_of_birth|birth_date|ssn|email|phone|telephone|address|diagnosis|clinical_value|first_name|last_name|full_name)[""']?\s*[:=]\s*(?:""(?!\[REDACTED\]"")(?:\\.|[^""\\])+""|'(?!\[REDACTED\]')(?:\\.|[^'\\])+'|(?!\[REDACTED\])[^;\r\n,&""'}\]]+)", RegexOptions.CultureInvariant)]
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
