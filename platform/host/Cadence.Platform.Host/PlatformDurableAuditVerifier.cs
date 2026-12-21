using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Time;
using Cadence.Kernel;
using Cadence.Kernel.Persistence.Audit;

namespace Cadence.Platform.Host;

/// <summary>
/// Durable PostgreSQL audit chain verifier for <c>Cadence.Platform.Host</c> that independently verifies
/// Kernel's <c>kernel.audit_entries</c> / <c>kernel.audit_chain_seals</c> (via <see cref="IKernelAuditChainInspectionService"/>)
/// and every self-registered <see cref="IGxPProductAuditVerifier"/> (<c>allocate</c>, <c>assure</c>, <c>atlas</c>,
/// <c>beacon</c>, <c>blueprint</c>, <c>core</c>, <c>folio</c>, <c>lens</c>, <c>vigil</c>) in deterministic ordinal
/// schema order with zero cross-schema SQL joins.
/// </summary>
internal sealed class PlatformDurableAuditVerifier(
    IEnumerable<IGxPProductAuditVerifier> schemaVerifiers,
    IGxPClock clock,
    IKernelAuditChainInspectionService? kernelAuditInspector = null) : IGxPDurableAuditVerifier
{
    private readonly IGxPProductAuditVerifier[] _schemaVerifiers = (schemaVerifiers ?? throw new ArgumentNullException(nameof(schemaVerifiers)))
        .OrderBy(static v => v.SchemaName, StringComparer.Ordinal)
        .ToArray();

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
                FailureReason: "TenantId must be non-empty.",
                SchemaResults: []);
        }

        // 1. Verify Kernel durable audit chain + seals (kernel schema only).
        long kernelChecked = 0;
        long latestSeal = 0;
        bool kernelSealSignatureVerified = false;
        var rootLeaves = new List<string>();
        var schemaResults = new List<GxPSchemaAuditVerificationResult>(_schemaVerifiers.Length);

        if (_kernelAuditInspector is not null)
        {
            var kernelTenant = new TenantId(tenantId.Value);
            KernelAuditChainInspectionResult kernelResult = await _kernelAuditInspector
                .InspectAsync(kernelTenant, cancellationToken)
                .ConfigureAwait(false);

            kernelChecked = kernelResult.EntriesChecked;
            latestSeal = kernelResult.LatestSealSequence;
            kernelSealSignatureVerified = kernelResult.SealSignatureVerified && kernelResult.LatestVerifiedSealSequence > 0;
            rootLeaves.AddRange(kernelResult.OrderedEntryHashes);

            if (!kernelResult.IsIntact)
            {
                string kernelRoot = Rfc6962MerkleTree.ComputeRoot(rootLeaves);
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
                    AssureEntriesVerified: 0,
                    SchemaResults: schemaResults);
            }
        }

        // 2. Verify every registered Core + product schema independently in deterministic ordinal order.
        long productChecked = 0;
        GxPSchemaAuditVerificationResult? firstTampered = null;

        foreach (IGxPProductAuditVerifier verifier in _schemaVerifiers)
        {
            GxPSchemaAuditVerificationResult schemaResult = await verifier
                .VerifySchemaAsync(tenantId, entityName, cancellationToken)
                .ConfigureAwait(false);

            if (schemaResult.Verified
                && _kernelAuditInspector is not null
                && string.IsNullOrWhiteSpace(entityName))
            {
                SchemaSealInspectionResult sealCheck = await _kernelAuditInspector
                    .InspectSchemaSealsAsync(
                        new TenantId(tenantId.Value),
                        schemaResult.SchemaName,
                        schemaResult.VerifiedCount,
                        schemaResult.SchemaMerkleRootSha256,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (!sealCheck.IsIntact)
                {
                    string sealReason = string.Equals(schemaResult.SchemaName, "allocate", StringComparison.OrdinalIgnoreCase)
                        ? "Blinded allocate audit checkpoint seal verification failed."
                        : sealCheck.Problem ?? $"Audit checkpoint seal verification failed for schema '{schemaResult.SchemaName}'.";

                    schemaResult = schemaResult with
                    {
                        Verified = false,
                        Status = GxPAuditVerificationStatus.Tampered,
                        FailureReason = sealReason,
                    };
                }
            }

            schemaResults.Add(schemaResult);
            productChecked += schemaResult.VerifiedCount;

            if (schemaResult.VerifiedCount > 0)
            {
                rootLeaves.Add($"{schemaResult.SchemaName}:{schemaResult.SchemaMerkleRootSha256}");
            }

            if (firstTampered is null
                && (!schemaResult.Verified
                    || string.Equals(schemaResult.Status, GxPAuditVerificationStatus.Tampered, StringComparison.Ordinal)))
            {
                firstTampered = schemaResult;
            }
        }

        long totalVerified = kernelChecked + productChecked;
        long assureChecked = ResolveLegacyAssureEntriesVerified(schemaResults);
        string merkleRoot = Rfc6962MerkleTree.ComputeRoot(rootLeaves);

        if (firstTampered is not null)
        {
            string reason = firstTampered.FailureReason
                ?? $"Audit chain verification failed in schema '{firstTampered.SchemaName}'.";
            return new GxPDurableAuditVerificationResult(
                Verified: false,
                Status: GxPAuditVerificationStatus.Tampered,
                Message: $"Audit chain tamper detected in schema '{firstTampered.SchemaName}': {reason}",
                VerifiedCount: totalVerified,
                LatestSealSequence: latestSeal,
                MerkleRootSha256: merkleRoot,
                VerifiedAtUtc: verifiedAt,
                BrokenAtSequence: totalVerified + 1,
                FailureReason: reason,
                KernelEntriesVerified: kernelChecked,
                AssureEntriesVerified: assureChecked,
                SchemaResults: schemaResults);
        }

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
                AssureEntriesVerified: 0,
                SchemaResults: schemaResults);
        }

        string sealNote;
        if (kernelSealSignatureVerified)
        {
            sealNote = $"anchored to verified Kernel Seal #{latestSeal}";
        }
        else if (latestSeal > 0)
        {
            sealNote = $"anchored to Kernel Seal #{latestSeal}";
        }
        else
        {
            sealNote = "with intact sequential PostgreSQL chaining";
        }

        return new GxPDurableAuditVerificationResult(
            Verified: true,
            Status: GxPAuditVerificationStatus.Verified,
            Message: $"Chain Intact — {totalVerified} PostgreSQL entries verified across {schemaResults.Count} schemas {sealNote}.",
            VerifiedCount: totalVerified,
            LatestSealSequence: latestSeal,
            MerkleRootSha256: merkleRoot,
            VerifiedAtUtc: verifiedAt,
            KernelEntriesVerified: kernelChecked,
            AssureEntriesVerified: assureChecked,
            SchemaResults: schemaResults);
    }

    private static long ResolveLegacyAssureEntriesVerified(IReadOnlyList<GxPSchemaAuditVerificationResult> schemaResults) =>
        schemaResults
            .FirstOrDefault(static r => string.Equals(r.SchemaName, "assure", StringComparison.Ordinal))
            ?.VerifiedCount ?? 0;
}
