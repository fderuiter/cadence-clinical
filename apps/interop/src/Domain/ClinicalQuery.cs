using System;

namespace Cadence.Apps.Interop.Domain;

public class ClinicalQuery
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string StudyId { get; set; } = string.Empty;
    public string SubjectId { get; set; } = string.Empty;
    public string? VisitId { get; set; }
    public string? Domain { get; set; }
    public string TestCode { get; set; } = string.Empty;
    public string Status { get; set; } = "OPEN";
    public string? Explanation { get; set; }
    public required DateTimeOffset CreatedAt { get; set; }
    public required DateTimeOffset UpdatedAt { get; set; }
}
