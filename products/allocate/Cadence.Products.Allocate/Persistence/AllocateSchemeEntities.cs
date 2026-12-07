using System;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Identity;

namespace Cadence.Products.Allocate.Persistence;

public enum AllocateSchemeMethod
{
    PermutedBlock,
    Minimization
}

public enum AllocateSchemeStatus
{
    Draft,
    Approved,
    Retired
}

/// <summary>Versioned study randomization scheme stored in schema <c>allocate</c>.</summary>
public sealed class AllocateSchemeVersion : IGxPAuditable
{
    public Guid Id { get; set; }
    public ClinicalTenantId TenantId { get; set; }
    public string StudyCode { get; set; } = string.Empty;
    public int Version { get; set; }
    public AllocateSchemeMethod Method { get; set; }
    public AllocateSchemeStatus Status { get; set; }
    public string ArmsJson { get; set; } = "{}";
    public string StratificationFactorsJson { get; set; } = "{}";
    public string BlockSizesJson { get; set; } = "[]";
    public int SlotsPerStratum { get; set; }
    public double PreferredArmProbability { get; set; }
    public bool RequiresKit { get; set; }
    public string ConfigurationHash { get; set; } = string.Empty;
    public string DraftedBy { get; set; } = string.Empty;
    public DateTimeOffset DraftedAt { get; set; }
    public string? ApprovedBy { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public string? ApprovalReason { get; set; }
    public DateTimeOffset? RetiredAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
    public long VersionIndex { get; set; } = 1;
}

/// <summary>Encrypted pre-generated permuted-block randomization slot.</summary>
public sealed class AllocateListSlot : IGxPAuditable
{
    public Guid Id { get; set; }
    public ClinicalTenantId TenantId { get; set; }
    public Guid SchemeId { get; set; }
    public string StratumKey { get; set; } = string.Empty;
    public int Sequence { get; set; }
    public string ArmCiphertext { get; set; } = string.Empty;
    public Guid? AllocationId { get; set; }
    public DateTimeOffset? ConsumedAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
    public long VersionIndex { get; set; } = 1;
}

/// <summary>Append-only encrypted participant randomization assignment.</summary>
public sealed class AllocateSubjectAllocation : IGxPAuditable
{
    public Guid Id { get; set; }
    public ClinicalTenantId TenantId { get; set; }
    public Guid SchemeId { get; set; }
    public int SchemeVersion { get; set; }
    public string StudyCode { get; set; } = string.Empty;
    public string? SiteCode { get; set; }
    public string SubjectCode { get; set; } = string.Empty;
    public string StratumKey { get; set; } = string.Empty;
    public string StratificationFactorsJson { get; set; } = "{}";
    public int Sequence { get; set; }
    public string ArmCiphertext { get; set; } = string.Empty;
    public string? KitNumber { get; set; }
    public DateTimeOffset AllocatedAt { get; set; }
    public string AllocatedBy { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string ReasonForChange { get; set; } = string.Empty;
    public long VersionIndex { get; set; } = 1;
}
