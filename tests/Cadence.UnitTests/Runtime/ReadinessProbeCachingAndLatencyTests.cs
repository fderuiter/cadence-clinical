using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Kernel;
using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Persistence.Runtime;
using Cadence.Kernel.References;
using Cadence.Kernel.Runtime;
using Cadence.Kernel.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;
using Cadence.Security.Authentication;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;
using Cadence.Testing.Time;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Npgsql;

using Xunit;

namespace Cadence.UnitTests.Runtime;

/// <summary>
/// Verifies short-TTL single-flight caching, bounded outage timeouts, latch preservation, and gate-on request
/// latency for <see cref="KernelDatabaseReadinessDependency"/> across both <c>Cadence.Kernel.Host</c> and
/// <c>Cadence.Platform.Host</c> (<c>CORE-FEAT-750</c>).
/// </summary>
public sealed class ReadinessProbeCachingAndLatencyTests
{
    private readonly ITestOutputHelper _output;

    /// <summary>Initializes the test suite with xUnit output for latency measurements.</summary>
    public ReadinessProbeCachingAndLatencyTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public async Task KernelDatabaseReadinessDependency_CoalescesConcurrentCallers_CachesHealthyAndFailureWithinTtl_AndInvalidates()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var clock = new FakeClock();
        int probeExecutions = 0;
        bool healthy = true;

        var dependency = new KernelDatabaseReadinessDependency(
            async (checkedAt, token) =>
            {
                Interlocked.Increment(ref probeExecutions);
                await Task.Delay(TimeSpan.FromMilliseconds(35), token).ConfigureAwait(false);
                return new DependencyProbeResult(
                    KernelDatabaseReadinessDependency.DependencyName,
                    IsHealthy: healthy,
                    Reason: healthy ? "PostgreSQL healthy." : "PostgreSQL unreachable.",
                    CheckedAtUtc: checkedAt);
            },
            clock,
            cacheTtl: TimeSpan.FromSeconds(5),
            probeTimeout: TimeSpan.FromSeconds(2));

        // 1. 20 concurrent callers on cold cache coalesce into a single underlying probe.
        DependencyProbeResult[] burst = await Task.WhenAll(
            Enumerable.Range(0, 20).Select(_ => dependency.ProbeAsync(ct)));
        burst.Should().OnlyContain(r => r.IsHealthy);
        Volatile.Read(ref probeExecutions).Should().Be(1);

        // 2. 50 sequential calls within TTL hit the lock-free cache with zero additional probes.
        clock.Advance(TimeSpan.FromSeconds(2));
        for (int i = 0; i < 50; i++)
        {
            (await dependency.ProbeAsync(ct)).IsHealthy.Should().BeTrue();
        }

        Volatile.Read(ref probeExecutions).Should().Be(1);

        // 3. After TTL expires during an outage, 20 concurrent callers coalesce into 1 failed probe
        //    and 50 subsequent calls within TTL return the cached failure immediately.
        healthy = false;
        clock.Advance(TimeSpan.FromSeconds(4));
        DependencyProbeResult[] outageBurst = await Task.WhenAll(
            Enumerable.Range(0, 20).Select(_ => dependency.ProbeAsync(ct)));
        outageBurst.Should().OnlyContain(r => !r.IsHealthy);
        Volatile.Read(ref probeExecutions).Should().Be(2);

        for (int i = 0; i < 50; i++)
        {
            (await dependency.ProbeAsync(ct)).IsHealthy.Should().BeFalse();
        }

        Volatile.Read(ref probeExecutions).Should().Be(2);

