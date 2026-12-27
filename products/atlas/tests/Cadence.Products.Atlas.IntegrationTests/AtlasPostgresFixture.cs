using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Database.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Products.Atlas;
using Cadence.Products.Atlas.Persistence;
using Cadence.Testing;
using Cadence.Testing.Security;
using Cadence.TestSupport.Database;
using Cadence.TestSupport.Hosting;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Cadence.Products.Atlas.IntegrationTests;

/// <summary>
/// Isolated PostgreSQL fixture for Cadence Atlas integration tests.
/// Provisions a throwaway database, migrates only the <c>atlas</c> schema, creates a
/// <c>NOSUPERUSER NOBYPASSRLS</c> application role, and records <c>atlas.database.txt</c> GxP evidence.
/// </summary>
public sealed class AtlasPostgresFixture : ProductSchemaPostgresFixture<AtlasDbContext>
{
    /// <inheritdoc />
    protected override string ProductName => "atlas";

    /// <inheritdoc />
    protected override string SchemaName => AtlasDbContext.AtlasSchemaName;

    /// <inheritdoc />
    protected override string TenantSettingName => StandaloneTenantIsolationSql.TenantSetting;

    /// <inheritdoc />
    protected override bool UseModuleSchemaOnMigrationConnection => true;

    /// <inheritdoc />
    protected override AtlasDbContext CreateMigrationDbContext(DbContextOptions<AtlasDbContext> options) =>
        new(options);

    /// <inheritdoc />
    protected override Task OnAfterMigrateAsync(
        string adminConnectionString,
        string rlsRoleName,
        CancellationToken cancellationToken) =>
        CoreGxPSchema.MigrateAsync(adminConnectionString, rlsRoleName, cancellationToken);

    /// <summary>Builds a standalone Atlas service provider with durable Core signatures and audit, backed by <paramref name="connectionString"/>.</summary>
    public static ServiceProvider BuildServiceProvider(string connectionString)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IGxPClock>(new FakeGxPClock(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero)));
        services.AddCadenceCoreGxP();
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:cadence"] = connectionString,
                ["GATEWAY_SECRET"] = TestSecurityContext.GatewaySecret,
            })
            .Build();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddCoreGxPDurableSignatureTokens(configuration);
        services.AddCoreGxPDurableAudit(configuration);
        services.AddCadenceProductModule<AtlasModule>(configuration);
        services.AddSingleton<IGxPClinicalWriteLock, AlwaysWritableClinicalLock>();
        return services.BuildServiceProvider();
    }

    /// <summary>Starts a lightweight <see cref="SingleProductTestHost"/> wired with <see cref="AtlasModule"/> against real PostgreSQL.</summary>
    public static Task<SingleProductTestHost> StartHostAsync(
        string connectionString,
        CancellationToken cancellationToken = default) =>
        SingleProductTestHost.StartAsync<AtlasModule>(
            builder =>
            {
                builder.Clock = SystemClock.Instance;
                builder.GxPClock = new ClockBackedGxPClock(SystemClock.Instance);
                builder.UseConnectionString(connectionString);
                builder.ConfigureServices((services, _) =>
                {
                    services.Replace(ServiceDescriptor.Singleton<IGxPClinicalWriteLock, AlwaysWritableClinicalLock>());
                });
            },
            cancellationToken);

    private sealed class ClockBackedGxPClock(IClock inner) : IGxPClock
    {
        public DateTimeOffset UtcNow => inner.UtcNow;
    }

    private sealed class AlwaysWritableClinicalLock : IGxPClinicalWriteLock
    {
        public Task<bool> IsWritableAsync(
            string studyCode,
            string? siteCode,
            string? subjectCode,
            CancellationToken cancellationToken) => Task.FromResult(true);
    }
}
