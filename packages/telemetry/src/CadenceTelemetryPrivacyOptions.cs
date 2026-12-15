using System;
using System.Collections.Generic;
using System.Linq;

namespace Cadence.Telemetry;

/// <summary>
/// Approved retention and purpose metadata for a telemetry destination (<c>PLAT-AMB-707</c>).
/// </summary>
public sealed class TelemetryDestinationRetentionPolicy
{
    /// <summary>Maximum retention window in days for the destination.</summary>
    public int RetentionDays { get; set; } = 30;

    /// <summary>Declared operational purpose approved by the telemetry owner.</summary>
    public string Purpose { get; set; } = string.Empty;
}

/// <summary>
/// Startup-validated OpenTelemetry privacy boundary configuration bound from <c>Telemetry:Privacy</c>
/// and governed by <c>ADR-PLATFORM-20261211-privacy-safe-telemetry-allowlist-and-retention</c> (<c>PLAT-AMB-707</c>).
/// </summary>
public sealed class CadenceTelemetryPrivacyOptions
{
    /// <summary>Configuration section path for telemetry privacy options.</summary>
    public const string SectionName = "Telemetry:Privacy";

    /// <summary>
    /// Enforces fail-closed suppression when validation fails, throws, or policy state is unavailable.
    /// Must remain <see langword="true"/>; disabling fail-closed behavior fails startup validation.
    /// </summary>
    public bool FailClosed { get; set; } = true;

    /// <summary>
    /// Indicates whether the privacy policy state is available for export validation.
    /// When <see langword="false"/>, all outbound telemetry export is suppressed fail-closed.
    /// </summary>
    public bool PolicyAvailable { get; set; } = true;

    /// <summary>Maximum length of any allowlisted attribute value after sanitization.</summary>
    public int MaxAttributeValueLength { get; set; } = 256;

    /// <summary>Maximum length of any sanitized free-text message or error summary.</summary>
    public int MaxMessageLength { get; set; } = 1024;

    /// <summary>Maximum number of post-sanitization correlation signals retained in the in-memory ring buffer.</summary>
    public int CorrelationBufferCapacity { get; set; } = 2048;

    /// <summary>Maximum retention window for in-memory correlation signals used by authorized operational retrieval.</summary>
    public TimeSpan CorrelationRetentionWindow { get; set; } = TimeSpan.FromHours(24);

    /// <summary>Approved span attribute keys permitted to cross the telemetry export boundary.</summary>
    public ISet<string> ApprovedSpanAttributes { get; set; } = CreateDefaultApprovedSpanAttributes();

    /// <summary>Approved structured log attribute and scope keys permitted to cross the telemetry export boundary.</summary>
    public ISet<string> ApprovedLogAttributes { get; set; } = CreateDefaultApprovedLogAttributes();

    /// <summary>Approved metric dimension keys permitted across OpenTelemetry metric views.</summary>
    public ISet<string> ApprovedMetricDimensions { get; set; } = CreateDefaultApprovedMetricDimensions();

    /// <summary>Approved opaque W3C <c>baggage</c> correlation keys permitted on active traces.</summary>
    public ISet<string> ApprovedBaggageKeys { get; set; } = CreateDefaultApprovedBaggageKeys();

    /// <summary>Per-destination retention and purpose metadata approved under <c>PLAT-AMB-707</c>.</summary>
    public IDictionary<string, TelemetryDestinationRetentionPolicy> DestinationRetention { get; set; } = CreateDefaultDestinationRetention();

    /// <summary>Validates that the privacy boundary options are safe and complete for host startup.</summary>
    public bool TryValidate(out string? error)
    {
        if (!FailClosed)
        {
            error = "Telemetry:Privacy:FailClosed must remain true.";
            return false;
        }

        if (MaxAttributeValueLength is < 16 or > 4096)
        {
            error = "Telemetry:Privacy:MaxAttributeValueLength must be between 16 and 4096.";
            return false;
        }

        if (MaxMessageLength is < 64 or > 8192)
        {
            error = "Telemetry:Privacy:MaxMessageLength must be between 64 and 8192.";
            return false;
        }

        if (CorrelationBufferCapacity is < 16 or > 65536)
        {
            error = "Telemetry:Privacy:CorrelationBufferCapacity must be between 16 and 65536.";
            return false;
        }

        if (CorrelationRetentionWindow <= TimeSpan.Zero || CorrelationRetentionWindow > TimeSpan.FromDays(7))
        {
            error = "Telemetry:Privacy:CorrelationRetentionWindow must be > 0 and <= 7 days.";
            return false;
        }

        if (ApprovedSpanAttributes is null || ApprovedSpanAttributes.Count == 0
            || ApprovedLogAttributes is null || ApprovedLogAttributes.Count == 0
            || ApprovedMetricDimensions is null || ApprovedMetricDimensions.Count == 0
            || ApprovedBaggageKeys is null || ApprovedBaggageKeys.Count == 0)
        {
            error = "Telemetry:Privacy allowlists must be non-empty.";
            return false;
        }

        if (DestinationRetention is null || DestinationRetention.Count == 0
            || DestinationRetention.Values.Any(policy =>
                policy is null
                || policy.RetentionDays <= 0
                || policy.RetentionDays > 365
                || string.IsNullOrWhiteSpace(policy.Purpose)))
        {
            error = "Telemetry:Privacy:DestinationRetention must define valid retention days (1-365) and purpose for every destination.";
            return false;
        }

        error = null;
        return true;
    }

