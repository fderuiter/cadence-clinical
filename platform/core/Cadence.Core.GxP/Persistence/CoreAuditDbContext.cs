using System;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Core.GxP.Persistence;

/// <summary>
/// Core-owned <see cref="GxPModuleDbContext"/> holding the platform-level <c>core.audit_log_entries</c>
/// Merkle audit chain with forced PostgreSQL tenant RLS and fork-prevention uniqueness.
/// </summary>
/// <param name="options">EF Core database context options.</param>
public sealed class CoreAuditDbContext(DbContextOptions<CoreAuditDbContext> options)
    : GxPModuleDbContext(options, CoreSchemaName)
{
    /// <summary>Dedicated PostgreSQL schema owning Core platform audit entries.</summary>
    public const string CoreSchemaName = CoreSignatureTokenDbContext.CoreSchemaName;

    /// <summary>Dedicated migrations history table in schema <c>core</c> so Core audit migrations never collide with signature token migrations.</summary>
    public const string MigrationsHistoryTableName = "__EFMigrationsHistory_CoreAudit";
}
