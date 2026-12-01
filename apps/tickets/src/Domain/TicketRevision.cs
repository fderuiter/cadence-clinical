using System;

using Cadence.Core.Domain;

namespace Cadence.Apps.Tickets.Domain;

public class TicketRevision
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string TicketId { get; set; } = string.Empty;
    public int RevisionNumber { get; set; }
    public string Reference { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Category { get; set; } = "OTHER";
    public string Priority { get; set; } = "LOW";
    public TicketStatus Status { get; set; } = TicketStatus.OPEN;
    public string GxpSeverity { get; set; } = "NOT_APPLICABLE";
    public string? AssigneeUser { get; set; }
    public string? AssigneeRole { get; set; }
    public string? StudyCode { get; set; }
    public string? SiteCode { get; set; }
    public string? RootCauseCategory { get; set; }
    public string? RootCauseSummary { get; set; }
    public string? ResolutionCode { get; set; }
    public DateTimeOffset? SlaTargetAt { get; set; }
    public string? ContextPayload { get; set; }
    public required DateTimeOffset RecordedAt { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;

    public static TicketRevision FromTicket(Ticket ticket, DateTimeOffset recordedAt, string recordedBy) =>
        new()
        {
            TicketId = ticket.Id,
            RevisionNumber = ticket.VersionIndex,
            Reference = ticket.Reference,
            Title = ticket.Title,
            Description = ticket.Description,
            Category = ticket.Category,
            Priority = ticket.Priority,
            Status = ticket.Status,
            GxpSeverity = ticket.GxpSeverity,
            AssigneeUser = ticket.AssigneeUser,
            AssigneeRole = ticket.AssigneeRole,
            StudyCode = ticket.StudyId,
            SiteCode = ticket.SiteId,
            RootCauseCategory = ticket.RootCauseCategory,
            RootCauseSummary = ticket.RootCauseSummary,
            ResolutionCode = ticket.ResolutionCode,
            SlaTargetAt = ticket.SlaTargetAt,
            ContextPayload = ticket.ContextPayload,
            RecordedAt = recordedAt,
            RecordedBy = recordedBy,
            ReasonForChange = ticket.ReasonForChange,
        };
}
