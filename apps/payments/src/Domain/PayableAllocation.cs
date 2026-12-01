using System;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json;

namespace Cadence.Apps.Payments.Domain;

public class PayableAllocation
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string PayableId { get; set; } = string.Empty;
    public string PayeeId { get; set; } = string.Empty;
    public string PayeeName { get; set; } = string.Empty;
    public string PayeeRole { get; set; } = string.Empty;
    public decimal AllocationPercentage { get; set; }
    public decimal GrossShare { get; set; }
    public decimal WithholdingShare { get; set; }
    public decimal NetShare { get; set; }
    public string Currency { get; set; } = "USD";
    public string Status { get; set; } = "ALLOCATED";
    public required DateTimeOffset CreatedAt { get; set; }
    public required string CreatedBy { get; set; }
    public required DateTimeOffset UpdatedAt { get; set; }
    public string? ReasonForChange { get; set; }
    public int VersionIndex { get; set; } = 1;
}
