using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Time;

namespace Cadence.Core.GxP.Audit;

/// <summary>Canonical verification status values for durable GxP audit chain verification.</summary>
public static class GxPAuditVerificationStatus
{
    /// <summary>One or more durable audit entries exist and every chain link and seal is intact.</summary>
    public const string Verified = "verified";

    /// <summary>No audit entries have been persisted yet for the tenant; never reported as verified.</summary>
    public const string UninitializedEmpty = "uninitialized_empty";

    /// <summary>A hash mismatch, missing sequence, fork, cycle, orphan row, or seal discrepancy was detected.</summary>
    public const string Tampered = "tampered";
}

/// <summary>Per-schema durable audit verification summary returned by <see cref="IGxPProductAuditVerifier"/>.</summary>
/// <param name="SchemaName">PostgreSQL schema owning the verified audit ledger (e.g. <c>assure</c>, <c>allocate</c>, <c>core</c>).</param>
/// <param name="Verified">True when the schema chain is intact (or empty when no rows exist in this schema).</param>
/// <param name="Status">Structured state (<c>verified</c>, <c>uninitialized_empty</c>, or <c>tampered</c>).</param>
/// <param name="VerifiedCount">Number of verified audit entries in this schema.</param>
/// <param name="SchemaMerkleRootSha256">RFC 6962 SHA-256 Merkle root over verified entries in this schema.</param>
/// <param name="FailureReason">Diagnostic reason when tampered (strictly redacted for <c>allocate</c>); otherwise null.</param>
public sealed record GxPSchemaAuditVerificationResult(
    string SchemaName,
    bool Verified,
    string Status,
    long VerifiedCount,
    string SchemaMerkleRootSha256,
    string? FailureReason = null);

/// <summary>
/// Structured result of durable PostgreSQL audit chain verification across Kernel seals, Core, and all product audit ledgers.
/// </summary>
/// <param name="Verified">True only when status is <see cref="GxPAuditVerificationStatus.Verified"/>.</param>
/// <param name="Status">Structured state (<c>verified</c>, <c>uninitialized_empty</c>, or <c>tampered</c>).</param>
/// <param name="Message">Human-readable verification summary or tamper diagnostic.</param>
/// <param name="VerifiedCount">Total number of verified durable audit entries.</param>
/// <param name="LatestSealSequence">Highest verified sequence anchored in <c>kernel.audit_chain_seals</c>.</param>
/// <param name="MerkleRootSha256">RFC 6962 SHA-256 Merkle root over verified audit entries.</param>
/// <param name="VerifiedAtUtc">UTC timestamp recorded from the injected clock.</param>
/// <param name="BrokenAtSequence">Optional sequence number where tampering or truncation was detected.</param>
/// <param name="FailureReason">Diagnostic reason when verification failed; otherwise null.</param>
/// <param name="KernelEntriesVerified">Number of entries verified in <c>kernel.audit_entries</c>.</param>
/// <param name="AssureEntriesVerified">Number of entries verified in <c>assure.audit_log_entries</c>.</param>
/// <param name="SchemaResults">Optional ordered per-schema verification breakdown across all registered schemas.</param>
public sealed record GxPDurableAuditVerificationResult(
    bool Verified,
    string Status,
    string Message,
    long VerifiedCount,
    long LatestSealSequence,
    string MerkleRootSha256,
    DateTimeOffset VerifiedAtUtc,
    long? BrokenAtSequence = null,
    string? FailureReason = null,
    long KernelEntriesVerified = 0,
    long AssureEntriesVerified = 0,
    IReadOnlyList<GxPSchemaAuditVerificationResult>? SchemaResults = null);