        // 4. InvalidateCache forces a fresh probe immediately even within TTL.
        healthy = true;
        dependency.InvalidateCache();
        (await dependency.ProbeAsync(ct)).IsHealthy.Should().BeTrue();
        Volatile.Read(ref probeExecutions).Should().Be(3);
    }

    [Fact]
    public async Task KernelDatabaseReadinessDependency_EnforcesBoundedProbeTimeout_AndCachesTimeoutFailure()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var clock = new FakeClock();
        int probeExecutions = 0;

        var dependency = new KernelDatabaseReadinessDependency(
            async (_, token) =>
            {
                Interlocked.Increment(ref probeExecutions);
                await Task.Delay(TimeSpan.FromSeconds(30), token).ConfigureAwait(false);
                return new DependencyProbeResult(
                    KernelDatabaseReadinessDependency.DependencyName,
                    IsHealthy: true,
                    Reason: "Unreachable.",
                    CheckedAtUtc: clock.UtcNow);
            },
            clock,
            cacheTtl: TimeSpan.FromSeconds(5),
            probeTimeout: TimeSpan.FromMilliseconds(80));

        var sw = Stopwatch.StartNew();
        DependencyProbeResult first = await dependency.ProbeAsync(ct);
        sw.Stop();
        _output.WriteLine($"Bounded probe timeout returned unhealthy in {sw.Elapsed.TotalMilliseconds:F2} ms (configured bound: 80 ms)");

        first.IsHealthy.Should().BeFalse();
        first.Reason.Should().Contain("timed out");
        Volatile.Read(ref probeExecutions).Should().Be(1);

        // Subsequent call during outage returns cached failure immediately without waiting again.
        var cachedSw = Stopwatch.StartNew();
        DependencyProbeResult second = await dependency.ProbeAsync(ct);
        cachedSw.Stop();
        _output.WriteLine($"Cached outage probe returned in {cachedSw.Elapsed.TotalMilliseconds:F2} ms (db probes={Volatile.Read(ref probeExecutions)})");

        second.IsHealthy.Should().BeFalse();
        second.CheckedAtUtc.Should().Be(first.CheckedAtUtc);
        Volatile.Read(ref probeExecutions).Should().Be(1);

        // Connection-string helper clamps default 15s/30s timeouts to the configured probe bound.
        string bounded = KernelDatabaseReadinessDependency.ApplyBoundedTimeouts(
            "Host=localhost;Database=cadence;Username=cadence;Timeout=15;Command Timeout=30",
            TimeSpan.FromSeconds(2));
        var parsed = new NpgsqlConnectionStringBuilder(bounded);
        parsed.Timeout.Should().Be(2);
        parsed.CommandTimeout.Should().Be(2);
    }

    [Fact]
    public async Task KernelHost_WithAdmissionGateOn_CachesDbProbe_MaintainsLowLatency_AndPreservesWriteLatch()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var clock = new FakeClock();
        var tenantId = TenantId.New();
        var tenantDirectory = new StaticTenantDirectory(tenantId.Value.ToString("D"), tenantId);
        var authorityStore = new StaticAuthorityStore();
        var latchStore = new InMemoryOperationFamilyRequalificationLatchStore(clock);
        var incidentLog = new RecordingIncidentLog();
        const string adminSub = "latency-admin-01";
        authorityStore.AddGrant(IssueGrant(tenantId, Actor.Person(adminSub), "core.operations.manage", clock.UtcNow));

        int probeExecutions = 0;
        bool dbHealthy = true;
        TimeSpan simulatedDbProbeDelay = TimeSpan.FromMilliseconds(35);

        var dbDependency = new KernelDatabaseReadinessDependency(
            async (checkedAt, token) =>
            {
                Interlocked.Increment(ref probeExecutions);
                await Task.Delay(simulatedDbProbeDelay, token).ConfigureAwait(false);
                return new DependencyProbeResult(
                    KernelDatabaseReadinessDependency.DependencyName,
                    IsHealthy: dbHealthy,
                    Reason: dbHealthy ? "PostgreSQL healthy." : "PostgreSQL connection refused.",
                    CheckedAtUtc: checkedAt);
            },
            clock,
            cacheTtl: TimeSpan.FromSeconds(5),
            probeTimeout: TimeSpan.FromSeconds(2));

        await using WebApplicationFactory<Cadence.Kernel.Host.Program> factory =
            new WebApplicationFactory<Cadence.Kernel.Host.Program>()
                .WithWebHostBuilder(builder => builder
                    .UseTestGatewaySecret()
                    .UseTestBiometricLivenessKey()
                    .UseTestPostgresConnectionString()
                    .ConfigureServices(services =>
                    {
                        services.RemoveAll<IClock>();
                        services.AddSingleton<IClock>(clock);
                        services.RemoveAll<IOperationFamilyRequalificationLatchStore>();
                        services.AddSingleton<IOperationFamilyRequalificationLatchStore>(latchStore);
                        services.AddSingleton<IOperationFamilyReadinessDependency>(dbDependency);
                        services.RemoveAll<ITenantDirectory>();
                        services.AddSingleton<ITenantDirectory>(tenantDirectory);
                        services.RemoveAll<IAuthorityStore>();
                        services.AddSingleton<IAuthorityStore>(authorityStore);
                        services.RemoveAll<IOperationalIncidentLog>();
                        services.AddSingleton<IOperationalIncidentLog>(incidentLog);
                    }));

        using HttpClient client = factory.CreateSignedClient(
            new GatewayIdentity(adminSub, ["platform_admin"], [], TenantId: tenantId.Value.ToString("D")));

        // 1. Warm probe once on a non-health gated route (ClinicalRead), then measure 50 gated requests.
        HttpResponseMessage warm = await client.GetAsync("/api/v1/kernel/studies/not-a-guid", ct);
        warm.StatusCode.Should().NotBe(HttpStatusCode.ServiceUnavailable);
        Volatile.Read(ref probeExecutions).Should().Be(1);

        const int sampleCount = 50;
        var steadySw = Stopwatch.StartNew();
        for (int i = 0; i < sampleCount; i++)
        {
            HttpResponseMessage resp = await client.GetAsync("/api/v1/kernel/studies/not-a-guid", ct);
            resp.StatusCode.Should().NotBe(HttpStatusCode.ServiceUnavailable);
        }

        steadySw.Stop();
        double avgSteadyMs = steadySw.Elapsed.TotalMilliseconds / sampleCount;
        _output.WriteLine(
            $"Kernel.Host gate-on steady-state: {sampleCount} requests in {steadySw.Elapsed.TotalMilliseconds:F2} ms "
            + $"(avg {avgSteadyMs:F2} ms/req vs {simulatedDbProbeDelay.TotalMilliseconds:F0} ms simulated DB probe; "
            + $"db probes={Volatile.Read(ref probeExecutions)})");

        Volatile.Read(ref probeExecutions).Should().Be(1);

        // 2. Simulate DB outage after TTL expires: 20 write requests pay only 1 probe, fail fast with 503, and latch.
        dbHealthy = false;
        clock.Advance(TimeSpan.FromSeconds(6));

        HttpResponseMessage firstOutage = await client.PostAsJsonAsync(
            "/api/v1/kernel/studies",
            new { code = "OUTAGE-1", title = "Outage test" },
            ct);
        firstOutage.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        Volatile.Read(ref probeExecutions).Should().Be(2);

        const int outageSamples = 20;
        var outageSw = Stopwatch.StartNew();
        for (int i = 0; i < outageSamples; i++)
        {
            HttpResponseMessage resp = await client.PostAsJsonAsync(
                "/api/v1/kernel/studies",
                new { code = $"OUTAGE-{i + 2}", title = "Outage test" },
                ct);
            resp.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        }

        outageSw.Stop();
        double avgOutageMs = outageSw.Elapsed.TotalMilliseconds / outageSamples;
        _output.WriteLine(
            $"Kernel.Host gate-on outage 503: {outageSamples} requests in {outageSw.Elapsed.TotalMilliseconds:F2} ms "
            + $"(avg {avgOutageMs:F2} ms/req; db probes={Volatile.Read(ref probeExecutions)})");

        Volatile.Read(ref probeExecutions).Should().Be(2);

        // 3. DB recovers and TTL expires: write family MUST remain latched (503 Requalifying) until explicit requalify.
        dbHealthy = true;
        clock.Advance(TimeSpan.FromSeconds(6));

        HttpResponseMessage stillLatched = await client.PostAsJsonAsync(
            "/api/v1/kernel/studies",
            new { code = "LATCHED-1", title = "Latched after recovery" },
            ct);
        stillLatched.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        JsonElement latchedBody = await stillLatched.Content.ReadFromJsonAsync<JsonElement>(ct);
        latchedBody.GetProperty("requires_requalification").GetBoolean().Should().BeTrue();
        Volatile.Read(ref probeExecutions).Should().Be(3);

        // 4. Explicit requalification invalidates cache immediately within TTL and clears the latch.
        HttpResponseMessage requalify = await client.PostAsJsonAsync(
            "/api/v1/kernel/operations/requalify",
            new { family = "ClinicalWrite", reason = "Verified DB recovery." },
            ct);
        requalify.StatusCode.Should().Be(HttpStatusCode.OK);
        JsonElement requalified = await requalify.Content.ReadFromJsonAsync<JsonElement>(ct);
        requalified.GetProperty("status").GetString().Should().Be("Ready");
        Volatile.Read(ref probeExecutions).Should().Be(4);
    }

    [Fact]
    public async Task PlatformHost_WithAdmissionGateOn_CachesDbProbe_MaintainsLowLatency_AndPreservesWriteLatch()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var clock = new FakeClock();
        int probeExecutions = 0;
        bool dbHealthy = true;
        TimeSpan simulatedDbProbeDelay = TimeSpan.FromMilliseconds(35);

        var dbDependency = new KernelDatabaseReadinessDependency(
            async (checkedAt, token) =>
            {
                Interlocked.Increment(ref probeExecutions);
                await Task.Delay(simulatedDbProbeDelay, token).ConfigureAwait(false);
                return new DependencyProbeResult(
                    KernelDatabaseReadinessDependency.DependencyName,
                    IsHealthy: dbHealthy,
                    Reason: dbHealthy ? "PostgreSQL healthy." : "PostgreSQL connection refused.",
                    CheckedAtUtc: checkedAt);
            },
            clock,
            cacheTtl: TimeSpan.FromSeconds(5),
            probeTimeout: TimeSpan.FromSeconds(2));

        await using WebApplicationFactory<Cadence.Platform.Host.Program> factory =
            new WebApplicationFactory<Cadence.Platform.Host.Program>()
                .WithWebHostBuilder(builder =>
                {
                    builder.UseEnvironment("Development")
                        .UseTestPlatformHostSettings()
                        .UseSetting("GATEWAY_SECRET", TestSecurityContext.GatewaySecret)
                        .UseSetting("AUDIT_LOG_SECRET_KEY", TestSecurityContext.AuditLogSecretKey)
                        .UseSetting("Security:GatewaySecret", TestSecurityContext.GatewaySecret)
                        .UseSetting("Security:AuditLogSecretKey", TestSecurityContext.AuditLogSecretKey);
                    builder.ConfigureAppConfiguration((_, config) =>
                    {
                        config.AddInMemoryCollection(new Dictionary<string, string?>
                        {
                            ["PlatformHost:EnableKernelPersistence"] = "false",
                        });
                    });
                    builder.ConfigureServices(services =>
                    {
                        services.RemoveAll<IClock>();
                        services.AddSingleton<IClock>(clock);
                        services.AddSingleton<IOperationFamilyReadinessDependency>(dbDependency);
                    });
                });

        ClinicalTenantId tenantId = ClinicalTenantId.New();
        var identity = TestSecurityContext.Identity("platform-latency-admin", "sysadmin") with
        {
            TenantId = tenantId.ToString(),
        };
        IGxPAuthorityStore authorityStore = factory.Services.GetRequiredService<IGxPAuthorityStore>();
        authorityStore.Grant(tenantId, identity.UserId, "core.modules.read");
        authorityStore.Grant(tenantId, identity.UserId, "core.operations.manage");

        using HttpClient client = factory.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(identity));

        // 1. Warm probe once on /api/v1/core/modules, then measure 50 sequential gated requests.
        HttpResponseMessage warm = await client.GetAsync("/api/v1/core/modules", ct);
        warm.StatusCode.Should().Be(HttpStatusCode.OK);
        Volatile.Read(ref probeExecutions).Should().Be(1);

        const int sampleCount = 50;
        var steadySw = Stopwatch.StartNew();
        for (int i = 0; i < sampleCount; i++)
        {
            HttpResponseMessage resp = await client.GetAsync("/api/v1/core/modules", ct);
            resp.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        steadySw.Stop();
        double avgSteadyMs = steadySw.Elapsed.TotalMilliseconds / sampleCount;
        _output.WriteLine(
            $"Platform.Host gate-on steady-state: {sampleCount} requests in {steadySw.Elapsed.TotalMilliseconds:F2} ms "
            + $"(avg {avgSteadyMs:F2} ms/req vs {simulatedDbProbeDelay.TotalMilliseconds:F0} ms simulated DB probe; "
            + $"db probes={Volatile.Read(ref probeExecutions)})");

        Volatile.Read(ref probeExecutions).Should().Be(1);

        // 2. Outage: 20 writes return 503 with only 1 probe execution and latch ClinicalWrite.
        dbHealthy = false;
        clock.Advance(TimeSpan.FromSeconds(6));
        (await client.PostAsJsonAsync("/api/v1/atlas/sites/SITE-001/activate", new { probe = true }, ct))
            .StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        Volatile.Read(ref probeExecutions).Should().Be(2);

        const int outageSamples = 20;
        var outageSw = Stopwatch.StartNew();
        for (int i = 0; i < outageSamples; i++)
        {
            (await client.PostAsJsonAsync("/api/v1/atlas/sites/SITE-001/activate", new { probe = true }, ct))
                .StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        }

        outageSw.Stop();
        double avgOutageMs = outageSw.Elapsed.TotalMilliseconds / outageSamples;
        _output.WriteLine(
            $"Platform.Host gate-on outage 503: {outageSamples} requests in {outageSw.Elapsed.TotalMilliseconds:F2} ms "
            + $"(avg {avgOutageMs:F2} ms/req; db probes={Volatile.Read(ref probeExecutions)})");

        Volatile.Read(ref probeExecutions).Should().Be(2);

        // 3. Recovery preserves latch until explicit requalify.
        dbHealthy = true;
        clock.Advance(TimeSpan.FromSeconds(6));
        (await client.PostAsJsonAsync("/api/v1/atlas/sites/SITE-001/activate", new { probe = true }, ct))
            .StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        Volatile.Read(ref probeExecutions).Should().Be(3);

        HttpResponseMessage requalify = await client.PostAsJsonAsync(
            "/api/v1/core/operations/requalify",
            new { family = "ClinicalWrite", reason = "Verified DB recovery." },
            ct);
        requalify.StatusCode.Should().Be(HttpStatusCode.OK);
        Volatile.Read(ref probeExecutions).Should().Be(4);
    }

    private static Grant IssueGrant(TenantId tenantId, Actor grantee, string capability, DateTimeOffset now)
    {
        CommandResult<Grant> result = Grant.Issue(
            GrantId.New(),
            tenantId,
            grantee,
            capability,
            roleId: null,
            AuthorityScope.Tenant(),
            validFrom: now.AddMinutes(-5),
            validTo: null,
            withGrantOption: false,
            parentGrantId: null,
            issuedBy: Actor.ServiceAccount("platform-admin"),
            recordedAt: now.AddMinutes(-5));
        result.IsSuccess.Should().BeTrue();
        return result.Value!;
    }

    private sealed class StaticTenantDirectory(string expectedCode, TenantId tenantId) : ITenantDirectory
    {
        public Task<TenantId?> FindActiveByCodeAsync(string code, CancellationToken cancellationToken) =>
            Task.FromResult(string.Equals(code, expectedCode, StringComparison.OrdinalIgnoreCase)
                ? tenantId
                : (TenantId?)null);
    }

    private sealed class StaticAuthorityStore : IAuthorityStore
    {
        private readonly List<Grant> _grants = [];

        public void AddGrant(Grant grant) => _grants.Add(grant);

        public Task<IReadOnlyList<Grant>> GrantsHeldAsync(TenantId tenant, Actor actor, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Grant>>(_grants.Where(g => g.TenantId == tenant && g.Grantee == actor).ToList());

        public Task<Grant?> FindGrantAsync(TenantId tenant, GrantId grant, CancellationToken cancellationToken) =>
            Task.FromResult(_grants.SingleOrDefault(g => g.TenantId == tenant && g.Id == grant));

        public Task<IReadOnlyList<Role>> RolesAsync(TenantId tenant, IReadOnlyCollection<RoleId> roles, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Role>>([]);

        public Task<ScopePath> PathOfAsync(TenantId tenant, NodeRef resource, CancellationToken cancellationToken) =>
            Task.FromResult(ScopePath.TenantWide);

        public Task<IReadOnlyList<ScopePath>> StudySitePathsAsync(TenantId tenant, NodeRef node, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ScopePath>>([]);

        public Task<IReadOnlyList<Qualification>> QualificationsHeldAsync(TenantId tenant, Actor actor, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Qualification>>([]);

        public Task<IReadOnlyList<QualificationRequirement>> QualificationRequirementsAsync(TenantId tenant, string capability, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<QualificationRequirement>>([]);
    }

    private sealed class RecordingIncidentLog : IOperationalIncidentLog
    {
        private readonly List<OperationalIncidentRecord> _records = [];

        public Task<OperationalIncidentRecord> RecordAsync(
            OperationalIncidentRecord incident,
            CancellationToken cancellationToken = default)
        {
            _records.Add(incident);
            return Task.FromResult(incident);
        }

        public Task<IReadOnlyList<OperationalIncidentRecord>> ListAsync(
            OperationalIncidentQuery query,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<OperationalIncidentRecord>>(_records);
    }
}
