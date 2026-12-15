using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

using Cadence.Kernel.Time;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Console;
using Microsoft.Extensions.Options;

namespace Cadence.Telemetry;

/// <summary>
/// Redacting JSON console log formatter that preserves structured JSON output and <see cref="JsonConsoleFormatterOptions"/>
/// while scrubbing messages, exceptions, state fields, and scopes against <see cref="ITelemetryPrivacySanitizer"/>.
/// </summary>
public sealed class RedactingJsonConsoleFormatter(
    IOptionsMonitor<JsonConsoleFormatterOptions> optionsMonitor,
    ITelemetryPrivacySanitizer sanitizer,
    IClock clock) : ConsoleFormatter(FormatterName)
{
    public const string FormatterName = "cadence-redacting-json";

    public override void Write<TState>(
        in LogEntry<TState> logEntry,
        IExternalScopeProvider? scopeProvider,
        TextWriter textWriter)
    {
        ArgumentNullException.ThrowIfNull(textWriter);

        string message = logEntry.Formatter?.Invoke(logEntry.State, logEntry.Exception) ?? string.Empty;
        if (string.IsNullOrEmpty(message) && logEntry.Exception is null)
        {
            return;
        }

        JsonConsoleFormatterOptions options = optionsMonitor.CurrentValue;
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, options.JsonWriterOptions))
        {
            writer.WriteStartObject();

            if (!string.IsNullOrEmpty(options.TimestampFormat))
            {
                DateTimeOffset now = clock.UtcNow;
                writer.WriteString("Timestamp", now.ToString(options.TimestampFormat, CultureInfo.InvariantCulture));
            }

            writer.WriteNumber("EventId", logEntry.EventId.Id);
            writer.WriteString("LogLevel", GetLogLevelString(logEntry.LogLevel));
            writer.WriteString("Category", logEntry.Category);
            writer.WriteString("Message", sanitizer.ScrubText(message));

            Activity? currentActivity = Activity.Current;
            if (currentActivity is not null)
            {
                writer.WriteString("TraceId", currentActivity.TraceId.ToString());
                writer.WriteString("SpanId", currentActivity.SpanId.ToString());
            }

            if (logEntry.Exception is not null)
            {
                writer.WriteString("Exception", sanitizer.ScrubExceptionSummary(logEntry.Exception));
            }

            WriteSanitizedState(writer, logEntry.State);

            if (options.IncludeScopes && scopeProvider is not null)
            {
                WriteSanitizedScopes(writer, scopeProvider);
            }

            writer.WriteEndObject();
        }

        textWriter.WriteLine(Encoding.UTF8.GetString(buffer.ToArray()));
    }

    private void WriteSanitizedState<TState>(Utf8JsonWriter writer, TState state)
    {
        if (state is not IReadOnlyCollection<KeyValuePair<string, object?>> items)
        {
            return;
        }

        writer.WriteStartObject("State");
        foreach (KeyValuePair<string, object?> item in items)
        {
            if (!sanitizer.IsLogAttributeAllowed(item.Key))
            {
                continue;
            }

            WriteSanitizedProperty(writer, item.Key, item.Value);
        }

        writer.WriteEndObject();
    }

    private void WriteSanitizedScopes(Utf8JsonWriter writer, IExternalScopeProvider scopeProvider)
    {
        writer.WriteStartArray("Scopes");
        scopeProvider.ForEachScope((scope, state) =>
        {
            if (scope is IEnumerable<KeyValuePair<string, object?>> pairs)
            {
                state.WriteStartObject();
                foreach (KeyValuePair<string, object?> pair in pairs)
                {
                    if (!sanitizer.IsLogAttributeAllowed(pair.Key))
                    {
                        continue;
                    }

                    WriteSanitizedProperty(state, pair.Key, pair.Value);
                }

                state.WriteEndObject();
            }
            else if (scope is not null)
            {
                state.WriteStringValue(sanitizer.ScrubText(scope.ToString()));
            }
        }, writer);
        writer.WriteEndArray();
    }

    private void WriteSanitizedProperty(Utf8JsonWriter writer, string key, object? value)
    {
        switch (value)
        {
            case null:
                writer.WriteNull(key);
                break;
            case bool boolValue:
                writer.WriteBoolean(key, boolValue);
                break;
            case int intValue:
                writer.WriteNumber(key, intValue);
                break;
            case long longValue:
                writer.WriteNumber(key, longValue);
                break;
            case double doubleValue when !double.IsNaN(doubleValue) && !double.IsInfinity(doubleValue):
                writer.WriteNumber(key, doubleValue);
                break;
            default:
                writer.WriteString(key, sanitizer.ScrubText(Convert.ToString(value, CultureInfo.InvariantCulture)));
                break;
        }
    }

    private static string GetLogLevelString(LogLevel logLevel) => logLevel switch
    {
        LogLevel.Trace => "Trace",
        LogLevel.Debug => "Debug",
        LogLevel.Information => "Information",
        LogLevel.Warning => "Warning",
        LogLevel.Error => "Error",
        LogLevel.Critical => "Critical",
        _ => "None",
    };
}
