using System;

using Cadence.Core.Domain;

namespace Cadence.Apps.Fileshare.Domain;

public sealed class ShareGrant : AggregateRoot<string>
{
    public string FileRecordId { get; set; } = string.Empty;
    public string? GrantedToUserId { get; set; }
    public string GrantedByUserId { get; set; } = string.Empty;
    public string Scope { get; set; } = "individual";
    public string PermissionLevel { get; set; } = "view";
    public DateTimeOffset? ExpiresAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public bool IsDeleted { get; set; }

    public ShareGrant() : base(Guid.NewGuid().ToString()) { }
    public ShareGrant(string id) : base(id) { }
}
