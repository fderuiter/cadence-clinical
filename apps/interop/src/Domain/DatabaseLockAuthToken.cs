using System;
using System.Collections.Generic;

namespace Cadence.Apps.Interop.Domain;

public class DatabaseLockAuthToken
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string TokenId { get; set; } = string.Empty;
    public string StudyId { get; set; } = string.Empty;
    public string LockId { get; set; } = string.Empty;
    public string Milestone { get; set; } = "DATABASE_LOCK";
    public string IssuedTo { get; set; } = string.Empty;
    public string AuthorizedRolesJson { get; set; } = "[]";
    public required DateTimeOffset IssuedAt { get; set; }
    public required DateTimeOffset ExpiresAt { get; set; }
    public string SignatureHash { get; set; } = string.Empty;
    public bool IsRevoked { get; set; } = false;
    public DateTimeOffset? RevokedAt { get; set; }
    public string? RevokedBy { get; set; }
    public string? RevocationReason { get; set; }
    public string? CertificateId { get; set; }
    public string? CertificateFingerprint { get; set; }
    public string? LockCertificateJson { get; set; }
    public required DateTimeOffset CreatedAt { get; set; }
    public required string CreatedBy { get; set; }
    public string ReasonForChange { get; set; } = "Unblinded database lock authorization token";
    public int VersionIndex { get; set; } = 1;
}
