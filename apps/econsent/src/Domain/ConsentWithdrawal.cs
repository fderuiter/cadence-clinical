using System;
using System.Security.Cryptography;
using System.Text;

namespace Cadence.Apps.Econsent.Domain;

public class ConsentWithdrawal
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string StudyId { get; set; } = string.Empty;
    public string SiteId { get; set; } = string.Empty;
    public string SubjectPseudonym { get; set; } = string.Empty;
    public string TemplateId { get; set; } = string.Empty;
    public required DateTimeOffset WithdrawalDate { get; set; }
    public string ReasonCategory { get; set; } = string.Empty;
    public string ReasonDetail { get; set; } = string.Empty;
    public string Scope { get; set; } = "STOP_ALL_DATA_COLLECTION";
    public bool AcknowledgedByInvestigator { get; set; }
    public string? InvestigatorId { get; set; }
    public required DateTimeOffset CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
}
