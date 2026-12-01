using System;

using Cadence.Core.Domain;

namespace Cadence.Apps.Tickets.Domain;

public class TicketComment
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string TicketId { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public string Visibility { get; set; } = "PUBLIC";
    public required DateTimeOffset CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
    public int VersionIndex { get; set; } = 1;
}
