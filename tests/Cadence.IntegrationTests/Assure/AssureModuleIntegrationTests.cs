using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Products.Assure;
using Cadence.Products.Assure.Contracts;
using Cadence.Products.Assure.Endpoints;
using Cadence.Testing;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

using Xunit;

namespace Cadence.IntegrationTests.Assure;

/// <summary>
/// Integration tests for <see cref="AssureModule"/> hosted in <c>Cadence.Platform.Host</c>,
/// verifying fail-closed authorization, CtQ/CAPA/lock-readiness routes, study lock enforcement,
/// and Merkle-verified inspection binder assembly.
/// </summary>
[Trait("Category", "Integration")]
public sealed class AssureModuleIntegrationTests
{
    private static readonly JsonSerializerOptions SnakeCaseJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task AssureEndpoints_FailClosedForAnonymousAndUnauthorizedCallers()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var factory = CreateFactory();
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();

        var request = new CtqFactorRegistration(
            tenantKey,
            studyKey,
            "CTQ-UNAUTH",
            "Unauthorized CtQ",
            "Critical",
            "0%",
            "Unauthorized attempt");

        using HttpClient anonymousClient = factory.CreateClient();
        HttpResponseMessage anonymousResponse = await anonymousClient.PostAsJsonAsync("/api/v1/assure/ctq", request, SnakeCaseJson, ct);
        anonymousResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var nonPrivileged = TestSecurityContext.Identity("cra-no-assure", "CRA") with { TenantId = tenantKey.ToString() };
        using HttpClient craClient = factory.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(nonPrivileged));
        HttpResponseMessage forbiddenResponse = await craClient.PostAsJsonAsync("/api/v1/assure/ctq", request, SnakeCaseJson, ct);
        forbiddenResponse.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-PROV-1")]
    public async Task AssureEndpoints_CtqCapaLockEnforcementAndInspectionBinder_EndToEnd()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var factory = CreateFactory();
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();

        var admin = TestSecurityContext.Identity("assure-admin-01", "sysadmin") with { TenantId = tenantKey.ToString() };
        using HttpClient adminClient = factory.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(admin));

        // 1. Register CtQ factor.
        HttpResponseMessage ctqResponse = await adminClient.PostAsJsonAsync(
            "/api/v1/assure/ctq",
            new CtqFactorRegistration(tenantKey, studyKey, "CTQ-001", "Primary endpoint", "Critical", "<= 1%", "Initial CtQ"),
            SnakeCaseJson,
            ct);
        ctqResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        CtqFactorSummary? ctq = await ctqResponse.Content.ReadFromJsonAsync<CtqFactorSummary>(SnakeCaseJson, ct);
        ctq.Should().NotBeNull();

        // 2. Evaluate clear lock readiness.
        HttpResponseMessage readinessResponse = await adminClient.PostAsJsonAsync(
            "/api/v1/assure/lock-readiness",
            new LockReadinessRequest(tenantKey, studyKey, 0, 0, 0, "Final pre-lock readiness"),
            SnakeCaseJson,
            ct);
        readinessResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        LockReadinessSnapshot? readiness = await readinessResponse.Content.ReadFromJsonAsync<LockReadinessSnapshot>(SnakeCaseJson, ct);
        readiness.Should().NotBeNull();
        readiness!.IsLockReady.Should().BeTrue();
        readiness.ReadinessScorePercent.Should().Be(100);

        // 3. Enforce study lock.
        HttpResponseMessage lockResponse = await adminClient.PostAsJsonAsync(
            "/api/v1/assure/lock",
            new AssureEndpoints.StudyLockRequest(tenantKey, studyKey, "QA Director", "Database lock"),
            SnakeCaseJson,
            ct);
        lockResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        StudyLockEnforcementResult? lockResult = await lockResponse.Content.ReadFromJsonAsync<StudyLockEnforcementResult>(SnakeCaseJson, ct);
        lockResult.Should().NotBeNull();
        lockResult!.IsLocked.Should().BeTrue();

        // 4. Subsequent write to locked study fails with 409 LOCK_ACTIVE.
        HttpResponseMessage lockedWrite = await adminClient.PostAsJsonAsync(
            "/api/v1/assure/ctq",
            new CtqFactorRegistration(tenantKey, studyKey, "CTQ-LATE", "Late factor", "Minor", "0%", "Late write"),
            SnakeCaseJson,
            ct);
        lockedWrite.StatusCode.Should().Be(HttpStatusCode.Conflict);
        string conflictBody = await lockedWrite.Content.ReadAsStringAsync(ct);
        conflictBody.Should().Contain("LOCK_ACTIVE");

        // 5. Assemble Merkle-verified inspection binder.
        HttpResponseMessage binderResponse = await adminClient.PostAsJsonAsync(
            "/api/v1/assure/inspection-binder",
            new AssureEndpoints.InspectionBinderRequest(tenantKey, studyKey, "QA Director", "Inspection export"),
            SnakeCaseJson,
            ct);
        binderResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        InspectionEvidenceBinder? binder = await binderResponse.Content.ReadFromJsonAsync<InspectionEvidenceBinder>(SnakeCaseJson, ct);
        binder.Should().NotBeNull();
        binder!.MerkleChainValid.Should().BeTrue();
        binder.IsStudyLocked.Should().BeTrue();
        binder.SignatureReceiptId.Should().NotBeNullOrWhiteSpace();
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
            builder.ConfigureServices((context, services) =>
            {
                services.AddCadenceProductModule<AssureModule>(context.Configuration);
            });
        });
}
