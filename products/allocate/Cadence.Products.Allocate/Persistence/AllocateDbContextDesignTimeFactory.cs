using Cadence.Core.GxP.Modules;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Cadence.Products.Allocate.Persistence;

/// <summary>Creates the Allocate model for schema export and EF migration tooling.</summary>
public sealed class AllocateDbContextDesignTimeFactory : IDesignTimeDbContextFactory<AllocateDbContext>
{
    /// <inheritdoc />
    public AllocateDbContext CreateDbContext(string[] args)
    {
        string connection = GxPProductPostgres.ResolveDesignTimeConnectionString(args, AllocateDbContext.AllocateSchemaName);
        DbContextOptions<AllocateDbContext> options = new DbContextOptionsBuilder<AllocateDbContext>()
            .UseNpgsql(connection, provider => provider.MigrationsHistoryTable("__EFMigrationsHistory", AllocateDbContext.AllocateSchemaName))
            .ConfigureWarnings(warnings => warnings.Ignore(RelationalEventId.PendingModelChangesWarning))
            .Options;
        return new AllocateDbContext(options);
    }
}
