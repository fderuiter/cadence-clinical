using System;

using Cadence.Database.Temporal;

using NpgsqlTypes;

namespace Cadence.Apps.Knowledge.Domain;

public class TrainingCurriculum
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string StudyId { get; set; } = string.Empty;
    public string ProtocolVersion { get; set; } = "1.0";
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
    public required DateTimeOffset CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
}
