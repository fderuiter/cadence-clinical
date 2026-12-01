using System;

using Cadence.Database.Temporal;

using NpgsqlTypes;

namespace Cadence.Apps.Knowledge.Domain;

public class ContextualHelpMapping
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string RoutePattern { get; set; } = string.Empty;
    public string? Persona { get; set; }
    public string ArticleId { get; set; } = string.Empty;
    public string? SectionAnchor { get; set; }
    public int Priority { get; set; } = 100;
    public bool IsActive { get; set; } = true;
    public required DateTimeOffset CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
    public int VersionIndex { get; set; } = 1;
}
