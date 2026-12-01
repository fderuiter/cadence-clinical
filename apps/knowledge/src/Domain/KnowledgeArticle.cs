using System;

using Cadence.Database.Temporal;

using NpgsqlTypes;

namespace Cadence.Apps.Knowledge.Domain;

public class KnowledgeArticle
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Slug { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string CategoryId { get; set; } = string.Empty;
    public string Status { get; set; } = "DRAFT";
    public int VersionIndex { get; set; } = 1;
    public string VersionLabel { get; set; } = "1.0";
    public string? CurrentPublishedVersionId { get; set; }
    public string? Tags { get; set; }
    public string AuthorUserId { get; set; } = string.Empty;
    public string? LastEditedBy { get; set; }
    public string? ApprovedBy { get; set; }
    public bool IsDeleted { get; set; }
    public required DateTimeOffset CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
}
