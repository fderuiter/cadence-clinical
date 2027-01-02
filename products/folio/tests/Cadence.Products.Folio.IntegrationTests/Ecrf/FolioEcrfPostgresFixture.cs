using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Ddf;
using Cadence.Kernel;
using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Application.Events;
using Cadence.Kernel.Application.Execution;
using Cadence.Kernel.Application.Identity;
using Cadence.Kernel.Application.Navigation;
using Cadence.Kernel.Application.Simulation;
using Cadence.Kernel.Application.Standards;
using Cadence.Kernel.Application.Trust;
using Cadence.Kernel.Application.Validation;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Persistence;
using Cadence.Kernel.Persistence.Lineage;
using Cadence.Kernel.Persistence.Navigation;
using Cadence.Kernel.Persistence.Outbox;
using Cadence.Kernel.Persistence.Simulation;
using Cadence.Kernel.Persistence.Standards;
using Cadence.Kernel.Persistence.Tenancy;
using Cadence.Kernel.Persistence.Validation;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.References;
using Cadence.Kernel.Simulation;
using Cadence.Kernel.Standards;
using Cadence.Kernel.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Kernel.Validation;
using Cadence.Products.Folio.Ecrf;
using Cadence.Products.Folio.Ecrf.Application;
using Cadence.Products.Folio.Ecrf.Domain;
using Cadence.Products.Folio.Ecrf.Infrastructure;
using Cadence.Rules;
using Cadence.Rules.Evaluation;
using Cadence.Rules.Packs;
using Cadence.Standards;
using Cadence.Testing.Commands;
using Cadence.Testing.Persistence;
using Cadence.Testing.Time;
using Cadence.TestSupport.Database;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using Npgsql;

using Xunit;

namespace Cadence.Products.Folio.IntegrationTests.Ecrf;

/// <summary>
/// Self-contained PostgreSQL fixture for <c>Cadence.Products.Folio.Ecrf</c> integration tests.
/// Provisions a throwaway PostgreSQL database, migrates the <c>kernel</c> and <c>execution</c> schemas,
/// creates a <c>NOSUPERUSER NOBYPASSRLS</c> application role, records <c>folio-ecrf.database.txt</c> GxP evidence,
/// and wires the Kernel command pipeline plus <c>AddCadenceFolioEcrfModule</c> without pulling in sibling products.
/// </summary>
public sealed class FolioEcrfPostgresFixture : IAsyncLifetime
{
    /// <summary>Default actor identity used when seeding and executing commands in Folio.Ecrf tests.</summary>
    public const string ActorId = "kernel-it@cadence.test";

    private const string VaultRegion = "EU";
    private static readonly string VaultMasterKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    private PostgresTestServer? _server;
    private string? _serverConnectionString;
    private string? _databaseName;
    private string? _appRole;
    private readonly ConcurrentBag<IServiceScope> _scopes = [];
    private ServiceProvider? _services;

    /// <summary>The application role's connection string (NOSUPERUSER NOBYPASSRLS).</summary>
    public string? ConnectionString { get; private set; }

    /// <summary>Superuser connection string to the throwaway database.</summary>
    public string? AdminConnectionString { get; private set; }

    /// <summary>Deterministic fake clock shared across pipeline commands.</summary>
    public FakeClock Clock { get; } = new();

    /// <summary>Mutable current actor resolved by the command pipeline.</summary>
    public FolioTestCurrentActor CurrentActor { get; } = new();

    /// <summary>Skips the current xUnit test when neither <c>CADENCE_TEST_POSTGRES</c> nor <c>CADENCE_TEST_DOCKER=1</c> is set.</summary>
    public void SkipIfUnavailable() => Assert.SkipWhen(ConnectionString is null, PostgresTestServer.SkipReason);

    /// <summary>Command sender resolved from a fresh DI scope.</summary>
    public IKernelCommandSender Sender => Scope().GetRequiredService<IKernelCommandSender>();

    /// <summary>Outbox relay delivering committed kernel events to in-process module consumers.</summary>
    internal KernelOutboxRelay OutboxRelay => Scope().GetRequiredService<KernelOutboxRelay>();

    /// <summary>Host-local alert sink populated when outbox relay delivers <see cref="FormQueryAgingDigestGenerated"/>.</summary>
    public IFormQueryAgingDigestAlertDispatcher AlertDispatcher =>
        Scope().GetRequiredService<IFormQueryAgingDigestAlertDispatcher>();

    /// <summary>Form instance read port (ADR-2622).</summary>
    public ICollectionInstanceRecords CollectionInstanceRecords => Scope().GetRequiredService<ICollectionInstanceRecords>();

