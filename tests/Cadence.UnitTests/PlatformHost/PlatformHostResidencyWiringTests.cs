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
using Cadence.Core.GxP.Execution;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Kernel;
using Cadence.Kernel.Application.Identity;
using Cadence.Kernel.Tenancy;
using Cadence.Platform.Host;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Persistence;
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

namespace Cadence.UnitTests.PlatformHost;

/// <summary>
/// Unit qualification tests for <see cref="KernelIdentityResidencyPort"/>,
/// <see cref="HttpKernelIdentityResidencyPort"/>, and <see cref="Cadence.Platform.Host.Program"/>
/// split-host remote residency enforcement (<c>CORE-NFR-714</c> Assertion 4).
/// </summary>
[Trait("Category", "Unit")]
public sealed class PlatformHostResidencyWiringTests
{
    [Fact(DisplayName = "KernelIdentityResidencyPort_AllowsInRegionAndUnrestricted_DeniesMismatchAndMissing")]
    public async Task KernelIdentityResidencyPortAllowsInRegionAndUnrestrictedDeniesMismatchAndMissing()
    {
        var ct = TestContext.Current.CancellationToken;
        var euTenant = ClinicalTenantId.New();
        var usTenant = ClinicalTenantId.New();
        var unrestrictedTenant = ClinicalTenantId.New();
        var missingTenant = ClinicalTenantId.New();

        var reader = new StubTenantResidencyReader(new Dictionary<Guid, TenantResidency>
        {
            [euTenant.Value] = new TenantResidency("EU"),
            [usTenant.Value] = new TenantResidency("US"),
            [unrestrictedTenant.Value] = new TenantResidency(null),
        });
        var sealer = new IdentitySealer(new StubVaultKeyProvider("EU"));
        var port = new KernelIdentityResidencyPort(reader, sealer);

        (await port.EnsureResidencyAsync(euTenant, ct)).IsAllowed.Should().BeTrue();
        (await port.EnsureResidencyAsync(unrestrictedTenant, ct)).IsAllowed.Should().BeTrue();

        GxPResidencyCheckResult mismatch = await port.EnsureResidencyAsync(usTenant, ct);
        mismatch.IsAllowed.Should().BeFalse();
        mismatch.TenantResidency.Should().Be("US");
        mismatch.VaultRegion.Should().Be("EU");

        GxPResidencyCheckResult missing = await port.EnsureResidencyAsync(missingTenant, ct);
        missing.IsAllowed.Should().BeFalse();
    }

    [Fact(DisplayName = "HttpKernelIdentityResidencyPort_AllowsInRegion_DeniesMismatchTenantSpoofAndTransportFailure")]
    public async Task HttpKernelIdentityResidencyPortAllowsInRegionDeniesMismatchTenantSpoofAndTransportFailure()
    {
        var ct = TestContext.Current.CancellationToken;
        var euTenant = ClinicalTenantId.New();
        var usTenant = ClinicalTenantId.New();

        using var okClient = new HttpClient(new StubKernelResidencyHandler(new Dictionary<Guid, (bool Allowed, string? Region)>
        {
            [euTenant.Value] = (true, "EU"),
            [usTenant.Value] = (false, "US"),
        }, fixedTenantOverride: euTenant.Value))
        {
            BaseAddress = new Uri("http://kernel.internal"),
        };
        var euPort = new HttpKernelIdentityResidencyPort(okClient);
        GxPResidencyCheckResult euRes = await euPort.EnsureResidencyAsync(euTenant, ct);
        euRes.IsAllowed.Should().BeTrue();
        euRes.TenantResidency.Should().Be("EU");
        euRes.VaultRegion.Should().Be("EU");

        // Tenant mismatch between response and requested tenant fails closed.
        GxPResidencyCheckResult spoofed = await euPort.EnsureResidencyAsync(usTenant, ct);
        spoofed.IsAllowed.Should().BeFalse();

        // Out-of-region tenant denied.
        using var usClient = new HttpClient(new StubKernelResidencyHandler(new Dictionary<Guid, (bool Allowed, string? Region)>
        {
            [usTenant.Value] = (false, "US"),
        }, fixedTenantOverride: usTenant.Value))
        {
            BaseAddress = new Uri("http://kernel.internal"),
        };
        var usPort = new HttpKernelIdentityResidencyPort(usClient);
        GxPResidencyCheckResult usRes = await usPort.EnsureResidencyAsync(usTenant, ct);
        usRes.IsAllowed.Should().BeFalse();
        usRes.TenantResidency.Should().Be("US");

        // Transport failure fails closed.
        using var failingClient = new HttpClient(new FailingHttpHandler())
        {
            BaseAddress = new Uri("http://kernel.internal"),
        };
        var failingPort = new HttpKernelIdentityResidencyPort(failingClient);
        (await failingPort.EnsureResidencyAsync(euTenant, ct)).IsAllowed.Should().BeFalse();
    }

