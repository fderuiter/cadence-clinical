using System;
using System.Globalization;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Products.Atlas.Contracts;
using Cadence.Products.Atlas.Persistence;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Atlas.Documents;

public sealed partial class AtlasDocumentService
{
    public async Task<EssentialDocumentDescriptor?> RetrieveDocumentMetadataAsync(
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

        return record is null ? null : MapToDescriptor(record);
    }

    public async Task<EssentialDocumentDescriptor> SignOffDocumentAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        Guid documentId,
        string signingIntent,
        string reasonForChange,
        string verifiedSignerDisplayName,
        string signatureReceiptId,
        long? expectedVersionIndex,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(caller);
        cancellationToken.ThrowIfCancellationRequested();

        EnsureValidCallerAndTenant(caller, tenantKey);
        if (documentId == Guid.Empty)
        {
            throw new ArgumentException("DocumentId must be non-empty.", nameof(documentId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(signingIntent);
        ArgumentException.ThrowIfNullOrWhiteSpace(reasonForChange);
        ArgumentException.ThrowIfNullOrWhiteSpace(verifiedSignerDisplayName);
        ArgumentException.ThrowIfNullOrWhiteSpace(signatureReceiptId);

        string trimmedIntent = signingIntent.Trim();
        string trimmedReason = reasonForChange.Trim();
        string trimmedSigner = verifiedSignerDisplayName.Trim();
        string trimmedReceipt = signatureReceiptId.Trim();
        DateTimeOffset signedAtUtc = _clock.UtcNow;

        return await _db.ExecuteGxPProductWriteAsync(async ct =>
        {
            AtlasEssentialDocumentRecord? record = await _db.EssentialDocumentRecords
                .FirstOrDefaultAsync(d => d.Id == documentId && d.TenantId == tenantKey, ct)
                .ConfigureAwait(false);

            if (record is null)
            {
                throw new KeyNotFoundException($"Essential document '{documentId:D}' was not found.");
            }

            if (expectedVersionIndex.HasValue && record.VersionIndex != expectedVersionIndex.Value)
            {
                throw new AtlasDocumentConcurrencyException(expectedVersionIndex.Value, record.VersionIndex);
            }

            if (!string.Equals(record.Status, "DRAFT", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(record.Status, "PENDING_QC", StringComparison.OrdinalIgnoreCase))
            {
                throw new AtlasDocumentInvalidStateException(record.Status);
            }

            record.VersionIndex++;
            string manifestation = string.Create(
                CultureInfo.InvariantCulture,
                $"{trimmedSigner} | {trimmedIntent} | {signedAtUtc:O} | doc={record.Id:D} | v={record.VersionIndex} | sha256={record.Sha256Digest}");

            string payloadJson = JsonSerializer.Serialize(new
            {
                document_id = record.Id,
                version_index = record.VersionIndex,
                previous_status = record.Status,
                status = "APPROVED",
                sha256_digest = record.Sha256Digest,
                signer = trimmedSigner,
                signed_at_utc = signedAtUtc,
                signature_receipt_id = trimmedReceipt,
                signature_manifestation = manifestation,
                signing_intent = trimmedIntent,
            });

            GxPAuditChainEntry audit = await _auditService.StageAppendAsync(
                _db,
                new GxPAuditEntryInput(
                    tenantKey,
                    caller.ActorId,
                    "SIGN_OFF_ESSENTIAL_DOCUMENT",
                    "AtlasEssentialDocumentRecord",
                    record.Id.ToString("D"),
                    trimmedReason,
                    payloadJson,
                    signedAtUtc),
                ct).ConfigureAwait(false);

            record.Status = "APPROVED";
            record.Signer = trimmedSigner;
            record.SignedAtUtc = signedAtUtc;
            record.SignatureReceiptId = trimmedReceipt;
            record.SignatureManifestation = manifestation;
            record.ReasonForChange = trimmedReason;
            record.AuditBlockHash = audit.BlockHash;

            return MapToDescriptor(record);
        }, cancellationToken).ConfigureAwait(false);
    }
}
