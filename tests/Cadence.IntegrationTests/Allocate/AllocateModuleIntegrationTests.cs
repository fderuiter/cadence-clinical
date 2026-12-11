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
using Cadence.Core.GxP.Persistence;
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
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Xunit;

namespace Cadence.IntegrationTests.Allocate;

/// <summary>
/// Integration tests for <see cref="AllocateModule"/> hosted in <c>Cadence.Platform.Host</c>,
/// verifying fail-closed 401/403 authorization for anonymous and non-Allocate roles,
/// blinded randomization responses exposing zero treatment arm fields, and governed emergency unblinding.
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
        ClinicalStudyId studyKey = ClinicalStudyId.New();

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
                $"/api/v1/allocate/allocations?studyKey={studyKey.Value:D}", ct);
            listResponse.StatusCode.Should().Be(HttpStatusCode.Forbidden, "role {0} must not access Allocate without capability", role);
        }
    }

    [Fact]
    [KernelRule("K-AUTH-4")]
    [KernelRule("K-PROV-1")]
    [KernelRule("K-TRUTH-1")]
    public async Task AllocateEndpoints_BlindedRandomizationReturnsZeroArmDetails_AndEmergencyUnblindingRequiresSignatureAndReason()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var factory = CreateFactory();
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalParticipantId participantKey = ClinicalParticipantId.New();

        var admin = TestSecurityContext.Identity("allocate-admin-01", "sysadmin") with { TenantId = tenantKey.ToString() };
        using HttpClient adminClient = factory.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(admin));

        // Fail-closed: static sysadmin without explicit DoA grant is denied (403).
        HttpResponseMessage ungrantedScheme = await adminClient.PostAsJsonAsync(
            "/api/v1/allocate/schemes",
            new RandomizationSchemeRegistration(
                tenantKey,
                studyKey,
                "SCHEME-UNGRANTED",
                4,
                [new TreatmentArmDefinition("ARM-1", "Drug 1", 1)],
                "Should fail without grant"),
            SnakeCaseJson,
            ct);
        ungrantedScheme.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Grant explicit study-scoped DoA capabilities.
        IGxPAuthorityStore authorityStore = factory.Services.GetRequiredService<IGxPAuthorityStore>();
        authorityStore.Grant(tenantKey, admin.UserId, "allocate.randomization.write", studyKey.ToString());
        authorityStore.Grant(tenantKey, admin.UserId, "allocate.randomization.read", studyKey.ToString());
        authorityStore.Grant(tenantKey, admin.UserId, AllocateUnblindingService.EmergencyUnblindCapability, studyKey.ToString());

        // 1. Register randomization scheme.
        HttpResponseMessage schemeResponse = await adminClient.PostAsJsonAsync(
            "/api/v1/allocate/schemes",
            new RandomizationSchemeRegistration(
                tenantKey,
                studyKey,
                "SCHEME-IT-01",
                4,
                [
                    new TreatmentArmDefinition("ARM-SECRET-DRUG", "Secret Drug 250mg", 1),
                    new TreatmentArmDefinition("ARM-SECRET-PLACEBO", "Secret Placebo", 1),
                ],
                "Integration test scheme registration"),
            SnakeCaseJson,
            ct);
        schemeResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        RandomizationSchemeSummary? scheme = await schemeResponse.Content.ReadFromJsonAsync<RandomizationSchemeSummary>(SnakeCaseJson, ct);
        scheme.Should().NotBeNull();

        // 2. Randomize participant and assert raw JSON contains zero arm codes or labels.
        HttpResponseMessage randResponse = await adminClient.PostAsJsonAsync(
            "/api/v1/allocate/randomizations",
            new RandomizationAssignmentRequest(
                tenantKey,
                studyKey,
                scheme!.SchemeId,
                participantKey,
                "STRATUM-01",
                "KIT-IT-9001",
                "Baseline visit randomization"),
            SnakeCaseJson,
            ct);
        randResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        string rawRandJson = await randResponse.Content.ReadAsStringAsync(ct);
        rawRandJson.Should().NotContain("ARM-SECRET-DRUG");
        rawRandJson.Should().NotContain("Secret Drug 250mg");
        rawRandJson.Should().NotContain("treatment_arm");

        RandomizationReceipt? receipt = JsonSerializer.Deserialize<RandomizationReceipt>(rawRandJson, SnakeCaseJson);
        receipt.Should().NotBeNull();
        receipt!.KitReference.Should().Be("KIT-IT-9001");

        // 3. Emergency unblinding without X-Sig-Token returns 401 Unauthorized.
        HttpResponseMessage unsignedUnblind = await adminClient.PostAsJsonAsync(
            "/api/v1/allocate/unblinding/emergency",
            new EmergencyUnblindingRequest(
                tenantKey, studyKey, receipt.AllocationId, "Spoofed Signer", "SAE emergency", "client-token", "Emergency"),
            SnakeCaseJson,
            ct);
        unsignedUnblind.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 4. Emergency unblinding missing reason with valid X-Sig-Token returns 400 Bad Request.
        using (var invalidReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/allocate/unblinding/emergency")
        {
            Content = JsonContent.Create(
                new EmergencyUnblindingRequest(tenantKey, studyKey, receipt.AllocationId, "Spoofed Signer", "SAE emergency", "", ""),
                options: SnakeCaseJson),
        })
        {
            invalidReq.Headers.Add(
                GatewayHeaders.SigToken,
                TestSecurityContext.CreateSigToken(admin.UserId, "/api/v1/allocate/unblinding/emergency", "EMERGENCY_UNBLIND"));
            HttpResponseMessage invalidUnblind = await adminClient.SendAsync(invalidReq, ct);
            invalidUnblind.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        // 5. Valid authorized emergency unblinding with single-use X-Sig-Token succeeds, persists opaque notification,
        //    and derives signer identity from the verified token (ignoring spoofed body SignerDisplayName).
        string unblindSigToken = TestSecurityContext.CreateSigToken(
            admin.UserId,
            "/api/v1/allocate/unblinding/emergency",
            "EMERGENCY_UNBLIND");
        EmergencyUnblindingReceipt? unblinded;
        using (var validReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/allocate/unblinding/emergency")
        {
            Content = JsonContent.Create(
                new EmergencyUnblindingRequest(
                    tenantKey,
                    studyKey,
                    receipt.AllocationId,
                    "Spoofed Body Signer",
                    "Life-threatening SAE requires immediate arm disclosure",
                    "spoofed-client-token",
                    "21 CFR Part 11 emergency unblinding"),
                options: SnakeCaseJson),
        })
        {
            validReq.Headers.Add(GatewayHeaders.SigToken, unblindSigToken);
            HttpResponseMessage validUnblind = await adminClient.SendAsync(validReq, ct);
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
            persistedEvent.SignerDisplayName.Should().Be(admin.UserId, "signer identity must come from verified X-Sig-Token, not body");

            AllocateUnblindingNotification persistedNotification = await db.UnblindingNotifications
                .AsNoTracking()
                .SingleAsync(n => n.UnblindingEventId == unblinded.UnblindingEventId, ct);
            persistedNotification.OpaqueReference.Should().NotContain("ARM-SECRET-DRUG");
            persistedNotification.DueByUtc.Should().Be(persistedNotification.CommittedAtUtc.AddSeconds(60));
        }

        // 6. Replaying the same X-Sig-Token returns 401 Unauthorized and records failed attempt in restricted evidence.
        using (var replayReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/allocate/unblinding/emergency")
        {
            Content = JsonContent.Create(
                new EmergencyUnblindingRequest(
                    tenantKey, studyKey, receipt.AllocationId, "Spoofed Signer", "Replay", "spoofed", "Replay"),
                options: SnakeCaseJson),
        })
        {
            replayReq.Headers.Add(GatewayHeaders.SigToken, unblindSigToken);
            HttpResponseMessage replayResp = await adminClient.SendAsync(replayReq, ct);
            replayResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            string replayBody = await replayResp.Content.ReadAsStringAsync(ct);
            replayBody.Should().NotContain("ARM-SECRET-DRUG").And.NotContain("ARM-SECRET-PLACEBO");
        }

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            AllocateDbContext db = scope.ServiceProvider.GetRequiredService<AllocateDbContext>();
            List<AllocateUnblindingAttempt> attempts = await db.UnblindingAttempts
                .AsNoTracking()
                .Where(a => a.TenantId == tenantKey && a.StudyKey == studyKey)
                .ToListAsync(ct);
            attempts.Should().Contain(a => a.Outcome == "REAUTHENTICATION_REQUIRED" && a.ActorId == admin.UserId);
            attempts.Should().OnlyContain(a => !a.FailureDetail.Contains("ARM-SECRET-DRUG", StringComparison.Ordinal));
        }

        // 7. Revoking study-scoped DoA authority causes immediate 403 Forbidden.
        authorityStore.Revoke(tenantKey, admin.UserId, AllocateUnblindingService.EmergencyUnblindCapability, studyKey.ToString());
        using var revokedReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/allocate/unblinding/emergency")
        {
            Content = JsonContent.Create(
                new EmergencyUnblindingRequest(
                    tenantKey, studyKey, receipt.AllocationId, "Dr. Safety", "Post-revocation attempt", "tok", "Attempt"),
                options: SnakeCaseJson),
        };
        revokedReq.Headers.Add(
            GatewayHeaders.SigToken,
            TestSecurityContext.CreateSigToken(admin.UserId, "/api/v1/allocate/unblinding/emergency", "EMERGENCY_UNBLIND"));
        HttpResponseMessage revokedResp = await adminClient.SendAsync(revokedReq, ct);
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
                services.RemoveAll<IDbContextOptionsConfiguration<CoreAuditDbContext>>();
                services.RemoveAll<DbContextOptions<CoreAuditDbContext>>();
                services.RemoveAll<CoreAuditDbContext>();
                services.AddDbContext<CoreAuditDbContext>(options =>
                {
                    options.UseInMemoryDatabase($"{dbName}-core-audit");
                    options.ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning));
                });
                services.Replace(ServiceDescriptor.Singleton<ISigTokenUseStore, ReplayCache>());
            });
        });
    }
}
