using System;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json;

namespace Cadence.Apps.Payments.Domain;

public class ErpSyncLog
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string InvoiceId { get; set; } = string.Empty;
    public string ErpSystem { get; set; } = string.Empty;
    public string SyncDirection { get; set; } = "OUTBOUND_EXPORT";
    public string Status { get; set; } = "PENDING";
    public string? PayloadJson { get; set; }
    public string? ResponseDataJson { get; set; }
    public string? ExternalReference { get; set; }
    public bool Reconciled { get; set; }
    public required DateTimeOffset CreatedAt { get; set; }
    public required string CreatedBy { get; set; }
    public string? ReasonForChange { get; set; }
    public int VersionIndex { get; set; } = 1;
}
