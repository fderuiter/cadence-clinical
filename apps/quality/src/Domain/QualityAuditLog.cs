using System;

using Cadence.Core.Domain;

namespace Cadence.Apps.Quality.Domain;

public sealed class QualityAuditLog : AggregateRoot<string>
{
    public required DateTimeOffset Timestamp { get; set; }
    public string UserId { get; set; } = string.Empty;
    public string UserRole { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string Details { get; set; } = string.Empty;
    public string? RecordId { get; set; }
    public string? ChangeReason { get; set; }

    public QualityAuditLog() : base(Guid.NewGuid().ToString()) { }
    public QualityAuditLog(string id) : base(id) { }
}
