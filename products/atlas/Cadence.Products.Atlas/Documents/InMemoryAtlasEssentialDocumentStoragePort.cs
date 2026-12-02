using System;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Products.Atlas.Contracts;

namespace Cadence.Products.Atlas.Documents;

/// <summary>
/// Default tenant-isolated in-memory implementation of <see cref="IAtlasEssentialDocumentStoragePort"/>.
/// Decouples Cadence Atlas essential document workflows from legacy <c>apps/fileshare/</c> per
/// <c>ADR-PLATFORM-20261201-non-commercial-capability-dispositions</c>.
/// </summary>
public sealed class InMemoryAtlasEssentialDocumentStoragePort : IAtlasEssentialDocumentStoragePort
{
    private readonly ConcurrentDictionary<string, EssentialDocumentPayload> _objects = new(StringComparer.Ordinal);

    public Task<(string StorageKey, string Sha256Digest)> StoreAsync(
        ClinicalTenantId tenantKey,
        Guid documentId,
        string contentType,
        byte[] contentBytes,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tenantKey.IsEmpty)
        {
            throw new ArgumentException("TenantKey must be non-empty.", nameof(tenantKey));
        }

        if (documentId == Guid.Empty)
        {
            throw new ArgumentException("DocumentId must be non-empty.", nameof(documentId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);
        ArgumentNullException.ThrowIfNull(contentBytes);
        if (contentBytes.Length == 0)
        {
            throw new ArgumentException("Essential document content must be non-empty.", nameof(contentBytes));
        }

        byte[] defensiveCopy = [.. contentBytes];
        string digest = Convert.ToHexStringLower(SHA256.HashData(defensiveCopy));
        string storageKey = $"atlas-etmf/{tenantKey.Value:D}/{documentId:D}";
        string mapKey = BuildMapKey(tenantKey, storageKey);

        _objects[mapKey] = new EssentialDocumentPayload(
            storageKey,
            contentType.Trim(),
            digest,
            defensiveCopy);

        return Task.FromResult((storageKey, digest));
    }

    public Task<EssentialDocumentPayload?> RetrieveAsync(
        ClinicalTenantId tenantKey,
        string storageKey,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tenantKey.IsEmpty || string.IsNullOrWhiteSpace(storageKey))
        {
            return Task.FromResult<EssentialDocumentPayload?>(null);
        }

        if (!_objects.TryGetValue(BuildMapKey(tenantKey, storageKey.Trim()), out EssentialDocumentPayload? stored))
        {
            return Task.FromResult<EssentialDocumentPayload?>(null);
        }

        return Task.FromResult<EssentialDocumentPayload?>(stored with
        {
            ContentBytes = [.. stored.ContentBytes],
        });
    }

    private static string BuildMapKey(ClinicalTenantId tenantKey, string storageKey) =>
        $"{tenantKey.Value:D}|{storageKey}";
}
