using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Security;
using Cadence.Platform.Host;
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
/// Integration tests for <c>Cadence.Platform.Host</c> verifying anonymous health/status probes, fail-closed core
/// endpoint authorization, and module/audit discovery endpoints.
/// </summary>
[Trait("Category", "Integration")]
public sealed class PlatformHostIntegrationTests
{
    [Fact]
    [KernelRule("K-SCOPE-1")]
    [KernelRule("K-AUTH-1")]
    public async Task PlatformHost_AllowsAnonymousHealthAndStatus_AndFailsClosedOnCoreEndpoints()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = CreateFactory();

        using HttpClient anonymousClient = factory.CreateClient();
        HttpResponseMessage liveResponse = await anonymousClient.GetAsync("/healthz/live", ct);
        liveResponse.StatusCode.Should().Be(HttpStatusCode.OK);

        HttpResponseMessage statusResponse = await anonymousClient.GetAsync("/api/v1/platform/status", ct);
        statusResponse.StatusCode.Should().Be(HttpStatusCode.OK);

        HttpResponseMessage unauthenticatedModules = await anonymousClient.GetAsync("/api/v1/core/modules", ct);
        unauthenticatedModules.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    [KernelRule("K-PROV-1")]
    public async Task PlatformHost_AdmitsAuthorizedAdminCaller_ToCoreModulesAndAuditVerify()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = CreateFactory();

        ClinicalTenantId tenantId = ClinicalTenantId.New();
        var identity = TestSecurityContext.Identity("platform-admin-01", "sysadmin") with { TenantId = tenantId.ToString() };
        using HttpClient adminClient = factory.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(identity));

        // Fail-closed: static sysadmin role without explicit DoA grant must be denied (403).
        HttpResponseMessage ungrantedResponse = await adminClient.GetAsync("/api/v1/core/modules", ct);
        ungrantedResponse.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Grant explicit capabilities via IGxPAuthorityStore.
        IGxPAuthorityStore authorityStore = factory.Services.GetRequiredService<IGxPAuthorityStore>();
        authorityStore.Grant(tenantId, identity.UserId, "core.modules.read");
        authorityStore.Grant(tenantId, identity.UserId, "core.audit.verify");

        HttpResponseMessage modulesResponse = await adminClient.GetAsync("/api/v1/core/modules", ct);
        modulesResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        JsonElement discovery = await modulesResponse.Content.ReadFromJsonAsync<JsonElement>(ct);
        discovery.GetProperty("modules").EnumerateArray().Select(module => module.GetProperty("module_name").GetString()).Should().BeEquivalentTo(
            "allocate", "assure", "atlas", "beacon", "blueprint", "folio", "lens", "vigil");

        HttpResponseMessage auditResponse = await adminClient.GetAsync("/api/v1/core/audit/verify", ct);
        auditResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var verification = await auditResponse.Content.ReadFromJsonAsync<GxPDurableAuditVerificationResult>(
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower },
            ct);
        verification.Should().NotBeNull();
        verification!.Status.Should().Be(GxPAuditVerificationStatus.UninitializedEmpty);
    }

    private static WebApplicationFactory<Cadence.Platform.Host.Program> CreateFactory() =>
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
                string auditDbName = $"platform-host-core-audit-{Guid.NewGuid():N}";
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
}
