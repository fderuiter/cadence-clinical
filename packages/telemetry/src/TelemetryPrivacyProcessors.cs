using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Metrics;

using Cadence.Kernel;
using Cadence.Kernel.Time;

using Microsoft.Extensions.Options;

using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;

namespace Cadence.Telemetry;

/// <summary>Opaque privacy-boundary diagnostics meter and suppression counter.</summary>
public static class TelemetryPrivacyDiagnostics
{
    public const string MeterName = "Cadence.Telemetry.Privacy";
    public const string SuppressedSignalsCounterName = "cadence.telemetry.suppressed_signals";

    private static readonly Meter Meter = new(MeterName);
    private static readonly Counter<long> SuppressedSignalsCounter = Meter.CreateCounter<long>(
        SuppressedSignalsCounterName,
        unit: "{signal}",
        description: "Count of outbound telemetry signals suppressed fail-closed by the privacy boundary.");

    /// <summary>Increments the opaque suppression counter without recording any offending payload.</summary>
    public static void RecordSuppressed(string signalType, string reason, long count = 1)
    {
        if (count <= 0)
        {
            return;
        }

        SuppressedSignalsCounter.Add(
            count,
            new KeyValuePair<string, object?>("cadence.signal_type", signalType),
            new KeyValuePair<string, object?>("cadence.suppression_reason", reason));
    }
}

/// <summary>
/// In-process OpenTelemetry <see cref="Activity"/> processor that enforces attribute/baggage allowlists,
/// scrubs sensitive patterns, and records sanitized tenant-scoped trace correlation signals.
/// </summary>
public sealed class PrivacySanitizingActivityProcessor(
    ITelemetryPrivacySanitizer sanitizer,
    ITelemetryCorrelationStore correlationStore,
    IClock clock,
    IOptionsMonitor<CadenceTelemetryPrivacyOptions> optionsMonitor,
    string serviceName) : BaseProcessor<Activity>
{
    public override void OnStart(Activity data)
    {
        ArgumentNullException.ThrowIfNull(data);
        SanitizeActivity(data);
    }

    public override void OnEnd(Activity data)
    {
        ArgumentNullException.ThrowIfNull(data);
        SanitizeActivity(data);
        RecordCorrelationSignal(data);
    }

    private void SanitizeActivity(Activity activity)
    {
        int maxValueLength = optionsMonitor.CurrentValue.MaxAttributeValueLength;

        if (!string.IsNullOrEmpty(activity.DisplayName))
        {
            activity.DisplayName = sanitizer.ScrubText(activity.DisplayName, maxValueLength);
        }

        if (!string.IsNullOrEmpty(activity.StatusDescription))
        {
            activity.SetStatus(activity.Status, sanitizer.ScrubText(activity.StatusDescription, maxValueLength));
        }

        var tagsToRemove = new List<string>();
        var tagsToUpdate = new List<(string Key, string Value)>();
        foreach (KeyValuePair<string, object?> tag in activity.TagObjects)
        {
            if (!sanitizer.IsSpanAttributeAllowed(tag.Key))
            {
                tagsToRemove.Add(tag.Key);
                continue;
            }

            if (tag.Value is string stringValue)
            {
                string scrubbed = sanitizer.ScrubText(stringValue, maxValueLength);
                if (!string.Equals(scrubbed, stringValue, StringComparison.Ordinal))
                {
                    tagsToUpdate.Add((tag.Key, scrubbed));
                }
            }
            else if (tag.Value is not null)
            {
                string text = tag.Value.ToString() ?? string.Empty;
                if (sanitizer.ContainsSensitivePattern(text))
                {
                    tagsToUpdate.Add((tag.Key, sanitizer.ScrubText(text, maxValueLength)));
                }
            }
        }

        foreach (string key in tagsToRemove)
        {
            activity.SetTag(key, null);
        }

        foreach ((string key, string value) in tagsToUpdate)
        {
            activity.SetTag(key, value);
        }

        ScrubBaggage(activity, maxValueLength);
    }

    private void ScrubBaggage(Activity activity, int maxValueLength)
    {
        var baggageSnapshot = new List<KeyValuePair<string, string?>>(activity.Baggage);
        foreach (KeyValuePair<string, string?> item in baggageSnapshot)
        {
            if (!sanitizer.IsBaggageKeyAllowed(item.Key))
            {
                activity.SetBaggage(item.Key, null);
                continue;
            }

            string scrubbed = sanitizer.ScrubText(item.Value, maxValueLength);
            if (!string.Equals(scrubbed, item.Value, StringComparison.Ordinal))
            {
                activity.SetBaggage(item.Key, scrubbed);
            }
        }
    }

    private void RecordCorrelationSignal(Activity activity)
    {
        string? rawTenantId = activity.GetTagItem("cadence.tenant_id")?.ToString()
            ?? activity.GetBaggageItem("cadence.tenant_id");
        if (!Guid.TryParse(rawTenantId, out Guid tenantGuid) || tenantGuid == Guid.Empty)
        {
            return;
        }

        var attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (KeyValuePair<string, object?> tag in activity.TagObjects)
        {
            if (sanitizer.IsSpanAttributeAllowed(tag.Key) && tag.Value is not null)
            {
                attributes[tag.Key] = sanitizer.ScrubText(tag.Value.ToString(), optionsMonitor.CurrentValue.MaxAttributeValueLength);
            }
        }

        correlationStore.Record(new TelemetryCorrelationSignal(
            SignalId: $"{activity.TraceId}:{activity.SpanId}",
            TenantId: new TenantId(tenantGuid),
            TraceId: activity.TraceId.ToString(),
            SpanId: activity.SpanId.ToString(),
            ParentSpanId: activity.ParentSpanId == default ? null : activity.ParentSpanId.ToString(),
            SignalType: "trace",
            OperationName: string.IsNullOrWhiteSpace(activity.DisplayName) ? activity.OperationName : activity.DisplayName,
            ServiceName: serviceName,
            Status: activity.Status.ToString(),
            RecordedAtUtc: clock.UtcNow,
            Attributes: attributes));
    }
}

