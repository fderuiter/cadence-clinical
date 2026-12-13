using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Interop.Application;
using Cadence.Apps.Interop.Application.Services;
using Cadence.Apps.Interop.Endpoints;
using Cadence.Apps.Interop.Infrastructure.Persistence;
using Cadence.Apps.Interop.Infrastructure.Security;
using Cadence.Database.Signatures;
using Cadence.Kernel.Time;
using Cadence.Security.Authentication;
using Cadence.Security.DependencyInjection;
using Cadence.Security.Rbac;
using Cadence.Testing;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;
using Cadence.Testing.Time;

using FluentAssertions;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;

using Xunit;

namespace Cadence.UnitTests.Interop;

/// <summary>
/// Unit tests for eSource reconciliation, SMART on FHIR assertion/polling, and GxP audit attribution. They run on the
/// in-memory provider, so they are not the evidence for PRD-ESR-002/003: <c>EsourceReconciliationPostgresTests</c> runs
/// the same routes on PostgreSQL (#5383, #5324).
/// </summary>
public class EsourceReconciliationTests
{
    private static InteropDbContext CreateDbContext(string dbName)
    {
        var options = new DbContextOptionsBuilder<InteropDbContext>()
            .UseInMemoryDatabase(dbName)
            .Options;
        return new InteropDbContext(options);
    }

