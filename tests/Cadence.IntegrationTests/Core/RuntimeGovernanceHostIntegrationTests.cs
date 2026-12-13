using System;
using System.Collections.Generic;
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
using Cadence.Kernel.Runtime;
using Cadence.Testing;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Xunit;

namespace Cadence.IntegrationTests.Core;

/// <summary>
/// Host-level integration tests for <c>Cadence.Platform.Host</c> verifying operation-family readiness gating,
/// latched requalification (<c>CORE-FEAT-750</c>), and fail-closed scoped operational evidence endpoints
/// (<c>CORE-FEAT-758</c>).
/// </summary>
[Trait("Category", "Integration")]
public sealed class RuntimeGovernanceHostIntegrationTests
{
    [Fact]
    [KernelRule("K-SCOPE-1")]
    [KernelRule("K-AUTH-1")]
    public async Task OperationAdmissionGate_BlocksUnreadyWritesWith503_PreservesHealthyReads_AndRequiresRequalification()
    {
        var ct = TestContext.Current.CancellationToken;
        var writeDependency = new ControllableWriteDependency();
        await using var factory = CreateFactory(writeDependency);

        ClinicalTenantId tenantId = ClinicalTenantId.New();
        var identity = TestSecurityContext.Identity("ops-admin-01", "sysadmin") with { TenantId = tenantId.ToString() };
        IGxPAuthorityStore authorityStore = factory.Services.GetRequiredService<IGxPAuthorityStore>();
        authorityStore.Grant(tenantId, identity.UserId, "core.modules.read");
        authorityStore.Grant(tenantId, identity.UserId, "core.operations.read");
        authorityStore.Grant(tenantId, identity.UserId, "core.operations.manage");

        using HttpClient adminClient = factory.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(identity));

        // 1. Healthy baseline: /api/v1/core/operations/readiness reports overallReady=true and
        //    OperationFamilyReadinessHealthCheck returns Healthy.
        HttpResponseMessage healthyReadiness = await adminClient.GetAsync("/api/v1/core/operations/readiness", ct);
        healthyReadiness.StatusCode.Should().Be(HttpStatusCode.OK);
        JsonElement healthyPayload = await healthyReadiness.Content.ReadFromJsonAsync<JsonElement>(ct);
        healthyPayload.GetProperty("overall_ready").GetBoolean().Should().BeTrue();

        // 2. Degrade mandatory ClinicalWrite dependency (with synthetic secret/email in reason): /healthz/ready reports 503,
        //    writes are blocked with RFC 9457 503 + Retry-After, while unaffected reads remain 200 OK.
        writeDependency.SetHealthy(
            false,
            "K.Runtime.ValidationUnavailable",
            "Validation dependency fault: Password=synthetic-db-secret contact=patient@example.invalid");

