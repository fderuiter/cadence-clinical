using System.Reflection;

using Cadence.Core.Domain;
using Cadence.Core.Domain.Audit;
using Cadence.Database.Tenancy;
using Cadence.Kernel.Modules;
using Cadence.Security.FieldProtection;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

using Xunit;

namespace Cadence.Architecture.Tests;

public sealed class GxpComplianceTests
{
    // Only the existing apps/ contexts retain their migration-era controls. Remove each entry on relocation.
    private static readonly HashSet<string> LegacyContexts = new(StringComparer.Ordinal)
    {
        "Cadence.Apps.Ctms/CtmsDbContext",
        "Cadence.Apps.Econsent/EconsentDbContext",
        "Cadence.Apps.Eisf/EisfDbContext",
        "Cadence.Apps.Etmf/EtmfDbContext",
        "Cadence.Apps.Execution/ExecutionDbContext",
        "Cadence.Apps.Fileshare/FileshareDbContext",
        "Cadence.Apps.Imaging/ImagingDbContext",
        "Cadence.Apps.Interop/InteropDbContext",
        "Cadence.Apps.Knowledge/KnowledgeDbContext",
        "Cadence.Apps.Notifications/NotificationsDbContext",
        "Cadence.Apps.Org/OrgDbContext",
        "Cadence.Apps.Payments/PaymentsDbContext",
        "Cadence.Apps.Quality/QualityDbContext",
        "Cadence.Apps.Safety/SafetyDbContext",
        "Cadence.Apps.Tickets/TicketsDbContext",
        "Cadence.Modules.Intelligence/IntelligenceDbContext",
    };

    private static readonly string[] AuditFields =
    [
        nameof(IGxPAuditable.CreatedAt), nameof(IGxPAuditable.CreatedBy),
        nameof(IGxPAuditable.ReasonForChange), nameof(IGxPAuditable.VersionIndex),
    ];

    [Fact]
    public void LegacyExemptionsMatchExistingAppsContexts()
    {
        var contexts = GetContexts(ArchitectureInputs.LegacyAssemblies)
            .Select(type => $"{type.Assembly.GetName().Name}/{type.Name}");

        contexts.Should().BeEquivalentTo(LegacyContexts, "new DbContexts belong under platform/ or products/");
    }

    [Fact]
    public void NewPersistenceModelsEnforceGxpControls()
    {
        var violations = new List<string>();
        foreach (var type in GetContexts(ArchitectureInputs.TargetAssemblies))
        {
            using var context = CreateModelOnlyContext(type);
            InspectModel(context, violations);
        }

        violations.Should().BeEmpty();
    }

    [Fact]
    public void KernelModuleControlsBiteWhenALaterMigrationRevokesThem()
    {
        string policy = ModuleTenantIsolationSql.EnableForTenantColumn("execution", "form_queries");
        string guards = ModuleInsertOnlySql.CreateGuards("execution", "form_query_periods");

        HasModuleTenantPolicy(policy, "execution", "form_queries").Should().BeTrue();
        HasModuleTenantPolicy(policy + "\nALTER TABLE \"execution\".\"form_queries\" NO FORCE ROW LEVEL SECURITY;", "execution", "form_queries")
            .Should().BeFalse();
        HasModuleTenantPolicy(policy + "\nDROP POLICY tenant_isolation ON \"execution\".\"form_queries\";", "execution", "form_queries")
            .Should().BeFalse();
        HasModuleTenantPolicy(StandaloneTenantIsolationSql.EnableForTenantColumn("execution", "form_queries"), "execution", "form_queries")
            .Should().BeFalse();

        HasModuleInsertOnlyGuards(guards, "execution", "form_query_periods").Should().BeTrue();
        HasModuleInsertOnlyGuards(guards + ModuleInsertOnlySql.DropGuards("execution", "form_query_periods"), "execution", "form_query_periods")
            .Should().BeFalse();
        HasModuleInsertOnlyGuards(guards, "execution", "form_queries").Should().BeFalse();

        string bitemporal = ModuleBitemporalSql.CreateGuards("execution", "form_query_periods", "query_id");
        HasModuleBitemporalGuards(bitemporal, "execution", "form_query_periods").Should().BeTrue();
        HasModuleBitemporalGuards(bitemporal + ModuleBitemporalSql.DropGuards("execution", "form_query_periods"), "execution", "form_query_periods")
            .Should().BeFalse();
    }

