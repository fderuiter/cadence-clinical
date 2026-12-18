using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;

namespace Cadence.Products.Folio.IntegrationTests.Ecrf;

/// <summary>
/// Captures EF Core <see cref="RelationalEventId.CommandExecuted"/> SQL statements issued during an async scope.
/// </summary>
internal sealed class SqlCommandCollector : ILoggerProvider
{
    private readonly AsyncLocal<ConcurrentQueue<string>?> _activeCommands = new();

    public ILogger CreateLogger(string categoryName) =>
        string.Equals(categoryName, "Microsoft.EntityFrameworkCore.Database.Command", StringComparison.Ordinal)
            ? new CommandLogger(_activeCommands)
            : NullLogger.Instance;

    /// <summary>Starts a fresh SQL command capture queue for the current async execution context.</summary>
    public void Reset() => _activeCommands.Value = new ConcurrentQueue<string>();

    /// <summary>Returns a snapshot of SQL commands captured since the last <see cref="Reset"/> call.</summary>
    public IReadOnlyList<string> Snapshot() => _activeCommands.Value is { } active ? [.. active] : [];

    public void Dispose()
    {
    }

    private sealed class CommandLogger(AsyncLocal<ConcurrentQueue<string>?> activeCommands) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => activeCommands.Value is not null;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            ConcurrentQueue<string>? target = activeCommands.Value;
            if (target is null || eventId.Id != RelationalEventId.CommandExecuted.Id)
            {
                return;
            }

            if (state is IEnumerable<KeyValuePair<string, object?>> values)
            {
                string? commandText = values
                    .FirstOrDefault(kv => string.Equals(kv.Key, "commandText", StringComparison.Ordinal))
                    .Value?
                    .ToString();
                if (!string.IsNullOrWhiteSpace(commandText))
                {
                    target.Enqueue(commandText);
                    return;
                }
            }

            target.Enqueue(formatter(state, exception));
        }
    }

    private sealed class NullLogger : ILogger
    {
        public static readonly NullLogger Instance = new();

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => false;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
        }
    }
}
