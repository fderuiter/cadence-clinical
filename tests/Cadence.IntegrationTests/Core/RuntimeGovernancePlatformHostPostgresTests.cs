using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Security;
using Cadence.IntegrationTests.Kernel;
using Cadence.Kernel;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Persistence.Runtime;
using Cadence.Kernel.Runtime;
using Cadence.Kernel.Tenancy;
using Cadence.Testing;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;
using Cadence.TestSupport.Kernel.Protocol;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Npgsql;

using Xunit;

namespace Cadence.IntegrationTests.Core;

/// <summary>
/// Live PostgreSQL 18 host-level integration tests for <c>Cadence.Platform.Host</c> with
/// <c>PlatformHost:EnableKernelPersistence=true</c>, exercising the real PostgreSQL readiness probe
/// (<see cref="KernelDatabaseReadinessDependency"/>), durable latch store
/// (<see cref="PostgresOperationFamilyRequalificationLatchStore"/>), admission gate, and
/// <c>KernelOperationalIncidentLog</c> persistence (<c>CORE-FEAT-750</c>, <c>CORE-FEAT-758</c>).
/// </summary>
[Trait("Category", "Integration")]
[Trait("Database", "Postgres")]
public sealed class RuntimeGovernancePlatformHostPostgresTests(KernelPostgresFixture fixture)
    : IClassFixture<KernelPostgresFixture>
{
    private readonly KernelProtocolScenario _scenario = new(fixture);

    [Fact]
    [KernelRule("K-SCOPE-1")]
    [KernelRule("K-AUTH-1")]
    public async Task PlatformHost_WithKernelPersistenceEnabled_ExercisesPostgresReadinessProbeGateAndIncidentLog()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;

        ClinicalTenantId clinicalTenantId = ClinicalTenantId.New();
        TenantId kernelTenantId = new(clinicalTenantId.Value);
        const string adminUserId = "platform-ops-pg";
        await _scenario.OkAsync(
            new ProvisionTenant(
                kernelTenantId,
                $"T-PG-{Guid.NewGuid():N}"[..16],
                "Platform Host Persistence Tenant",
                KernelProtocolScenario.Key(),
                KernelProtocolScenario.Reason),
            ct);

        var writeProbe = new ControllablePlatformWriteProbe();
        await EnsureCoreAuthoritySchemaMigratedAsync(fixture.AdminConnectionString!, fixture.AppRole!, ct);
        await using WebApplicationFactory<Cadence.Platform.Host.Program> platformHost =
            CreatePlatformHostFactory(clinicalTenantId.Value, writeProbe);

        // 1. Verify real PostgreSQL runtime governance services are wired (not in-memory fallbacks).
        platformHost.Services.GetRequiredService<IOperationalIncidentLog>().GetType().Name
            .Should().Be("KernelOperationalIncidentLog");
        platformHost.Services.GetRequiredService<IOperationFamilyRequalificationLatchStore>()
            .Should().BeOfType<PostgresOperationFamilyRequalificationLatchStore>();
        platformHost.Services.GetServices<IOperationFamilyReadinessDependency>()
            .Should().Contain(d => d is KernelDatabaseReadinessDependency && d.Name == "kernel-postgres-connectivity-and-schema")
            .And.Contain(d => d is KernelValidationReadinessDependency && d.Name == KernelValidationReadinessDependency.DependencyName);

        var adminIdentity = TestSecurityContext.Identity(adminUserId, "sysadmin") with
        {
            TenantId = clinicalTenantId.ToString(),
        };
        IGxPAuthorityStore authorityStore = platformHost.Services.GetRequiredService<IGxPAuthorityStore>();
        authorityStore.Grant(clinicalTenantId, adminIdentity.UserId, "core.modules.read");
        authorityStore.Grant(clinicalTenantId, adminIdentity.UserId, "core.operations.read");
        authorityStore.Grant(clinicalTenantId, adminIdentity.UserId, "core.operations.manage");

        using HttpClient adminClient = platformHost.CreateDefaultClient(
            new TestSecurityContext.GatewaySigningHandler(adminIdentity));

        // 2. Baseline health & readiness exercise the live PostgreSQL and validation/terminology readiness probes.
        HttpResponseMessage baselineHealth = await adminClient.GetAsync("/healthz/ready", ct);
        baselineHealth.StatusCode.Should().Be(HttpStatusCode.OK, await baselineHealth.Content.ReadAsStringAsync(ct));

        HttpResponseMessage baselineReadiness = await adminClient.GetAsync("/api/v1/core/operations/readiness", ct);
        baselineReadiness.StatusCode.Should().Be(HttpStatusCode.OK, await baselineReadiness.Content.ReadAsStringAsync(ct));
        string baselineBody = await baselineReadiness.Content.ReadAsStringAsync(ct);
        baselineBody.Should().Contain("kernel-postgres-connectivity-and-schema");
        baselineBody.Should().Contain(KernelValidationReadinessDependency.DependencyName);
        baselineBody.Should().Contain("Terminology (IConceptRegistry), standards (IStandardsRegistry), and validation (IValidationFindings) probes passed.");
        using (JsonDocument baselineDoc = JsonDocument.Parse(baselineBody))
        {
            baselineDoc.RootElement.GetProperty("overall_ready").GetBoolean().Should().BeTrue();
        }

        // 3. Degrade ClinicalWrite dependency -> /healthz/ready is 503, writes are blocked with 503 + Retry-After,
        //    unaffected reads remain 200 OK, and Platform.Host persists a redacted incident to PostgreSQL.
        writeProbe.SetState(
            healthy: false,
            reason: "Write fault: Password=synthetic-platform-secret contact=subject@example.invalid");

        (await adminClient.GetAsync("/healthz/ready", ct)).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        (await adminClient.GetAsync("/api/v1/core/modules", ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        HttpResponseMessage blockedWrite = await adminClient.PostAsJsonAsync(
            "/api/v1/atlas/sites/SITE-001/activate",
            new { probe = true },
            ct);
        blockedWrite.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        blockedWrite.Headers.Contains("Retry-After").Should().BeTrue();
        JsonElement blockedJson = await blockedWrite.Content.ReadFromJsonAsync<JsonElement>(ct);
        blockedJson.GetProperty("code").GetString().Should().Be("K.Runtime.OperationFamilyUnready");

        // 4. Restore dependency without requalifying -> write remains latched at 503 via Postgres latch store.
        writeProbe.SetState(healthy: true, reason: "Healthy");
        HttpResponseMessage latchedWrite = await adminClient.PostAsJsonAsync(
            "/api/v1/atlas/sites/SITE-001/activate",
            new { probe = true },
            ct);
        latchedWrite.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);

        // 5. Sysadmin requalifies ClinicalWrite -> returns 200 OK Ready, records audited incident to Postgres,
        //    and subsequent write passes the 503 gate.
        HttpResponseMessage requalifyResp = await adminClient.PostAsJsonAsync(
            "/api/v1/core/operations/requalify",
            new { family = "ClinicalWrite", reason = "Verified healthy on live Postgres." },
            ct);
        requalifyResp.StatusCode.Should().Be(HttpStatusCode.OK, await requalifyResp.Content.ReadAsStringAsync(ct));
        JsonElement requalified = await requalifyResp.Content.ReadFromJsonAsync<JsonElement>(ct);
        requalified.GetProperty("status").GetString().Should().Be("Ready");

        HttpResponseMessage admittedWrite = await adminClient.PostAsJsonAsync(
            "/api/v1/atlas/sites/SITE-001/activate",
            new { probe = true },
            ct);
        admittedWrite.StatusCode.Should().Be(
            HttpStatusCode.BadRequest,
            "once ClinicalWrite is requalified, the write must pass the 503 gate and reach endpoint validation");

        // 6. Verify Platform.Host GET /incidents AND direct Postgres fixture query both observe the persisted redacted rows.
        HttpResponseMessage incidentsResp = await adminClient.GetAsync("/api/v1/core/operations/incidents", ct);
        incidentsResp.StatusCode.Should().Be(HttpStatusCode.OK);
        string incidentsBody = await incidentsResp.Content.ReadAsStringAsync(ct);
        incidentsBody.Should().Contain("runtime.admission_rejected");
        incidentsBody.Should().Contain("runtime.requalification");
        incidentsBody.Should().Contain("[REDACTED]");
        incidentsBody.Should().NotContain("synthetic-platform-secret");
        incidentsBody.Should().NotContain("subject@example.invalid");

        IReadOnlyList<OperationalIncidentRecord> persistedInPostgres = await fixture.OperationalIncidentLog.ListAsync(
            new OperationalIncidentQuery(kernelTenantId, Limit: 50),
            ct);
        persistedInPostgres.Select(i => i.Category).Should().Contain("runtime.admission_rejected");
        persistedInPostgres.Select(i => i.Category).Should().Contain("runtime.requalification");
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    [KernelRule("K-AUTH-1")]
    public async Task PlatformHost_WithKernelPersistenceEnabled_ReadsPersistedIncidentsAndFiltersUnauthorizedScopes()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;

        ClinicalTenantId clinicalTenantId = ClinicalTenantId.New();
        TenantId kernelTenantId = new(clinicalTenantId.Value);
        const string scopedUserId = "scoped-viewer-pg";
        await _scenario.OkAsync(
            new ProvisionTenant(kernelTenantId, $"T-PH-{Guid.NewGuid():N}"[..16], "Platform Host PG Tenant", KernelProtocolScenario.Key(), KernelProtocolScenario.Reason),
            ct);
        await _scenario.OkAsync(
            new IssueGrant(kernelTenantId, GrantId.New(), Actor.Person(scopedUserId), "core.operations.read", null, AuthorityScope.Tenant(), fixture.Clock.Advance(TimeSpan.FromSeconds(1)), null, false, KernelProtocolScenario.Key(), "Grant platform host operations read authority"),
            ct);

        // Persist incidents into live PostgreSQL across allowed, restricted-study, restricted-site, and unknown-prefix scopes.
        await fixture.OperationalIncidentLog.RecordAsync(
            new OperationalIncidentRecord(
                Guid.NewGuid(), kernelTenantId, "corr-allowed-study", OperationFamily.ClinicalWrite,
                OperationalIncidentSeverity.Warning, "readiness.degraded",
                "Allowed study incident.", "study:STUDY-ALLOWED", fixture.Clock.UtcNow),
            ct);
        await fixture.OperationalIncidentLog.RecordAsync(
            new OperationalIncidentRecord(
                Guid.NewGuid(), kernelTenantId, "corr-secret-study", OperationFamily.ClinicalWrite,
                OperationalIncidentSeverity.Critical, "readiness.degraded",
                "Secret study incident that must never leak.", "study:STUDY-RESTRICTED", fixture.Clock.Advance(TimeSpan.FromSeconds(1))),
            ct);
        await fixture.OperationalIncidentLog.RecordAsync(
            new OperationalIncidentRecord(
                Guid.NewGuid(), kernelTenantId, "corr-secret-site", OperationFamily.ClinicalWrite,
                OperationalIncidentSeverity.Critical, "readiness.degraded",
                "Secret site incident that must never leak.", "site:SITE-999", fixture.Clock.Advance(TimeSpan.FromSeconds(1))),
            ct);
        await fixture.OperationalIncidentLog.RecordAsync(
            new OperationalIncidentRecord(
                Guid.NewGuid(), kernelTenantId, "corr-unknown-scope", OperationFamily.ClinicalWrite,
                OperationalIncidentSeverity.Critical, "readiness.degraded",
                "Unknown prefix incident that must never leak.", "custom:INTERNAL", fixture.Clock.Advance(TimeSpan.FromSeconds(1))),
            ct);

        await EnsureCoreAuthoritySchemaMigratedAsync(fixture.AdminConnectionString!, fixture.AppRole!, ct);
        await using WebApplicationFactory<Cadence.Platform.Host.Program> platformHost =
            CreatePlatformHostFactory(clinicalTenantId.Value);

        var scopedUser = TestSecurityContext.Identity("scoped-viewer-pg", "monitor") with
        {
            TenantId = clinicalTenantId.ToString(),
            StudyIds = ["STUDY-ALLOWED"],
            SiteIds = ["SITE-001"],
        };
        IGxPAuthorityStore authorityStore = platformHost.Services.GetRequiredService<IGxPAuthorityStore>();
        authorityStore.Grant(clinicalTenantId, scopedUser.UserId, "core.operations.read");

        using HttpClient client = platformHost.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(scopedUser));

        // Unknown prefix must fail closed with 403.
        (await client.GetAsync("/api/v1/core/operations/incidents?scopeKey=custom:INTERNAL", ct))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Omitting scopeKey must return ONLY the authorized STUDY-ALLOWED incident from Postgres,
        // stripping STUDY-RESTRICTED, SITE-999, and unknown-prefix rows even when limit=1.
        HttpResponseMessage response = await client.GetAsync("/api/v1/core/operations/incidents?limit=1", ct);
        string body = await response.Content.ReadAsStringAsync(ct);
        response.StatusCode.Should().Be(HttpStatusCode.OK, body);
        body.Should().Contain("corr-allowed-study");
        body.Should().NotContain("corr-secret-study");
        body.Should().NotContain("STUDY-RESTRICTED");
        body.Should().NotContain("corr-secret-site");
        body.Should().NotContain("SITE-999");
        body.Should().NotContain("corr-unknown-scope");
        body.Should().NotContain("INTERNAL");
    }

    private WebApplicationFactory<Cadence.Platform.Host.Program> CreatePlatformHostFactory(
        Guid allowedTenantId,
        IOperationFamilyReadinessDependency? additionalProbe = null) =>
        new WebApplicationFactory<Cadence.Platform.Host.Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Development")
                    .UseTestPlatformHostSettings(fixture.ConnectionString!)
                    .UseSetting("PlatformHost:EnableKernelPersistence", "true")
                    .UseSetting("ConnectionStrings:cadence", fixture.ConnectionString!);
                builder.ConfigureAppConfiguration((_, config) =>
                {
                    config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["PlatformHost:EnableKernelPersistence"] = "true",
                        ["ConnectionStrings:cadence"] = fixture.ConnectionString,
                        ["GATEWAY_SECRET"] = TestSecurityContext.GatewaySecret,
                        ["AUDIT_LOG_SECRET_KEY"] = TestSecurityContext.AuditLogSecretKey,
                        ["Security:GatewaySecret"] = TestSecurityContext.GatewaySecret,
                        ["Security:AuditLogSecretKey"] = TestSecurityContext.AuditLogSecretKey,
                    });
                });
                builder.ConfigureServices(services =>
                {
                    if (additionalProbe is not null)
                    {
                        services.AddSingleton(additionalProbe);
                    }

                    string auditDbName = $"platform-host-pg-gov-{Guid.NewGuid():N}";
                    services.RemoveAll<IGxPProductAuditVerifier>();
                    services.RemoveAll<Cadence.Security.Rbac.ITenantAccessVerifier>();
                    services.RemoveAll<Cadence.Database.Tenancy.ITenantCodeResolver>();
                    services.AddSingleton<Cadence.Security.Rbac.ITenantAccessVerifier>(
                        new AllowTenantVerifier(allowedTenantId));
                    services.AddSingleton<Cadence.Database.Tenancy.ITenantCodeResolver>(
                        new AllowTenantCodeResolver(allowedTenantId));
                    services.RemoveAll<DbContextOptions<CoreAuditDbContext>>();
                    services.RemoveAll<IDbContextOptionsConfiguration<CoreAuditDbContext>>();
                    services.AddDbContext<CoreAuditDbContext>(options =>
                    {
                        options.UseInMemoryDatabase(auditDbName);
                        options.ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning));
                    });
                });
            });

    private static async Task EnsureCoreAuthoritySchemaMigratedAsync(
        string adminConnectionString,
        string appRole,
        CancellationToken ct)
    {
        DbContextOptions<CoreAuthorityDbContext> options = new DbContextOptionsBuilder<CoreAuthorityDbContext>()
            .UseNpgsql(
                adminConnectionString,
                npgsql => npgsql.MigrationsHistoryTable(
                    CoreAuthorityDbContext.MigrationsHistoryTableName,
                    CoreAuthorityDbContext.CoreSchemaName))
            .Options;
        await using (var db = new CoreAuthorityDbContext(options))
        {
            await db.Database.MigrateAsync(ct).ConfigureAwait(false);
        }

        string quotedRole = $"\"{appRole.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
        await using var adminConn = new NpgsqlConnection(adminConnectionString);
        await adminConn.OpenAsync(ct).ConfigureAwait(false);
        await using var grantCmd = new NpgsqlCommand(
            $"""
            GRANT USAGE ON SCHEMA "{CoreAuthorityDbContext.CoreSchemaName}" TO {quotedRole};
            GRANT SELECT, INSERT, UPDATE ON ALL TABLES IN SCHEMA "{CoreAuthorityDbContext.CoreSchemaName}" TO {quotedRole};
            """,
            adminConn);
        await grantCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private sealed class ControllablePlatformWriteProbe : IOperationFamilyReadinessDependency
    {
        private bool _healthy = true;
        private string _reason = "Healthy";

        public string Name => "controllable-platform-write-probe";

        public IReadOnlySet<OperationFamily> AffectedFamilies { get; } =
            new HashSet<OperationFamily> { OperationFamily.ClinicalWrite };

        public void SetState(bool healthy, string reason)
        {
            _healthy = healthy;
            _reason = reason;
        }

        public Task<DependencyProbeResult> ProbeAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new DependencyProbeResult(
                Name,
                _healthy,
                _reason,
                new DateTimeOffset(2026, 12, 12, 14, 0, 0, TimeSpan.Zero),
                _healthy ? "K.Runtime.Healthy" : "K.Runtime.FaultInjected"));
    }

    private sealed class AllowTenantVerifier(Guid allowedTenantId) : Cadence.Security.Rbac.ITenantAccessVerifier
    {
        private readonly string _allowedTenantCode = allowedTenantId.ToString("D");

        public ValueTask<bool> IsActiveTenantAsync(string tenantCode, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(string.Equals(tenantCode, _allowedTenantCode, StringComparison.OrdinalIgnoreCase));
    }

    private sealed class AllowTenantCodeResolver(Guid allowedTenantId) : Cadence.Database.Tenancy.ITenantCodeResolver
    {
        private readonly string _allowedTenantCode = allowedTenantId.ToString("D");

        public ValueTask<Guid?> ResolveTenantIdAsync(string tenantCode, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(ResolveTenantId(tenantCode));

        public Guid? ResolveTenantId(string tenantCode) =>
            string.Equals(tenantCode?.Trim(), _allowedTenantCode, StringComparison.OrdinalIgnoreCase)
                ? allowedTenantId
                : null;

        public Task<IReadOnlyList<Guid>> ListActiveTenantIdsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Guid>>([allowedTenantId]);
    }
}
