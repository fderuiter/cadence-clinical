using System;

using Cadence.Core.Domain;

namespace Cadence.Apps.Tickets.Domain;

public class TicketAuditLog
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string? TicketId { get; set; }
    public required DateTimeOffset CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string? ReasonForChange { get; set; }
    public int VersionIndex { get; set; } = 1;
    public string Action { get; set; } = string.Empty;
    public string Details { get; set; } = string.Empty;
    public string? RecordId { get; set; }
}
