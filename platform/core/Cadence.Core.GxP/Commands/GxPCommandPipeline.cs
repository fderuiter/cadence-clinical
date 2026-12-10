using System;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Time;

using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Core.GxP.Commands;

/// <summary>Base contract for audited GxP write commands (K-TX-1, K-PROV-1).</summary>
/// <typeparam name="TResult">Command result payload type.</typeparam>
[SuppressMessage("SonarAnalyzer.CSharp", "S2326", Justification = "Marker type parameter binds each command contract to its strongly-typed result for IGxPCommandDispatcher.")]
public interface IGxPCommand<TResult>
{
    /// <summary>Tenant scope identifier for the command.</summary>
    ClinicalTenantId TenantId { get; }

    /// <summary>Authenticated non-system actor identifier.</summary>
    string ActorId { get; }

    /// <summary>Mandatory 21 CFR Part 11 reason for change.</summary>
    string ReasonForChange { get; }

    /// <summary>Optional idempotency key for safe retries.</summary>
    string? IdempotencyKey { get; }
}

/// <summary>Structured outcome for a dispatched <see cref="IGxPCommand{TResult}"/>.</summary>
/// <typeparam name="TResult">Command result payload type.</typeparam>
/// <param name="IsSuccess">True when the command succeeded.</param>
/// <param name="Value">Result payload when <paramref name="IsSuccess"/> is true.</param>
/// <param name="ErrorCode">Machine-readable error code when <paramref name="IsSuccess"/> is false.</param>
/// <param name="ErrorMessage">Human-readable error detail when <paramref name="IsSuccess"/> is false.</param>
public sealed record GxPCommandResult<TResult>(
    bool IsSuccess,
    TResult? Value,
    string? ErrorCode,
    string? ErrorMessage)
{
    /// <summary>Creates a successful command result.</summary>
    /// <param name="value">Result value.</param>
    public static GxPCommandResult<TResult> Success(TResult value) => new(true, value, null, null);

    /// <summary>Creates a failed command result.</summary>
    /// <param name="errorCode">Machine-readable error code.</param>
    /// <param name="errorMessage">Human-readable error message.</param>
    public static GxPCommandResult<TResult> Failure(string errorCode, string errorMessage) =>
        new(false, default, errorCode, errorMessage);
}

/// <summary>Handler implementing a specific <see cref="IGxPCommand{TResult}"/>.</summary>
/// <typeparam name="TCommand">Concrete command type.</typeparam>
/// <typeparam name="TResult">Command result payload type.</typeparam>
public interface IGxPCommandHandler<in TCommand, TResult>
    where TCommand : IGxPCommand<TResult>
{
    /// <summary>Executes <paramref name="command"/>.</summary>
    /// <param name="command">Validated command instance.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<GxPCommandResult<TResult>> HandleAsync(TCommand command, CancellationToken cancellationToken);
}

/// <summary>Central GxP command dispatcher enforcing actor, reason-for-change, idempotency, and Merkle audit recording.</summary>
public interface IGxPCommandDispatcher
{
    /// <summary>Validates, dispatches, and audits <paramref name="command"/>.</summary>
    /// <typeparam name="TCommand">Concrete command type.</typeparam>
    /// <typeparam name="TResult">Command result payload type.</typeparam>
    /// <param name="command">Command to execute.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<GxPCommandResult<TResult>> DispatchAsync<TCommand, TResult>(
        TCommand command,
        CancellationToken cancellationToken)
        where TCommand : IGxPCommand<TResult>;
}

internal sealed class GxPCommandIdempotencyStore
{
    private readonly ConcurrentDictionary<string, object> _completed = new(StringComparer.Ordinal);

    public bool TryGet<TResult>(string key, out GxPCommandResult<TResult>? cached)
    {
        if (_completed.TryGetValue(key, out object? raw) && raw is GxPCommandResult<TResult> typed)
        {
            cached = typed;
            return true;
        }

        cached = null;
        return false;
    }

    public void Store<TResult>(string key, GxPCommandResult<TResult> result)
    {
        _completed.TryAdd(key, result);
    }
}

internal sealed class GxPCommandDispatcher(
    IServiceProvider serviceProvider,
    IGxPMerkleAuditService auditService,
    IGxPClock clock,
    GxPCommandIdempotencyStore idempotencyStore) : IGxPCommandDispatcher
{
    public async Task<GxPCommandResult<TResult>> DispatchAsync<TCommand, TResult>(
        TCommand command,
        CancellationToken cancellationToken)
        where TCommand : IGxPCommand<TResult>
    {
        ArgumentNullException.ThrowIfNull(command);

        if (command.TenantId.IsEmpty)
        {
            return GxPCommandResult<TResult>.Failure("GXP.TENANT_REQUIRED", "A non-empty tenant identifier is required.");
        }

        if (string.IsNullOrWhiteSpace(command.ActorId)
            || string.Equals(command.ActorId.Trim(), "system", StringComparison.OrdinalIgnoreCase))
        {
            return GxPCommandResult<TResult>.Failure(
                "GXP.ACTOR_INVALID",
                "An authenticated non-system actor identifier is required for GxP commands.");
        }

        if (string.IsNullOrWhiteSpace(command.ReasonForChange))
        {
            return GxPCommandResult<TResult>.Failure(
                "GXP.REASON_REQUIRED",
                "A non-empty reason for change is required for 21 CFR Part 11 compliance.");
        }

        string? idempotencyKey = string.IsNullOrWhiteSpace(command.IdempotencyKey)
            ? null
            : $"{command.TenantId.Value:D}:{typeof(TCommand).FullName}:{command.IdempotencyKey.Trim()}";

        if (idempotencyKey is not null && idempotencyStore.TryGet<TResult>(idempotencyKey, out var cached) && cached is not null)
        {
            return cached;
        }

        var handler = serviceProvider.GetService<IGxPCommandHandler<TCommand, TResult>>();
        if (handler is null)
        {
            return GxPCommandResult<TResult>.Failure(
                "GXP.HANDLER_NOT_FOUND",
                $"No handler is registered for command '{typeof(TCommand).Name}'.");
        }

        GxPCommandResult<TResult> result = await handler.HandleAsync(command, cancellationToken).ConfigureAwait(false);
        if (result.IsSuccess)
        {
            string entityName = typeof(TCommand).Name;
            string entityKey = command.IdempotencyKey?.Trim() is { Length: > 0 } key ? key : Guid.CreateVersion7().ToString("D");
            string payloadJson = JsonSerializer.Serialize(new
            {
                command = entityName,
                idempotency_key = command.IdempotencyKey,
                succeeded = true,
            });

            await auditService.AppendAsync(new GxPAuditEntryInput(
                command.TenantId,
                command.ActorId.Trim(),
                "COMMAND",
                entityName,
                entityKey,
                command.ReasonForChange.Trim(),
                payloadJson,
                clock.UtcNow), cancellationToken).ConfigureAwait(false);

            if (idempotencyKey is not null)
            {
                idempotencyStore.Store(idempotencyKey, result);
            }
        }

        return result;
    }
}
