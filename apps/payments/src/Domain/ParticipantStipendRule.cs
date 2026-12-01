using System;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json;

namespace Cadence.Apps.Payments.Domain;

public class ParticipantStipendRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string StudyId { get; set; } = string.Empty;
    public string VisitCode { get; set; } = string.Empty;
    public string VisitName { get; set; } = string.Empty;
    public string? ProcedureCode { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "USD";
    public bool RequiresVerification { get; set; } = true;
    public bool Taxable { get; set; }
    public decimal? AntiCoercionCap { get; set; }
    public decimal? AutoDisbursementThreshold { get; set; }
    public bool IsMilestone { get; set; }
    public string? MilestoneCode { get; set; }
    public bool IsActive { get; set; } = true;
    public required DateTimeOffset CreatedAt { get; set; }
    public required string CreatedBy { get; set; }
    public required DateTimeOffset UpdatedAt { get; set; }
    public string? ReasonForChange { get; set; }
    public int VersionIndex { get; set; } = 1;
}
