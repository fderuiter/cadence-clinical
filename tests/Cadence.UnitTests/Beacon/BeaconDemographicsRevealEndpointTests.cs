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
using Cadence.Core.GxP.Security;
using Cadence.Database.Tenancy;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Persistence;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

using Xunit;

namespace Cadence.UnitTests.Beacon;

/// <summary>
/// HTTP endpoint tests proving pseudonymous-by-default subject reads (<c>GET /api/v1/beacon/subjects</c>,
/// <c>GET /api/v1/beacon/subjects/{subjectId}</c>) and audited PII reveal
/// (<c>POST /api/v1/beacon/subjects/{subjectId}/demographics/reveal</c>) enforcing capability,
/// site clinical authority, study/site scope, mandatory <c>X-Change-Reason</c>, and zero-PII Merkle auditing.
/// </summary>
[Trait("Category", "Unit")]
public sealed class BeaconDemographicsRevealEndpointTests : IDisposable
{
    private const string StudyCode = "STUDY-PII-01";
    private const string SiteCode = "SITE-PII-01";
    private const string OtherSiteCode = "SITE-PII-99";
    private const string SubjectCode = "SUBJ-PII-001";
    private const string NoDemoSubjectCode = "SUBJ-PII-NODEMO";
    private const string MissingSubjectCode = "SUBJ-PII-MISSING";

    private static readonly JsonSerializerOptions PlatformJsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    private readonly SqliteConnection _sqliteConnection;
    private readonly RecordingMerkleAuditService _auditCapture = new();
    private readonly WebApplicationFactory<Cadence.Platform.Host.Program> _factory;

