using System;
using System.Collections.Generic;

using Cadence.Telemetry;
using Cadence.Testing;

using FluentAssertions;

using Microsoft.Extensions.Logging;

using Xunit;

namespace Cadence.UnitTests.Packages;

public class LoggerMessageGeneratorTests
{
    private readonly TestLogger _logger = new();

    [Fact]
    public void TelemetryLoggerMessages_EmitValidEventIdsAndFormattedMessages()
    {
        _logger.LogTraceparentHeaderInjected("00-trace123-span456-01", "/api/v1/test");
        _logger.LogTelemetryInitialized("Cadence.Execution");
        _logger.LogRequestTracingEvent("GET", "/healthz", "act789");

        _logger.Logs.Should().HaveCount(3);

        _logger.Logs[0].EventId.Id.Should().Be(1001);
        _logger.Logs[0].Level.Should().Be(LogLevel.Debug);
        _logger.Logs[0].Message.Should().Contain("00-trace123-span456-01").And.Contain("/api/v1/test");

        _logger.Logs[1].EventId.Id.Should().Be(1002);
        _logger.Logs[1].Level.Should().Be(LogLevel.Information);
        _logger.Logs[1].Message.Should().Contain("Cadence.Execution");

        _logger.Logs[2].EventId.Id.Should().Be(1003);
        _logger.Logs[2].Level.Should().Be(LogLevel.Trace);
        _logger.Logs[2].Message.Should().Contain("GET").And.Contain("/healthz");
    }

    [Fact]
    public void LoggerMessages_WhenLevelDisabled_ShortCircuitWithoutLogging()
    {
        _logger.EnabledLevel = LogLevel.None;

        _logger.LogTraceparentHeaderInjected("00-trace-01", "/path");
        _logger.LogTelemetryInitialized("Cadence.Platform.Host");
        _logger.LogRequestTracingEvent("GET", "/healthz", "act789");

        _logger.Logs.Should().BeEmpty();
    }

    private class TestLogger : ILogger
    {
        public List<LogEntry> Logs { get; } = new();
        public LogLevel EnabledLevel { get; set; } = LogLevel.Trace;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= EnabledLevel;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            Logs.Add(new LogEntry(logLevel, eventId, formatter(state, exception), state));
        }

        public record LogEntry(LogLevel Level, EventId EventId, string Message, object? State);
    }
}
