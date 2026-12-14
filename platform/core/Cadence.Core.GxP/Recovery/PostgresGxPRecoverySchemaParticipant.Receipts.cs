using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain.Audit;
using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Persistence;
using Cadence.Kernel;
using Cadence.Kernel.Recovery;

using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Core.GxP.Recovery;

public sealed partial class PostgresGxPRecoverySchemaParticipant<TContext>
{
    /// <inheritdoc />
    public async Task<IReadOnlyList<ProductWriteReceiptReconciliationEntry>> ReconcileWriteReceiptsAsync(
        RecoveryCallerContext caller,
        TenantId tenantId,
        IReadOnlyList<ProductWriteReceipt> expectedReceipts,
        IReadOnlyList<VerifiedSchemaAuditReference> verifiedAuditReferences,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(expectedReceipts);
        ArgumentNullException.ThrowIfNull(verifiedAuditReferences);
        cancellationToken.ThrowIfCancellationRequested();

        var schemaReceipts = expectedReceipts
            .Where(r => r.TenantId == tenantId && string.Equals(r.SchemaName, SchemaName, StringComparison.Ordinal))
            .ToList();
        if (schemaReceipts.Count == 0)
        {
            return [];
        }

        if (RequiresBlindingAuthority && !caller.CanAccessBlindedScope)
        {
            return
            [
                new ProductWriteReceiptReconciliationEntry(
                    tenantId, SchemaName, "[REDACTED]", "[REDACTED]", 0, false, RedactedBlindingAuthorityRequired),
            ];
        }

        HashSet<(string EntityName, string EntityId, long VersionIndex, string Action, string BlockHash)> verifiedLookup;
        if (RequiresBlindingAuthority)
        {
            // ReconcileSchemaAsync intentionally omits blinded audit references so cross-schema consumers never see
            // allocate entity identifiers; correlate directly against allocate.audit_log_entries in a single-schema query.
            verifiedLookup = await ReadVerifiedBlindedAuditLookupAsync(tenantId, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            verifiedLookup = verifiedAuditReferences
                .Where(a => string.Equals(a.SchemaName, SchemaName, StringComparison.Ordinal))
                .Select(static a => (a.EntityName, a.EntityId, a.VersionIndex, a.Action, a.BlockHash))
                .ToHashSet();
        }

        var outcomes = new List<ProductWriteReceiptReconciliationEntry>(schemaReceipts.Count);
        foreach (var receipt in schemaReceipts)
        {
            bool matched = verifiedLookup.Contains((receipt.EntityName, receipt.EntityId, receipt.VersionIndex, receipt.Action, receipt.BlockHash));
            string entityName = RequiresBlindingAuthority ? "[REDACTED]" : receipt.EntityName;
            string entityId = RequiresBlindingAuthority ? "[REDACTED]" : receipt.EntityId;
            string? discrepancy = null;
            if (!matched)
            {
                discrepancy = RequiresBlindingAuthority
                    ? RedactedBlindingFailure
                    : $"Acknowledged write receipt for '{receipt.SchemaName}.{receipt.EntityName}:{receipt.EntityId}@v{receipt.VersionIndex}' has no matching verified audit transition.";
            }

            outcomes.Add(new ProductWriteReceiptReconciliationEntry(
                tenantId, SchemaName, entityName, entityId, receipt.VersionIndex, matched, discrepancy));
        }

        return outcomes;
    }

    private async Task<HashSet<(string EntityName, string EntityId, long VersionIndex, string Action, string BlockHash)>>
        ReadVerifiedBlindedAuditLookupAsync(TenantId tenantId, CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
        TContext? db = scope.ServiceProvider.GetService<TContext>();
        if (db is null)
        {
            return [];
        }

        List<AuditLogEntry>? rows = await ReadFromDbContextAsync(db, tenantId, cancellationToken).ConfigureAwait(false);
        if (rows is null || rows.Count == 0)
        {
            return [];
        }

        GxPAuditChainVerificationOutcome outcome = GxPAuditChainVerifier.VerifyRows(rows);
        if (!outcome.Result.IsValid)
        {
            return [];
        }

        return rows
            .Select(static r => (r.EntityName, r.EntityId, r.VersionIndex, r.Action, r.BlockHash))
            .ToHashSet();
    }
}
