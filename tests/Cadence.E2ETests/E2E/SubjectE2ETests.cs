using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Database.Tenancy;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Persistence;
using Cadence.Testing;
using Cadence.Testing.Security;

using FluentAssertions;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.E2ETests.E2E;

/// <summary>
/// E2E integration test suite for Beacon Subject REST endpoints on <see cref="Cadence.Platform.Host.Program"/>.
/// Verifies subject creation, pseudonymous reads, audited PII reveal, and state transitions over black-box HTTP.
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
            Roles = ["crc"],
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
        CancellationToken ct = TestContext.Current.CancellationToken;

        HttpResponseMessage created = await _client.PostAsJsonAsync("/api/v1/beacon/subjects", request, PlatformHostE2EFactory.JsonOptions, ct);
        HttpResponseMessage fetched = await _client.GetAsync("/api/v1/beacon/subjects/SUBJ-E2E-999", ct);

        created.StatusCode.Should().Be(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(ct));
        SubjectResponse? createdBody = await created.Content.ReadFromJsonAsync<SubjectResponse>(PlatformHostE2EFactory.JsonOptions, ct);
        createdBody.Should().NotBeNull();
        created.Headers.Location!.ToString().Should().Be($"/api/v1/beacon/subjects/{createdBody!.Id:D}");
        fetched.StatusCode.Should().Be(HttpStatusCode.OK);
        (await fetched.Content.ReadAsStringAsync(ct)).Should().Contain("SUBJ-E2E-999").And.Contain("STUDY-E2E-001");
    }

    [Fact]
    [GxPRequirement("PRD-SUB-001")]
    public async Task SubjectDemographics_EnrollStandardReadNull_RevealReturnsPlaintextAndWritesAuditRow()
    {
        _factory.SkipUnlessPostgres();
        CancellationToken ct = TestContext.Current.CancellationToken;
        string subjectCode = $"SUBJ-PII-E2E-{Guid.NewGuid():N}"[..24];
        var createRequest = new SubjectCreateRequest(
            subjectCode,
            "STUDY-E2E-001",
            "SITE-101",
            new DemographicsPayload("E2E Synthetic Participant", "1990-05-15", "F", "Asian"),
            StratFactors: new Dictionary<string, object?> { ["cohort"] = "A" },
            ChangeReason: "Enroll participant with encrypted demographics");

        HttpResponseMessage created = await _client.PostAsJsonAsync(
            "/api/v1/beacon/subjects", createRequest, PlatformHostE2EFactory.JsonOptions, ct);
        created.StatusCode.Should().Be(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(ct));
        string createdJson = await created.Content.ReadAsStringAsync(ct);
        createdJson.Should().NotContain("E2E Synthetic Participant");

        // Standard subject detail read returns Demographics == null and zero plaintext PII.
        HttpResponseMessage detailResp = await _client.GetAsync($"/api/v1/beacon/subjects/{subjectCode}", ct);
        detailResp.StatusCode.Should().Be(HttpStatusCode.OK);
        string detailJson = await detailResp.Content.ReadAsStringAsync(ct);
        detailJson.Should().NotContain("E2E Synthetic Participant");
        using (JsonDocument detailDoc = JsonDocument.Parse(detailJson))
        {
            detailDoc.RootElement.GetProperty("demographics").ValueKind.Should().Be(JsonValueKind.Null);
        }

        // Audited reveal returns decrypted plaintext demographics and writes SUBJECT_DEMOGRAPHICS_REVEALED.
        HttpResponseMessage revealResp = await _client.PostAsync(
            $"/api/v1/beacon/subjects/{subjectCode}/demographics/reveal", content: null, ct);
        revealResp.StatusCode.Should().Be(HttpStatusCode.OK, await revealResp.Content.ReadAsStringAsync(ct));

        SubjectDemographicsRevealResponse? revealed = await revealResp.Content
            .ReadFromJsonAsync<SubjectDemographicsRevealResponse>(PlatformHostE2EFactory.JsonOptions, ct);
        revealed.Should().NotBeNull();
        revealed!.SubjectKey.Should().Be(subjectCode);
        revealed.Demographics["name"]?.ToString().Should().Be("E2E Synthetic Participant");
        revealed.Demographics["birthdate"]?.ToString().Should().Be("1990-05-15");
        revealed.DisclosedFields.Should().Equal("birthdate", "gender", "name", "race");

        using IServiceScope scope = _factory.Services.CreateScope();
        IGxPMerkleAuditService<BeaconDbContext> audit = scope.ServiceProvider
            .GetRequiredService<IGxPMerkleAuditService<BeaconDbContext>>();
        var tenantId = new ClinicalTenantId(
            DeterministicTenantCodeResolver.ComputeDeterministicGuid(TestSecurityContext.TenantCode));
        IReadOnlyList<GxPAuditChainEntry> chain = await audit.GetChainAsync(tenantId, "ClinicalSubject", ct);
        chain.Should().Contain(entry =>
            string.Equals(entry.Action, "SUBJECT_DEMOGRAPHICS_REVEALED", StringComparison.Ordinal)
            && string.Equals(entry.EntityKey, revealed.SubjectId.ToString(), StringComparison.Ordinal));
    }
}
