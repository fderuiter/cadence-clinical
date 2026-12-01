using System;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json;

namespace Cadence.Apps.Payments.Domain;

public class FeeSchedule
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string ContractId { get; set; } = string.Empty;
    public string VisitCode { get; set; } = string.Empty;
    public string? ActivityId { get; set; }
    public string? FormId { get; set; }
    public string ProcedureCode { get; set; } = string.Empty;
    public string ProcedureName { get; set; } = string.Empty;
    public decimal BaseAmount { get; set; }
    public decimal OverheadPercentage { get; set; }
    public decimal WithholdingPercentage { get; set; } = 10.0m;
    public decimal PatientStipend { get; set; }
    public decimal TravelReimbursement { get; set; }
    public bool RequiresSdv { get; set; }
    public bool IsActive { get; set; } = true;
    public required DateTimeOffset CreatedAt { get; set; }
    public required string CreatedBy { get; set; }
    public required DateTimeOffset UpdatedAt { get; set; }
    public string? ReasonForChange { get; set; }
    public int VersionIndex { get; set; } = 1;
}
