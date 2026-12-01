using System;
using System.Collections.Generic;

namespace Cadence.Apps.Interop.Domain;

public class StatisticalProgram
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string StudyId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Language { get; set; } = "PYTHON";
    public string Version { get; set; } = "1.0.0";
    public string SourceCode { get; set; } = string.Empty;
    public string CodeHash { get; set; } = string.Empty;
    public string? LockfileContent { get; set; }
    public string LockType { get; set; } = "UV_LOCK";
    public string LockDigest { get; set; } = string.Empty;
    public string? TargetDomain { get; set; }
    public required DateTimeOffset CreatedAt { get; set; }
    public required string CreatedBy { get; set; }
    public string ReasonForChange { get; set; } = "Initial program authoring";
    public int VersionIndex { get; set; } = 1;
}