    private static IEsourceIngestionService CreateIngestionService(InteropDbContext db, IClock? clock = null, ISmartSigningKeys? keys = null) =>
        new EsourceIngestionService(
            db,
            new InteropUnitOfWork(db),
            keys ?? Keys(),
            clock ?? new FakeClock(new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero)));

    private static IEsourceReconciliationService CreateReconciliationService(InteropDbContext db, IClock? clock = null) =>
        new EsourceReconciliationService(
            db,
            new InteropUnitOfWork(db),
            clock ?? new FakeClock(new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero)));

    private const string DefaultTenantId = "tenant-test";

    private static HttpContext CreateMockHttpContext(string userName = "crc_coordinator_john", string role = "crc", params string[] studies) =>
        CreateSiteScopedHttpContext(
            userName,
            role,
            studies.Length == 0 ? ["*"] : studies,
            string.Equals(role, "crc", StringComparison.OrdinalIgnoreCase) ? ["SITE-01"] : [],
            DefaultTenantId);

    /// <summary>
    /// A FHIR bundle with a systolic blood pressure and a glucose Observation, plus one Observation without a supported
    /// code that ingestion skips.
    /// </summary>
    private const string SampleBundle = """
        {
          "resourceType": "Bundle",
          "type": "collection",
          "entry": [
            { "resource": { "resourceType": "Patient", "id": "pat-1" } },
            { "resource": { "resourceType": "Observation", "id": "obs-bp-1", "status": "final",
                "code": { "coding": [ { "system": "http://loinc.org", "code": "8480-6", "display": "Systolic blood pressure" } ] },
                "effectiveDateTime": "2026-09-30T08:15:00Z",
                "valueQuantity": { "value": 128, "unit": "mmHg", "system": "http://unitsofmeasure.org", "code": "mm[Hg]" } } },
            { "resource": { "resourceType": "Observation", "id": "obs-gluc-1", "status": "final",
                "code": { "coding": [ { "system": "http://loinc.org", "code": "2339-0" } ] },
                "effectiveDateTime": "2026-09-30T07:00:00Z",
                "valueQuantity": { "value": 105, "unit": "mg/dL" } } },
            { "resource": { "resourceType": "Observation", "id": "obs-other-1", "status": "final",
                "code": { "coding": [ { "system": "http://loinc.org", "code": "0000-0" } ] },
                "effectiveDateTime": "2026-09-30T07:00:00Z",
                "valueQuantity": { "value": 1 } } }
          ]
        }
        """;

    private static async Task IngestSampleBundleAsync(InteropDbContext db, FakeClock clock, HttpContext httpContext, CancellationToken ct)
    {
        var result = await EsourceEndpoints.IngestFhirBundleAsync(
            new FhirBundleIngestRequest("STUDY-101", "SITE-01", "PAT-001", null, "EPIC", SampleBundle), CreateIngestionService(db, clock), httpContext, ct);
        result.Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.Ok<FhirBundleIngestResponse>>();
    }

    [Fact]
    [GxPRequirement("PRD-ESR-001")]
    public async Task RegisterAndListEndpoints_SuccessfullyManagesEhrEndpoints()
    {
        // Arrange
        var dbName = $"EhrEndpointTest_{Guid.NewGuid():N}";
        using var db = CreateDbContext(dbName);
        var clock = new FakeClock(new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero));
        var httpContext = CreateMockHttpContext();

        var request = new EhrEndpointCreateRequest(
            Name: "Metro General Hospital FHIR",
            SystemType: "EPIC",
            FhirBaseUrl: "https://fhir.metrogeneral.org/r4",
            TokenUrl: "https://fhir.metrogeneral.org/oauth/token",
            ClientId: "client-id-12345",
            PublicKeyJwksUrl: "https://fhir.metrogeneral.org/.well-known/jwks.json",
            Scopes: ["system/Observation.read", "system/Patient.read"],
            PollingIntervalSec: 300,
            ReasonForChange: "Initial endpoint setup for Trial STUDY-101",
            StudyId: "STUDY-101",
            SiteId: "SITE-01");

        // Act
        var service = CreateIngestionService(db, clock);
        var createResult = await EsourceEndpoints.RegisterEhrEndpointAsync(request, service, httpContext, TestContext.Current.CancellationToken);
        var listResult = await EsourceEndpoints.ListEhrEndpointsAsync(active_only: true, service, httpContext, TestContext.Current.CancellationToken);

        // Assert
        createResult.Should().NotBeNull();
        var listObj = listResult.Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.Ok<EhrEndpointListResponse>>().Subject.Value;
        listObj.Should().NotBeNull();
        listObj!.Endpoints.Should().HaveCount(1);
        listObj.Endpoints[0].Name.Should().Be("Metro General Hospital FHIR");
        listObj.Endpoints[0].SystemType.Should().Be("EPIC");
        listObj.Endpoints[0].StudyId.Should().Be("STUDY-101");
        listObj.Endpoints[0].SiteId.Should().Be("SITE-01");
    }

    private const string TokenUrl = "https://ehr.hospital.org/oauth2/token";

    private static ConfigurationSmartSigningKeys Keys(params (string Ref, string Pem)[] keys) =>
        TenantKeys(keys.Select(k => (DefaultTenantId, k.Ref, k.Pem)).ToArray());

    private static ConfigurationSmartSigningKeys TenantKeys(params (string TenantId, string Ref, string Pem)[] keys) =>
        new(new ConfigurationBuilder()
            .AddInMemoryCollection(keys.ToDictionary(
                k => $"{ConfigurationSmartSigningKeys.SectionName}:{k.TenantId}:{k.Ref}",
                k => (string?)k.Pem))
            .Build());

    private static async Task<string> RegisterSmartEndpointAsync(
        InteropDbContext db,
        FakeClock clock,
        string? keyRef,
        string studyId = "STUDY-101",
        string? siteId = "SITE-01",
        HttpContext? callerContext = null)
    {
        var created = await EsourceEndpoints.RegisterEhrEndpointAsync(
            new EhrEndpointCreateRequest(
                Name: "Metro General", SystemType: "EPIC", FhirBaseUrl: "https://ehr.hospital.org/r4", TokenUrl: TokenUrl,
                ClientId: "cadence-client-99", PublicKeyJwksUrl: null, Scopes: null, PollingIntervalSec: 300,
                ReasonForChange: "SMART endpoint", SigningKeyRef: keyRef, SigningKeyId: "key-1",
                StudyId: studyId, SiteId: siteId),
            CreateIngestionService(db, clock), callerContext ?? CreateMockHttpContext(), TestContext.Current.CancellationToken);
        return created.Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.Created<Cadence.Apps.Interop.Domain.EhrEndpointRecord>>().Subject.Value!.Id;
    }

    /// <summary>
    /// A client assertion is signed with the endpoint's server-side key: it verifies against that key's public half,
    /// names the endpoint's client and token URL, and the verify route accepts it (#5436).
    /// </summary>
    [Fact]
    [GxPRequirement("PRD-ESR-001")]
    public async Task GenerateAndVerifySmartAssertion_SignsWithTheEndpointsServerSideKey()
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = CreateDbContext($"Smart_{Guid.NewGuid():N}");
        var clock = new FakeClock(new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero));
        var caller = CreateMockHttpContext();
        using var rsa = RSA.Create(2048);
        var keys = Keys(("METRO_GENERAL", rsa.ExportPkcs8PrivateKeyPem()));
        string endpointId = await RegisterSmartEndpointAsync(db, clock, "METRO_GENERAL", callerContext: caller);

        var service = CreateIngestionService(db, clock, keys);
        var generated = await EsourceEndpoints.GenerateClientAssertionAsync(new SmartAssertionRequest(endpointId, 300), service, caller, ct);
        var assertion = generated.Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.Ok<SmartAssertionResponse>>().Subject.Value!;

        assertion.ClientAssertionType.Should().Be("urn:ietf:params:oauth:client-assertion-type:jwt-bearer");
        using var publicOnly = RSA.Create(rsa.ExportParameters(includePrivateParameters: false));
        new JwtSecurityTokenHandler().ValidateToken(assertion.ClientAssertionToken, new TokenValidationParameters
        {
            ValidIssuer = "cadence-client-99",
            ValidAudience = TokenUrl,
            IssuerSigningKey = new RsaSecurityKey(publicOnly),
            ValidateLifetime = false,
        }, out var validated);
        var jwt = (JwtSecurityToken)validated;
        jwt.Header.Alg.Should().Be(SecurityAlgorithms.RsaSha384);
        jwt.Header.Kid.Should().Be("key-1");
        jwt.Subject.Should().Be("cadence-client-99");

        var verified = await EsourceEndpoints.VerifyClientAssertionAsync(new SmartVerifyRequest(assertion.ClientAssertionToken, endpointId), service, caller, ct);
        verified.Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.Ok<SmartVerifyResponse>>().Subject.Value!.IsValid.Should().BeTrue();
    }

    /// <summary>An assertion signed with any other key, or presented after it expired, does not verify (#5436).</summary>
    [Fact]
    public async Task VerifySmartAssertion_SignedByAnotherKeyOrExpired_IsInvalid()
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = CreateDbContext($"SmartForeign_{Guid.NewGuid():N}");
        var clock = new FakeClock(new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero));
        var caller = CreateMockHttpContext();
        using var endpointKey = RSA.Create(2048);
        using var otherKey = RSA.Create(2048);
        string endpointId = await RegisterSmartEndpointAsync(db, clock, "METRO_GENERAL", callerContext: caller);
        var keys = Keys(("METRO_GENERAL", endpointKey.ExportPkcs8PrivateKeyPem()));
        var foreignKeys = Keys(("METRO_GENERAL", otherKey.ExportPkcs8PrivateKeyPem()));

        var foreign = await EsourceEndpoints.GenerateClientAssertionAsync(new SmartAssertionRequest(endpointId, 60), CreateIngestionService(db, clock, foreignKeys), caller, ct);
        string foreignToken = foreign.Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.Ok<SmartAssertionResponse>>().Subject.Value!.ClientAssertionToken;
        var ownService = CreateIngestionService(db, clock, keys);
        var own = await EsourceEndpoints.GenerateClientAssertionAsync(new SmartAssertionRequest(endpointId, 60), ownService, caller, ct);
        string ownToken = own.Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.Ok<SmartAssertionResponse>>().Subject.Value!.ClientAssertionToken;

        var foreignResult = await EsourceEndpoints.VerifyClientAssertionAsync(new SmartVerifyRequest(foreignToken, endpointId), ownService, caller, ct);
        clock.Advance(TimeSpan.FromSeconds(61));
        var expiredResult = await EsourceEndpoints.VerifyClientAssertionAsync(new SmartVerifyRequest(ownToken, endpointId), ownService, caller, ct);

        foreignResult.Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.Ok<SmartVerifyResponse>>().Subject.Value!.IsValid.Should().BeFalse();
        expiredResult.Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.Ok<SmartVerifyResponse>>().Subject.Value!.IsValid.Should().BeFalse();
    }

    /// <summary>
    /// With no key reference, an unconfigured key, a malformed PEM or a public key only, nothing is signed: the route
    /// answers 422 and never falls back to a generated key (#5436).
    /// </summary>
    [Theory]
    [InlineData(null, null)]
    [InlineData("METRO_GENERAL", null)]
    [InlineData("METRO_GENERAL", "malformed")]
    [InlineData("METRO_GENERAL", "public")]
    public async Task GenerateSmartAssertion_WithoutAUsableKey_IsRefusedAndSignsNothing(string? keyRef, string? key)
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = CreateDbContext($"SmartNoKey_{Guid.NewGuid():N}");
        var clock = new FakeClock(new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero));
        var caller = CreateMockHttpContext();
        using var rsa = RSA.Create(2048);
        // The case names stand in for the PEMs, so no private-key header reaches the test results the secret scanner reads.
        string? configured = key switch
        {
            "public" => rsa.ExportSubjectPublicKeyInfoPem(),
            "malformed" => "-----BEGIN PRIVATE KEY-----\nnot a key\n-----END PRIVATE KEY-----", // pragma: allowlist secret
            _ => null,
        };
        var keys = configured is null ? Keys() : Keys(("METRO_GENERAL", configured));
        string endpointId = await RegisterSmartEndpointAsync(db, clock, keyRef, callerContext: caller);

        var result = await EsourceEndpoints.GenerateClientAssertionAsync(new SmartAssertionRequest(endpointId, 300), CreateIngestionService(db, clock, keys), caller, ct);

        result.Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult>().Which.StatusCode.Should().Be(422);
    }

    /// <summary>An unknown endpoint is 404, an assertion lifetime over five minutes is 400, and a bad key reference is refused at registration.</summary>
    [Fact]
    public async Task SmartAssertion_RejectsUnknownEndpointsLongLifetimesAndBadKeyReferences()
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = CreateDbContext($"SmartBad_{Guid.NewGuid():N}");
        var clock = new FakeClock(new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero));
        var caller = CreateMockHttpContext();
        using var rsa = RSA.Create(2048);
        var keys = Keys(("METRO_GENERAL", rsa.ExportPkcs8PrivateKeyPem()));
        string endpointId = await RegisterSmartEndpointAsync(db, clock, "METRO_GENERAL", callerContext: caller);

        var service = CreateIngestionService(db, clock, keys);
        var unknown = await EsourceEndpoints.GenerateClientAssertionAsync(new SmartAssertionRequest("no-such-endpoint", 300), service, caller, ct);
        var tooLong = await EsourceEndpoints.GenerateClientAssertionAsync(new SmartAssertionRequest(endpointId, 301), service, caller, ct);
        var badRef = await EsourceEndpoints.RegisterEhrEndpointAsync(
            new EhrEndpointCreateRequest("X", null, "https://x/r4", null, null, null, null, 300, null, SigningKeyRef: "../etc/passwd", StudyId: "STUDY-101", SiteId: "SITE-01"),
            service, caller, ct);

        unknown.Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult>().Which.StatusCode.Should().Be(404);
        tooLong.Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult>().Which.StatusCode.Should().Be(400);
        badRef.Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult>().Which.StatusCode.Should().Be(400);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("tenant:a")]
    [InlineData("tenant__a")]
    [InlineData("../tenant-a")]
    [InlineData("tenant/a")]
    public void ConfigurationSmartSigningKeys_RejectsBlankOrInvalidTenantIds_FailClosed(string? invalidTenantId)
    {
        using var rsa = RSA.Create(2048);
        var keys = new ConfigurationSmartSigningKeys(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"{ConfigurationSmartSigningKeys.SectionName}:CANARY_KEY"] = rsa.ExportPkcs8PrivateKeyPem(),
                [$"{ConfigurationSmartSigningKeys.SectionName}:tenant-a:CANARY_KEY"] = rsa.ExportPkcs8PrivateKeyPem(),
            })
            .Build());

        bool resolved = keys.TryGetPrivateKey(invalidTenantId, "CANARY_KEY", out var key, out string error);

        resolved.Should().BeFalse();
        key.Should().BeNull();
        error.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task SmartAssertion_CrossTenantKeyRef_Returns422AndSignsNothing_WhileOwningTenantSucceeds()
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = CreateDbContext($"SmartCrossTenant_{Guid.NewGuid():N}");
        var clock = new FakeClock(new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero));
        using var tenantARsa = RSA.Create(2048);
        var keys = TenantKeys(("tenant-a", "CANARY_TENANT_A_EHR_KEY", tenantARsa.ExportPkcs8PrivateKeyPem()));
        var service = CreateIngestionService(db, clock, keys);

        var tenantADm = CreateSiteScopedHttpContext("dm_a", "sponsor_dm", ["STUDY-A1"], [], "tenant-a");
        var tenantBDm = CreateSiteScopedHttpContext("dm_b", "sponsor_dm", ["STUDY-B1"], [], "tenant-b");
        var tenantlessDm = CreateSiteScopedHttpContext("dm_none", "sponsor_dm", ["STUDY-A1"], [], tenantId: null);

        string idA = await RegisterSmartEndpointAsync(
            db, clock, "CANARY_TENANT_A_EHR_KEY", studyId: "STUDY-A1", siteId: null, callerContext: tenantADm);
        var createdB = await EsourceEndpoints.RegisterEhrEndpointAsync(
            new EhrEndpointCreateRequest(
                "Canary", "EPIC", "http://127.0.0.1/fhir", "http://127.0.0.1/token",
                "canary-forged-client-id", null, ["system/*.read"], 300, "probe",
                "CANARY_TENANT_A_EHR_KEY", "kid", "STUDY-B1"),
            service, tenantBDm, ct);
        string idB = createdB.Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.Created<Cadence.Apps.Interop.Domain.EhrEndpointRecord>>().Subject.Value!.Id;

        var ownAssertionResult = await EsourceEndpoints.GenerateClientAssertionAsync(new SmartAssertionRequest(idA, 60), service, tenantADm, ct);
        string ownToken = ownAssertionResult.Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.Ok<SmartAssertionResponse>>().Subject.Value!.ClientAssertionToken;
        var ownVerify = await EsourceEndpoints.VerifyClientAssertionAsync(new SmartVerifyRequest(ownToken, idA), service, tenantADm, ct);
        ownVerify.Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.Ok<SmartVerifyResponse>>().Subject.Value!.IsValid.Should().BeTrue();

        var crossTenantAssertion = await EsourceEndpoints.GenerateClientAssertionAsync(new SmartAssertionRequest(idB, 60), service, tenantBDm, ct);
        var crossTenantVerify = await EsourceEndpoints.VerifyClientAssertionAsync(new SmartVerifyRequest(ownToken, idB), service, tenantBDm, ct);

        crossTenantAssertion.Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult>().Which.StatusCode.Should().Be(422);
        crossTenantVerify.Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult>().Which.StatusCode.Should().Be(422);

        (await EsourceEndpoints.RegisterEhrEndpointAsync(
            new EhrEndpointCreateRequest("NoTenant", "EPIC", "https://ehr/r4", null, null, null, null, 300, null, StudyId: "STUDY-A1"),
            service, tenantlessDm, ct))
            .Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult>().Which.StatusCode.Should().Be(403);
        (await EsourceEndpoints.ListEhrEndpointsAsync(true, service, tenantlessDm, ct))
            .Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult>().Which.StatusCode.Should().Be(403);
        (await EsourceEndpoints.GenerateClientAssertionAsync(new SmartAssertionRequest(idA, 60), service, tenantlessDm, ct))
            .Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult>().Which.StatusCode.Should().Be(403);
        (await EsourceEndpoints.VerifyClientAssertionAsync(new SmartVerifyRequest(ownToken, idA), service, tenantlessDm, ct))
            .Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult>().Which.StatusCode.Should().Be(403);
    }

    [Fact]
    public async Task EhrEndpoints_EnforceStudyAndSiteScope_WhileKeepingStudyWideEndpointsAccessibleToAssignedSiteStaff()
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = CreateDbContext($"SmartScope_{Guid.NewGuid():N}");
        var clock = new FakeClock(new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero));
        using var rsa = RSA.Create(2048);
        var keys = TenantKeys(("tenant-a", "TENANT_A_KEY", rsa.ExportPkcs8PrivateKeyPem()));
        var service = CreateIngestionService(db, clock, keys);

        var dmA1 = CreateSiteScopedHttpContext("dm_a1", "sponsor_dm", ["STUDY-A1"], [], "tenant-a");
        var dmA2 = CreateSiteScopedHttpContext("dm_a2", "sponsor_dm", ["STUDY-A2"], [], "tenant-a");
        var crcA1Site1 = CreateSiteScopedHttpContext("crc_a1_s1", "crc", ["STUDY-A1"], ["SITE-A1"], "tenant-a");
        var crcA2Site2 = CreateSiteScopedHttpContext("crc_a2_s2", "crc", ["STUDY-A2"], ["SITE-A2"], "tenant-a");

        // Missing StudyId -> 400; registering outside study or site -> 403.
        (await EsourceEndpoints.RegisterEhrEndpointAsync(
            new EhrEndpointCreateRequest("MissingStudy", "EPIC", "https://ehr/r4", null, null, null, null, 300, null),
            service, dmA1, ct))
            .Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult>().Which.StatusCode.Should().Be(400);
        (await EsourceEndpoints.RegisterEhrEndpointAsync(
            new EhrEndpointCreateRequest("WrongStudy", "EPIC", "https://ehr/r4", null, null, null, null, 300, null, StudyId: "STUDY-A1"),
            service, dmA2, ct))
            .Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult>().Which.StatusCode.Should().Be(403);
        (await EsourceEndpoints.RegisterEhrEndpointAsync(
            new EhrEndpointCreateRequest("SiteBoundStudyWide", "EPIC", "https://ehr/r4", null, null, null, null, 300, null, StudyId: "STUDY-A1", SiteId: null),
            service, crcA1Site1, ct))
            .Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult>().Which.StatusCode.Should().Be(403);
        (await EsourceEndpoints.RegisterEhrEndpointAsync(
            new EhrEndpointCreateRequest("WrongSite", "EPIC", "https://ehr/r4", null, null, null, null, 300, null, StudyId: "STUDY-A1", SiteId: "SITE-A2"),
            service, crcA1Site1, ct))
            .Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult>().Which.StatusCode.Should().Be(403);

        string idA1Wide = await RegisterSmartEndpointAsync(
            db, clock, "TENANT_A_KEY", studyId: "STUDY-A1", siteId: null, callerContext: dmA1);
        string idA1Site1 = await RegisterSmartEndpointAsync(
            db, clock, "TENANT_A_KEY", studyId: "STUDY-A1", siteId: "SITE-A1", callerContext: dmA1);
        string idA1Site2 = await RegisterSmartEndpointAsync(
            db, clock, "TENANT_A_KEY", studyId: "STUDY-A1", siteId: "SITE-A2", callerContext: dmA1);

        // Caller scoped to STUDY-A2/SITE-A2 lists endpoints or mints/verifies for STUDY-A1 -> empty list and 404.
        var listA2 = await EsourceEndpoints.ListEhrEndpointsAsync(true, service, crcA2Site2, ct);
        listA2.Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.Ok<EhrEndpointListResponse>>()
            .Subject.Value!.Endpoints.Should().BeEmpty();

        (await EsourceEndpoints.GenerateClientAssertionAsync(new SmartAssertionRequest(idA1Wide, 60), service, dmA2, ct))
            .Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult>().Which.StatusCode.Should().Be(404);
        (await EsourceEndpoints.GenerateClientAssertionAsync(new SmartAssertionRequest(idA1Site1, 60), service, dmA2, ct))
            .Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult>().Which.StatusCode.Should().Be(404);

        // Assigned site staff in STUDY-A1/SITE-A1 see and use study-wide (SiteId == null) and SITE-A1 endpoints, but NOT SITE-A2.
        var listA1Site1 = await EsourceEndpoints.ListEhrEndpointsAsync(true, service, crcA1Site1, ct);
        listA1Site1.Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.Ok<EhrEndpointListResponse>>()
            .Subject.Value!.Endpoints.Select(e => e.Id).Should().BeEquivalentTo(idA1Wide, idA1Site1);

        var wideAssertionResult = await EsourceEndpoints.GenerateClientAssertionAsync(
            new SmartAssertionRequest(idA1Wide, 60), service, crcA1Site1, ct);
        string wideToken = wideAssertionResult.Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.Ok<SmartAssertionResponse>>()
            .Subject.Value!.ClientAssertionToken;
        var wideVerify = await EsourceEndpoints.VerifyClientAssertionAsync(
            new SmartVerifyRequest(wideToken, idA1Wide), service, crcA1Site1, ct);
        wideVerify.Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.Ok<SmartVerifyResponse>>()
            .Subject.Value!.IsValid.Should().BeTrue();

        (await EsourceEndpoints.VerifyClientAssertionAsync(new SmartVerifyRequest(wideToken, idA1Wide), service, dmA2, ct))
            .Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult>().Which.StatusCode.Should().Be(404);
        (await EsourceEndpoints.GenerateClientAssertionAsync(new SmartAssertionRequest(idA1Site2, 60), service, crcA1Site1, ct))
            .Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult>().Which.StatusCode.Should().Be(404);
        (await EsourceEndpoints.VerifyClientAssertionAsync(new SmartVerifyRequest(wideToken, idA1Site2), service, crcA1Site1, ct))
            .Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult>().Which.StatusCode.Should().Be(404);
    }

    [Fact]
    public async Task GenerateAndVerifySmartAssertion_RepeatedSigning_DoesNotThrowObjectDisposedException()
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = CreateDbContext($"SmartRepeated_{Guid.NewGuid():N}");
        var clock = new FakeClock(new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero));
        var caller = CreateMockHttpContext();
        using var rsa = RSA.Create(2048);
        var keys = Keys(("METRO_GENERAL", rsa.ExportPkcs8PrivateKeyPem()));
        string endpointId = await RegisterSmartEndpointAsync(db, clock, "METRO_GENERAL", callerContext: caller);
        var service = CreateIngestionService(db, clock, keys);

        var jtis = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < 5; i++)
        {
            var generated = await EsourceEndpoints.GenerateClientAssertionAsync(new SmartAssertionRequest(endpointId, 120), service, caller, ct);
            var assertion = generated.Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.Ok<SmartAssertionResponse>>().Subject.Value!;
            var jwt = new JwtSecurityTokenHandler().ReadJwtToken(assertion.ClientAssertionToken);
            jtis.Add(jwt.Id).Should().BeTrue();

            var verified = await EsourceEndpoints.VerifyClientAssertionAsync(new SmartVerifyRequest(assertion.ClientAssertionToken, endpointId), service, caller, ct);
            verified.Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.Ok<SmartVerifyResponse>>().Subject.Value!.IsValid.Should().BeTrue();
        }
    }

    [Fact]
    public async Task EsourceSmartHttpPipeline_BlocksCrossTenantKeyUseAndCrossStudyScope_EndToEnd()
    {
        var ct = TestContext.Current.CancellationToken;
        using var tenantARsa = RSA.Create(2048);
        var clock = new FakeClock(new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero));
        string dbName = $"SmartHttp_{Guid.NewGuid():N}";

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer().UseTestGatewaySecret();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [$"{ConfigurationSmartSigningKeys.SectionName}:tenant-a:CANARY_TENANT_A_EHR_KEY"] = tenantARsa.ExportPkcs8PrivateKeyPem(),
        });
        builder.Services.AddLogging();
        builder.Services.AddProblemDetails();
        builder.Services.AddCadenceSecurity();
        builder.Services.AddCadenceDurableSigTokenStore<InteropDbContext>();
        builder.Services.AddSingleton<ISmartSigningKeys, ConfigurationSmartSigningKeys>();
        builder.Services.AddSingleton<IClock>(clock);
        builder.Services.AddDbContext<InteropDbContext>(options => options.UseInMemoryDatabase(dbName));
        builder.Services.AddScoped<IInteropUnitOfWork, InteropUnitOfWork>();
        builder.Services.AddScoped<IEsourceIngestionService, EsourceIngestionService>();
        builder.Services.AddScoped<IEsourceReconciliationService, EsourceReconciliationService>();

        await using var app = builder.Build();
        app.UseCadenceSecurity();
        app.MapEsourceEndpoints();
        await app.StartAsync(ct);

        HttpClient CreateSignedClient(GatewayIdentity identity)
        {
            var handler = new TestSecurityContext.GatewaySigningHandler(identity)
            {
                InnerHandler = app.GetTestServer().CreateHandler(),
            };
            return new HttpClient(handler) { BaseAddress = new Uri("http://localhost") };
        }

        using var clientTenantADmA1 = CreateSignedClient(new GatewayIdentity(
            "dm-a1", ["sponsor_dm"], [], TenantId: "tenant-a", StudyIds: ["STUDY-A1"], ProductFamilies: TestSecurityContext.AllProductFamilies));
        using var clientTenantADmA2 = CreateSignedClient(new GatewayIdentity(
            "dm-a2", ["sponsor_dm"], [], TenantId: "tenant-a", StudyIds: ["STUDY-A2"], ProductFamilies: TestSecurityContext.AllProductFamilies));
        using var clientTenantACrcA1 = CreateSignedClient(new GatewayIdentity(
            "crc-a1", ["crc"], ["SITE-A1"], TenantId: "tenant-a", StudyIds: ["STUDY-A1"], ProductFamilies: TestSecurityContext.AllProductFamilies));
        using var clientTenantACrcA2 = CreateSignedClient(new GatewayIdentity(
            "crc-a2", ["crc"], ["SITE-A2"], TenantId: "tenant-a", StudyIds: ["STUDY-A2"], ProductFamilies: TestSecurityContext.AllProductFamilies));
        using var clientTenantB = CreateSignedClient(new GatewayIdentity(
            "dm-b1", ["sponsor_dm"], [], TenantId: "tenant-b", StudyIds: ["STUDY-B1"], ProductFamilies: TestSecurityContext.AllProductFamilies));

        // Tenant B registers Tenant A's key ref and requests a SMART assertion (must return 422, not 200).
        var createB = await clientTenantB.PostAsJsonAsync(
            "/api/v1/interop/esource/endpoints",
            new EhrEndpointCreateRequest(
                "Canary", "EPIC", "http://127.0.0.1/fhir", "http://127.0.0.1/token",
                "canary-forged-client-id", null, ["system/*.read"], 300, "probe",
                "CANARY_TENANT_A_EHR_KEY", "kid", "STUDY-B1"),
            ct);
        createB.StatusCode.Should().Be(HttpStatusCode.Created, await createB.Content.ReadAsStringAsync(ct));
        var createdRecordB = await createB.Content.ReadFromJsonAsync<Cadence.Apps.Interop.Domain.EhrEndpointRecord>(cancellationToken: ct);
        string idB = createdRecordB!.Id;

        var assertionB = await clientTenantB.PostAsJsonAsync(
            "/api/v1/interop/esource/smart/assertion",
            new SmartAssertionRequest(idB, 60),
            ct);
        assertionB.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // Tenant A registers a study-wide endpoint in STUDY-A1 and mints twice without ObjectDisposedException.
        var createA1 = await clientTenantADmA1.PostAsJsonAsync(
            "/api/v1/interop/esource/endpoints",
            new EhrEndpointCreateRequest(
                "Study A1 Wide", "EPIC", "https://ehr.a1.org/r4", TokenUrl,
                "client-a1", null, ["system/*.read"], 300, "setup",
                "CANARY_TENANT_A_EHR_KEY", "kid-a1", "STUDY-A1", SiteId: null),
            ct);
        createA1.StatusCode.Should().Be(HttpStatusCode.Created, await createA1.Content.ReadAsStringAsync(ct));
        string idA1 = (await createA1.Content.ReadFromJsonAsync<Cadence.Apps.Interop.Domain.EhrEndpointRecord>(cancellationToken: ct))!.Id;

        var assertionA1First = await clientTenantADmA1.PostAsJsonAsync(
            "/api/v1/interop/esource/smart/assertion",
            new SmartAssertionRequest(idA1, 60),
            ct);
        var assertionA1Second = await clientTenantADmA1.PostAsJsonAsync(
            "/api/v1/interop/esource/smart/assertion",
            new SmartAssertionRequest(idA1, 60),
            ct);
        assertionA1First.StatusCode.Should().Be(HttpStatusCode.OK);
        assertionA1Second.StatusCode.Should().Be(HttpStatusCode.OK);

        // Assigned site staff in STUDY-A1 see the study-wide endpoint (SiteId == null).
        var listCrcA1 = await clientTenantACrcA1.GetFromJsonAsync<EhrEndpointListResponse>(
            "/api/v1/interop/esource/endpoints?active_only=true",
            ct);
        listCrcA1!.Endpoints.Select(e => e.Id).Should().Equal(idA1);

        // Caller scoped to STUDY-A2/SITE-A2 lists endpoints or mints for STUDY-A1 (must return empty list and 404).
        var listCrcA2 = await clientTenantACrcA2.GetFromJsonAsync<EhrEndpointListResponse>(
            "/api/v1/interop/esource/endpoints?active_only=true",
            ct);
        listCrcA2!.Endpoints.Should().BeEmpty();

        var crossStudyMint = await clientTenantADmA2.PostAsJsonAsync(
            "/api/v1/interop/esource/smart/assertion",
            new SmartAssertionRequest(idA1, 60),
            ct);
        crossStudyMint.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    /// <summary>
    /// A posted FHIR bundle becomes one candidate per supported Observation, carrying the bundle's own value, unit,
    /// time and raw resource, and nothing is claimed about the eCRF (#5432).
    /// </summary>
    [Fact]
    [GxPRequirement("PRD-ESR-001")]
    public async Task IngestFhirBundle_MapsEachSupportedObservationFromTheBundle()
    {
        using var db = CreateDbContext($"EhrIngestTest_{Guid.NewGuid():N}");
        var clock = new FakeClock(new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero));
        var ct = TestContext.Current.CancellationToken;

        var result = await EsourceEndpoints.IngestFhirBundleAsync(
            new FhirBundleIngestRequest("STUDY-101", "SITE-01", "PAT-001", null, "EPIC", SampleBundle), CreateIngestionService(db, clock), CreateMockHttpContext(), ct);

        var response = result.Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.Ok<FhirBundleIngestResponse>>().Subject.Value!;
        response.CandidateCount.Should().Be(2);
        response.Message.Should().Contain("skipped 1");

        var stored = await db.EhrReconciliationCandidateRecords.OrderBy(c => c.TargetVariable).ToListAsync(ct);
        stored.Select(c => c.TargetVariable).Should().Equal("GLUC", "SYSBP");
        var bp = stored.Single(c => c.TargetVariable == "SYSBP");
        bp.FhirResourceId.Should().Be("obs-bp-1");
        bp.CandidateValueJson.Should().Be("128");
        bp.CandidateUnit.Should().Be("mmHg");
        bp.SourceTimestamp.Should().Be(new DateTimeOffset(2026, 9, 30, 8, 15, 0, TimeSpan.Zero));
        bp.CurrentEcrfValueJson.Should().BeNull();
        bp.DiscrepancyType.Should().Be("NOT_COMPARED");
        bp.RawFhirResourceJson.Should().Contain("obs-bp-1");
        stored.Should().OnlyContain(c => c.StudyId == "STUDY-101" && c.SiteId == "SITE-01" && c.EhrSystemId == "EPIC");
    }

    /// <summary>Ingesting the same bundle twice files each resource once.</summary>
    [Fact]
    public async Task IngestFhirBundle_Twice_DoesNotDuplicateCandidates()
    {
        using var db = CreateDbContext($"EhrIngestTwice_{Guid.NewGuid():N}");
        var clock = new FakeClock(new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero));
        var ct = TestContext.Current.CancellationToken;

        await IngestSampleBundleAsync(db, clock, CreateMockHttpContext(), ct);
        await IngestSampleBundleAsync(db, clock, CreateMockHttpContext(), ct);

        (await db.EhrReconciliationCandidateRecords.CountAsync(ct)).Should().Be(2);
    }

    /// <summary>A payload that is not a FHIR bundle, or a bundle with nothing mappable, is refused and writes nothing.</summary>
    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("""{"resourceType":"Patient","id":"p1"}""")]
    [InlineData("""{"resourceType":"Bundle","entry":[]}""")]
    [InlineData("""{"resourceType":"Bundle","entry":[{"resource":{"resourceType":"Observation","id":"x","code":{"coding":[{"system":"http://loinc.org","code":"0000-0"}]}}}]}""")]
    public async Task IngestFhirBundle_WithNothingToMap_IsRefusedAndWritesNothing(string bundle)
    {
        using var db = CreateDbContext($"EhrIngestBad_{Guid.NewGuid():N}");
        var clock = new FakeClock(new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero));
        var ct = TestContext.Current.CancellationToken;

        var result = await EsourceEndpoints.IngestFhirBundleAsync(
            new FhirBundleIngestRequest("STUDY-101", "SITE-01", "PAT-001", null, "EPIC", bundle), CreateIngestionService(db, clock), CreateMockHttpContext(), ct);

        result.Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult>().Which.StatusCode.Should().Be(400);
        (await db.EhrReconciliationCandidateRecords.CountAsync(ct)).Should().Be(0);
    }

    /// <summary>With no EHR client configured, polling answers 501 instead of inventing candidates (#5432).</summary>
    [Fact]
    public void PollHospitalEhr_WithNoEhrClient_Answers501()
    {
        var result = EsourceEndpoints.PollHospitalEhrAsync(
            new EhrPollRequest(EndpointId: null, StudyId: "STUDY-101", SiteId: "SITE-01", SubjectId: "PAT-001"),
            CreateMockHttpContext());

        result.Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult>().Which.StatusCode.Should().Be(501);
    }

    /// <summary>Listing candidates for a study with none returns an empty page and writes nothing (#5432).</summary>
    [Fact]
    public async Task ListCandidates_OnAnEmptyStudy_ReturnsNothingAndWritesNothing()
    {
        using var db = CreateDbContext($"EhrListEmpty_{Guid.NewGuid():N}");
        var ct = TestContext.Current.CancellationToken;

        var result = await EsourceReconciliationEndpoints.ListCandidatesAsync("STUDY-101", "PAT-001", "SITE-01", "ALL", "ALL", 0, 50, CreateReconciliationService(db), CreateMockHttpContext(), ct);

        var page = result.Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.Ok<EhrCandidateListResponse>>().Subject.Value!;
        page.TotalCount.Should().Be(0);
        page.Candidates.Should().BeEmpty();
        (await db.EhrReconciliationCandidateRecords.CountAsync(ct)).Should().Be(0);
    }

    [Fact]
    [GxPRequirement("PRD-SYS-001")]
    public async Task AcceptCandidate_CommitsValueAndWritesGxPAuditAndESignature()
    {
        // Arrange
        var dbName = $"EhrAcceptTest_{Guid.NewGuid():N}";
        using var db = CreateDbContext(dbName);
        var clock = new FakeClock(new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero));
        var httpContext = CreateMockHttpContext("crc_sarah", "crc");

        // Seed candidate list
        await IngestSampleBundleAsync(db, clock, httpContext, TestContext.Current.CancellationToken);
        var firstCandidate = await db.EhrReconciliationCandidateRecords.FirstAsync(c => c.TargetVariable == "SYSBP", TestContext.Current.CancellationToken);

        var acceptReq = new EhrReconcileAcceptRequest(
            CandidateId: firstCandidate.Id,
            CommitReason: "Coordinator verified EHR source lab against chart notes",
            ChangeReason: "CRC eSource Reconciliation Accept & Commit");

        // Act
        var result = await EsourceReconciliationEndpoints.AcceptCandidateAsync(acceptReq, CreateReconciliationService(db, clock), httpContext, TestContext.Current.CancellationToken);

        // Assert
        var actionObj = result.Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.Ok<EhrReconcileActionResponse>>().Subject.Value;
        actionObj.Should().NotBeNull();
        actionObj!.Success.Should().BeTrue();
        actionObj.Candidate.Status.Should().Be("ACCEPTED");
        actionObj.Candidate.ResolutionAction.Should().Be("ACCEPT_COMMIT");
        actionObj.Candidate.ResolvedBy.Should().Be("crc_sarah");

        var updatedRecord = await db.EhrReconciliationCandidateRecords.FirstAsync(c => c.Id == firstCandidate.Id, TestContext.Current.CancellationToken);
        updatedRecord.Status.Should().Be("ACCEPTED");
        updatedRecord.ElectronicSignatureJson.Should().Contain("crc_sarah");

        var auditLogs = await db.InteropAuditLogs.ToListAsync(TestContext.Current.CancellationToken);
        auditLogs.Should().Contain(a => a.Action == "ESOURCE_CANDIDATE_ACCEPTED" && a.UserId == "crc_sarah");
    }

    [Fact]
    [GxPRequirement("PRD-SYS-001")]
    public async Task RejectCandidate_RequiresRationaleAndPreservesOriginalPayload()
    {
        // Arrange
        var dbName = $"EhrRejectTest_{Guid.NewGuid():N}";
        using var db = CreateDbContext(dbName);
        var clock = new FakeClock(new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero));
        var httpContext = CreateMockHttpContext("crc_sarah", "crc");

        await IngestSampleBundleAsync(db, clock, httpContext, TestContext.Current.CancellationToken);
        var firstCandidate = await db.EhrReconciliationCandidateRecords.FirstAsync(TestContext.Current.CancellationToken);

        // Test 1: Empty rationale fails
        var reconService = CreateReconciliationService(db, clock);
        var emptyReject = new EhrReconcileRejectRequest(CandidateId: firstCandidate.Id, RejectionReason: "", ChangeReason: "Reject attempt");
        var failResult = await EsourceReconciliationEndpoints.RejectCandidateAsync(emptyReject, reconService, httpContext, TestContext.Current.CancellationToken);
        failResult.Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult>();

        // Test 2: Valid rationale succeeds
        var validReject = new EhrReconcileRejectRequest(
            CandidateId: firstCandidate.Id,
            RejectionReason: "Out of visit window observation taken prior to screening consent",
            ChangeReason: "CRC eSource Reconciliation Reject");

        var successResult = await EsourceReconciliationEndpoints.RejectCandidateAsync(validReject, reconService, httpContext, TestContext.Current.CancellationToken);

        // Assert
        var actionObj = successResult.Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.Ok<EhrReconcileActionResponse>>().Subject.Value;
        actionObj.Should().NotBeNull();
        actionObj!.Success.Should().BeTrue();
        actionObj.Candidate.Status.Should().Be("REJECTED");
        actionObj.Candidate.ResolutionReason.Should().Be("Out of visit window observation taken prior to screening consent");

        // Verify non-destructive preservation: original CandidateValueJson and RawFhirResourceJson remain unchanged
        var updatedRecord = await db.EhrReconciliationCandidateRecords.FirstAsync(c => c.Id == firstCandidate.Id, TestContext.Current.CancellationToken);
        updatedRecord.CandidateValueJson.Should().NotBeNullOrEmpty();
        updatedRecord.RawFhirResourceJson.Should().NotBeNullOrEmpty();

        var auditLogs = await db.InteropAuditLogs.ToListAsync(TestContext.Current.CancellationToken);
        auditLogs.Should().Contain(a => a.Action == "ESOURCE_CANDIDATE_REJECTED" && a.UserId == "crc_sarah");
    }

    [Fact]
    public async Task RaiseClinicalQuery_RegistersQueryAndUpdatesCandidateStatus()
    {
        // Arrange
        var dbName = $"EhrQueryTest_{Guid.NewGuid():N}";
        using var db = CreateDbContext(dbName);
        var clock = new FakeClock(new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero));
        var httpContext = CreateMockHttpContext("crc_sarah", "crc");

        await IngestSampleBundleAsync(db, clock, httpContext, TestContext.Current.CancellationToken);
        var mismatchCandidate = await db.EhrReconciliationCandidateRecords.FirstAsync(c => c.TargetVariable == "SYSBP", TestContext.Current.CancellationToken);

        var queryReq = new EhrReconcileQueryRequest(
            CandidateId: mismatchCandidate.Id,
            QueryExplanation: "Blood pressure reading 128 mmHg in EHR conflicts with eCRF 140 mmHg. Requesting investigator confirmation.",
            DiscrepancyType: "VALUE_MISMATCH",
            ChangeReason: "CRC Raised eSource Discrepancy Query");

        // Act
        var result = await EsourceReconciliationEndpoints.RaiseClinicalQueryAsync(queryReq, CreateReconciliationService(db, clock), httpContext, TestContext.Current.CancellationToken);

        // Assert
        var actionObj = result.Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.Ok<EhrReconcileActionResponse>>().Subject.Value;
        actionObj.Should().NotBeNull();
        actionObj!.Success.Should().BeTrue();
        actionObj.ClinicalQueryId.Should().NotBeNullOrEmpty();
        actionObj.Candidate.Status.Should().Be("QUERIED");

        var createdQuery = await db.ClinicalQueries.FirstOrDefaultAsync(q => q.Id == actionObj.ClinicalQueryId, TestContext.Current.CancellationToken);
        createdQuery.Should().NotBeNull();
        createdQuery!.Status.Should().Be("OPEN");
        createdQuery.Explanation.Should().Contain("Blood pressure reading");
    }

    [Fact]
    [GxPRequirement("PRD-SYS-001")]
    public async Task GetProvenanceAudit_ReturnsRawFhirPayloadAndAuditTrail()
    {
        // Arrange
        var dbName = $"EhrProvTest_{Guid.NewGuid():N}";
        using var db = CreateDbContext(dbName);
        var clock = new FakeClock(new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero));
        var httpContext = CreateMockHttpContext("crc_sarah");

        await IngestSampleBundleAsync(db, clock, httpContext, TestContext.Current.CancellationToken);
        var candidate = await db.EhrReconciliationCandidateRecords.FirstAsync(TestContext.Current.CancellationToken);

        // Perform an accept action to generate audit log
        var reconService = CreateReconciliationService(db, clock);
        await EsourceReconciliationEndpoints.AcceptCandidateAsync(new EhrReconcileAcceptRequest(candidate.Id, "Verified against source", "Accept"), reconService, httpContext, TestContext.Current.CancellationToken);

        // Act
        var provResult = await EsourceReconciliationEndpoints.GetProvenanceAuditAsync(candidate.Id, reconService, httpContext, TestContext.Current.CancellationToken);

        // Assert
        var provObj = provResult.Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.Ok<EhrProvenanceResponse>>().Subject.Value;
        provObj.Should().NotBeNull();
        provObj!.CandidateId.Should().Be(candidate.Id);
        provObj.MappingProvenance.Should().NotBeNullOrEmpty();
        provObj.RawFhirResource.Should().NotBeNull();
        provObj.AuditTrail.Should().NotBeEmpty();
    }

    [Fact]
    [GxPRequirement("PRD-SYS-001")]
    public async Task BatchAcceptCandidates_CommitsAllValidCandidatesAndWritesAuditLogs()
    {
        // Arrange
        var dbName = $"EhrBatchAcceptTest_{Guid.NewGuid():N}";
        using var db = CreateDbContext(dbName);
        var clock = new FakeClock(new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero));
        var httpContext = CreateMockHttpContext("crc_sarah", "crc");

        await IngestSampleBundleAsync(db, clock, httpContext, TestContext.Current.CancellationToken);
        var initialCandidates = await db.EhrReconciliationCandidateRecords.Take(2).ToListAsync(TestContext.Current.CancellationToken);
        var idsToAccept = initialCandidates.Select(c => c.Id).ToList();

        var batchReq = new EhrReconcileBatchAcceptRequest(
            CandidateIds: idsToAccept,
            CommitReason: "Batch verified against EHR source data",
            ChangeReason: "CRC eSource Batch Accept");

        // Act
        var result = await EsourceReconciliationEndpoints.BatchAcceptCandidatesAsync(batchReq, CreateReconciliationService(db, clock), httpContext, TestContext.Current.CancellationToken);

        // Assert
        var batchObj = result.Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.Ok<EhrReconcileBatchActionResponse>>().Subject.Value;
        batchObj.Should().NotBeNull();
        batchObj!.Success.Should().BeTrue();
        batchObj.ActionCount.Should().Be(2);
        batchObj.Candidates.Should().OnlyContain(c => c.Status == "ACCEPTED");

        var updatedRecords = await db.EhrReconciliationCandidateRecords.Where(c => idsToAccept.Contains(c.Id)).ToListAsync(TestContext.Current.CancellationToken);
        updatedRecords.Should().OnlyContain(c => c.Status == "ACCEPTED" && c.ElectronicSignatureJson!.Contains("crc_sarah"));

        var auditLogs = await db.InteropAuditLogs.Where(a => a.Action == "ESOURCE_CANDIDATE_BATCH_ACCEPTED").ToListAsync(TestContext.Current.CancellationToken);
        auditLogs.Should().HaveCount(2);
    }

    [Fact]
    [GxPRequirement("PRD-SYS-001")]
    public async Task BatchRejectCandidates_RequiresRationaleAndUpdatesStatus()
    {
        // Arrange
        var dbName = $"EhrBatchRejectTest_{Guid.NewGuid():N}";
        using var db = CreateDbContext(dbName);
        var clock = new FakeClock(new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero));
        var httpContext = CreateMockHttpContext("crc_sarah", "crc");

        await IngestSampleBundleAsync(db, clock, httpContext, TestContext.Current.CancellationToken);
        var initialCandidates = await db.EhrReconciliationCandidateRecords.Take(2).ToListAsync(TestContext.Current.CancellationToken);
        var idsToReject = initialCandidates.Select(c => c.Id).ToList();

        // 1. Empty rationale fails
        var reconService = CreateReconciliationService(db, clock);
        var emptyReq = new EhrReconcileBatchRejectRequest(CandidateIds: idsToReject, RejectionReason: "", ChangeReason: "Reject");
        var failResult = await EsourceReconciliationEndpoints.BatchRejectCandidatesAsync(emptyReq, reconService, httpContext, TestContext.Current.CancellationToken);
        failResult.Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult>();

        // 2. Valid rationale succeeds
        var validReq = new EhrReconcileBatchRejectRequest(
            CandidateIds: idsToReject,
            RejectionReason: "Out of visit window observations",
            ChangeReason: "CRC eSource Batch Reject");

        var successResult = await EsourceReconciliationEndpoints.BatchRejectCandidatesAsync(validReq, reconService, httpContext, TestContext.Current.CancellationToken);

        // Assert
        var batchObj = successResult.Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.Ok<EhrReconcileBatchActionResponse>>().Subject.Value;
        batchObj.Should().NotBeNull();
        batchObj!.Success.Should().BeTrue();
        batchObj.ActionCount.Should().Be(2);
        batchObj.Candidates.Should().OnlyContain(c => c.Status == "REJECTED" && c.ResolutionReason == "Out of visit window observations");

        var auditLogs = await db.InteropAuditLogs.Where(a => a.Action == "ESOURCE_CANDIDATE_BATCH_REJECTED").ToListAsync(TestContext.Current.CancellationToken);
        auditLogs.Should().HaveCount(2);
    }

    [Fact]
    public async Task BatchAcceptCandidates_ExceedingLimit_ReturnsBadRequest()
    {
        // Arrange
        var dbName = $"EhrBatchLimitTest_{Guid.NewGuid():N}";
        using var db = CreateDbContext(dbName);
        var clock = new FakeClock(new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero));
        var httpContext = CreateMockHttpContext();

        var overLimitIds = new List<string>();
        for (int i = 0; i < 101; i++)
        {
            overLimitIds.Add($"cand-limit-{i}");
        }

        var req = new EhrReconcileBatchAcceptRequest(CandidateIds: overLimitIds, CommitReason: "Batch accept", ChangeReason: null);

        // Act
        var result = await EsourceReconciliationEndpoints.BatchAcceptCandidatesAsync(req, CreateReconciliationService(db, clock), httpContext, TestContext.Current.CancellationToken);

        // Assert
        var problem = result.Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult>().Subject;
        problem.StatusCode.Should().Be(400);
        problem.ProblemDetails.Detail.Should().Contain("100 candidate items");
    }

    [Fact]
    public async Task BatchOperation_WithNonExistentCandidateId_RollsBackTransaction()
    {
        // Arrange
        var dbName = $"EhrBatchRollbackTest_{Guid.NewGuid():N}";
        using var db = CreateDbContext(dbName);
        var clock = new FakeClock(new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero));
        var httpContext = CreateMockHttpContext();

        await IngestSampleBundleAsync(db, clock, httpContext, TestContext.Current.CancellationToken);
        var validCandidate = await db.EhrReconciliationCandidateRecords.FirstAsync(TestContext.Current.CancellationToken);

        var mixedIds = new List<string> { validCandidate.Id, "non-existent-candidate-id-999" };
        var batchReq = new EhrReconcileBatchAcceptRequest(CandidateIds: mixedIds, CommitReason: "Test rollback", ChangeReason: null);

        // Act
        var result = await EsourceReconciliationEndpoints.BatchAcceptCandidatesAsync(batchReq, CreateReconciliationService(db, clock), httpContext, TestContext.Current.CancellationToken);

        // Assert
        var problem = result.Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult>().Subject;
        problem.StatusCode.Should().Be(404);
        problem.ProblemDetails.Detail.Should().Contain("non-existent-candidate-id-999");

        // Verify valid candidate was NOT committed/changed
        var unchangedCandidate = await db.EhrReconciliationCandidateRecords.FirstAsync(c => c.Id == validCandidate.Id, TestContext.Current.CancellationToken);
        unchangedCandidate.Status.Should().Be("PENDING_REVIEW");
    }

    /// <summary>
    /// Candidates of a study the caller is not assigned to are hidden from lists and lookups, and accepting one is
    /// refused without changing it (#5361).
    /// </summary>
    [Fact]
    public async Task CandidatesOutsideTheCallersStudies_AreHiddenAndCannotBeAccepted()
    {
        using var db = CreateDbContext($"EhrStudyScope_{Guid.NewGuid():N}");
        var clock = new FakeClock(new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero));
        var ct = TestContext.Current.CancellationToken;
        await IngestSampleBundleAsync(db, clock, CreateMockHttpContext(), ct);
        var candidate = await db.EhrReconciliationCandidateRecords.FirstAsync(ct);
        var outsider = CreateMockHttpContext("crc_other", "crc", "STUDY-202");

        var reconService = CreateReconciliationService(db, clock);
        var list = await EsourceReconciliationEndpoints.ListCandidatesAsync(null, null, null, "ALL", "ALL", 0, 50, reconService, outsider, ct);
        var lookup = await EsourceReconciliationEndpoints.GetCandidateByIdAsync(candidate.Id, reconService, outsider, ct);
        var accept = await EsourceReconciliationEndpoints.AcceptCandidateAsync(
            new EhrReconcileAcceptRequest(candidate.Id, "Verified", "Accept"), reconService, outsider, ct);

        var listed = list.Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.Ok<EhrCandidateListResponse>>().Subject.Value!;
        listed.Candidates.Should().NotContain(c => c.StudyId == "STUDY-101");
        lookup.Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult>().Which.StatusCode.Should().Be(404);
        accept.Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult>().Which.StatusCode.Should().Be(403);
        (await db.EhrReconciliationCandidateRecords.SingleAsync(c => c.Id == candidate.Id, ct)).Status.Should().Be("PENDING_REVIEW");
        (await db.InteropAuditLogs.CountAsync(ct)).Should().Be(0);
    }

    /// <summary>Polling or ingesting EHR data for a study the caller is not assigned to writes nothing (#5361).</summary>
    [Fact]
    public async Task PollAndIngest_ForAStudyOutsideTheCallersStudies_AreRefusedAndWriteNothing()
    {
        using var db = CreateDbContext($"EhrIngestScope_{Guid.NewGuid():N}");
        var clock = new FakeClock(new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero));
        var ct = TestContext.Current.CancellationToken;
        var outsider = CreateMockHttpContext("crc_other", "crc", "STUDY-202");

        var poll = EsourceEndpoints.PollHospitalEhrAsync(
            new EhrPollRequest(EndpointId: "none", StudyId: "STUDY-101", SiteId: "SITE-01", SubjectId: "PAT-001"), outsider);
        var ingest = await EsourceEndpoints.IngestFhirBundleAsync(
            new FhirBundleIngestRequest(StudyId: "STUDY-101", SiteId: "SITE-01", SubjectId: "PAT-001", SubjectPseudonym: null, EhrSystemId: "EPIC", RawFhirBundleJson: SampleBundle),
            CreateIngestionService(db, clock), outsider, ct);

        poll.Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult>().Which.StatusCode.Should().Be(403);
        ingest.Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult>().Which.StatusCode.Should().Be(403);
        (await db.EhrReconciliationCandidateRecords.CountAsync(ct)).Should().Be(0);
    }

    private static HttpContext CreateSiteScopedHttpContext(
        string userName,
        string role,
        IReadOnlyList<string> studies,
        IReadOnlyList<string> sites,
        string? tenantId = DefaultTenantId)
    {
        var context = new DefaultHttpContext();
        var claims = new[]
        {
            new Claim(ClaimTypes.Name, userName),
            new Claim(ClaimTypes.NameIdentifier, userName),
            new Claim(ClaimTypes.Role, role),
        };
        context.User = new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth"));
        context.Items[GatewayAuthenticationHandler.PrincipalItemKey] = new Principal
        {
            UserId = userName,
            TenantId = tenantId,
            Roles = [role],
            AssignedStudies = studies,
            AssignedSites = sites,
        };
        return context;
    }

    [Fact]
    public async Task IngestFhirBundle_TrimsInputsAndDeduplicatesRepeatedObservationsWithinBundle()
    {
        using var db = CreateDbContext($"EhrIngestTrimDedup_{Guid.NewGuid():N}");
        var clock = new FakeClock(new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero));
        var ct = TestContext.Current.CancellationToken;
        var site1Caller = CreateSiteScopedHttpContext("crc_site1", "crc", ["STUDY-101"], ["SITE-01"]);

        const string duplicateEntryBundle = """
            {
              "resourceType": "Bundle",
              "type": "collection",
              "entry": [
                { "resource": { "resourceType": "Observation", "id": "obs-bp-1", "status": "final",
                    "code": { "coding": [ { "system": "http://loinc.org", "code": "8480-6" } ] },
                    "effectiveDateTime": "2026-09-30T08:15:00Z",
                    "valueQuantity": { "value": 128, "unit": "mmHg" } } },
                { "resource": { "resourceType": "Observation", "id": "obs-bp-1", "status": "final",
                    "code": { "coding": [ { "system": "http://loinc.org", "code": "8480-6" } ] },
                    "effectiveDateTime": "2026-09-30T08:15:00Z",
                    "valueQuantity": { "value": 130, "unit": "mmHg" } } }
              ]
            }
            """;

        var ingestionService = CreateIngestionService(db, clock);
        var firstResult = await EsourceEndpoints.IngestFhirBundleAsync(
            new FhirBundleIngestRequest("STUDY-101", "SITE-01", "PAT-001", "PSEUDO-001", "EPIC", duplicateEntryBundle),
            ingestionService, site1Caller, ct);

        var firstResponse = firstResult.Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.Ok<FhirBundleIngestResponse>>().Subject.Value!;
        firstResponse.CandidateCount.Should().Be(1);
        firstResponse.Candidates.Should().ContainSingle();
        string candidateId = firstResponse.Candidates[0].Id;

        var paddedRetryResult = await EsourceEndpoints.IngestFhirBundleAsync(
            new FhirBundleIngestRequest("  STUDY-101  ", "  SITE-01  ", "  PAT-001  ", "  PSEUDO-001  ", "  EPIC  ", duplicateEntryBundle),
            ingestionService, site1Caller, ct);

        var retryResponse = paddedRetryResult.Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.Ok<FhirBundleIngestResponse>>().Subject.Value!;
        retryResponse.CandidateCount.Should().Be(1);
        retryResponse.Candidates.Should().ContainSingle().Which.Id.Should().Be(candidateId);

        var stored = await db.EhrReconciliationCandidateRecords.SingleAsync(ct);
        stored.StudyId.Should().Be("STUDY-101");
        stored.SiteId.Should().Be("SITE-01");
        stored.SubjectId.Should().Be("PAT-001");
        stored.EhrSystemId.Should().Be("EPIC");
    }

    [Fact]
    public async Task IngestFhirBundle_DistinctSubjectsAcrossSitesSharingResourceId_IngestIndependently()
    {
        using var db = CreateDbContext($"EhrIngestDistinctSites_{Guid.NewGuid():N}");
        var clock = new FakeClock(new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero));
        var ct = TestContext.Current.CancellationToken;
        var crcSite1 = CreateSiteScopedHttpContext("crc_site1", "crc", ["STUDY-01"], ["SITE-01"]);
        var crcSite2 = CreateSiteScopedHttpContext("crc_site2", "crc", ["STUDY-01"], ["SITE-02"]);

        var ingestionService = CreateIngestionService(db, clock);
        var site1Result = await EsourceEndpoints.IngestFhirBundleAsync(
            new FhirBundleIngestRequest("STUDY-01", "SITE-01", "SUBJ-01", "PSEUDO-01", "EPIC-S1", SampleBundle),
            ingestionService, crcSite1, ct);
        var site2Result = await EsourceEndpoints.IngestFhirBundleAsync(
            new FhirBundleIngestRequest("STUDY-01", "SITE-02", "SUBJ-02", "PSEUDO-02", "EPIC-S2", SampleBundle),
            ingestionService, crcSite2, ct);

        site1Result.Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.Ok<FhirBundleIngestResponse>>()
            .Subject.Value!.CandidateCount.Should().Be(2);
        site2Result.Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.Ok<FhirBundleIngestResponse>>()
            .Subject.Value!.CandidateCount.Should().Be(2);

        (await db.EhrReconciliationCandidateRecords.CountAsync(ct)).Should().Be(4);
        (await db.EhrReconciliationCandidateRecords.CountAsync(c => c.SiteId == "SITE-01" && c.SubjectId == "SUBJ-01", ct)).Should().Be(2);
        (await db.EhrReconciliationCandidateRecords.CountAsync(c => c.SiteId == "SITE-02" && c.SubjectId == "SUBJ-02", ct)).Should().Be(2);
    }

    [Fact]
    public async Task IngestFhirBundle_CrossSiteSubjectCollision_BlocksSingleSiteWith403AndMultiSiteWith409()
    {
        using var db = CreateDbContext($"EhrIngestCrossSiteCollision_{Guid.NewGuid():N}");
        var clock = new FakeClock(new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero));
        var ct = TestContext.Current.CancellationToken;
        var crcSite2 = CreateSiteScopedHttpContext("crc_site2", "crc", ["STUDY-01"], ["SITE-02"]);
        var crcSite1 = CreateSiteScopedHttpContext("crc_site1", "crc", ["STUDY-01"], ["SITE-01"]);
        var crcMultiSite = CreateSiteScopedHttpContext("crc_both", "crc", ["STUDY-01"], ["SITE-01", "SITE-02"]);

        var ingestionService = CreateIngestionService(db, clock);
        var seedResult = await EsourceEndpoints.IngestFhirBundleAsync(
            new FhirBundleIngestRequest("STUDY-01", "SITE-02", "SUBJ-02", "PSEUDO-SITE02-CANARY", "SITE02-HOSPITAL-EHR-CANARY", SampleBundle),
            ingestionService, crcSite2, ct);
        seedResult.Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.Ok<FhirBundleIngestResponse>>();

        var singleSiteProbe = await EsourceEndpoints.IngestFhirBundleAsync(
            new FhirBundleIngestRequest("STUDY-01", "SITE-01", "SUBJ-02", "PROBE", "EPIC-METRO", SampleBundle),
            ingestionService, crcSite1, ct);

        var forbidden = singleSiteProbe.Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult>().Subject;
        forbidden.StatusCode.Should().Be(403);
        forbidden.ProblemDetails.Detail.Should().NotContain("PSEUDO-SITE02-CANARY")
            .And.NotContain("SITE02-HOSPITAL-EHR-CANARY")
            .And.NotContain("SITE-02");

        var multiSiteConflict = await EsourceEndpoints.IngestFhirBundleAsync(
            new FhirBundleIngestRequest("STUDY-01", "SITE-01", "SUBJ-02", "PROBE", "EPIC-METRO", SampleBundle),
            ingestionService, crcMultiSite, ct);

        var conflict = multiSiteConflict.Should().BeOfType<Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult>().Subject;
        conflict.StatusCode.Should().Be(409);
        conflict.ProblemDetails.Detail.Should().NotContain("PSEUDO-SITE02-CANARY")
            .And.NotContain("SITE02-HOSPITAL-EHR-CANARY")
            .And.NotContain("SITE-02");

        (await db.EhrReconciliationCandidateRecords.CountAsync(ct)).Should().Be(2);
        (await db.EhrReconciliationCandidateRecords.AllAsync(c => c.SiteId == "SITE-02", ct)).Should().BeTrue();
    }

    [Fact]
    [GxPRequirement("PRD-ESR-001")]
    public void FhirObservationMapper_PreservesDateOnlyPrecisionWithoutUtcMidnightCoercion()
    {
        const string bundle = """
            {
              "resourceType": "Bundle",
              "entry": [
                {
                  "resource": {
                    "resourceType": "Observation",
                    "id": "obs-year",
                    "code": { "coding": [{ "system": "http://loinc.org", "code": "8480-6" }] },
                    "valueQuantity": { "value": 120, "unit": "mmHg" },
                    "effectiveDateTime": "2026"
                  }
                },
                {
                  "resource": {
                    "resourceType": "Observation",
                    "id": "obs-month",
                    "code": { "coding": [{ "system": "http://loinc.org", "code": "8462-4" }] },
                    "valueQuantity": { "value": 80, "unit": "mmHg" },
                    "effectiveDateTime": "2026-06"
                  }
                },
                {
                  "resource": {
                    "resourceType": "Observation",
                    "id": "obs-day",
                    "code": { "coding": [{ "system": "http://loinc.org", "code": "8867-4" }] },
                    "valueQuantity": { "value": 72, "unit": "/min" },
                    "effectiveDateTime": "2026-06-15"
                  }
                }
              ]
            }
            """;

        var now = new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero);
        var mapped = FhirObservationMapper.Map(bundle, new FhirObservationMapper.Target("PAT-001", "P-001", "EPIC"), now);

        mapped.Skipped.Should().BeEmpty();
        mapped.Candidates.Should().HaveCount(3);

        var byId = mapped.Candidates.ToDictionary(c => c.FhirResourceId);
        byId["obs-year"].SourceTimestamp.Should().BeNull();
        byId["obs-year"].SourceTimestampRaw.Should().Be("2026");
        byId["obs-year"].SourceTimestampPrecision.Should().Be("Year");
        byId["obs-year"].SourceOffsetMinutes.Should().BeNull();

        byId["obs-month"].SourceTimestamp.Should().BeNull();
        byId["obs-month"].SourceTimestampRaw.Should().Be("2026-06");
        byId["obs-month"].SourceTimestampPrecision.Should().Be("Month");

        byId["obs-day"].SourceTimestamp.Should().BeNull();
        byId["obs-day"].SourceTimestampRaw.Should().Be("2026-06-15");
        byId["obs-day"].SourceTimestampPrecision.Should().Be("Day");
    }

    [Fact]
    [GxPRequirement("PRD-ESR-001")]
    public void FhirObservationMapper_PreservesOffsetAndFhirTimezoneExtension_AndRejectsDstAmbiguity()
    {
        const string bundle = """
            {
              "resourceType": "Bundle",
              "entry": [
                {
                  "resource": {
                    "resourceType": "Observation",
                    "id": "obs-valid-ny",
                    "code": { "coding": [{ "system": "http://loinc.org", "code": "8480-6" }] },
                    "valueQuantity": { "value": 124, "unit": "mmHg" },
                    "effectiveDateTime": "2026-06-15T09:30:00-04:00",
                    "_effectiveDateTime": {
                      "extension": [
                        { "url": "http://hl7.org/fhir/StructureDefinition/timezone", "valueCode": "America/New_York" }
                      ]
                    }
                  }
                },
                {
                  "resource": {
                    "resourceType": "Observation",
                    "id": "obs-dst-gap",
                    "code": { "coding": [{ "system": "http://loinc.org", "code": "8462-4" }] },
                    "valueQuantity": { "value": 78, "unit": "mmHg" },
                    "effectiveDateTime": "2026-03-08T02:30:00",
                    "_effectiveDateTime": {
                      "extension": [
                        { "url": "http://hl7.org/fhir/StructureDefinition/timezone", "valueCode": "America/New_York" }
                      ]
                    }
                  }
                },
                {
                  "resource": {
                    "resourceType": "Observation",
                    "id": "obs-dst-fold-unoffset",
                    "code": { "coding": [{ "system": "http://loinc.org", "code": "8867-4" }] },
                    "valueQuantity": { "value": 70, "unit": "/min" },
                    "effectiveDateTime": "2026-11-01T01:30:00",
                    "_effectiveDateTime": {
                      "extension": [
                        { "url": "http://hl7.org/fhir/StructureDefinition/timezone", "valueCode": "America/New_York" }
                      ]
                    }
                  }
                },
                {
                  "resource": {
                    "resourceType": "Observation",
                    "id": "obs-zone-mismatch",
                    "code": { "coding": [{ "system": "http://loinc.org", "code": "2339-0" }] },
                    "valueQuantity": { "value": 98, "unit": "mg/dL" },
                    "effectiveDateTime": "2026-06-15T09:30:00-05:00",
                    "_effectiveDateTime": {
                      "extension": [
                        { "url": "http://hl7.org/fhir/StructureDefinition/timezone", "valueCode": "America/New_York" }
                      ]
                    }
                  }
                }
              ]
            }
            """;

        var now = new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero);
        var mapped = FhirObservationMapper.Map(bundle, new FhirObservationMapper.Target("PAT-001", "P-001", "EPIC"), now);

        mapped.Candidates.Should().ContainSingle();
        var valid = mapped.Candidates[0];
        valid.FhirResourceId.Should().Be("obs-valid-ny");
        valid.SourceTimestamp.Should().Be(new DateTimeOffset(2026, 6, 15, 13, 30, 0, TimeSpan.Zero));
        valid.SourceTimestampRaw.Should().Be("2026-06-15T09:30:00-04:00");
        valid.SourceTimestampPrecision.Should().Be("Second");
        valid.SourceOffsetMinutes.Should().Be(-240);
        valid.SourceTimeZone.Should().Be("America/New_York");

        var dto = EsourceQueryAndProvenanceHelper.ToDto(valid);
        dto.SourceTimestamp.Should().Be(new DateTimeOffset(2026, 6, 15, 9, 30, 0, TimeSpan.FromHours(-4)));
        dto.SourceTimestamp!.Value.Offset.Should().Be(TimeSpan.FromHours(-4));
        dto.SourceTimeZone.Should().Be("America/New_York");

        mapped.Skipped.Should().HaveCount(3);
        mapped.Skipped.Should().Contain(s => s.Contains("obs-dst-gap") && s.Contains("spring-forward", StringComparison.OrdinalIgnoreCase));
        mapped.Skipped.Should().Contain(s => s.Contains("obs-dst-fold-unoffset") && s.Contains("ambiguous", StringComparison.OrdinalIgnoreCase));
        mapped.Skipped.Should().Contain(s => s.Contains("obs-zone-mismatch") && s.Contains("does not match", StringComparison.OrdinalIgnoreCase));
    }
}
