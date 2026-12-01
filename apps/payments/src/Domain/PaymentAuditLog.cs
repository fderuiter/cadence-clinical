using System;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json;

namespace Cadence.Apps.Payments.Domain;

public class PaymentAuditLog
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string EntityType { get; set; } = string.Empty;
    public string EntityId { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string? PreviousStateJson { get; set; }
    public string? NewStateJson { get; set; }
    public string? Details { get; set; }
    public string UserId { get; set; } = string.Empty;
    public string UserRoles { get; set; } = string.Empty;
    public required DateTimeOffset CreatedAt { get; set; }
    public required string CreatedBy { get; set; }
    public string? ReasonForChange { get; set; }
    public int VersionIndex { get; set; } = 1;
}
