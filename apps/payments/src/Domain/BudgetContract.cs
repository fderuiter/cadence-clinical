using System;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json;

namespace Cadence.Apps.Payments.Domain;

public class BudgetContract
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string StudyId { get; set; } = string.Empty;
    public string SiteId { get; set; } = string.Empty;
    public string ContractName { get; set; } = string.Empty;
    public string TierLevel { get; set; } = "TIER_1_ACADEMIC";
    public string Currency { get; set; } = "USD";
    public decimal TotalBudget { get; set; }
    public decimal OverheadPercentage { get; set; }
    public decimal WithholdingPercentage { get; set; } = 10.0m;
    public string? EffectiveDate { get; set; }
    public string Status { get; set; } = "ACTIVE";
    public bool IsActive { get; set; } = true;
    public required DateTimeOffset CreatedAt { get; set; }
    public required string CreatedBy { get; set; }
    public required DateTimeOffset UpdatedAt { get; set; }
    public string? ReasonForChange { get; set; }
    public int VersionIndex { get; set; } = 1;
}