/// <summary>
/// In-process OpenTelemetry <see cref="LogRecord"/> processor that scrubs messages, exceptions, and
/// non-allowlisted attributes and records sanitized tenant-scoped log correlation signals.
/// </summary>
public sealed class PrivacySanitizingLogProcessor(
    ITelemetryPrivacySanitizer sanitizer,
    ITelemetryCorrelationStore correlationStore,
    IClock clock,
    IOptionsMonitor<CadenceTelemetryPrivacyOptions> optionsMonitor,
    string serviceName) : BaseProcessor<LogRecord>
{
    public override void OnEnd(LogRecord data)
    {
        ArgumentNullException.ThrowIfNull(data);
        int maxValueLength = optionsMonitor.CurrentValue.MaxAttributeValueLength;
        int maxMessageLength = optionsMonitor.CurrentValue.MaxMessageLength;

        if (!string.IsNullOrEmpty(data.FormattedMessage))
        {
            data.FormattedMessage = sanitizer.ScrubText(data.FormattedMessage, maxMessageLength);
        }

        if (!string.IsNullOrEmpty(data.Body))
        {
            data.Body = sanitizer.ScrubText(data.Body, maxMessageLength);
        }

        if (data.Exception is not null)
        {
            string exceptionType = data.Exception is SanitizedTelemetryException existing
                ? existing.OriginalExceptionType
                : data.Exception.GetType().Name;
            data.Exception = new SanitizedTelemetryException(
                exceptionType,
                sanitizer.ScrubText(data.Exception.Message, maxMessageLength));
        }

        string? tenantId = Activity.Current?.GetTagItem("cadence.tenant_id")?.ToString()
            ?? Activity.Current?.GetBaggageItem("cadence.tenant_id");
        var sanitizedAttributes = new List<KeyValuePair<string, object?>>();
        var correlationAttributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (data.Attributes is not null)
        {
            foreach (KeyValuePair<string, object?> attribute in data.Attributes)
            {
                if (!sanitizer.IsLogAttributeAllowed(attribute.Key))
                {
                    continue;
                }

                object? scrubbedValue = attribute.Value;
                if (attribute.Value is string stringValue)
                {
                    scrubbedValue = sanitizer.ScrubText(stringValue, maxValueLength);
                }
                else if (attribute.Value is not null)
                {
                    string? textRepresentation = attribute.Value.ToString();
                    if (sanitizer.ContainsSensitivePattern(textRepresentation))
                    {
                        scrubbedValue = sanitizer.ScrubText(textRepresentation, maxValueLength);
                    }
                }

                sanitizedAttributes.Add(new KeyValuePair<string, object?>(attribute.Key, scrubbedValue));

                if (scrubbedValue is not null)
                {
                    string textValue = scrubbedValue.ToString() ?? string.Empty;
                    correlationAttributes[attribute.Key] = textValue;
                    if (tenantId is null && (string.Equals(attribute.Key, "cadence.tenant_id", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(attribute.Key, "TenantId", StringComparison.OrdinalIgnoreCase)))
                    {
                        tenantId = textValue;
                    }
                }
            }

            data.Attributes = sanitizedAttributes;
        }

        if (Guid.TryParse(tenantId, out Guid tenantGuid) && tenantGuid != Guid.Empty && data.TraceId != default)
        {
            correlationStore.Record(new TelemetryCorrelationSignal(
                SignalId: $"log:{data.TraceId}:{data.SpanId}:{Guid.CreateVersion7():N}",
                TenantId: new TenantId(tenantGuid),
                TraceId: data.TraceId.ToString(),
                SpanId: data.SpanId == default ? null : data.SpanId.ToString(),
                ParentSpanId: null,
                SignalType: "log",
                OperationName: data.CategoryName ?? "log",
                ServiceName: serviceName,
                Status: data.LogLevel.ToString(),
                RecordedAtUtc: clock.UtcNow,
                Attributes: correlationAttributes));
        }
    }
}

/// <summary>Fail-closed validating exporter decorator for OpenTelemetry spans.</summary>
public sealed class FailClosedPrivacyActivityExporter(
    BaseExporter<Activity> innerExporter,
    ITelemetryPrivacyValidator validator) : BaseExporter<Activity>
{
    public override ExportResult Export(in Batch<Activity> batch)
    {
        if (!IsPolicyAvailableFailClosed("trace"))
        {
            TelemetryPrivacyDiagnostics.RecordSuppressed("trace", "policy_unavailable", batch.Count);
            return ExportResult.Success;
        }

        var approved = new Activity[batch.Count];
        int approvedCount = 0;

        foreach (Activity activity in batch)
        {
            try
            {
                TelemetryPrivacyValidationResult result = validator.ValidateActivity(activity);
                if (result.IsValid)
                {
                    approved[approvedCount++] = activity;
                }
                else
                {
                    TelemetryPrivacyDiagnostics.RecordSuppressed("trace", result.Reason ?? "validation_failed");
                }
            }
            catch (Exception)
            {
                TelemetryPrivacyDiagnostics.RecordSuppressed("trace", "validator_exception");
            }
        }

        if (approvedCount == 0)
        {
            return ExportResult.Success;
        }

        var filteredBatch = new Batch<Activity>(approved, approvedCount);
        return innerExporter.Export(in filteredBatch);
    }

    protected override bool OnForceFlush(int timeoutMilliseconds) => innerExporter.ForceFlush(timeoutMilliseconds);

    protected override bool OnShutdown(int timeoutMilliseconds) => innerExporter.Shutdown(timeoutMilliseconds);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            innerExporter.Dispose();
        }

        base.Dispose(disposing);
    }

    private bool IsPolicyAvailableFailClosed(string signalType)
    {
        try
        {
            return validator.IsPolicyAvailable;
        }
        catch (Exception)
        {
            TelemetryPrivacyDiagnostics.RecordSuppressed(signalType, "validator_exception");
            return false;
        }
    }
}

