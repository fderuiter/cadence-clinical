using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

using Cadence.Core.Domain.Audit;
using Cadence.Kernel;
using Cadence.Kernel.Recovery;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Database.Audit;

/// <summary>
/// Tracks newly generated <see cref="AuditLogEntry"/> receipt projections per <see cref="DbContext"/> between
/// <see cref="GxPAuditInterceptor.SavingChangesAsync"/> and atomic enlistment inside
/// <see cref="GxPProductWriteTransaction.PersistAuditedChangesAsync{TResult}"/> (<c>CORE-NFR-704</c>).
/// </summary>
internal static class PendingProductWriteReceipts
{
    private static readonly ConditionalWeakTable<DbContext, List<ProductWriteReceipt>> Pending = new();

    public static void Record(DbContext context, Guid tenantId, IReadOnlyList<AuditLogEntry> addedEntries)
    {
        if (tenantId == Guid.Empty || addedEntries.Count == 0)
        {
            return;
        }

        string schemaName = ResolveSchemaName(context);
        List<ProductWriteReceipt> list = Pending.GetOrCreateValue(context);
        var typedTenant = new TenantId(tenantId);
        foreach (AuditLogEntry entry in addedEntries)
        {
            list.Add(new ProductWriteReceipt(
                typedTenant,
                schemaName,
                entry.EntityName,
                entry.EntityId,
                entry.VersionIndex,
                entry.Action,
                entry.BlockHash));
        }
    }

    public static IReadOnlyList<ProductWriteReceipt> Drain(DbContext context)
    {
        if (!Pending.TryGetValue(context, out List<ProductWriteReceipt>? list) || list.Count == 0)
        {
            return [];
        }

        Pending.Remove(context);
        return list;
    }

    public static void Clear(DbContext? context)
    {
        if (context is not null)
        {
            Pending.Remove(context);
        }
    }

    private static string ResolveSchemaName(DbContext context)
    {
        string? auditSchema = context.Model.FindEntityType(typeof(AuditLogEntry))?.GetSchema();
        if (!string.IsNullOrWhiteSpace(auditSchema))
        {
            return auditSchema;
        }

        return context.Model.GetDefaultSchema() ?? "public";
    }
}
