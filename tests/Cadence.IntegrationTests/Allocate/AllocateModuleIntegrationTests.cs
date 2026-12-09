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
using Cadence.Products.Allocate;
using Cadence.Products.Allocate.Contracts;
using Cadence.Products.Allocate.Persistence;
using Cadence.Products.Allocate.Unblinding;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Xunit;

namespace Cadence.IntegrationTests.Allocate;

/// <summary>
/// Integration tests for <see cref="AllocateModule"/> hosted in <c>Cadence.Platform.Host</c>,
/// verifying fail-closed 401/403 authorization for anonymous and non-Allocate roles,
/// governed randomization scheme redaction, encrypted kit seeding signature enforcement,
/// and dedicated emergency unblinding vault + oversight evidence retrieval.
/// </summary>
[Trait("Category", "Integration")]
public sealed class AllocateModuleIntegrationTests
{
    private static readonly JsonSerializerOptions SnakeCaseJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    [Fact]
    [KernelRule("K-SCOPE-1")]
    [KernelRule("K-AUTH-4")]
    public async Task AllocateEndpoints_FailClosedForAnonymousAndNonAllocateRoles()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var factory = CreateFactory();
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        const string studyCode = "STUDY-IT-FAILCLOSED";

        var unblindRequest = new EmergencyUnblindingRequest(
            tenantKey,
            studyCode,
            Guid.CreateVersion7(),
            "Dr. Unauthorized",
            "Attempt without authority",
            "MFA-TOKEN-001",
            "Unauthorized attempt");

        using HttpClient anonymousClient = factory.CreateClient();
        HttpResponseMessage anonResponse = await anonymousClient.PostAsJsonAsync(
            "/api/v1/allocate/unblinding/emergency", unblindRequest, SnakeCaseJson, ct);
        anonResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        foreach (string role in new[] { "CRA", "DM", "SiteCoordinator", "Participant" })
        {
            var identity = TestSecurityContext.Identity($"user-{role.ToLowerInvariant()}", role) with
            {
                TenantId = tenantKey.ToString(),
            };
            using HttpClient roleClient = factory.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(identity));

            HttpResponseMessage unblindResponse = await roleClient.PostAsJsonAsync(
                "/api/v1/allocate/unblinding/emergency", unblindRequest, SnakeCaseJson, ct);
            unblindResponse.StatusCode.Should().Be(HttpStatusCode.Forbidden, "role {0} must never unblind", role);

