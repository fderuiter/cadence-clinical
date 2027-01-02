using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Beacon.Edge.Contracts;
using Cadence.Beacon.Portal;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Security;
using Cadence.Database;
using Cadence.Database.Audit;
using Cadence.Database.Tenancy;
using Cadence.Kernel;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Application.Events;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Persistence;
using Cadence.Kernel.Time;
using Cadence.Products.Allocate.Persistence;
using Cadence.Products.Assure.Persistence;
using Cadence.Products.Atlas.Persistence;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Persistence;
using Cadence.Products.Blueprint.Persistence;
using Cadence.Products.Folio.Persistence;
using Cadence.Products.Lens.Persistence;
using Cadence.Products.Vigil.Persistence;
using Cadence.Security.Authentication;
using Cadence.Testing.Commands;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;
using Cadence.TestSupport.Database;
using Cadence.TestSupport.E2E;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using Npgsql;

using Xunit;

namespace Cadence.E2ETests.Journeys;

/// <summary>
/// Unified multi-host live-stack E2E fixture booting <c>Cadence.Kernel.Host</c>, <c>Cadence.Platform.Host</c>
/// (all 8 product schemas + <c>core</c> under PostgreSQL 18 <c>NOBYPASSRLS</c> forced RLS), and physically isolated
/// DB-free <c>Cadence.Beacon.Portal</c> on an ephemeral loopback listener.
/// </summary>
public sealed class MultiHostLiveStackFixture : IAsyncLifetime, IJourneyArranger
{
    /// <summary>Default SHA-256 digest used for seeded Beacon consent templates in live E2E runs.</summary>
    public const string SeededTemplateDigest = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855"; // pragma: allowlist secret

    private static readonly string[] ProductAndCoreSchemas =
    [
        CoreAuditDbContext.CoreSchemaName,
        AllocateDbContext.AllocateSchemaName,
        AssureDbContext.AssureSchemaName,
        AtlasDbContext.AtlasSchemaName,
        BeaconDbContext.BeaconSchemaName,
        BlueprintDbContext.BlueprintSchemaName,
        FolioDbContext.FolioSchemaName,
        LensDbContext.LensSchemaName,
        VigilDbContext.VigilSchemaName,
    ];

