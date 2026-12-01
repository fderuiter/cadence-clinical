using System;
using System.Security.Cryptography;
using System.Text;

namespace Cadence.Apps.Econsent.Domain;

public class EtmfArchivalDelivery
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Status { get; set; } = "PENDING";
    public int Attempts { get; set; } = 0;
    public string? LastError { get; set; }
    public DateTimeOffset? NextRetryAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public bool RetryEligible { get; set; } = true;
    public string CorrelationId { get; set; } = string.Empty;
    public string TemplateId { get; set; } = string.Empty;
    public int VersionIndex { get; set; }
    public string SubjectPseudonym { get; set; } = string.Empty;
    public string StudyId { get; set; } = string.Empty;
    public string? SiteId { get; set; }
    public string ArtifactContent { get; set; } = string.Empty;
    public string? EtmfDocumentId { get; set; }
    public required DateTimeOffset CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
}
