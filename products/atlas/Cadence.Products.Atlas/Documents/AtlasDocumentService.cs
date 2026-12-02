using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Products.Atlas.Contracts;

namespace Cadence.Products.Atlas.Documents;

/// <summary>
/// eTMF/eISF essential clinical document filing and retrieval service backed by
/// <see cref="IAtlasEssentialDocumentStoragePort"/> and Merkle-chained audit records.
/// </summary>
public sealed class AtlasDocumentService(
    IAtlasEssentialDocumentStoragePort storagePort,
    IGxPClock clock,
    IGxPMerkleAuditService auditService) : IAtlasDocumentService
{
    private readonly IAtlasEssentialDocumentStoragePort _storagePort = storagePort ?? throw new ArgumentNullException(nameof(storagePort));
    private readonly IGxPClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly IGxPMerkleAuditService _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));
    private readonly ConcurrentDictionary<Guid, EssentialDocumentDescriptor> _descriptors = new();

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

        (string storageKey, string sha256Digest) = await _storagePort
            .StoreAsync(request.TenantKey, documentId, request.ContentType.Trim(), request.ContentBytes, cancellationToken)
            .ConfigureAwait(false);

        string payloadJson = JsonSerializer.Serialize(new
        {
            document_id = documentId,
            study_key = request.StudyKey.Value,
            site_key = request.SiteKey.Value,
            tmf_zone_code = request.TmfZoneCode.Trim(),
            title = request.Title.Trim(),
            file_name = request.FileName.Trim(),
            content_type = request.ContentType.Trim(),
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
            request.ReasonForChange.Trim(),
            payloadJson,
            filedAtUtc));

        var descriptor = new EssentialDocumentDescriptor(
            documentId,
            request.TenantKey,
            request.StudyKey,
            request.SiteKey,
            request.TmfZoneCode.Trim(),
            request.Title.Trim(),
            request.FileName.Trim(),
            request.ContentType.Trim(),
            request.ContentBytes.LongLength,
            sha256Digest,
            storageKey,
            audit.BlockHash,
            filedAtUtc);

        _descriptors[documentId] = descriptor;
        return descriptor;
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

        if (!_descriptors.TryGetValue(documentId, out EssentialDocumentDescriptor? descriptor)
            || descriptor.TenantKey != tenantKey)
        {
            return null;
        }

        EssentialDocumentPayload? payload = await _storagePort
            .RetrieveAsync(tenantKey, descriptor.StorageKey, cancellationToken)
            .ConfigureAwait(false);

        return payload is null ? null : (descriptor, payload);
    }

    public Task<IReadOnlyList<EssentialDocumentDescriptor>> ListDocumentsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalSiteId? siteKey,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        EssentialDocumentDescriptor[] list = _descriptors.Values
            .Where(d => d.TenantKey == tenantKey
                && d.StudyKey == studyKey
                && (!siteKey.HasValue || d.SiteKey == siteKey.Value))
            .OrderBy(static d => d.FiledAtUtc)
            .ToArray();
        return Task.FromResult<IReadOnlyList<EssentialDocumentDescriptor>>(list);
    }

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