    [Fact(DisplayName = "PlatformHost_SplitHostWithKernelServiceUrl_EnforcesRemoteResidencyForBeaconDemographics")]
    public async Task PlatformHostSplitHostWithKernelServiceUrlEnforcesRemoteResidencyForBeaconDemographics()
    {
        var ct = TestContext.Current.CancellationToken;
        var euTenant = ClinicalTenantId.New();
        var usTenant = ClinicalTenantId.New();
        var tenantResidencyMap = new Dictionary<Guid, (bool Allowed, string? Region)>
        {
            [euTenant.Value] = (true, "EU"),
            [usTenant.Value] = (true, "US"),
        };
        var residencyHandler = new StubKernelResidencyHandler(tenantResidencyMap);

        await using var sqlite = new SqliteConnection("DataSource=:memory:");
        await sqlite.OpenAsync(ct);

        await using WebApplicationFactory<Cadence.Platform.Host.Program> factory =
            new WebApplicationFactory<Cadence.Platform.Host.Program>().WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Development")
                    .UseTestPlatformHostSettings()
                    .UseSetting("PlatformHost:EnableKernelPersistence", "false")
                    .UseSetting("KERNEL_SERVICE_URL", "http://kernel.internal")
                    .UseTestDemographicsKey()
                    .UseTestRandomizationKey()
                    .UseTestCgtBarcodeKey()
                    .UseTestBiometricLivenessKey()
                    .UseTestBeaconComprehensionKey();
                builder.ConfigureAppConfiguration((_, config) =>
                {
                    config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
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
                        options.UseSqlite(sqlite);
                        options.UseInternalServiceProvider(TestSupport.TestEfServiceProviders.Sqlite);
                        options.AddInterceptors(new Cadence.Database.GxPAuditInterceptor(() => "crc-split@beacon.test", Cadence.Kernel.Time.SystemClock.Instance));
                    });
                    services.RemoveAll<IGxPMerkleAuditService>();
                    services.RemoveAll<IGxPMerkleAuditService<BeaconDbContext>>();
                    var inMemoryAudit = new InMemoryAuditService();
                    services.AddSingleton<IGxPMerkleAuditService>(inMemoryAudit);
                    services.AddSingleton<IGxPMerkleAuditService<BeaconDbContext>>(inMemoryAudit);
                    services.AddSingleton<IGxPClinicalWriteLock, AlwaysWritableLock>();
                    services.Replace(ServiceDescriptor.Singleton<IGxPEnrollmentService, StubEnrollmentService>());
                    services.AddHttpClient(nameof(IGxPIdentityResidencyPort))
                        .ConfigurePrimaryHttpMessageHandler(() => residencyHandler);
                    services.AddHttpClient("KernelValidationReadiness", c => c.BaseAddress = new Uri("http://kernel.internal"))
                        .ConfigurePrimaryHttpMessageHandler(() => residencyHandler);
                    services.AddLogging(logging =>
                    {
                        logging.AddFilter("Microsoft.EntityFrameworkCore", LogLevel.None);
                        logging.AddFilter("MassTransit", LogLevel.None);
                    });
                });
            });

        factory.Services.GetRequiredService<IGxPIdentityResidencyPort>().Should().BeOfType<HttpKernelIdentityResidencyPort>();

        using (IServiceScope initScope = factory.Services.CreateScope())
        {
            BeaconDbContext db = initScope.ServiceProvider.GetRequiredService<BeaconDbContext>();
            await db.Database.EnsureCreatedAsync(ct);

            IGxPAuthorityStore authority = initScope.ServiceProvider.GetRequiredService<IGxPAuthorityStore>();
            foreach (ClinicalTenantId t in new[] { euTenant, usTenant })
            {
                authority.Grant(t, "crc-split@beacon.test", "beacon.subjects.write");
                authority.Grant(t, "crc-split@beacon.test", "beacon.subjects.read");
                authority.Grant(t, "crc-split@beacon.test", "beacon.subjects.pii.reveal");
            }
        }

        var jsonOpts = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        };

        // 1. In-region EU tenant: save and reveal demographics succeed over split-host HTTP residency verification.
        var euIdentity = TestSecurityContext.Identity("crc-split@beacon.test", "crc") with
        {
            TenantId = euTenant.ToString(),
            SiteIds = ["SITE-01"],
            StudyIds = ["STUDY-SPLIT-1"],
        };
        using HttpClient euClient = factory.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(euIdentity));

        using (var createReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/beacon/subjects")
        {
            Content = JsonContent.Create(new SubjectCreateRequest(
                "SUBJ-EU-001", "STUDY-SPLIT-1", "SITE-01",
                Demographics: new DemographicsPayload("Elena Rostova", "1985-03-12", "F", null)), options: jsonOpts),
        })
        {
            createReq.Headers.Add("X-Change-Reason", "Initial split-host EU screening");
            using HttpResponseMessage createResp = await euClient.SendAsync(createReq, ct);
            createResp.StatusCode.Should().Be(HttpStatusCode.Created, await createResp.Content.ReadAsStringAsync(ct));
        }

        using (var updateReq = new HttpRequestMessage(HttpMethod.Put, "/api/v1/beacon/subjects/SUBJ-EU-001/demographics") // pragma: allowlist secret
        {
            Content = JsonContent.Create(new SubjectDemographicsUpdateRequest(
                new DemographicsPayload("Elena R. Rostova", "1985-03-12", "F", null), null), options: jsonOpts),
        })
        {
            updateReq.Headers.Add("X-Change-Reason", "Correcting middle initial in-region");
            using HttpResponseMessage updateResp = await euClient.SendAsync(updateReq, ct);
            updateResp.StatusCode.Should().Be(HttpStatusCode.OK, await updateResp.Content.ReadAsStringAsync(ct));
        }

        using (var revealReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/beacon/subjects/SUBJ-EU-001/demographics/reveal") // pragma: allowlist secret
        {
            Content = JsonContent.Create(new { reason = "Safety follow-up in-region" }, options: jsonOpts),
        })
        {
            revealReq.Headers.Add("X-Change-Reason", "Safety follow-up in-region");
            using HttpResponseMessage revealResp = await euClient.SendAsync(revealReq, ct);
            revealResp.StatusCode.Should().Be(HttpStatusCode.OK, await revealResp.Content.ReadAsStringAsync(ct));
            var revealed = await revealResp.Content.ReadFromJsonAsync<SubjectDemographicsRevealResponse>(jsonOpts, ct);
            revealed!.Demographics["name"]?.ToString().Should().Be("Elena R. Rostova");
        }

        residencyHandler.ResidencyCalls.Should().BeGreaterThanOrEqualTo(2);

        // 2. Out-of-region US tenant: seed subject while allowed, then enforce mismatch.
        var usIdentity = TestSecurityContext.Identity("crc-split@beacon.test", "crc") with
        {
            TenantId = usTenant.ToString(),
            SiteIds = ["SITE-01"],
            StudyIds = ["STUDY-SPLIT-1"],
        };
        using HttpClient usClient = factory.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(usIdentity));

        using (var createUsReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/beacon/subjects")
        {
            Content = JsonContent.Create(new SubjectCreateRequest(
                "SUBJ-US-001", "STUDY-SPLIT-1", "SITE-01",
                Demographics: new DemographicsPayload("Out Of Region", "1990-01-01", "M", null)), options: jsonOpts),
        })
        {
            createUsReq.Headers.Add("X-Change-Reason", "Seed subject before residency mismatch");
            using HttpResponseMessage createUsResp = await usClient.SendAsync(createUsReq, ct);
            createUsResp.StatusCode.Should().Be(HttpStatusCode.Created, await createUsResp.Content.ReadAsStringAsync(ct));
        }

        tenantResidencyMap[usTenant.Value] = (false, "US");

        using (var blockedUpdateReq = new HttpRequestMessage(HttpMethod.Put, "/api/v1/beacon/subjects/SUBJ-US-001/demographics")
        {
            Content = JsonContent.Create(new SubjectDemographicsUpdateRequest(
                new DemographicsPayload("Blocked Update", null, null, null), null), options: jsonOpts),
        })
        {
            blockedUpdateReq.Headers.Add("X-Change-Reason", "Out-of-region update attempt");
            using HttpResponseMessage blockedUpdateResp = await usClient.SendAsync(blockedUpdateReq, ct);
            blockedUpdateResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
            (await blockedUpdateResp.Content.ReadAsStringAsync(ct)).Should().Contain("BEACON.RESIDENCY_MISMATCH");
        }

        using (var blockedRevealReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/beacon/subjects/SUBJ-US-001/demographics/reveal")
        {
            Content = JsonContent.Create(new { reason = "Out-of-region reveal attempt" }, options: jsonOpts),
        })
        {
            blockedRevealReq.Headers.Add("X-Change-Reason", "Out-of-region reveal attempt");
            using HttpResponseMessage blockedRevealResp = await usClient.SendAsync(blockedRevealReq, ct);
            blockedRevealResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
            (await blockedRevealResp.Content.ReadAsStringAsync(ct)).Should().Contain("BEACON.RESIDENCY_MISMATCH");
        }

        using var clearUsReq = new HttpRequestMessage(HttpMethod.Delete, "/api/v1/beacon/subjects/SUBJ-US-001/demographics");
        clearUsReq.Headers.Add("X-Change-Reason", "Remediate out-of-region PII");
        using HttpResponseMessage clearUsResp = await usClient.SendAsync(clearUsReq, ct);
        clearUsResp.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private sealed class StubTenantResidencyReader(IReadOnlyDictionary<Guid, TenantResidency> map) : ITenantResidencyReader
    {
        public Task<TenantResidency?> FindAsync(TenantId tenant, CancellationToken cancellationToken) =>
            Task.FromResult(map.TryGetValue(tenant.Value, out var residency) ? residency : null);
    }

    private sealed class StubVaultKeyProvider(string? region) : IVaultKeyProvider
    {
        private static readonly byte[] DummyKey = new byte[32];

        public string? Region => region;

        public VaultKey CurrentKey(TenantId tenant) => new("stub-k1", [.. DummyKey]);

        public VaultKey Key(TenantId tenant, string keyId) => new(keyId, [.. DummyKey]);

        public byte[] BlindIndexKey(TenantId tenant) => [.. DummyKey];
    }

    private sealed class AlwaysWritableLock : IGxPClinicalWriteLock
    {
        public Task<bool> IsWritableAsync(string studyCode, string? siteCode, string? subjectCode, CancellationToken cancellationToken) =>
            Task.FromResult(true);
    }

    private sealed class InMemoryAuditService : IGxPMerkleAuditService, IGxPMerkleAuditService<BeaconDbContext>
    {
        private int _count;

        public GxPAuditChainEntry Append(GxPAuditEntryInput input) =>
            new(Guid.NewGuid(), input.TenantId, input.ActorId, input.Action, input.EntityName, input.EntityKey,
                input.ReasonForChange, "GENESIS", $"hash-{Interlocked.Increment(ref _count)}", input.OccurredAtUtc);

        public void AppendWithActiveWrite(GxPAuditEntryInput input) => Append(input);

        public Task<GxPAuditChainEntry> AppendAsync(GxPAuditEntryInput input, CancellationToken cancellationToken = default) =>
            Task.FromResult(Append(input));

        public Task<GxPAuditChainEntry> StageAppendAsync(
            BeaconDbContext db,
            GxPAuditEntryInput input,
            CancellationToken cancellationToken = default) =>
            AppendAsync(input, cancellationToken);

        public IReadOnlyList<GxPAuditChainEntry> GetChain(ClinicalTenantId tenantId, string? entityName = null) => [];

        public Task<IReadOnlyList<GxPAuditChainEntry>> GetChainAsync(ClinicalTenantId tenantId, string? entityName = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(GetChain(tenantId, entityName));

        public GxPAuditVerificationResult VerifyChain(ClinicalTenantId tenantId, string? entityName = null) =>
            new(true, _count, null);

        public Task<GxPAuditVerificationResult> VerifyChainAsync(ClinicalTenantId tenantId, string? entityName = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(VerifyChain(tenantId, entityName));
    }

    private sealed class FailingHttpHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new HttpRequestException("Simulated remote kernel outage");
    }

    private sealed class StubKernelResidencyHandler(
        IReadOnlyDictionary<Guid, (bool Allowed, string? Region)> tenants,
        Guid? fixedTenantOverride = null) : HttpMessageHandler
    {
        private static readonly JsonSerializerOptions WireJson = new(JsonSerializerDefaults.Web)
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        };

        public int ResidencyCalls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri?.AbsolutePath.EndsWith("/api/v1/kernel/identity-vault/residency", StringComparison.OrdinalIgnoreCase) == true)
            {
                ResidencyCalls++;
                Guid tenantId = fixedTenantOverride ?? ResolveSignedTenant(request);
                bool found = tenants.TryGetValue(tenantId, out var entry);
                bool isAllowed = found && entry.Allowed;
                string reportedRegion = found ? entry.Region ?? "unknown" : "unknown";
                string? reason = isAllowed
                    ? null
                    : $"Tenant data residency '{reportedRegion}' does not match vault region 'EU'.";
                var payload = new
                {
                    tenant_id = tenantId,
                    tenant_residency = found ? entry.Region : null,
                    vault_region = "EU",
                    is_allowed = isAllowed,
                    reason,
                };
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(payload, options: WireJson),
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { status = "Healthy" }, options: WireJson),
            });
        }

        private static Guid ResolveSignedTenant(HttpRequestMessage request)
        {
            if (request.Headers.TryGetValues("X-Tenant-Id", out var values)
                && Guid.TryParse(values.FirstOrDefault(), out Guid parsed))
            {
                return parsed;
            }

            return Guid.Empty;
        }
    }

    private sealed class StubEnrollmentService : IGxPEnrollmentService
    {
        public Task<GxPEnrollmentRecord> ScreenAsync(
            GxPCallerContext caller,
            GxPScreenEnrollmentRequest request,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new GxPEnrollmentRecord(
                request.EnrollmentId ?? Guid.CreateVersion7(),
                request.TenantId,
                request.StudyId,
                request.SiteId,
                request.ParticipantId,
                request.SubjectCode,
                GxPEnrollmentStatus.Screening,
                null,
                DateTimeOffset.UnixEpoch,
                "stub-hash",
                1));

        public Task<GxPEnrollmentRecord> ChangeStatusAsync(
            GxPCallerContext caller,
            GxPChangeEnrollmentStatusRequest request,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<GxPEnrollmentRecord?> GetAsync(
            ClinicalTenantId tenantId,
            Guid enrollmentId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<GxPEnrollmentRecord?>(null);

        public Task<IReadOnlyList<GxPEnrollmentRecord>> ListByStudyAsync(
            ClinicalTenantId tenantId,
            ClinicalStudyId studyId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<GxPEnrollmentRecord>>([]);

        public Task<int> CountScreeningEnrollmentsAsync(
            ClinicalTenantId tenantId,
            ClinicalStudyId studyId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(0);
    }
}