    /// <summary>Observation read port (ADR-2620).</summary>
    public IObservationRecords ObservationRecords => Scope().GetRequiredService<IObservationRecords>();

    /// <summary>Validation findings read model.</summary>
    public IValidationFindings Findings => Scope().GetRequiredService<IValidationFindings>();

    /// <summary>Lineage orphan check service.</summary>
    internal KernelLineageOrphanCheck LineageOrphanCheck => Scope().GetRequiredService<KernelLineageOrphanCheck>();

    /// <summary>Rule evaluator resolved from the fixture provider.</summary>
    public IRuleEvaluator RuleEvaluator => Scope().GetRequiredService<IRuleEvaluator>();

    /// <summary>Rule pack loader resolved from the fixture provider.</summary>
    public RulePackLoader RulePacks => Scope().GetRequiredService<RulePackLoader>();

    /// <summary>Standards registry read side.</summary>
    public IStandardsRegistry Standards => Scope().GetRequiredService<IStandardsRegistry>();

    /// <summary>Tenant-scoped kernel context factory.</summary>
    internal KernelTenantDbContextFactory TenantContexts => Scope().GetRequiredService<KernelTenantDbContextFactory>();

    /// <summary>Simulation engine resolved from the fixture provider.</summary>
    public ISimulationEngine Simulation => Scope().GetRequiredService<ISimulationEngine>();

    /// <summary>Real PostgreSQL kernel lock records read port.</summary>
    public ILockRecords LockRecords => Scope().GetRequiredService<ILockRecords>();

    /// <summary>Real PostgreSQL kernel scope graph read port.</summary>
    internal Cadence.Kernel.Application.Navigation.IKernelScopeGraph ScopeGraph =>
        Scope().GetRequiredService<Cadence.Kernel.Application.Navigation.IKernelScopeGraph>();

    /// <summary>Real PostgreSQL tenant-scoped Execution module DbContext factory.</summary>
    public IModuleTenantContextFactory<ExecutionModuleDbContext> ExecutionContexts =>
        Scope().GetRequiredService<IModuleTenantContextFactory<ExecutionModuleDbContext>>();

    /// <inheritdoc />
    public async ValueTask InitializeAsync()
    {
        _server = await PostgresTestServer.StartAsync().ConfigureAwait(false);
        if (_server is null)
        {
            return;
        }

        string external = _server.SuperuserConnectionString;
        _serverConnectionString = external;
        _databaseName = $"cadence_folio_ecrf_it_{Guid.NewGuid():N}";
        _appRole = $"{_databaseName}_app";
        string password = RandomNumberGenerator.GetHexString(32, lowercase: true);

        await PostgresTestServer.ExecuteAdminDdlAsync(external, $"CREATE DATABASE \"{_databaseName}\"").ConfigureAwait(false);
        await PostgresTestServer.ExecuteAdminDdlAsync(
            external,
            $"CREATE ROLE \"{_appRole}\" LOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE PASSWORD '{password}'")
            .ConfigureAwait(false);

        AdminConnectionString = new NpgsqlConnectionStringBuilder(external) { Database = _databaseName }.ConnectionString;
        ConnectionString = new NpgsqlConnectionStringBuilder(external)
        {
            Database = _databaseName,
            Username = _appRole,
            Password = password,
        }.ConnectionString;

        await KernelDatabase.MigrateAsync(AdminConnectionString).ConfigureAwait(false);

        ModuleMigrationRegistration migrations = new ServiceCollection()
            .AddModuleMigrations<ExecutionModuleDbContext>(
                ExecutionModuleDbContext.Module,
                ExecutionModuleDbContext.Schema,
                o => new ExecutionModuleDbContext(o),
                ExecutionModuleDatabase.GrantAppRoleSql)
            .BuildServiceProvider()
            .GetRequiredService<ModuleMigrationRegistration>();
        await migrations.MigrateAsync(AdminConnectionString, CancellationToken.None).ConfigureAwait(false);

        await PostgresTestServer.ExecuteAdminDdlAsync(AdminConnectionString, KernelDatabase.GrantAppRoleSql(_appRole)).ConfigureAwait(false);
        await PostgresTestServer.ExecuteAdminDdlAsync(AdminConnectionString, migrations.GrantAppRoleSql(_appRole)).ConfigureAwait(false);

        await PostgresTestEvidence.VerifyAndRecordAsync(
            "folio-ecrf",
            _server.Kind,
            AdminConnectionString,
            $"{ExecutionModuleDbContext.Schema}.__ef_migrations_history",
            _appRole).ConfigureAwait(false);

        var services = new ServiceCollection()
            .AddRouting()
            .AddSingleton<IClock>(Clock)
            .AddSingleton<ICurrentActor>(CurrentActor)
            .AddSingleton<IAuthorizer>(new PermitAllAuthorizer())
            .AddSingleton<IAuthorizationProbe>(new PermitAllAuthorizationProbe(CurrentActor))
            .AddSingleton<INodeVisibility>(new VisibleNodeVisibility())
            .AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance)
            .AddSingleton(typeof(ILogger<>), typeof(NullLogger<>))
            .AddSingleton<KernelOutboxRelay>()
            .AddKernelPersistence(ConnectionString)
            .AddKernelScopeGraph()
            .AddKernelNavigation()
            .AddKernelSimulationInputs()
            .AddKernelSimulation()
            .AddKernelCommandPipeline()
            .AddDeclaredKernelErrorsCheck()
            .AddKernelStandardsPersistence()
            .AddKernelStandards()
            .AddKernelValidationPersistence()
            .AddKernelValidation()
            .AddCadenceRules()
            .AddCadenceCollectionValidation()
            .AddCadenceStandards()
            .AddSingleton<IProtocolFormCompiler, ProtocolFormCompiler>()
            .AddKernelIdentityVault()
            .AddKernelIdentityVaultPersistence(VaultMasterKey, VaultRegion)
            .AddKernelPatientIdentityStewardship()
            .AddKernelInProcessEvents()
            .AddCadenceFolioEcrfModule(ConnectionString);
        Cadence.Security.DependencyInjection.CadenceSecurityServiceCollectionExtensions.AddKernelLockCertificateSigner(services);
        Cadence.Security.DependencyInjection.CadenceSecurityServiceCollectionExtensions.AddAuditCheckpointSigning(services);
        services.TryAddSingleton<IHostEnvironment>(new FolioFixtureHostEnvironment());