    private static IEnumerable<Type> GetContexts(IEnumerable<Assembly> assemblies) =>
        assemblies.SelectMany(assembly => assembly.GetTypes())
            .Where(type => !type.IsAbstract && typeof(DbContext).IsAssignableFrom(type));

    private static DbContext CreateModelOnlyContext(Type type)
    {
        var optionsType = typeof(DbContextOptions<>).MakeGenericType(type);
        var builderType = typeof(DbContextOptionsBuilder<>).MakeGenericType(type);
        var builder = (DbContextOptionsBuilder)Activator.CreateInstance(builderType)!;
        builder.UseNpgsql("Host=localhost;Database=cadence_architecture_model");

        var encrypted = type.GetConstructor([optionsType, typeof(IFieldEncryptor)]);
        if (encrypted is not null)
        {
            return (DbContext)encrypted.Invoke([builder.Options, DesignTimeFieldEncryptor.Instance]);
        }

        var constructor = type.GetConstructor([optionsType])
            ?? throw new InvalidOperationException($"{type.FullName} must expose an EF options constructor for offline GxP verification.");
        return (DbContext)constructor.Invoke([builder.Options]);
    }

    private static void InspectModel(DbContext context, List<string> violations)
    {
        var model = context.Model;
        var migrations = context.GetService<IMigrationsAssembly>();
        string provider = context.Database.ProviderName!;
        string migrationSql = string.Join(Environment.NewLine, migrations.Migrations.Values
            .SelectMany(type => migrations.CreateMigration(type, provider).UpOperations.OfType<SqlOperation>())
            .Select(operation => operation.Sql));
        var chain = model.FindEntityType(typeof(AuditLogEntry));
        bool hasLocalChain = chain?.FindProperty(nameof(AuditLogEntry.PredecessorHash)) is { IsNullable: false }
            && chain.FindProperty(nameof(AuditLogEntry.BlockHash)) is { IsNullable: false };

        // Kernel command-store contexts (ADR-2600, ADR-PLATFORM-20261204-folio-ecrf-kernel-module-boundary) prove tenant
        // isolation and insert-only history with the kernel module SDK's own DDL, verified here character-for-character.
        bool kernelModule = context is ModuleDbContext;

        foreach (var entity in model.GetEntityTypes())
        {
            string? table = entity.GetTableName();
            if (table is null || entity.FindPrimaryKey() is null ||
                StandaloneTenantModelExtensions.NonTenantTableNames.Contains(table))
            {
                continue;
            }

            string subject = $"{context.GetType().Name}/{entity.Name}";
            string schema = entity.GetSchema() ?? model.GetDefaultSchema() ?? "public";
            if (kernelModule && IsStoredInOwnerRow(entity, schema, table))
            {
                // Owned values live in the owner's row, so the owner's tenant policy and audit controls cover them.
                continue;
            }

            var tenant = entity.FindProperty(StandaloneTenantModelExtensions.TenantPropertyName);
            if (tenant is not { IsNullable: false } ||
                tenant.GetColumnName() != StandaloneTenantModelExtensions.TenantColumnName ||
                !(HasTenantPolicy(migrationSql, schema, table) ||
                    (kernelModule && HasModuleTenantPolicy(migrationSql, schema, table))))
            {
                violations.Add($"{subject} must map a required tenant_id and enable forced tenant RLS in its migrations.");
            }

            bool immutable = StandaloneTenantModelExtensions.IsImmutableStandaloneHistoryEntity(entity)
                || (kernelModule && (HasModuleInsertOnlyGuards(migrationSql, schema, table)
                    || HasModuleBitemporalGuards(migrationSql, schema, table)));
            bool auditable = typeof(IGxPAuditable).IsAssignableFrom(entity.ClrType);
            if (!immutable && (!auditable || AuditFields.Any(field => entity.FindProperty(field) is null) ||
                (!hasLocalChain && context is not ModuleDbContext)))
            {
                violations.Add($"{subject} must map the GxP audit fields and use a hash chain or the kernel command store.");
            }

            if (!immutable && !entity.GetProperties().Any(property => property.IsConcurrencyToken))
            {
                violations.Add($"{subject} must map an optimistic concurrency token.");
            }

            if ((immutable || auditable) && entity.GetForeignKeys().Any(key => key.DeleteBehavior != DeleteBehavior.Restrict))
            {
                violations.Add($"{subject} must use DeleteBehavior.Restrict on audited and immutable history relationships.");
            }
        }
    }

