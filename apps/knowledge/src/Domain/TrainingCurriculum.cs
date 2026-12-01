using System;

using Cadence.Kernel;
using Cadence.Kernel.Tenancy;

namespace Cadence.Apps.Knowledge.Domain;

public class TrainingCurriculum
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public TenantId TenantId { get; set; }
    public KernelStudyCode StudyId { get; set; }
    public string ProtocolVersion { get; set; } = "1.0";
    public int ProtocolVersionNumber { get; set; } = 1;
    public string QualificationCode { get; set; } = "protocol_training";
    public double PassingScore { get; set; } = 0.8;
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? ModulesJson { get; set; }
    public string? QuizQuestionsJson { get; set; }
    public bool IsActive { get; set; } = true;
    public required DateTimeOffset CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
}
