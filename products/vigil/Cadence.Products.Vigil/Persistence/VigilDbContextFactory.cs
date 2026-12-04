using Cadence.Core.GxP.Modules;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Cadence.Products.Vigil.Persistence;

/// <summary>Creates a design-time Vigil context for EF tooling.</summary>
public sealed class VigilDbContextFactory : IDesignTimeDbContextFactory<VigilDbContext>
{
    public VigilDbContext CreateDbContext(string[] args)
    {
        string connectionString = GxPProductPostgres.ResolveDesignTimeConnectionString(args, VigilDbContext.VigilSchemaName);
        var options = new DbContextOptionsBuilder<VigilDbContext>()
            .UseNpgsql(connectionString, postgres => postgres.MigrationsHistoryTable("__EFMigrationsHistory", VigilDbContext.VigilSchemaName))
            .ConfigureWarnings(warnings => warnings.Ignore(RelationalEventId.PendingModelChangesWarning))
            .Options;
        return new VigilDbContext(options);
    }
}
