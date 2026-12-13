using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.IntegrationTests.Kernel;
using Cadence.Kernel;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Persistence.Runtime;
using Cadence.Kernel.Runtime;
using Cadence.Kernel.Tenancy;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;
using Cadence.TestSupport.Kernel.Protocol;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.IntegrationTests.Core;

/// <summary>
/// Live PostgreSQL 18 host-level integration tests covering <c>Cadence.Kernel.Host</c> (plus startup compatibility
/// enforcement on both <c>Cadence.Kernel.Host</c> and <c>Cadence.Platform.Host</c>):
/// <list type="bullet">
/// <item>Real Postgres readiness probe (<see cref="KernelDatabaseReadinessDependency"/>), durable latch store, admission gate, operator requalification, and persisted redacted incidents (<c>CORE-FEAT-750</c>, <c>CORE-FEAT-758</c>)</item>
/// <item>Kernel.Host governance endpoints for configuration activation, release promotion, and disposition evaluation (<c>CORE-FEAT-751</c>, <c>CORE-FEAT-752</c>, <c>CORE-FEAT-756</c>)</item>
/// <item>Always-on startup compatibility guard failing closed when stored <c>kernel.release_promotions</c> state format is incompatible (<c>CORE-FEAT-757</c>)</item>
/// </list>
/// </summary>
[Trait("Category", "Integration")]
[Trait("Database", "Postgres")]
public sealed class RuntimeGovernanceKernelHostPostgresTests(KernelPostgresFixture fixture)
    : IClassFixture<KernelPostgresFixture>
{
    private readonly KernelProtocolScenario _scenario = new(fixture);

    [Fact]
    [KernelRule("K-SCOPE-1")]
    [KernelRule("K-AUTH-1")]
    public async Task KernelHost_AdmissionGateRequalifyAndGovernanceEndpoints_WorkEndToEndAgainstLivePostgres()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;

        string tenantCode = $"T-RG-{Guid.NewGuid():N}"[..16];
        TenantId tenantId = TenantId.New();
        const string operatorUser = "ops-admin@kernel-host.test";
        await _scenario.OkAsync(
            new ProvisionTenant(tenantId, tenantCode, "Runtime Governance Tenant", KernelProtocolScenario.Key(), KernelProtocolScenario.Reason),
            ct);
        await _scenario.OkAsync(
            new IssueGrant(tenantId, GrantId.New(), Actor.Person(operatorUser), "core.operations.read", null, AuthorityScope.Tenant(), fixture.Clock.Advance(TimeSpan.FromSeconds(1)), null, false, KernelProtocolScenario.Key(), "Grant operations read authority"),
            ct);
        await _scenario.OkAsync(
            new IssueGrant(tenantId, GrantId.New(), Actor.Person(operatorUser), "core.operations.manage", null, AuthorityScope.Tenant(), fixture.Clock.Advance(TimeSpan.FromSeconds(1)), null, false, KernelProtocolScenario.Key(), "Grant operations manage authority"),
            ct);

        var probe = new ControllableKernelWriteProbe();
        await using WebApplicationFactory<Cadence.Kernel.Host.Program> host = new WebApplicationFactory<Cadence.Kernel.Host.Program>()
            .WithWebHostBuilder(builder => builder
                .UseTestGatewaySecret()
                .UseTestBiometricLivenessKey()
                .UseSetting("ConnectionStrings:cadence", fixture.ConnectionString)
                .UseSetting("Secrets:KernelAuditKey", "configured-live-secret")
                .ConfigureServices(services => services.AddSingleton<IOperationFamilyReadinessDependency>(probe)));

        using HttpClient client = host.CreateSignedClient(new GatewayIdentity(operatorUser, ["sysadmin"], [], TenantId: tenantCode));

        // 0. Assert real PostgreSQL runtime governance services are wired (not in-memory stubs) and baseline readiness passes.
        host.Services.GetRequiredService<IOperationalIncidentLog>().GetType().Name
            .Should().Be("KernelOperationalIncidentLog");
        host.Services.GetRequiredService<IOperationFamilyRequalificationLatchStore>()
            .Should().BeOfType<PostgresOperationFamilyRequalificationLatchStore>();
        host.Services.GetServices<IOperationFamilyReadinessDependency>()
            .Should().Contain(d => d is KernelDatabaseReadinessDependency && d.Name == "kernel-postgres-connectivity-and-schema")
            .And.Contain(d => d is KernelValidationReadinessDependency && d.Name == KernelValidationReadinessDependency.DependencyName);

        HttpResponseMessage baselineHealth = await client.GetAsync("/healthz/ready", ct);
        baselineHealth.StatusCode.Should().Be(HttpStatusCode.OK, await baselineHealth.Content.ReadAsStringAsync(ct));

        HttpResponseMessage baselineReadiness = await client.GetAsync("/api/v1/kernel/operations/readiness", ct);
        baselineReadiness.StatusCode.Should().Be(HttpStatusCode.OK, await baselineReadiness.Content.ReadAsStringAsync(ct));
        string baselineReadinessBody = await baselineReadiness.Content.ReadAsStringAsync(ct);
        baselineReadinessBody.Should().Contain("kernel-postgres-connectivity-and-schema");
        baselineReadinessBody.Should().Contain(KernelValidationReadinessDependency.DependencyName);
        baselineReadinessBody.Should().Contain("Terminology (IConceptRegistry), standards (IStandardsRegistry), and validation (IValidationFindings) probes passed.");
        using (JsonDocument baselineDoc = JsonDocument.Parse(baselineReadinessBody))
        {
            baselineDoc.RootElement.GetProperty("overall_ready").GetBoolean().Should().BeTrue();
        }

        // 1. Fail controllable ClinicalWrite probe -> write returns 503 + Retry-After and records redacted incident,
        //    while unaffected ClinicalRead requests continue past the admission gate.
        probe.Healthy = false;
        HttpResponseMessage unaffectedRead = await client.GetAsync("/api/v1/kernel/studies", ct);
        unaffectedRead.StatusCode.Should().NotBe(HttpStatusCode.ServiceUnavailable);

        HttpResponseMessage blockedWrite = await client.PostAsJsonAsync(
            "/api/v1/kernel/studies",
            new { code = "STUDY-BLOCKED", title = "Should be gated" },
            ct);
        blockedWrite.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        blockedWrite.Headers.Contains("Retry-After").Should().BeTrue();
        JsonElement blockedBody = await blockedWrite.Content.ReadFromJsonAsync<JsonElement>(ct);
        blockedBody.GetProperty("code").GetString().Should().Be("K.Runtime.OperationFamilyUnready");

        // 2. Restore probe without requalifying -> write remains latched at 503.
        probe.Healthy = true;
        HttpResponseMessage latchedWrite = await client.PostAsJsonAsync(
            "/api/v1/kernel/studies",
            new { code = "STUDY-LATCHED", title = "Still latched" },
            ct);
        latchedWrite.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);

        // 2b. Non-platform-admin caller holding tenant-scoped core.operations.manage MUST be refused (403) on Kernel.Host requalify.
        const string tenantOperator = "tenant-ops@kernel-host.test";
        await _scenario.OkAsync(
            new IssueGrant(tenantId, GrantId.New(), Actor.Person(tenantOperator), "core.operations.manage", null, AuthorityScope.Tenant(), fixture.Clock.Advance(TimeSpan.FromSeconds(1)), null, false, KernelProtocolScenario.Key(), "Grant tenant-scoped operations manage"),
            ct);
        using HttpClient tenantClient = host.CreateSignedClient(new GatewayIdentity(tenantOperator, ["monitor"], [], TenantId: tenantCode));
        HttpResponseMessage forbiddenRequalify = await tenantClient.PostAsJsonAsync(
            "/api/v1/kernel/operations/requalify",
            new { family = "ClinicalWrite", reason = "Unauthorized tenant-scoped attempt" },
            ct);
        forbiddenRequalify.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 3. Operator calls Kernel.Host requalify endpoint -> returns 200 OK Ready and records audited incident.
        HttpResponseMessage requalify = await client.PostAsJsonAsync(
            "/api/v1/kernel/operations/requalify",
            new { family = "ClinicalWrite", reason = "Probe restored and verified." },
            ct);
        requalify.StatusCode.Should().Be(HttpStatusCode.OK, await requalify.Content.ReadAsStringAsync(ct));
        JsonElement requalifyJson = await requalify.Content.ReadFromJsonAsync<JsonElement>(ct);
        requalifyJson.GetProperty("status").GetString().Should().Be("Ready");

        // 4. Write is now admitted past the admission gate (no longer 503).
        HttpResponseMessage admittedWrite = await client.PostAsJsonAsync(
            "/api/v1/kernel/studies",
            new { code = "STUDY-ADMITTED", title = "Admitted past gate" },
            ct);
        admittedWrite.StatusCode.Should().NotBe(HttpStatusCode.ServiceUnavailable);

        // 5. Persisted Postgres incidents are returned by Kernel.Host /api/v1/kernel/operations/incidents,
        //    including both middleware admission rejections (resolved via tenant code) and operator requalification,
        //    with synthetic secrets/emails scrubbed by IAlertPayloadRedactor.
        HttpResponseMessage incidentsResp = await client.GetAsync("/api/v1/kernel/operations/incidents", ct);
        incidentsResp.StatusCode.Should().Be(HttpStatusCode.OK);
        string incidentsBody = await incidentsResp.Content.ReadAsStringAsync(ct);
        incidentsBody.Should().NotContain("synthetic-pg-secret");
        incidentsBody.Should().Contain("runtime.admission_rejected");
        incidentsBody.Should().Contain("runtime.requalification");

        IReadOnlyList<OperationalIncidentRecord> persistedInPostgres = await fixture.OperationalIncidentLog.ListAsync(
            new OperationalIncidentQuery(tenantId, Limit: 50),
            ct);
        persistedInPostgres.Select(i => i.Category).Should().Contain("runtime.admission_rejected");
        persistedInPostgres.Select(i => i.Category).Should().Contain("runtime.requalification");

        // 6. Kernel.Host exposes live governance endpoints for configuration activation, release promotion, and disposition.
        string activatedCfgRev = $"cfg-host-{Guid.NewGuid():N}";
        string activatedCfgSha = new string('a', 64);
        HttpResponseMessage configActivate = await client.PostAsJsonAsync(
            "/api/v1/kernel/operations/config/activate",
            new
            {
                revision_id = activatedCfgRev,
                environment_name = "production",
                schema_version = "1.0",
                content_sha256 = activatedCfgSha,
                secret_bindings = new[]
                {
                    new { key = "Secrets:KernelAuditKey", provider = "env", reference_uri = "env://Secrets:KernelAuditKey" },
                },
                submitted_by = operatorUser,
                change_reason = "Host-wired activation test.",
            },
            ct);
        configActivate.StatusCode.Should().Be(HttpStatusCode.OK, await configActivate.Content.ReadAsStringAsync(ct));

        // 6b. Release promotion endpoint invokes IReleasePromotionLedger (200 OK on qualified release, 409 Conflict on drift).
        string qualifiedDigest = "sha256:" + new string('7', 64);
        HttpResponseMessage promoteOk = await client.PostAsJsonAsync(
            "/api/v1/kernel/operations/releases/promote",
            new
            {
                release_tag = "v2.5.0",
                image_digest_sha256 = qualifiedDigest,
                config_revision_id = activatedCfgRev,
                config_revision_sha256 = activatedCfgSha,
                target_environment = "production",
                envelope = new
                {
                    min_compatible_reader_version = "2.4.0",
                    max_writer_version = "2.6.0",
                    accepted_state_format = "kernel-v1",
                },
                promoted_by = operatorUser,
                qualification = new
                {
                    qualification_id = $"qual-host-{Guid.NewGuid():N}",
                    image_digest_sha256 = qualifiedDigest,
                    config_revision_id = activatedCfgRev,
                    config_revision_sha256 = activatedCfgSha,
                    target_environment = "production",
                    envelope = new
                    {
                        min_compatible_reader_version = "2.4.0",
                        max_writer_version = "2.6.0",
                        accepted_state_format = "kernel-v1",
                    },
                    qualified_by = "ci-pipeline",
                    qualified_at_utc = fixture.Clock.UtcNow,
                },
            },
            ct);
        promoteOk.StatusCode.Should().Be(HttpStatusCode.OK, await promoteOk.Content.ReadAsStringAsync(ct));

        HttpResponseMessage promoteDrift = await client.PostAsJsonAsync(
            "/api/v1/kernel/operations/releases/promote",
            new
            {
                release_tag = "v2.5.1",
                image_digest_sha256 = "sha256:" + new string('8', 64),
                config_revision_id = activatedCfgRev,
                config_revision_sha256 = activatedCfgSha,
                target_environment = "production",
                envelope = new
                {
                    min_compatible_reader_version = "2.4.0",
                    max_writer_version = "2.6.0",
                    accepted_state_format = "kernel-v1",
                },
                promoted_by = operatorUser,
                qualification = new
                {
                    qualification_id = $"qual-drift-{Guid.NewGuid():N}",
                    image_digest_sha256 = qualifiedDigest,
                    config_revision_id = activatedCfgRev,
                    config_revision_sha256 = activatedCfgSha,
                    target_environment = "production",
                    envelope = new
                    {
                        min_compatible_reader_version = "2.4.0",
                        max_writer_version = "2.6.0",
                        accepted_state_format = "kernel-v1",
                    },
                    qualified_by = "ci-pipeline",
                    qualified_at_utc = fixture.Clock.UtcNow,
                },
            },
            ct);
        promoteDrift.StatusCode.Should().Be(HttpStatusCode.Conflict, await promoteDrift.Content.ReadAsStringAsync(ct));

        HttpResponseMessage dispositionBlocked = await client.PostAsJsonAsync(
            "/api/v1/kernel/operations/disposition/evaluate",
            new
            {
                tenant_id = tenantId,
                context = DestructiveResetContext.RoutineStartup,
                target_scope = $"tenant:{tenantId.Value:D}",
                entity_set = "kernel.release_promotions",
                requested_by = operatorUser,
            },
            ct);
        dispositionBlocked.StatusCode.Should().Be(HttpStatusCode.Forbidden, await dispositionBlocked.Content.ReadAsStringAsync(ct));

        // 7. Well-formed but unsigned Part 11 disposition token is refused over HTTP with K.Disposition.SignatureUnverified.
        HttpResponseMessage unsignedDisposition = await client.PostAsJsonAsync(
            "/api/v1/kernel/operations/disposition/evaluate",
            new
            {
                tenant_id = tenantId,
                context = DestructiveResetContext.IndependentDispositionWorkflow,
                target_scope = $"tenant:{tenantId.Value:D}",
                entity_set = "kernel.release_promotions",
                requested_by = operatorUser,
                authorization = new
                {
                    authorization_id = Guid.NewGuid(),
                    tenant_id = tenantId,
                    target_scope = $"tenant:{tenantId.Value:D}",
                    entity_set = "kernel.release_promotions",
                    primary_approver_id = operatorUser,
                    secondary_approver_id = "secondary-approver@kernel-host.test",
                    signature_token_id = Guid.NewGuid().ToString("D"),
                    secondary_signature_token_id = Guid.NewGuid().ToString("D"),
                    signature_manifest_hash = "sha256:" + new string('b', 64),
                    approved_at_utc = fixture.Clock.UtcNow,
                    reason = "Unsigned token test.",
                },
            },
            ct);
        unsignedDisposition.StatusCode.Should().Be(HttpStatusCode.Forbidden, await unsignedDisposition.Content.ReadAsStringAsync(ct));
        JsonElement unsignedDispositionJson = await unsignedDisposition.Content.ReadFromJsonAsync<JsonElement>(ct);
        unsignedDispositionJson.GetProperty("code").GetString().Should().Be("K.Disposition.SignatureUnverified");
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    [KernelRule("K-PROV-1")]
    public async Task KernelHost_StartupCompatibilityGuard_FailsClosedWhenStoredStateFormatIsIncompatible()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;

        string tenantCode = $"T-COMP-{Guid.NewGuid():N}"[..16];
        TenantId tenantId = TenantId.New();
        await _scenario.OkAsync(
            new ProvisionTenant(tenantId, tenantCode, "Compat Guard Tenant", KernelProtocolScenario.Key(), KernelProtocolScenario.Reason),
            ct);

        var storedEnvelope = new VersionCompatibilityEnvelope("2.4.0", "2.6.0", "kernel-v99");
        const string digest = "sha256:4444444444444444444444444444444444444444444444444444444444444444";
        const string cfgSha = "dddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddd";
        var qual = new ReleaseQualificationEvidence(
            "qual-compat-1", digest, "cfg-compat-1", cfgSha, "production", storedEnvelope, "ci", fixture.Clock.UtcNow);
        ReleasePromotionResult promoted = await fixture.ReleasePromotionLedger.PromoteAsync(
            tenantId,
            new ReleasePromotionRequest("2.5.0", digest, "cfg-compat-1", cfgSha, "production", storedEnvelope, "ci", qual),
            ct);
        promoted.Succeeded.Should().BeTrue();

        // Boot Kernel.Host with MigrateOnStartup=false and an incompatible RELEASE_ACCEPTED_STATE_FORMAT ("kernel-v2"):
        // the always-on startup guard MUST read kernel.release_promotions ("kernel-v99") and stop startup.
        await using WebApplicationFactory<Cadence.Kernel.Host.Program> incompatibleHost = new WebApplicationFactory<Cadence.Kernel.Host.Program>()
            .WithWebHostBuilder(builder => builder
                .UseTestGatewaySecret()
                .UseTestBiometricLivenessKey()
                .UseSetting("ConnectionStrings:cadence", fixture.ConnectionString)
                .UseSetting("Database:MigrateOnStartup", "false")
                .UseSetting("RELEASE_TENANT_ID", tenantId.Value.ToString("D"))
                .UseSetting("RELEASE_CURRENT_VERSION", "2.5.1")
                .UseSetting("RELEASE_MIN_COMPATIBLE_READER_VERSION", "2.4.0")
                .UseSetting("RELEASE_MAX_WRITER_VERSION", "2.6.0")
                .UseSetting("RELEASE_ACCEPTED_STATE_FORMAT", "kernel-v2"));

        Action startHost = () => _ = incompatibleHost.CreateClient();
        startHost.Should().Throw<InvalidOperationException>()
            .WithMessage("*K.Release.StateFormatMismatch*");

        // Boot Platform.Host with the same incompatible RELEASE_ACCEPTED_STATE_FORMAT ("kernel-v2"):
        // Platform.Host's always-on startup guard MUST also read kernel.release_promotions ("kernel-v99") and stop startup.
        await using WebApplicationFactory<Cadence.Platform.Host.Program> incompatiblePlatformHost =
            new WebApplicationFactory<Cadence.Platform.Host.Program>()
                .WithWebHostBuilder(builder => builder
                    .UseEnvironment("Development")
                    .UseTestPlatformHostSettings(fixture.ConnectionString!)
                    .UseSetting("PlatformHost:EnableKernelPersistence", "true")
                    .UseSetting("ConnectionStrings:cadence", fixture.ConnectionString!)
                    .UseSetting("GATEWAY_SECRET", TestSecurityContext.GatewaySecret)
                    .UseSetting("AUDIT_LOG_SECRET_KEY", TestSecurityContext.AuditLogSecretKey)
                    .UseSetting("Security:GatewaySecret", TestSecurityContext.GatewaySecret)
                    .UseSetting("Security:AuditLogSecretKey", TestSecurityContext.AuditLogSecretKey)
                    .UseSetting("RELEASE_TENANT_ID", tenantId.Value.ToString("D"))
                    .UseSetting("RELEASE_CURRENT_VERSION", "2.5.1")
                    .UseSetting("RELEASE_MIN_COMPATIBLE_READER_VERSION", "2.4.0")
                    .UseSetting("RELEASE_MAX_WRITER_VERSION", "2.6.0")
                    .UseSetting("RELEASE_ACCEPTED_STATE_FORMAT", "kernel-v2"));

        Action startPlatformHost = () => _ = incompatiblePlatformHost.CreateClient();
        startPlatformHost.Should().Throw<InvalidOperationException>()
            .WithMessage("*K.Release.StateFormatMismatch*");
    }

    private sealed class ControllableKernelWriteProbe : IOperationFamilyReadinessDependency
    {
        public string Name => "controllable-kernel-write-probe";
        public IReadOnlySet<OperationFamily> AffectedFamilies { get; } = new HashSet<OperationFamily> { OperationFamily.ClinicalWrite };
        public bool Healthy { get; set; } = true;

        public Task<DependencyProbeResult> ProbeAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new DependencyProbeResult(
                Name,
                Healthy,
                Healthy ? "Healthy" : "Fault injected: Password=synthetic-pg-secret",
                new DateTimeOffset(2026, 12, 12, 14, 0, 0, TimeSpan.Zero),
                Healthy ? "K.Runtime.Healthy" : "K.Runtime.FaultInjected"));
    }
}
