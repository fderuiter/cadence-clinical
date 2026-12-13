using System;

using Cadence.Core.Domain;
using Cadence.Kernel.Time;

namespace Cadence.Kernel.Domain.Entities;

/// <summary>
/// Canonical Site aggregate root representing a durable physical or institutional location.
/// </summary>
public class Site : AggregateRoot<SiteId>
{
    public TenantId TenantId { get; private set; }
    public OrganizationId InstitutionId { get; private set; }
    public string SiteCode { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string Country { get; private set; } = string.Empty;
    public string? TimeZone { get; private set; }
    public bool IsActive { get; private set; } = true;

    protected Site() { }

    public Site(
        SiteId id,
        TenantId tenantId,
        OrganizationId institutionId,
        string siteCode,
        string name,
        string country,
        string createdBy,
        string reasonForChange,
        string? timeZone = null)
        : base(id)
    {
        TenantId = tenantId;
        InstitutionId = institutionId;
        SiteCode = siteCode;
        Name = name;
        Country = country;
        TimeZone = NormalizeAndValidateTimeZone(timeZone);
        CreatedBy = createdBy;
        ReasonForChange = reasonForChange;
    }

    /// <summary>Updates the site's IANA timezone identifier.</summary>
    public void SetTimeZone(string? timeZone, string reasonForChange)
    {
        TimeZone = NormalizeAndValidateTimeZone(timeZone);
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
