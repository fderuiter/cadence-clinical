using System.Threading.Tasks;

using Cadence.TestSupport.Database;

using Xunit;

namespace Cadence.IntegrationTests.Database;

/// <summary>
/// xUnit <see cref="IAsyncLifetime"/> adapter over <see cref="ThrowawayPostgresDatabaseCore"/> for integration test
/// classes using <see cref="IClassFixture{TFixture}"/>.
/// </summary>
public sealed class ThrowawayPostgresDatabase : IAsyncLifetime
{
    private readonly ThrowawayPostgresDatabaseCore _core = new();

    public PostgresTestServerKind ServerKind => _core.ServerKind;

    public string? ConnectionString => _core.ConnectionString;

    public string? AdminDatabaseConnectionString => _core.AdminDatabaseConnectionString;

    public void SkipIfUnavailable() =>
        Assert.SkipWhen(!_core.IsAvailable, ThrowawayPostgresDatabaseCore.UnavailableSkipReason);

    public ValueTask InitializeAsync() => _core.InitializeAsync();

    public ValueTask DisposeAsync() => _core.DisposeAsync();

    public static Task BootstrapStandaloneTenantDirectoryAsync(string adminDbConnectionString, string? ownerRole = null) =>
        ThrowawayPostgresDatabaseCore.BootstrapStandaloneTenantDirectoryAsync(adminDbConnectionString, ownerRole);
}
