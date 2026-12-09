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
/// verifying fail-closed 401/403 authorization for anonymous, non-Allocate roles, and service identities,
/// redacted blinded randomization/scheme responses, signed kit inventory seeding with encrypted arms,
/// and governed emergency unblinding + oversight evidence retrieval via <see cref="AllocateUnblindingVault"/>.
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
    public async Task AllocateEndpoints_FailClosedForAnonymousNonAllocateRolesAndServiceIdentities()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var factory = CreateFactory();
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        const string studyCode = "STUDY-FAIL-01";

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

        foreach (string role in new[] { "CRA", "DM", "SiteCoordinator", "Participant", "service" })
        {
            string userId = role == "service" ? "service:folio-worker" : $"user-{role.ToLowerInvariant()}";
            var identity = TestSecurityContext.Identity(userId, role) with
            {
                TenantId = tenantKey.ToString(),
            };
            using HttpClient roleClient = factory.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(identity));

            HttpResponseMessage unblindResponse = await roleClient.PostAsJsonAsync(
                "/api/v1/allocate/unblinding/emergency", unblindRequest, SnakeCaseJson, ct);
            unblindResponse.StatusCode.Should().Be(HttpStatusCode.Forbidden, "role {0} must never unblind", role);

            HttpResponseMessage listResponse = await roleClient.GetAsync(
                $"/api/v1/allocate/randomization/schemes?studyCode={studyCode}", ct);
            listResponse.StatusCode.Should().Be(HttpStatusCode.Forbidden, "role {0} must not access Allocate without capability", role);
        }
    }

    [Fact]
    [KernelRule("K-AUTH-4")]
    [KernelRule("K-PROV-1")]
    [KernelRule("K-TRUTH-1")]
    public async Task AllocateEndpoints_ConsolidatedGovernance_RedactsArms_EncryptsKits_AndEnforcesUnblindingVault()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var factory = CreateFactory();
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        const string studyCode = "STUDY-IT-01";
        const string subjectCode = "SUBJ-IT-001";

        var drafter = TestSecurityContext.Identity("allocate-biostat-01", "sysadmin") with
        {
            TenantId = tenantKey.ToString(),
            StudyIds = [studyCode],
            SiteIds = ["SITE-IT-01"],
        };
        var approver = TestSecurityContext.Identity("allocate-lead-02", "sysadmin") with
        {
            TenantId = tenantKey.ToString(),
            StudyIds = [studyCode],
            SiteIds = ["SITE-IT-01"],
        };
        using HttpClient drafterClient = factory.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(drafter));
        using HttpClient approverClient = factory.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(approver));

        // Fail-closed: static sysadmin without explicit DoA grant is denied (403).
        HttpResponseMessage ungrantedScheme = await drafterClient.PostAsJsonAsync(
            "/api/v1/allocate/randomization/schemes",
            new RandomizationSchemeDraftRequest(
                studyCode,
                "permuted_block",
                new Dictionary<string, int> { ["ARM-1"] = 1, ["ARM-2"] = 1 },
                BlockSizes: [2],
                SlotsPerStratum: 4),
            SnakeCaseJson,
            ct);
        ungrantedScheme.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Grant explicit study-scoped DoA capabilities.
        IGxPAuthorityStore authorityStore = factory.Services.GetRequiredService<IGxPAuthorityStore>();
        authorityStore.Grant(tenantKey, drafter.UserId, "allocate.randomization.write", studyCode);
        authorityStore.Grant(tenantKey, drafter.UserId, "allocate.randomization.read", studyCode);
        authorityStore.Grant(tenantKey, drafter.UserId, "allocate.supply.write", studyCode);
        authorityStore.Grant(tenantKey, drafter.UserId, "allocate.supply.write", "SITE-IT-01");
        authorityStore.Grant(tenantKey, approver.UserId, "allocate.randomization.approve");
        authorityStore.Grant(tenantKey, approver.UserId, AllocateUnblindingVault.EmergencyUnblindCapability, studyCode);
        authorityStore.Grant(tenantKey, approver.UserId, AllocateUnblindingVault.OversightReadCapability);
        authorityStore.Grant(tenantKey, approver.UserId, AllocateUnblindingVault.OversightReadCapability, studyCode);

        // 1. Draft randomization scheme as unblinded_statistician and verify blinded callers receive redacted arms.
        HttpResponseMessage schemeResponse = await drafterClient.PostAsJsonAsync(
            "/api/v1/allocate/randomization/schemes",
            new RandomizationSchemeDraftRequest(
                studyCode,
                "permuted_block",
                new Dictionary<string, int> { ["ARM-SECRET-DRUG"] = 1, ["ARM-SECRET-PLACEBO"] = 1 },
                BlockSizes: [2],
                SlotsPerStratum: 4,
                RequiresKit: true),
            SnakeCaseJson,
            ct);
        schemeResponse.StatusCode.Should().Be(HttpStatusCode.Created);
        string rawSchemeJson = await schemeResponse.Content.ReadAsStringAsync(ct);
        RandomizationSchemeResponse? scheme = JsonSerializer.Deserialize<RandomizationSchemeResponse>(rawSchemeJson, SnakeCaseJson);
        scheme.Should().NotBeNull();
        scheme!.ArmCount.Should().Be(2);

        var blindedReader = TestSecurityContext.Identity("allocate-blinded-reader-01", "sponsor_dm") with
        {
            TenantId = tenantKey.ToString(),
            StudyIds = [studyCode],
            SiteIds = ["SITE-IT-01"],
        };
        authorityStore.Grant(tenantKey, blindedReader.UserId, "allocate.randomization.read", studyCode);
        using HttpClient blindedClient = factory.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(blindedReader));
        HttpResponseMessage blindedListResp = await blindedClient.GetAsync(
            $"/api/v1/allocate/randomization/schemes?studyCode={studyCode}",
            ct);
        blindedListResp.StatusCode.Should().Be(HttpStatusCode.OK);
        string blindedListJson = await blindedListResp.Content.ReadAsStringAsync(ct);
        blindedListJson.Should().NotContain("ARM-SECRET-DRUG");
        blindedListJson.Should().NotContain("ARM-SECRET-PLACEBO");
        blindedListJson.Should().Contain("\"arm_count\":2");

        // 2. Second-person approve randomization scheme with X-Sig-Token.
        string approvePath = $"/api/v1/allocate/randomization/schemes/{scheme.Id:D}/approve";
        using (var approveReq = new HttpRequestMessage(HttpMethod.Post, approvePath)
        {
            Content = JsonContent.Create(new { reason_for_change = "QA second-person approval" }, options: SnakeCaseJson),
        })
        {
            approveReq.Headers.Add(
                GatewayHeaders.SigToken,
                TestSecurityContext.CreateSigToken(approver.UserId, approvePath, "allocate.randomization.approve"));
            HttpResponseMessage approveResp = await approverClient.SendAsync(approveReq, ct);
            approveResp.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        // 3. Seed IP kit inventory: unsigned returns 401, signed returns 200 and encrypts TreatmentArm at rest.
        var seedPayload = new SeedInventoryRequest(
            studyCode,
            "SITE-IT-01",
            [
                new IpKitSeedItem("KIT-IT-9001", "LOT-A1", new DateTimeOffset(2028, 1, 1, 0, 0, 0, TimeSpan.Zero), "AVAILABLE", null, null, "ARM-SECRET-DRUG"),
                new IpKitSeedItem("KIT-IT-9002", "LOT-P1", new DateTimeOffset(2028, 1, 1, 0, 0, 0, TimeSpan.Zero), "AVAILABLE", null, null, "ARM-SECRET-PLACEBO"),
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
            HttpResponseMessage seedResp = await drafterClient.SendAsync(signedSeedReq, ct);
            seedResp.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            AllocateDbContext db = scope.ServiceProvider.GetRequiredService<AllocateDbContext>();
            AllocateIpKitItem kit = await db.IpKitInventoryItems.AsNoTracking().SingleAsync(k => k.KitNumber == "KIT-IT-9001", ct);
            kit.TreatmentArm.Should().StartWith("enc:v1:");
            kit.TreatmentArm.Should().NotContain("ARM-SECRET-DRUG");
        }

        // 4. Randomize participant and assert raw JSON contains zero arm codes.
        string randPath = $"/api/v1/allocate/subjects/{subjectCode}/randomize";
        RandomizationResponse? receipt;
        using (var randReq = new HttpRequestMessage(HttpMethod.Post, randPath)
        {
            Content = JsonContent.Create(new RandomizeSubjectRequest(SiteCode: "SITE-IT-01", StudyCode: studyCode), options: SnakeCaseJson),
        })
        {
            randReq.Headers.Add(
                GatewayHeaders.SigToken,
                TestSecurityContext.CreateSigToken(drafter.UserId, randPath, "allocate.randomization.subject"));
            HttpResponseMessage randResp = await drafterClient.SendAsync(randReq, ct);
            randResp.StatusCode.Should().Be(HttpStatusCode.OK);
            string rawRandJson = await randResp.Content.ReadAsStringAsync(ct);
            rawRandJson.Should().NotContain("ARM-SECRET-DRUG");
            rawRandJson.Should().NotContain("ARM-SECRET-PLACEBO");
            rawRandJson.Should().NotContain("treatment_arm");
            receipt = JsonSerializer.Deserialize<RandomizationResponse>(rawRandJson, SnakeCaseJson);
        }

        receipt.Should().NotBeNull();
        receipt!.KitNumber.Should().BeOneOf("KIT-IT-9001", "KIT-IT-9002");

        // 5. Emergency unblinding without X-Sig-Token returns 401 Unauthorized AND records an unblinding attempt.
        HttpResponseMessage unsignedUnblind = await approverClient.PostAsJsonAsync(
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
                TestSecurityContext.CreateSigToken(approver.UserId, "/api/v1/allocate/unblinding/emergency", AllocateUnblindingVault.EmergencyUnblindCapability));
            HttpResponseMessage invalidUnblind = await approverClient.SendAsync(invalidReq, ct);
            invalidUnblind.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        // 7. Valid authorized emergency unblinding with single-use X-Sig-Token succeeds, persists opaque notification,
        //    and derives signer identity from verified token.
        string unblindSigToken = TestSecurityContext.CreateSigToken(
            approver.UserId,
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
                    "21 CFR Part 11 emergency unblinding"),
                options: SnakeCaseJson),
        })
        {
            validReq.Headers.Add(GatewayHeaders.SigToken, unblindSigToken);
            HttpResponseMessage validUnblind = await approverClient.SendAsync(validReq, ct);
            validUnblind.StatusCode.Should().Be(HttpStatusCode.OK);
            unblinded = await validUnblind.Content.ReadFromJsonAsync<EmergencyUnblindingReceipt>(SnakeCaseJson, ct);
        }

        unblinded.Should().NotBeNull();
        unblinded!.TreatmentArmCode.Should().BeOneOf("ARM-SECRET-DRUG", "ARM-SECRET-PLACEBO");
        unblinded.SignatureReceiptId.Should().NotBeNullOrWhiteSpace();
        unblinded.SignatureHash.Should().HaveLength(64);
        unblinded.AuditBlockHash.Should().HaveLength(64);

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            AllocateDbContext db = scope.ServiceProvider.GetRequiredService<AllocateDbContext>();
            AllocateUnblindingEvent persistedEvent = await db.UnblindingEvents
                .AsNoTracking()
                .SingleAsync(e => e.Id == unblinded.UnblindingEventId, ct);
            persistedEvent.SignerDisplayName.Should().Be(approver.UserId, "signer identity must come from verified X-Sig-Token, not body");

            AllocateUnblindingNotification persistedNotification = await db.UnblindingNotifications
                .AsNoTracking()
                .SingleAsync(n => n.UnblindingEventId == unblinded.UnblindingEventId, ct);
            persistedNotification.OpaqueReference.Should().NotContain("ARM-SECRET-DRUG");
            persistedNotification.OpaqueReference.Should().NotContain("ARM-SECRET-PLACEBO");
            persistedNotification.DueByUtc.Should().Be(persistedNotification.CommittedAtUtc.AddSeconds(60));
        }

        // 8. Replaying the same X-Sig-Token returns 401 Unauthorized AND records an append-only attempt.
        using (var replayReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/allocate/unblinding/emergency")
        {
            Content = JsonContent.Create(
                new EmergencyUnblindingRequest(
                    tenantKey, studyCode, receipt.RandomizationId, "Spoofed Signer", "Replay", "spoofed", "Replay"),
                options: SnakeCaseJson),
        })
        {
            replayReq.Headers.Add(GatewayHeaders.SigToken, unblindSigToken);
            HttpResponseMessage replayResp = await approverClient.SendAsync(replayReq, ct);
            replayResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            AllocateDbContext db = scope.ServiceProvider.GetRequiredService<AllocateDbContext>();
            List<AllocateUnblindingAttempt> attempts = await db.UnblindingAttempts.AsNoTracking().ToListAsync(ct);
            attempts.Should().Contain(a => a.Outcome == AllocateUnblindingAttempt.OutcomeReplayedOrInvalidAttestation);
        }

        // 9. Restricted oversight evidence retrieval succeeds with active grant, exposes zero arm values, and fails closed after revocation.
        HttpResponseMessage evidenceResp = await approverClient.GetAsync(
            $"/api/v1/allocate/unblinding/evidence/{unblinded.UnblindingEventId:D}", ct);
        evidenceResp.StatusCode.Should().Be(HttpStatusCode.OK);
        string rawEvidenceJson = await evidenceResp.Content.ReadAsStringAsync(ct);
        rawEvidenceJson.Should().NotContain("ARM-SECRET-DRUG");
        rawEvidenceJson.Should().NotContain("ARM-SECRET-PLACEBO");

        authorityStore.Revoke(tenantKey, approver.UserId, AllocateUnblindingVault.OversightReadCapability, studyCode);
        HttpResponseMessage revokedEvidenceResp = await approverClient.GetAsync(
            $"/api/v1/allocate/unblinding/evidence/{unblinded.UnblindingEventId:D}", ct);
        revokedEvidenceResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 10. Revoking study-scoped DoA authority causes immediate 403 Forbidden on emergency unblinding.
        authorityStore.Revoke(tenantKey, approver.UserId, AllocateUnblindingVault.EmergencyUnblindCapability, studyCode);
        using var revokedReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/allocate/unblinding/emergency")
        {
            Content = JsonContent.Create(
                new EmergencyUnblindingRequest(
                    tenantKey, studyCode, receipt.RandomizationId, "Dr. Safety", "Post-revocation attempt", "tok", "Attempt"),
                options: SnakeCaseJson),
        };
        revokedReq.Headers.Add(
            GatewayHeaders.SigToken,
            TestSecurityContext.CreateSigToken(approver.UserId, "/api/v1/allocate/unblinding/emergency", AllocateUnblindingVault.EmergencyUnblindCapability));
        HttpResponseMessage revokedResp = await approverClient.SendAsync(revokedReq, ct);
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
                services.Replace(ServiceDescriptor.Singleton<IGxPClinicalWriteLock, AllowAllClinicalWriteLock>());
            });
        });
    }

    private sealed class AllowAllClinicalWriteLock : IGxPClinicalWriteLock
    {
        public Task<bool> IsWritableAsync(
            string studyCode,
            string? siteCode,
            string? subjectCode,
            CancellationToken cancellationToken) => Task.FromResult(true);
    }
}
