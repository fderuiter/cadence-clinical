using System;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json;

namespace Cadence.Apps.Payments.Domain;

public class RemittanceAdvice
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string RemittanceNumber { get; set; } = string.Empty;
    public string InvoiceId { get; set; } = string.Empty;
    public string StudyId { get; set; } = string.Empty;
    public string SiteId { get; set; } = string.Empty;
    public string Currency { get; set; } = "USD";
    public decimal GrossAmount { get; set; }
    public decimal OverheadAmount { get; set; }
    public decimal HoldbackAmount { get; set; }
    public decimal NetAmount { get; set; }
    public string PdfSha256Hash { get; set; } = string.Empty;
    public string? PdfContent { get; set; }
    public bool IsSealed { get; set; } = true;
    public bool IsSigned { get; set; }
    public string? SignedBy { get; set; }
    public DateTimeOffset? SignedAt { get; set; }
    public string? SignerRole { get; set; }
    public string? SignatureManifestJson { get; set; }
    public string? DispatchedTo { get; set; }
    public DateTimeOffset? DispatchedAt { get; set; }
    public string DispatchStatus { get; set; } = "PENDING";
    public required DateTimeOffset CreatedAt { get; set; }
    public required string CreatedBy { get; set; }
    public required DateTimeOffset UpdatedAt { get; set; }
    public string? ReasonForChange { get; set; }
    public int VersionIndex { get; set; } = 1;
}
