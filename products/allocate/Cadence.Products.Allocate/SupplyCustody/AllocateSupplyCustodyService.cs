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
using Cadence.Products.Allocate.Contracts;
using Cadence.Products.Allocate.Persistence;
using Cadence.Products.Allocate.Randomization;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Allocate.SupplyCustody;

/// <summary>
/// Clinical supply kit custody lifecycle service (receive, dispense, reconcile) for Cadence Allocate
/// persisted in schema <c>allocate</c>.
/// </summary>
public sealed class AllocateSupplyCustodyService(
    IGxPClock clock,
    IGxPMerkleAuditService<AllocateDbContext> auditService,
    AllocateDbContext db) : IAllocateSupplyCustodyService
{
    private readonly IGxPClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly IGxPMerkleAuditService<AllocateDbContext> _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));
    private readonly AllocateDbContext _db = db ?? throw new ArgumentNullException(nameof(db));

    /// <inheritdoc />
    public async Task<SupplyKitCustodySummary> ReceiveKitAsync(
        GxPCallerContext caller,
        SupplyKitReceiptRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(request);
        AllocateRandomizationService.ValidateCallerAndScope(caller, request.TenantKey, request.StudyKey);

        if (request.SiteKey.IsEmpty)
        {
            throw new ArgumentException("SiteKey must be non-empty.", nameof(request));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(request.KitReference);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.LotNumber);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ReasonForChange);

        DateTimeOffset nowUtc = _clock.UtcNow;
        if (request.ExpiresAtUtc <= nowUtc)
        {
            throw new ArgumentException("Supply kit expiration timestamp must be in the future.", nameof(request));
        }

        string kitReference = request.KitReference.Trim();
        string lotNumber = request.LotNumber.Trim();
        string reasonForChange = request.ReasonForChange.Trim();

        return await _db.ExecuteGxPProductWriteAsync(async ct =>
        {
            bool exists = await _db.SupplyKits
                .AsNoTracking()
                .AnyAsync(
                    k => k.TenantId == request.TenantKey
                        && k.StudyKey == request.StudyKey
                        && k.KitReference == kitReference,
                    ct)
                .ConfigureAwait(false);
            if (exists)
            {
                throw new InvalidOperationException($"Supply kit '{kitReference}' is already registered for this study.");
            }

            Guid kitId = Guid.CreateVersion7();

            string payloadJson = JsonSerializer.Serialize(new
            {
                kit_id = kitId,
                study_key = request.StudyKey.Value,
                site_key = request.SiteKey.Value,
                kit_reference = kitReference,
                lot_number = lotNumber,
                status = "Received",
                expires_at_utc = request.ExpiresAtUtc,
            });

            GxPAuditChainEntry auditEntry = await _auditService.StageAppendAsync(
                _db,
                new GxPAuditEntryInput(
                    request.TenantKey,
                    caller.ActorId,
                    "RECEIVE_SUPPLY_KIT",
                    "AllocateSupplyKit",
                    kitId.ToString("D"),
                    reasonForChange,
                    payloadJson,
                    nowUtc),
                ct).ConfigureAwait(false);

            var entity = new AllocateSupplyKit
            {
                Id = kitId,
                TenantId = request.TenantKey,
                StudyKey = request.StudyKey,
                SiteKey = request.SiteKey,
                KitReference = kitReference,
                LotNumber = lotNumber,
                Status = "Received",
                DispensedToParticipantKey = null,
                ExpiresAtUtc = request.ExpiresAtUtc,
                AuditBlockHash = auditEntry.BlockHash,
                UpdatedAtUtc = nowUtc,
                CreatedAt = nowUtc.UtcDateTime,
                CreatedBy = caller.ActorId,
                ReasonForChange = reasonForChange,
                VersionIndex = 1,
            };

            _db.SupplyKits.Add(entity);
            return ToSummary(entity);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<SupplyKitCustodySummary> DispenseKitAsync(
        GxPCallerContext caller,
        SupplyKitDispenseRequest request,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(request);
        AllocateRandomizationService.ValidateCallerAndScope(caller, request.TenantKey, request.StudyKey);

        if (request.KitId == Guid.Empty)
        {
            throw new ArgumentException("KitId must be non-empty.", nameof(request));
        }

        if (request.ParticipantKey.IsEmpty)
        {
            throw new ArgumentException("ParticipantKey must be non-empty.", nameof(request));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(request.ReasonForChange);
        string reasonForChange = request.ReasonForChange.Trim();

        return await _db.ExecuteGxPProductWriteAsync(async ct =>
        {
            AllocateSupplyKit existing = await _db.SupplyKits
                .FirstOrDefaultAsync(
                    k => k.TenantId == request.TenantKey
                        && k.StudyKey == request.StudyKey
                        && k.Id == request.KitId,
                    ct)
                .ConfigureAwait(false)
                ?? throw new KeyNotFoundException($"Supply kit '{request.KitId:D}' was not found.");

            DateTimeOffset nowUtc = _clock.UtcNow;
            if (!string.Equals(existing.Status, "Received", StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"Supply kit '{existing.KitReference}' cannot be dispensed from status '{existing.Status}'.");
            }

            if (existing.ExpiresAtUtc <= nowUtc)
            {
                throw new InvalidOperationException($"Supply kit '{existing.KitReference}' is expired.");
            }

            string payloadJson = JsonSerializer.Serialize(new
            {
                kit_id = existing.Id,
                study_key = request.StudyKey.Value,
                kit_reference = existing.KitReference,
                participant_key = request.ParticipantKey.Value,
                status = "Dispensed",
            });

            GxPAuditChainEntry auditEntry = await _auditService.StageAppendAsync(
                _db,
                new GxPAuditEntryInput(
                    request.TenantKey,
                    caller.ActorId,
                    "DISPENSE_SUPPLY_KIT",
                    "AllocateSupplyKit",
                    existing.Id.ToString("D"),
                    reasonForChange,
                    payloadJson,
                    nowUtc),
                ct).ConfigureAwait(false);

            existing.Status = "Dispensed";
            existing.DispensedToParticipantKey = request.ParticipantKey;
            existing.AuditBlockHash = auditEntry.BlockHash;
            existing.UpdatedAtUtc = nowUtc;
            existing.ReasonForChange = reasonForChange;
            existing.VersionIndex += 1;

            return ToSummary(existing);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<SupplyKitCustodySummary> ReconcileKitAsync(
        GxPCallerContext caller,
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        Guid kitId,
        string reasonForChange,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        AllocateRandomizationService.ValidateCallerAndScope(caller, tenantKey, studyKey);

        if (kitId == Guid.Empty)
        {
            throw new ArgumentException("KitId must be non-empty.", nameof(kitId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(reasonForChange);
        string trimmedReason = reasonForChange.Trim();

        return await _db.ExecuteGxPProductWriteAsync(async ct =>
        {
            AllocateSupplyKit existing = await _db.SupplyKits
                .FirstOrDefaultAsync(
                    k => k.TenantId == tenantKey
                        && k.StudyKey == studyKey
                        && k.Id == kitId,
                    ct)
                .ConfigureAwait(false)
                ?? throw new KeyNotFoundException($"Supply kit '{kitId:D}' was not found.");

            DateTimeOffset nowUtc = _clock.UtcNow;
            if (!string.Equals(existing.Status, "Dispensed", StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"Supply kit '{existing.KitReference}' cannot be reconciled from status '{existing.Status}'.");
            }

            string payloadJson = JsonSerializer.Serialize(new
            {
                kit_id = existing.Id,
                study_key = studyKey.Value,
                kit_reference = existing.KitReference,
                status = "Reconciled",
            });

            GxPAuditChainEntry auditEntry = await _auditService.StageAppendAsync(
                _db,
                new GxPAuditEntryInput(
                    tenantKey,
                    caller.ActorId,
                    "RECONCILE_SUPPLY_KIT",
                    "AllocateSupplyKit",
                    existing.Id.ToString("D"),
                    trimmedReason,
                    payloadJson,
                    nowUtc),
                ct).ConfigureAwait(false);

            existing.Status = "Reconciled";
            existing.AuditBlockHash = auditEntry.BlockHash;
            existing.UpdatedAtUtc = nowUtc;
            existing.ReasonForChange = trimmedReason;
            existing.VersionIndex += 1;

            return ToSummary(existing);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<SupplyKitCustodySummary>> ListKitsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tenantKey.IsEmpty || studyKey.IsEmpty)
        {
            return [];
        }

        return await _db.SupplyKits
            .AsNoTracking()
            .Where(k => k.TenantId == tenantKey && k.StudyKey == studyKey)
            .OrderBy(k => k.KitReference)
            .Select(k => new SupplyKitCustodySummary(
                k.Id,
                k.TenantId,
                k.StudyKey,
                k.SiteKey,
                k.KitReference,
                k.LotNumber,
                k.Status,
                k.DispensedToParticipantKey,
                k.ExpiresAtUtc,
                k.AuditBlockHash,
                k.UpdatedAtUtc))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    private static SupplyKitCustodySummary ToSummary(AllocateSupplyKit entity) =>
        new(
            entity.Id,
            entity.TenantId,
            entity.StudyKey,
            entity.SiteKey,
            entity.KitReference,
            entity.LotNumber,
            entity.Status,
            entity.DispensedToParticipantKey,
            entity.ExpiresAtUtc,
            entity.AuditBlockHash,
            entity.UpdatedAtUtc);
}
