using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Products.Folio.Contracts;
using Cadence.Testing;
using Cadence.Testing.Security;
using Cadence.TestSupport.Hosting;

using FluentAssertions;

using Xunit;

namespace Cadence.Products.Folio.IntegrationTests;

/// <summary>
/// Single-product HTTP integration tests for <see cref="FolioModule"/> hosted in <see cref="SingleProductTestHost"/>,
/// verifying fail-closed 401/403 authorization and retirement (404) of in-memory <c>/api/v1/folio/*</c> core EDC stubs
/// per <c>ADR-PLATFORM-20261209-folio-ecrf-canonical-edc-surface</c>.
/// </summary>
[Trait("Category", "Integration")]
public sealed class FolioModuleIntegrationTests
{
    private const string NonLiveConnection = "Host=localhost;Port=5432;Database=cadence_test;Username=cadence_test";

    /// <summary>Verifies Folio endpoints fail closed with 401/403 for anonymous and unauthorized callers.</summary>
    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task FolioEndpoints_FailClosedForAnonymousAndUnauthorizedCallers()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using SingleProductTestHost host = await SingleProductTestHost.StartAsync<FolioModule>(
            builder => builder.UseConnectionString(NonLiveConnection),
            ct);

        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalSiteId siteKey = ClinicalSiteId.New();
        ClinicalParticipantId participantKey = ClinicalParticipantId.New();

        var screenRequest = new FolioScreenSubjectRequest(
            tenantKey, studyKey, siteKey, participantKey, "SUBJ-UNAUTH", "Unauthorized attempt");

        using HttpClient anonymousClient = host.CreateClient();
        HttpResponseMessage anonResponse = await anonymousClient.PostAsJsonAsync(
            "/api/v1/folio/subjects/screen", screenRequest, FolioPostgresFixture.SnakeCaseJson, ct);
        anonResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var nonPrivileged = TestSecurityContext.Identity("cra-no-folio", "CRA") with { TenantId = tenantKey.ToString() };
        using HttpClient craClient = host.CreateSignedClient(nonPrivileged);
        HttpResponseMessage forbiddenResponse = await craClient.PostAsJsonAsync(
            "/api/v1/folio/subjects/screen", screenRequest, FolioPostgresFixture.SnakeCaseJson, ct);
        forbiddenResponse.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var eSourceRequest = new FolioESourceAttestationRequest(
            tenantKey, studyKey, Guid.CreateVersion7(), "EHR-R4", "EXT-UNAUTH", "{\"bp\":120}", "Dr. PI", "Unauthorized eSource");
        HttpResponseMessage anonESource = await anonymousClient.PostAsJsonAsync(
            "/api/v1/folio/esource", eSourceRequest, FolioPostgresFixture.SnakeCaseJson, ct);
        anonESource.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    /// <summary>Verifies all retired in-memory core EDC stub routes under /api/v1/folio/* return 404 Not Found.</summary>
    [Fact]
    [KernelRule("K-TRUTH-1")]
    public async Task RetiredInMemoryCoreEdcStubRoutes_Return404NotFound()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using SingleProductTestHost host = await SingleProductTestHost.StartAsync<FolioModule>(
            builder => builder.UseConnectionString(NonLiveConnection),
            ct);

        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        var admin = TestSecurityContext.Identity("folio-admin-01", "sysadmin") with { TenantId = tenantKey.ToString() };
        using HttpClient client = host.CreateSignedClient(admin);

        string[] retiredRoutes =
        [
            "/api/v1/folio/forms",
            "/api/v1/folio/forms/observations",
            "/api/v1/folio/forms/sign",
            "/api/v1/folio/edit-checks",
            "/api/v1/folio/queries",
            "/api/v1/folio/queries/answer",
            "/api/v1/folio/queries/close",
            "/api/v1/folio/sdv",
        ];

        foreach (string route in retiredRoutes)
        {
            HttpResponseMessage response = await client.PostAsJsonAsync(route, new { }, FolioPostgresFixture.SnakeCaseJson, ct);
            response.StatusCode.Should().Be(HttpStatusCode.NotFound, $"retired stub route '{route}' must not be mapped");
        }
    }
}
