using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Kernel;
using Cadence.Kernel.Application.Identity;
using Cadence.Kernel.Tenancy;
using Cadence.Platform.Host;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Persistence;
using Cadence.Products.Beacon.Security;
using Cadence.Products.Beacon.Subjects;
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
using Microsoft.Extensions.Options;

using Xunit;

namespace Cadence.UnitTests.Beacon;

/// <summary>
/// Unit qualification tests for <see cref="IGxPIdentityResidencyPort"/>, <see cref="KernelIdentityResidencyPort"/>,
/// and <see cref="BeaconSubjectService"/> demographics residency enforcement (<c>CORE-NFR-714</c> Assertion 4).
/// </summary>
[Trait("Category", "Unit")]
public sealed class BeaconResidencyPortTests
{
    [Fact(DisplayName = "UnavailableIdentityResidencyPort_FailsClosedByDefault")]
    public async Task UnavailableIdentityResidencyPortFailsClosedByDefault()
    {
        var services = new ServiceCollection();
        services.AddCadenceCoreGxP();
        using var provider = services.BuildServiceProvider();

        IGxPIdentityResidencyPort port = provider.GetRequiredService<IGxPIdentityResidencyPort>();
        GxPResidencyCheckResult result = await port.EnsureResidencyAsync(ClinicalTenantId.New(), TestContext.Current.CancellationToken);

        result.IsAllowed.Should().BeFalse();
        result.Reason.Should().Contain("fail-closed");
    }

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

    [Fact(DisplayName = "BeaconDemographics_UpdateRevealDelete_FailClosedWith409OnResidencyMismatch_ZeroDecryptionOrMutation")]
    public async Task BeaconDemographicsFailClosedWith409OnResidencyMismatchZeroDecryptionOrMutation()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync(ct);

        var options = new DbContextOptionsBuilder<BeaconDbContext>()
            .UseSqlite(conn)
            .Options;
        await using var db = new BeaconDbContext(options);
        await db.Database.EnsureCreatedAsync(ct);

