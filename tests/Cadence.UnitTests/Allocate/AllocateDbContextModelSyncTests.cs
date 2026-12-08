using Cadence.Products.Allocate.Persistence;
using Cadence.Products.Lens.Persistence;
using Cadence.Products.Vigil.Persistence;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;

using Xunit;

namespace Cadence.UnitTests.Allocate;

public sealed class ProductDbContextModelSyncTests
{
    private static readonly string[] DesignTimeArgs = ["--connection", "Host=localhost;Database=cadence_schema_test"];

    [Fact(DisplayName = "AllocateDbContext has zero pending EF Core model changes")]
    public void AllocateDbContext_HasNoPendingModelChanges()
    {
        var factory = new AllocateDbContextDesignTimeFactory();
        using AllocateDbContext context = factory.CreateDbContext(DesignTimeArgs);
        context.SchemaName.Should().Be("allocate");
        context.Database.HasPendingModelChanges().Should().BeFalse();
    }

    [Fact(DisplayName = "LensDbContext has zero pending EF Core model changes")]
    public void LensDbContext_HasNoPendingModelChanges()
    {
        var factory = new LensDbContextDesignTimeFactory();
        using LensDbContext context = factory.CreateDbContext(DesignTimeArgs);
        context.SchemaName.Should().Be("lens");
        context.Database.HasPendingModelChanges().Should().BeFalse();
    }

    [Fact(DisplayName = "VigilDbContext has zero pending EF Core model changes")]
    public void VigilDbContext_HasNoPendingModelChanges()
    {
        var factory = new VigilDbContextFactory();
        using VigilDbContext context = factory.CreateDbContext(DesignTimeArgs);
        context.SchemaName.Should().Be("vigil");
        context.Database.HasPendingModelChanges().Should().BeFalse();
    }
}
