using System;

using Cadence.Database.Temporal;

using NpgsqlTypes;

namespace Cadence.Apps.Knowledge.Domain;

public class ProtocolKnowledgeChunk
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string DocumentId { get; set; } = string.Empty;
    public string StudyId { get; set; } = string.Empty;
    public string ProtocolVersion { get; set; } = string.Empty;
    public string DocumentType { get; set; } = "PROTOCOL";
    public string? SectionNumber { get; set; }
    public string SectionTitle { get; set; } = string.Empty;
    public int PageNumber { get; set; }
    public int ChunkIndex { get; set; }
    public string ChunkText { get; set; } = string.Empty;
    public string? EmbeddingJson { get; set; }
    public int TokenCount { get; set; }
    public bool IsApproved { get; set; } = true;
    public required DateTimeOffset CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
    public int VersionIndex { get; set; } = 1;
}
