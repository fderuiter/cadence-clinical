using System;

using Cadence.Core.Domain;

namespace Cadence.Apps.Fileshare.Domain;

public sealed class GuestLink : AggregateRoot<string>
{
    public string FileRecordId { get; set; } = string.Empty;
    public string TokenHmac { get; set; } = string.Empty;
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? LastAccessedAt { get; set; }
    public int AccessCount { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }

    public GuestLink() : base(Guid.NewGuid().ToString()) { }
    public GuestLink(string id) : base(id) { }
}