    public BeaconDemographicsRevealEndpointTests()
    {
        _sqliteConnection = new SqliteConnection("DataSource=:memory:");
        _sqliteConnection.Open();

        _factory = new WebApplicationFactory<Cadence.Platform.Host.Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development")
                .UseTestPlatformHostSettings()
                .UseTestDemographicsKey()
                .UseTestRandomizationKey()
                .UseTestCgtBarcodeKey()
                .UseTestBiometricLivenessKey()
                .UseTestBeaconComprehensionKey();
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["PlatformHost:EnableKernelPersistence"] = "false",
                    ["ConnectionStrings:cadence"] = TestHostSettings.PostgresConnectionString,
                    ["GATEWAY_SECRET"] = TestSecurityContext.GatewaySecret,
                    ["AUDIT_LOG_SECRET_KEY"] = TestSecurityContext.AuditLogSecretKey,
                });
            });
            builder.ConfigureTestServices(services =>
            {
                TestSupport.TestEfServiceProviders.RemoveBackgroundHostedServices(services);
                services.RemoveAll<DbContextOptions<BeaconDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<BeaconDbContext>>();
                services.AddDbContext<BeaconDbContext>(options =>
                {
                    options.UseSqlite(_sqliteConnection);
                    options.UseInternalServiceProvider(TestSupport.TestEfServiceProviders.Sqlite);
                    options.AddInterceptors(new Cadence.Database.GxPAuditInterceptor(() => "crc-pii-1", Cadence.Kernel.Time.SystemClock.Instance));
                });
                services.RemoveAll<IGxPMerkleAuditService>();
                services.RemoveAll<IGxPMerkleAuditService<BeaconDbContext>>();
                services.AddSingleton(_auditCapture);
                services.AddSingleton<IGxPMerkleAuditService>(_auditCapture);
                services.AddSingleton<IGxPMerkleAuditService<BeaconDbContext>>(_auditCapture);
                services.AddSingleton<IGxPClinicalWriteLock, AlwaysWritableClinicalLock>();
                services.AddLogging(logging =>
                {
                    logging.AddFilter("Microsoft.EntityFrameworkCore", LogLevel.None);
                    logging.AddFilter("MassTransit", LogLevel.None);
                });
            });
        });

        using (IServiceScope initScope = _factory.Services.CreateScope())
        {
            BeaconDbContext db = initScope.ServiceProvider.GetRequiredService<BeaconDbContext>();
            db.Database.EnsureCreated();
        }

        IGxPAuthorityStore store = _factory.Services.GetRequiredService<IGxPAuthorityStore>();
        var tenantId = new ClinicalTenantId(StandaloneTenantModelExtensions.ParseOrEmpty(TestSecurityContext.TenantCode));

        store.Grant(tenantId, "crc-authorized", "beacon.subjects.write");
        store.Grant(tenantId, "crc-authorized", "beacon.subjects.read");
        store.Grant(tenantId, "crc-authorized", "beacon.subjects.pii.reveal");

        store.Grant(tenantId, "crc-read-only", "beacon.subjects.read");

        store.Grant(tenantId, "sponsor-monitor", "beacon.subjects.read");
        store.Grant(tenantId, "sponsor-monitor", "beacon.subjects.pii.reveal");

        store.Grant(tenantId, "crc-other-site", "beacon.subjects.read");
        store.Grant(tenantId, "crc-other-site", "beacon.subjects.pii.reveal");
    }

    public void Dispose()
    {
        _factory.Dispose();
        _sqliteConnection.Dispose();
    }

    [Fact]
    [GxPRequirement("PRD-SUB-001")]
    public async Task SubjectReads_ArePseudonymousByDefault_AndRevealEnforcesAuthScopeReasonAndZeroPiiAudit()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;

        var authorizedCrc = new GatewayIdentity(
            UserId: "crc-authorized",
            Roles: ["crc"],
            SiteIds: [SiteCode],
            TenantId: TestSecurityContext.TenantCode,
            ChangeReason: "Screen participant with encrypted demographics",
            StudyIds: [StudyCode]);

        // Seed subject with demographics and one without demographics.
        using (HttpClient seedClient = _factory.CreateSignedClient(authorizedCrc))
        {
            HttpResponseMessage createWithDemo = await seedClient.PostAsJsonAsync(
                "/api/v1/beacon/subjects",
                new
                {
                    subject_code = SubjectCode,
                    study_key = StudyCode,
                    site_key = SiteCode,
                    demographics = new
                    {
                        name = "Jane Synthetic",
                        birthdate = "1988-09-21",
                        gender = "F",
                        race = "Asian",
                    },
                    strat_factors = new Dictionary<string, object?> { ["cohort"] = "A" },
                    change_reason = "Initial screening",
                },
                PlatformJsonOptions,
                ct);
            createWithDemo.StatusCode.Should().Be(HttpStatusCode.Created, await createWithDemo.Content.ReadAsStringAsync(ct));
            string createBody = await createWithDemo.Content.ReadAsStringAsync(ct);
            createBody.Should().NotContain("Jane Synthetic");
            createBody.Should().NotContain("1988-09-21");

            HttpResponseMessage createNoDemo = await seedClient.PostAsJsonAsync(
                "/api/v1/beacon/subjects",
                new
                {
                    subject_code = NoDemoSubjectCode,
                    study_key = StudyCode,
                    site_key = SiteCode,
                    change_reason = "Initial screening without demographics",
                },
                PlatformJsonOptions,
                ct);
            createNoDemo.StatusCode.Should().Be(HttpStatusCode.Created, await createNoDemo.Content.ReadAsStringAsync(ct));
        }

        // 1. Standard GET /subjects and GET /subjects/{subjectId} must return demographics: null.
        using (HttpClient readClient = _factory.CreateSignedClient(authorizedCrc))
        {
            HttpResponseMessage listResp = await readClient.GetAsync($"/api/v1/beacon/subjects?study_key={StudyCode}", ct);
            listResp.StatusCode.Should().Be(HttpStatusCode.OK);
            string listBody = await listResp.Content.ReadAsStringAsync(ct);
            listBody.Should().NotContain("Jane Synthetic");
            listBody.Should().NotContain("1988-09-21");

            HttpResponseMessage detailResp = await readClient.GetAsync($"/api/v1/beacon/subjects/{SubjectCode}", ct);
            detailResp.StatusCode.Should().Be(HttpStatusCode.OK);
            string detailBody = await detailResp.Content.ReadAsStringAsync(ct);
            detailBody.Should().NotContain("Jane Synthetic");
            detailBody.Should().NotContain("1988-09-21");
            using JsonDocument detailDoc = JsonDocument.Parse(detailBody);
            detailDoc.RootElement.GetProperty("demographics").ValueKind.Should().Be(JsonValueKind.Null);
        }

        string revealPath = $"/api/v1/beacon/subjects/{SubjectCode}/demographics/reveal";

        // 2. Caller with only beacon.subjects.read (no beacon.subjects.pii.reveal) -> 403 Forbidden.
        var readOnlyCrc = authorizedCrc with { UserId = "crc-read-only", ChangeReason = "Identity check" };
        using (HttpClient readOnlyClient = _factory.CreateSignedClient(readOnlyCrc))
        {
            HttpResponseMessage resp = await readOnlyClient.PostAsync(revealPath, content: null, ct);
            resp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        // 3. Sponsor monitor even with beacon.subjects.pii.reveal -> 403 Forbidden (Site/Sponsor separation).
        var sponsorMonitor = authorizedCrc with
        {
            UserId = "sponsor-monitor",
            Roles = ["sponsor_monitor"],
            ChangeReason = "Sponsor review",
        };
        using (HttpClient sponsorClient = _factory.CreateSignedClient(sponsorMonitor))
        {
            HttpResponseMessage resp = await sponsorClient.PostAsync(revealPath, content: null, ct);
            resp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        // 4. CRC assigned to a different site -> 403 Forbidden (scope guard).
        var otherSiteCrc = authorizedCrc with
        {
            UserId = "crc-other-site",
            SiteIds = [OtherSiteCode],
            ChangeReason = "Cross-site attempt",
        };
        using (HttpClient otherSiteClient = _factory.CreateSignedClient(otherSiteCrc))
        {
            HttpResponseMessage resp = await otherSiteClient.PostAsync(revealPath, content: null, ct);
            resp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        // 5. Authorized CRC without X-Change-Reason -> 400 BEACON.CHANGE_REASON_REQUIRED.
        var missingReasonCrc = authorizedCrc with { ChangeReason = null };
        using (HttpClient noReasonClient = _factory.CreateSignedClient(missingReasonCrc))
        {
            HttpResponseMessage resp = await noReasonClient.PostAsync(revealPath, content: null, ct);
            resp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await resp.Content.ReadAsStringAsync(ct)).Should().Contain("BEACON.CHANGE_REASON_REQUIRED");
        }

        // 6. Subject without demographics or non-existent subject -> 404 Not Found.
        using (HttpClient authClient = _factory.CreateSignedClient(authorizedCrc with { ChangeReason = "Verify participant identity" }))
        {
            HttpResponseMessage noDemoResp = await authClient.PostAsync(
                $"/api/v1/beacon/subjects/{NoDemoSubjectCode}/demographics/reveal", content: null, ct);
            noDemoResp.StatusCode.Should().Be(HttpStatusCode.NotFound);

            HttpResponseMessage missingSubjectResp = await authClient.PostAsync(
                $"/api/v1/beacon/subjects/{MissingSubjectCode}/demographics/reveal", content: null, ct);
            missingSubjectResp.StatusCode.Should().Be(HttpStatusCode.NotFound);

            // 7. Authorized CRC with reason -> 200 OK with plaintext demographics + zero-PII Merkle audit entry.
            HttpResponseMessage revealResp = await authClient.PostAsync(revealPath, content: null, ct);
            revealResp.StatusCode.Should().Be(HttpStatusCode.OK, await revealResp.Content.ReadAsStringAsync(ct));

            SubjectDemographicsRevealResponse? payload = await revealResp.Content
                .ReadFromJsonAsync<SubjectDemographicsRevealResponse>(PlatformJsonOptions, ct);
            payload.Should().NotBeNull();
            payload!.SubjectKey.Should().Be(SubjectCode);
            payload.Demographics["name"]?.ToString().Should().Be("Jane Synthetic");
            payload.Demographics["birthdate"]?.ToString().Should().Be("1988-09-21");
            payload.Demographics["gender"]?.ToString().Should().Be("F");
            payload.Demographics["race"]?.ToString().Should().Be("Asian");
            payload.DisclosedFields.Should().Equal("birthdate", "gender", "name", "race");
        }

        List<GxPAuditEntryInput> revealAudits = _auditCapture.Entries
            .Where(e => string.Equals(e.Action, "SUBJECT_DEMOGRAPHICS_REVEALED", StringComparison.Ordinal))
            .ToList();
        revealAudits.Should().ContainSingle();
        GxPAuditEntryInput revealAudit = revealAudits[0];
        revealAudit.ActorId.Should().Be("crc-authorized");
        revealAudit.ReasonForChange.Should().Be("Verify participant identity");
        revealAudit.PayloadJson.Should().Contain("\"disclosed_fields\":[\"birthdate\",\"gender\",\"name\",\"race\"]");
        revealAudit.PayloadJson.Should().NotContain("Jane Synthetic");
        revealAudit.PayloadJson.Should().NotContain("1988-09-21");
    }

    private sealed class AlwaysWritableClinicalLock : IGxPClinicalWriteLock
    {
        public Task<bool> IsWritableAsync(
            string studyCode,
            string? siteCode,
            string? subjectCode,
            CancellationToken cancellationToken) => Task.FromResult(true);
    }

    private sealed class RecordingMerkleAuditService : IGxPMerkleAuditService, IGxPMerkleAuditService<BeaconDbContext>
    {
        private readonly object _gate = new();
        private readonly List<GxPAuditEntryInput> _entries = [];

        public IReadOnlyList<GxPAuditEntryInput> Entries
        {
            get
            {
                lock (_gate)
                {
                    return [.. _entries];
                }
            }
        }

        public GxPAuditChainEntry Append(GxPAuditEntryInput input)
        {
            lock (_gate)
            {
                _entries.Add(input);
                return new GxPAuditChainEntry(
                    Guid.NewGuid(),
                    input.TenantId,
                    input.ActorId,
                    input.Action,
                    input.EntityName,
                    input.EntityKey,
                    input.ReasonForChange,
                    "GENESIS",
                    $"hash-{_entries.Count}",
                    input.OccurredAtUtc);
            }
        }

        public Task<GxPAuditChainEntry> AppendAsync(GxPAuditEntryInput input, CancellationToken cancellationToken = default) =>
            Task.FromResult(Append(input));

        public IReadOnlyList<GxPAuditChainEntry> GetChain(ClinicalTenantId tenantId, string? entityName = null) => [];

        public Task<IReadOnlyList<GxPAuditChainEntry>> GetChainAsync(ClinicalTenantId tenantId, string? entityName = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(GetChain(tenantId, entityName));

        public GxPAuditVerificationResult VerifyChain(ClinicalTenantId tenantId, string? entityName = null) =>
            new(true, _entries.Count, null);

        public Task<GxPAuditVerificationResult> VerifyChainAsync(ClinicalTenantId tenantId, string? entityName = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(VerifyChain(tenantId, entityName));
    }
}
