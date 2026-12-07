using Cadence.Core.GxP.Modules;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Cadence.Products.Atlas.Persistence;

/// <summary>Creates the Atlas model for schema export and EF migration tooling.</summary>
public sealed class AtlasDbContextDesignTimeFactory : IDesignTimeDbContextFactory<AtlasDbContext>
{
    /// <inheritdoc />
    public AtlasDbContext CreateDbContext(string[] args)
    {
        string connection = GxPProductPostgres.ResolveDesignTimeConnectionString(args, AtlasDbContext.AtlasSchemaName);
        DbContextOptions<AtlasDbContext> options = new DbContextOptionsBuilder<AtlasDbContext>()
            .UseNpgsql(connection, provider => provider.MigrationsHistoryTable("__EFMigrationsHistory", AtlasDbContext.AtlasSchemaName))
            .ConfigureWarnings(warnings => warnings.Ignore(RelationalEventId.PendingModelChangesWarning))
            .Options;
        return new AtlasDbContext(options);
    }
}
