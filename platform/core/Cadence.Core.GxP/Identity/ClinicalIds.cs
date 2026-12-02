using System;

using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Cadence.Core.GxP.Identity;

/// <summary>Strongly-typed tenant identifier for GxP product modules (K-ID-1).</summary>
/// <param name="Value">The underlying UUID value.</param>
public readonly record struct ClinicalTenantId(Guid Value)
{
    /// <summary>Creates a new time-ordered UUIDv7 tenant identifier.</summary>
    public static ClinicalTenantId New() => new(Guid.CreateVersion7());

    /// <summary>True when the identifier carries <see cref="Guid.Empty"/>.</summary>
    public bool IsEmpty => Value == Guid.Empty;

    /// <inheritdoc />
    public override string ToString() => Value.ToString("D");
}

/// <summary>Strongly-typed study identifier for GxP product modules (K-ID-1).</summary>
/// <param name="Value">The underlying UUID value.</param>
public readonly record struct ClinicalStudyId(Guid Value)
{
    /// <summary>Creates a new time-ordered UUIDv7 study identifier.</summary>
    public static ClinicalStudyId New() => new(Guid.CreateVersion7());

    /// <summary>True when the identifier carries <see cref="Guid.Empty"/>.</summary>
    public bool IsEmpty => Value == Guid.Empty;

    /// <inheritdoc />
    public override string ToString() => Value.ToString("D");
}

/// <summary>Strongly-typed clinical site identifier for GxP product modules (K-ID-1).</summary>
/// <param name="Value">The underlying UUID value.</param>
public readonly record struct ClinicalSiteId(Guid Value)
{
    /// <summary>Creates a new time-ordered UUIDv7 clinical site identifier.</summary>
    public static ClinicalSiteId New() => new(Guid.CreateVersion7());

    /// <summary>True when the identifier carries <see cref="Guid.Empty"/>.</summary>
    public bool IsEmpty => Value == Guid.Empty;

    /// <inheritdoc />
    public override string ToString() => Value.ToString("D");
}

/// <summary>Strongly-typed pseudonymous participant identifier for GxP product modules (K-ID-1).</summary>
/// <param name="Value">The underlying UUID value.</param>
public readonly record struct ClinicalParticipantId(Guid Value)
{
    /// <summary>Creates a new time-ordered UUIDv7 participant identifier.</summary>
    public static ClinicalParticipantId New() => new(Guid.CreateVersion7());

    /// <summary>True when the identifier carries <see cref="Guid.Empty"/>.</summary>
    public bool IsEmpty => Value == Guid.Empty;

    /// <inheritdoc />
    public override string ToString() => Value.ToString("D");
}

/// <summary>EF Core value converter mapping <see cref="ClinicalTenantId"/> to <see cref="Guid"/>.</summary>
public sealed class ClinicalTenantIdConverter() : ValueConverter<ClinicalTenantId, Guid>(
    id => id.Value,
    value => new ClinicalTenantId(value));

/// <summary>EF Core value converter mapping <see cref="ClinicalStudyId"/> to <see cref="Guid"/>.</summary>
public sealed class ClinicalStudyIdConverter() : ValueConverter<ClinicalStudyId, Guid>(
    id => id.Value,
    value => new ClinicalStudyId(value));

/// <summary>EF Core value converter mapping <see cref="ClinicalSiteId"/> to <see cref="Guid"/>.</summary>
public sealed class ClinicalSiteIdConverter() : ValueConverter<ClinicalSiteId, Guid>(
    id => id.Value,
    value => new ClinicalSiteId(value));

/// <summary>EF Core value converter mapping <see cref="ClinicalParticipantId"/> to <see cref="Guid"/>.</summary>
public sealed class ClinicalParticipantIdConverter() : ValueConverter<ClinicalParticipantId, Guid>(
    id => id.Value,
    value => new ClinicalParticipantId(value));
