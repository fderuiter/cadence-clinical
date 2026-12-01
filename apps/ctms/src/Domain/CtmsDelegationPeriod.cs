using System;

using Cadence.Core.Domain;
using Cadence.Database.Temporal;

using NpgsqlTypes;

namespace Cadence.Apps.Ctms.Domain;

public sealed class CtmsDelegationPeriod : IBitemporalPeriodEntity
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string DelegationId { get; set; } = string.Empty;
    public string StudyCode { get; set; } = string.Empty;
    public string SiteCode { get; set; } = string.Empty;
    public string StaffUserId { get; set; } = string.Empty;
    public string TaskCodes { get; set; } = "[]";
    public string StartDate { get; set; } = string.Empty;
    public string? EndDate { get; set; }
    public bool IsActive { get; set; } = true;
    public bool SignedOff { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
    public NpgsqlRange<DateTimeOffset> ValidPeriod { get; set; }
    public NpgsqlRange<DateTimeOffset> RecordedPeriod { get; set; }
}