    private static bool IsStoredInOwnerRow(IEntityType entity, string schema, string table)
    {
        var owner = entity.FindOwnership()?.PrincipalEntityType;
        return entity.IsOwned() && owner is not null
            && string.Equals(owner.GetTableName(), table, StringComparison.Ordinal)
            && string.Equals(owner.GetSchema() ?? entity.Model.GetDefaultSchema() ?? "public", schema, StringComparison.Ordinal);
    }

    private static bool HasModuleTenantPolicy(string sql, string schema, string table)
    {
        // Match the kernel module SDK's DDL and ensure no later migration disabled, unforced, or dropped it.
        int enabled = sql.LastIndexOf(ModuleTenantIsolationSql.EnableForTenantColumn(schema, table), StringComparison.Ordinal);
        if (enabled < 0)
        {
            return false;
        }

        string qualified = $"\"{schema}\".\"{table}\"";
        string[] removals =
        [
            $"ALTER TABLE {qualified} DISABLE ROW LEVEL SECURITY",
            $"ALTER TABLE {qualified} NO FORCE ROW LEVEL SECURITY",
            $"DROP POLICY {ModuleTenantIsolationSql.IsolationPolicy} ON {qualified}",
            $"DROP POLICY IF EXISTS {ModuleTenantIsolationSql.IsolationPolicy} ON {qualified}",
        ];
        return removals.All(removal => sql.LastIndexOf(removal, StringComparison.Ordinal) < enabled);
    }

    private static bool HasModuleInsertOnlyGuards(string sql, string schema, string table)
    {
        // KA001 UPDATE/DELETE/TRUNCATE triggers make the table insert-only history; a later DropGuards revokes that.
        int guarded = sql.LastIndexOf(ModuleInsertOnlySql.CreateGuards(schema, table), StringComparison.Ordinal);
        return guarded >= 0
            && sql.LastIndexOf(ModuleInsertOnlySql.DropGuards(schema, table), StringComparison.Ordinal) < guarded;
    }

    private static bool HasModuleBitemporalGuards(string sql, string schema, string table)
    {
        // K-TIME-1 append-only triggers allow only closing an open recorded period; the trigger DDL does not depend on
        // the entity key columns, so it is taken from the SDK's own output.
        string full = ModuleBitemporalSql.CreateGuards(schema, table, "entity_key");
        string triggers = full[full.IndexOf("CREATE TRIGGER", StringComparison.Ordinal)..];
        int guarded = sql.LastIndexOf(triggers, StringComparison.Ordinal);
        return guarded >= 0
            && sql.LastIndexOf(ModuleBitemporalSql.DropGuards(schema, table), StringComparison.Ordinal) < guarded;
    }

    private static bool HasTenantPolicy(string sql, string schema, string table)
    {
        // Match the shared DDL and ensure a later migration has not disabled or removed it.
        string required = StandaloneTenantIsolationSql.EnableForTenantColumn(schema, table);
        int enabled = sql.LastIndexOf(required, StringComparison.Ordinal);
        if (enabled < 0)
        {
            return false;
        }

        string disabled = StandaloneTenantIsolationSql.DisableForTenantColumn(schema, table);
        return disabled.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .All(statement => sql.LastIndexOf(statement, StringComparison.Ordinal) < enabled + required.Length);
    }
}
