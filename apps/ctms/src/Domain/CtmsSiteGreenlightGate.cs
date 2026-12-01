using System;

using Cadence.Core.Domain;
using Cadence.Database.Temporal;

using NpgsqlTypes;

namespace Cadence.Apps.Ctms.Domain;

public sealed class CtmsSiteGreenlightGate : AggregateRoot<string>
{
    public string StudyId { get; set; } = string.Empty;
    public string SiteId { get; set; } = string.Empty;
    public string SiteName { get; set; } = string.Empty;
    public string CountryCode { get; set; } = string.Empty;
    public CtmsGreenlightStatus OverallStatus { get; private set; } = CtmsGreenlightStatus.Pending;
    public int ReadinessPercentage { get; set; }
    public bool FacetRegulatoryIrb { get; set; }
    public bool FacetCtaBudget { get; set; }
    public bool FacetEisfBaseline { get; set; }
    public bool FacetDoaLog { get; set; }
    public bool FacetStaffTraining { get; set; }
    public bool FacetIpRelease { get; set; }
    public string? GreenlightToken { get; set; }
    public string? GreenlightCertifiedBy { get; set; }
    public DateTimeOffset? GreenlightCertifiedAt { get; set; }
    public bool IsOverridden { get; set; }
    public string? OverrideSponsorUserId { get; set; }
    public string? OverrideMedicalUserId { get; set; }
    public string? OverrideJustification { get; set; }
    public DateTimeOffset? OverrideAuthorizedAt { get; set; }
    public string? UnfulfilledReasons { get; set; }

    public CtmsSiteGreenlightGate() : base(Guid.NewGuid().ToString()) { }
    public CtmsSiteGreenlightGate(string id, CtmsGreenlightStatus initialStatus = CtmsGreenlightStatus.Pending) : base(id)
    {
        OverallStatus = initialStatus;
    }

    public void Approve(string certifiedBy, DateTimeOffset certifiedAt, string greenlightToken)
    {
        OverallStatus = CtmsGreenlightStatus.Approved;
        GreenlightCertifiedBy = certifiedBy;
        GreenlightCertifiedAt = certifiedAt;
        GreenlightToken = greenlightToken;
    }

    public void Override(string sponsorUserId, string medicalUserId, string justification, DateTimeOffset authorizedAt, string greenlightToken)
    {
        OverallStatus = CtmsGreenlightStatus.Approved;
        IsOverridden = true;
        OverrideSponsorUserId = sponsorUserId;
        OverrideMedicalUserId = medicalUserId;
        OverrideJustification = justification;
        OverrideAuthorizedAt = authorizedAt;
        GreenlightToken = greenlightToken;
    }
}
