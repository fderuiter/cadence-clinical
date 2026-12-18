using System;
using System.Threading;
using System.Threading.Tasks;

using Cadence.IntegrationTests.Kernel;
using Cadence.Kernel;
using Cadence.Kernel.Application.Events;
using Cadence.Kernel.Events;
using Cadence.Kernel.Modules;
using Cadence.Products.Folio.Ecrf;
using Cadence.Products.Folio.Ecrf.Application;
using Cadence.Products.Folio.Ecrf.Domain;
using Cadence.Products.Folio.Ecrf.Infrastructure;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Npgsql;

namespace Cadence.IntegrationTests.Folio.Ecrf;

/// <summary>
/// Kernel database plus the Execution module as the composition host wires it (ADR-2601), retained in
/// <c>Cadence.IntegrationTests</c> for cross-cutting Kernel/Execution/PlatformHost tests.
/// </summary>
public sealed class ExecutionFormModulePostgresFixture : KernelPostgresFixture
{
    /// <inheritdoc />
    protected override async ValueTask OnMigratedAsync(string connectionString)
    {
        var migrations = new ServiceCollection()
            .AddModuleMigrations<ExecutionModuleDbContext>(
                ExecutionModuleDbContext.Module, ExecutionModuleDbContext.Schema, o => new ExecutionModuleDbContext(o), ExecutionModuleDatabase.GrantAppRoleSql)
            .BuildServiceProvider()
            .GetRequiredService<ModuleMigrationRegistration>();
        await migrations.MigrateAsync(connectionString, CancellationToken.None).ConfigureAwait(false);
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync().ConfigureAwait(false);
        await using var grant = new NpgsqlCommand(migrations.GrantAppRoleSql(AppRole!), connection);
        await grant.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    /// <inheritdoc />
    protected override void ConfigureServices(IServiceCollection services)
    {
        services.RemoveAll<IKernelEventPublisher>();
        services
            .AddKernelInProcessEvents()
            .AddCadenceFolioEcrfModule(ConnectionString!);
    }

    /// <summary>Host-local alert sink populated when outbox relay delivers <see cref="FormQueryAgingDigestGenerated"/>.</summary>
    public IFormQueryAgingDigestAlertDispatcher AlertDispatcher =>
        Scope().GetRequiredService<IFormQueryAgingDigestAlertDispatcher>();

    /// <summary>The Execution form instance with <paramref name="id"/>, read as the superuser past Row-Level Security.</summary>
    public async Task<FormInstanceRow?> ReadFormAsync(Guid id, CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(AdminConnectionString);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand(
            $"""
            SELECT tenant_id, enrollment_id, collection_spec_id, planned_activity_id, item_order, created_by, version_index
            FROM {ExecutionModuleDbContext.Schema}.{ExecutionModuleDbContext.FormInstancesTable} WHERE id = @id
            """,
            connection);
        command.Parameters.AddWithValue("id", id);
        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
        {
            return null;
        }

        string? visit = await reader.IsDBNullAsync(3, ct) ? null : reader.GetString(3);
        var itemOrder = await reader.GetFieldValueAsync<string[]>(4, ct);
        return new FormInstanceRow(
            reader.GetGuid(0), reader.GetGuid(1), reader.GetString(2), visit, itemOrder, reader.GetString(5), reader.GetInt64(6));
    }

    /// <summary>The Execution query with <paramref name="id"/>, read as the superuser past Row-Level Security.</summary>
    public Task<FormQuery?> ReadQueryAsync(Guid id, CancellationToken ct) =>
        ReadQueryAsync(FormQueryId.FromGuid(id), ct);

    /// <summary>The Execution query with <paramref name="id"/>, read as the superuser past Row-Level Security.</summary>
    public async Task<FormQuery?> ReadQueryAsync(FormQueryId id, CancellationToken ct)
    {
        var options = new DbContextOptionsBuilder<ExecutionModuleDbContext>().UseNpgsql(AdminConnectionString).Options;
        await using var db = new ExecutionModuleDbContext(options);
        return await db.FormQueries.AsNoTracking().SingleOrDefaultAsync(q => q.Id == id, ct);
    }

    /// <summary>How many Execution form instances the module holds for <paramref name="tenant"/>, read as the superuser.</summary>
    public async Task<long> CountFormsAsync(TenantId tenant, CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(AdminConnectionString);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand(
            $"SELECT count(*) FROM {ExecutionModuleDbContext.Schema}.{ExecutionModuleDbContext.FormInstancesTable} WHERE tenant_id = @tenant",
            connection);
        command.Parameters.AddWithValue("tenant", tenant.Value);
        return (long)(await command.ExecuteScalarAsync(ct))!;
    }

    /// <summary>Executes an administrative SQL statement as the superuser.</summary>
    public async Task ExecuteAdminAsync(string sql, CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(AdminConnectionString);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(ct);
    }
}

/// <summary>An Execution form instance read back as the superuser.</summary>
public sealed record FormInstanceRow(
    Guid TenantId, Guid EnrollmentId, string CollectionSpecId, string? PlannedActivityId, string[] ItemOrder, string CreatedBy, long VersionIndex);
