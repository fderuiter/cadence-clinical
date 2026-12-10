using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain.Audit;
using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Signatures;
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
/// HTTP endpoint tests proving that <c>POST /api/v1/beacon/subjects/{subjectId}/consent</c> and
/// <c>POST /api/v1/beacon/subjects/{subjectId}/consents</c> enforce step-up 21 CFR Part 11 <c>X-Sig-Token</c>
/// verification, single-use replay protection, and server-verified signer claim derivation.
/// </summary>
[Trait("Category", "Unit")]
public sealed class BeaconSubjectConsentSignatureEndpointTests : IDisposable
{
    private const string StudyCode = "STUDY-BEACON-SIG-01";
    private const string SiteCode = "SITE-BEACON-SIG-01";
    private const string SubjectCode = "SUBJ-SIG-001";

    private static readonly JsonSerializerOptions PlatformJsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    private readonly SqliteConnection _sqliteConnection;
    private readonly RecordingMerkleAuditService _auditCapture = new();
    private readonly WebApplicationFactory<Cadence.Platform.Host.Program> _factory;

    public BeaconSubjectConsentSignatureEndpointTests()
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
                    options.AddInterceptors(new Cadence.Database.GxPAuditInterceptor(() => "crc-beacon-1", Cadence.Kernel.Time.SystemClock.Instance));
                });
                services.RemoveAll<ISigTokenUseStore>();
                services.AddSingleton<ISigTokenUseStore, ReplayCache>();
                services.RemoveAll<IGxPMerkleAuditService>();
                services.RemoveAll<IGxPMerkleAuditService<BeaconDbContext>>();
                services.AddSingleton(_auditCapture);
                services.AddSingleton<IGxPMerkleAuditService>(_auditCapture);
                services.AddSingleton<IGxPMerkleAuditService<BeaconDbContext>>(_auditCapture);
                services.RemoveAll<IGxPSignatureReceiptStore>();
                services.AddSingleton<IGxPSignatureReceiptStore, InMemoryGxPSignatureReceiptStore>();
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
        store.Grant(tenantId, "crc-beacon-1", "beacon.subjects.write");
        store.Grant(tenantId, "crc-beacon-1", "beacon.consent.write");
    }

    public void Dispose()
    {
        _factory.Dispose();
        _sqliteConnection.Dispose();
    }

    [Theory]
    [InlineData("/api/v1/beacon/subjects/SUBJ-SIG-001/consent")]
    [InlineData("/api/v1/beacon/subjects/SUBJ-SIG-001/consents")]
    [GxPRequirement("SRS-SYS-005")]
    public async Task SubjectConsentRoutes_EnforceStepUpSignature_RejectReplay_AndRecordVerifiedSigner(string consentPath)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;

        var identity = new GatewayIdentity(
            UserId: "crc-beacon-1",
            Roles: ["crc"],
            SiteIds: [SiteCode],
            TenantId: TestSecurityContext.TenantCode,
            ChangeReason: "21 CFR Part 11 informed consent capture",
            StudyIds: [StudyCode]);

        // Seed the subject first via POST /api/v1/beacon/subjects.
        using (HttpClient seedClient = _factory.CreateSignedClient(identity))
        {
            var createPayload = new
            {
                subject_code = SubjectCode,
                study_key = StudyCode,
                site_key = SiteCode,
                change_reason = "Screen participant for consent signature test",
            };
            HttpResponseMessage createResp = await seedClient.PostAsJsonAsync(
                "/api/v1/beacon/subjects", createPayload, PlatformJsonOptions, ct);
            createResp.StatusCode.Should().Be(HttpStatusCode.Created, await createResp.Content.ReadAsStringAsync(ct));
        }

        var consentPayload = new SubjectConsentRequest(
            new ProtocolVersionPayload(StudyCode, "v1.0", 1),
            IcfSigned: true,
            IcfSignedDate: new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero));

        // 1. Missing X-Sig-Token -> 401 REAUTHENTICATION_REQUIRED.
        using (HttpClient unsignedClient = _factory.CreateSignedClient(identity))
        {
            HttpResponseMessage resp = await unsignedClient.PostAsJsonAsync(consentPath, consentPayload, PlatformJsonOptions, ct);
            resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await resp.Content.ReadAsStringAsync(ct)).Should().Contain(SigTokenVerifier.ReauthenticationRequired);
        }

        byte[] gatewaySecret = GatewayIdentity.EncodeSecret(TestSecurityContext.GatewaySecret);
        DateTimeOffset issuedAt = Cadence.Kernel.Time.SystemClock.Instance.UtcNow;

        // 2. Wrong semantic action -> 401 REAUTHENTICATION_REQUIRED.
        string wrongSemanticToken = SigTokenIssuer.Issue(
            new SigTokenGrant(
                Subject: identity.UserId,
                Username: "Jordan CRC, RN",
                Roles: ["crc"],
                Action: consentPath,
                SemanticAction: "atlas.delegation.grant"),
            issuedAt,
            gatewaySecret);
        using (HttpClient wrongSemanticClient = _factory.CreateSignedClient(identity with { SigToken = wrongSemanticToken }))
        {
            HttpResponseMessage resp = await wrongSemanticClient.PostAsJsonAsync(consentPath, consentPayload, PlatformJsonOptions, ct);
            resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await resp.Content.ReadAsStringAsync(ct)).Should().Contain(SigTokenVerifier.ReauthenticationRequired);
        }

        // 3. Wrong action path (different subject) -> 401 REAUTHENTICATION_REQUIRED.
        string wrongPathToken = SigTokenIssuer.Issue(
            new SigTokenGrant(
                Subject: identity.UserId,
                Username: "Jordan CRC, RN",
                Roles: ["crc"],
                Action: "/api/v1/beacon/subjects/OTHER-SUBJECT/consent",
                SemanticAction: "beacon.consent.record"),
            issuedAt,
            gatewaySecret);
        using (HttpClient wrongPathClient = _factory.CreateSignedClient(identity with { SigToken = wrongPathToken }))
        {
            HttpResponseMessage resp = await wrongPathClient.PostAsJsonAsync(consentPath, consentPayload, PlatformJsonOptions, ct);
            resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await resp.Content.ReadAsStringAsync(ct)).Should().Contain(SigTokenVerifier.ReauthenticationRequired);
        }

        // 4. Valid X-Sig-Token -> 200 OK and audit trail records verified signer display name + token jti.
        string validToken = SigTokenIssuer.Issue(
            new SigTokenGrant(
                Subject: identity.UserId,
                Username: "Jordan CRC, RN",
                Roles: ["crc"],
                Action: consentPath,
                SemanticAction: "beacon.consent.record"),
            issuedAt,
            gatewaySecret);
        using (HttpClient signedClient = _factory.CreateSignedClient(identity with { SigToken = validToken }))
        {
            HttpResponseMessage resp = await signedClient.PostAsJsonAsync(consentPath, consentPayload, PlatformJsonOptions, ct);
            resp.StatusCode.Should().Be(HttpStatusCode.OK, await resp.Content.ReadAsStringAsync(ct));

            // 5. Replaying the exact same single-use X-Sig-Token -> 401 REAUTHENTICATION_REQUIRED.
            HttpResponseMessage replayResp = await signedClient.PostAsJsonAsync(consentPath, consentPayload, PlatformJsonOptions, ct);
            replayResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await replayResp.Content.ReadAsStringAsync(ct)).Should().Contain(SigTokenVerifier.ReauthenticationRequired);
        }

        // Verify the Merkle audit entry bound verified_signer and signature_token_id from the X-Sig-Token.
        List<GxPAuditEntryInput> entries = _auditCapture.Entries
            .Where(e => string.Equals(e.Action, "SUBJECT_CONSENT_RECORDED", StringComparison.Ordinal))
            .ToList();
        entries.Should().NotBeEmpty();
        GxPAuditEntryInput consentAudit = entries[^1];
        consentAudit.PayloadJson.Should().Contain("Jordan CRC, RN");
        consentAudit.PayloadJson.Should().Contain("\"signature_token_id\":");
        consentAudit.PayloadJson.Should().NotContain("\"signature_token_id\":null");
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
