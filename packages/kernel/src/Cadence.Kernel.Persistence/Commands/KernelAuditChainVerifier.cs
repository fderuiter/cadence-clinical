using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Evidence;
using Cadence.Kernel.Persistence.Audit;
using Cadence.Kernel.Persistence.Tenancy;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;

namespace Cadence.Kernel.Persistence.Commands;

/// <summary>Result of verifying one tenant's audit chain.</summary>
/// <param name="IsIntact">True when every check passed.</param>
/// <param name="EntriesChecked">Links verified before the first problem (all of them when intact).</param>
/// <param name="LastHash">Hash of the last verified link (<see cref="KernelAuditHash.Genesis"/> for an empty chain).</param>
/// <param name="BrokenAtSequence">Sequence of the first broken link, when not intact.</param>
/// <param name="Problem">What was wrong, when not intact.</param>
/// <param name="LastRecordedAt">Timestamp (<c>RecordedAt</c>) of the last verified audit entry, or <see langword="null"/> when empty.</param>
/// <param name="LatestVerifiedSealSequence">Highest cryptographically verified seal sequence, or 0 if none.</param>
/// <param name="LatestSealKeyId">Key identifier of the latest verified seal, or <see langword="null"/>.</param>
/// <param name="SealSignatureVerified">True when at least one seal existed and all seals passed cryptographic verification.</param>
internal sealed record AuditChainVerification(
    bool IsIntact,
    long EntriesChecked,
    string LastHash,
    long? BrokenAtSequence,
    string? Problem,
    DateTimeOffset? LastRecordedAt = null,
    long LatestVerifiedSealSequence = 0,
    string? LatestSealKeyId = null,
    bool SealSignatureVerified = false)
{
    public static AuditChainVerification Intact(
        long entries,
        string lastHash,
        DateTimeOffset? lastRecordedAt = null,
        long latestVerifiedSealSequence = 0,
        string? latestSealKeyId = null,
        bool sealSignatureVerified = false) =>
        new(true, entries, lastHash, null, null, lastRecordedAt, latestVerifiedSealSequence, latestSealKeyId, sealSignatureVerified);

    public static AuditChainVerification Broken(
        long entries,
        string lastHash,
        long sequence,
        string problem,
        DateTimeOffset? lastRecordedAt = null) =>
        new(false, entries, lastHash, sequence, problem, lastRecordedAt);
}

