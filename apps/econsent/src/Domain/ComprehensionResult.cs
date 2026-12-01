using System;
using System.Security.Cryptography;
using System.Text;

namespace Cadence.Apps.Econsent.Domain;

public class ComprehensionResult
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string TemplateId { get; set; } = string.Empty;
    public int VersionIndex { get; set; }
    public string SubjectPseudonym { get; set; } = string.Empty;
    public string QuestionsJson { get; set; } = "[]";
    public string ExpectedAnswersJson { get; set; } = "{}";
    public string ThresholdPolicyJson { get; set; } = "{}";
    public string SubmittedAnswersJson { get; set; } = "{}";
    public bool Passed { get; set; }
    public decimal Score { get; set; }
    public required DateTimeOffset CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
}