        var clock = new FixedClock(new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.Zero));
        await using var sp = new ServiceCollection()
            .AddSingleton<IGxPClock>(clock)
            .AddCadenceCoreGxP()
            .BuildServiceProvider();
        IGxPMerkleAuditService<BeaconDbContext> audit = sp.GetRequiredService<IGxPMerkleAuditService<BeaconDbContext>>();
        string keyBase64 = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var realEncryptor = new AesGcmDemographicsEncryptionService(
            new HkdfDemographicsKeyProvider(Options.Create(new DemographicsEncryptionOptions { KeyBase64 = keyBase64 })));
        var spyEncryptor = new SpyDemographicsEncryptionService(realEncryptor);

        var tenantId = ClinicalTenantId.New();
        var caller = new GxPCallerContext(
            "crc@beacon.test",
            tenantId,
            new HashSet<string>(["CRC"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["SITE-01"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["STUDY-RES-1"], StringComparer.OrdinalIgnoreCase),
            false,
            null);

        // Seed a subject with encrypted demographics while in-region.
        var allowPort = new ToggleableResidencyPort(allow: true);
        var service = new BeaconSubjectService(db, clock, audit, spyEncryptor, residencyPort: allowPort);
        Result<SubjectResponse> created = await service.CreateAsync(
            caller,
            new SubjectCreateRequest(
                "SUBJ-RES-001",
                "STUDY-RES-1",
                "SITE-01",
                Demographics: new DemographicsPayload("Jane Doe", "1980-05-01", "F", null)),
            "Initial screening",
            ct);
        created.IsSuccess.Should().BeTrue();
        string originalCiphertext = (await db.ClinicalSubjects.AsNoTracking().SingleAsync(ct)).EncryptedDemographics!;

        // In-region reveal succeeds.
        Result<SubjectDemographicsRevealResponse> inRegionReveal = await service.RevealDemographicsAsync(
            caller, "SUBJ-RES-001", "In-region safety follow-up", ct);
        inRegionReveal.IsSuccess.Should().BeTrue();
        inRegionReveal.Value!.Demographics["name"]?.ToString().Should().Be("Jane Doe");

        // Now switch to out-of-region: Update and Reveal must fail closed with 409 BEACON.RESIDENCY_MISMATCH
        // and perform zero encrypt/decrypt calls or mutations.
        allowPort.Allow = false;
        int encryptBefore = spyEncryptor.EncryptCalls;
        int decryptBefore = spyEncryptor.DecryptCalls;

        Result<SubjectResponse> blockedUpdate = await service.UpdateDemographicsAsync(
            caller,
            "SUBJ-RES-001",
            new SubjectDemographicsUpdateRequest(new DemographicsPayload("Changed Name", null, null, null), null),
            "Out-of-region update attempt",
            ct);
        blockedUpdate.IsFailure.Should().BeTrue();
        blockedUpdate.Error!.Code.Should().Be("BEACON.RESIDENCY_MISMATCH");
        blockedUpdate.Error.Type.Should().Be(ErrorType.Conflict);

        Result<SubjectDemographicsRevealResponse> blockedReveal = await service.RevealDemographicsAsync(
            caller, "SUBJ-RES-001", "Out-of-region reveal attempt", ct);
        blockedReveal.IsFailure.Should().BeTrue();
        blockedReveal.Error!.Code.Should().Be("BEACON.RESIDENCY_MISMATCH");
        blockedReveal.Error.Type.Should().Be(ErrorType.Conflict);

        spyEncryptor.EncryptCalls.Should().Be(encryptBefore, "out-of-region update must not encrypt");
        spyEncryptor.DecryptCalls.Should().Be(decryptBefore, "out-of-region reveal must not decrypt");
        (await db.ClinicalSubjects.AsNoTracking().SingleAsync(ct)).EncryptedDemographics.Should().Be(originalCiphertext);

        // Clearing/deleting out-of-region demographics is deliberately permitted for privacy remediation
        // without decrypting or encrypting any PII.
        Result<SubjectResponse> remediationDelete = await service.DeleteDemographicsAsync(
            caller, "SUBJ-RES-001", "Out-of-region privacy remediation clear", ct);
        remediationDelete.IsSuccess.Should().BeTrue();
        spyEncryptor.DecryptCalls.Should().Be(decryptBefore, "remediation clear must not decrypt");
        (await db.ClinicalSubjects.AsNoTracking().SingleAsync(ct)).EncryptedDemographics.Should().BeNull();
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
                    // Do NOT stub IGxPIdentityResidencyPort: verify the real HttpKernelIdentityResidencyPort
                    // wired by Platform.Host when KERNEL_SERVICE_URL is configured and kernel persistence is off.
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

        // Confirm the real HTTP residency adapter is resolved (not UnavailableIdentityResidencyPort or a test stub).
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

        // 2. Out-of-region US tenant: seed subject while allowed, then enforce mismatch ->
        //    update and reveal fail closed with 409 BEACON.RESIDENCY_MISMATCH,
        //    while DELETE /demographics succeeds to clear out-of-region PII.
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

    private sealed class ToggleableResidencyPort(bool allow) : IGxPIdentityResidencyPort
    {
        public bool Allow { get; set; } = allow;

        public Task<GxPResidencyCheckResult> EnsureResidencyAsync(ClinicalTenantId tenantId, CancellationToken cancellationToken) =>
            Task.FromResult(Allow
                ? GxPResidencyCheckResult.Allowed("EU", "EU")
                : GxPResidencyCheckResult.Denied("Tenant data residency 'US' does not match vault region 'EU'.", "US", "EU"));
    }

    private sealed class FixedClock(DateTimeOffset now) : IGxPClock
    {
        public DateTimeOffset UtcNow => now;
    }

    private sealed class SpyDemographicsEncryptionService(IDemographicsEncryptionService inner) : IDemographicsEncryptionService
    {
        public int EncryptCalls { get; private set; }

        public int DecryptCalls { get; private set; }

        public string Encrypt(ClinicalTenantId tenantId, BeaconSubjectId subjectId, IReadOnlyDictionary<string, object?> payload)
        {
            EncryptCalls++;
            return inner.Encrypt(tenantId, subjectId, payload);
        }

        public Dictionary<string, object?> Decrypt(ClinicalTenantId tenantId, BeaconSubjectId subjectId, string ciphertextEnvelope)
        {
            DecryptCalls++;
            return inner.Decrypt(tenantId, subjectId, ciphertextEnvelope);
        }

        public bool RequiresEnvelopeUpgrade(string ciphertextEnvelope) => inner.RequiresEnvelopeUpgrade(ciphertextEnvelope);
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

        public Task<GxPAuditChainEntry> AppendAsync(GxPAuditEntryInput input, CancellationToken cancellationToken = default) =>
            Task.FromResult(Append(input));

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
}
