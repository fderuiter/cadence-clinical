using System;
using System.Collections.Generic;

using Cadence.Core.Domain;
using Cadence.Core.Domain.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Database.Temporal;
using Cadence.Database.Tenancy;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Cadence.Core.GxP.Persistence;

/// <summary>
/// Base EF Core <see cref="DbContext"/> for GxP product modules enforcing schema isolation, required <c>tenant_id</c>,
/// Merkle-chained <see cref="AuditLogEntry"/> mapping, optimistic concurrency on mutable auditable entities, and
/// <see cref="DeleteBehavior.Restrict"/> on audited/immutable relationships.
/// </summary>
/// <param name="options">EF Core DbContext options.</param>
/// <param name="schema">Dedicated PostgreSQL schema name for the owning product module.</param>
public abstract class GxPModuleDbContext(DbContextOptions options, string schema) : DbContext(options)
{
    /// <summary>
    /// Entity-type annotation that a product module <see cref="DbContext"/> can set to <see langword="true"/>
    /// once it adds a schema migration for <see cref="AggregateRootBase.ModifiedAt"/> and
    /// <see cref="AggregateRootBase.ModifiedBy"/>.
    /// </summary>
    public const string MapModificationAttributionAnnotation = "Cadence:MapModificationAttribution";

    private static readonly ClinicalTenantIdConverter TenantIdConverter = new();

    /// <summary>Dedicated PostgreSQL schema name for this module context.</summary>
    public string SchemaName { get; } = string.IsNullOrWhiteSpace(schema)
        ? throw new ArgumentException("Schema name must be non-empty.", nameof(schema))
        : schema.Trim();

    /// <summary>Immutable 21 CFR Part 11 audit trail entries for this module schema.</summary>
    public DbSet<AuditLogEntry> AuditLogEntries => Set<AuditLogEntry>();

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        base.OnModelCreating(modelBuilder);

        modelBuilder.HasDefaultSchema(SchemaName);

        modelBuilder.Entity<AuditLogEntry>(entity =>
        {
            entity.ToTable("audit_log_entries");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.EntityName).IsRequired();
            entity.Property(e => e.EntityId).IsRequired();
            entity.Property(e => e.Action).IsRequired();
            entity.Property(e => e.UserId).IsRequired();
            entity.Property(e => e.ReasonForChange).IsRequired();
            entity.Property(e => e.PredecessorHash).IsRequired();
            entity.Property(e => e.BlockHash).IsRequired();
            entity.Property<ClinicalTenantId>(StandaloneTenantModelExtensions.TenantPropertyName)
                .HasConversion(TenantIdConverter)
                .HasColumnName(StandaloneTenantModelExtensions.TenantColumnName)
                .HasColumnType("uuid")
                .IsRequired();
            entity.HasIndex(StandaloneTenantModelExtensions.TenantPropertyName);
            entity.HasIndex(
                    StandaloneTenantModelExtensions.TenantPropertyName,
                    nameof(AuditLogEntry.EntityName),
                    nameof(AuditLogEntry.PredecessorHash))
                .IsUnique()
                .HasDatabaseName("UX_audit_log_entries_tenant_entity_predecessor");
        });

        ConfigureGxPModelConventions(modelBuilder);
    }

    /// <summary>
    /// Applies GxP tenant column, optimistic concurrency, and <see cref="DeleteBehavior.Restrict"/> conventions across
    /// all mapped entities. Subclasses overriding <see cref="OnModelCreating"/> should invoke <c>base.OnModelCreating(modelBuilder)</c>
    /// after configuring their entities, or call this method at the end of <see cref="OnModelCreating"/>.
    /// </summary>
    /// <param name="modelBuilder">EF Core model builder.</param>
    protected static void ConfigureGxPModelConventions(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        foreach (IMutableEntityType entityType in modelBuilder.Model.GetEntityTypes())
        {
            if (entityType.IsOwned()
                || entityType.BaseType is not null
                || entityType.HasSharedClrType
                || entityType.FindPrimaryKey() is null
                || entityType.GetViewName() is not null
                || entityType.ClrType == typeof(Dictionary<string, object>))
            {
                continue;
            }

            string? tableName = entityType.GetTableName();
            if (tableName is not null && StandaloneTenantModelExtensions.NonTenantTableNames.Contains(tableName))
            {
                continue;
            }

            ConfigureTenantColumn(modelBuilder, entityType);

            bool immutable = StandaloneTenantModelExtensions.IsImmutableStandaloneHistoryEntity(entityType);
            bool auditable = typeof(IGxPAuditable).IsAssignableFrom(entityType.ClrType);

            if (!immutable && auditable)
            {
                IMutableProperty? versionProp = entityType.FindProperty(nameof(IGxPAuditable.VersionIndex));
                if (versionProp is not null)
                {
                    versionProp.IsConcurrencyToken = true;
                }
            }

            if (typeof(AggregateRootBase).IsAssignableFrom(entityType.ClrType)
                && entityType.FindAnnotation(MapModificationAttributionAnnotation)?.Value is not true)
            {
                var entityBuilder = modelBuilder.Entity(entityType.ClrType);
                if (entityType.FindProperty(nameof(AggregateRootBase.ModifiedAt))?.PropertyInfo?.DeclaringType == typeof(AggregateRootBase))
                {
                    entityBuilder.Ignore(nameof(AggregateRootBase.ModifiedAt));
                }

                if (entityType.FindProperty(nameof(AggregateRootBase.ModifiedBy))?.PropertyInfo?.DeclaringType == typeof(AggregateRootBase))
                {
                    entityBuilder.Ignore(nameof(AggregateRootBase.ModifiedBy));
                }
            }

            if (immutable || auditable)
            {
                foreach (IMutableForeignKey foreignKey in entityType.GetForeignKeys())
                {
                    foreignKey.DeleteBehavior = DeleteBehavior.Restrict;
                }
            }
        }
    }

    private static void ConfigureTenantColumn(ModelBuilder modelBuilder, IMutableEntityType entityType)
    {
        IMutableProperty? existingProp = entityType.FindProperty(StandaloneTenantModelExtensions.TenantPropertyName);
        Type? clrType = existingProp?.ClrType
            ?? entityType.ClrType.GetProperty(StandaloneTenantModelExtensions.TenantPropertyName)?.PropertyType;

        var entityBuilder = modelBuilder.Entity(entityType.ClrType);
        if (clrType == typeof(ClinicalTenantId))
        {
            entityBuilder.Property<ClinicalTenantId>(StandaloneTenantModelExtensions.TenantPropertyName)
                .HasColumnName(StandaloneTenantModelExtensions.TenantColumnName)
                .HasColumnType("uuid")
                .HasConversion(TenantIdConverter)
                .IsRequired();
        }
        else if (clrType == typeof(Guid) || clrType is null)
        {
            entityBuilder.Property<Guid>(StandaloneTenantModelExtensions.TenantPropertyName)
                .HasColumnName(StandaloneTenantModelExtensions.TenantColumnName)
                .HasColumnType("uuid")
                .IsRequired();
        }
        else
        {
            entityBuilder.Property(StandaloneTenantModelExtensions.TenantPropertyName)
                .HasColumnName(StandaloneTenantModelExtensions.TenantColumnName)
                .IsRequired();
        }
    }
}