        _services = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }

    /// <summary>Creates a tenant-scoped kernel context connected as the RLS application role.</summary>
    internal KernelDbContext CreateContext(TenantId tenant) =>
        Scope().GetRequiredService<KernelTenantDbContextFactory>().Create(tenant);

    /// <summary>Creates a superuser kernel context bypassing RLS for administrative assertions.</summary>
    internal KernelDbContext CreateAdminContext()
    {
        var options = new DbContextOptionsBuilder<KernelDbContext>();
        KernelDatabase.UseKernelNpgsql(options, AdminConnectionString ?? throw new InvalidOperationException(PostgresTestServer.SkipReason));
        return new KernelDbContext(options.Options);
    }

    /// <summary>Seeds entities directly as the superuser for test setup.</summary>
    public async Task SeedAsync(params object[] entities)
    {
        await using KernelDbContext context = CreateAdminContext();
        using IDisposable writes = context.PermitPipelineWrites();
        context.AddRange(entities);
        await context.SaveChangesAsync().ConfigureAwait(false);
    }

    /// <summary>Reads an Execution form instance as the superuser past Row-Level Security.</summary>
    public async Task<FormInstanceRow?> ReadFormAsync(Guid id, CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(AdminConnectionString);
        await connection.OpenAsync(ct).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(
            $"""
            SELECT tenant_id, enrollment_id, collection_spec_id, planned_activity_id, item_order, created_by, version_index
            FROM {ExecutionModuleDbContext.Schema}.{ExecutionModuleDbContext.FormInstancesTable} WHERE id = @id
            """,
            connection);
        command.Parameters.AddWithValue("id", id);
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            return null;
        }

        string? visit = await reader.IsDBNullAsync(3, ct).ConfigureAwait(false) ? null : reader.GetString(3);
        string[] itemOrder = await reader.GetFieldValueAsync<string[]>(4, ct).ConfigureAwait(false);
        return new FormInstanceRow(
            reader.GetGuid(0), reader.GetGuid(1), reader.GetString(2), visit, itemOrder, reader.GetString(5), reader.GetInt64(6));
    }

    /// <summary>Reads an Execution form query by GUID as the superuser past Row-Level Security.</summary>
    public Task<FormQuery?> ReadQueryAsync(Guid id, CancellationToken ct) =>
        ReadQueryAsync(FormQueryId.FromGuid(id), ct);

    /// <summary>Reads an Execution form query by typed ID as the superuser past Row-Level Security.</summary>
    public async Task<FormQuery?> ReadQueryAsync(FormQueryId id, CancellationToken ct)
    {
        DbContextOptions<ExecutionModuleDbContext> options = new DbContextOptionsBuilder<ExecutionModuleDbContext>()
            .UseNpgsql(AdminConnectionString)
            .Options;
        await using var db = new ExecutionModuleDbContext(options);
        return await db.FormQueries.AsNoTracking().SingleOrDefaultAsync(q => q.Id == id, ct).ConfigureAwait(false);
    }

    /// <summary>Counts Execution form instances for <paramref name="tenant"/> as the superuser.</summary>
    public async Task<long> CountFormsAsync(TenantId tenant, CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(AdminConnectionString);
        await connection.OpenAsync(ct).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(
            $"SELECT count(*) FROM {ExecutionModuleDbContext.Schema}.{ExecutionModuleDbContext.FormInstancesTable} WHERE tenant_id = @tenant",
            connection);
        command.Parameters.AddWithValue("tenant", tenant.Value);
        return (long)(await command.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
    }

    /// <summary>Executes administrative SQL against the test database as the superuser.</summary>
    public async Task ExecuteAdminAsync(string sql, CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(AdminConnectionString);
        await connection.OpenAsync(ct).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        foreach (IServiceScope scope in _scopes)
        {
            scope.Dispose();
        }

        if (_services is not null)
        {
            await _services.DisposeAsync().ConfigureAwait(false);
        }

        if (_databaseName is not null && _serverConnectionString is not null)
        {
            if (!string.IsNullOrWhiteSpace(ConnectionString))
            {
                using var appConn = new NpgsqlConnection(ConnectionString);
                NpgsqlConnection.ClearPool(appConn);
            }

            if (!string.IsNullOrWhiteSpace(AdminConnectionString))
            {
                using var adminConn = new NpgsqlConnection(AdminConnectionString);
                NpgsqlConnection.ClearPool(adminConn);
            }

            await PostgresTestServer.ExecuteAdminDdlAsync(_serverConnectionString, $"DROP DATABASE IF EXISTS \"{_databaseName}\" WITH (FORCE)").ConfigureAwait(false);
            await PostgresTestServer.ExecuteAdminDdlAsync(_serverConnectionString, $"DROP ROLE IF EXISTS \"{_appRole}\"").ConfigureAwait(false);
        }

        if (_server is not null)
        {
            await _server.DisposeAsync().ConfigureAwait(false);
        }
    }

    private IServiceProvider Scope()
    {
        IServiceScope scope = (_services ?? throw new InvalidOperationException(PostgresTestServer.SkipReason)).CreateScope();
        _scopes.Add(scope);
        return scope.ServiceProvider;
    }

    private sealed class PermitAllAuthorizer : IAuthorizer
    {
        public ValueTask<AuthorizationDecision> AuthorizeAsync(Actor actor, ICommand command, CancellationToken cancellationToken) =>
            ValueTask.FromResult(AuthorizationDecision.Permit());
    }

    private sealed class PermitAllAuthorizationProbe(FolioTestCurrentActor currentActor) : IAuthorizationProbe
    {
        public ValueTask<AuthorizationDecision> CanIAsync(TenantId tenant, Capability capability, NodeRef resource, CancellationToken cancellationToken) =>
            currentActor.Actor is null
                ? ValueTask.FromResult(AuthorizationDecision.Deny(KernelErrors.ActorUnresolved.Message))
                : ValueTask.FromResult(AuthorizationDecision.Permit());

        public ValueTask<IReadOnlyList<CommandAvailability>> GetCommandsAsync(TenantId tenant, NodeRef resource, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<CommandAvailability>>([]);
    }

    private sealed class VisibleNodeVisibility : INodeVisibility
    {
        public ValueTask<IReadOnlyDictionary<NodeRef, MaskReason>> MaskAsync(
            TenantId tenant, Actor reader, IReadOnlyCollection<NodeRef> nodes, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyDictionary<NodeRef, MaskReason>>(new Dictionary<NodeRef, MaskReason>());
    }

    private sealed class FolioFixtureHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "Cadence.Products.Folio.IntegrationTests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}

/// <summary>An <see cref="ICurrentActor"/> whose actor can be switched per test step.</summary>
public sealed class FolioTestCurrentActor : ICurrentActor
{
    /// <inheritdoc />
    public Actor? Actor { get; set; } = Cadence.Kernel.Commands.Actor.Person(FolioEcrfPostgresFixture.ActorId);
}

/// <summary>An Execution form instance row read back as the superuser.</summary>
public sealed record FormInstanceRow(
    Guid TenantId, Guid EnrollmentId, string CollectionSpecId, string? PlannedActivityId, string[] ItemOrder, string CreatedBy, long VersionIndex);
