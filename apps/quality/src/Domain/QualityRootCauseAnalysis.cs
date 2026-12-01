using System;

using Cadence.Core.Domain;

namespace Cadence.Apps.Quality.Domain;

public sealed class QualityRootCauseAnalysis : AggregateRoot<string>
{
    public string DeviationId { get; set; } = string.Empty;
    public string Methodology { get; set; } = string.Empty;
    public string InvestigationDetails { get; set; } = string.Empty;
    public string RootCauseSummary { get; set; } = string.Empty;
    public string StudyId { get; set; } = string.Empty;
    public string? SiteId { get; set; }

    public QualityRootCauseAnalysis() : base(Guid.NewGuid().ToString()) { }
    public QualityRootCauseAnalysis(string id) : base(id) { }
}
