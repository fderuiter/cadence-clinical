using System.Threading;
using System.Threading.Tasks;

using Cadence.Database.Tenancy;
using Cadence.Products.Beacon.Persistence;
using Cadence.TestSupport.Database;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Beacon.IntegrationTests;

/// <summary>
/// Isolated PostgreSQL fixture for Cadence Beacon integration tests.
/// Provisions a throwaway database, migrates the <c>beacon</c> schema and the Core e-signature tables, creates a
/// <c>NOSUPERUSER NOBYPASSRLS</c> application role, and records <c>beacon.database.txt</c> GxP evidence.
/// </summary>
public sealed class BeaconPostgresFixture : ProductSchemaPostgresFixture<BeaconDbContext>
{
    /// <inheritdoc />
    protected override string ProductName => "beacon";

    /// <inheritdoc />
    protected override string SchemaName => BeaconDbContext.BeaconSchemaName;

    /// <inheritdoc />
    protected override string TenantSettingName => StandaloneTenantIsolationSql.TenantSetting;

    /// <inheritdoc />
    protected override BeaconDbContext CreateMigrationDbContext(DbContextOptions<BeaconDbContext> options) =>
        new(options);

    /// <inheritdoc />
    protected override Task OnAfterMigrateAsync(
        string adminConnectionString,
        string rlsRoleName,
        CancellationToken cancellationToken) =>
        CoreGxPSchema.MigrateAsync(adminConnectionString, rlsRoleName, cancellationToken);
}
