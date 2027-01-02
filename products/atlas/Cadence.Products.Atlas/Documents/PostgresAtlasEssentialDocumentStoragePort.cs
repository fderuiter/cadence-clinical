using System;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Time;
using Cadence.Products.Atlas.Contracts;
using Cadence.Products.Atlas.Persistence;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Atlas.Documents;

/// <summary>
/// Durable, tenant-isolated PostgreSQL implementation of <see cref="IAtlasEssentialDocumentStoragePort"/>
/// persisting essential document binaries into <c>atlas.atlas_essential_document_blobs</c> under forced RLS.
/// </summary>
public sealed class PostgresAtlasEssentialDocumentStoragePort(
    AtlasDbContext db,
    IGxPClock clock) : IAtlasEssentialDocumentStoragePort
{
    private readonly AtlasDbContext _db = db ?? throw new ArgumentNullException(nameof(db));
    private readonly IGxPClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));

    public async Task<(string StorageKey, string Sha256Digest)> StoreAsync(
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

        var blob = new AtlasEssentialDocumentBlobRecord
        {
            Id = Guid.CreateVersion7(),
            TenantId = tenantKey,
            DocumentId = documentId,
            StorageKey = storageKey,
            ContentType = contentType.Trim(),
            SizeBytes = defensiveCopy.LongLength,
            Sha256Digest = digest,
            ContentBytes = defensiveCopy,
            CreatedAt = _clock.UtcNow.UtcDateTime,
            CreatedBy = "atlas-document-storage",
            ReasonForChange = "Essential document binary payload persisted",
            VersionIndex = 1,
        };

        await _db.EssentialDocumentBlobs.AddAsync(blob, cancellationToken).ConfigureAwait(false);
        return (storageKey, digest);
    }

    public async Task<EssentialDocumentPayload?> RetrieveAsync(
        ClinicalTenantId tenantKey,
        string storageKey,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tenantKey.IsEmpty || string.IsNullOrWhiteSpace(storageKey))
        {
            return null;
        }

        string normalizedKey = storageKey.Trim();
        AtlasEssentialDocumentBlobRecord? blob = await _db.EssentialDocumentBlobs
            .AsNoTracking()
            .FirstOrDefaultAsync(
                b => b.TenantId == tenantKey && b.StorageKey == normalizedKey,
                cancellationToken)
            .ConfigureAwait(false);

        if (blob is null)
        {
            return null;
        }

        VerifyDigestIntegrity(blob.ContentBytes, blob.Sha256Digest, blob.DocumentId);

        return new EssentialDocumentPayload(
            blob.StorageKey,
            blob.ContentType,
            blob.Sha256Digest,
            [.. blob.ContentBytes]);
    }

    private static void VerifyDigestIntegrity(byte[] contentBytes, string expectedHexDigest, Guid documentId)
    {
        byte[] expectedHash;
        try
        {
            expectedHash = Convert.FromHexString(expectedHexDigest);
        }
        catch (FormatException ex)
        {
            throw new InvalidOperationException(
                $"Stored SHA-256 digest for essential document '{documentId:D}' is malformed.",
                ex);
        }

        byte[] actualHash = SHA256.HashData(contentBytes);
        if (expectedHash.Length != actualHash.Length
            || !CryptographicOperations.FixedTimeEquals(actualHash, expectedHash))
        {
            throw new InvalidOperationException(
                $"Essential document '{documentId:D}' failed SHA-256 integrity verification on retrieval.");
        }
    }
}
