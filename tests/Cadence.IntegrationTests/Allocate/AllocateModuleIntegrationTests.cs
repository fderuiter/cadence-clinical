using System;
using System.Collections.Generic;
using System.Linq;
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
/// verifying fail-closed 401/403 authorization for anonymous, non-Allocate roles, and product service identities,
/// blinded randomization responses exposing zero treatment arm fields, encrypted IP kit seeding with
/// <c>X-Sig-Token</c>, governed emergency unblinding with append-only attempt evidence, and oversight evidence re-authorization.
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
    public async Task AllocateEndpoints_FailClosedForAnonymousNonAllocateRolesAndProductServiceIdentities()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var factory = CreateFactory();
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        string studyCode = studyKey.ToString();

        var unblindRequest = new EmergencyUnblindingRequest(
            tenantKey,
            studyKey,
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

            HttpResponseMessage listResponse = await roleClient.GetAsync(
                $"/api/v1/allocate/randomization/allocations?study_code={Uri.EscapeDataString(studyCode)}", ct);
            listResponse.StatusCode.Should().Be(HttpStatusCode.Forbidden, "role {0} must not access Allocate without capability", role);
        }

        // Ordinary product service identities are denied even if granted the capability.
        IGxPAuthorityStore authorityStore = factory.Services.GetRequiredService<IGxPAuthorityStore>();
        foreach (string svcId in new[] { "svc:folio", "svc:beacon", "svc:vigil", "service:lens" })
        {
            authorityStore.Grant(tenantKey, svcId, AllocateUnblindingVault.EmergencyUnblindCapability, studyCode);
            var svcIdentity = TestSecurityContext.Identity(svcId, "service") with { TenantId = tenantKey.ToString() };
            using HttpClient svcClient = factory.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(svcIdentity));
            using var svcReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/allocate/unblinding/emergency")
            {
                Content = JsonContent.Create(unblindRequest, options: SnakeCaseJson),
            };
            svcReq.Headers.Add(
                GatewayHeaders.SigToken,
                TestSecurityContext.CreateSigToken(svcId, "/api/v1/allocate/unblinding/emergency", AllocateUnblindingVault.EmergencyUnblindCapability));
            HttpResponseMessage svcResp = await svcClient.SendAsync(svcReq, ct);
            svcResp.StatusCode.Should().Be(HttpStatusCode.Forbidden, "product service identity {0} must never unblind", svcId);
        }
    }

    [Fact]
    [KernelRule("K-AUTH-4")]
    [KernelRule("K-PROV-1")]
    [KernelRule("K-TRUTH-1")]
    public async Task AllocateEndpoints_GovernedRandomizationEncryptedKitSeedingAndEmergencyUnblindingVault_EnforceBlindingAndAttestation()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var factory = CreateFactory();
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        string studyCode = studyKey.ToString();

        var drafter = TestSecurityContext.Identity("allocate-drafter-01", "sysadmin") with { TenantId = tenantKey.ToString() };
        var approver = TestSecurityContext.Identity("allocate-approver-02", "unblinded_statistician") with { TenantId = tenantKey.ToString() };
        var oversight = TestSecurityContext.Identity("allocate-oversight-03", "idmc") with { TenantId = tenantKey.ToString() };

        using HttpClient drafterClient = factory.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(drafter));
        using HttpClient approverClient = factory.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(approver));
        using HttpClient oversightClient = factory.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(oversight));

        // Fail-closed: static sysadmin without explicit DoA grant is denied (403).
        HttpResponseMessage ungrantedScheme = await drafterClient.PostAsJsonAsync(
            "/api/v1/allocate/randomization/schemes",
            new RandomizationSchemeDraftRequest(
                studyCode,
                "permuted_block",
                new Dictionary<string, int> { ["ARM-1"] = 1 },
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
        authorityStore.Grant(tenantKey, drafter.UserId, AllocateUnblindingVault.EmergencyUnblindCapability, studyCode);
        authorityStore.Grant(tenantKey, approver.UserId, "allocate.randomization.approve", studyCode);
        authorityStore.Grant(tenantKey, oversight.UserId, AllocateUnblindingVault.UnblindingOversightReadCapability, studyCode);

        // 1. Draft governed randomization scheme and assert response exposes arm_count (zero plaintext arm names).
        HttpResponseMessage schemeResponse = await drafterClient.PostAsJsonAsync(
            "/api/v1/allocate/randomization/schemes",
            new RandomizationSchemeDraftRequest(
                studyCode,
                "permuted_block",
                new Dictionary<string, int>
                {
                    ["ARM-SECRET-DRUG"] = 1,
                    ["ARM-SECRET-PLACEBO"] = 1,
                },
                BlockSizes: [2],
                SlotsPerStratum: 4),
            SnakeCaseJson,
            ct);
        schemeResponse.StatusCode.Should().Be(HttpStatusCode.Created);
        string rawSchemeJson = await schemeResponse.Content.ReadAsStringAsync(ct);
        rawSchemeJson.Should().NotContain("ARM-SECRET-DRUG");
        rawSchemeJson.Should().NotContain("ARM-SECRET-PLACEBO");
        RandomizationSchemeResponse? scheme = JsonSerializer.Deserialize<RandomizationSchemeResponse>(rawSchemeJson, SnakeCaseJson);
        scheme.Should().NotBeNull();
        scheme!.ArmCount.Should().Be(2);

        // 2. Approve scheme with second-person authority + single-use X-Sig-Token.
        string approvePath = $"/api/v1/allocate/randomization/schemes/{scheme.Id:D}/approve";
        using (var approveReq = new HttpRequestMessage(HttpMethod.Post, $"{approvePath}?study_code={Uri.EscapeDataString(studyCode)}")
        {
            Content = JsonContent.Create(new { reason_for_change = "Second-person approval" }, options: SnakeCaseJson),
        })
        {
            approveReq.Headers.Add(
                GatewayHeaders.SigToken,
                TestSecurityContext.CreateSigToken(approver.UserId, approvePath, "allocate.randomization.approve"));
            HttpResponseMessage approveResp = await approverClient.SendAsync(approveReq, ct);
            approveResp.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        // 3. Seed IP kit inventory requires X-Sig-Token and encrypts TreatmentArm at rest.
        DateTimeOffset kitExpiry = new(2027, 6, 1, 0, 0, 0, TimeSpan.Zero);
        var seedPayload = new SeedInventoryRequest(
            studyCode,
            "SITE-01",
            [
                new IpKitSeedItem("KIT-IT-9001", "LOT-A1", kitExpiry, "AVAILABLE", null, null, "ARM-SECRET-DRUG"),
                new IpKitSeedItem("KIT-IT-9002", "LOT-A2", kitExpiry, "AVAILABLE", null, null, "ARM-SECRET-PLACEBO"),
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

        // 4. Randomize participant and assert raw JSON contains zero arm codes or labels.
        string randomizePath = "/api/v1/allocate/subjects/SUBJ-IT-001/randomize";
        RandomizationResponse? receipt;
        using (var randReq = new HttpRequestMessage(HttpMethod.Post, randomizePath)
        {
            Content = JsonContent.Create(
                new RandomizeSubjectRequest(
                    StratificationFactors: null,
                    SiteCode: "SITE-01",
                    StudyCode: studyCode,
                    ReasonForChange: "Baseline visit randomization"),
                options: SnakeCaseJson),
        })
        {
            randReq.Headers.Add(
                GatewayHeaders.SigToken,
                TestSecurityContext.CreateSigToken(drafter.UserId, randomizePath, "allocate.randomization.subject"));
            HttpResponseMessage randResponse = await drafterClient.SendAsync(randReq, ct);
            randResponse.StatusCode.Should().Be(HttpStatusCode.OK);
            string rawRandJson = await randResponse.Content.ReadAsStringAsync(ct);
            rawRandJson.Should().NotContain("ARM-SECRET-DRUG");
            rawRandJson.Should().NotContain("ARM-SECRET-PLACEBO");
            rawRandJson.Should().NotContain("treatment_arm");
            receipt = JsonSerializer.Deserialize<RandomizationResponse>(rawRandJson, SnakeCaseJson);
        }

        receipt.Should().NotBeNull();
        receipt!.SubjectCode.Should().Be("SUBJ-IT-001");

        // 5. Emergency unblinding without X-Sig-Token returns 401 Unauthorized and persists failed attempt.
        HttpResponseMessage unsignedUnblind = await drafterClient.PostAsJsonAsync(
            "/api/v1/allocate/unblinding/emergency",
            new EmergencyUnblindingRequest(
                tenantKey, studyKey, receipt.RandomizationId, "Spoofed Signer", "SAE emergency", "client-token", "Emergency"),
            SnakeCaseJson,
            ct);
        unsignedUnblind.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 6. Emergency unblinding missing reason with valid X-Sig-Token returns 400 Bad Request.
        using (var invalidReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/allocate/unblinding/emergency")
        {
            Content = JsonContent.Create(
                new EmergencyUnblindingRequest(tenantKey, studyKey, receipt.RandomizationId, "Spoofed Signer", "SAE emergency", "", ""),
                options: SnakeCaseJson),
        })
        {
            invalidReq.Headers.Add(
                GatewayHeaders.SigToken,
                TestSecurityContext.CreateSigToken(drafter.UserId, "/api/v1/allocate/unblinding/emergency", AllocateUnblindingVault.EmergencyUnblindCapability));
            HttpResponseMessage invalidUnblind = await drafterClient.SendAsync(invalidReq, ct);
            invalidUnblind.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        // 7. Valid authorized emergency unblinding with single-use X-Sig-Token succeeds, persists opaque notification,
        //    and derives signer identity from the verified token (ignoring spoofed body SignerDisplayName).
        string unblindSigToken = TestSecurityContext.CreateSigToken(
            drafter.UserId,
            "/api/v1/allocate/unblinding/emergency",
            AllocateUnblindingVault.EmergencyUnblindCapability);
        EmergencyUnblindingReceipt? unblinded;
        using (var validReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/allocate/unblinding/emergency")
        {
            Content = JsonContent.Create(
                new EmergencyUnblindingRequest(
                    tenantKey,
                    studyKey,
                    receipt.RandomizationId,
                    "Spoofed Body Signer",
                    "Life-threatening SAE requires immediate arm disclosure",
                    "spoofed-client-token",
                    "21 CFR Part 11 emergency unblinding",
                    PolicyVersion: "policy-v3",
                    ApprovalsSummary: "Medical Monitor"),
                options: SnakeCaseJson),
        })
        {
            validReq.Headers.Add(GatewayHeaders.SigToken, unblindSigToken);
            HttpResponseMessage validUnblind = await drafterClient.SendAsync(validReq, ct);
            validUnblind.StatusCode.Should().Be(HttpStatusCode.OK);
            unblinded = await validUnblind.Content.ReadFromJsonAsync<EmergencyUnblindingReceipt>(SnakeCaseJson, ct);
        }

        unblinded.Should().NotBeNull();
        unblinded!.TreatmentArmCode.Should().BeOneOf("ARM-SECRET-DRUG", "ARM-SECRET-PLACEBO");
        unblinded.SubjectCode.Should().Be("SUBJ-IT-001");
        unblinded.SignatureReceiptId.Should().NotBeNullOrWhiteSpace();
        unblinded.SignatureHash.Should().HaveLength(64);
        unblinded.AuditBlockHash.Should().HaveLength(64);

        // 8. Replaying the same X-Sig-Token returns 401 Unauthorized and records REPLAYED_ATTESTATION in allocate_unblinding_attempts.
        using (var replayReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/allocate/unblinding/emergency")
        {
            Content = JsonContent.Create(
                new EmergencyUnblindingRequest(
                    tenantKey, studyKey, receipt.RandomizationId, "Spoofed Signer", "Replay", "spoofed", "Replay"),
                options: SnakeCaseJson),
        })
        {
            replayReq.Headers.Add(GatewayHeaders.SigToken, unblindSigToken);
            HttpResponseMessage replayResp = await drafterClient.SendAsync(replayReq, ct);
            replayResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            string replayBody = await replayResp.Content.ReadAsStringAsync(ct);
            replayBody.Should().NotContain("ARM-SECRET-DRUG").And.NotContain("ARM-SECRET-PLACEBO");
        }

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            AllocateDbContext db = scope.ServiceProvider.GetRequiredService<AllocateDbContext>();
            AllocateUnblindingEvent persistedEvent = await db.UnblindingEvents
                .AsNoTracking()
                .SingleAsync(e => e.Id == unblinded.UnblindingEventId, ct);
            persistedEvent.SignerDisplayName.Should().Be(drafter.UserId, "signer identity must come from verified X-Sig-Token, not body");

            AllocateUnblindingNotification persistedNotification = await db.UnblindingNotifications
                .AsNoTracking()
                .SingleAsync(n => n.UnblindingEventId == unblinded.UnblindingEventId, ct);
            persistedNotification.OpaqueReference.Should().NotContain("ARM-SECRET-DRUG");
            persistedNotification.OpaqueReference.Should().NotContain("ARM-SECRET-PLACEBO");
            persistedNotification.DueByUtc.Should().Be(persistedNotification.CommittedAtUtc.AddSeconds(60));

            List<AllocateUnblindingAttempt> attempts = await db.UnblindingAttempts
                .AsNoTracking()
                .Where(a => a.AllocationId == receipt.RandomizationId)
                .ToListAsync(ct);
            attempts.Should().Contain(a => a.Outcome == AllocateUnblindingAttempt.OutcomeMissingAttestation);
            attempts.Should().Contain(a => a.Outcome == AllocateUnblindingAttempt.OutcomeGranted);
            attempts.Should().Contain(a => a.Outcome == AllocateUnblindingAttempt.OutcomeReplayedAttestation);
            attempts.Should().OnlyContain(a =>
                !a.FailureCode.Contains("ARM-SECRET-DRUG", StringComparison.Ordinal)
                && !a.FailureDetail.Contains("ARM-SECRET-DRUG", StringComparison.Ordinal));

            List<AllocateIpKitItem> kits = await db.IpKitInventoryItems.AsNoTracking().ToListAsync(ct);
            kits.Should().HaveCount(2);
            kits.Should().OnlyContain(k => k.TreatmentArm != null && k.TreatmentArm.StartsWith("enc:v1:", StringComparison.Ordinal));
        }

        // 9. Restricted oversight evidence endpoint requires current authority and fails closed after revocation.
        HttpResponseMessage oversightResp = await oversightClient.GetAsync(
            $"/api/v1/allocate/unblinding/evidence/{unblinded.UnblindingEventId:D}?study_code={Uri.EscapeDataString(studyCode)}", ct);
        oversightResp.StatusCode.Should().Be(HttpStatusCode.OK);
        RestrictedUnblindingEvidence? evidence = await oversightResp.Content.ReadFromJsonAsync<RestrictedUnblindingEvidence>(SnakeCaseJson, ct);
        evidence.Should().NotBeNull();
        evidence!.PolicyVersion.Should().Be("policy-v3");

        authorityStore.Revoke(tenantKey, oversight.UserId, AllocateUnblindingVault.UnblindingOversightReadCapability, studyCode);
        HttpResponseMessage revokedOversightResp = await oversightClient.GetAsync(
            $"/api/v1/allocate/unblinding/evidence/{unblinded.UnblindingEventId:D}?study_code={Uri.EscapeDataString(studyCode)}", ct);
        revokedOversightResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 10. Revoking study-scoped DoA authority causes immediate 403 Forbidden.
        authorityStore.Revoke(tenantKey, drafter.UserId, AllocateUnblindingVault.EmergencyUnblindCapability, studyCode);
        using var revokedReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/allocate/unblinding/emergency")
        {
            Content = JsonContent.Create(
                new EmergencyUnblindingRequest(
                    tenantKey, studyKey, receipt.RandomizationId, "Dr. Safety", "Post-revocation attempt", "tok", "Attempt"),
                options: SnakeCaseJson),
        };
        revokedReq.Headers.Add(
            GatewayHeaders.SigToken,
            TestSecurityContext.CreateSigToken(drafter.UserId, "/api/v1/allocate/unblinding/emergency", AllocateUnblindingVault.EmergencyUnblindCapability));
        HttpResponseMessage revokedResp = await drafterClient.SendAsync(revokedReq, ct);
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
                services.Replace(ServiceDescriptor.Singleton<IGxPClinicalWriteLock, PermissiveClinicalWriteLock>());
            });
        });
    }

    private sealed class PermissiveClinicalWriteLock : IGxPClinicalWriteLock
    {
        public Task<bool> IsWritableAsync(string studyCode, string? siteCode, string? subjectCode, CancellationToken cancellationToken) =>
            Task.FromResult(true);
    }
}
