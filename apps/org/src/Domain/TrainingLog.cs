using System;

using Cadence.Database.Temporal;

using NpgsqlTypes;

namespace Cadence.Apps.Org.Domain;

public class TrainingLog
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string PersonnelId { get; set; } = string.Empty;
    public string SiteId { get; set; } = string.Empty;
    public string StudyId { get; set; } = string.Empty;
    public string TrainingTopic { get; set; } = string.Empty;
    public DateTimeOffset CompletionDate { get; set; }
    public required DateTimeOffset CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
    public int VersionIndex { get; set; } = 1;
    public string? SignatureManifestationJson { get; set; }
    public string? Signer { get; set; }
    public DateTimeOffset? SigningTimestamp { get; set; }
}
