using System;
using System.Security.Cryptography;
using System.Text;

namespace Cadence.Apps.Econsent.Domain;

public class ConsentTemplate
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string TemplateId { get; set; } = string.Empty;
    public string StudyId { get; set; } = string.Empty;
    public string TemplateName { get; set; } = string.Empty;
    public string ProtocolVersion { get; set; } = string.Empty;
    public bool IsPublished { get; set; }
    public bool RequiresReconsent { get; set; }
    public int VersionIndex { get; set; } = 1;
    public string ClausesJson { get; set; } = "[]";
    public string WorkflowStepsJson { get; set; } = "[]";
    public required DateTimeOffset CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
}
