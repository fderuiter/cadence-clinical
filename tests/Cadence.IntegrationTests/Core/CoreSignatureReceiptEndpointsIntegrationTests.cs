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
using Cadence.Core.GxP.Signatures;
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
/// HTTP integration tests for <c>GET /api/v1/core/signatures/receipts</c> and
/// <c>GET /api/v1/core/signatures/receipts/{signatureId}/verify</c> (<c>WORK-NFR-710</c>).
/// </summary>
[Trait("Category", "Integration")]
public sealed class CoreSignatureReceiptEndpointsIntegrationTests
{
    [Fact]
    [KernelRule("K-SCOPE-1")]
    [KernelRule("K-AUTH-1")]
    [KernelRule("K-PROV-1")]
    public async Task CoreSignatureReceiptsEndpoints_EnforceAuthTenantIsolationFilteringAndTamperDetection()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using WebApplicationFactory<Cadence.Platform.Host.Program> factory = CreateFactory();

        ClinicalTenantId tenantA = ClinicalTenantId.New();
        ClinicalTenantId tenantB = ClinicalTenantId.New();

        var auditorA = TestSecurityContext.Identity("auditor-a", "auditor") with { TenantId = tenantA.ToString() };
        var auditorB = TestSecurityContext.Identity("auditor-b", "auditor") with { TenantId = tenantB.ToString() };

        using HttpClient anonymousClient = factory.CreateClient();
        (await anonymousClient.GetAsync("/api/v1/core/signatures/receipts", ct))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using HttpClient clientA = factory.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(auditorA));
        using HttpClient clientB = factory.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(auditorB));

        // Fail-closed without explicit core.audit.verify grant.
        (await clientA.GetAsync("/api/v1/core/signatures/receipts", ct))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        IGxPAuthorityStore authority = factory.Services.GetRequiredService<IGxPAuthorityStore>();
        authority.Grant(tenantA, auditorA.UserId, "core.audit.verify");
        authority.Grant(tenantB, auditorB.UserId, "core.audit.verify");

        // Invalid bounds return 400.
        (await clientA.GetAsync("/api/v1/core/signatures/receipts?limit=201", ct))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await clientA.GetAsync("/api/v1/core/signatures/receipts?from=2026-12-12T00:00:00Z&to=2026-12-10T00:00:00Z", ct))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Sign a valid receipt in tenantA, a blinded allocate receipt in tenantA, and a receipt in tenantB.
        IGxPESignatureService signer = factory.Services.GetRequiredService<IGxPESignatureService>();
        GxPSignatureReceipt receiptA = signer.Sign(new GxPSignatureRequest(
            tenantA,
            "pi.vance",
            "Dr. Elena Vance",
            "APPROVE",
            "InspectionBinder",
            "ASSU-BND-0042",
            4,
            "sha256:binder-digest-0042",
            "FDA BIMO inspection binder approval"));

        _ = signer.Sign(new GxPSignatureRequest(
            tenantA,
            "unblinded.stat",
            "Unblinded Statistician",
            "APPROVE",
            "allocate.TreatmentArm",
            "ARM-01",
            1,
            "sha256:arm-secret",
            "Arm definition"));

        GxPSignatureReceipt receiptB = signer.Sign(new GxPSignatureRequest(
            tenantB,
            "pi.other",
            "Dr. Other Tenant",
            "APPROVE",
            "InspectionBinder",
            "ASSU-BND-9999",
            1,
            "sha256:other-tenant",
            "Other tenant approval"));

        // List for tenantA: returns receiptA only (excludes tenantB and blinded allocate entity).
        HttpResponseMessage listResp = await clientA.GetAsync(
            "/api/v1/core/signatures/receipts?target_entity=InspectionBinder&target_entity_key=ASSU-BND-0042&signer_id=pi.vance&limit=25",
            ct);
        listResp.StatusCode.Should().Be(HttpStatusCode.OK);
        JsonElement listJson = await listResp.Content.ReadFromJsonAsync<JsonElement>(ct);
        listJson.GetProperty("total_count").GetInt32().Should().Be(1);
        JsonElement item = listJson.GetProperty("items")[0];
        item.GetProperty("signature_id").GetGuid().Should().Be(receiptA.SignatureId);
        item.GetProperty("signer_display_name").GetString().Should().Be("Dr. Elena Vance");
        item.GetProperty("verified").GetBoolean().Should().BeTrue();

        // Verify valid receiptA -> Verified: true.
        HttpResponseMessage verifyOk = await clientA.GetAsync(
            $"/api/v1/core/signatures/receipts/{receiptA.SignatureId:D}/verify",
            ct);
        verifyOk.StatusCode.Should().Be(HttpStatusCode.OK);
        JsonElement okJson = await verifyOk.Content.ReadFromJsonAsync<JsonElement>(ct);
        okJson.GetProperty("verified").GetBoolean().Should().BeTrue();
        okJson.GetProperty("status").GetString().Should().Be("verified");

        // Cross-tenant verify returns 404 (zero cross-tenant disclosure).
        (await clientB.GetAsync($"/api/v1/core/signatures/receipts/{receiptA.SignatureId:D}/verify", ct))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await clientA.GetAsync($"/api/v1/core/signatures/receipts/{receiptB.SignatureId:D}/verify", ct))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Inject 1-byte tamper into persisted receipt in store and verify -> Verified: false.
        IGxPSignatureReceiptStore receiptStore = factory.Services.GetRequiredService<IGxPSignatureReceiptStore>();
        GxPSignatureReceipt tampered = receiptA with { ReasonForChange = receiptA.ReasonForChange + "!" };
        receiptStore.StageOrPersist(tampered);

        HttpResponseMessage verifyTampered = await clientA.GetAsync(
            $"/api/v1/core/signatures/receipts/{receiptA.SignatureId:D}/verify",
            ct);
        verifyTampered.StatusCode.Should().Be(HttpStatusCode.OK);
        JsonElement tamperedJson = await verifyTampered.Content.ReadFromJsonAsync<JsonElement>(ct);
        tamperedJson.GetProperty("verified").GetBoolean().Should().BeFalse();
        tamperedJson.GetProperty("status").GetString().Should().Be("tampered");
        tamperedJson.GetProperty("failure_reason").GetString().Should().NotBeNullOrWhiteSpace();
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
                string auditDbName = $"platform-host-sig-receipts-{Guid.NewGuid():N}";
                services.RemoveAll<IGxPProductAuditVerifier>();
                services.RemoveAll<IGxPSignatureReceiptStore>();
                services.AddSingleton<IGxPSignatureReceiptStore, InMemoryGxPSignatureReceiptStore>();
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