            HttpResponseMessage schemeResponse = await roleClient.GetAsync(
                $"/api/v1/allocate/randomization/schemes?studyCode={studyCode}", ct);
            schemeResponse.StatusCode.Should().Be(HttpStatusCode.Forbidden, "role {0} must not read randomization schemes", role);
        }
    }

    [Fact]
    [KernelRule("K-AUTH-4")]
    [KernelRule("K-PROV-1")]
    [KernelRule("K-TRUTH-1")]
    public async Task AllocateEndpoints_GovernedRandomizationRedactsArms_KitSeedingRequiresSignature_AndVaultEnforcesAttestationAndOversight()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var factory = CreateFactory();
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        const string studyCode = "STUDY-IT-01";
        const string subjectCode = "SUBJ-IT-001";

        var drafter = TestSecurityContext.Identity("allocate-drafter-01", "sysadmin") with { TenantId = tenantKey.ToString() };
        var approver = TestSecurityContext.Identity("allocate-approver-02", "clinical_lead") with { TenantId = tenantKey.ToString() };
        var monitor = TestSecurityContext.Identity("allocate-monitor-03", "medical_monitor") with { TenantId = tenantKey.ToString() };

        using HttpClient drafterClient = factory.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(drafter));
        using HttpClient approverClient = factory.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(approver));
        using HttpClient monitorClient = factory.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(monitor));

        // Fail-closed: static sysadmin without explicit DoA grant is denied (403).
        HttpResponseMessage ungrantedDraft = await drafterClient.PostAsJsonAsync(
            "/api/v1/allocate/randomization/schemes",
            new RandomizationSchemeDraftRequest(
                studyCode,
                "permuted_block",
                new Dictionary<string, int> { ["ARM-SECRET-DRUG"] = 1, ["ARM-SECRET-PLACEBO"] = 1 },
                BlockSizes: [2],
                SlotsPerStratum: 4),
            SnakeCaseJson,
            ct);
        ungrantedDraft.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Grant explicit study-scoped DoA capabilities.
        IGxPAuthorityStore authorityStore = factory.Services.GetRequiredService<IGxPAuthorityStore>();
        authorityStore.Grant(tenantKey, drafter.UserId, "allocate.randomization.write", studyCode);
        authorityStore.Grant(tenantKey, drafter.UserId, "allocate.supply.write", studyCode);
        authorityStore.Grant(tenantKey, approver.UserId, "allocate.randomization.approve", studyCode);
        authorityStore.Grant(tenantKey, approver.UserId, "allocate.randomization.write", studyCode);
        authorityStore.Grant(tenantKey, monitor.UserId, AllocateUnblindingVault.EmergencyUnblindCapability, studyCode);

        // 1. Draft governed scheme and verify response redacts plaintext arm names/ratios.
        using (var draftReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/allocate/randomization/schemes")
        {
            Content = JsonContent.Create(
                new RandomizationSchemeDraftRequest(
                    studyCode,
                    "permuted_block",
                    new Dictionary<string, int> { ["ARM-SECRET-DRUG"] = 1, ["ARM-SECRET-PLACEBO"] = 1 },
                    BlockSizes: [2],
                    SlotsPerStratum: 4,
                    RequiresKit: true),
                options: SnakeCaseJson),
        })
        {
            draftReq.Headers.Add("X-Change-Reason", "Integration test scheme draft");
            HttpResponseMessage draftResp = await drafterClient.SendAsync(draftReq, ct);
            draftResp.StatusCode.Should().Be(HttpStatusCode.Created);
            string rawSchemeJson = await draftResp.Content.ReadAsStringAsync(ct);
            rawSchemeJson.Should().NotContain("ARM-SECRET-DRUG");
            rawSchemeJson.Should().NotContain("ARM-SECRET-PLACEBO");
            RandomizationSchemeResponse? scheme = JsonSerializer.Deserialize<RandomizationSchemeResponse>(rawSchemeJson, SnakeCaseJson);
            scheme.Should().NotBeNull();
            scheme!.CohortCount.Should().Be(2);

            // 2. Dual-control approve scheme with second actor and X-Sig-Token.
            string approvePath = $"/api/v1/allocate/randomization/schemes/{scheme.Id:D}/approve";
            using var approveReq = new HttpRequestMessage(HttpMethod.Post, $"{approvePath}?studyCode={studyCode}");
            approveReq.Headers.Add("X-Change-Reason", "QA approved scheme v1");
            approveReq.Headers.Add(
                GatewayHeaders.SigToken,
                TestSecurityContext.CreateSigToken(approver.UserId, approvePath, "allocate.randomization.approve"));
            HttpResponseMessage approveResp = await approverClient.SendAsync(approveReq, ct);
            approveResp.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        // 3. Kit inventory seeding requires X-Sig-Token (allocate.rtsm.seed_inventory).
        var kitExpiry = new DateTimeOffset(2028, 6, 1, 0, 0, 0, TimeSpan.Zero);
        var seedPayload = new SeedInventoryRequest(
            studyCode,
            "SITE-01",
            [
                new IpKitSeedItem("KIT-IT-A1", "LOT-A1", kitExpiry, "AVAILABLE", null, null, "ARM-SECRET-DRUG"),
                new IpKitSeedItem("KIT-IT-P1", "LOT-P1", kitExpiry, "AVAILABLE", null, null, "ARM-SECRET-PLACEBO"),
            ]);

        HttpResponseMessage unsignedSeed = await drafterClient.PostAsJsonAsync(
            "/api/v1/allocate/rtsm/kits/seed-inventory", seedPayload, SnakeCaseJson, ct);
        unsignedSeed.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using (var signedSeedReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/allocate/rtsm/kits/seed-inventory")
        {
            Content = JsonContent.Create(seedPayload, options: SnakeCaseJson),
        })
        {
            signedSeedReq.Headers.Add(
                GatewayHeaders.SigToken,
                TestSecurityContext.CreateSigToken(drafter.UserId, "/api/v1/allocate/rtsm/kits/seed-inventory", "allocate.rtsm.seed_inventory"));
            HttpResponseMessage signedSeedResp = await drafterClient.SendAsync(signedSeedReq, ct);
            signedSeedResp.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        // 4. Randomize subject with X-Sig-Token and assert raw JSON contains zero arm details.
        RandomizationResponse? receipt;
        string randomizePath = $"/api/v1/allocate/subjects/{subjectCode}/randomize";
        using (var randReq = new HttpRequestMessage(HttpMethod.Post, randomizePath)
        {
            Content = JsonContent.Create(new RandomizeSubjectRequest(SiteCode: "SITE-01", StudyCode: studyCode), options: SnakeCaseJson),
        })
        {
            randReq.Headers.Add("X-Change-Reason", "Baseline visit randomization");
            randReq.Headers.Add(
                GatewayHeaders.SigToken,
                TestSecurityContext.CreateSigToken(approver.UserId, randomizePath, "allocate.randomization.subject"));
            HttpResponseMessage randResp = await approverClient.SendAsync(randReq, ct);
            randResp.StatusCode.Should().Be(HttpStatusCode.OK);
            string rawRandJson = await randResp.Content.ReadAsStringAsync(ct);
            rawRandJson.Should().NotContain("ARM-SECRET-DRUG");
            rawRandJson.Should().NotContain("ARM-SECRET-PLACEBO");
            rawRandJson.Should().NotContain("treatment_arm");
            receipt = JsonSerializer.Deserialize<RandomizationResponse>(rawRandJson, SnakeCaseJson);
        }

        receipt.Should().NotBeNull();
        receipt!.KitNumber.Should().BeOneOf("KIT-IT-A1", "KIT-IT-P1");

        // 5. Emergency unblinding without X-Sig-Token returns 401 Unauthorized.
        HttpResponseMessage unsignedUnblind = await monitorClient.PostAsJsonAsync(
            "/api/v1/allocate/unblinding/emergency",
            new EmergencyUnblindingRequest(
                tenantKey, studyCode, receipt.RandomizationId, "Spoofed Signer", "SAE emergency", "client-token", "Emergency"),
            SnakeCaseJson,
            ct);
        unsignedUnblind.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 6. Emergency unblinding missing reason with valid X-Sig-Token returns 400 Bad Request.
        using (var invalidReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/allocate/unblinding/emergency")
        {
            Content = JsonContent.Create(
                new EmergencyUnblindingRequest(tenantKey, studyCode, receipt.RandomizationId, "Spoofed Signer", "SAE emergency", "", ""),
                options: SnakeCaseJson),
        })
        {
            invalidReq.Headers.Add(
                GatewayHeaders.SigToken,
                TestSecurityContext.CreateSigToken(monitor.UserId, "/api/v1/allocate/unblinding/emergency", AllocateUnblindingVault.EmergencyUnblindCapability));
            HttpResponseMessage invalidUnblind = await monitorClient.SendAsync(invalidReq, ct);
            invalidUnblind.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        // 7. Valid authorized emergency unblinding with single-use X-Sig-Token succeeds, persists opaque notification,
        //    and derives signer identity from the verified token (ignoring spoofed body SignerDisplayName).
        string unblindSigToken = TestSecurityContext.CreateSigToken(
            monitor.UserId,
            "/api/v1/allocate/unblinding/emergency",
            AllocateUnblindingVault.EmergencyUnblindCapability);
        EmergencyUnblindingReceipt? unblinded;
        using (var validReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/allocate/unblinding/emergency")
        {
            Content = JsonContent.Create(
                new EmergencyUnblindingRequest(
                    tenantKey,
                    studyCode,
                    receipt.RandomizationId,
                    "Spoofed Body Signer",
                    "Life-threatening SAE requires immediate arm disclosure",
                    "spoofed-client-token",
                    "21 CFR Part 11 emergency unblinding",
                    "policy-v2"),
                options: SnakeCaseJson),
        })
        {
            validReq.Headers.Add(GatewayHeaders.SigToken, unblindSigToken);
            HttpResponseMessage validUnblind = await monitorClient.SendAsync(validReq, ct);
            validUnblind.StatusCode.Should().Be(HttpStatusCode.OK);
            unblinded = await validUnblind.Content.ReadFromJsonAsync<EmergencyUnblindingReceipt>(SnakeCaseJson, ct);
        }

        unblinded.Should().NotBeNull();
        unblinded!.TreatmentArm.Should().BeOneOf("ARM-SECRET-DRUG", "ARM-SECRET-PLACEBO");
        unblinded.SignatureReceiptId.Should().NotBeNullOrWhiteSpace();
        unblinded.SignatureHash.Should().HaveLength(64);
        unblinded.AuditBlockHash.Should().HaveLength(64);

        // 8. Replaying the same X-Sig-Token returns 401 Unauthorized and logs DENIED_REPLAY attempt.
        using (var replayReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/allocate/unblinding/emergency")
        {
            Content = JsonContent.Create(
                new EmergencyUnblindingRequest(
                    tenantKey, studyCode, receipt.RandomizationId, "Spoofed Signer", "Replay", "spoofed", "Replay"),
                options: SnakeCaseJson),
        })
        {
            replayReq.Headers.Add(GatewayHeaders.SigToken, unblindSigToken);
            HttpResponseMessage replayResp = await monitorClient.SendAsync(replayReq, ct);
            replayResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            AllocateDbContext db = scope.ServiceProvider.GetRequiredService<AllocateDbContext>();
            AllocateUnblindingEvent persistedEvent = await db.UnblindingEvents
                .AsNoTracking()
                .SingleAsync(e => e.Id == unblinded.UnblindingEventId, ct);
            persistedEvent.SignerDisplayName.Should().Be(monitor.UserId, "signer identity must come from verified X-Sig-Token, not body");

            AllocateUnblindingNotification persistedNotification = await db.UnblindingNotifications
                .AsNoTracking()
                .SingleAsync(n => n.UnblindingEventId == unblinded.UnblindingEventId, ct);
            persistedNotification.OpaqueReference.Should().NotContain("ARM-SECRET-DRUG");
            persistedNotification.OpaqueReference.Should().NotContain("ARM-SECRET-PLACEBO");
            persistedNotification.DueByUtc.Should().Be(persistedNotification.CommittedAtUtc.AddSeconds(60));

            (await db.UnblindingAttempts.AsNoTracking()
                .CountAsync(a => a.Decision == AllocateUnblindingAttempt.DecisionDeniedReplay, ct))
                .Should().BeGreaterThanOrEqualTo(1);
        }

        // 9. Oversight evidence endpoint requires explicit allocate.unblind.oversight grant and re-evaluates on revocation.
        HttpResponseMessage ungrantedEvidence = await monitorClient.GetAsync(
            $"/api/v1/allocate/unblinding/evidence/{unblinded.UnblindingEventId:D}?studyCode={studyCode}", ct);
        ungrantedEvidence.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        authorityStore.Grant(tenantKey, monitor.UserId, AllocateUnblindingVault.OversightEvidenceCapability, studyCode);
        HttpResponseMessage grantedEvidence = await monitorClient.GetAsync(
            $"/api/v1/allocate/unblinding/evidence/{unblinded.UnblindingEventId:D}?studyCode={studyCode}", ct);
        grantedEvidence.StatusCode.Should().Be(HttpStatusCode.OK);
        string rawEvidenceJson = await grantedEvidence.Content.ReadAsStringAsync(ct);
        rawEvidenceJson.Should().NotContain("ARM-SECRET-DRUG");
        rawEvidenceJson.Should().NotContain("ARM-SECRET-PLACEBO");

        // 10. Revoking study-scoped DoA authority causes immediate 403 Forbidden.
        authorityStore.Revoke(tenantKey, monitor.UserId, AllocateUnblindingVault.EmergencyUnblindCapability, studyCode);
        using var revokedReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/allocate/unblinding/emergency")
        {
            Content = JsonContent.Create(
                new EmergencyUnblindingRequest(
                    tenantKey, studyCode, receipt.RandomizationId, "Dr. Safety", "Post-revocation attempt", "tok", "Attempt"),
                options: SnakeCaseJson),
        };
        revokedReq.Headers.Add(
            GatewayHeaders.SigToken,
            TestSecurityContext.CreateSigToken(monitor.UserId, "/api/v1/allocate/unblinding/emergency", AllocateUnblindingVault.EmergencyUnblindCapability));
        HttpResponseMessage revokedResp = await monitorClient.SendAsync(revokedReq, ct);
        revokedResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    private static WebApplicationFactory<Cadence.Platform.Host.Program> CreateFactory()
    {
        string dbName = $"allocate-it-{Guid.NewGuid():N}";
        return new WebApplicationFactory<Cadence.Platform.Host.Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development").UseTestPlatformHostSettings().UseTestRandomizationKey();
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
                services.RemoveAll<IDbContextOptionsConfiguration<AllocateDbContext>>();
                services.RemoveAll<DbContextOptions<AllocateDbContext>>();
                services.RemoveAll<AllocateDbContext>();
                services.AddDbContext<AllocateDbContext>(options => options.UseInMemoryDatabase(dbName));
                services.Replace(ServiceDescriptor.Singleton<ISigTokenUseStore, ReplayCache>());
                services.Replace(ServiceDescriptor.Singleton<IGxPClinicalWriteLock, AllowAllIntegrationWriteLock>());
            });
        });
    }

    private sealed class AllowAllIntegrationWriteLock : IGxPClinicalWriteLock
    {
        public Task<bool> IsWritableAsync(string studyCode, string? siteCode, string? subjectCode, CancellationToken cancellationToken) =>
            Task.FromResult(true);
    }
}
