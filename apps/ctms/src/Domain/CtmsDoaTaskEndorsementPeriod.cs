using System;

using Cadence.Database.Temporal;
using Cadence.Kernel;
using Cadence.Kernel.Tenancy;

using NpgsqlTypes;

namespace Cadence.Apps.Ctms.Domain;

/// <summary>
/// Append-only bitemporal history row for <see cref="CtmsDoaTaskEndorsement"/> preserving both live endorsement
/// transitions and backfilled legacy delegation periods (<c>ctms_delegation_periods</c>, <c>doa_delegation_periods</c>).
/// </summary>
public sealed class CtmsDoaTaskEndorsementPeriod : IBitemporalPeriodEntity
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public TenantId TenantId { get; set; }
    public string EndorsementId { get; set; } = string.Empty;
    public KernelStudyCode StudyId { get; set; }
    public KernelSiteCode SiteId { get; set; }
    public Guid? KernelGrantId { get; set; }
    public string StaffUserId { get; set; } = string.Empty;
    public string TaskCodes { get; set; } = "[]";
    public string StartDate { get; set; } = string.Empty;
    public string? EndDate { get; set; }
    public bool IsActive { get; set; } = true;
    public bool SignedOff { get; set; }
    public DateTimeOffset? SignedOffAt { get; set; }
    public string? SignedOffBy { get; set; }
    public string? PiSignatureHash { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public string? RevokedBy { get; set; }
    public string? LegacySourceTable { get; set; }
    public string? LegacySourceId { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
    public NpgsqlRange<DateTimeOffset> ValidPeriod { get; set; }
    public NpgsqlRange<DateTimeOffset> RecordedPeriod { get; set; }
}