        HttpResponseMessage degradedReady = await adminClient.GetAsync("/healthz/ready", ct);
        degradedReady.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);

        HttpResponseMessage healthyRead = await adminClient.GetAsync("/api/v1/core/modules", ct);
        healthyRead.StatusCode.Should().Be(HttpStatusCode.OK);

        HttpResponseMessage blockedWrite = await adminClient.PostAsJsonAsync(
            "/api/v1/atlas/sites/SITE-001/activate",
            new { probe = true },
            ct);
        blockedWrite.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        blockedWrite.Headers.Contains("Retry-After").Should().BeTrue();
        JsonElement blockedBody = await blockedWrite.Content.ReadFromJsonAsync<JsonElement>(ct);
        blockedBody.GetProperty("code").GetString().Should().Be("K.Runtime.OperationFamilyUnready");

        // 3. Silently restore dependency without explicit requalification: writes MUST remain latched/blocked.
        writeDependency.SetHealthy(true, "K.Runtime.Healthy", "Validation dependency restored.");

        HttpResponseMessage latchedWrite = await adminClient.PostAsJsonAsync(
            "/api/v1/atlas/sites/SITE-001/activate",
            new { probe = true },
            ct);
        latchedWrite.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);

        // 4. Non-platform-admin caller with core.operations.manage is still refused host-wide requalify (403).
        var tenantMonitor = TestSecurityContext.Identity("tenant-ops-01", "monitor") with { TenantId = tenantId.ToString() };
        authorityStore.Grant(tenantId, tenantMonitor.UserId, "core.operations.manage");
        using HttpClient monitorClient = factory.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(tenantMonitor));
        HttpResponseMessage forbiddenRequalify = await monitorClient.PostAsJsonAsync(
            "/api/v1/core/operations/requalify",
            new { family = "ClinicalWrite", reason = "Unauthorized attempt" },
            ct);
        forbiddenRequalify.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 5. Execute explicit requalification check as sysadmin: family returns to Ready, overallReady becomes true,
        //    and an audited runtime.requalification incident is recorded.
        HttpResponseMessage requalifyResponse = await adminClient.PostAsJsonAsync(
            "/api/v1/core/operations/requalify",
            new { family = "ClinicalWrite", reason = "Validation dependency verified healthy." },
            ct);
        requalifyResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        JsonElement requalified = await requalifyResponse.Content.ReadFromJsonAsync<JsonElement>(ct);
        requalified.GetProperty("status").GetString().Should().Be("Ready");

        HttpResponseMessage recoveredReadiness = await adminClient.GetAsync("/api/v1/core/operations/readiness", ct);
        recoveredReadiness.StatusCode.Should().Be(HttpStatusCode.OK);
        JsonElement recoveredPayload = await recoveredReadiness.Content.ReadFromJsonAsync<JsonElement>(ct);
        recoveredPayload.GetProperty("overall_ready").GetBoolean().Should().BeTrue();

        // 6. Verify the admitted write path bypasses the 503 gate and reaches the Atlas endpoint handler.
        HttpResponseMessage admittedWrite = await adminClient.PostAsJsonAsync(
            "/api/v1/atlas/sites/SITE-001/activate",
            new { probe = true },
            ct);
        admittedWrite.StatusCode.Should().Be(
            HttpStatusCode.BadRequest,
            "once ClinicalWrite is requalified, the request must pass the 503 admission gate and reach the Atlas endpoint's request validation");

        // 7. Verify GET /api/v1/core/operations/incidents returns non-empty redacted incidents for admission rejection and requalification.
        HttpResponseMessage incidentsResp = await adminClient.GetAsync("/api/v1/core/operations/incidents", ct);
        incidentsResp.StatusCode.Should().Be(HttpStatusCode.OK);
        string incidentsBody = await incidentsResp.Content.ReadAsStringAsync(ct);
        incidentsBody.Should().Contain("runtime.admission_rejected");
        incidentsBody.Should().Contain("runtime.requalification");
        incidentsBody.Should().Contain("[REDACTED]");
        incidentsBody.Should().NotContain("synthetic-db-secret");
        incidentsBody.Should().NotContain("patient@example.invalid");
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    [KernelRule("K-AUTH-1")]
    public async Task CoreOperationsEndpoints_EnforceAuthenticationCapabilityAndStudySiteScope_WithZeroDataLeakage()
    {
        var ct = TestContext.Current.CancellationToken;
        var writeDependency = new ControllableWriteDependency();
        await using var factory = CreateFactory(writeDependency);

        // Anonymous callers fail closed with 401.
        using HttpClient anonymousClient = factory.CreateClient();
        (await anonymousClient.GetAsync("/api/v1/core/operations/readiness", ct))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anonymousClient.GetAsync("/api/v1/core/operations/incidents", ct))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        ClinicalTenantId tenantId = ClinicalTenantId.New();
        var scopedIdentity = TestSecurityContext.Identity("ops-viewer-01", "monitor") with
        {
            TenantId = tenantId.ToString(),
            StudyIds = ["STUDY-ALLOWED"],
            SiteIds = ["SITE-001"],
        };
        using HttpClient scopedClient = factory.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(scopedIdentity));

        // Ungranted caller fails closed with 403.
        (await scopedClient.GetAsync("/api/v1/core/operations/readiness", ct))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Grant core.operations.read capability.
        IGxPAuthorityStore authorityStore = factory.Services.GetRequiredService<IGxPAuthorityStore>();
        authorityStore.Grant(tenantId, scopedIdentity.UserId, "core.operations.read");

        // In-scope readiness succeeds and includes host identity and families.
        HttpResponseMessage readinessResponse = await scopedClient.GetAsync("/api/v1/core/operations/readiness", ct);
        readinessResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        JsonElement readiness = await readinessResponse.Content.ReadFromJsonAsync<JsonElement>(ct);
        readiness.GetProperty("families").GetArrayLength().Should().BeGreaterThan(0);

        // Out-of-scope study or site filter fails closed with 403 and discloses zero counts or identifiers.
        HttpResponseMessage forbiddenStudy = await scopedClient.GetAsync(
            "/api/v1/core/operations/incidents?scopeKey=study:STUDY-RESTRICTED",
            ct);
        forbiddenStudy.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        string forbiddenStudyBody = await forbiddenStudy.Content.ReadAsStringAsync(ct);
        forbiddenStudyBody.Should().NotContain("STUDY-RESTRICTED");
        forbiddenStudyBody.Should().NotContain("incident_id");

        HttpResponseMessage forbiddenSite = await scopedClient.GetAsync(
            "/api/v1/core/operations/incidents?scopeKey=site:SITE-999",
            ct);
        forbiddenSite.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Unknown scopeKey prefixes and empty study/site codes MUST fail closed with 403.
        HttpResponseMessage forbiddenUnknownPrefix = await scopedClient.GetAsync(
            "/api/v1/core/operations/incidents?scopeKey=custom:STUDY-RESTRICTED",
            ct);
        forbiddenUnknownPrefix.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        HttpResponseMessage forbiddenEmptyStudy = await scopedClient.GetAsync(
            "/api/v1/core/operations/incidents?scopeKey=study:",
            ct);
        forbiddenEmptyStudy.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Record incidents across allowed, restricted-study, restricted-site, and unknown-prefix scopes.
        IOperationalIncidentLog incidentLog = factory.Services.GetRequiredService<IOperationalIncidentLog>();
        var kernelTenantId = new Cadence.Kernel.TenantId(tenantId.Value);
        DateTimeOffset baseTime = new(2026, 12, 12, 14, 0, 0, TimeSpan.Zero);
        await incidentLog.RecordAsync(
            new OperationalIncidentRecord(
                Guid.NewGuid(), kernelTenantId, "corr-allowed-study", OperationFamily.ClinicalWrite,
                OperationalIncidentSeverity.Warning, "readiness.degraded",
                "Allowed study incident.", "study:STUDY-ALLOWED", baseTime),
            ct);
        await incidentLog.RecordAsync(
            new OperationalIncidentRecord(
                Guid.NewGuid(), kernelTenantId, "corr-restricted-study", OperationFamily.ClinicalWrite,
                OperationalIncidentSeverity.Critical, "readiness.degraded",
                "Restricted study incident that must never leak.", "study:STUDY-RESTRICTED", baseTime.AddSeconds(1)),
            ct);
        await incidentLog.RecordAsync(
            new OperationalIncidentRecord(
                Guid.NewGuid(), kernelTenantId, "corr-restricted-site", OperationFamily.ClinicalWrite,
                OperationalIncidentSeverity.Critical, "readiness.degraded",
                "Restricted site incident that must never leak.", "site:SITE-999", baseTime.AddSeconds(2)),
            ct);
        await incidentLog.RecordAsync(
            new OperationalIncidentRecord(
                Guid.NewGuid(), kernelTenantId, "corr-unknown-prefix", OperationFamily.ClinicalWrite,
                OperationalIncidentSeverity.Critical, "readiness.degraded",
                "Unknown prefix incident that must never leak.", "custom:INTERNAL-SECRET", baseTime.AddSeconds(3)),
            ct);

        // In-scope incidents query succeeds with 200 OK and returns the allowed study incident.
        HttpResponseMessage allowedIncidents = await scopedClient.GetAsync(
            "/api/v1/core/operations/incidents?scopeKey=study:STUDY-ALLOWED",
            ct);
        allowedIncidents.StatusCode.Should().Be(HttpStatusCode.OK);
        JsonElement incidents = await allowedIncidents.Content.ReadFromJsonAsync<JsonElement>(ct);
        incidents.GetProperty("correlation_id").GetString().Should().NotBeNullOrWhiteSpace();
        incidents.GetProperty("incidents").GetArrayLength().Should().Be(1);

        // Omitting scopeKey succeeds and filters out restricted-study, restricted-site, and unknown-prefix incidents
        // even when a small limit is requested after newer out-of-scope rows.
        HttpResponseMessage unfilteredIncidents = await scopedClient.GetAsync(
            "/api/v1/core/operations/incidents?limit=1",
            ct);
        unfilteredIncidents.StatusCode.Should().Be(HttpStatusCode.OK);
        string unfilteredBody = await unfilteredIncidents.Content.ReadAsStringAsync(ct);
        unfilteredBody.Should().Contain("corr-allowed-study");
        unfilteredBody.Should().NotContain("corr-restricted-study");
        unfilteredBody.Should().NotContain("STUDY-RESTRICTED");
        unfilteredBody.Should().NotContain("corr-restricted-site");
        unfilteredBody.Should().NotContain("SITE-999");
        unfilteredBody.Should().NotContain("corr-unknown-prefix");
        unfilteredBody.Should().NotContain("INTERNAL-SECRET");
    }

    private static WebApplicationFactory<Cadence.Platform.Host.Program> CreateFactory(
        ControllableWriteDependency dependency) =>
        new WebApplicationFactory<Cadence.Platform.Host.Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development").UseTestPlatformHostSettings();
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["PlatformHost:EnableKernelPersistence"] = "false",
                    ["ConnectionStrings:cadence"] = TestHostSettings.PostgresConnectionString,
                    ["GATEWAY_SECRET"] = TestSecurityContext.GatewaySecret,
                    ["AUDIT_LOG_SECRET_KEY"] = TestSecurityContext.AuditLogSecretKey,
                    ["Security:GatewaySecret"] = TestSecurityContext.GatewaySecret,
                    ["Security:AuditLogSecretKey"] = TestSecurityContext.AuditLogSecretKey,
                });
            });
            builder.ConfigureServices(services =>
            {
                services.AddSingleton<IOperationFamilyReadinessDependency>(dependency);
                string auditDbName = $"platform-host-runtime-gov-{Guid.NewGuid():N}";
                services.RemoveAll<IGxPProductAuditVerifier>();
                services.RemoveAll<DbContextOptions<CoreAuditDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<CoreAuditDbContext>>();
                services.AddDbContext<CoreAuditDbContext>(options =>
                {
                    options.UseInMemoryDatabase(auditDbName);
                    options.ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning));
                });
            });
        });

    private sealed class ControllableWriteDependency : IOperationFamilyReadinessDependency
    {
        private bool _isHealthy = true;
        private string _detail = "K.Runtime.Healthy";
        private string _reason = "Controllable write dependency healthy.";

        public string Name => "test-validation-dependency";

        public IReadOnlySet<OperationFamily> AffectedFamilies { get; } = new HashSet<OperationFamily> { OperationFamily.ClinicalWrite };

        public void SetHealthy(bool healthy, string detail, string reason)
        {
            _isHealthy = healthy;
            _detail = detail;
            _reason = reason;
        }

        public Task<DependencyProbeResult> ProbeAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new DependencyProbeResult(
                Name,
                _isHealthy,
                _reason,
                new DateTimeOffset(2026, 12, 12, 14, 0, 0, TimeSpan.Zero),
                _detail));
    }
}
