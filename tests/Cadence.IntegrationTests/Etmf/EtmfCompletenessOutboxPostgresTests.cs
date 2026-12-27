using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Etmf.Domain;
using Cadence.Apps.Etmf.Infrastructure.Persistence;
using Cadence.Apps.Etmf.Services;
using Cadence.Apps.Etmf.Workers;
using Cadence.Database.Audit;
using Cadence.Database.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;
using Cadence.Testing.Time;
using Cadence.TestSupport.Database;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;

using Npgsql;

using Xunit;

namespace Cadence.IntegrationTests.Etmf;

/// <summary>
/// Proves that the eTMF completeness outbox recovers on PostgreSQL when the service connects as <c>cadence_app</c>
/// (<c>NOSUPERUSER NOBYPASSRLS</c>), and that a queued row has one consumer at a time (CAD-3291).
/// </summary>
[Trait("Category", "Integration")]
public sealed class EtmfCompletenessOutboxPostgresTests(ThrowawayPostgresDatabase database)
    : IClassFixture<ThrowawayPostgresDatabase>, IAsyncLifetime
{
    private const string TenantA = "tenant-etmf-outbox-a";
    private const string TenantB = "tenant-etmf-outbox-b";
    private const string SiteCode = "SITE-01";
    private static readonly DateTimeOffset Start = new(2026, 12, 27, 9, 0, 0, TimeSpan.Zero);

    /// <summary>Comfortably longer than any lease the dispatcher takes.</summary>
    private static readonly TimeSpan PastAnyLease = TimeSpan.FromMinutes(10);

    private readonly FakeClock _clock = new(Start);
    private readonly AtlasStub _atlas = new();
    private AppRoleEtmfHost? _host;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private AppRoleEtmfHost Host => _host ?? throw new InvalidOperationException("The host starts with the database.");

    public async ValueTask InitializeAsync()
    {
        if (database.ConnectionString is not { } ownerConnectionString)
        {
            return;
        }

        // The owner role migrates the schema; the service under test never runs with that role's privileges.
        await using (var migrator = new AppRoleEtmfHost(ownerConnectionString, migrate: true, _clock, _atlas))
        {
            _ = migrator.Services;
        }

        await ExecuteAsAdminAsync(StandaloneTenantIsolationSql.GrantAppRoleSql(EtmfDbContextFactory.Schema, "cadence_app"));
        foreach (string tenant in new[] { TenantA, TenantB })
        {
            await ExecuteAsAdminAsync(
                $"""
                INSERT INTO "kernel"."tenants" (id, code, name, is_active)
                VALUES ('{Guid.NewGuid():D}', '{tenant}', '{tenant}', true)
                ON CONFLICT (code) DO NOTHING;
                """);
        }

        await ExecuteAsAdminAsync("DELETE FROM etmf.transactional_outbox;");

        string appRoleConnectionString = new NpgsqlConnectionStringBuilder(database.AdminDatabaseConnectionString)
        {
            Username = "cadence_app",
            Password = "cadence_app", // pragma: allowlist secret
        }.ConnectionString;
        _host = new AppRoleEtmfHost(appRoleConnectionString, migrate: false, _clock, _atlas);
    }

    public async ValueTask DisposeAsync()
    {
        if (_host is not null)
        {
            await _host.DisposeAsync();
        }
    }

    [Fact]
    [GxPRequirement("PRD-EVT-001")]
    [GxPRequirement("PRD-CRF-013")]
    public async Task BackgroundDispatcher_AsRestrictedAppRole_DeliversEveryTenantsRows_FromThatTenantsDocumentsOnly()
    {
        database.SkipIfUnavailable();

        // Both tenants use the same study and site codes; only tenant A has an approved document there.
        const string study = "STUDY-ISOLATION";
        await SeedApprovedDocumentAsync(TenantA, study);
        Guid rowA = await EnqueueAsync(TenantA, study);
        Guid rowB = await EnqueueAsync(TenantB, study);

        var dispatcher = new EtmfCompletenessOutboxDispatcher(
            Host.Services.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<EtmfCompletenessOutboxDispatcher>.Instance);
        await dispatcher.StartAsync(Ct);
        try
        {
            for (int i = 0; i < 100 && (await ReadRowAsync(rowA)).DispatchedAt is null | (await ReadRowAsync(rowB)).DispatchedAt is null; i++)
            {
                await Task.Delay(50, Ct);
            }
        }
        finally
        {
            await dispatcher.StopAsync(Ct);
        }

        (await ReadRowAsync(rowA)).DispatchedAt.Should().NotBeNull("row-level security must not hide queued rows from their own dispatcher");
        (await ReadRowAsync(rowB)).DispatchedAt.Should().NotBeNull("every tenant's queue must drain");
        _atlas.Requests.Should().HaveCount(2);
        _atlas.Requests.Single(r => r.Tenant == TenantA).IsComplete.Should().BeTrue();
        _atlas.Requests.Single(r => r.Tenant == TenantB).IsComplete.Should().BeFalse("tenant A's approved document must not count for tenant B");
    }

    [Fact]
    [GxPRequirement("PRD-EVT-001")]
    public async Task TwoWorkers_CompetingForTheSameRow_DeliverItOnce()
    {
        database.SkipIfUnavailable();

        Guid row = await EnqueueAsync(TenantA, "STUDY-COMPETE");
        Gate gate = _atlas.HoldNextRequest();

        Task<int> first = DispatchAsync(TenantA, Ct);
        await gate.Reached.WaitAsync(TimeSpan.FromSeconds(30), Ct);
        int second = await DispatchAsync(TenantA, Ct);
        gate.Release();

        second.Should().Be(0, "the row is leased to the first worker");
        (await first).Should().Be(1);
        _atlas.Requests.Should().ContainSingle();
        (await ReadRowAsync(row)).DispatchedAt.Should().NotBeNull();
    }

    [Fact]
    [GxPRequirement("PRD-EVT-001")]
    public async Task ManyWorkers_RacingOverManyRows_DeliverEachRowOnce()
    {
        database.SkipIfUnavailable();

        const int rows = 20;
        for (int i = 0; i < rows; i++)
        {
            await EnqueueAsync(TenantA, $"STUDY-RACE-{i:D2}");
        }

        int[] delivered = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Task.Run(() => DispatchAsync(TenantA, Ct), Ct)));

        delivered.Sum().Should().Be(rows);
        _atlas.Requests.Select(r => r.Study).Should().OnlyHaveUniqueItems().And.HaveCount(rows);
    }

    [Fact]
    [GxPRequirement("PRD-EVT-001")]
    public async Task WhileOneDeliveryIsInFlight_AnotherWorkerSkipsThatStudy_ButNotOtherStudies()
    {
        database.SkipIfUnavailable();

        // A slow delivery evaluated before a later change must not land after that change's own delivery,
        // or Atlas would keep the older completeness result for the site activation gate.
        await EnqueueAsync(TenantA, "STUDY-SERIAL");
        Gate gate = _atlas.HoldNextRequest();
        Task<int> first = DispatchAsync(TenantA, Ct);
        await gate.Reached.WaitAsync(TimeSpan.FromSeconds(30), Ct);

        Guid laterSameStudy = await EnqueueAsync(TenantA, "STUDY-SERIAL");
        Guid otherStudy = await EnqueueAsync(TenantA, "STUDY-PARALLEL");
        (await DispatchAsync(TenantA, Ct)).Should().Be(1);
        (await ReadRowAsync(otherStudy)).DispatchedAt.Should().NotBeNull();
        (await ReadRowAsync(laterSameStudy)).DispatchedAt.Should().BeNull("another delivery for the study is still in flight");

        gate.Release();
        (await first).Should().Be(2, "the first worker goes on to the row that waited for it");
        (await ReadRowAsync(laterSameStudy)).DispatchedAt.Should().NotBeNull();
    }

    [Fact]
    [GxPRequirement("PRD-EVT-001")]
    public async Task WorkerThatDiesMidDelivery_LeavesTheRowLeased_AndAnotherWorkerDeliversItAfterExpiry()
    {
        database.SkipIfUnavailable();

        Guid row = await EnqueueAsync(TenantA, "STUDY-CRASH");
        Gate gate = _atlas.HoldNextRequest();
        using (var crash = CancellationTokenSource.CreateLinkedTokenSource(Ct))
        {
            Task<int> dying = DispatchAsync(TenantA, crash.Token);
            await gate.Reached.WaitAsync(TimeSpan.FromSeconds(30), Ct);
            await crash.CancelAsync();
            await FluentActions.Awaiting(() => dying).Should().ThrowAsync<OperationCanceledException>();
        }

        (await DispatchAsync(TenantA, Ct)).Should().Be(0, "the dead worker's lease has not expired yet");
        OutboxRow leased = await ReadRowAsync(row);
        leased.DispatchedAt.Should().BeNull();
        leased.Attempts.Should().Be(1, "an attempt that ends in a crash still counts, so a crashing row cannot loop forever");

        _clock.Advance(PastAnyLease);
        (await DispatchAsync(TenantA, Ct)).Should().Be(1);
        OutboxRow recovered = await ReadRowAsync(row);
        recovered.DispatchedAt.Should().Be(_clock.UtcNow);
        recovered.Attempts.Should().Be(2);
        recovered.LastError.Should().BeNull();
    }

    [Fact]
    [GxPRequirement("PRD-EVT-001")]
    public async Task WorkerThatOutlivesItsLease_CannotOverwriteTheNextWorkersOutcome()
    {
        database.SkipIfUnavailable();

        Guid row = await EnqueueAsync(TenantA, "STUDY-FENCE");
        Gate gate = _atlas.HoldNextRequest(HttpStatusCode.ServiceUnavailable);
        Task<int> stalled = DispatchAsync(TenantA, Ct);
        await gate.Reached.WaitAsync(TimeSpan.FromSeconds(30), Ct);

        _clock.Advance(PastAnyLease);
        (await DispatchAsync(TenantA, Ct)).Should().Be(1);
        OutboxRow delivered = await ReadRowAsync(row);

        gate.Release();
        (await stalled).Should().Be(0);
        (await ReadRowAsync(row)).Should().Be(delivered, "the stalled worker no longer holds the lease");
    }

    [Fact]
    [GxPRequirement("PRD-EVT-001")]
    public async Task HalfHourAtlasOutage_DoesNotExhaustTheRow_AndDeliveryResumesAfterwards()
    {
        database.SkipIfUnavailable();

        Guid row = await EnqueueAsync(TenantA, "STUDY-OUTAGE");
        _atlas.StatusCode = HttpStatusCode.ServiceUnavailable;
        for (TimeSpan elapsed = TimeSpan.Zero; elapsed < TimeSpan.FromMinutes(30); elapsed += TimeSpan.FromSeconds(5))
        {
            await DispatchAsync(TenantA, Ct);
            _clock.Advance(TimeSpan.FromSeconds(5));
        }

        OutboxRow waiting = await ReadRowAsync(row);
        waiting.DispatchedAt.Should().BeNull();
        waiting.LastError.Should().Contain("503");
        waiting.Attempts.Should().BeLessThan(HttpEtmfCompletenessWebhookPublisher.MaxDeliveryAttempts, "retries back off instead of using every attempt in the first half minute");

        _atlas.StatusCode = HttpStatusCode.OK;
        _clock.Advance(TimeSpan.FromMinutes(15));
        (await DispatchAsync(TenantA, Ct)).Should().Be(1);
        (await ReadRowAsync(row)).DispatchedAt.Should().NotBeNull();
    }

    [Fact]
    [GxPRequirement("PRD-EVT-001")]
    public async Task ConflictFromAtlas_IsRetried_NotDeadLettered()
    {
        database.SkipIfUnavailable();

        Guid row = await EnqueueAsync(TenantA, "STUDY-CONFLICT");
        _atlas.StatusCode = HttpStatusCode.Conflict;
        (await DispatchAsync(TenantA, Ct)).Should().Be(0);
        (await ReadRowAsync(row)).LastError.Should().NotStartWith("DEAD_LETTER");

        _atlas.StatusCode = HttpStatusCode.OK;
        _clock.Advance(PastAnyLease);
        (await DispatchAsync(TenantA, Ct)).Should().Be(1);
    }

    [Fact]
    [GxPRequirement("PRD-CRF-013")]
    public async Task PendingTenantDirectory_ListsOnlyTenantsWithLiveRows_AndOpensNoRowsToTheAppRole()
    {
        database.SkipIfUnavailable();

        Guid live = await EnqueueAsync(TenantA, "STUDY-DIRECTORY");
        Guid exhausted = await EnqueueAsync(TenantB, "STUDY-DIRECTORY");
        await SetAttemptsAsync(live, HttpEtmfCompletenessWebhookPublisher.MaxDeliveryAttempts - 1);
        await SetAttemptsAsync(exhausted, HttpEtmfCompletenessWebhookPublisher.MaxDeliveryAttempts);

        await using var connection = new NpgsqlConnection(Host.ConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT ARRAY(SELECT etmf.pending_completeness_tenant_ids());
            SELECT pg_catalog.set_config('cadence.pending_work_directory', 'on', false);
            SELECT COUNT(*) FROM etmf.transactional_outbox;
            """;
        await using var reader = await command.ExecuteReaderAsync(Ct);
        await reader.ReadAsync(Ct);
        (await reader.GetFieldValueAsync<Guid[]>(0, Ct)).Should().Equal(await ReadTenantIdAsync(TenantA));
        await reader.NextResultAsync(Ct);
        await reader.NextResultAsync(Ct);
        await reader.ReadAsync(Ct);
        reader.GetInt64(0).Should().Be(0, "the restricted role must not read queued rows by setting the directory flag itself");
    }

    private async Task<int> DispatchAsync(string tenant, CancellationToken ct)
    {
        await using var scope = Host.Services.CreateAsyncScope();
        using var bound = scope.ServiceProvider.GetRequiredService<ITenantScope>().Bind(tenant);
        return await scope.ServiceProvider.GetRequiredService<IEtmfCompletenessWebhookPublisher>()
            .DispatchPendingOutboxMessagesAsync(scope.ServiceProvider.GetRequiredService<EtmfDbContext>(), ct);
    }

    private async Task<Guid> EnqueueAsync(string tenant, string study)
    {
        await using var scope = Host.Services.CreateAsyncScope();
        using var bound = scope.ServiceProvider.GetRequiredService<ITenantScope>().Bind(tenant);
        var db = scope.ServiceProvider.GetRequiredService<EtmfDbContext>();
        scope.ServiceProvider.GetRequiredService<IEtmfCompletenessWebhookPublisher>()
            .EnqueueSiteActivationCompleteness(db, study, SiteCode, tenant, "Seed queued completeness update");
        Guid id = db.TransactionalOutbox.Local.Single().Id;
        await db.SaveChangesAsync(Ct);
        return id;
    }

    private async Task SeedApprovedDocumentAsync(string tenant, string study)
    {
        await using var scope = Host.Services.CreateAsyncScope();
        using var bound = scope.ServiceProvider.GetRequiredService<ITenantScope>().Bind(tenant);
        using var actor = scope.ServiceProvider.GetRequiredService<IAuditActorScope>().Begin("svc:etmf-seed", "Seed approved document");
        var db = scope.ServiceProvider.GetRequiredService<EtmfDbContext>();
        db.TmfDocuments.Add(TmfDocument.CreateApproved(
            id: Guid.NewGuid().ToString("N"),
            studyId: study,
            filename: "FDA_Form_1572.pdf",
            createdBy: "svc:etmf-seed",
            createdAt: _clock.UtcNow.UtcDateTime,
            reasonForChange: "Seed approved document",
            siteId: SiteCode,
            zone: 5,
            section: "05.02",
            artifactCode: "05.02.01",
            artifactType: "FDA Form 1572",
            content: "Approved content",
            mimeType: "application/pdf",
            protocolVersionIndex: 1));
        await db.SaveChangesAsync(Ct);
    }

    private async Task<OutboxRow> ReadRowAsync(Guid id)
    {
        await using var connection = new NpgsqlConnection(database.AdminDatabaseConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = connection.CreateCommand();
        command.CommandText = """SELECT "Attempts", "DispatchedAt", "LastError" FROM etmf.transactional_outbox WHERE "Id" = @id""";
        command.Parameters.AddWithValue("id", id);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        (await reader.ReadAsync(Ct)).Should().BeTrue();
        return new OutboxRow(
            reader.GetInt32(0),
            await reader.IsDBNullAsync(1, Ct) ? null : await reader.GetFieldValueAsync<DateTimeOffset>(1, Ct),
            await reader.IsDBNullAsync(2, Ct) ? null : reader.GetString(2));
    }

    private async Task<Guid> ReadTenantIdAsync(string code)
    {
        await using var connection = new NpgsqlConnection(database.AdminDatabaseConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = connection.CreateCommand();
        command.CommandText = """SELECT id FROM "kernel"."tenants" WHERE code = @code""";
        command.Parameters.AddWithValue("code", code);
        return (Guid)(await command.ExecuteScalarAsync(Ct))!;
    }

    private Task SetAttemptsAsync(Guid id, int attempts) => ExecuteAsAdminAsync(
        $"""UPDATE etmf.transactional_outbox SET "Attempts" = {attempts} WHERE "Id" = '{id:D}';""");

    private async Task ExecuteAsAdminAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(database.AdminDatabaseConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(Ct);
    }

    private sealed record OutboxRow(int Attempts, DateTimeOffset? DispatchedAt, string? LastError);

    private sealed record AtlasRequest(string? Tenant, string Study, bool IsComplete);

    /// <summary>One request held at the stub until the test releases it.</summary>
    private sealed class Gate(HttpStatusCode statusCode)
    {
        private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Reached => _reached.Task;

        public void Release() => _released.TrySetResult();

        public async Task<HttpStatusCode> PassAsync(CancellationToken ct)
        {
            _reached.TrySetResult();
            await _released.Task.WaitAsync(ct);
            return statusCode;
        }
    }

    /// <summary>Stands in for the Atlas webhook endpoint and records what reached it.</summary>
    private sealed class AtlasStub
    {
        private Gate? _nextGate;

        public ConcurrentQueue<AtlasRequest> Requests { get; } = new();

        public HttpStatusCode StatusCode { get; set; } = HttpStatusCode.OK;

        public Gate HoldNextRequest(HttpStatusCode statusCode = HttpStatusCode.OK)
        {
            var gate = new Gate(statusCode);
            _nextGate = gate;
            return gate;
        }

        public async Task<HttpResponseMessage> RespondAsync(HttpRequestMessage request, CancellationToken ct)
        {
            using JsonDocument body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            Requests.Enqueue(new AtlasRequest(
                request.Headers.TryGetValues(GatewayHeaders.TenantId, out IEnumerable<string>? tenant) ? tenant.Single() : null,
                body.RootElement.GetProperty("study_id").GetString()!,
                body.RootElement.GetProperty("is_complete").GetBoolean()));
            HttpStatusCode status = Interlocked.Exchange(ref _nextGate, null) is { } gate
                ? await gate.PassAsync(ct)
                : StatusCode;
            return new HttpResponseMessage(status);
        }
    }

    private sealed class AtlasStubHandler(AtlasStub atlas) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            atlas.RespondAsync(request, cancellationToken);
    }

    /// <summary>The real eTMF composition root on PostgreSQL, with its background workers left to the test.</summary>
    private sealed class AppRoleEtmfHost(string connectionString, bool migrate, IClock clock, AtlasStub atlas)
        : WebApplicationFactory<Cadence.Apps.Etmf.Program>
    {
        public string ConnectionString { get; } = connectionString;

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseTestGatewaySecret().UseTestStorage();
            builder.UseSetting("ConnectionStrings:cadence", ConnectionString);
            builder.UseSetting("Database:MigrateOnStartup", migrate ? "true" : "false");
            builder.ConfigureTestServices(services =>
            {
                if (!migrate)
                {
                    services.RemoveBackgroundHostedServices();
                }

                services.RemoveAll<IClock>();
                services.AddSingleton(clock);
                services.AddHttpClient<IEtmfCompletenessWebhookPublisher, HttpEtmfCompletenessWebhookPublisher>(client =>
                    client.BaseAddress = new UriBuilder(Uri.UriSchemeHttp, "localhost").Uri)
                    .ConfigurePrimaryHttpMessageHandler(() => new AtlasStubHandler(atlas));
            });
        }
    }
}