/// <summary>
/// Asynchronous durable verifier for PostgreSQL-backed GxP audit chains and Kernel seals.
/// </summary>
public interface IGxPDurableAuditVerifier
{
    /// <summary>Verifies durable audit chain integrity for <paramref name="tenantId"/>.</summary>
    /// <param name="tenantId">Tenant scope identifier.</param>
    /// <param name="entityName">Optional module entity filter.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<GxPDurableAuditVerificationResult> VerifyAsync(
        ClinicalTenantId tenantId,
        string? entityName = null,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Self-registering per-schema audit chain verifier invoked by <c>PlatformDurableAuditVerifier</c>
/// with zero cross-schema SQL joins.
/// </summary>
public interface IGxPProductAuditVerifier
{
    /// <summary>Dedicated PostgreSQL schema name verified by this implementation.</summary>
    string SchemaName { get; }

    /// <summary>Verifies the audit chain inside <see cref="SchemaName"/> for <paramref name="tenantId"/>.</summary>
    Task<GxPSchemaAuditVerificationResult> VerifySchemaAsync(
        ClinicalTenantId tenantId,
        string? entityName = null,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Default fallback verifier when Kernel PostgreSQL persistence is not registered (e.g., isolated unit tests).
/// Never reports <c>verified: true</c> on an empty chain.
/// </summary>
internal sealed class FallbackGxPDurableAuditVerifier(
    IGxPMerkleAuditService auditService,
    IGxPClock clock,
    IEnumerable<IGxPProductAuditVerifier>? schemaVerifiers = null) : IGxPDurableAuditVerifier
{
    private readonly IGxPProductAuditVerifier[] _schemaVerifiers = schemaVerifiers is null
        ? []
        : [.. schemaVerifiers.OrderBy(static v => v.SchemaName, StringComparer.Ordinal)];

    public async Task<GxPDurableAuditVerificationResult> VerifyAsync(
        ClinicalTenantId tenantId,
        string? entityName = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        DateTimeOffset verifiedAt = clock.UtcNow;

        if (_schemaVerifiers.Length > 0)
        {
            return await VerifyRegisteredSchemasAsync(tenantId, entityName, verifiedAt, cancellationToken).ConfigureAwait(false);
        }

        IReadOnlyList<GxPAuditChainEntry> entries = await auditService
            .GetChainAsync(tenantId, entityName, cancellationToken)
            .ConfigureAwait(false);
        GxPAuditVerificationResult chain = await auditService
            .VerifyChainAsync(tenantId, entityName, cancellationToken)
            .ConfigureAwait(false);
        string merkleRoot = Rfc6962MerkleTree.ComputeRoot(entries.Select(static e => e.BlockHash).ToArray());

        if (!chain.IsValid)
        {
            string status = entries.Count == 0
                ? GxPAuditVerificationStatus.UninitializedEmpty
                : GxPAuditVerificationStatus.Tampered;
            return new GxPDurableAuditVerificationResult(
                Verified: false,
                Status: status,
                Message: chain.FailureReason ?? "Audit integrity check failed.",
                VerifiedCount: chain.VerifiedCount,
                LatestSealSequence: 0,
                MerkleRootSha256: merkleRoot,
                VerifiedAtUtc: verifiedAt,
                BrokenAtSequence: status == GxPAuditVerificationStatus.Tampered ? chain.VerifiedCount + 1 : null,
                FailureReason: chain.FailureReason,
                KernelEntriesVerified: 0,
                AssureEntriesVerified: chain.VerifiedCount);
        }

        if (chain.VerifiedCount == 0)
        {
            return new GxPDurableAuditVerificationResult(
                Verified: false,
                Status: GxPAuditVerificationStatus.UninitializedEmpty,
                Message: "Audit ledger is uninitialized (0 entries). Verification requires at least one persisted audit entry.",
                VerifiedCount: 0,
                LatestSealSequence: 0,
                MerkleRootSha256: Rfc6962MerkleTree.EmptyRootHash,
                VerifiedAtUtc: verifiedAt,
                BrokenAtSequence: null,
                FailureReason: "No audit entries have been persisted for this tenant.");
        }

        return new GxPDurableAuditVerificationResult(
            Verified: true,
            Status: GxPAuditVerificationStatus.Verified,
            Message: $"Verified {chain.VerifiedCount} GxP audit entries with intact sequential chaining.",
            VerifiedCount: chain.VerifiedCount,
            LatestSealSequence: chain.VerifiedCount,
            MerkleRootSha256: merkleRoot,
            VerifiedAtUtc: verifiedAt,
            KernelEntriesVerified: 0,
            AssureEntriesVerified: chain.VerifiedCount);
    }

    private async Task<GxPDurableAuditVerificationResult> VerifyRegisteredSchemasAsync(
        ClinicalTenantId tenantId,
        string? entityName,
        DateTimeOffset verifiedAt,
        CancellationToken cancellationToken)
    {
        var schemaResults = new List<GxPSchemaAuditVerificationResult>(_schemaVerifiers.Length);
        var rootInputs = new List<string>(_schemaVerifiers.Length);
        long totalVerified = 0;
        long assureVerified = 0;

        foreach (IGxPProductAuditVerifier verifier in _schemaVerifiers)
        {
            GxPSchemaAuditVerificationResult result = await verifier
                .VerifySchemaAsync(tenantId, entityName, cancellationToken)
                .ConfigureAwait(false);
            schemaResults.Add(result);
            totalVerified += result.VerifiedCount;
            if (string.Equals(result.SchemaName, "assure", StringComparison.Ordinal))
            {
                assureVerified = result.VerifiedCount;
            }

            if (result.VerifiedCount > 0)
            {
                rootInputs.Add($"{result.SchemaName}:{result.SchemaMerkleRootSha256}");
            }

            if (!result.Verified
                || string.Equals(result.Status, GxPAuditVerificationStatus.Tampered, StringComparison.Ordinal))
            {
                return new GxPDurableAuditVerificationResult(
                    Verified: false,
                    Status: GxPAuditVerificationStatus.Tampered,
                    Message: $"Audit chain tamper detected in schema '{result.SchemaName}': {result.FailureReason}",
                    VerifiedCount: totalVerified,
                    LatestSealSequence: 0,
                    MerkleRootSha256: Rfc6962MerkleTree.ComputeRoot(rootInputs),
                    VerifiedAtUtc: verifiedAt,
                    BrokenAtSequence: totalVerified + 1,
                    FailureReason: result.FailureReason,
                    KernelEntriesVerified: 0,
                    AssureEntriesVerified: assureVerified,
                    SchemaResults: schemaResults);
            }
        }

        string aggregateRoot = Rfc6962MerkleTree.ComputeRoot(rootInputs);
        if (totalVerified == 0)
        {
            return new GxPDurableAuditVerificationResult(
                Verified: false,
                Status: GxPAuditVerificationStatus.UninitializedEmpty,
                Message: "Audit ledger is uninitialized (0 entries). Verification requires at least one persisted audit entry.",
                VerifiedCount: 0,
                LatestSealSequence: 0,
                MerkleRootSha256: aggregateRoot,
                VerifiedAtUtc: verifiedAt,
                FailureReason: "No audit entries have been persisted for this tenant.",
                KernelEntriesVerified: 0,
                AssureEntriesVerified: 0,
                SchemaResults: schemaResults);
        }

        return new GxPDurableAuditVerificationResult(
            Verified: true,
            Status: GxPAuditVerificationStatus.Verified,
            Message: $"Verified {totalVerified} GxP audit entries across {schemaResults.Count} registered schemas.",
            VerifiedCount: totalVerified,
            LatestSealSequence: totalVerified,
            MerkleRootSha256: aggregateRoot,
            VerifiedAtUtc: verifiedAt,
            KernelEntriesVerified: 0,
            AssureEntriesVerified: assureVerified,
            SchemaResults: schemaResults);
    }
}
