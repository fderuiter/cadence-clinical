using System;

using Cadence.Core.Domain;
using Cadence.Kernel;
using Cadence.Kernel.Tenancy;

namespace Cadence.Apps.Ctms.Domain;

/// <summary>
/// Operational site task endorsement worksheet row paired with a canonical bitemporal <c>Grant</c> in
/// <c>Cadence.Kernel</c> upon Principal Investigator sign-off (ADR-2455).
/// </summary>
public sealed class CtmsDoaTaskEndorsement : AggregateRoot<string>
{
    public TenantId TenantId { get; set; }
    public KernelStudyCode StudyId { get; set; }
    public KernelSiteCode SiteId { get; set; }
    public Guid? KernelGrantId { get; set; }
    public string StaffUserId { get; set; } = string.Empty;
    public string TaskCodes { get; set; } = "[]";
    public string StartDate { get; set; } = string.Empty;
    public string? EndDate { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsDeleted { get; set; }
    public bool SignedOff { get; set; }
    public long SignOffAttempt { get; set; }
    public DateTimeOffset? SignedOffAt { get; set; }
    public string? SignedOffBy { get; set; }
    public string? PiSignatureHash { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public string? RevokedBy { get; set; }
    public string? LegacySourceTable { get; set; }
    public string? LegacySourceId { get; set; }

    public CtmsDoaTaskEndorsement() : base(Guid.NewGuid().ToString()) { }
    public CtmsDoaTaskEndorsement(string id) : base(id) { }
}
