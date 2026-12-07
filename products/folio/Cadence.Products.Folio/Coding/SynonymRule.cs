using System;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Identity;

namespace Cadence.Products.Folio.Coding;

/// <summary>
/// Persistent synonym rule mapping a verbatim medical term to a dictionary target code in schema <c>folio</c>.
/// @req:PRD-SYS-001
/// </summary>
public sealed class SynonymRule : IGxPAuditable
{
    public Guid Id { get; private set; }

    public ClinicalTenantId TenantId { get; internal set; }

    public string Scope { get; private set; } = "STUDY";

    public string? StudyKey { get; private set; }

    public string VerbatimText { get; private set; } = string.Empty;

    public string DictionaryType { get; private set; } = "MEDDRA";

    public string DictionaryVersion { get; private set; } = string.Empty;

    public string TargetCode { get; private set; } = string.Empty;

    public string TargetTerm { get; private set; } = string.Empty;

    public string? TargetLevel { get; private set; }

    public string Status { get; private set; } = "ACTIVE";

    public Guid ImportJobId { get; private set; }

    public DateTime CreatedAt { get; set; }

    public string CreatedBy { get; set; } = string.Empty;

    public string ReasonForChange { get; set; } = string.Empty;

    public long VersionIndex { get; set; } = 1;

    private SynonymRule()
    {
    }

    public SynonymRule(
        Guid id,
        ClinicalTenantId tenantId,
        string scope,
        string? studyKey,
        string verbatimText,
        string dictionaryType,
        string dictionaryVersion,
        string targetCode,
        string targetTerm,
        string? targetLevel,
        Guid importJobId,
        string createdBy,
        string reasonForChange,
        DateTime createdAt)
    {
        if (tenantId.IsEmpty)
        {
            throw new ArgumentException("TenantId must be non-empty.", nameof(tenantId));
        }

        Id = id == Guid.Empty ? Guid.CreateVersion7() : id;
        TenantId = tenantId;
        Scope = (scope ?? "STUDY").Trim().ToUpperInvariant();
        StudyKey = string.IsNullOrWhiteSpace(studyKey) ? null : studyKey.Trim();
        VerbatimText = verbatimText?.Trim() ?? string.Empty;
        DictionaryType = (dictionaryType ?? "MEDDRA").Trim().ToUpperInvariant();
        DictionaryVersion = dictionaryVersion?.Trim() ?? string.Empty;
        TargetCode = targetCode?.Trim() ?? string.Empty;
        TargetTerm = targetTerm?.Trim() ?? string.Empty;
        TargetLevel = string.IsNullOrWhiteSpace(targetLevel) ? null : targetLevel.Trim().ToUpperInvariant();
        Status = "ACTIVE";
        ImportJobId = importJobId;
        CreatedBy = createdBy?.Trim() ?? string.Empty;
        ReasonForChange = reasonForChange?.Trim() ?? string.Empty;
        CreatedAt = createdAt;
        VersionIndex = 1;
    }

    public void Deactivate(string reasonForChange)
    {
        Status = "INACTIVE";
        if (!string.IsNullOrWhiteSpace(reasonForChange))
        {
            ReasonForChange = reasonForChange.Trim();
        }
    }
}