/// <summary>
/// PostgreSQL Row-Level Security SQL helpers for GxP module migrations, delegating to the canonical tenant isolation
/// DDL so migrations match architecture compliance checks character-for-character.
/// </summary>
public static class GxPTenantRlsSql
{
    /// <summary>Returns the canonical PostgreSQL DDL enabling and forcing tenant RLS on <paramref name="schema"/>.<paramref name="table"/>.</summary>
    /// <param name="schema">PostgreSQL schema name.</param>
    /// <param name="table">Table name containing <c>tenant_id</c>.</param>
    public static string EnableForTenantColumn(string schema, string table) =>
        StandaloneTenantIsolationSql.EnableForTenantColumn(schema, table);

    /// <summary>Returns the canonical PostgreSQL DDL disabling tenant RLS on <paramref name="schema"/>.<paramref name="table"/>.</summary>
    /// <param name="schema">PostgreSQL schema name.</param>
    /// <param name="table">Table name containing <c>tenant_id</c>.</param>
    public static string DisableForTenantColumn(string schema, string table) =>
        StandaloneTenantIsolationSql.DisableForTenantColumn(schema, table);

    /// <summary>Installs canonical bitemporal GiST exclusion (<c>23P01</c>) and <c>KT001</c> append-only guards on <paramref name="schema"/>.<paramref name="table"/>.</summary>
    public static void EnableBitemporalGuards(
        this MigrationBuilder migrationBuilder,
        string schema,
        string table,
        params string[] entityKeyColumns) =>
        migrationBuilder.EnableStandaloneBitemporalGuards(schema, table, entityKeyColumns);

    /// <summary>Removes bitemporal exclusion and append-only guards from <paramref name="schema"/>.<paramref name="table"/>.</summary>
    public static void DisableBitemporalGuards(
        this MigrationBuilder migrationBuilder,
        string schema,
        string table) =>
        migrationBuilder.DisableStandaloneBitemporalGuards(schema, table);
}
