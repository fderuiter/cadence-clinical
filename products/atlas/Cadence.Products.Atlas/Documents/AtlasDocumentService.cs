using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Products.Atlas.Contracts;
using Cadence.Products.Atlas.Persistence;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Atlas.Documents;

/// <summary>
/// eTMF/eISF essential clinical document filing and retrieval service backed by
/// <see cref="AtlasDbContext"/>, <see cref="IAtlasEssentialDocumentStoragePort"/>, and Merkle-chained audit records.
/// </summary>
public sealed class AtlasDocumentService(
    AtlasDbContext db,
    IAtlasEssentialDocumentStoragePort storagePort,
    IGxPClock clock,
    IGxPMerkleAuditService auditService) : IAtlasDocumentService
{
    private readonly AtlasDbContext _db = db ?? throw new ArgumentNullException(nameof(db));
    private readonly IAtlasEssentialDocumentStoragePort _storagePort = storagePort ?? throw new ArgumentNullException(nameof(storagePort));
    private readonly IGxPClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly IGxPMerkleAuditService _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));

    public async Task<EssentialDocumentDescriptor> FileDocumentAsync(
        GxPCallerContext caller,
        EssentialDocumentFilingRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        EnsureValidCallerAndTenant(caller, request.TenantKey);
        if (request.StudyKey.IsEmpty)
        {
            throw new ArgumentException("StudyKey must be non-empty.", nameof(request));
        }

        if (request.SiteKey.IsEmpty)
        {
            throw new ArgumentException("SiteKey must be non-empty.", nameof(request));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(request.TmfZoneCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Title);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.FileName);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ContentType);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ReasonForChange);
        ArgumentNullException.ThrowIfNull(request.ContentBytes);

        Guid documentId = Guid.CreateVersion7();
        DateTimeOffset filedAtUtc = _clock.UtcNow;
        string tmfZoneCode = request.TmfZoneCode.Trim();
        string title = request.Title.Trim();
        string fileName = request.FileName.Trim();
        string contentType = request.ContentType.Trim();
        string trimmedReason = request.ReasonForChange.Trim();

        (string storageKey, string sha256Digest) = await _storagePort
            .StoreAsync(request.TenantKey, documentId, contentType, request.ContentBytes, cancellationToken)
            .ConfigureAwait(false);

        return await _db.ExecuteGxPProductWriteAsync(async ct =>
        {
            string payloadJson = JsonSerializer.Serialize(new
            {
                document_id = documentId,
                study_key = request.StudyKey.Value,
                site_key = request.SiteKey.Value,
                tmf_zone_code = tmfZoneCode,
                title,
                file_name = fileName,
                content_type = contentType,
                size_bytes = request.ContentBytes.LongLength,
                sha256_digest = sha256Digest,
                storage_key = storageKey,
            });

            GxPAuditChainEntry audit = _auditService.Append(new GxPAuditEntryInput(
                request.TenantKey,
                caller.ActorId,
                "FILE_ESSENTIAL_DOCUMENT",
                "AtlasEssentialDocumentRecord",
                documentId.ToString("D"),
                trimmedReason,
                payloadJson,
                filedAtUtc));

            var entity = new AtlasEssentialDocumentRecord
            {
                Id = documentId,
                TenantId = request.TenantKey,
                StudyKey = request.StudyKey,
                SiteKey = request.SiteKey,
                TmfZoneCode = tmfZoneCode,
                Title = title,
                FileName = fileName,
                ContentType = contentType,
                SizeBytes = request.ContentBytes.LongLength,
                Sha256Digest = sha256Digest,
                StorageKey = storageKey,
                AuditBlockHash = audit.BlockHash,
                FiledAtUtc = filedAtUtc,
                CreatedAt = filedAtUtc.UtcDateTime,
                CreatedBy = caller.ActorId,
                ReasonForChange = trimmedReason,
                VersionIndex = 1,
            };

            await _db.EssentialDocumentRecords.AddAsync(entity, ct).ConfigureAwait(false);
            return MapToDescriptor(entity);
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<(EssentialDocumentDescriptor Descriptor, EssentialDocumentPayload Payload)?> RetrieveDocumentAsync(
        ClinicalTenantId tenantKey,
        Guid documentId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tenantKey.IsEmpty || documentId == Guid.Empty)
        {
            return null;
        }

        AtlasEssentialDocumentRecord? record = await _db.EssentialDocumentRecords
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == documentId && d.TenantId == tenantKey, cancellationToken)
            .ConfigureAwait(false);

        if (record is null)
        {
            return null;
        }

        EssentialDocumentPayload? payload = await _storagePort
            .RetrieveAsync(tenantKey, record.StorageKey, cancellationToken)
            .ConfigureAwait(false);

        return payload is null ? null : (MapToDescriptor(record), payload);
    }

    public async Task<IReadOnlyList<EssentialDocumentDescriptor>> ListDocumentsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalSiteId? siteKey,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tenantKey.IsEmpty || studyKey.IsEmpty)
        {
            return [];
        }

        IQueryable<AtlasEssentialDocumentRecord> query = _db.EssentialDocumentRecords
            .AsNoTracking()
            .Where(d => d.TenantId == tenantKey && d.StudyKey == studyKey);

        if (siteKey.HasValue)
        {
            ClinicalSiteId targetSite = siteKey.Value;
            query = query.Where(d => d.SiteKey == targetSite);
        }

        List<AtlasEssentialDocumentRecord> records = await query
            .OrderBy(static d => d.FiledAtUtc)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return records.Select(MapToDescriptor).ToArray();
    }

    private static EssentialDocumentDescriptor MapToDescriptor(AtlasEssentialDocumentRecord record) =>
        new(
            record.Id,
            record.TenantId,
            record.StudyKey,
            record.SiteKey,
            record.TmfZoneCode,
            record.Title,
            record.FileName,
            record.ContentType,
            record.SizeBytes,
            record.Sha256Digest,
            record.StorageKey,
            record.AuditBlockHash,
            record.FiledAtUtc);

    private static void EnsureValidCallerAndTenant(GxPCallerContext caller, ClinicalTenantId tenantKey)
    {
        if (string.IsNullOrWhiteSpace(caller.ActorId)
            || string.Equals(caller.ActorId.Trim(), "system", StringComparison.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException("Authenticated non-system actor identity is required.");
        }

        if (tenantKey.IsEmpty || caller.TenantId != tenantKey)
        {
            throw new UnauthorizedAccessException("Caller tenant scope does not match the target document tenant.");
        }
    }
}
