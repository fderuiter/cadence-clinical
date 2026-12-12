using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Interop.Domain;
using Cadence.Apps.Interop.Infrastructure.Persistence;
using Cadence.Database.Audit;
using Cadence.Kernel.Time;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Security;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.IntegrationTests.Interop;

/// <summary>
/// End-to-end PostgreSQL 18 integration tests verifying SMART on FHIR patient launch scope intersection,
/// zero-existence-signal denial for out-of-scope subjects/scopes, HMAC tamper rejection, and 1-second
/// authority freshness fail-closed enforcement across eSource routes (CORE-FEAT-731, PLAT-FEAT-701).
/// </summary>
[Trait("Category", "Integration")]
public sealed class SmartLaunchAndAuthorityFreshnessPostgresTests(InteropPostgresApiFactory factory)
    : IClassFixture<InteropPostgresApiFactory>
{
    private const string EsourceBase = "/api/v1/interop/esource";
    private const string ReconcileBase = "/api/v1/interop/esource/reconcile";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    [GxPRequirement("PRD-SYS-001")]
    [GxPRequirement("PRD-ESR-002")]
    public async Task SmartPatientLaunch_AllowsBoundSubject_AndDeniesOtherSubjectWithZeroExistenceSignalOnPostgres()
    {
        factory.SkipIfUnavailable();
        string study = $"STUDY-SMART-{Guid.NewGuid():N}";
        var (candA, candB) = await SeedTwoSubjectCandidatesAsync(study);

        var now = SystemClock.Instance.UtcNow;
        var smartReadWrite = new SmartLaunchContext(
            Issuer: "https://keycloak.test/realms/cadence",
            ClientId: "smart-ehr-app",
            Scopes: ["launch/patient", "patient/Observation.read", "patient/Observation.write"],
            PatientId: "SUBJ-A",
            AuthenticatedAt: now.AddMinutes(-1),
            Amr: ["pwd", "mfa"],
            SessionId: $"sess-{Guid.NewGuid():N}",
            AuthorityCheckedAt: now);

        var identity = TestSecurityContext.Identity($"crc-{Guid.NewGuid():N}", "crc") with
        {
            StudyIds = [study],
            SiteIds = ["SITE-01"],
            SmartLaunch = smartReadWrite,
        };

        HttpClient FreshClient() => factory.CreateSignedClient(identity with
        {
            SmartLaunch = identity.SmartLaunch! with { AuthorityCheckedAt = SystemClock.Instance.UtcNow },
        });

        // 1. Listing candidates returns ONLY SUBJ-A and totalCount == 1 (never leaks SUBJ-B count or id).
        using var listClient = FreshClient();
        using var listResp = await listClient.GetAsync($"{EsourceBase}/candidates?study_id={study}&skip=0&limit=50", Ct);
        string listJson = await listResp.Content.ReadAsStringAsync(Ct);
        listResp.StatusCode.Should().Be(HttpStatusCode.OK, listJson);
        using (var doc = JsonDocument.Parse(listJson))
        {
            doc.RootElement.GetProperty("totalCount").GetInt32().Should().Be(1);
            var candidates = doc.RootElement.GetProperty("candidates");
            candidates.GetArrayLength().Should().Be(1);
            candidates[0].GetProperty("id").GetString().Should().Be(candA);
            listJson.Should().NotContain(candB).And.NotContain("SUBJ-B");
        }

        // 2. Direct GET of SUBJ-A succeeds.
        using var getAClient = FreshClient();
        using var getA = await getAClient.GetAsync($"{EsourceBase}/candidates/{candA}", Ct);
        getA.StatusCode.Should().Be(HttpStatusCode.OK, await getA.Content.ReadAsStringAsync(Ct));

        // 3. Direct GET of existing SUBJ-B vs non-existent ID returns identical 404 zero-disclosure body (excluding per-request traceId).
        using var getBClient = FreshClient();
        using var getB = await getBClient.GetAsync($"{EsourceBase}/candidates/{candB}", Ct);
        using var getMissingClient = FreshClient();
        using var getMissing = await getMissingClient.GetAsync($"{EsourceBase}/candidates/nonexistent-{Guid.NewGuid():N}", Ct);
        string bodyB = await getB.Content.ReadAsStringAsync(Ct);
        string bodyMissing = await getMissing.Content.ReadAsStringAsync(Ct);
        getB.StatusCode.Should().Be(HttpStatusCode.NotFound);
        getMissing.StatusCode.Should().Be(HttpStatusCode.NotFound);
        NormalizeProblemWithoutTraceId(bodyB).Should().Be(NormalizeProblemWithoutTraceId(bodyMissing));
        bodyB.Should().NotContain(candB).And.NotContain("SUBJ-B");

        // 4. Provenance of SUBJ-B vs non-existent ID also returns identical 404 zero-disclosure body.
        using var provBClient = FreshClient();
        using var provB = await provBClient.GetAsync($"{EsourceBase}/provenance/{candB}", Ct);
        using var provMissingClient = FreshClient();
        using var provMissing = await provMissingClient.GetAsync($"{EsourceBase}/provenance/nonexistent-{Guid.NewGuid():N}", Ct);
        provB.StatusCode.Should().Be(HttpStatusCode.NotFound);
        provMissing.StatusCode.Should().Be(HttpStatusCode.NotFound);
        NormalizeProblemWithoutTraceId(await provB.Content.ReadAsStringAsync(Ct))
            .Should().Be(NormalizeProblemWithoutTraceId(await provMissing.Content.ReadAsStringAsync(Ct)));

        // 5. Accept on SUBJ-A commits on PostgreSQL; accept on SUBJ-B returns 404 zero-disclosure and leaves DB untouched.
        using var acceptAClient = factory.CreateSignedClient(identity with
        {
            SmartLaunch = identity.SmartLaunch! with { AuthorityCheckedAt = SystemClock.Instance.UtcNow },
            SigToken = TestSecurityContext.CreateSigToken(identity.UserId, $"{ReconcileBase}/accept", "interop.esource.accept", [.. identity.Roles]),
        });
        using var acceptA = await acceptAClient.PostAsJsonAsync(
            $"{ReconcileBase}/accept",
            new { candidateId = candA, commitReason = "SMART launch verified", changeReason = "eSource commit" },
            Ct);
        acceptA.StatusCode.Should().Be(HttpStatusCode.OK, await acceptA.Content.ReadAsStringAsync(Ct));

        using var acceptBClient = factory.CreateSignedClient(identity with
        {
            SmartLaunch = identity.SmartLaunch! with { AuthorityCheckedAt = SystemClock.Instance.UtcNow },
            SigToken = TestSecurityContext.CreateSigToken(identity.UserId, $"{ReconcileBase}/accept", "interop.esource.accept", [.. identity.Roles]),
        });
        using var acceptB = await acceptBClient.PostAsJsonAsync(
            $"{ReconcileBase}/accept",
            new { candidateId = candB, commitReason = "Unauthorized attempt", changeReason = "eSource commit" },
            Ct);
        acceptB.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await acceptB.Content.ReadAsStringAsync(Ct)).Should().NotContain(candB).And.NotContain("SUBJ-B");

        await using var verifyScope = factory.Services.CreateAsyncScope();
        var db = verifyScope.ServiceProvider.GetRequiredService<InteropDbContext>();
        (await db.EhrReconciliationCandidateRecords.AsNoTracking().SingleAsync(c => c.Id == candA, Ct))
            .Status.Should().Be("ACCEPTED");
        (await db.EhrReconciliationCandidateRecords.AsNoTracking().SingleAsync(c => c.Id == candB, Ct))
            .Status.Should().Be("PENDING_REVIEW");
    }

    [Fact]
    [GxPRequirement("PRD-SYS-001")]
    public async Task StaleAuthorityCheckedAt_AndTamperedSmartPatientHeader_FailClosedOnPostgres()
    {
        factory.SkipIfUnavailable();
        string study = $"STUDY-STALE-{Guid.NewGuid():N}";
        var (candA, _) = await SeedTwoSubjectCandidatesAsync(study);

        // 1. Stale X-Authority-Checked-At (> 1s old) fails closed with 503 Service Unavailable.
        var staleNow = SystemClock.Instance.UtcNow.AddSeconds(-3);
        var staleIdentity = TestSecurityContext.Identity($"crc-{Guid.NewGuid():N}", "crc") with
        {
            StudyIds = [study],
            SiteIds = ["SITE-01"],
            SmartLaunch = new SmartLaunchContext(
                Issuer: "https://keycloak.test/realms/cadence",
                ClientId: "smart-ehr-app",
                Scopes: ["launch/patient", "patient/Observation.read"],
                PatientId: "SUBJ-A",
                AuthenticatedAt: staleNow,
                Amr: ["pwd", "mfa"],
                SessionId: $"sess-stale-{Guid.NewGuid():N}",
                AuthorityCheckedAt: staleNow),
        };

        using var staleClient = factory.CreateSignedClient(staleIdentity);
        using var staleResp = await staleClient.GetAsync($"{EsourceBase}/candidates/{candA}", Ct);
        string staleBody = await staleResp.Content.ReadAsStringAsync(Ct);
        staleResp.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable, staleBody);
        staleBody.Should().Contain("K.Authority.FreshnessExceeded");

        // 2. Tampering with X-Smart-Patient after gateway HMAC signing is rejected with 401 Unauthorized.
        var freshNow = SystemClock.Instance.UtcNow;
        var validIdentity = staleIdentity with
        {
            SmartLaunch = staleIdentity.SmartLaunch! with { AuthorityCheckedAt = freshNow },
        };
        var signedHeaders = new Dictionary<string, string>(
            validIdentity.ToSignedHeaders(freshNow, GatewayIdentity.EncodeSecret(TestSecurityContext.GatewaySecret)),
            StringComparer.OrdinalIgnoreCase);
        signedHeaders[GatewayHeaders.SmartPatient] = "SUBJ-B";
        using var rawClient = factory.CreateClient();
        using var req = new HttpRequestMessage(HttpMethod.Get, $"{EsourceBase}/candidates/{candA}");
        foreach (var (key, value) in signedHeaders)
        {
            req.Headers.TryAddWithoutValidation(key, value);
        }

        using var tamperedResp = await rawClient.SendAsync(req, Ct);
        tamperedResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    private static string NormalizeProblemWithoutTraceId(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var filtered = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var prop in doc.RootElement.EnumerateObject())
        {
            if (!string.Equals(prop.Name, "traceId", StringComparison.OrdinalIgnoreCase))
            {
                filtered[prop.Name] = prop.Value.GetRawText();
            }
        }

        return JsonSerializer.Serialize(filtered);
    }

    private async Task<(string CandidateA, string CandidateB)> SeedTwoSubjectCandidatesAsync(string study)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        using var _ = scope.ServiceProvider.GetRequiredService<IAuditActorScope>().Begin("svc:test-seeder", "SMART test seeding");
        var db = scope.ServiceProvider.GetRequiredService<InteropDbContext>();
        var now = SystemClock.Instance.UtcNow;

        var a = new EhrReconciliationCandidateRecord
        {
            StudyId = study,
            SiteId = "SITE-01",
            SubjectId = "SUBJ-A",
            SubjectPseudonym = "SUBJ-A",
            EhrSystemId = "epic-test",
            FhirResourceType = "Observation",
            FhirResourceId = $"obs-a-{Guid.NewGuid():N}",
            SourceTimestamp = now.AddMinutes(-5),
            TargetDomain = "VS",
            TargetVariable = "SYSBP",
            CandidateValueJson = "{\"value\":124}",
            CurrentEcrfValueJson = "{\"value\":120}",
            DiscrepancyType = "VALUE_MISMATCH",
            Status = "PENDING_REVIEW",
            CreatedAt = now.AddMinutes(-5),
        };
        var b = new EhrReconciliationCandidateRecord
        {
            StudyId = study,
            SiteId = "SITE-01",
            SubjectId = "SUBJ-B",
            SubjectPseudonym = "SUBJ-B",
            EhrSystemId = "epic-test",
            FhirResourceType = "Observation",
            FhirResourceId = $"obs-b-{Guid.NewGuid():N}",
            SourceTimestamp = now.AddMinutes(-5),
            TargetDomain = "VS",
            TargetVariable = "SYSBP",
            CandidateValueJson = "{\"value\":142}",
            CurrentEcrfValueJson = "{\"value\":138}",
            DiscrepancyType = "VALUE_MISMATCH",
            Status = "PENDING_REVIEW",
            CreatedAt = now.AddMinutes(-5),
        };

        db.EhrReconciliationCandidateRecords.AddRange(a, b);
        await db.SaveChangesAsync(Ct);
        return (a.Id, b.Id);
    }
}
