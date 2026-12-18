using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

using Cadence.Core.Domain.Audit;
using Cadence.Database.Tenancy;
using Cadence.Kernel;
using Cadence.Kernel.Recovery;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Cadence.Database.Audit;

/// <summary>
/// Tracks newly generated <see cref="AuditLogEntry"/> receipt projections per <see cref="DbContext"/> between
/// <see cref="GxPAuditInterceptor.SavingChangesAsync"/> and atomic enlistment inside
/// <see cref="GxPProductWriteTransaction.PersistAuditedChangesAsync{TResult}"/> (<c>CORE-NFR-704</c>).
/// Covers both interceptor-generated audit entries and direct <see cref="AuditLogEntry"/> appends
/// (e.g., <c>PostgresGxPMerkleAuditService&lt;TContext&gt;.AppendAsync</c>).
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

    public static void RecordDirectAuditEntries(
        DbContext context,
        Guid fallbackTenantId,
        IReadOnlyList<AuditLogEntry>? exclude = null)
    {
        HashSet<AuditLogEntry>? excludedSet = exclude is { Count: > 0 }
            ? new HashSet<AuditLogEntry>(exclude, ReferenceEqualityComparer.Instance)
            : null;

        string? schemaName = null;
        List<ProductWriteReceipt>? list = null;

        foreach (EntityEntry<AuditLogEntry> tracked in context.ChangeTracker.Entries<AuditLogEntry>())
        {
            if (tracked.State != EntityState.Added)
            {
                continue;
            }

            AuditLogEntry entry = tracked.Entity;
            if (excludedSet is not null && excludedSet.Contains(entry))
            {
                continue;
            }

            Guid entryTenantId = ResolveEntryTenantId(tracked, fallbackTenantId);
            if (entryTenantId == Guid.Empty)
            {
                continue;
            }

            schemaName ??= ResolveSchemaName(context);
            list ??= Pending.GetOrCreateValue(context);
            list.Add(new ProductWriteReceipt(
                new TenantId(entryTenantId),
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

    private static Guid ResolveEntryTenantId(EntityEntry<AuditLogEntry> tracked, Guid fallbackTenantId)
    {
        if (tracked.Metadata.FindProperty(StandaloneTenantModelExtensions.TenantPropertyName) is not null)
        {
            PropertyEntry prop = tracked.Property(StandaloneTenantModelExtensions.TenantPropertyName);
            object? value = prop.CurrentValue;
            if (value is Guid g && g != Guid.Empty)
            {
                return g;
            }

            if (value is TenantId t && !t.IsEmpty)
            {
                return t.Value;
            }

            if (value is string s && Guid.TryParse(s, out Guid parsed) && parsed != Guid.Empty)
            {
                return parsed;
            }

            if (value is not null
                && prop.Metadata.GetTypeMapping().Converter is { ProviderClrType: var providerType } converter
                && providerType == typeof(Guid)
                && converter.ConvertToProvider(value) is Guid converted
                && converted != Guid.Empty)
            {
                return converted;
            }
        }

        return fallbackTenantId;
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
