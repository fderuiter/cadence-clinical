using System;

using Cadence.Core.Domain;

namespace Cadence.Apps.Safety.Domain;

public class DeviceSafetyInvestigation
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string CaseNumber { get; set; } = string.Empty;
    public string StudyId { get; set; } = string.Empty;
    public string SiteId { get; set; } = string.Empty;
    public string? SubjectId { get; set; }
    public string DeficiencyId { get; set; } = string.Empty;
    public string DeviceName { get; set; } = string.Empty;
    public string DeviceUdiDi { get; set; } = string.Empty;
    public string LotNumber { get; set; } = string.Empty;
    public string? SerialNumber { get; set; }
    public string Classification { get; set; } = "ADE";
    public string Causality { get; set; } = "POSSIBLE";
    public bool IsUsade { get; set; }
    public bool VigilanceReportingRequired { get; set; } = true;
    public int VigilanceDeadlineDays { get; set; } = 15;
    public DateTimeOffset VigilanceDueDate { get; set; }
    public bool NotifiedBodyNotified { get; set; }
    public bool CompetentAuthorityNotified { get; set; }
    public string Status { get; set; } = "OPEN";
    public string? InvestigationNotes { get; set; }
    public string? RootCauseSummary { get; set; }
    public bool CapaRequired { get; set; }
    public string? CapaReference { get; set; }
    public bool FscaRequired { get; set; }
    public string? SafetyPhysicianUserId { get; set; }
    public DateTimeOffset? AdjudicatedAt { get; set; }
    public string? EsignatureManifestId { get; set; }
    public required DateTimeOffset CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
    public int VersionIndex { get; set; } = 1;
}
