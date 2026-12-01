using System;
using System.Collections.Generic;

namespace Cadence.Apps.Interop.Domain;

public class BiostatExportAuditLog
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public required DateTimeOffset Timestamp { get; set; }
    public string UserId { get; set; } = string.Empty;
    public string UserRole { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string StudyId { get; set; } = string.Empty;
    public string? ProgramId { get; set; }
    public string? SnapshotId { get; set; }
    public bool IsUnblinded { get; set; }
    public string? LockTokenId { get; set; }
    public string DetailsJson { get; set; } = "{}";
    public string Sha256Hash { get; set; } = string.Empty;
    public required DateTimeOffset CreatedAt { get; set; }
}
