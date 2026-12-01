using System;

using Cadence.Core.Domain;

namespace Cadence.Apps.Fileshare.Domain;

public sealed class PlaybackAuditLog : AggregateRoot<string>
{
    public string FileRecordId { get; set; } = string.Empty;
    public string Event { get; set; } = string.Empty;
    public string Source { get; set; } = "internal";
    public string SessionId { get; set; } = string.Empty;
    public string UserId { get; set; } = string.Empty;
    public required DateTimeOffset Timestamp { get; set; }

    public PlaybackAuditLog() : base(Guid.NewGuid().ToString()) { }
    public PlaybackAuditLog(string id) : base(id) { }
}
