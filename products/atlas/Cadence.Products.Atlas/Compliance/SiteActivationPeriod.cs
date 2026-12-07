using System;
using System.Collections.Generic;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Identity;
using Cadence.Products.Atlas.Contracts;

using NpgsqlTypes;

namespace Cadence.Products.Atlas.Compliance;

/// <summary>
/// Bitemporal period record for site compliance and activation state transitions (<c>K-TIME-1</c>, <c>K-TIME-2</c>).
/// @req:PRD-SUB-001
/// @req:PRD-SYS-001
/// </summary>
public sealed class SiteActivationPeriod : IGxPAuditable
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public ClinicalTenantId TenantId { get; set; }

    public Guid SiteComplianceCacheId { get; set; }

    public AtlasStudyCode StudyCode { get; set; }

    public AtlasSiteCode SiteCode { get; set; }

    public string Milestone { get; set; } = string.Empty;

    public bool IsComplete { get; set; }

    public List<string> MissingDocuments { get; set; } = [];

    public bool IsActivated { get; set; }

    public DateTimeOffset? ActivatedAt { get; set; }

    public string? ActivatedBy { get; set; }

    public NpgsqlRange<DateTimeOffset> ValidPeriod { get; set; }

    public NpgsqlRange<DateTimeOffset> RecordedPeriod { get; set; }

    public DateTime CreatedAt { get; set; }

    public string CreatedBy { get; set; } = string.Empty;

    public string ReasonForChange { get; set; } = string.Empty;

    public long VersionIndex { get; set; } = 1;
}
