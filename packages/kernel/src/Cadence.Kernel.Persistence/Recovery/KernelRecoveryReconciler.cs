using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Commands;
using Cadence.Kernel.Persistence.Commands;
using Cadence.Kernel.Persistence.Tenancy;
using Cadence.Kernel.Recovery;
using Cadence.Kernel.Time;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Kernel.Persistence.Recovery;

/// <summary>
/// Reconciles an isolated restored candidate database against a <see cref="BackupManifest"/>, extending
/// <see cref="KernelAuditChainVerifier"/> (<c>CORE-FEAT-754</c>). Verifies manifest seal and artifact digests,
/// validates every in-scope tenant's audit chain and seals, and cross-checks every acknowledged write receipt
/// (<c>idempotency_records</c>) and persisted clinical revision (<c>provenance_activities</c>) against
/// <c>audit_entries</c>. Deterministically returns <see cref="ReconciliationStatus.Blocked"/> whenever evidence is
/// missing, broken, or tampered, and never leaks blinded treatment data or IdentityVault PII in summaries.
/// </summary>
internal sealed class KernelRecoveryReconciler(
    KernelTenantDbContextFactory contextFactory,
    KernelAuditChainVerifier auditChainVerifier,
    IRecoveryScopeAuthorizer scopeAuthorizer,
    RecoveryManifestSigner signer,
    IClock clock,
    IEnumerable<IRecoverySchemaParticipant>? schemaParticipants = null) : IKernelRecoveryReconciler
{
    private const string CoreSignaturesParticipantName = "core.signatures";

    private readonly IRecoverySchemaParticipant[] _schemaParticipants = (schemaParticipants ?? [])
        .GroupBy(static p => p.SchemaName, StringComparer.Ordinal)
        .Select(static g => g.First())
        .OrderBy(static p => p.SchemaName, StringComparer.Ordinal)
        .ToArray();
    /// <inheritdoc />
    public async Task<CommandResult<ReconciliationReport>> ReconcileAsync(
        RecoveryCallerContext caller,
        BackupManifest manifest,
        string candidateDigest,
        bool requireAllChainsSealed = true,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentException.ThrowIfNullOrWhiteSpace(candidateDigest);

        if (scopeAuthorizer.Authorize(caller, manifest.DeclaredScope, RecoveryCapabilities.ReconcileCandidate) is { } denial)
        {
            return denial;
        }

        var reconciledAt = KernelTimestamps.ToStoredPrecision(clock.UtcNow);
        var reportId = Guid.CreateVersion7(reconciledAt);
        var blockingReasons = new List<string>();

        var manifestSealValid = signer.VerifyManifestSeal(manifest);
        if (!manifestSealValid)
        {
            blockingReasons.Add("Backup manifest integrity seal verification failed.");
        }

        if (!manifest.IsEligibleForActivation || manifest.CompletenessStatus != BackupCompletenessStatus.Complete)
        {
            blockingReasons.Add("Backup manifest is marked incomplete or ineligible for activation.");
        }

        if (manifest.Artifacts.Count == 0 || manifest.Artifacts.Any(a => !KernelBackupCaptureService.IsValidSha256Hex(a.Sha256Hex)))
        {
            blockingReasons.Add("Backup manifest artifacts are missing or contain invalid SHA-256 digests.");
        }

        var watermarksByTenant = manifest.TenantWatermarks.ToDictionary(w => w.TenantId);
        var schemaWatermarksByKey = (manifest.SchemaWatermarks ?? [])
            .ToDictionary(w => (w.TenantId, w.SchemaName));
        var signatureWatermarksByTenant = (manifest.SignatureWatermarks ?? [])
            .ToDictionary(w => w.TenantId);
        var tenantSummaries = new List<TenantReconciliationSummary>();
        var receiptOutcomes = new List<ReceiptReconciliationEntry>();
        var versionOutcomes = new List<VersionReconciliationEntry>();
        var schemaSummaries = new List<SchemaReconciliationSummary>();
        long totalAuditEntries = 0;

        foreach (var tenantId in manifest.DeclaredScope.TenantIds.Distinct().OrderBy(t => t.Value))
        {
            var chain = await auditChainVerifier.VerifyAsync(tenantId, cancellationToken).ConfigureAwait(false);
            totalAuditEntries += chain.EntriesChecked;

            await using var db = contextFactory.Create(tenantId);

            var latestSeal = await db.AuditChainSeals.AsNoTracking()
                .Where(s => s.TenantId == tenantId)
                .Select(s => (long?)s.Sequence)
                .MaxAsync(cancellationToken)
                .ConfigureAwait(false) ?? 0L;

            watermarksByTenant.TryGetValue(tenantId, out var watermark);
            var (sealCoversHead, tenantDiscrepancies) = RecoverySharedLogic.EvaluateTenantChainAndWatermark(
                tenantId,
                chain.IsIntact,
                chain.EntriesChecked,
                chain.BrokenAtSequence,
                chain.Problem,
                chain.LastHash,
                latestSeal,
                requireAllChainsSealed,
                watermark,
                blockingReasons);

            var audits = await db.AuditEntries.AsNoTracking()
                .Where(e => e.TenantId == tenantId)
                .Select(e => new AuditProjection(
                    e.ActivityId,
                    e.Sequence,
                    e.Hash,
                    e.Outcome,
                    e.AggregateType,
                    e.AggregateId,
                    e.AggregateVersion))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            var auditsByActivity = audits
                .GroupBy(a => a.ActivityId)
                .ToDictionary(g => g.Key, g => g.OrderBy(a => a.Sequence).ToList());

            var receipts = await db.IdempotencyRecords.AsNoTracking()
                .Where(r => r.TenantId == tenantId)
                .OrderBy(r => r.RecordedAt)
                .ThenBy(r => r.IdempotencyKey)
                .Select(r => new { r.IdempotencyKey, r.CommandType, r.ActivityId })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            foreach (var receipt in receipts)
            {
                var matchedAudit = auditsByActivity.TryGetValue(receipt.ActivityId, out var list)
                    ? list.FirstOrDefault(a => string.Equals(a.Outcome, "Committed", StringComparison.Ordinal))
                    : null;

                if (matchedAudit is null)
                {
                    tenantDiscrepancies++;
                    var discrepancy = $"Acknowledged write receipt '{receipt.IdempotencyKey}' ({receipt.CommandType}) has no matching committed audit transition.";
                    blockingReasons.Add(discrepancy);
                    receiptOutcomes.Add(new ReceiptReconciliationEntry(
                        tenantId,
                        receipt.IdempotencyKey,
                        receipt.CommandType,
                        receipt.ActivityId,
                        AuditSequence: null,
                        AuditHash: null,
                        HasMatchingAuditTransition: false,
                        Discrepancy: discrepancy));
                }
                else
                {
                    receiptOutcomes.Add(new ReceiptReconciliationEntry(
                        tenantId,
                        receipt.IdempotencyKey,
                        receipt.CommandType,
                        receipt.ActivityId,
                        matchedAudit.Sequence,
                        matchedAudit.Hash,
                        HasMatchingAuditTransition: true,
                        Discrepancy: null));
                }
            }

            var committedRevisions = await db.ProvenanceActivities.AsNoTracking()
                .Where(p => p.TenantId == tenantId
                    && p.Outcome == "Committed"
                    && p.AggregateType != null
                    && p.AggregateId != null
                    && p.AggregateVersion != null)
                .OrderBy(p => p.RecordedAt)
                .ThenBy(p => p.Id)
                .Select(p => new
                {
                    p.Id,
                    AggregateType = p.AggregateType!,
                    AggregateId = p.AggregateId!,
                    AggregateVersion = p.AggregateVersion!.Value,
                })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            foreach (var rev in committedRevisions)
            {
                var matchedAudit = auditsByActivity.TryGetValue(rev.Id, out var list)
                    ? list.FirstOrDefault(a =>
                        string.Equals(a.AggregateType, rev.AggregateType, StringComparison.Ordinal)
                        && string.Equals(a.AggregateId, rev.AggregateId, StringComparison.Ordinal)
                        && a.AggregateVersion == rev.AggregateVersion)
                    : null;

                if (matchedAudit is null)
                {
                    tenantDiscrepancies++;
                    var discrepancy = $"Persisted clinical revision {rev.AggregateType}:{rev.AggregateId}@v{rev.AggregateVersion} lacks a matching audit transition.";
                    blockingReasons.Add(discrepancy);
                    versionOutcomes.Add(new VersionReconciliationEntry(
                        tenantId,
                        rev.AggregateType,
                        rev.AggregateId,
                        rev.AggregateVersion,
                        rev.Id,
                        AuditSequence: null,
                        AuditHash: null,
                        HasMatchingAuditTransition: false,
                        Discrepancy: discrepancy));
                }
                else
                {
                    versionOutcomes.Add(new VersionReconciliationEntry(
                        tenantId,
                        rev.AggregateType,
                        rev.AggregateId,
                        rev.AggregateVersion,
                        rev.Id,
                        matchedAudit.Sequence,
                        matchedAudit.Hash,
                        HasMatchingAuditTransition: true,
                        Discrepancy: null));
                }
            }

            tenantSummaries.Add(new TenantReconciliationSummary(
                tenantId,
                chain.IsIntact,
                chain.EntriesChecked,
                latestSeal,
                sealCoversHead,
                receipts.Count,
                committedRevisions.Count,
                tenantDiscrepancies,
                chain.Problem));

            var verifiedAuditRefs = new List<VerifiedSchemaAuditReference>();
            foreach (var audit in audits)
            {
                if (!string.IsNullOrWhiteSpace(audit.AggregateType) && !string.IsNullOrWhiteSpace(audit.AggregateId))
                {
                    verifiedAuditRefs.Add(new VerifiedSchemaAuditReference(
                        "kernel",
                        audit.AggregateType,
                        audit.AggregateId,
                        audit.AggregateVersion ?? 0,
                        audit.Outcome,
                        audit.Hash));
                }
            }

            var registeredSchemaNames = new HashSet<string>(_schemaParticipants.Select(static p => p.SchemaName), StringComparer.Ordinal);
            foreach (var expectedSw in (manifest.SchemaWatermarks ?? []).Where(w => w.TenantId == tenantId))
            {
                if (!registeredSchemaNames.Contains(expectedSw.SchemaName))
                {
                    blockingReasons.Add($"Backup manifest requires schema '{expectedSw.SchemaName}' which is missing from candidate reconciliation participants.");
                }
            }

            var auditParticipants = _schemaParticipants
                .Where(static p => !string.Equals(p.SchemaName, CoreSignaturesParticipantName, StringComparison.Ordinal))
                .ToList();
            var signatureParticipants = _schemaParticipants
                .Where(static p => string.Equals(p.SchemaName, CoreSignaturesParticipantName, StringComparison.Ordinal))
                .ToList();

            foreach (var participant in auditParticipants)
            {
                schemaWatermarksByKey.TryGetValue((tenantId, participant.SchemaName), out var expectedSw);
                var result = await participant.ReconcileSchemaAsync(
                    caller,
                    tenantId,
                    expectedSw,
                    expectedSignatureWatermark: null,
                    verifiedAuditRefs,
                    cancellationToken).ConfigureAwait(false);

                schemaSummaries.Add(result.Summary);
                totalAuditEntries += result.Summary.AuditEntriesChecked;
                blockingReasons.AddRange(result.BlockingReasons);
                if (result.VerifiedAuditReferences is { Count: > 0 } refs)
                {
                    verifiedAuditRefs.AddRange(refs);
                }
            }

            signatureWatermarksByTenant.TryGetValue(tenantId, out var expectedSigWm);
            if (signatureParticipants.Count == 0 && expectedSigWm is { ReceiptCount: > 0 })
            {
                blockingReasons.Add("Backup manifest contains Core electronic signature receipts, but no Core signature recovery participant is registered.");
            }

            foreach (var sigParticipant in signatureParticipants)
            {
                var result = await sigParticipant.ReconcileSchemaAsync(
                    caller,
                    tenantId,
                    expectedWatermark: null,
                    expectedSigWm,
                    verifiedAuditRefs,
                    cancellationToken).ConfigureAwait(false);

                schemaSummaries.Add(result.Summary);
                blockingReasons.AddRange(result.BlockingReasons);
            }
        }

        return RecoverySharedLogic.BuildReconciliationResult(
            reportId,
            manifest,
            candidateDigest,
            reconciledAt,
            caller.Actor.Id,
            manifestSealValid,
            tenantSummaries,
            receiptOutcomes,
            versionOutcomes,
            blockingReasons,
            totalAuditEntries,
            signer.ComputeCertificateSignature,
            schemaSummaries);
    }

    private sealed record AuditProjection(
        Guid ActivityId,
        long Sequence,
        string Hash,
        string Outcome,
        string? AggregateType,
        string? AggregateId,
        long? AggregateVersion);
}
