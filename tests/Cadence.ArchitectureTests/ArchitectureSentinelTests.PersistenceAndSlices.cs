using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

using Cadence.ArchitectureTests.Architecture;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

using Xunit;

namespace Cadence.ArchitectureTests;

public partial class ArchitectureSentinelTests
{
    private static readonly string[] ExpectedStandaloneDbContextNames =
    [
        "CtmsDbContext",
        "EconsentDbContext",
        "EisfDbContext",
        "EtmfDbContext",
        "ExecutionDbContext",
        "FileshareDbContext",
        "ImagingDbContext",
        "InteropDbContext",
        "KnowledgeDbContext",
        "NotificationsDbContext",
        "OrgDbContext",
        "PaymentsDbContext",
        "QualityDbContext",
        "SafetyDbContext",
        "TicketsDbContext",
    ];

    private static readonly HashSet<string> AllowedParameterlessSharedConfigurations = new(StringComparer.Ordinal)
    {
        "AuditLogEntryConfiguration",
        "TransactionalOutboxMessageConfiguration",
        "ConsumedSignatureTokenConfiguration",
    };

    /// <summary>
    /// Blocks regression of multi-aggregate <c>*Entities.cs</c> or multi-mapping <c>*Configurations.cs</c> persistence
    /// registries across standalone <c>apps/*/src/</c> hosts: every standalone Domain file declares at most one persisted
    /// EF Core entity, and every standalone <c>Infrastructure/Persistence/Configurations/*.cs</c> file implements at most
    /// one <c>IEntityTypeConfiguration&lt;T&gt;</c>.
    /// </summary>
    [Fact(DisplayName = "StandalonePersistence_MustNotContain_MultiEntityOrMultiConfigurationRegistries")]
    [Trait("Category", "Architecture")]
    public void StandalonePersistenceMustNotContainMultiEntityOrMultiConfigurationRegistries()
    {
        string repoRoot = KernelBoundaryBaseline.RepositoryRoot();
        var mappedEntityNames = CollectStandaloneMappedEntityNames();
        mappedEntityNames.Should().NotBeEmpty("standalone DbContexts must map domain entity types");

        var domainFiles = new List<(string RelativePath, string Content)>();
        var configFiles = new List<(string RelativePath, string Content)>();

        foreach (string appDir in Directory.EnumerateDirectories(Path.Combine(repoRoot, "apps")))
        {
            string srcDir = Path.Combine(appDir, "src");
            if (!Directory.Exists(srcDir))
            {
                continue;
            }

            string domainDir = Path.Combine(srcDir, "Domain");
            if (Directory.Exists(domainDir))
            {
                foreach (string file in Directory.EnumerateFiles(domainDir, "*.cs", SearchOption.AllDirectories))
                {
                    string rel = Path.GetRelativePath(repoRoot, file).Replace('\\', '/');
                    if (rel.Contains("/bin/", StringComparison.Ordinal) || rel.Contains("/obj/", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    domainFiles.Add((rel, File.ReadAllText(file)));
                }
            }

            string configDir = Path.Combine(srcDir, "Infrastructure", "Persistence", "Configurations");
            if (Directory.Exists(configDir))
            {
                foreach (string file in Directory.EnumerateFiles(configDir, "*.cs", SearchOption.AllDirectories))
                {
                    string rel = Path.GetRelativePath(repoRoot, file).Replace('\\', '/');
                    if (rel.Contains("/bin/", StringComparison.Ordinal) || rel.Contains("/obj/", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    configFiles.Add((rel, File.ReadAllText(file)));
                }
            }
        }

        domainFiles.Should().NotBeEmpty();
        configFiles.Should().NotBeEmpty();

        var violations = EvaluatePersistenceRegistryDecomposition(domainFiles, configFiles, mappedEntityNames);
        violations.Should().BeEmpty(
            "standalone Domain and Persistence Configuration directories must use one file per entity/configuration rather than *Entities.cs or *Configurations.cs grab-bag registries");
    }

    [Fact(DisplayName = "StandalonePersistenceRegistryBan_Bites_OnMultiEntityOrMultiConfigFiles")]
    [Trait("Category", "Architecture")]
    public void StandalonePersistenceRegistryBanBitesOnMultiEntityOrMultiConfigFiles()
    {
        var mappedNames = new HashSet<string>(["StudyBudget", "SiteInvoice"], StringComparer.Ordinal);
        var syntheticDomain = new (string RelativePath, string Content)[]
        {
            ("apps/ctms/src/Domain/CtmsEntities.cs", "public sealed class StudyBudget { }"),
            ("apps/payments/src/Domain/BundledModels.cs", "public sealed class StudyBudget { }\npublic sealed class SiteInvoice { }"),
            ("apps/payments/src/Domain/StudyBudget.cs", "public sealed partial class StudyBudget { }"),
        };
        var syntheticConfigs = new (string RelativePath, string Content)[]
        {
            ("apps/ctms/src/Infrastructure/Persistence/Configurations/CtmsConfigurations.cs", "internal sealed class StudyBudgetConfiguration : IEntityTypeConfiguration<StudyBudget> { }"),
            ("apps/payments/src/Infrastructure/Persistence/Configurations/BundledConfiguration.cs", "internal sealed class C1 : IEntityTypeConfiguration<StudyBudget> { }\ninternal sealed class C2 : IEntityTypeConfiguration<SiteInvoice> { }"),
            ("apps/payments/src/Infrastructure/Persistence/Configurations/StudyBudgetConfiguration.cs", "internal sealed class StudyBudgetConfiguration : IEntityTypeConfiguration<StudyBudget> { }"),
        };

        var violations = EvaluatePersistenceRegistryDecomposition(syntheticDomain, syntheticConfigs, mappedNames);
        violations.Should().Equal(
            "apps/ctms/src/Domain/CtmsEntities.cs (forbidden *Entities.cs multi-aggregate filename)",
            "apps/ctms/src/Infrastructure/Persistence/Configurations/CtmsConfigurations.cs (forbidden *Configurations.cs multi-mapping filename)",
            "apps/payments/src/Domain/BundledModels.cs (declares 2 persisted entities: SiteInvoice, StudyBudget)",
            "apps/payments/src/Infrastructure/Persistence/Configurations/BundledConfiguration.cs (declares 2 IEntityTypeConfiguration<T> mappings; max 1)");
    }

    /// <summary>
    /// Enforces that all 15 standalone <c>*DbContext.cs</c> classes register local parameterless entity configurations via
    /// <c>modelBuilder.ApplyConfigurationsFromAssembly(typeof(&lt;Service&gt;DbContext).Assembly)</c> and retain explicit
    /// <c>ApplyConfiguration(...)</c> calls solely for shared <c>Cadence.Database</c> tables or parameterized configurations.
    /// </summary>
    [Fact(DisplayName = "StandaloneDbContexts_MustUse_ApplyConfigurationsFromAssembly_WithoutRedundantManualRegistrations")]
    [Trait("Category", "Architecture")]
    public void StandaloneDbContextsMustUseApplyConfigurationsFromAssemblyWithoutRedundantManualRegistrations()
    {
        string repoRoot = KernelBoundaryBaseline.RepositoryRoot();
        var dbContextFiles = ExpectedStandaloneDbContextNames
            .Select(contextName =>
            {
                string serviceSlug = contextName[..^"DbContext".Length].ToLowerInvariant();
                string relativePath = $"apps/{serviceSlug}/src/Infrastructure/Persistence/{contextName}.cs";
                string fullPath = Path.Combine(repoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
                File.Exists(fullPath).Should().BeTrue($"standalone DbContext source '{relativePath}' must exist");
                return (ContextName: contextName, RelativePath: relativePath, Content: File.ReadAllText(fullPath));
            })
            .ToList();

        dbContextFiles.Should().HaveCount(15);

        var violations = EvaluateStandaloneDbContextAssemblyScanning(dbContextFiles);
        violations.Should().BeEmpty(
            "every standalone *DbContext.cs must call modelBuilder.ApplyConfigurationsFromAssembly(typeof(<Service>DbContext).Assembly) and omit parameterless local ApplyConfiguration(...) calls");
    }

    [Fact(DisplayName = "StandaloneDbContextAssemblyScanSentinel_Bites_OnMissingScanOrParameterlessApplyConfiguration")]
    [Trait("Category", "Architecture")]
    public void StandaloneDbContextAssemblyScanSentinelBitesOnMissingScanOrParameterlessApplyConfiguration()
    {
        var syntheticContexts = new (string ContextName, string RelativePath, string Content)[]
        {
            (
                "CtmsDbContext",
                "apps/ctms/src/Infrastructure/Persistence/CtmsDbContext.cs",
                """
                modelBuilder.ApplyConfiguration(new AuditLogEntryConfiguration());
                modelBuilder.ApplyConfigurationsFromAssembly(typeof(CtmsDbContext).Assembly);
                modelBuilder.ApplyConfiguration(new CtmsDoaTaskEndorsementPeriodConfiguration(this));
                """
            ),
            (
                "TicketsDbContext",
                "apps/tickets/src/Infrastructure/Persistence/TicketsDbContext.cs",
                """
                modelBuilder.ApplyConfiguration(new TicketConfiguration());
                """
            ),
        };

        var violations = EvaluateStandaloneDbContextAssemblyScanning(syntheticContexts);
        violations.Should().Equal(
            "apps/tickets/src/Infrastructure/Persistence/TicketsDbContext.cs (forbidden parameterless ApplyConfiguration(new TicketConfiguration()); rely on ApplyConfigurationsFromAssembly)",
            "apps/tickets/src/Infrastructure/Persistence/TicketsDbContext.cs (missing ApplyConfigurationsFromAssembly(typeof(TicketsDbContext).Assembly))");
    }

    /// <summary>
    /// Verifies EF Core model parity across all 15 standalone <c>DbContext</c> schemas after migrating to
    /// <c>ApplyConfigurationsFromAssembly</c>: instantiates each context through its design-time factory and asserts
    /// <c>context.Database.HasPendingModelChanges() == false</c>.
    /// </summary>
    [Fact(DisplayName = "StandaloneDbContexts_MustHave_ZeroPendingEfCoreModelChanges")]
    [Trait("Category", "Architecture")]
    public void StandaloneDbContextsMustHaveZeroPendingEfCoreModelChanges()
    {
        var standaloneContexts = NonKernelProductionAssemblies.Value
            .SelectMany(KernelBoundaryRules.GetLoadableTypes)
            .Where(t => t is { IsClass: true, IsAbstract: false } && ExpectedStandaloneDbContextNames.Contains(t.Name))
            .OrderBy(t => t.Name, StringComparer.Ordinal)
            .ToList();

        standaloneContexts.Select(t => t.Name).Should().Equal(ExpectedStandaloneDbContextNames);

        var pendingChanges = new List<string>();
        foreach (var contextType in standaloneContexts)
        {
            using var context = CreateDesignTimeStandaloneDbContext(contextType);
            context.Model.GetEntityTypes().Should().NotBeEmpty($"{contextType.Name} must build a non-empty EF Core model");
            if (context.Database.HasPendingModelChanges())
            {
                pendingChanges.Add(contextType.Name);
            }
        }

        pendingChanges.Should().BeEmpty(
            "all 15 standalone DbContexts must produce the exact EF Core model snapshot expected by their migrations (Database.HasPendingModelChanges() == false)");
    }

    internal static IReadOnlyList<string> EvaluatePersistenceRegistryDecomposition(
        IEnumerable<(string RelativePath, string Content)> domainFiles,
        IEnumerable<(string RelativePath, string Content)> configurationFiles,
        IReadOnlySet<string> mappedEntityNames)
    {
        var violations = new List<string>();

        foreach (var (relativePath, content) in domainFiles)
        {
            string normalized = relativePath.Replace('\\', '/');
            string fileName = Path.GetFileName(normalized);
            if (fileName.EndsWith("Entities.cs", StringComparison.Ordinal))
            {
                violations.Add($"{normalized} (forbidden *Entities.cs multi-aggregate filename)");
            }

            var declaredEntities = TopLevelTypeDeclarationRegex().Matches(content)
                .Select(m => m.Groups["name"].Value)
                .Where(mappedEntityNames.Contains)
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
                .ToList();

            if (declaredEntities.Count > 1)
            {
                violations.Add($"{normalized} (declares {declaredEntities.Count} persisted entities: {string.Join(", ", declaredEntities)})");
            }
        }

        foreach (var (relativePath, content) in configurationFiles)
        {
            string normalized = relativePath.Replace('\\', '/');
            string fileName = Path.GetFileName(normalized);
            if (fileName.EndsWith("Configurations.cs", StringComparison.Ordinal))
            {
                violations.Add($"{normalized} (forbidden *Configurations.cs multi-mapping filename)");
            }

            int configCount = EntityTypeConfigurationInterfaceRegex().Matches(content).Count;
            if (configCount > 1)
            {
                violations.Add($"{normalized} (declares {configCount} IEntityTypeConfiguration<T> mappings; max 1)");
            }
        }

        violations.Sort(StringComparer.Ordinal);
        return violations;
    }

    internal static IReadOnlyList<string> EvaluateStandaloneDbContextAssemblyScanning(
        IEnumerable<(string ContextName, string RelativePath, string Content)> dbContextFiles)
    {
        var violations = new List<string>();

        foreach (var (contextName, relativePath, content) in dbContextFiles)
        {
            string normalized = relativePath.Replace('\\', '/');
            string expectedCall = $"ApplyConfigurationsFromAssembly(typeof({contextName}).Assembly)";
            if (!content.Contains(expectedCall, StringComparison.Ordinal))
            {
                violations.Add($"{normalized} (missing {expectedCall})");
            }

            foreach (Match match in ApplyConfigurationCallRegex().Matches(content))
            {
                string configTypeName = match.Groups["type"].Value.Split('.')[^1];
                string args = match.Groups["args"].Value.Trim();
                if (args.Length == 0 && !AllowedParameterlessSharedConfigurations.Contains(configTypeName))
                {
                    violations.Add(
                        $"{normalized} (forbidden parameterless ApplyConfiguration(new {configTypeName}()); rely on ApplyConfigurationsFromAssembly)");
                }
            }
        }

        violations.Sort(StringComparer.Ordinal);
        return violations;
    }

    private static HashSet<string> CollectStandaloneMappedEntityNames()
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var standaloneContexts = NonKernelProductionAssemblies.Value
            .SelectMany(KernelBoundaryRules.GetLoadableTypes)
            .Where(t => t is { IsClass: true, IsAbstract: false } && ExpectedStandaloneDbContextNames.Contains(t.Name));

        foreach (var contextType in standaloneContexts)
        {
            using var context = CreateModelOnlyDbContext(contextType);
            if (context is null)
            {
                continue;
            }

            foreach (var entityType in context.Model.GetEntityTypes())
            {
                if (!entityType.HasSharedClrType && entityType.ClrType != typeof(Dictionary<string, object>))
                {
                    names.Add(entityType.ClrType.Name);
                }
            }
        }

        return names;
    }

    private static DbContext CreateDesignTimeStandaloneDbContext(Type contextType)
    {
        var factoryInterface = typeof(IDesignTimeDbContextFactory<>).MakeGenericType(contextType);
        var factoryType = KernelBoundaryRules.GetLoadableTypes(contextType.Assembly)
            .FirstOrDefault(t => t is { IsClass: true, IsAbstract: false } && factoryInterface.IsAssignableFrom(t));

        factoryType.Should().NotBeNull(
            $"{contextType.Name} must declare an IDesignTimeDbContextFactory<{contextType.Name}> in {contextType.Assembly.GetName().Name}");

        var factory = Activator.CreateInstance(factoryType!, nonPublic: true)!;
        var createMethod = factoryInterface.GetMethod(nameof(IDesignTimeDbContextFactory<DbContext>.CreateDbContext))!;
        return (DbContext)createMethod.Invoke(
            factory,
            [new[] { "--connection", "Host=localhost;Database=cadence_model_only" }])!;
    }

    [GeneratedRegex(@"\b(?:public|internal)\s+(?:sealed\s+|abstract\s+|static\s+|partial\s+)*(?:class|record)\s+(?<name>[A-Za-z0-9_]+)\b", RegexOptions.CultureInvariant)]
    private static partial Regex TopLevelTypeDeclarationRegex();

    [GeneratedRegex(@"\bIEntityTypeConfiguration\s*<", RegexOptions.CultureInvariant)]
    private static partial Regex EntityTypeConfigurationInterfaceRegex();

    [GeneratedRegex(@"\bApplyConfiguration\s*\(\s*new\s+(?<type>[A-Za-z0-9_.]+)\s*\((?<args>[^)]*)\)\s*\)", RegexOptions.CultureInvariant)]
    private static partial Regex ApplyConfigurationCallRegex();
}
