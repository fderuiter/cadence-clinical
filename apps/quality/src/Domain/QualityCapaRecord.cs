using System;

using Cadence.Core.Domain;

namespace Cadence.Apps.Quality.Domain;

public sealed class QualityCapaRecord : AggregateRoot<string>
{
    public string DeviationId { get; set; } = string.Empty;
    public string? RcaId { get; set; }
    public string CapaType { get; set; } = string.Empty;
    public string ActionPlan { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string? PreventiveMeasures { get; set; }
    public DateTimeOffset? TargetCompletionDate { get; set; }
    public string StudyId { get; set; } = string.Empty;
    public string? SiteId { get; set; }

    public QualityCapaRecord() : base(Guid.NewGuid().ToString()) { }
    public QualityCapaRecord(string id) : base(id) { }
}
