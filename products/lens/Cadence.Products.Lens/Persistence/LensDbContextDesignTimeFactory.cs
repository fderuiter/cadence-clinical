using Cadence.Core.GxP.Modules;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Cadence.Products.Lens.Persistence;

/// <summary>Creates the Lens model for schema export and EF migration tooling.</summary>
public sealed class LensDbContextDesignTimeFactory : IDesignTimeDbContextFactory<LensDbContext>
{
    /// <inheritdoc />
    public LensDbContext CreateDbContext(string[] args)
    {
        string connection = GxPProductPostgres.ResolveDesignTimeConnectionString(args, LensDbContext.LensSchemaName);
        DbContextOptions<LensDbContext> options = new DbContextOptionsBuilder<LensDbContext>()
            .UseNpgsql(connection, provider => provider.MigrationsHistoryTable("__EFMigrationsHistory", LensDbContext.LensSchemaName))
            .ConfigureWarnings(warnings => warnings.Ignore(RelationalEventId.PendingModelChangesWarning))
            .Options;
        return new LensDbContext(options);
    }
}
