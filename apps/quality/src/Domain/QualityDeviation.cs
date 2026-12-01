using System;

using Cadence.Core.Domain;

namespace Cadence.Apps.Quality.Domain;

public sealed class QualityDeviation : AggregateRoot<string>
{
    public string StudyId { get; set; } = string.Empty;
    public string? SiteId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Severity { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public bool IsProtocolViolation { get; set; }

    public QualityDeviation() : base(Guid.NewGuid().ToString()) { }
    public QualityDeviation(string id) : base(id) { }
}
