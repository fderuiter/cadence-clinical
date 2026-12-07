using System.Net;
using System.Net.Http;
using System.Threading.Tasks;

using Cadence.Testing.Security;

using FluentAssertions;

using Xunit;

namespace Cadence.E2ETests.E2E;

/// <summary>
/// E2E integration test suite for Atlas Site Compliance REST endpoints on <see cref="Cadence.Platform.Host.Program"/>.
/// Verifies site compliance summary retrieval and study key validation.
/// </summary>
public class SiteComplianceE2ETests : IClassFixture<PlatformHostE2EFactory>
{
    private readonly HttpClient _client;

    public SiteComplianceE2ETests(PlatformHostE2EFactory factory)
    {
        _client = factory.CreateSignedClient();
    }

    [Fact]
    public async Task GetSiteComplianceSummary_WhenSiteNotRecorded_ReturnsPendingNonCompliantStatus()
    {
        HttpResponseMessage response = await _client.GetAsync(
            "/api/v1/atlas/sites/NON_EXISTENT_SITE/compliance-status?study_id=STUDY-E2E-001",
            TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        string body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        body.Should().Contain("\"is_compliant\":false");
    }

    [Fact]
    public async Task GetSiteComplianceSummary_WithoutStudyKey_Returns400BadRequest()
    {
        HttpResponseMessage response = await _client.GetAsync(
            "/api/v1/atlas/sites/NON_EXISTENT_SITE/compliance-status",
            TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}
