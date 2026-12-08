using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;

using Cadence.Products.Beacon.Contracts;
using Cadence.Testing.Security;

using FluentAssertions;

using Xunit;

namespace Cadence.E2ETests.E2E;

/// <summary>
/// E2E integration test suite for Beacon Subject REST endpoints on <see cref="Cadence.Platform.Host.Program"/>.
/// Verifies subject creation, retrieval, and state transitions over black-box HTTP.
/// </summary>
public class SubjectE2ETests : IClassFixture<PlatformHostE2EFactory>
{
    private readonly PlatformHostE2EFactory _factory;
    private readonly HttpClient _client;

    public SubjectE2ETests(PlatformHostE2EFactory factory)
    {
        _factory = factory;
        _client = factory.CreateSignedClient(TestSecurityContext.DefaultIdentity with
        {
            SiteIds = ["SITE-101"],
            ChangeReason = "Initial participant screening enrollment for E2E verification",
        });
    }

    [Fact]
    public async Task GetSubjectDetail_WhenSubjectNotFound_Returns404NotFound()
    {
        HttpResponseMessage response = await _client.GetAsync("/api/v1/beacon/subjects/non-existent-subject-id", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task CreateSubject_WithValidPayload_Returns201AndIsRetrievable()
    {
        _factory.SkipUnlessPostgres();
        var request = new SubjectCreateRequest("SUBJ-E2E-999", "STUDY-E2E-001", "SITE-101");
        System.Threading.CancellationToken ct = TestContext.Current.CancellationToken;

        HttpResponseMessage created = await _client.PostAsJsonAsync("/api/v1/beacon/subjects", request, PlatformHostE2EFactory.JsonOptions, ct);
        HttpResponseMessage fetched = await _client.GetAsync("/api/v1/beacon/subjects/SUBJ-E2E-999", ct);

        created.StatusCode.Should().Be(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(ct));
        SubjectResponse? createdBody = await created.Content.ReadFromJsonAsync<SubjectResponse>(PlatformHostE2EFactory.JsonOptions, ct);
        createdBody.Should().NotBeNull();
        created.Headers.Location!.ToString().Should().Be($"/api/v1/beacon/subjects/{createdBody!.Id:D}");
        fetched.StatusCode.Should().Be(HttpStatusCode.OK);
        (await fetched.Content.ReadAsStringAsync(ct)).Should().Contain("SUBJ-E2E-999").And.Contain("STUDY-E2E-001");
    }
}
