using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Commands;
using Cadence.Kernel.Time;

namespace Cadence.Kernel.Application.Messaging;

/// <summary>Capabilities for <c>bc-12</c> clinical messaging and deferred operations.</summary>
public static class InboundMessagingCapabilities
{
    public const string ProcessInboundMessage = "messaging.inbound.process";
}

/// <summary>Kernel domain errors for <c>WORK-FEAT-774</c>.</summary>
public static class InboundMessagingErrors
{
    public static readonly KernelError Unauthorized =
        new("K.Messaging.Unauthorized", 403, "Caller or worker lacks authority to process inbound clinical messages.");

    public static readonly KernelError MessageNotFound =
        new("K.Messaging.MessageNotFound", 404, "The queued inbound message was not found.");

    public static readonly KernelError AlreadyProcessingOrCompleted =
        new("K.Messaging.AlreadyProcessingOrCompleted", 409, "Message is already being processed or has already been archived.");
}

/// <summary>Lifecycle and terminal outcome of a queued inbound message (<c>WORK-FEAT-774</c>).</summary>
public enum InboundMessageOutcomeKind
{
    Queued,
    Processing,
    Archived,
    ParseError,
}

/// <summary>An inbound clinical message queued for authorized worker processing.</summary>
public sealed class InboundMessageRecord
{
    public InboundMessageRecord(Guid messageId, TenantId tenantId, string rawPayload)
    {
        MessageId = messageId;
        TenantId = tenantId;
        RawPayload = rawPayload;
        Outcome = InboundMessageOutcomeKind.Queued;
    }

    public Guid MessageId { get; }

    public TenantId TenantId { get; }

    public string RawPayload { get; }

    public InboundMessageOutcomeKind Outcome { get; private set; }

    public string? ErrorDetail { get; private set; }

    public string? ProcessedBy { get; private set; }

    public DateTimeOffset? ProcessedAt { get; private set; }

    public int ArchivedOutcomeCount { get; private set; }

    public int ParseErrorOutcomeCount { get; private set; }

    internal bool TryClaimProcessing()
    {
        if (Outcome is InboundMessageOutcomeKind.Processing or InboundMessageOutcomeKind.Archived)
        {
            return false;
        }

        Outcome = InboundMessageOutcomeKind.Processing;
        return true;
    }

    internal void MarkArchived(string actorId, DateTimeOffset at)
    {
        Outcome = InboundMessageOutcomeKind.Archived;
        ErrorDetail = null;
        ProcessedBy = actorId;
        ProcessedAt = at;
        ArchivedOutcomeCount++;
    }

    internal void MarkParseError(string errorDetail, string actorId, DateTimeOffset at)
    {
        Outcome = InboundMessageOutcomeKind.ParseError;
        ErrorDetail = errorDetail;
        ProcessedBy = actorId;
        ProcessedAt = at;
        ParseErrorOutcomeCount++;
    }
}

/// <summary>Result of parsing an inbound clinical message payload.</summary>
public sealed record InboundParseResult(bool IsSuccess, string? ErrorDetail = null);

/// <summary>Parser delegate or component invoked by the inbound message processor.</summary>
public interface IInboundMessageParser
{
    InboundParseResult TryParse(string rawPayload);
}

/// <summary>Persistence port for queued inbound messages and durable processing outcomes.</summary>
public interface IInboundMessageStore
{
    Task<InboundMessageRecord?> FindAsync(TenantId tenantId, Guid messageId, CancellationToken ct);

    Task SaveAsync(InboundMessageRecord record, CancellationToken ct);
}

/// <summary>
/// Kernel application service implementing <c>WORK-FEAT-774</c>: persists distinct <c>Archived</c> vs.
/// <c>ParseError</c> outcomes under authorized inbox scope and prevents competing/duplicate success.
/// </summary>
public sealed class InboundMessageProcessorService(
    IInboundMessageStore store,
    IInboundMessageParser parser,
    IClock clock)
{
    /// <summary>Processes a queued inbound message and persists its distinct archive or parse-error outcome.</summary>
    public async Task<CommandResult<InboundMessageRecord>> ProcessMessageAsync(
        TenantId tenantId,
        Guid messageId,
        string workerId,
        IReadOnlySet<string> workerGrants,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(workerGrants);
        if (!workerGrants.Contains(InboundMessagingCapabilities.ProcessInboundMessage))
        {
            return InboundMessagingErrors.Unauthorized;
        }

        var message = await store.FindAsync(tenantId, messageId, ct).ConfigureAwait(false);
        if (message is null)
        {
            return InboundMessagingErrors.MessageNotFound;
        }

        if (!message.TryClaimProcessing())
        {
            return InboundMessagingErrors.AlreadyProcessingOrCompleted;
        }

        var parseResult = parser.TryParse(message.RawPayload);
        var at = clock.UtcNow;
        if (parseResult.IsSuccess)
        {
            message.MarkArchived(workerId, at);
        }
        else
        {
            message.MarkParseError(parseResult.ErrorDetail ?? "Malformed inbound payload.", workerId, at);
        }

        await store.SaveAsync(message, ct).ConfigureAwait(false);
        return CommandResult<InboundMessageRecord>.Success(message);
    }
}
