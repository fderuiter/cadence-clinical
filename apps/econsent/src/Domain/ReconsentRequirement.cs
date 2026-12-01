using System;
using System.Security.Cryptography;
using System.Text;

namespace Cadence.Apps.Econsent.Domain;

public class ReconsentRequirement
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string StudyId { get; set; } = string.Empty;
    public string? SiteId { get; set; }
    public string TemplateId { get; set; } = string.Empty;
    public int PriorVersionIndex { get; set; }
    public int NewVersionIndex { get; set; }
    public string SubjectPseudonym { get; set; } = string.Empty;
    public string Status { get; set; } = "PENDING";
    public string ChangeSummary { get; set; } = string.Empty;
    public string SubstantiveChangesJson { get; set; } = "[]";
    public DateTimeOffset? DeadlineAt { get; set; }
    public string? CompletedConsentId { get; set; }
    public required DateTimeOffset CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
}
