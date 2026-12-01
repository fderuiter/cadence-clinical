using System;

using Cadence.Core.Domain;
using Cadence.Database.Temporal;

using NpgsqlTypes;

namespace Cadence.Apps.Ctms.Domain;

public sealed class DoaDelegationPeriod : IBitemporalPeriodEntity
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string DelegationRecordId { get; set; } = string.Empty;
    public string SiteCode { get; set; } = string.Empty;
    public string StaffUserId { get; set; } = string.Empty;
    public string TaskCode { get; set; } = string.Empty;
    public DateTimeOffset StartDate { get; set; }
    public DateTimeOffset? EndDate { get; set; }
    public DoaDelegationStatus Status { get; set; } = DoaDelegationStatus.Pending;
    public string? PiSignatureHash { get; set; }
    public DateTimeOffset? PiApprovedAt { get; set; }
    public bool IsActive { get; set; } = true;
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
    public NpgsqlRange<DateTimeOffset> ValidPeriod { get; set; }
    public NpgsqlRange<DateTimeOffset> RecordedPeriod { get; set; }
}
