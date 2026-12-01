using System;

using Cadence.Core.Domain;

namespace Cadence.Apps.Safety.Domain;

public class SafetyCaseIcsr
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string WorldwideUniqueCaseId { get; set; } = string.Empty;
    public string PatientId { get; set; } = string.Empty;
    public string CaseDataJson { get; set; } = "{}";
    public required DateTimeOffset CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
    public int VersionIndex { get; set; } = 1;
}
