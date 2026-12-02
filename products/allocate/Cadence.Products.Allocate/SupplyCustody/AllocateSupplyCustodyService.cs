using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Products.Allocate.Contracts;
using Cadence.Products.Allocate.Randomization;

namespace Cadence.Products.Allocate.SupplyCustody;

/// <summary>
/// Clinical supply kit custody lifecycle service (receive, dispense, reconcile) for Cadence Allocate.
/// </summary>
public sealed class AllocateSupplyCustodyService(
    IGxPClock clock,
    IGxPMerkleAuditService auditService,
    AllocateStateStore store) : IAllocateSupplyCustodyService
{
    private readonly IGxPClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly IGxPMerkleAuditService _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));
    private readonly AllocateStateStore _store = store ?? throw new ArgumentNullException(nameof(store));

    /// <inheritdoc />
    public Task<SupplyKitCustodySummary> ReceiveKitAsync(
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

        string scopeKey = AllocateStateStore.StudyScopeKey(request.TenantKey, request.StudyKey);
        lock (_store.GetGate(scopeKey))
        {
            Guid kitId = Guid.CreateVersion7();
            string kitReference = request.KitReference.Trim();
            string lotNumber = request.LotNumber.Trim();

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

            GxPAuditChainEntry auditEntry = _auditService.Append(new GxPAuditEntryInput(
                request.TenantKey,
                caller.ActorId,
                "RECEIVE_SUPPLY_KIT",
                "AllocateSupplyKit",
                kitId.ToString("D"),
                request.ReasonForChange.Trim(),
                payloadJson,
                nowUtc));

            var summary = new SupplyKitCustodySummary(
                kitId,
                request.TenantKey,
                request.StudyKey,
                request.SiteKey,
                kitReference,
                lotNumber,
                "Received",
                null,
                request.ExpiresAtUtc,
                auditEntry.BlockHash,
                nowUtc);

            _store.AddKit(scopeKey, summary);
            return Task.FromResult(summary);
        }
    }

    /// <inheritdoc />
    public Task<SupplyKitCustodySummary> DispenseKitAsync(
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

        string scopeKey = AllocateStateStore.StudyScopeKey(request.TenantKey, request.StudyKey);
        lock (_store.GetGate(scopeKey))
        {
            DateTimeOffset nowUtc = _clock.UtcNow;
            SupplyKitCustodySummary updated = _store.UpdateKit(scopeKey, request.KitId, existing =>
            {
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
                    kit_id = existing.KitId,
                    study_key = request.StudyKey.Value,
                    kit_reference = existing.KitReference,
                    participant_key = request.ParticipantKey.Value,
                    status = "Dispensed",
                });

                GxPAuditChainEntry auditEntry = _auditService.Append(new GxPAuditEntryInput(
                    request.TenantKey,
                    caller.ActorId,
                    "DISPENSE_SUPPLY_KIT",
                    "AllocateSupplyKit",
                    existing.KitId.ToString("D"),
                    request.ReasonForChange.Trim(),
                    payloadJson,
                    nowUtc));

                return existing with
                {
                    Status = "Dispensed",
                    DispensedToParticipantKey = request.ParticipantKey,
                    AuditBlockHash = auditEntry.BlockHash,
                    UpdatedAtUtc = nowUtc,
                };
            });

            return Task.FromResult(updated);
        }
    }

    /// <inheritdoc />
    public Task<SupplyKitCustodySummary> ReconcileKitAsync(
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

        string scopeKey = AllocateStateStore.StudyScopeKey(tenantKey, studyKey);
        lock (_store.GetGate(scopeKey))
        {
            DateTimeOffset nowUtc = _clock.UtcNow;
            SupplyKitCustodySummary updated = _store.UpdateKit(scopeKey, kitId, existing =>
            {
                if (!string.Equals(existing.Status, "Dispensed", StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"Supply kit '{existing.KitReference}' cannot be reconciled from status '{existing.Status}'.");
                }

                string payloadJson = JsonSerializer.Serialize(new
                {
                    kit_id = existing.KitId,
                    study_key = studyKey.Value,
                    kit_reference = existing.KitReference,
                    status = "Reconciled",
                });

                GxPAuditChainEntry auditEntry = _auditService.Append(new GxPAuditEntryInput(
                    tenantKey,
                    caller.ActorId,
                    "RECONCILE_SUPPLY_KIT",
                    "AllocateSupplyKit",
                    existing.KitId.ToString("D"),
                    reasonForChange.Trim(),
                    payloadJson,
                    nowUtc));

                return existing with
                {
                    Status = "Reconciled",
                    AuditBlockHash = auditEntry.BlockHash,
                    UpdatedAtUtc = nowUtc,
                };
            });

            return Task.FromResult(updated);
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<SupplyKitCustodySummary>> ListKitsAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tenantKey.IsEmpty || studyKey.IsEmpty)
        {
            return Task.FromResult<IReadOnlyList<SupplyKitCustodySummary>>([]);
        }

        string scopeKey = AllocateStateStore.StudyScopeKey(tenantKey, studyKey);
        lock (_store.GetGate(scopeKey))
        {
            return Task.FromResult(_store.GetKits(scopeKey));
        }
    }
}
