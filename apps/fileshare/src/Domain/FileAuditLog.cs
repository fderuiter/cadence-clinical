using System;

using Cadence.Core.Domain;

namespace Cadence.Apps.Fileshare.Domain;

public sealed class FileAuditLog : AggregateRoot<string>
{
    public string FileRecordId { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string UserId { get; set; } = string.Empty;
    public required DateTimeOffset Timestamp { get; set; }
    public string? Detail { get; set; }

    public FileAuditLog() : base(Guid.NewGuid().ToString()) { }
    public FileAuditLog(string id) : base(id) { }
}
