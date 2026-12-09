using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Products.Folio.Contracts;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Folio.Persistence;

/// <summary>
/// Read-only PostgreSQL reader over legacy <c>folio.folio_form_records</c> retained for Tier-3 Vigil SAE
/// reconciliation until convergence onto Kernel/Folio.Ecrf projections (ADR-PLATFORM-20261209).
/// </summary>
public sealed class FolioFormReader(FolioDbContext db) : IFolioFormReader
{
    private readonly FolioDbContext _db = db ?? throw new ArgumentNullException(nameof(db));

    /// <inheritdoc />
    public async Task<FolioFormSummary?> GetFormAsync(
        ClinicalTenantId tenantKey,
        Guid formId,
        CancellationToken cancellationToken = default)
    {
        if (tenantKey.IsEmpty || formId == Guid.Empty)
        {
            return null;
        }

        FolioFormRecord? record = await _db.FormRecords
            .AsNoTracking()
            .SingleOrDefaultAsync(r => r.TenantId == tenantKey && r.Id == formId, cancellationToken)
            .ConfigureAwait(false);
        if (record is null)
        {
            return null;
        }

        Dictionary<string, string> observations = string.IsNullOrWhiteSpace(record.ObservationsJson)
            ? new Dictionary<string, string>(StringComparer.Ordinal)
            : JsonSerializer.Deserialize<Dictionary<string, string>>(record.ObservationsJson)
                ?? new Dictionary<string, string>(StringComparer.Ordinal);

        return new FolioFormSummary(
            record.Id,
            record.TenantId,
            record.StudyKey,
            record.SiteKey,
            record.ParticipantKey,
            record.VisitCode,
            record.FormCode,
            record.Status,
            observations,
            record.SignatureReceiptId,
            record.AuditBlockHash,
            record.VersionIndex,
            record.UpdatedAtUtc);
    }
}
