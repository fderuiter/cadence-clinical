using System;

namespace Cadence.Apps.Imaging.Domain;

public class ImagingAdjudicationSession
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string? StudyEnvelopeId { get; set; }
    public string StudyId { get; set; } = string.Empty;
    public string SiteId { get; set; } = string.Empty;
    public string SubjectId { get; set; } = string.Empty;
    public string TimepointName { get; set; } = string.Empty;
    public string AssessmentCriteria { get; set; } = "RECIST_1_1";
    public string Reader1Id { get; set; } = string.Empty;
    public string Reader1Name { get; set; } = "Reader 1";
    public string Reader1Status { get; set; } = "PENDING";
    public string? Reader1AssessmentJson { get; set; }
    public string Reader2Id { get; set; } = string.Empty;
    public string Reader2Name { get; set; } = "Reader 2";
    public string Reader2Status { get; set; } = "PENDING";
    public string? Reader2AssessmentJson { get; set; }
    public string? AdjudicatorId { get; set; }
    public string? AdjudicatorName { get; set; } = "Adjudication Committee Chair";
    public string? AdjudicatorAssessmentJson { get; set; }
    public double SldDiscordanceDelta { get; set; }
    public bool IsResponseDiscordant { get; set; }
    public string DiscordanceReasonsJson { get; set; } = "[]";
    public string WorkflowStatus { get; set; } = "PENDING_PRIMARY_READS";
    public string? FinalConsensusResponse { get; set; }
    public double? FinalConsensusSldMm { get; set; }
    public string? BindingReader { get; set; }
    public string? AdjudicationRationale { get; set; }
    public string? ElectronicSignatureJson { get; set; }
    public DateTimeOffset? LockedAt { get; set; }
    public string? LockedBy { get; set; }
    public string SessionDigest { get; set; } = string.Empty;
    public string TenantId { get; set; } = string.Empty;
    public required DateTimeOffset CreatedAt { get; set; }
    public required string CreatedBy { get; set; }
    public required DateTimeOffset UpdatedAt { get; set; }
    public string? ReasonForChange { get; set; }
    public int VersionIndex { get; set; } = 1;
}
