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
using Cadence.Core.GxP.Security;
using Cadence.Products.Assure;
using Cadence.Products.Assure.Contracts;
using Cadence.Products.Assure.Endpoints;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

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

        // Grant explicit study-scoped DoA capabilities (static sysadmin has no implicit bypass).
        IGxPAuthorityStore authorityStore = factory.Services.GetRequiredService<IGxPAuthorityStore>();
        authorityStore.Grant(tenantKey, admin.UserId, "assure.ctq.write", studyKey.ToString());
        authorityStore.Grant(tenantKey, admin.UserId, "assure.lock.readiness", studyKey.ToString());
        authorityStore.Grant(tenantKey, admin.UserId, "assure.lock.enforce", studyKey.ToString());
        authorityStore.Grant(tenantKey, admin.UserId, "assure.inspection.export", studyKey.ToString());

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

        // 3. Enforce study lock: missing X-Sig-Token must return 401.
        HttpResponseMessage unsignedLock = await adminClient.PostAsJsonAsync(
            "/api/v1/assure/lock",
            new AssureEndpoints.StudyLockRequest(tenantKey, studyKey, "Spoofed Body Signer", "Database lock"),
            SnakeCaseJson,
            ct);
        unsignedLock.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Wrong semantic action in X-Sig-Token must return 401.
        using (var wrongActionReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/assure/lock")
        {
            Content = JsonContent.Create(
                new AssureEndpoints.StudyLockRequest(tenantKey, studyKey, "Spoofed Body Signer", "Database lock"),
                options: SnakeCaseJson),
        })
        {
            wrongActionReq.Headers.Add(
                GatewayHeaders.SigToken,
                TestSecurityContext.CreateSigToken(admin.UserId, "/api/v1/assure/lock", "ATTEST_INSPECTION_BINDER"));
            HttpResponseMessage wrongActionResp = await adminClient.SendAsync(wrongActionReq, ct);
            wrongActionResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        // Valid single-use X-Sig-Token succeeds; replaying the same token returns 401.
        string lockSigToken = TestSecurityContext.CreateSigToken(admin.UserId, "/api/v1/assure/lock", "LOCK_STUDY_DATABASE");
        using (var lockReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/assure/lock")
        {
            Content = JsonContent.Create(
                new AssureEndpoints.StudyLockRequest(tenantKey, studyKey, "Spoofed Body Signer", "Database lock"),
                options: SnakeCaseJson),
        })
        {
            lockReq.Headers.Add(GatewayHeaders.SigToken, lockSigToken);
            HttpResponseMessage lockResponse = await adminClient.SendAsync(lockReq, ct);
            lockResponse.StatusCode.Should().Be(HttpStatusCode.OK);
            StudyLockEnforcementResult? lockResult = await lockResponse.Content.ReadFromJsonAsync<StudyLockEnforcementResult>(SnakeCaseJson, ct);
            lockResult.Should().NotBeNull();
            lockResult!.IsLocked.Should().BeTrue();
        }

        using (var replayLockReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/assure/lock")
        {
            Content = JsonContent.Create(
                new AssureEndpoints.StudyLockRequest(tenantKey, studyKey, "Spoofed Body Signer", "Replay lock"),
                options: SnakeCaseJson),
        })
        {
            replayLockReq.Headers.Add(GatewayHeaders.SigToken, lockSigToken);
            HttpResponseMessage replayLockResp = await adminClient.SendAsync(replayLockReq, ct);
            replayLockResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        // 4. Subsequent write to locked study fails with 409 LOCK_ACTIVE.
        HttpResponseMessage lockedWrite = await adminClient.PostAsJsonAsync(
            "/api/v1/assure/ctq",
            new CtqFactorRegistration(tenantKey, studyKey, "CTQ-LATE", "Late factor", "Minor", "0%", "Late write"),
            SnakeCaseJson,
            ct);
        lockedWrite.StatusCode.Should().Be(HttpStatusCode.Conflict);
        string conflictBody = await lockedWrite.Content.ReadAsStringAsync(ct);
        conflictBody.Should().Contain("LOCK_ACTIVE");

        // 5. Assemble Merkle-verified inspection binder: missing X-Sig-Token fails with 401.
        HttpResponseMessage unsignedBinder = await adminClient.PostAsJsonAsync(
            "/api/v1/assure/inspection-binder",
            new AssureEndpoints.InspectionBinderRequest(tenantKey, studyKey, "Spoofed Binder Signer", "Inspection export"),
            SnakeCaseJson,
            ct);
        unsignedBinder.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        string binderSigToken = TestSecurityContext.CreateSigToken(admin.UserId, "/api/v1/assure/inspection-binder", "ATTEST_INSPECTION_BINDER");
        using (var binderReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/assure/inspection-binder")
        {
            Content = JsonContent.Create(
                new AssureEndpoints.InspectionBinderRequest(tenantKey, studyKey, "Spoofed Binder Signer", "Inspection export"),
                options: SnakeCaseJson),
        })
        {
            binderReq.Headers.Add(GatewayHeaders.SigToken, binderSigToken);
            HttpResponseMessage binderResponse = await adminClient.SendAsync(binderReq, ct);
            binderResponse.StatusCode.Should().Be(HttpStatusCode.OK);
            InspectionEvidenceBinder? binder = await binderResponse.Content.ReadFromJsonAsync<InspectionEvidenceBinder>(SnakeCaseJson, ct);
            binder.Should().NotBeNull();
            binder!.MerkleChainValid.Should().BeTrue();
            binder.IsStudyLocked.Should().BeTrue();
            binder.SignatureReceiptId.Should().NotBeNullOrWhiteSpace();
        }

        // Replaying the inspection binder X-Sig-Token must fail with 401.
        using var replayBinderReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/assure/inspection-binder")
        {
            Content = JsonContent.Create(
                new AssureEndpoints.InspectionBinderRequest(tenantKey, studyKey, "Spoofed Binder Signer", "Replay export"),
                options: SnakeCaseJson),
        };
        replayBinderReq.Headers.Add(GatewayHeaders.SigToken, binderSigToken);
        HttpResponseMessage replayBinderResp = await adminClient.SendAsync(replayBinderReq, ct);
        replayBinderResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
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
                services.Replace(ServiceDescriptor.Singleton<ISigTokenUseStore, ReplayCache>());
            });
        });
}
