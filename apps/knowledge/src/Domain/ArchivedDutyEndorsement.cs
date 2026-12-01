using System;

using Cadence.Kernel;
using Cadence.Kernel.Tenancy;

namespace Cadence.Apps.Knowledge.Domain;

public sealed class ArchivedDutyEndorsement
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public TenantId TenantId { get; set; }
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
    public required DateTimeOffset CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public required DateTimeOffset ArchivedAt { get; set; }
}
