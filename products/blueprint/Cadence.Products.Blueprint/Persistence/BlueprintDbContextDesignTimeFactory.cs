using Cadence.Core.GxP.Modules;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Cadence.Products.Blueprint.Persistence;

/// <summary>
/// Design-time EF Core factory for <see cref="BlueprintDbContext"/> migrations in schema <c>blueprint</c>.
/// </summary>
public sealed class BlueprintDbContextDesignTimeFactory : IDesignTimeDbContextFactory<BlueprintDbContext>
{
    public BlueprintDbContext CreateDbContext(string[] args)
    {
        var optionsBuilder = new DbContextOptionsBuilder<BlueprintDbContext>();
        optionsBuilder.UseNpgsql(
            GxPProductPostgres.ResolveDesignTimeConnectionString(args, BlueprintDbContext.BlueprintSchemaName),
            npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", BlueprintDbContext.BlueprintSchemaName));
        return new BlueprintDbContext(optionsBuilder.Options);
    }
}
