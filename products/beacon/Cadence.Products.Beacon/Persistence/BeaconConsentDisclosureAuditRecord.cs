using System;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Identity;

namespace Cadence.Products.Beacon.Persistence;

/// <summary>
/// Append-only consent-governed disclosure decision audit record persisted in PostgreSQL
/// table <c>beacon.consent_disclosure_audit_records</c> (CORE-FEAT-785, CORE-AMB-731).
/// </summary>
public sealed class BeaconConsentDisclosureAuditRecord : IGxPAuditable
{
    /// <summary>UUID v7 primary key matching the disclosure decision identifier.</summary>
    public Guid Id { get; init; }

    /// <summary>Strongly-typed tenant identifier enforced by PostgreSQL RLS.</summary>
    public ClinicalTenantId TenantId { get; init; }

    /// <summary>Study identifier scoped to this disclosure decision.</summary>
    public Guid StudyKey { get; init; }

    /// <summary>Optional site identifier associated with the participant at evaluation time.</summary>
    public Guid? SiteKey { get; init; }

    /// <summary>Participant identifier for whom disclosure was evaluated.</summary>
    public Guid ParticipantKey { get; init; }

    /// <summary>Linked <c>beacon.audit_log_entries</c> Merkle chain entry identifier.</summary>
    public Guid AuditEntryId { get; init; }

    /// <summary>Authenticated non-system staff actor who requested the disclosure evaluation.</summary>
    public string ActorId { get; init; } = string.Empty;

    /// <summary>Optional delegated OAuth/API client identifier.</summary>
    public string? DelegatedClientId { get; init; }

    /// <summary>Target recipient identifier for the disclosure request.</summary>
    public string RecipientId { get; init; } = string.Empty;

    /// <summary>Server-computed disclosure outcome (<c>Permitted</c> or <c>Denied</c>).</summary>
    public string Outcome { get; init; } = string.Empty;

    /// <summary>Disclosure policy identifier applied during evaluation.</summary>
    public string PolicyId { get; init; } = string.Empty;

    /// <summary>Version of the disclosure policy applied during evaluation.</summary>
    public string PolicyVersion { get; init; } = string.Empty;

    /// <summary>Clinical or operational purpose of use evaluated.</summary>
    public string PurposeOfUse { get; init; } = string.Empty;

    /// <summary>Server-resolved consent directive or active consent record identifier.</summary>
    public string? ConsentDirectiveId { get; init; }

    /// <summary>Optional normalized JSON array of disclosed data categories (<c>jsonb</c>).</summary>
    public string? DataCategoriesJson { get; init; }

    /// <summary>Canonical server-computed denial code when <see cref="Outcome"/> is <c>Denied</c>.</summary>
    public string? DenialCode { get; init; }

    /// <summary>Mandatory 21 CFR Part 11 reason for change.</summary>
    public string ReasonForChange { get; set; } = string.Empty;

    /// <summary>UTC timestamp stamped from <c>IGxPClock</c> when the disclosure was evaluated.</summary>
    public DateTimeOffset EvaluatedAtUtc { get; init; }

    /// <summary>SHA-256 predecessor hash from the linked Merkle audit chain entry.</summary>
    public string PredecessorHash { get; init; } = string.Empty;

    /// <summary>SHA-256 block hash from the linked Merkle audit chain entry.</summary>
    public string BlockHash { get; init; } = string.Empty;

    /// <summary>UTC creation timestamp.</summary>
    public DateTime CreatedAt { get; init; }

    /// <summary>Authenticated actor who created this append-only audit record.</summary>
    public string CreatedBy { get; init; } = string.Empty;

    /// <summary>Optimistic concurrency version counter.</summary>
    public long VersionIndex { get; set; } = 1;
}