    internal static HashSet<string> CreateDefaultApprovedSpanAttributes() => new(StringComparer.OrdinalIgnoreCase)
    {
        "http.request.method",
        "http.route",
        "http.response.status_code",
        "url.scheme",
        "server.address",
        "server.port",
        "network.protocol.version",
        "error.type",
        "otel.status_code",
        "otel.status_description",
        "messaging.system",
        "messaging.operation",
        "messaging.operation.name",
        "messaging.destination.name",
        "messaging.message.id",
        "messaging.message.conversation_id",
        "db.system",
        "db.system.name",
        "db.operation.name",
        "db.namespace",
        "service.name",
        "service.version",
        "deployment.environment",
        "cadence.tenant_id",
        "cadence.correlation_id",
        "cadence.causation_id",
        "cadence.activity_id",
        "cadence.trace_id",
        "cadence.span_id",
        "cadence.operation_family",
        "cadence.signal_kind",
        "cadence.event.id",
        "cadence.event.type",
        "cadence.event.stream_key",
        "cadence.event.schema_version",
        "cadence.kernel.operation",
        "cadence.kernel.consumer",
        "cadence.kernel.attempt",
        "cadence.kernel.quarantine_reason",
        "cadence.background.job",
    };

    internal static HashSet<string> CreateDefaultApprovedLogAttributes() => new(StringComparer.OrdinalIgnoreCase)
    {
        "{OriginalFormat}",
        "EventId",
        "EventName",
        "CategoryName",
        "TraceId",
        "SpanId",
        "ParentId",
        "ActivityId",
        "TraceParent",
        "Method",
        "Path",
        "ServiceName",
        "EventType",
        "Type",
        "StreamKey",
        "Attempts",
        "NextAttemptAt",
        "Reason",
        "ErrorSummary",
        "OperationFamily",
        "CorrelationId",
        "CausationId",
        "TenantId",
        "StatusCode",
        "ErrorType",
        "cadence.tenant_id",
        "cadence.correlation_id",
        "cadence.causation_id",
        "cadence.event.id",
        "cadence.event.type",
        "cadence.kernel.consumer",
        "cadence.operation_family",
        "cadence.background.job",
    };

    internal static HashSet<string> CreateDefaultApprovedMetricDimensions() => new(StringComparer.OrdinalIgnoreCase)
    {
        "http.request.method",
        "http.route",
        "http.response.status_code",
        "url.scheme",
        "error.type",
        "network.protocol.version",
        "db.system",
        "db.system.name",
        "messaging.system",
        "messaging.operation",
        "cadence.signal_type",
        "cadence.suppression_reason",
        "cadence.operation_family",
        "cadence.event.type",
    };

    internal static HashSet<string> CreateDefaultApprovedBaggageKeys() => new(StringComparer.OrdinalIgnoreCase)
    {
        "cadence.tenant_id",
        "cadence.correlation_id",
        "cadence.causation_id",
        "cadence.operation_family",
    };

    internal static Dictionary<string, TelemetryDestinationRetentionPolicy> CreateDefaultDestinationRetention() => new(StringComparer.OrdinalIgnoreCase)
    {
        ["otlp_traces"] = new TelemetryDestinationRetentionPolicy
        {
            RetentionDays = 30,
            Purpose = "Distributed trace diagnostics and async correlation",
        },
        ["otlp_logs"] = new TelemetryDestinationRetentionPolicy
        {
            RetentionDays = 30,
            Purpose = "Structured operational diagnostics",
        },
        ["otlp_metrics"] = new TelemetryDestinationRetentionPolicy
        {
            RetentionDays = 90,
            Purpose = "Service-level operational metrics and suppression counters",
        },
        ["console_json"] = new TelemetryDestinationRetentionPolicy
        {
            RetentionDays = 14,
            Purpose = "Ephemeral host container diagnostics",
        },
        ["operational_correlation_ring"] = new TelemetryDestinationRetentionPolicy
        {
            RetentionDays = 1,
            Purpose = "Authorized tenant-scoped operational telemetry retrieval",
        },
    };
}
