using System;

using Cadence.Core.Domain;
using Cadence.Kernel.Time;

namespace Cadence.Kernel.Domain.Entities;

/// <summary>
/// Canonical StudySite aggregate root representing the association of Study × Site with regulatory approvals and activation lifecycle.
/// </summary>
public class StudySite : AggregateRoot<StudySiteId>
{
    public TenantId TenantId { get; private set; }
    public StudyId StudyId { get; private set; }
    public SiteId SiteId { get; private set; }
    public string Status { get; private set; } = "Selected";
    public string? TimeZone { get; private set; }
    public bool IsActive { get; private set; } = true;

    protected StudySite() { }

    public StudySite(
        StudySiteId id,
        TenantId tenantId,
        StudyId studyId,
        SiteId siteId,
        string status,
        string createdBy,
        string reasonForChange,
        string? timeZone = null)
        : base(id)
    {
        TenantId = tenantId;
        StudyId = studyId;
        SiteId = siteId;
        Status = status;
        TimeZone = NormalizeAndValidateTimeZone(timeZone);
        CreatedBy = createdBy;
        ReasonForChange = reasonForChange;
    }

    /// <summary>Updates the study-site's optional IANA timezone override.</summary>
    public void SetTimeZone(string? timeZone, string reasonForChange)
    {
        TimeZone = NormalizeAndValidateTimeZone(timeZone);
        ReasonForChange = reasonForChange;
    }

    /// <summary>
    /// Activates the study site. <see cref="AggregateRootBase.CreatedBy"/> stays the creator and
    /// <see cref="AggregateRootBase.VersionIndex"/> is advanced by the GxP audit interceptor on save, which also
    /// records the acting user in the audit trail.
    /// </summary>
    public void Activate(string reasonForChange)
    {
        Status = "Active";
        ReasonForChange = reasonForChange;
    }

    private static string? NormalizeAndValidateTimeZone(string? timeZone)
    {
        if (string.IsNullOrWhiteSpace(timeZone))
        {
            return null;
        }

        if (!TemporalValidator.TryResolveTimeZone(timeZone, out _, out var error))
        {
            throw new ArgumentException(error ?? "Invalid IANA time zone.", nameof(timeZone));
        }

        return timeZone.Trim();
    }
}
