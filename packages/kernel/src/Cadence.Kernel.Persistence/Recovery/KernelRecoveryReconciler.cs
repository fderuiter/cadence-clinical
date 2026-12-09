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
    IClock clock) : IKernelRecoveryReconciler
{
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
        var tenantSummaries = new List<TenantReconciliationSummary>();
        var receiptOutcomes = new List<ReceiptReconciliationEntry>();
        var versionOutcomes = new List<VersionReconciliationEntry>();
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

            var sealCoversHead = chain.EntriesChecked == 0 || latestSeal >= chain.EntriesChecked;
            var tenantDiscrepancies = 0;

            if (!chain.IsIntact)
            {
                tenantDiscrepancies++;
                blockingReasons.Add(
                    $"Tenant '{tenantId}' audit chain is broken at sequence {chain.BrokenAtSequence}: {chain.Problem}");
            }

            if (requireAllChainsSealed && !sealCoversHead)
            {
                tenantDiscrepancies++;
                blockingReasons.Add(
                    $"Tenant '{tenantId}' audit chain head ({chain.EntriesChecked}) is not covered by a seal (latest seal: {latestSeal}).");
            }

            if (watermarksByTenant.TryGetValue(tenantId, out var watermark))
            {
                if (chain.EntriesChecked < watermark.AuditHeadSequence)
                {
                    tenantDiscrepancies++;
                    blockingReasons.Add(
                        $"Tenant '{tenantId}' candidate audit chain ({chain.EntriesChecked}) is shorter than manifest watermark ({watermark.AuditHeadSequence}).");
                }
                else if (chain.EntriesChecked == watermark.AuditHeadSequence
                    && !string.Equals(chain.LastHash, watermark.AuditHeadHash, StringComparison.Ordinal))
                {
                    tenantDiscrepancies++;
                    blockingReasons.Add(
                        $"Tenant '{tenantId}' candidate audit head hash does not match backup manifest watermark.");
                }
            }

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
        }

        var passed = blockingReasons.Count == 0;
        ReconciliationCertificate? certificate = null;
        if (passed)
        {
            var unsignedCert = new ReconciliationCertificate(
                Guid.CreateVersion7(reconciledAt),
                manifest.BackupId,
                candidateDigest,
                reconciledAt,
                caller.Actor.Id,
                receiptOutcomes.Count,
                versionOutcomes.Count,
                totalAuditEntries,
                CertificateSignature: string.Empty);
            certificate = unsignedCert with
            {
                CertificateSignature = signer.ComputeCertificateSignature(unsignedCert),
            };
        }

        var report = new ReconciliationReport(
            reportId,
            manifest.BackupId,
            candidateDigest,
            reconciledAt,
            passed ? ReconciliationStatus.Verified : ReconciliationStatus.Blocked,
            manifestSealValid,
            EligibleForActivation: passed,
            tenantSummaries,
            receiptOutcomes,
            versionOutcomes,
            blockingReasons,
            certificate);

        return CommandResult<ReconciliationReport>.Success(report);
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
