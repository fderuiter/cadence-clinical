using System;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Identity;

namespace Cadence.Products.Folio.Coding;

/// <summary>
/// Domain record tracking bulk synonym dictionary import execution in schema <c>folio</c>.
/// @req:PRD-SYS-001
/// </summary>
public sealed class BulkSynonymImportJob : IGxPAuditable
{
    public Guid Id { get; private set; }

    public ClinicalTenantId TenantId { get; internal set; }

    public string Scope { get; private set; } = "STUDY";

    public string? StudyKey { get; private set; }

    public string FileName { get; private set; } = string.Empty;

    public string FileHash { get; private set; } = string.Empty;

    public int TotalRows { get; private set; }

    public int ValidRows { get; private set; }

    public int DuplicateRows { get; private set; }

    public int InvalidRows { get; private set; }

    public string Status { get; private set; } = "COMPLETED";

    public DateTime CreatedAt { get; set; }

    public string CreatedBy { get; set; } = string.Empty;

    public string ReasonForChange { get; set; } = string.Empty;

    public long VersionIndex { get; set; } = 1;

    private BulkSynonymImportJob()
    {
    }

    public BulkSynonymImportJob(
        Guid id,
        ClinicalTenantId tenantId,
        string scope,
        string? studyKey,
        string fileName,
        string fileHash,
        int totalRows,
        int validRows,
        int duplicateRows,
        int invalidRows,
        string status,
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
        FileName = fileName?.Trim() ?? string.Empty;
        FileHash = fileHash?.Trim() ?? string.Empty;
        TotalRows = totalRows;
        ValidRows = validRows;
        DuplicateRows = duplicateRows;
        InvalidRows = invalidRows;
        Status = string.IsNullOrWhiteSpace(status) ? "COMPLETED" : status.Trim().ToUpperInvariant();
        CreatedBy = createdBy?.Trim() ?? string.Empty;
        ReasonForChange = reasonForChange?.Trim() ?? string.Empty;
        CreatedAt = createdAt;
        VersionIndex = 1;
    }
}
