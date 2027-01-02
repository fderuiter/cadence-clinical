using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Signatures;
using Cadence.Database.Signatures;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;
using Cadence.UnitTests.TestSupport;

using FluentAssertions;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.UnitTests.PlatformHost;

/// <summary>
/// Verifies that <c>POST /api/v1/core/authority/evaluate</c> allows site- and study-scoped callers to evaluate
/// their own GxP capabilities without holding tenant-wide <c>core.authority.read</c>, returning HTTP 200 with
/// accurate per-capability booleans for active and revoked site grants (WORK-NFR-701).
/// </summary>
public sealed class CoreAuthorityEvaluateEndpointTests
{
    private static readonly JsonSerializerOptions SnakeCaseJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    [Fact]
    [Trait("Category", "GxP_OQ")]
    [GxPRequirement("WORK-NFR-701")]
    public async Task SiteScopedInvestigator_EvaluatesOwnSiteGrants_Returns200TrueForActiveAnd200FalseForRevoked()
    {
        var ct = TestContext.Current.CancellationToken;
        await using WebApplicationFactory<Cadence.Platform.Host.Program> factory = CreateHostFactory();

        ClinicalTenantId tenantId = ClinicalTenantId.New();
        var investigator = TestSecurityContext.Identity("investigator-site-101", "site_investigator") with
        {
            TenantId = tenantId.ToString(),
        };

        IGxPAuthorityStore authorityStore = factory.Services.GetRequiredService<IGxPAuthorityStore>();
        // Grant ONLY site-scoped capability on SITE-101 and SITE-202; deliberately NO tenant-wide core.authority.read.
        authorityStore.Grant(tenantId, investigator.UserId, "folio.subjects.read", scopeKey: "SITE-101");
        authorityStore.Grant(tenantId, investigator.UserId, "folio.subjects.read", scopeKey: "SITE-202");
        authorityStore.Revoke(tenantId, investigator.UserId, "folio.subjects.read", scopeKey: "SITE-202");

        using HttpClient client = factory.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(investigator));

        using HttpResponseMessage activeSiteResponse = await client.PostAsJsonAsync(
            "/api/v1/core/authority/evaluate",
            new
            {
                capabilities = new[] { "folio.subjects.read", "assure.lock.enforce" },
                site_code = "SITE-101",
            },
            ct);

        activeSiteResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        EvaluateBatchDto? activePayload = await activeSiteResponse.Content.ReadFromJsonAsync<EvaluateBatchDto>(SnakeCaseJson, ct);
        activePayload.Should().NotBeNull();
        activePayload!.ActorId.Should().Be(investigator.UserId);
        activePayload.ScopeKey.Should().Be("SITE-101");
        activePayload.Capabilities.Should().ContainKey("folio.subjects.read").WhoseValue.Should().BeTrue();
        activePayload.Capabilities.Should().ContainKey("assure.lock.enforce").WhoseValue.Should().BeFalse();

        using HttpResponseMessage revokedSiteResponse = await client.PostAsJsonAsync(
            "/api/v1/core/authority/evaluate",
            new
            {
                capabilities = new[] { "folio.subjects.read" },
                site_code = "SITE-202",
            },
            ct);

        revokedSiteResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        EvaluateBatchDto? revokedPayload = await revokedSiteResponse.Content.ReadFromJsonAsync<EvaluateBatchDto>(SnakeCaseJson, ct);
        revokedPayload.Should().NotBeNull();
        revokedPayload!.ScopeKey.Should().Be("SITE-202");
        revokedPayload.Capabilities.Should().ContainKey("folio.subjects.read").WhoseValue.Should().BeFalse();
    }

    [Fact]
    [GxPRequirement("WORK-NFR-701")]
    public async Task UnsignedCaller_CallingAuthorityEvaluate_IsRejectedWith401()
    {
        var ct = TestContext.Current.CancellationToken;
        await using WebApplicationFactory<Cadence.Platform.Host.Program> factory = CreateHostFactory();

        using HttpClient unsignedClient = factory.CreateClient();
        using HttpResponseMessage response = await unsignedClient.PostAsJsonAsync(
            "/api/v1/core/authority/evaluate",
            new { capabilities = new[] { "folio.subjects.read" }, site_code = "SITE-101" },
            ct);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    private static WebApplicationFactory<Cadence.Platform.Host.Program> CreateHostFactory() =>
        new WebApplicationFactory<Cadence.Platform.Host.Program>().WithWebHostBuilder(builder => builder
            .UseTestGatewaySecret()
            .UseTestDemographicsKey().UseTestRandomizationKey().UseTestCgtBarcodeKey()
            .UseTestBiometricLivenessKey().UseTestBeaconComprehensionKey()
            .UseTestPostgresConnectionString()
            .UseSetting("PlatformHost:EnableKernelPersistence", "false")
            .UseSetting(SigTokenRetentionOptions.AuditRetentionFloorDaysEnvironmentVariable, "9125")
            .ConfigureTestServices(services => services.RemoveBackgroundHostedServices()));

    private sealed record EvaluateBatchDto(
        string ActorId,
        string TenantCode,
        string? ScopeKey,
        Dictionary<string, bool> Capabilities);
}
