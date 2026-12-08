using Cadence.Core.GxP.Modules;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Cadence.Products.Beacon.Persistence;

/// <summary>
/// Design-time EF Core factory for <see cref="BeaconDbContext"/> migrations in schema <c>beacon</c>.
/// </summary>
public sealed class BeaconDbContextDesignTimeFactory : IDesignTimeDbContextFactory<BeaconDbContext>
{
    public BeaconDbContext CreateDbContext(string[] args)
    {
        var optionsBuilder = new DbContextOptionsBuilder<BeaconDbContext>();
        optionsBuilder.UseNpgsql(
            GxPProductPostgres.ResolveDesignTimeConnectionString(args, BeaconDbContext.BeaconSchemaName),
            npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", BeaconDbContext.BeaconSchemaName));

        return new BeaconDbContext(optionsBuilder.Options);
    }
}
