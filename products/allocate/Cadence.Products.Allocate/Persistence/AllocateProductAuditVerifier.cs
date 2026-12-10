using System;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Products.Allocate.Persistence;

/// <summary>
/// Blinding-safe <see cref="IGxPProductAuditVerifier"/> for schema <c>allocate</c> (<c>PLAT-UNIQUE-002</c>).
/// Executes strictly inside <see cref="AllocateDbContext"/>'s blinding scope (<c>cadence_allocate_role</c> +
/// <c>cadence.blinding_scope = 'allocate'</c>) and returns strictly redacted aggregate metadata without leaking
/// payload contents, entity keys, treatment arms, or participant identifiers.
/// </summary>
public sealed class AllocateProductAuditVerifier(IServiceScopeFactory scopeFactory) : IGxPProductAuditVerifier
{
    internal const string RedactedTamperReason =
        "Audit chain integrity verification failed in schema 'allocate' (details redacted for blinding isolation).";

    private readonly IServiceScopeFactory _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));

    /// <inheritdoc />
    public string SchemaName => AllocateDbContext.AllocateSchemaName;

    /// <inheritdoc />
    public async Task<GxPSchemaAuditVerificationResult> VerifySchemaAsync(
        ClinicalTenantId tenantId,
        string? entityName = null,
        CancellationToken cancellationToken = default)
    {
        await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
        AllocateDbContext? db = scope.ServiceProvider.GetService<AllocateDbContext>();
        if (db is null)
        {
            return new GxPSchemaAuditVerificationResult(
                SchemaName,
                Verified: false,
                Status: GxPAuditVerificationStatus.Tampered,
                VerifiedCount: 0,
                SchemaMerkleRootSha256: Rfc6962MerkleTree.EmptyRootHash,
                FailureReason: RedactedTamperReason);
        }

        GxPAuditChainVerificationOutcome outcome = db.Database.IsNpgsql()
            ? await db.Database.CreateExecutionStrategy().ExecuteAsync(
                async ct =>
                {
                    await using IDbContextTransaction transaction = await db.Database
                        .BeginTransactionAsync(ct)
                        .ConfigureAwait(false);
                    string setting = AllocateBlindingIsolationSql.BlindingScopeSetting;
                    string value = AllocateBlindingIsolationSql.BlindingScopeValue;
                    await db.Database
                        .ExecuteSqlAsync($"SELECT pg_catalog.set_config({setting}, {value}, true)", ct)
                        .ConfigureAwait(false);
                    GxPAuditChainVerificationOutcome result = await GxPAuditChainVerifier
                        .VerifyDbContextChainAsync(db, tenantId, entityName, ct)
                        .ConfigureAwait(false);
                    // Read-only verification transaction; disposing releases the transaction-local blinding scope.
                    return result;
                },
                cancellationToken).ConfigureAwait(false)
            : await GxPAuditChainVerifier
                .VerifyDbContextChainAsync(db, tenantId, entityName, cancellationToken)
                .ConfigureAwait(false);

        string schemaRoot = Rfc6962MerkleTree.ComputeRoot(outcome.OrderedBlockHashes);

        if (outcome.IsEmpty)
        {
            return new GxPSchemaAuditVerificationResult(
                SchemaName,
                Verified: true,
                Status: GxPAuditVerificationStatus.UninitializedEmpty,
                VerifiedCount: 0,
                SchemaMerkleRootSha256: schemaRoot);
        }

        if (!outcome.Result.IsValid)
        {
            return new GxPSchemaAuditVerificationResult(
                SchemaName,
                Verified: false,
                Status: GxPAuditVerificationStatus.Tampered,
                VerifiedCount: outcome.Result.VerifiedCount,
                SchemaMerkleRootSha256: schemaRoot,
                FailureReason: RedactedTamperReason);
        }

        return new GxPSchemaAuditVerificationResult(
            SchemaName,
            Verified: true,
            Status: GxPAuditVerificationStatus.Verified,
            VerifiedCount: outcome.Result.VerifiedCount,
            SchemaMerkleRootSha256: schemaRoot);
    }
}
