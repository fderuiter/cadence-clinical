using System;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json;

namespace Cadence.Apps.Payments.Domain;

public class HoldbackReserve
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string StudyId { get; set; } = string.Empty;
    public string SiteId { get; set; } = string.Empty;
    public string ContractId { get; set; } = string.Empty;
    public string PayableId { get; set; } = string.Empty;
    public decimal HoldbackAmount { get; set; }
    public string Currency { get; set; } = "USD";
    public string Status { get; set; } = "HELD";
    public string? ReleaseAuthorizedBy { get; set; }
    public DateTimeOffset? ReleaseAuthorizedAt { get; set; }
    public string? DmSignoffBy { get; set; }
    public DateTimeOffset? DmSignoffAt { get; set; }
    public string? QualitySignoffBy { get; set; }
    public DateTimeOffset? QualitySignoffAt { get; set; }
    public string? ReleaseNotes { get; set; }
    public required DateTimeOffset CreatedAt { get; set; }
    public required string CreatedBy { get; set; }
    public required DateTimeOffset UpdatedAt { get; set; }
    public string? ReasonForChange { get; set; }
    public int VersionIndex { get; set; } = 1;
}
