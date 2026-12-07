using Cadence.Core.GxP.Modules;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Cadence.Products.Folio.Persistence;

/// <summary>
/// Design-time EF Core factory for <see cref="FolioDbContext"/> migrations in schema <c>folio</c>.
/// </summary>
public sealed class FolioDbContextDesignTimeFactory : IDesignTimeDbContextFactory<FolioDbContext>
{
    public FolioDbContext CreateDbContext(string[] args)
    {
        var optionsBuilder = new DbContextOptionsBuilder<FolioDbContext>();
        optionsBuilder.UseNpgsql(
            GxPProductPostgres.ResolveDesignTimeConnectionString(args, FolioDbContext.FolioSchemaName),
            npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", FolioDbContext.FolioSchemaName));

        return new FolioDbContext(optionsBuilder.Options);
    }
}
