using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain.Audit;
using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Time;
using Cadence.Database.Tenancy;
using Cadence.Kernel;
using Cadence.Kernel.Persistence.Audit;
using Cadence.Kernel.Persistence.Tenancy;
using Cadence.Products.Assure.Persistence;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Platform.Host;

/// <summary>
/// Durable PostgreSQL audit chain verifier for <c>Cadence.Platform.Host</c> that independently verifies
/// Kernel's <c>kernel.audit_entries</c> / <c>kernel.audit_chain_seals</c> (via <see cref="IKernelAuditChainInspectionService"/>)
/// and Assure's <c>assure.audit_log_entries</c> (via <see cref="AssureDbContext"/>) with zero cross-schema SQL joins.
/// </summary>
internal sealed class PlatformDurableAuditVerifier(
    IServiceScopeFactory scopeFactory,
    IGxPClock clock,
    IKernelAuditChainInspectionService? kernelAuditInspector = null) : IGxPDurableAuditVerifier
{
    private readonly IServiceScopeFactory _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
    private readonly IGxPClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    private readonly IKernelAuditChainInspectionService? _kernelAuditInspector = kernelAuditInspector;

    public async Task<GxPDurableAuditVerificationResult> VerifyAsync(
        ClinicalTenantId tenantId,
        string? entityName = null,
        CancellationToken cancellationToken = default)
    {
        DateTimeOffset verifiedAt = _clock.UtcNow;
        if (tenantId.IsEmpty)
        {
            return new GxPDurableAuditVerificationResult(
                Verified: false,
                Status: GxPAuditVerificationStatus.Tampered,
                Message: "TenantId must be non-empty.",
                VerifiedCount: 0,
                LatestSealSequence: 0,
                MerkleRootSha256: Rfc6962MerkleTree.EmptyRootHash,
                VerifiedAtUtc: verifiedAt,
                FailureReason: "TenantId must be non-empty.");
        }

        // 1. Verify Kernel durable audit chain + seals (kernel schema only).
        long kernelChecked = 0;
        long latestSeal = 0;
        var allHashes = new List<string>();

        if (_kernelAuditInspector is not null)
        {
            var kernelTenant = new TenantId(tenantId.Value);
            KernelAuditChainInspectionResult kernelResult = await _kernelAuditInspector
                .InspectAsync(kernelTenant, cancellationToken)
                .ConfigureAwait(false);

            kernelChecked = kernelResult.EntriesChecked;
            latestSeal = kernelResult.LatestSealSequence;
            allHashes.AddRange(kernelResult.OrderedEntryHashes);

            if (!kernelResult.IsIntact)
            {
                string kernelRoot = Rfc6962MerkleTree.ComputeRoot(allHashes);
                string reason = kernelResult.Problem ?? "Kernel audit chain verification failed.";
                return new GxPDurableAuditVerificationResult(
                    Verified: false,
                    Status: GxPAuditVerificationStatus.Tampered,
                    Message: $"Kernel audit chain tamper detected at sequence #{kernelResult.BrokenAtSequence}: {reason}",
                    VerifiedCount: kernelChecked,
                    LatestSealSequence: latestSeal,
                    MerkleRootSha256: kernelRoot,
                    VerifiedAtUtc: verifiedAt,
                    BrokenAtSequence: kernelResult.BrokenAtSequence,
                    FailureReason: reason,
                    KernelEntriesVerified: kernelChecked,
                    AssureEntriesVerified: 0);
            }
        }

        // 2. Verify Assure durable audit chain (assure schema only — zero cross-schema SQL joins).
        using IServiceScope scope = _scopeFactory.CreateScope();
        AssureDbContext? assureDb = scope.ServiceProvider.GetService<AssureDbContext>();
        long assureChecked = 0;

        if (assureDb is not null)
        {
            IQueryable<AuditLogEntry> query = assureDb.AuditLogEntries.AsNoTracking()
                .Where(e => EF.Property<ClinicalTenantId>(e, StandaloneTenantModelExtensions.TenantPropertyName) == tenantId);

            if (!string.IsNullOrWhiteSpace(entityName))
            {
                string trimmed = entityName.Trim();
                query = query.Where(e => e.EntityName == trimmed);
            }

            List<AuditLogEntry> assureRows = await query
                .OrderBy(e => e.EntityName)
                .ThenBy(e => e.VersionIndex)
                .ThenBy(e => e.Timestamp)
                .ThenBy(e => e.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            if (assureRows.Count > 0)
            {
                GxPAuditVerificationResult assureResult = PostgresGxPMerkleAuditService<AssureDbContext>
                    .VerifyDbContextChain(assureDb, tenantId, entityName);

                assureChecked = assureResult.VerifiedCount;
                allHashes.AddRange(assureRows.Select(static r => r.BlockHash));

                if (!assureResult.IsValid)
                {
                    string partialRoot = Rfc6962MerkleTree.ComputeRoot(allHashes);
                    string reason = assureResult.FailureReason ?? "Assure audit chain verification failed.";
                    return new GxPDurableAuditVerificationResult(
                        Verified: false,
                        Status: GxPAuditVerificationStatus.Tampered,
                        Message: $"Assure audit chain tamper detected: {reason}",
                        VerifiedCount: kernelChecked + assureChecked,
                        LatestSealSequence: latestSeal,
                        MerkleRootSha256: partialRoot,
                        VerifiedAtUtc: verifiedAt,
                        BrokenAtSequence: assureChecked + 1,
                        FailureReason: reason,
                        KernelEntriesVerified: kernelChecked,
                        AssureEntriesVerified: assureChecked);
                }
            }
        }

        long totalVerified = kernelChecked + assureChecked;
        string merkleRoot = Rfc6962MerkleTree.ComputeRoot(allHashes);

        if (totalVerified == 0)
        {
            return new GxPDurableAuditVerificationResult(
                Verified: false,
                Status: GxPAuditVerificationStatus.UninitializedEmpty,
                Message: "Audit ledger is uninitialized (0 PostgreSQL entries). Verification requires at least one persisted entry.",
                VerifiedCount: 0,
                LatestSealSequence: latestSeal,
                MerkleRootSha256: merkleRoot,
                VerifiedAtUtc: verifiedAt,
                FailureReason: "No durable audit entries have been persisted for this tenant.",
                KernelEntriesVerified: 0,
                AssureEntriesVerified: 0);
        }

        string sealNote = latestSeal > 0
            ? $"anchored to Kernel Seal #{latestSeal}"
            : "with intact sequential PostgreSQL chaining";

        return new GxPDurableAuditVerificationResult(
            Verified: true,
            Status: GxPAuditVerificationStatus.Verified,
            Message: $"Chain Intact — {totalVerified} PostgreSQL entries verified {sealNote}.",
            VerifiedCount: totalVerified,
            LatestSealSequence: latestSeal,
            MerkleRootSha256: merkleRoot,
            VerifiedAtUtc: verifiedAt,
            KernelEntriesVerified: kernelChecked,
            AssureEntriesVerified: assureChecked);
    }
}