    private static readonly IReadOnlyDictionary<string, string> DefaultComprehensionAnswers =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["q1"] = "voluntary",
            ["q2"] = "withdraw-anytime",
        };

    private PostgresTestServer? _server;
    private string? _databaseName;
    private string? _appRole;
    private string? _adminConnectionString;
    private string? _appConnectionString;
    private ServiceProvider? _setup;
    private WebApplicationFactory<Cadence.Kernel.Host.Program>? _kernelHost;
    private WebApplicationFactory<Cadence.Platform.Host.Program>? _platformHost;
    private KestrelBeaconPortalFactory? _beaconPortalHost;

    /// <summary>Isolated loopback base URI for <c>Cadence.Beacon.Portal</c> (never registered in <see cref="LiveStackSigningProxy"/>).</summary>
    public Uri BeaconPortalBaseUri => _beaconPortalHost?.BaseUri
        ?? throw new InvalidOperationException(PostgresTestServer.SkipReason);

    /// <summary>Creates an <see cref="HttpClient"/> targeting the isolated loopback <c>Cadence.Beacon.Portal</c> listener.</summary>
    public HttpClient CreateBeaconPortalClient()
    {
        KestrelBeaconPortalFactory portal = _beaconPortalHost
            ?? throw new InvalidOperationException(PostgresTestServer.SkipReason);
        HttpClient client = portal.KestrelServices.GetRequiredService<IHttpClientFactory>().CreateClient();
        client.BaseAddress = portal.BaseUri;
        return client;
    }

    /// <summary>Skips the calling test unless a PostgreSQL 18 server was opted in.</summary>
    public void SkipUnlessPostgres() => Assert.SkipWhen(_appConnectionString is null, PostgresTestServer.SkipReason);

    public async ValueTask InitializeAsync()
    {
        _server = await PostgresTestServer.StartAsync().ConfigureAwait(false);
        if (_server is null)
        {
            return;
        }

        string superuser = _server.SuperuserConnectionString;
        _databaseName = $"cadence_multihost_e2e_{Guid.NewGuid():N}";
        _appRole = $"{_databaseName}_app";
        string password = Guid.NewGuid().ToString("N");

        await ExecuteAsync(superuser, $"CREATE DATABASE \"{_databaseName}\"").ConfigureAwait(false);
        await ExecuteAsync(
            superuser,
            $"CREATE ROLE \"{_appRole}\" LOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE PASSWORD '{password}'").ConfigureAwait(false);

        _adminConnectionString = new NpgsqlConnectionStringBuilder(superuser) { Database = _databaseName }.ConnectionString;
        _appConnectionString = new NpgsqlConnectionStringBuilder(superuser)
        {
            Database = _databaseName,
            Username = _appRole,
            Password = password,
        }.ConnectionString;

        await KernelDatabase.MigrateAsync(_adminConnectionString).ConfigureAwait(false);
        await ExecuteAsync(_adminConnectionString, KernelDatabase.GrantAppRoleSql(_appRole)).ConfigureAwait(false);

        _kernelHost = new WebApplicationFactory<Cadence.Kernel.Host.Program>().WithWebHostBuilder(builder => builder
            .UseTestGatewaySecret()
            .UseTestBiometricLivenessKey()
            .UseSetting("ConnectionStrings:cadence", _appConnectionString)
            .ConfigureTestServices(services => services.AddDeclaredKernelErrorsCheck()));

        foreach (ModuleMigrationRegistration module in _kernelHost.Services.GetServices<ModuleMigrationRegistration>())
        {
            await module.MigrateAsync(_adminConnectionString, CancellationToken.None).ConfigureAwait(false);
            await ExecuteAsync(_adminConnectionString, module.GrantAppRoleSql(_appRole)).ConfigureAwait(false);
        }

        await MigrateAllProductAndCoreSchemasAsync(_adminConnectionString, _appRole, CancellationToken.None).ConfigureAwait(false);

        _platformHost = new WebApplicationFactory<Cadence.Platform.Host.Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development")
                .UseTestPlatformHostSettings(_appConnectionString)
                .UseTestGatewaySecret()
                .UseTestDemographicsKey()
                .UseTestRandomizationKey()
                .UseTestCgtBarcodeKey()
                .UseTestBiometricLivenessKey()
                .UseTestBeaconComprehensionKey();

            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["PlatformHost:EnableKernelPersistence"] = "false",
                    ["ConnectionStrings:cadence"] = _appConnectionString,
                    ["GATEWAY_SECRET"] = TestSecurityContext.GatewaySecret,
                    ["AUDIT_LOG_SECRET_KEY"] = TestSecurityContext.AuditLogSecretKey,
                    ["Security:GatewaySecret"] = TestSecurityContext.GatewaySecret,
                    ["Security:AuditLogSecretKey"] = TestSecurityContext.AuditLogSecretKey,
                    ["BEACON_EDGE_INTERNAL_KEY"] = TestSecurityContext.BeaconEdgeInternalKey,
                });
            });

            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IHostedService>();
                services.RemoveAll<ITenantCodeResolver>();
                services.AddCadencePostgresTenancy(_appConnectionString);
                services.Replace(ServiceDescriptor.Singleton<IGxPClinicalWriteLock, WritableClinicalWriteLock>());
                services.Replace(ServiceDescriptor.Singleton<IBeaconBiometricLivenessEvaluator>(new VerifiedLivenessEvaluator()));
                services.AddLogging(logging =>
                {
                    logging.AddFilter("Microsoft.EntityFrameworkCore", LogLevel.Warning);
                    logging.AddFilter("MassTransit", LogLevel.Warning);
                });
            });
        });

        // Trigger Platform.Host TestServer startup before wiring Beacon.Portal to its handler.
        _ = _platformHost.Server;

        // Boot physically isolated DB-free Cadence.Beacon.Portal on an ephemeral loopback port.
        _beaconPortalHost = new KestrelBeaconPortalFactory(_platformHost.Server);
        _beaconPortalHost.StartKestrel();

        _setup = new ServiceCollection()
            .AddSingleton<IClock>(SystemClock.Instance)
            .AddSingleton<ICurrentActor>(new FixedActor(Actor.Person(KernelHostJourneyFixture.SetupActor)))
            .AddSingleton<IAuthorizer>(new PermitArrangement())
            .AddSingleton<IKernelEventPublisher>(new NoSubscribers())
            .AddSingleton(typeof(ILogger<>), typeof(NullLogger<>))
            .AddKernelPersistence(_appConnectionString)
            .AddKernelCommandPipeline()
            .BuildServiceProvider();
    }

    public async ValueTask DisposeAsync()
    {
        if (_beaconPortalHost is not null)
        {
            await _beaconPortalHost.DisposeAsync().ConfigureAwait(false);
        }

        if (_platformHost is not null)
        {
            await _platformHost.DisposeAsync().ConfigureAwait(false);
        }

        if (_kernelHost is not null)
        {
            await _kernelHost.DisposeAsync().ConfigureAwait(false);
        }

        if (_setup is not null)
        {
            await _setup.DisposeAsync().ConfigureAwait(false);
        }

        if (_server is not null)
        {
            ClearPools(_appConnectionString);
            ClearPools(_adminConnectionString);

            await ExecuteAsync(_server.SuperuserConnectionString, $"DROP DATABASE IF EXISTS \"{_databaseName}\" WITH (FORCE)").ConfigureAwait(false);
            await ExecuteAsync(_server.SuperuserConnectionString, $"DROP ROLE IF EXISTS \"{_appRole}\"").ConfigureAwait(false);
            await _server.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Arranges part of a journey's world in PostgreSQL 18 as <see cref="KernelHostJourneyFixture.SetupActor"/>.</summary>
    public async Task<TResult> ArrangeAsync<TResult>(ICommand<TResult> command, CancellationToken ct)
    {
        await using AsyncServiceScope scope = (_setup ?? throw new InvalidOperationException(PostgresTestServer.SkipReason)).CreateAsyncScope();
        CommandResult<TResult> result = await scope.ServiceProvider.GetRequiredService<IKernelCommandSender>().SendAsync(command, cancellationToken: ct);
        result.IsSuccess.Should().BeTrue($"arranging {command.GetType().Name} must succeed: {result.Error?.Code} {result.Error?.Message}");
        return result.Value!;
    }

    /// <summary>
    /// Starts a staff-only <see cref="LiveStackSigningProxy"/> registering both <c>"kernel"</c> and
    /// <c>"platform-host"</c>. <c>Cadence.Beacon.Portal</c> is NEVER registered here.
    /// </summary>
    public Task<LiveStackSigningProxy> StartSigningProxyAsync(
        GatewayIdentity initialPersona,
        IReadOnlyDictionary<string, GatewayIdentity>? personas = null,
        string listenUrl = "http://127.0.0.1:0",
        CancellationToken ct = default)
    {
        var clients = new Dictionary<string, HttpClient>(StringComparer.Ordinal)
        {
            ["kernel"] = (_kernelHost ?? throw new InvalidOperationException(PostgresTestServer.SkipReason)).CreateClient(),
            ["platform-host"] = (_platformHost ?? throw new InvalidOperationException(PostgresTestServer.SkipReason)).CreateClient(),
        };

        return LiveStackSigningProxy.StartAsync(
            clients,
            initialPersona,
            personas: personas,
            listenUrl: listenUrl,
            cancellationToken: ct);
    }

    /// <summary>
    /// Seeds a participant in Beacon (consent templates v1.0 &amp; v2.0, step-up credential, and HMAC bearer token)
    /// and grants staff capabilities on <c>Platform.Host</c>.
    /// </summary>
    public async Task<SeededParticipantContext> SeedParticipantAsync(
        TenantId tenant,
        StudyId study,
        string participantDisplayName,
        string stepUpPassword,
        CancellationToken ct)
    {
        var platform = _platformHost ?? throw new InvalidOperationException(PostgresTestServer.SkipReason);
        var portal = _beaconPortalHost ?? throw new InvalidOperationException(PostgresTestServer.SkipReason);

        var tenantKey = new ClinicalTenantId(tenant.Value);
        var studyKey = new ClinicalStudyId(study.Value);
        var participantKey = ClinicalParticipantId.New();

        using (IServiceScope scope = platform.Services.CreateScope())
        {
            using IDisposable tenantBind = platform.Services.GetRequiredService<ITenantScope>().Bind(tenant.Value);
            using IDisposable actorBind = scope.ServiceProvider
                .GetRequiredService<IAuditActorScope>()
                .Begin("svc:live-e2e-seeder", "Seed Beacon consent templates and re-consent requirement for live E2E");
            IBeaconConsentService consentService = scope.ServiceProvider.GetRequiredService<IBeaconConsentService>();
            var staffCaller = new GxPCallerContext(
                JourneyStudy.Coordinator,
                tenantKey,
                new HashSet<string>(["crc", "sponsor_admin"], StringComparer.OrdinalIgnoreCase),
                new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
                new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
                IsParticipant: false,
                ParticipantSubject: null,
                DisplayName: "Seeded Coordinator");

            await consentService.PinTemplateAsync(
                staffCaller,
                tenantKey,
                studyKey,
                new ConsentTemplateSummary("ICF-MAIN", "v1.0", "en", "1.0", SeededTemplateDigest, 80, false, SystemClock.Instance.UtcNow, DefaultComprehensionAnswers),
                ct).ConfigureAwait(false);

            await consentService.PinTemplateAsync(
                staffCaller,
                tenantKey,
                studyKey,
                new ConsentTemplateSummary("ICF-MAIN", "v2.0", "en", "2.0", SeededTemplateDigest, 80, true, SystemClock.Instance.UtcNow, DefaultComprehensionAnswers),
                ct).ConfigureAwait(false);

            await consentService.RequireReconsentAsync(
                staffCaller,
                tenantKey,
                studyKey,
                participantKey,
                "ICF-MAIN",
                "v2.0",
                "Protocol amendment v2.0 requires participant re-consent",
                ct).ConfigureAwait(false);

            IGxPAuthorityStore? authorityStore = scope.ServiceProvider.GetService<IGxPAuthorityStore>();
            if (authorityStore is not null)
            {
                string[] staffActors = [JourneyStudy.DataManager, JourneyStudy.Coordinator, JourneyStudy.Monitor, JourneyStudy.Investigator, "designer.lead", "crc.site101", "cra.monitor", "dm.lead", "safety.officer", "auditor.lead"];
                string[] capabilities =
                [
                    "atlas.startup.read",
                    "atlas.startup.write",
                    "atlas.documents.read",
                    "atlas.documents.write",
                    "atlas.documents.sign_off",
                    "atlas.webhooks.etmf",
                    "beacon.subjects.read",
                    "beacon.subjects.write",
                    "beacon.subjects.pii.reveal",
                    "beacon.consent.write",
                    "blueprint.studies.read",
                    "blueprint.studies.write",
                    "folio.ecrf.read",
                    "folio.ecrf.write",
                    "assure.readiness.read",
                    "core.audit.verify",
                ];
                foreach (string actor in staffActors)
                {
                    foreach (string cap in capabilities)
                    {
                        authorityStore.Grant(tenantKey, actor, cap);
                    }
                }
            }
        }

        var credentialVerifier = (InMemoryParticipantCredentialVerifier)portal.KestrelServices.GetRequiredService<IParticipantCredentialVerifier>();
        credentialVerifier.RegisterCredential(
            new EdgeTenantId(tenantKey.Value),
            new EdgeParticipantId(participantKey.Value),
            stepUpPassword,
            participantDisplayName);

        var composite = (CompositeParticipantTokenValidator)portal.KestrelServices.GetRequiredService<IParticipantTokenValidator>();
        string bearerToken = composite.HmacValidator!.IssueParticipantToken(
            new EdgeTenantId(tenantKey.Value),
            new EdgeParticipantId(participantKey.Value),
            participantDisplayName,
            studyKey.ToString());

        return new SeededParticipantContext(
            tenantKey,
            studyKey,
            participantKey,
            participantDisplayName,
            stepUpPassword,
            bearerToken);
    }

    /// <summary>
    /// Enrolls a staff persona with a real <c>Person</c>, <c>TenantMembership</c>, and active <c>Grant</c>
    /// in PostgreSQL 18 so <c>/api/v1/kernel/entitlements</c> and study endpoints authorize the persona cleanly.
    /// </summary>
    public async Task EnrollStaffPersonaAsync(
        TenantId tenant,
        StudyId study,
        StudySiteId studySite,
        string subjectId,
        CancellationToken ct)
    {
        PersonId personId = DeriveTrialPersonId(subjectId);
        await ArrangeAsync(
            new RegisterPerson(tenant, personId, JourneyStudy.Key(), $"Enroll live E2E persona {subjectId}"),
            ct).ConfigureAwait(false);
        await ArrangeAsync(
            new RegisterTenantMembership(tenant, TenantMembershipId.New(), personId, JourneyStudy.Key(), $"Add tenant membership for {subjectId}"),
            ct).ConfigureAwait(false);

        DateTimeOffset from = SystemClock.Instance.UtcNow.AddHours(-2);
        await ArrangeAsync(
            new IssueGrant(tenant, GrantId.New(), Actor.Person(subjectId), "study.export", null, AuthorityScope.Tenant(), from, null, false, JourneyStudy.Key(), $"Grant tenant visibility for {subjectId}"),
            ct).ConfigureAwait(false);
        await ArrangeAsync(
            new IssueGrant(tenant, GrantId.New(), Actor.Person(subjectId), "collection.record", null, AuthorityScope.Study(study), from, null, false, JourneyStudy.Key(), $"Grant study access for {subjectId}"),
            ct).ConfigureAwait(false);
        await ArrangeAsync(
            new IssueGrant(tenant, GrantId.New(), Actor.Person(subjectId), "observation.query", null, AuthorityScope.StudySite(studySite), from, null, false, JourneyStudy.Key(), $"Grant site access for {subjectId}"),
            ct).ConfigureAwait(false);
    }

    private static PersonId DeriveTrialPersonId(string subject)
    {
        Span<byte> hash = stackalloc byte[32];
        System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes($"cadence-trial-onboarding:{subject.Trim()}:person:founder"),
            hash);
        Span<byte> bytes = hash[..16];
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x80);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return PersonId.FromGuid(new Guid(bytes, bigEndian: true));
    }

    /// <summary>Reads kernel audit rows for <paramref name="tenant"/> as database owner.</summary>
    public async Task<IReadOnlyList<KernelHostJourneyFixture.AuditRow>> KernelAuditAsync(TenantId tenant, CancellationToken ct)
    {
        var rows = new List<KernelHostJourneyFixture.AuditRow>();
        await using var connection = new NpgsqlConnection(_adminConnectionString);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand(
            "SELECT actor_id, action, aggregate_type, aggregate_id, reason_for_change FROM kernel.audit_entries WHERE tenant_id = @tenant ORDER BY sequence",
            connection);
        command.Parameters.AddWithValue("tenant", tenant.Value);
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            rows.Add(new KernelHostJourneyFixture.AuditRow(
                reader.GetString(0),
                reader.GetString(1),
                await reader.IsDBNullAsync(2, ct) ? null : reader.GetString(2),
                await reader.IsDBNullAsync(3, ct) ? null : reader.GetString(3),
                reader.GetString(4)));
        }

        return rows;
    }

    /// <summary>Counts durable GxP audit rows in a product schema's <c>audit_log_entries</c> table for <paramref name="tenant"/>.</summary>
    public async Task<long> CountProductAuditRowsAsync(string schema, TenantId tenant, CancellationToken ct)
    {
        if (!ProductAndCoreSchemas.Contains(schema, StringComparer.Ordinal))
        {
            throw new ArgumentOutOfRangeException(nameof(schema), $"Unknown product schema '{schema}'.");
        }

        await using var connection = new NpgsqlConnection(_adminConnectionString);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand(
            $"SELECT COUNT(*) FROM \"{schema}\".audit_log_entries WHERE tenant_id = @tenant",
            connection);
        command.Parameters.AddWithValue("tenant", tenant.Value);
        return Convert.ToInt64(await command.ExecuteScalarAsync(ct));
    }

    /// <summary>Reads durable GxP audit rows from <c>beacon.audit_log_entries</c> for <paramref name="tenant"/> as database owner.</summary>
    public Task<IReadOnlyList<BeaconAuditRow>> BeaconAuditAsync(TenantId tenant, CancellationToken ct)
        => ProductAuditAsync("beacon", tenant, ct);

    /// <summary>Reads durable GxP audit rows from <c>atlas.audit_log_entries</c> for <paramref name="tenant"/> as database owner.</summary>
    public Task<IReadOnlyList<BeaconAuditRow>> AtlasAuditAsync(TenantId tenant, CancellationToken ct)
        => ProductAuditAsync("atlas", tenant, ct);

    private async Task<IReadOnlyList<BeaconAuditRow>> ProductAuditAsync(string schema, TenantId tenant, CancellationToken ct)
    {
        if (!ProductAndCoreSchemas.Contains(schema, StringComparer.Ordinal))
        {
            throw new ArgumentOutOfRangeException(nameof(schema), $"Unknown product schema '{schema}'.");
        }

        var rows = new List<BeaconAuditRow>();
        await using var connection = new NpgsqlConnection(_adminConnectionString);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand(
            $"SELECT \"Id\", \"UserId\", \"Action\", \"EntityName\", \"EntityId\", \"ReasonForChange\" FROM \"{schema}\".audit_log_entries WHERE tenant_id = @tenant ORDER BY \"Timestamp\", \"Id\"",
            connection);
        command.Parameters.AddWithValue("tenant", tenant.Value);
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            rows.Add(new BeaconAuditRow(
                reader.GetGuid(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetString(5)));
        }

        return rows;
    }

    /// <summary>Structured audit entry read from <c>beacon.audit_log_entries</c>.</summary>
    public sealed record BeaconAuditRow(
        Guid Id,
        string UserId,
        string Action,
        string EntityName,
        string EntityId,
        string ReasonForChange);

    private static async Task MigrateAllProductAndCoreSchemasAsync(string adminConn, string appRole, CancellationToken ct)
    {
        foreach (string schema in ProductAndCoreSchemas)
        {
            await ExecuteAsync(adminConn, $"CREATE SCHEMA IF NOT EXISTS \"{schema}\"").ConfigureAwait(false);
        }

        await MigrateAsync(
            new CoreSignatureTokenDbContext(
                new DbContextOptionsBuilder<CoreSignatureTokenDbContext>()
                    .UseNpgsql(adminConn, n => n.MigrationsHistoryTable("__EFMigrationsHistory", CoreSignatureTokenDbContext.CoreSchemaName))
                    .Options),
            ct).ConfigureAwait(false);

        await MigrateAsync(
            new CoreAuditDbContext(
                new DbContextOptionsBuilder<CoreAuditDbContext>()
                    .UseNpgsql(adminConn, n => n.MigrationsHistoryTable(CoreAuditDbContext.MigrationsHistoryTableName, CoreAuditDbContext.CoreSchemaName))
                    .Options),
            ct).ConfigureAwait(false);

        await MigrateAsync(
            new CoreAuthorityDbContext(
                new DbContextOptionsBuilder<CoreAuthorityDbContext>()
                    .UseNpgsql(adminConn, n => n.MigrationsHistoryTable(CoreAuthorityDbContext.MigrationsHistoryTableName, CoreAuthorityDbContext.CoreSchemaName))
                    .Options),
            ct).ConfigureAwait(false);

        await MigrateAsync(
            new AllocateDbContext(
                new DbContextOptionsBuilder<AllocateDbContext>()
                    .UseNpgsql(adminConn, n => n.MigrationsHistoryTable("__EFMigrationsHistory", AllocateDbContext.AllocateSchemaName))
                    .Options),
            ct).ConfigureAwait(false);

        await MigrateAsync(
            new AssureDbContext(
                new DbContextOptionsBuilder<AssureDbContext>()
                    .UseNpgsql(adminConn, n => n.MigrationsHistoryTable("__EFMigrationsHistory", AssureDbContext.AssureSchemaName))
                    .Options),
            ct).ConfigureAwait(false);

        await MigrateAsync(
            new AtlasDbContext(
                new DbContextOptionsBuilder<AtlasDbContext>()
                    .UseNpgsql(adminConn, n => n.MigrationsHistoryTable("__EFMigrationsHistory", AtlasDbContext.AtlasSchemaName))
                    .Options),
            ct).ConfigureAwait(false);

        await MigrateAsync(
            new BeaconDbContext(
                new DbContextOptionsBuilder<BeaconDbContext>()
                    .UseNpgsql(adminConn, n => n.MigrationsHistoryTable("__EFMigrationsHistory", BeaconDbContext.BeaconSchemaName))
                    .Options),
            ct).ConfigureAwait(false);

        await MigrateAsync(
            new BlueprintDbContext(
                new DbContextOptionsBuilder<BlueprintDbContext>()
                    .UseNpgsql(adminConn, n => n.MigrationsHistoryTable("__EFMigrationsHistory", BlueprintDbContext.BlueprintSchemaName))
                    .Options),
            ct).ConfigureAwait(false);

        await MigrateAsync(
            new FolioDbContext(
                new DbContextOptionsBuilder<FolioDbContext>()
                    .UseNpgsql(adminConn, n => n.MigrationsHistoryTable("__EFMigrationsHistory", FolioDbContext.FolioSchemaName))
                    .Options),
            ct).ConfigureAwait(false);

        await MigrateAsync(
            new LensDbContext(
                new DbContextOptionsBuilder<LensDbContext>()
                    .UseNpgsql(adminConn, n => n.MigrationsHistoryTable("__EFMigrationsHistory", LensDbContext.LensSchemaName))
                    .Options),
            ct).ConfigureAwait(false);

        await MigrateAsync(
            new VigilDbContext(
                new DbContextOptionsBuilder<VigilDbContext>()
                    .UseNpgsql(adminConn, n => n.MigrationsHistoryTable("__EFMigrationsHistory", VigilDbContext.VigilSchemaName))
                    .Options),
            ct).ConfigureAwait(false);

        foreach (string schema in ProductAndCoreSchemas)
        {
            await ExecuteAsync(
                adminConn,
                $"""
                GRANT USAGE ON SCHEMA "{schema}" TO "{appRole}";
                GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA "{schema}" TO "{appRole}";
                GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA "{schema}" TO "{appRole}";
                """).ConfigureAwait(false);
        }
    }

    private static async Task MigrateAsync(DbContext db, CancellationToken ct)
    {
        await using (db)
        {
            await db.Database.MigrateAsync(ct).ConfigureAwait(false);
        }
    }

    private static void ClearPools(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        using var root = new NpgsqlConnection(connectionString);
        NpgsqlConnection.ClearPool(root);
        foreach (string schema in ProductAndCoreSchemas)
        {
            using var scoped = new NpgsqlConnection(CadenceDatabaseExtensions.WithModuleSchema(connectionString, schema));
            NpgsqlConnection.ClearPool(scoped);
        }
    }

    private static Task ExecuteAsync(string connectionString, string sql) =>
        PostgresTestServer.ExecuteAdminDdlAsync(connectionString, sql);

    /// <summary>Seeded participant credentials and bearer token for isolated <c>Beacon.Portal</c> flows.</summary>
    public sealed record SeededParticipantContext(
        ClinicalTenantId TenantKey,
        ClinicalStudyId StudyKey,
        ClinicalParticipantId ParticipantKey,
        string DisplayName,
        string StepUpPassword,
        string BearerToken);

    private sealed class KestrelBeaconPortalFactory(TestServer platformServer) : WebApplicationFactory<BeaconPortalEntryPoint>
    {
        private IHost? _kestrelHost;

        public Uri BaseUri { get; private set; } = new("http://127.0.0.1");

        public IServiceProvider KestrelServices => _kestrelHost?.Services
            ?? throw new InvalidOperationException("Kestrel Beacon.Portal host has not been started.");

        public void StartKestrel()
        {
            _ = Services;
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development")
                .UseTestBeaconPortalKeys()
                .ConfigureTestServices(services =>
                {
                    services.AddHttpClient<BeaconInternalParticipantClient>()
                        .ConfigurePrimaryHttpMessageHandler(() => platformServer.CreateHandler());
                    services.AddHttpClient(MediatedSigTokenUseStore.HttpClientName)
                        .ConfigurePrimaryHttpMessageHandler(() => platformServer.CreateHandler());
                });
        }

        protected override IHost CreateHost(IHostBuilder builder)
        {
            // Keep a lightweight TestServer host for WebApplicationFactory internals, and start a real Kestrel
            // loopback listener for the isolated Beacon.Portal perimeter so Vite preview proxies over real TCP.
            IHost testHost = builder.Build();

            builder.ConfigureWebHost(webHostBuilder =>
            {
                webHostBuilder.UseKestrel(options => options.Listen(IPAddress.Loopback, 0));
            });

            _kestrelHost = builder.Build();
            _kestrelHost.Start();

            IServer server = _kestrelHost.Services.GetRequiredService<IServer>();
            IServerAddressesFeature? addresses = server.Features.Get<IServerAddressesFeature>();
            string? bound = addresses?.Addresses.FirstOrDefault();
            if (string.IsNullOrWhiteSpace(bound))
            {
                throw new InvalidOperationException("Kestrel Beacon.Portal listener did not bind a loopback address.");
            }

            BaseUri = new Uri(bound, UriKind.Absolute);
            testHost.Start();
            return testHost;
        }

        public override async ValueTask DisposeAsync()
        {
            if (_kestrelHost is not null)
            {
                await _kestrelHost.StopAsync().ConfigureAwait(false);
                _kestrelHost.Dispose();
                _kestrelHost = null;
            }

            await base.DisposeAsync().ConfigureAwait(false);
        }
    }

    private sealed class WritableClinicalWriteLock : IGxPClinicalWriteLock
    {
        public Task<bool> IsWritableAsync(
            string studyCode,
            string? siteCode,
            string? subjectCode,
            CancellationToken cancellationToken) =>
            Task.FromResult(true);
    }

    private sealed class VerifiedLivenessEvaluator : IBeaconBiometricLivenessEvaluator
    {
        public Task<BeaconBiometricLivenessVerdict> EvaluateAsync(
            BeaconBiometricLivenessCheck check,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new BeaconBiometricLivenessVerdict(
                BeaconBiometricLivenessVerdictStatus.Verified,
                0.98m,
                null));
    }

    private sealed class FixedActor(Actor actor) : ICurrentActor
    {
        public Actor? Actor { get; } = actor;
    }

    private sealed class PermitArrangement : IAuthorizer
    {
        public ValueTask<AuthorizationDecision> AuthorizeAsync(Actor actor, ICommand command, CancellationToken cancellationToken) =>
            ValueTask.FromResult(AuthorizationDecision.Permit("Arranging the multi-host live-stack E2E study"));
    }

    private sealed class NoSubscribers : IKernelEventPublisher
    {
        public Task PublishAsync(EventEnvelope envelope, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
