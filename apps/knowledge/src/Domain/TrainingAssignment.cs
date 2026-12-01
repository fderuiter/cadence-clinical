using System;

using Cadence.Kernel;
using Cadence.Kernel.Tenancy;

namespace Cadence.Apps.Knowledge.Domain;

public class TrainingAssignment
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public TenantId TenantId { get; set; }
    public string CurriculumId { get; set; } = string.Empty;
    public KernelStudyCode StudyId { get; set; }
    public KernelSiteCode SiteId { get; set; }
    public string UserId { get; set; } = string.Empty;
    public string UserName { get; set; } = string.Empty;
    public string UserRole { get; set; } = string.Empty;
    public string Status { get; set; } = "PENDING";
    public string? BatchTransactionId { get; set; }
    public double? QuizScore { get; set; }
    public int TimeSpentSeconds { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public string? EtmfDocumentId { get; set; }
    public string? KernelArtifactVersionRef { get; set; }
    public string? KernelQualificationRef { get; set; }
    public required DateTimeOffset CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
}
