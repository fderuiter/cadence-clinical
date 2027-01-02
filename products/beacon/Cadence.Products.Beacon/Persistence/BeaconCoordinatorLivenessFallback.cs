using System;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Identity;

namespace Cadence.Products.Beacon.Persistence;

/// <summary>
/// Persisted short-lived, single-use coordinator liveness fallback attestation staged in schema <c>beacon</c>
/// for one-tap claim by the bound participant via the DB-free <c>Cadence.Beacon.Portal</c> BFF.
/// </summary>
public sealed class BeaconCoordinatorLivenessFallback : IGxPAuditable
{
    /// <summary>Surrogate primary key.</summary>
    public Guid Id { get; init; }

    /// <summary>Tenant identifier owning this staged fallback record (RLS-enforced).</summary>
    public ClinicalTenantId TenantId { get; init; }

    /// <summary>Study identifier bound to this staged fallback record.</summary>
    public ClinicalStudyId StudyKey { get; init; }

    /// <summary>Authoritative enrolled site identifier bound to this staged fallback record.</summary>
    public ClinicalSiteId SiteKey { get; init; }

    /// <summary>Participant identifier bound to this staged fallback record.</summary>
    public ClinicalParticipantId ParticipantKey { get; init; }

    /// <summary>Unique liveness token identifier (<c>jti</c>) correlating issuance, claim, and <c>CAPTURE_CONSENT</c>.</summary>
    public string LivenessJti { get; init; } = string.Empty;

    /// <summary>AEAD-encrypted liveness token payload bound to tenant, study, site, participant, and <see cref="LivenessJti"/>.</summary>
    public string ProtectedTokenPayload { get; init; } = string.Empty;

    /// <summary>Authenticated staff coordinator actor who issued this fallback attestation.</summary>
    public string CoordinatorActorId { get; init; } = string.Empty;

    /// <summary>UTC timestamp when the coordinator issued this attestation.</summary>
    public DateTimeOffset IssuedAtUtc { get; init; }

    /// <summary>UTC expiry timestamp (15 minutes from issue).</summary>
    public DateTimeOffset ExpiresAtUtc { get; init; }

    /// <summary>UTC timestamp when the participant atomically claimed this attestation, or null if unclaimed.</summary>
    public DateTimeOffset? ConsumedAtUtc { get; set; }

    /// <summary>UTC timestamp when a newer fallback superseded this record prior to claim, or null if active.</summary>
    public DateTimeOffset? SupersededAtUtc { get; set; }

    /// <summary>UTC creation timestamp.</summary>
    public DateTime CreatedAt { get; init; }

    /// <summary>Authenticated actor who created this record.</summary>
    public string CreatedBy { get; init; } = string.Empty;

    /// <summary>Documented clinical reason for issuing or updating this fallback attestation.</summary>
    public string ReasonForChange { get; set; } = string.Empty;

    /// <summary>Optimistic concurrency version counter.</summary>
    public long VersionIndex { get; set; } = 1;
}
