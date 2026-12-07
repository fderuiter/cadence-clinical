using System;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Identity;

namespace Cadence.Products.Beacon.Subjects;

/// <summary>
/// Consented protocol version record owned by Beacon in schema <c>beacon</c>.
/// @req:PRD-SUB-001
/// </summary>
public sealed class SubjectConsent : AggregateRoot<SubjectConsentId>
{
    public ClinicalTenantId TenantId { get; internal set; }

    public BeaconSubjectCode SubjectCode { get; private set; }

    public ProtocolVersionRef ProtocolVersion { get; private set; } = default!;

    public bool IcfSigned { get; private set; }

    public DateTimeOffset? IcfSignedDate { get; private set; }

    public bool RequiresReconsent { get; private set; }

    public bool IsPaperOverride { get; private set; }

    private SubjectConsent()
    {
    }

    public static SubjectConsent Create(
        ClinicalTenantId tenantId,
        BeaconSubjectCode subjectCode,
        ProtocolVersionRef protocolVersion,
        bool icfSigned,
        DateTimeOffset? icfSignedDate,
        bool requiresReconsent,
        bool isPaperOverride)
    {
        if (tenantId.IsEmpty)
        {
            throw new ArgumentException("TenantId must be non-empty.", nameof(tenantId));
        }

        return new SubjectConsent
        {
            Id = SubjectConsentId.New(),
            TenantId = tenantId,
            SubjectCode = subjectCode,
            ProtocolVersion = protocolVersion,
            IcfSigned = icfSigned,
            IcfSignedDate = icfSignedDate,
            RequiresReconsent = requiresReconsent,
            IsPaperOverride = isPaperOverride,
        };
    }

    public void MergeOrUpdate(
        bool icfSigned,
        DateTimeOffset? icfSignedDate,
        bool requiresReconsent,
        bool isPaperOverride,
        ProtocolVersionRef? incomingProtocolVersion)
    {
        IcfSigned = icfSigned;
        if (icfSignedDate.HasValue)
        {
            IcfSignedDate = icfSignedDate;
        }

        RequiresReconsent = requiresReconsent;
        IsPaperOverride = isPaperOverride;
        if (incomingProtocolVersion is not null)
        {
            ProtocolVersion = incomingProtocolVersion;
        }
    }

    public void ClearReconsentRequirement()
    {
        RequiresReconsent = false;
    }
}