/// <summary>
/// Re-derives a tenant's audit chain from the stored rows (spec §5.3 tamper evidence): sequences run 1..n without
/// gaps, each link names its predecessor's hash, each hash recomputes from the stored fields, the chain head matches
/// the last link, and every seal still matches the link it sealed and passes asymmetric signature verification
/// (<c>PLAT-FEAT-703</c> Req 5). Runs as an inspector tool and as the first step of <see cref="Audit.KernelAuditChainSealer"/>.
/// </summary>
/// <remarks>
/// The head is read first and only links up to it are checked. A link and its head update commit together, so
/// commands appending while the verifier runs never make an intact chain look broken.
/// </remarks>
internal sealed class KernelAuditChainVerifier(
    KernelTenantDbContextFactory contextFactory,
    IAuditCheckpointVerifier? checkpointVerifier = null,
    IAuditCheckpointTrustStore? trustStore = null,
    IHostEnvironment? hostEnvironment = null,
    IAuditCheckpointSigner? checkpointSigner = null)
{
    private const int BatchSize = 1000;

    public async Task<AuditChainVerification> VerifyAsync(TenantId tenant, CancellationToken cancellationToken)
    {
        await using var db = contextFactory.Create(tenant);

        var head = await db.AuditChainHeads.AsNoTracking()
            .SingleOrDefaultAsync(h => h.TenantId == tenant, cancellationToken).ConfigureAwait(false);
        var headSequence = head?.LastSequence ?? 0;
        string kernelChainId = KernelAuditChainSealer.ChainIdFor(tenant);
        List<AuditChainSeal> sealRows = await db.AuditChainSeals.AsNoTracking()
            .Where(s => s.TenantId == tenant && s.ChainId == kernelChainId)
            .OrderBy(s => s.Sequence)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        long latestVerifiedSealSequence = 0;
        string? latestSealKeyId = null;
        bool allSealsVerified = sealRows.Count > 0;

        foreach (AuditChainSeal seal in sealRows)
        {
            if (VerifySealRow(seal, out bool verifiedSignature) is { } sealProblem)
            {
                return AuditChainVerification.Broken(
                    0,
                    KernelAuditHash.Genesis,
                    seal.Sequence,
                    sealProblem);
            }

            if (verifiedSignature)
            {
                latestVerifiedSealSequence = Math.Max(latestVerifiedSealSequence, seal.Sequence);
                latestSealKeyId = seal.KeyId;
            }
            else
            {
                allSealsVerified = false;
            }
        }

        Dictionary<long, string> seals = sealRows.ToDictionary(s => s.Sequence, s => s.Hash);

        long checkedCount = 0;
        var expectedPredecessor = KernelAuditHash.Genesis;
        DateTimeOffset? lastRecordedAt = null;
        while (checkedCount < headSequence)
        {
            var batch = await db.AuditEntries.AsNoTracking()
                .Where(e => e.TenantId == tenant && e.Sequence > checkedCount && e.Sequence <= headSequence)
                .OrderBy(e => e.Sequence)
                .Take(BatchSize)
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            if (batch.Count == 0)
            {
                break;
            }

            foreach (var entry in batch)
            {
                if (Check(entry, checkedCount, expectedPredecessor, seals) is { } problem)
                {
                    return AuditChainVerification.Broken(checkedCount, expectedPredecessor, checkedCount + 1, problem, lastRecordedAt);
                }

                expectedPredecessor = entry.Hash;
                lastRecordedAt = entry.RecordedAt;
                checkedCount++;
            }
        }

        if (checkedCount != headSequence)
        {
            return AuditChainVerification.Broken(
                checkedCount, expectedPredecessor, checkedCount + 1, $"Sequence {checkedCount + 1} is missing.", lastRecordedAt);
        }

        if (!string.Equals(head?.LastHash ?? KernelAuditHash.Genesis, expectedPredecessor, StringComparison.Ordinal))
        {
            return AuditChainVerification.Broken(
                checkedCount, expectedPredecessor, headSequence, "The chain head does not match the last link.", lastRecordedAt);
        }

        var lostSeal = seals.Keys.Where(s => s > headSequence).Order().FirstOrDefault();
        if (lostSeal != 0)
        {
            return AuditChainVerification.Broken(
                checkedCount, expectedPredecessor, lostSeal, $"The chain ends at {headSequence} but was sealed at {lostSeal}.", lastRecordedAt);
        }

        return AuditChainVerification.Intact(
            checkedCount,
            expectedPredecessor,
            lastRecordedAt,
            latestVerifiedSealSequence,
            latestSealKeyId,
            allSealsVerified);
    }

    /// <summary>
    /// Verifies all persisted seals in <c>kernel.audit_chain_seals</c> for a non-kernel schema
    /// (<c>{schemaName}.audit.{tenantId:D}</c>) against the schema's verified entry count and terminal Merkle root.
    /// </summary>
    public async Task<SchemaSealInspectionResult> VerifySchemaSealsAsync(
        TenantId tenant,
        string schemaName,
        long entryCount,
        string finalDigest,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(schemaName);
        string chainId = KernelAuditChainSealer.SchemaChainIdFor(schemaName, tenant);

        await using var db = contextFactory.Create(tenant);
        List<AuditChainSeal> sealRows = await db.AuditChainSeals.AsNoTracking()
            .Where(s => s.TenantId == tenant && s.ChainId == chainId)
            .OrderBy(s => s.Sequence)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        if (sealRows.Count == 0)
        {
            return new SchemaSealInspectionResult(schemaName, IsIntact: true, LatestSealSequence: 0, SealSignatureVerified: false);
        }

        long latestSealSequence = 0;
        long latestVerifiedSequence = 0;
        string? latestKeyId = null;
        bool allVerified = true;

        foreach (AuditChainSeal seal in sealRows)
        {
            if (VerifySealRow(seal, out bool verifiedSignature) is { } sealProblem)
            {
                return new SchemaSealInspectionResult(
                    schemaName,
                    IsIntact: false,
                    LatestSealSequence: seal.Sequence,
                    SealSignatureVerified: false,
                    LatestSealKeyId: seal.KeyId,
                    Problem: sealProblem);
            }

            if (seal.Sequence > entryCount)
            {
                return new SchemaSealInspectionResult(
                    schemaName,
                    IsIntact: false,
                    LatestSealSequence: seal.Sequence,
                    SealSignatureVerified: false,
                    LatestSealKeyId: seal.KeyId,
                    Problem: $"Schema '{schemaName}' audit chain ends at {entryCount} entries but was sealed at {seal.Sequence}.");
            }

            if (seal.Sequence == entryCount
                && !string.Equals(seal.Hash, finalDigest, StringComparison.Ordinal))
            {
                return new SchemaSealInspectionResult(
                    schemaName,
                    IsIntact: false,
                    LatestSealSequence: seal.Sequence,
                    SealSignatureVerified: false,
                    LatestSealKeyId: seal.KeyId,
                    Problem: $"Schema '{schemaName}' audit chain digest at count {entryCount} no longer matches the sealed digest.");
            }

            latestSealSequence = Math.Max(latestSealSequence, seal.Sequence);
            if (verifiedSignature)
            {
                latestVerifiedSequence = Math.Max(latestVerifiedSequence, seal.Sequence);
                latestKeyId = seal.KeyId;
            }
            else
            {
                allVerified = false;
            }
        }

        return new SchemaSealInspectionResult(
            schemaName,
            IsIntact: true,
            LatestSealSequence: latestSealSequence,
            SealSignatureVerified: allVerified && latestVerifiedSequence > 0,
            LatestSealKeyId: latestKeyId);
    }

    private string? VerifySealRow(AuditChainSeal seal, out bool signatureVerified)
    {
        signatureVerified = false;
        bool isDevelopmentOrTesting = hostEnvironment is not null
            && (hostEnvironment.IsDevelopment() || hostEnvironment.IsEnvironment("Testing"));
        bool isEphemeralDevOrTesting = isDevelopmentOrTesting
            && (checkpointSigner is null || !checkpointSigner.IsExplicitlyConfigured);

        bool requireSignatureVerification = (checkpointVerifier is not null && trustStore is not null)
            || (hostEnvironment is not null && !isDevelopmentOrTesting);

        bool hasAnySignatureField = !string.IsNullOrWhiteSpace(seal.SignatureBase64)
            || !string.IsNullOrWhiteSpace(seal.KeyId)
            || !string.IsNullOrWhiteSpace(seal.Algorithm)
            || !string.IsNullOrWhiteSpace(seal.EnvelopeVersion);

        if (!hasAnySignatureField && (!requireSignatureVerification || isEphemeralDevOrTesting))
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(seal.SignatureBase64)
            || string.IsNullOrWhiteSpace(seal.KeyId)
            || string.IsNullOrWhiteSpace(seal.Algorithm)
            || string.IsNullOrWhiteSpace(seal.EnvelopeVersion))
        {
            return $"Audit chain seal at sequence {seal.Sequence} is unsigned or missing required cryptographic metadata.";
        }

        if (checkpointVerifier is null || trustStore is null)
        {
            return requireSignatureVerification
                ? $"Audit chain seal at sequence {seal.Sequence} cannot be cryptographically verified because IAuditCheckpointVerifier or IAuditCheckpointTrustStore is not registered."
                : null;
        }

        if (!trustStore.TryGetPublicKeyPem(seal.KeyId, out string? publicKeyPem) || string.IsNullOrWhiteSpace(publicKeyPem))
        {
            if (isEphemeralDevOrTesting)
            {
                return null;
            }

            return $"Audit chain seal at sequence {seal.Sequence} references unknown key id '{seal.KeyId}'.";
        }

        var envelope = new AuditCheckpointEnvelope(
            seal.Id,
            seal.TenantId,
            seal.ChainId,
            seal.Sequence,
            seal.Hash,
            seal.CutoffAtUtc ?? seal.SealedAt,
            seal.SealedAt,
            seal.SealedBy,
            seal.KeyId,
            seal.Algorithm,
            seal.EnvelopeVersion,
            seal.SignatureBase64);

        if (!checkpointVerifier.VerifySignature(envelope, publicKeyPem, out string? failureReason))
        {
            return $"Audit chain seal at sequence {seal.Sequence} failed cryptographic signature verification: {failureReason ?? "invalid signature"}";
        }

        signatureVerified = true;
        return null;
    }

    private static string? Check(
        AuditEntryRecord entry, long checkedCount, string expectedPredecessor, Dictionary<long, string> seals)
    {
        if (entry.Sequence != checkedCount + 1)
        {
            return $"Sequence {checkedCount + 1} is missing.";
        }

        if (!string.Equals(entry.PredecessorHash, expectedPredecessor, StringComparison.Ordinal))
        {
            return "The predecessor hash does not match the previous link.";
        }

        if (!string.Equals(KernelAuditHash.Compute(entry), entry.Hash, StringComparison.Ordinal))
        {
            return "The stored hash does not match the entry's contents.";
        }

        return seals.TryGetValue(entry.Sequence, out var sealedHash) && !string.Equals(sealedHash, entry.Hash, StringComparison.Ordinal)
            ? "The link no longer matches the hash it was sealed with."
            : null;
    }
}
