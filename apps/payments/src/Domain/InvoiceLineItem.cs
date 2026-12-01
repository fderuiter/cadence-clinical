using System;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json;

namespace Cadence.Apps.Payments.Domain;

public class InvoiceLineItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string InvoiceId { get; set; } = string.Empty;
    public string? PayableId { get; set; }
    public string SubjectId { get; set; } = string.Empty;
    public string VisitCode { get; set; } = string.Empty;
    public string? ProcedureCode { get; set; }
    public string? ProcedureName { get; set; }
    public decimal BaseAmount { get; set; }
    public decimal OverheadAmount { get; set; }
    public decimal PatientStipend { get; set; }
    public decimal TravelReimbursement { get; set; }
    public decimal GrossAmount { get; set; }
    public decimal WithholdingRate { get; set; } = 10.0m;
    public decimal WithholdingAmount { get; set; }
    public decimal NetAmount { get; set; }
    public string Currency { get; set; } = "USD";
    public required DateTimeOffset CreatedAt { get; set; }
    public required string CreatedBy { get; set; }
    public required DateTimeOffset UpdatedAt { get; set; }
    public string? ReasonForChange { get; set; }
    public int VersionIndex { get; set; } = 1;
}