/// <summary>Fail-closed validating exporter decorator for OpenTelemetry logs.</summary>
public sealed class FailClosedPrivacyLogExporter(
    BaseExporter<LogRecord> innerExporter,
    ITelemetryPrivacyValidator validator) : BaseExporter<LogRecord>
{
    public override ExportResult Export(in Batch<LogRecord> batch)
    {
        bool available;
        try
        {
            available = validator.IsPolicyAvailable;
        }
        catch (Exception)
        {
            TelemetryPrivacyDiagnostics.RecordSuppressed("log", "validator_exception", batch.Count);
            return ExportResult.Success;
        }

        if (!available)
        {
            TelemetryPrivacyDiagnostics.RecordSuppressed("log", "policy_unavailable", batch.Count);
            return ExportResult.Success;
        }

        var approved = new LogRecord[batch.Count];
        int approvedCount = 0;

        foreach (LogRecord record in batch)
        {
            try
            {
                TelemetryPrivacyValidationResult result = validator.ValidateLogRecord(record);
                if (result.IsValid)
                {
                    approved[approvedCount++] = record;
                }
                else
                {
                    TelemetryPrivacyDiagnostics.RecordSuppressed("log", result.Reason ?? "validation_failed");
                }
            }
            catch (Exception)
            {
                TelemetryPrivacyDiagnostics.RecordSuppressed("log", "validator_exception");
            }
        }

        if (approvedCount == 0)
        {
            return ExportResult.Success;
        }

        var filteredBatch = new Batch<LogRecord>(approved, approvedCount);
        return innerExporter.Export(in filteredBatch);
    }

    protected override bool OnForceFlush(int timeoutMilliseconds) => innerExporter.ForceFlush(timeoutMilliseconds);

    protected override bool OnShutdown(int timeoutMilliseconds) => innerExporter.Shutdown(timeoutMilliseconds);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            innerExporter.Dispose();
        }

        base.Dispose(disposing);
    }
}

