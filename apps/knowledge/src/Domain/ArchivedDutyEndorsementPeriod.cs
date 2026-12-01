using System;

using Cadence.Database.Temporal;
using Cadence.Kernel;
using Cadence.Kernel.Tenancy;

using NpgsqlTypes;

namespace Cadence.Apps.Knowledge.Domain;

public sealed class ArchivedDutyEndorsementPeriod : IBitemporalPeriodEntity
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public TenantId TenantId { get; set; }
    public string EndorsementId { get; set; } = string.Empty;
    public KernelStudyCode StudyId { get; set; }
    public KernelSiteCode SiteId { get; set; }
    public string StaffUserId { get; set; } = string.Empty;
    public string StaffName { get; set; } = string.Empty;
    public string StaffRole { get; set; } = string.Empty;
    public string TaskCode { get; set; } = string.Empty;
    public string Duties { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public bool SignedOff { get; set; }
    public string? PiSignatureHash { get; set; }
    public DateTimeOffset? PiApprovedAt { get; set; }
    public string? BatchTransactionId { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
    public NpgsqlRange<DateTimeOffset> ValidPeriod { get; set; }
    public NpgsqlRange<DateTimeOffset> RecordedPeriod { get; set; }
}
