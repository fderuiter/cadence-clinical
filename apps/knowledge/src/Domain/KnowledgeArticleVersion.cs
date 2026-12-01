using System;

using Cadence.Database.Temporal;

using NpgsqlTypes;

namespace Cadence.Apps.Knowledge.Domain;

public class KnowledgeArticleVersion
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string ArticleId { get; set; } = string.Empty;
    public int VersionIndex { get; set; }
    public string VersionLabel { get; set; } = string.Empty;
    public string StatusAtSnapshot { get; set; } = string.Empty;
    public string BodyMarkdown { get; set; } = string.Empty;
    public string? BodyHtml { get; set; }
    public bool IsLocked { get; set; }
    public required DateTimeOffset CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
}