/// <summary>Fail-closed validating exporter decorator for OpenTelemetry metrics.</summary>
public sealed class FailClosedPrivacyMetricExporter(
    BaseExporter<Metric> innerExporter,
    ITelemetryPrivacyValidator validator) : BaseExporter<Metric>
{
    public override ExportResult Export(in Batch<Metric> batch)
    {
        bool available;
        try
        {
            available = validator.IsPolicyAvailable;
        }
        catch (Exception)
        {
            TelemetryPrivacyDiagnostics.RecordSuppressed("metric", "validator_exception", batch.Count);
            return ExportResult.Success;
        }

        if (!available)
        {
            TelemetryPrivacyDiagnostics.RecordSuppressed("metric", "policy_unavailable", batch.Count);
            return ExportResult.Success;
        }

        var approved = new Metric[batch.Count];
        int approvedCount = 0;

        foreach (Metric metric in batch)
        {
            try
            {
                TelemetryPrivacyValidationResult result = validator.ValidateMetric(metric);
                if (result.IsValid)
                {
                    approved[approvedCount++] = metric;
                }
                else
                {
                    TelemetryPrivacyDiagnostics.RecordSuppressed("metric", result.Reason ?? "validation_failed");
                }
            }
            catch (Exception)
            {
                TelemetryPrivacyDiagnostics.RecordSuppressed("metric", "validator_exception");
            }
        }

        if (approvedCount == 0)
        {
            return ExportResult.Success;
        }

        var filteredBatch = new Batch<Metric>(approved, approvedCount);
        return innerExporter.Export(in filteredBatch);
    }

    protected override bool OnForceFlush(int timeoutMilliseconds) => innerExporter.ForceFlush(timeoutMilliseconds);

    protected override bool OnShutdown(int timeoutMilliseconds) => innerExporter.Shutdown(timeoutMilliseconds);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            innerExporter.Dispose();
        }

        base.Dispose(disposing);
    }
}
