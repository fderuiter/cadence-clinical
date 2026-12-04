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
using Cadence.Products.Allocate;
using Cadence.Products.Allocate.Contracts;
using Cadence.Testing;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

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

        // 3. Emergency unblinding missing reason or step-up token returns 400 Bad Request.
        HttpResponseMessage invalidUnblind = await adminClient.PostAsJsonAsync(
            "/api/v1/allocate/unblinding/emergency",
            new EmergencyUnblindingRequest(
                tenantKey, studyKey, receipt.AllocationId, "Dr. Safety", "SAE emergency", "", ""),
            SnakeCaseJson,
            ct);
        invalidUnblind.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 4. Valid authorized emergency unblinding returns Part 11 signature receipt + treatment arm.
        HttpResponseMessage validUnblind = await adminClient.PostAsJsonAsync(
            "/api/v1/allocate/unblinding/emergency",
            new EmergencyUnblindingRequest(
                tenantKey,
                studyKey,
                receipt.AllocationId,
                "Dr. Safety Officer",
                "Life-threatening SAE requires immediate arm disclosure",
                "MFA-STEPUP-IT-42",
                "21 CFR Part 11 emergency unblinding"),
            SnakeCaseJson,
            ct);
        validUnblind.StatusCode.Should().Be(HttpStatusCode.OK);
        EmergencyUnblindingReceipt? unblinded = await validUnblind.Content.ReadFromJsonAsync<EmergencyUnblindingReceipt>(SnakeCaseJson, ct);
        unblinded.Should().NotBeNull();
        unblinded!.TreatmentArmCode.Should().Be("ARM-SECRET-DRUG");
        unblinded.SignatureReceiptId.Should().NotBeNullOrWhiteSpace();
        unblinded.SignatureHash.Should().HaveLength(64);
        unblinded.AuditBlockHash.Should().HaveLength(64);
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
                services.AddCadenceProductModule<AllocateModule>(context.Configuration);
            });
        });
}
