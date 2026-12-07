using System;
using System.Collections.Generic;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Identity;
using Cadence.Products.Atlas.Contracts;

namespace Cadence.Products.Atlas.Compliance;

/// <summary>
/// eTMF completeness cache aggregate keyed by <c>(tenant_id, study, site, milestone)</c> in schema <c>atlas</c>.
/// Preserves the plain-integer <see cref="Version"/> upsert counter distinct from the GxP <c>VersionIndex</c>
/// concurrency token.
/// @req:PRD-SUB-001
/// </summary>
public sealed class SiteComplianceCache : AggregateRoot<Guid>
{
    public ClinicalTenantId TenantId { get; internal set; }

    public AtlasStudyCode StudyCode { get; private set; }

    public AtlasSiteCode SiteCode { get; private set; }

    public string Milestone { get; private set; } = string.Empty;

    public bool IsComplete { get; private set; }

    public bool IsActivated { get; private set; }

    public DateTimeOffset? ActivatedAt { get; private set; }

    public string? ActivatedBy { get; private set; }

    /// <summary>Read-only view of missing required eTMF artifacts.</summary>
    public IReadOnlyList<string> MissingDocuments => _missingDocuments.AsReadOnly();

    private readonly List<string> _missingDocuments = [];

    /// <summary>Domain upsert counter (distinct from EF Core's <see cref="AggregateRootBase.VersionIndex"/> concurrency token).</summary>
    public int Version { get; private set; } = 1;

    private SiteComplianceCache()
    {
    }

    public static SiteComplianceCache Create(
        ClinicalTenantId tenantId,
        AtlasStudyCode studyCode,
        AtlasSiteCode siteCode,
        string milestone,
        bool isComplete,
        IEnumerable<string> missingDocuments)
    {
        if (tenantId.IsEmpty)
        {
            throw new ArgumentException("TenantId must be non-empty.", nameof(tenantId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(milestone);

        var cache = new SiteComplianceCache
        {
            Id = Guid.CreateVersion7(),
            TenantId = tenantId,
            StudyCode = studyCode,
            SiteCode = siteCode,
            Milestone = milestone.Trim(),
            IsComplete = isComplete,
        };
        cache._missingDocuments.AddRange(missingDocuments);
        return cache;
    }

    /// <summary>Overwrites completeness and missing documents and increments the domain upsert counter.</summary>
    public void ApplyWebhookUpdate(bool isComplete, IEnumerable<string> missingDocuments)
    {
        IsComplete = isComplete;
        _missingDocuments.Clear();
        _missingDocuments.AddRange(missingDocuments);
        Version++;
    }

    /// <summary>Marks this compliance gate as activated; idempotent once activated.</summary>
    public bool MarkActivated(DateTimeOffset activatedAt, string activatedBy)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(activatedBy);
        if (IsActivated)
        {
            return false;
        }

        IsActivated = true;
        ActivatedAt = activatedAt;
        ActivatedBy = activatedBy.Trim();
        return true;
    }
}
