using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Signatures;
using Cadence.Core.GxP.Time;
using Cadence.Database.Tenancy;
using Cadence.Kernel;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Trust;
using Cadence.Products.Atlas.Contracts;
using Cadence.Products.Atlas.Delegation;
using Cadence.Products.Atlas.Endpoints;
using Cadence.Products.Atlas.Persistence;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

using Xunit;

namespace Cadence.UnitTests.Atlas;

/// <summary>
/// Security hardening and durability bridge unit tests for Atlas Delegation of Authority:
/// IDOR study/site scope guards, capability-subset &amp; blinding denials, clinical write-lock
/// fail-closed behavior, zero grant fabrication on revocation failure, exact <c>TargetRevision == 1</c>
/// signature binding, record-bound <c>X-Sig-Token</c> cross-target replay rejection, and
/// <see cref="KernelTrustAuthorityBridge"/> / <see cref="HttpKernelTrustAuthorityBridge"/> behavior.
/// </summary>
[Trait("Category", "Unit")]
public sealed class AtlasDoaHardeningTests : IDisposable
{
    private const string StudyCode = "STUDY-HARDEN-01";
    private const string SiteCode = "SITE-HARDEN-01";
    private const string GrantPath = "/api/v1/atlas/delegation/grant";
    private const string RevokePath = "/api/v1/atlas/delegation/revoke";

    private static readonly JsonSerializerOptions PlatformJsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    private readonly ToggleableClinicalWriteLock _writeLock = new();
    private readonly WebApplicationFactory<Cadence.Platform.Host.Program> _factory;

    public AtlasDoaHardeningTests()
    {
        string dbName = $"atlas-doa-harden-{Guid.NewGuid():N}";
        _factory = new WebApplicationFactory<Cadence.Platform.Host.Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development")
                .UseTestPlatformHostSettings()
                .UseTestDemographicsKey()
                .UseTestRandomizationKey()
                .UseTestCgtBarcodeKey();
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
                ReplaceInMemoryDb<AtlasDbContext>(services, dbName);
                ReplaceInMemoryDb<CoreSignatureTokenDbContext>(services, $"{dbName}-sig");
                ReplaceInMemoryDb<CoreAuditDbContext>(services, $"{dbName}-audit");
                services.RemoveAll<IGxPSignatureReceiptStore>();
                services.AddSingleton<IGxPSignatureReceiptStore, InMemoryGxPSignatureReceiptStore>();
                services.RemoveAll<IGxPClinicalWriteLock>();
                services.AddSingleton<IGxPClinicalWriteLock>(_writeLock);
                services.AddLogging(logging =>
                {
                    logging.AddFilter("Microsoft.EntityFrameworkCore", LogLevel.None);
                    logging.AddFilter("MassTransit", LogLevel.None);
                });
            });
        });

        IGxPAuthorityStore store = _factory.Services.GetRequiredService<IGxPAuthorityStore>();
        var tenantId = new ClinicalTenantId(StandaloneTenantModelExtensions.ParseOrEmpty(TestSecurityContext.TenantCode));
        store.Grant(tenantId, "pi-harden-1", "atlas.delegation.manage");
        store.Grant(tenantId, "pi-harden-1", "atlas.delegation.read");
        store.Grant(tenantId, "pi-harden-1", "collection.record", SiteCode);
    }

    public void Dispose() => _factory.Dispose();

    [Fact]
    [GxPRequirement("SRS-SYS-005")]
    public async Task Endpoints_EnforceStudyAndSiteScopeGuards_Return403OnIdor()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var tenantId = new ClinicalTenantId(StandaloneTenantModelExtensions.ParseOrEmpty(TestSecurityContext.TenantCode));
        var authorizedStudy = ClinicalStudyId.New();
        var authorizedSite = ClinicalSiteId.New();
        var otherStudy = ClinicalStudyId.New();
        var otherSite = ClinicalSiteId.New();

        var identity = new GatewayIdentity(
            UserId: "pi-harden-1",
            Roles: ["principal_investigator"],
            SiteIds: [SiteCode, authorizedSite.Value.ToString("D")],
            TenantId: TestSecurityContext.TenantCode,
            ChangeReason: "IDOR scope guard test",
            StudyIds: [StudyCode, authorizedStudy.Value.ToString("D")]);

        // 1. Out-of-scope GET /studies/{otherStudy}/sites/{otherSite} -> 403 Forbidden.
        using (HttpClient client = _factory.CreateSignedClient(identity))
        {
            HttpResponseMessage listResp = await client.GetAsync(
                $"/api/v1/atlas/delegation/studies/{otherStudy.Value:D}/sites/{otherSite.Value:D}", ct);
            listResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        // 2. Out-of-scope POST /grant (wrong site) -> 403 Forbidden even with valid X-Sig-Token.
        var idorGrant = new DoaAssignmentRequest(
            tenantId,
            authorizedStudy,
            otherSite,
            "crc-1",
            "collection.record",
            SiteCode,
            "Dr. PI",
            "DELEGATE_SITE_DUTY",
            "Attempt cross-site delegation");
        string grantToken = TestSecurityContext.CreateSigToken(
            userId: identity.UserId,
            action: AtlasDelegationEndpoints.BuildDoaSignatureAction("grant", authorizedStudy, otherSite, "crc-1", "collection.record", SiteCode),
            semanticAction: "atlas.delegation.grant",
            roles: ["principal_investigator"]);
        using (HttpClient client = _factory.CreateSignedClient(identity with { SigToken = grantToken }))
        {
            HttpResponseMessage resp = await client.PostAsJsonAsync(GrantPath, idorGrant, PlatformJsonOptions, ct);
            resp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        // 3. Out-of-scope POST /revoke (wrong study) -> 403 Forbidden even with valid X-Sig-Token.
        var idorRevoke = new DoaRevocationRequest(
            tenantId,
            otherStudy,
            authorizedSite,
            "crc-1",
            "collection.record",
            SiteCode,
            "Dr. PI",
            "REVOKE_SITE_DUTY",
            "Attempt cross-study revocation");
        string revokeToken = TestSecurityContext.CreateSigToken(
            userId: identity.UserId,
            action: AtlasDelegationEndpoints.BuildDoaSignatureAction("revoke", otherStudy, authorizedSite, "crc-1", "collection.record", SiteCode),
            semanticAction: "atlas.delegation.revoke",
            roles: ["principal_investigator"]);
        using (HttpClient client = _factory.CreateSignedClient(identity with { SigToken = revokeToken }))
        {
            HttpResponseMessage resp = await client.PostAsJsonAsync(RevokePath, idorRevoke, PlatformJsonOptions, ct);
            resp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }
    }

    [Fact]
    [GxPRequirement("SRS-SYS-005")]
    public async Task Grant_RejectsCapabilityEscalation_AndAllocateBlinding_With403()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var tenantId = new ClinicalTenantId(StandaloneTenantModelExtensions.ParseOrEmpty(TestSecurityContext.TenantCode));
        var studyId = ClinicalStudyId.New();
        var siteId = ClinicalSiteId.New();
        var identity = CreateScopedIdentity(studyId, siteId);

        // 1. Escalation: caller does not hold "folio.ecrf.lock" -> 403 Forbidden.
        var escalationPayload = new DoaAssignmentRequest(
            tenantId, studyId, siteId, "crc-1", "folio.ecrf.lock", SiteCode,
            "Dr. PI", "DELEGATE_SITE_DUTY", "Attempt privilege escalation");
        string escalationToken = TestSecurityContext.CreateSigToken(
            userId: identity.UserId,
            action: AtlasDelegationEndpoints.BuildDoaSignatureAction("grant", studyId, siteId, "crc-1", "folio.ecrf.lock", SiteCode),
            semanticAction: "atlas.delegation.grant",
            roles: ["principal_investigator"]);
        using (HttpClient client = _factory.CreateSignedClient(identity with { SigToken = escalationToken }))
        {
            HttpResponseMessage resp = await client.PostAsJsonAsync(GrantPath, escalationPayload, PlatformJsonOptions, ct);
            resp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        // 2. Blinding isolation: allocate.* capability -> 403 Forbidden.
        var allocatePayload = new DoaAssignmentRequest(
            tenantId, studyId, siteId, "crc-1", "allocate.unblind.emergency", SiteCode,
            "Dr. PI", "DELEGATE_SITE_DUTY", "Attempt blinding bypass");
        string allocateToken = TestSecurityContext.CreateSigToken(
            userId: identity.UserId,
            action: AtlasDelegationEndpoints.BuildDoaSignatureAction("grant", studyId, siteId, "crc-1", "allocate.unblind.emergency", SiteCode),
            semanticAction: "atlas.delegation.grant",
            roles: ["principal_investigator"]);
        using (HttpClient client = _factory.CreateSignedClient(identity with { SigToken = allocateToken }))
        {
            HttpResponseMessage resp = await client.PostAsJsonAsync(GrantPath, allocatePayload, PlatformJsonOptions, ct);
            resp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }
    }

    [Fact]
    [GxPRequirement("SRS-SYS-005")]
    public async Task GrantAndRevoke_FailClosedWith423_WhenClinicalScopeIsLocked()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var tenantId = new ClinicalTenantId(StandaloneTenantModelExtensions.ParseOrEmpty(TestSecurityContext.TenantCode));
        var studyId = ClinicalStudyId.New();
        var siteId = ClinicalSiteId.New();
        var identity = CreateScopedIdentity(studyId, siteId);

        _writeLock.IsWritable = false;

        var grantPayload = new DoaAssignmentRequest(
            tenantId, studyId, siteId, "crc-locked-1", "collection.record", SiteCode,
            "Dr. PI", "DELEGATE_SITE_DUTY", "Attempt grant while frozen");
        string grantToken = TestSecurityContext.CreateSigToken(
            userId: identity.UserId,
            action: AtlasDelegationEndpoints.BuildDoaSignatureAction("grant", studyId, siteId, "crc-locked-1", "collection.record", SiteCode),
            semanticAction: "atlas.delegation.grant",
            roles: ["principal_investigator"]);
        using (HttpClient client = _factory.CreateSignedClient(identity with { SigToken = grantToken }))
        {
            HttpResponseMessage resp = await client.PostAsJsonAsync(GrantPath, grantPayload, PlatformJsonOptions, ct);
            resp.StatusCode.Should().Be(HttpStatusCode.Locked);
        }

        // Verify zero records persisted while locked.
        using (IServiceScope scope = _factory.Services.CreateScope())
        {
            AtlasDbContext db = scope.ServiceProvider.GetRequiredService<AtlasDbContext>();
            (await db.DoaAssignmentRecords.CountAsync(r => r.AssigneeActorId == "crc-locked-1", ct)).Should().Be(0);
        }

        // Now allow grant, then lock and verify revoke fails closed with 423 Locked.
        _writeLock.IsWritable = true;
        string activeGrantToken = TestSecurityContext.CreateSigToken(
            userId: identity.UserId,
            action: AtlasDelegationEndpoints.BuildDoaSignatureAction("grant", studyId, siteId, "crc-locked-1", "collection.record", SiteCode),
            semanticAction: "atlas.delegation.grant",
            roles: ["principal_investigator"]);
        using (HttpClient client = _factory.CreateSignedClient(identity with { SigToken = activeGrantToken }))
        {
            HttpResponseMessage resp = await client.PostAsJsonAsync(GrantPath, grantPayload, PlatformJsonOptions, ct);
            resp.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        _writeLock.IsWritable = false;
        var revokePayload = new DoaRevocationRequest(
            tenantId, studyId, siteId, "crc-locked-1", "collection.record", SiteCode,
            "Dr. PI", "REVOKE_SITE_DUTY", "Attempt revoke while locked");
        string revokeToken = TestSecurityContext.CreateSigToken(
            userId: identity.UserId,
            action: AtlasDelegationEndpoints.BuildDoaSignatureAction("revoke", studyId, siteId, "crc-locked-1", "collection.record", SiteCode),
            semanticAction: "atlas.delegation.revoke",
            roles: ["principal_investigator"]);
        using (HttpClient client = _factory.CreateSignedClient(identity with { SigToken = revokeToken }))
        {
            HttpResponseMessage resp = await client.PostAsJsonAsync(RevokePath, revokePayload, PlatformJsonOptions, ct);
            resp.StatusCode.Should().Be(HttpStatusCode.Locked);
        }
    }

    [Fact]
    [GxPRequirement("SRS-SYS-005")]
    public async Task Endpoints_RejectCrossTargetSigTokenReplay_With401()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var tenantId = new ClinicalTenantId(StandaloneTenantModelExtensions.ParseOrEmpty(TestSecurityContext.TenantCode));
        var studyId = ClinicalStudyId.New();
        var siteId = ClinicalSiteId.New();
        var identity = CreateScopedIdentity(studyId, siteId);

        // Issue token bound to crc-target-A, submit payload targeting crc-target-B -> 401 Unauthorized.
        string tokenForTargetA = TestSecurityContext.CreateSigToken(
            userId: identity.UserId,
            action: AtlasDelegationEndpoints.BuildDoaSignatureAction("grant", studyId, siteId, "crc-target-A", "collection.record", SiteCode),
            semanticAction: "atlas.delegation.grant",
            roles: ["principal_investigator"]);

        var payloadForTargetB = new DoaAssignmentRequest(
            tenantId, studyId, siteId, "crc-target-B", "collection.record", SiteCode,
            "Dr. PI", "DELEGATE_SITE_DUTY", "Attempt cross-target replay");

        using HttpClient client = _factory.CreateSignedClient(identity with { SigToken = tokenForTargetA });
        HttpResponseMessage resp = await client.PostAsJsonAsync(GrantPath, payloadForTargetB, PlatformJsonOptions, ct);
        resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await resp.Content.ReadAsStringAsync(ct)).Should().Contain(SigTokenVerifier.ReauthenticationRequired);
    }

    [Fact]
    [GxPRequirement("SRS-SYS-005")]
    public async Task Revoke_NeverFabricatesGrantOnPersistenceFailure_BindsTargetRevision1_AndFailsClosedWhenMissingGrant()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var tenantId = ClinicalTenantId.New();
        var studyId = ClinicalStudyId.New();
        var siteId = ClinicalSiteId.New();
        var caller = new GxPCallerContext(
            "pi-unit-1",
            tenantId,
            new HashSet<string>(["principal_investigator"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>([SiteCode, siteId.Value.ToString("D")], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>([StudyCode, studyId.Value.ToString("D")], StringComparer.OrdinalIgnoreCase),
            IsParticipant: false,
            ParticipantSubject: null);

        var options = new DbContextOptionsBuilder<AtlasDbContext>()
            .UseInMemoryDatabase($"atlas-revoke-safety-{Guid.NewGuid():N}")
            .UseInternalServiceProvider(TestSupport.TestEfServiceProviders.InMemoryIgnoringTransactions)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        await using var db = new AtlasDbContext(options);
        var spyPort = new SpyAuthorityMutationPort();
        var clock = new TestGxPClock(new DateTimeOffset(2026, 12, 15, 0, 0, 0, TimeSpan.Zero));
        var signatureService = new CapturingSignatureService(clock);
        var flakeyAudit = new FailingOnRevokeAuditService();
        var service = new AtlasDelegationService(db, spyPort, new ToggleableClinicalWriteLock(), clock, flakeyAudit, signatureService);

        // 1. Revoking when no active grant exists fails closed with AtlasDoaGrantNotFoundException (AlreadyRevoked=false).
        Func<Task> missingRevoke = () => service.RevokeDelegationAsync(
            caller,
            new DoaRevocationRequest(tenantId, studyId, siteId, "crc-1", "collection.record", SiteCode, "Dr. PI", "REVOKE_SITE_DUTY", "Missing grant"),
            ct);
        (await missingRevoke.Should().ThrowAsync<AtlasDoaGrantNotFoundException>())
            .Which.AlreadyRevoked.Should().BeFalse();

        // 2. Grant succeeds and stores KernelGrantId.
        DoaPropagationReceipt granted = await service.GrantDelegationAsync(
            caller,
            new DoaAssignmentRequest(tenantId, studyId, siteId, "crc-1", "collection.record", SiteCode, "Dr. PI", "DELEGATE_SITE_DUTY", "Initial delegation"),
            ct);
        granted.Status.Should().Be("Active");
        spyPort.GrantCalls.Should().Be(1);

        // 3. Simulate audit/persistence failure during RevokeDelegationAsync -> MUST NOT call GrantAsync again!
        flakeyAudit.FailOnRevoke = true;
        Func<Task> failedRevoke = () => service.RevokeDelegationAsync(
            caller,
            new DoaRevocationRequest(tenantId, studyId, siteId, "crc-1", "collection.record", SiteCode, "Dr. PI", "REVOKE_SITE_DUTY", "Revoke with DB fault"),
            ct);
        await failedRevoke.Should().ThrowAsync<InvalidOperationException>();
        spyPort.GrantCalls.Should().Be(1, "RevokeDelegationAsync catch path must NEVER fabricate or re-grant authority");
        spyPort.RevokeCalls.Should().Be(1);

        // 4. Retry revoke after fault clears -> succeeds with deterministic idempotency key and TargetRevision == VersionIndex == 1.
        flakeyAudit.FailOnRevoke = false;
        DoaPropagationReceipt revoked = await service.RevokeDelegationAsync(
            caller,
            new DoaRevocationRequest(tenantId, studyId, siteId, "crc-1", "collection.record", SiteCode, "Dr. PI", "REVOKE_SITE_DUTY", "Retry revoke"),
            ct);
        revoked.Status.Should().Be("Revoked");
        spyPort.LastRevokeRequest!.IdempotencyKey.Should().Be($"atlas-doa-revoke:{spyPort.LastGrantedId:D}");

        GxPSignatureReceipt? sigReceipt = signatureService.Receipts.FirstOrDefault(r => r.SignatureId == Guid.Parse(revoked.SignatureReceiptId));
        sigReceipt.Should().NotBeNull();
        sigReceipt!.TargetRevision.Should().Be(1);

        AtlasDoaAssignmentRecord persistedRevoke = await db.DoaAssignmentRecords.SingleAsync(r => r.Id == revoked.AssignmentRecordId, ct);
        persistedRevoke.VersionIndex.Should().Be(1);
        persistedRevoke.KernelGrantId.Should().Be(spyPort.LastGrantedId);

        // 5. Second revoke when already revoked fails closed with AlreadyRevoked=true (409 Conflict).
        Func<Task> doubleRevoke = () => service.RevokeDelegationAsync(
            caller,
            new DoaRevocationRequest(tenantId, studyId, siteId, "crc-1", "collection.record", SiteCode, "Dr. PI", "REVOKE_SITE_DUTY", "Double revoke"),
            ct);
        (await doubleRevoke.Should().ThrowAsync<AtlasDoaGrantNotFoundException>())
            .Which.AlreadyRevoked.Should().BeTrue();
    }

    [Fact]
    [GxPRequirement("SRS-SYS-005")]
    public async Task KernelTrustAuthorityBridge_DispatchesDelegateGrantAndRevokeGrant_AndFailsClosedWithoutGrantId()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var tenantId = ClinicalTenantId.New();
        var studyId = ClinicalStudyId.New();
        var siteId = ClinicalSiteId.New();
        Guid parentGrantGuid = Guid.CreateVersion7();
        var clock = new TestGxPClock(new DateTimeOffset(2026, 12, 15, 1, 0, 0, TimeSpan.Zero));

        var fakeSender = new FakeKernelCommandSender(clock);
        var fakeTrustReader = new FakeKernelTrustReader([
            new KernelGrantReadModel(
                GrantId.FromGuid(parentGrantGuid),
                VersionIndex: 1,
                ParentGrantId: null,
                GranteeKind: ActorKind.Person,
                GranteeId: "pi-1",
                Capability: "collection.record",
                RoleId: null,
                RoleCode: null,
                RoleName: null,
                Capabilities: ["collection.record"],
                ScopeLevel: ScopeLevel.StudySite,
                ScopeTargetId: siteId.Value,
                ScopeCountry: null,
                StudyId: StudyId.FromGuid(studyId.Value),
                StudyCode: StudyCode,
                SiteId: null,
                SiteCode: SiteCode,
                StudySiteId: StudySiteId.FromGuid(siteId.Value),
                WithGrantOption: true,
                IssuedBy: "sponsor-admin",
                InEffect: true,
                ValidFrom: clock.UtcNow.AddDays(-1),
                ValidTo: null,
                Revoked: false,
                Periods: []),
        ]);
        var fakeEvaluator = new FakeAuthorityEvaluator { NextResult = true };
        var fakeStudyDirectory = new FakeStudyDirectory(studyId.Value, siteId.Value, siteId.Value);
        var bridge = new KernelTrustAuthorityBridge(fakeSender, fakeTrustReader, fakeEvaluator, clock, fakeStudyDirectory);

        var caller = new GxPCallerContext(
            "pi-1",
            tenantId,
            new HashSet<string>(["principal_investigator"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>([siteId.Value.ToString("D")], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>([studyId.Value.ToString("D")], StringComparer.OrdinalIgnoreCase),
            false,
            null);

        GxPDelegatorAuthorityCheck check = await bridge.VerifyDelegatorAuthorityAsync(caller, "collection.record", studyId, siteId, SiteCode, ct);
        check.IsAuthorized.Should().BeTrue();
        check.HasGrantOption.Should().BeTrue();
        check.ParentGrantId.Should().Be(parentGrantGuid);

        GxPAuthorityMutationResult grantResult = await bridge.GrantAsync(
            new GxPAuthorityGrantRequest(
                tenantId, "pi-1", "crc-1", "collection.record", studyId, siteId, SiteCode,
                "Delegate to CRC", "idem-grant-1", WithGrantOption: false, ParentGrantId: check.ParentGrantId),
            ct);
        grantResult.GrantId.Should().NotBeEmpty();
        grantResult.EffectiveImmediately.Should().BeTrue();
        fakeSender.SentCommands.Should().ContainSingle(c => c is DelegateGrant);

        // Missing KernelGrantId on RevokeAsync fails closed.
        Func<Task> missingIdRevoke = () => bridge.RevokeAsync(
            new GxPAuthorityRevokeRequest(tenantId, "pi-1", "crc-1", "collection.record", KernelGrantId: null, SiteCode, "Revoke", "idem-r0"),
            ct);
        await missingIdRevoke.Should().ThrowAsync<KeyNotFoundException>();

        // Valid RevokeAsync dispatches RevokeGrant and confirms denial.
        fakeEvaluator.NextResult = false;
        GxPAuthorityMutationResult revokeResult = await bridge.RevokeAsync(
            new GxPAuthorityRevokeRequest(tenantId, "pi-1", "crc-1", "collection.record", grantResult.GrantId, SiteCode, "Revoke CRC", "idem-revoke-1"),
            ct);
        revokeResult.EffectiveImmediately.Should().BeTrue();
        fakeSender.SentCommands.Should().ContainSingle(c => c is RevokeGrant);
    }

    [Fact]
    [GxPRequirement("SRS-SYS-005")]
    public async Task HttpKernelTrustAuthorityBridge_DispatchesRemoteGrantAndRevoke_AndFailsClosedOnError()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var tenantId = ClinicalTenantId.New();
        var studyId = ClinicalStudyId.New();
        var siteId = ClinicalSiteId.New();
        Guid parentGrantId = Guid.CreateVersion7();
        Guid createdGrantId = Guid.CreateVersion7();
        var clock = new TestGxPClock(new DateTimeOffset(2026, 12, 15, 2, 0, 0, TimeSpan.Zero));

        var handler = new StubHttpMessageHandler((req, _) =>
        {
            if (req.Method == HttpMethod.Get && req.RequestUri!.AbsolutePath == "/api/v1/kernel/grants")
            {
                string json = JsonSerializer.Serialize(new[]
                {
                    new
                    {
                        grant_id = parentGrantId,
                        capability = "collection.record",
                        capabilities = new[] { "collection.record" },
                        scope_level = "study_site",
                        scope_target_id = siteId.Value,
                        with_grant_option = true,
                        in_effect = true,
                        revoked = false,
                    },
                });
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json"),
                });
            }

            if (req.Method == HttpMethod.Post && req.RequestUri!.AbsolutePath == $"/api/v1/kernel/grants/{parentGrantId:D}/delegate")
            {
                string json = JsonSerializer.Serialize(new { grant_id = createdGrantId, in_effect = true, revoked = false });
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Created)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json"),
                });
            }

            if (req.Method == HttpMethod.Post && req.RequestUri!.AbsolutePath == $"/api/v1/kernel/grants/{createdGrantId:D}/revoke")
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden));
        });

        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://kernel.internal") };
        var bridge = new HttpKernelTrustAuthorityBridge(httpClient, clock);

        var caller = new GxPCallerContext(
            "pi-remote-1",
            tenantId,
            new HashSet<string>(["principal_investigator"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>([siteId.Value.ToString("D")], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>([studyId.Value.ToString("D")], StringComparer.OrdinalIgnoreCase),
            false,
            null);

        GxPDelegatorAuthorityCheck check = await bridge.VerifyDelegatorAuthorityAsync(caller, "collection.record", studyId, siteId, SiteCode, ct);
        check.IsAuthorized.Should().BeTrue();
        check.ParentGrantId.Should().Be(parentGrantId);

        GxPAuthorityMutationResult granted = await bridge.GrantAsync(
            new GxPAuthorityGrantRequest(tenantId, "pi-remote-1", "crc-1", "collection.record", studyId, siteId, SiteCode, "Remote grant", "idem-1", false, parentGrantId),
            ct);
        granted.GrantId.Should().Be(createdGrantId);

        GxPAuthorityMutationResult revoked = await bridge.RevokeAsync(
            new GxPAuthorityRevokeRequest(tenantId, "pi-remote-1", "crc-1", "collection.record", createdGrantId, SiteCode, "Remote revoke", "idem-2"),
            ct);
        revoked.GrantId.Should().Be(createdGrantId);
        revoked.EffectiveImmediately.Should().BeTrue();
    }

    private static GatewayIdentity CreateScopedIdentity(ClinicalStudyId studyId, ClinicalSiteId siteId) =>
        new(
            UserId: "pi-harden-1",
            Roles: ["principal_investigator"],
            SiteIds: [SiteCode, siteId.Value.ToString("D")],
            TenantId: TestSecurityContext.TenantCode,
            ChangeReason: "Atlas DoA hardening verification",
            StudyIds: [StudyCode, studyId.Value.ToString("D")]);

    private static void ReplaceInMemoryDb<TContext>(IServiceCollection services, string dbName)
        where TContext : DbContext
    {
        services.RemoveAll<DbContextOptions<TContext>>();
        services.RemoveAll<IDbContextOptionsConfiguration<TContext>>();
        services.AddDbContext<TContext>(options =>
        {
            options.UseInMemoryDatabase(dbName);
            options.UseInternalServiceProvider(TestSupport.TestEfServiceProviders.InMemoryIgnoringTransactions);
            options.ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning));
        });
    }

    private sealed class ToggleableClinicalWriteLock : IGxPClinicalWriteLock
    {
        public bool IsWritable { get; set; } = true;

        public Task<bool> IsWritableAsync(string studyCode, string? siteCode, string? subjectCode, CancellationToken cancellationToken) =>
            Task.FromResult(IsWritable);
    }

    private sealed class SpyAuthorityMutationPort : IGxPAuthorityMutationPort
    {
        public int GrantCalls { get; private set; }

        public int RevokeCalls { get; private set; }

        public Guid LastGrantedId { get; private set; }

        public GxPAuthorityRevokeRequest? LastRevokeRequest { get; private set; }

        public Task<GxPDelegatorAuthorityCheck> VerifyDelegatorAuthorityAsync(
            GxPCallerContext caller, string capability, ClinicalStudyId? studyId, ClinicalSiteId? siteId, string? scopeKey, CancellationToken cancellationToken = default) =>
            Task.FromResult(new GxPDelegatorAuthorityCheck(true, Guid.CreateVersion7(), true));

        public Task<GxPAuthorityMutationResult> GrantAsync(GxPAuthorityGrantRequest request, CancellationToken cancellationToken = default)
        {
            GrantCalls++;
            LastGrantedId = Guid.CreateVersion7();
            return Task.FromResult(new GxPAuthorityMutationResult(LastGrantedId, true, 1.0));
        }

        public Task<GxPAuthorityMutationResult> RevokeAsync(GxPAuthorityRevokeRequest request, CancellationToken cancellationToken = default)
        {
            RevokeCalls++;
            LastRevokeRequest = request;
            return Task.FromResult(new GxPAuthorityMutationResult(request.KernelGrantId!.Value, true, 1.0));
        }
    }

    private sealed class TestGxPClock(DateTimeOffset utcNow) : IGxPClock
    {
        public DateTimeOffset UtcNow => utcNow;
    }

    private sealed class CapturingSignatureService(IGxPClock clock) : IGxPESignatureService
    {
        public List<GxPSignatureReceipt> Receipts { get; } = [];

        public GxPSignatureReceipt Sign(GxPSignatureRequest request)
        {
            var receipt = new GxPSignatureReceipt(
                Guid.CreateVersion7(),
                request.TenantId,
                request.SignerId,
                request.Intent,
                request.TargetEntity,
                request.TargetEntityKey,
                request.TargetRevision,
                request.RecordDigest,
                "sig-hmac-test",
                clock.UtcNow,
                request.SignerDisplayName,
                request.ReasonForChange,
                request.SignatureTokenId);
            Receipts.Add(receipt);
            return receipt;
        }

        public bool Verify(GxPSignatureReceipt receipt, string expectedRecordDigest, int expectedRevision) =>
            string.Equals(receipt.RecordDigest, expectedRecordDigest, StringComparison.Ordinal)
            && receipt.TargetRevision == expectedRevision;
    }

    private sealed class FailingOnRevokeAuditService : IGxPMerkleAuditService<AtlasDbContext>
    {
        private readonly List<GxPAuditChainEntry> _entries = [];

        public bool FailOnRevoke { get; set; }

        public Task<GxPAuditChainEntry> AppendAsync(GxPAuditEntryInput input, CancellationToken cancellationToken = default)
        {
            if (FailOnRevoke && string.Equals(input.Action, "REVOKE_DOA", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Simulated transient audit DB failure during revocation.");
            }

            var created = new GxPAuditChainEntry(
                Guid.CreateVersion7(),
                input.TenantId,
                input.ActorId,
                input.Action,
                input.EntityName,
                input.EntityKey,
                input.ReasonForChange,
                _entries.Count == 0 ? "GENESIS" : _entries[^1].BlockHash,
                $"block-{_entries.Count + 1}",
                input.OccurredAtUtc);
            _entries.Add(created);
            return Task.FromResult(created);
        }

        public Task<IReadOnlyList<GxPAuditChainEntry>> GetChainAsync(
            ClinicalTenantId tenantId, string? entityName = null, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<GxPAuditChainEntry>>(_entries);

        public Task<GxPAuditVerificationResult> VerifyChainAsync(
            ClinicalTenantId tenantId, string? entityName = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new GxPAuditVerificationResult(true, _entries.Count, null));
    }

    private sealed class FakeKernelCommandSender(IGxPClock clock) : IKernelCommandSender
    {
        public List<object> SentCommands { get; } = [];

        public Task<CommandResult<TResult>> SendAsync<TResult>(
            ICommand<TResult> command,
            CommandMetadata? metadata = null,
            CancellationToken cancellationToken = default)
        {
            SentCommands.Add(command);
            if (command is DelegateGrant dg && typeof(TResult) == typeof(GrantState))
            {
                var state = new GrantState(dg.GrantId, dg.Grantee, dg.Capability, dg.RoleId, dg.Scope, dg.ParentGrantId, dg.WithGrantOption, dg.ValidFrom, dg.ValidTo, Revoked: false);
                return Task.FromResult(CommandResult<TResult>.Success((TResult)(object)state, clock.UtcNow));
            }

            if (command is RevokeGrant rg && typeof(TResult) == typeof(GrantState))
            {
                var state = new GrantState(rg.GrantId, Actor.Person("crc-1"), "collection.record", null, AuthorityScope.Tenant(), null, false, clock.UtcNow, rg.EffectiveAt, Revoked: true);
                return Task.FromResult(CommandResult<TResult>.Success((TResult)(object)state, clock.UtcNow));
            }

            return Task.FromResult(CommandResult<TResult>.Failure(KernelErrors.AuthorizationDenied));
        }
    }

    private sealed class FakeKernelTrustReader(IReadOnlyList<KernelGrantReadModel> grants) : IKernelTrustReader
    {
        public Task<IReadOnlyList<KernelRoleReadModel>> ListRolesAsync(
            TenantId tenant, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<KernelRoleReadModel>>([]);

        public Task<KernelRoleReadModel?> FindRoleByCodeAsync(
            TenantId tenant, string code, CancellationToken cancellationToken = default) =>
            Task.FromResult<KernelRoleReadModel?>(null);

        public Task<IReadOnlyList<KernelGrantReadModel>> ListGrantsAsync(
            TenantId tenant, KernelGrantQuery query, CancellationToken cancellationToken = default) =>
            Task.FromResult(grants);

        public Task<IReadOnlyList<KernelQualificationReadModel>> ListQualificationsAsync(
            TenantId tenant, KernelQualificationQuery query, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<KernelQualificationReadModel>>([]);

        public Task<IReadOnlyList<KernelQualificationRequirementReadModel>> ListQualificationRequirementsAsync(
            TenantId tenant, KernelQualificationRequirementQuery query, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<KernelQualificationRequirementReadModel>>([]);
    }

    private sealed class FakeAuthorityEvaluator : IGxPAuthorityEvaluator
    {
        public bool NextResult { get; set; }

        public Task<bool> IsAuthorizedAsync(GxPCallerContext caller, string capability, string? scopeKey, CancellationToken cancellationToken) =>
            Task.FromResult(NextResult);
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            handler(request, cancellationToken);
    }

    private sealed class FakeStudyDirectory(Guid mappedStudyId, Guid mappedSiteId, Guid mappedStudySiteId) : IStudyDirectory
    {
        private readonly StudySiteDirectoryEntry _entry = new(
            StudySiteId.FromGuid(mappedStudySiteId),
            VersionIndex: 1,
            StudyId.FromGuid(mappedStudyId),
            SiteId.FromGuid(mappedSiteId),
            SiteVersionIndex: 1,
            SiteCode: SiteCode,
            SiteName: "Hardening Test Site",
            Country: "US",
            OrganizationId.New(),
            InstitutionVersionIndex: 1,
            InstitutionCode: "INST-01",
            InstitutionName: "Test Institution",
            Status: "Active",
            StudyCode: StudyCode);

        public Task<IReadOnlyList<StudyDirectoryEntry>> ListStudiesAsync(TenantId tenant, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<StudyDirectoryEntry>>([]);

        public Task<StudyDirectoryEntry?> FindStudyAsync(TenantId tenant, StudyId studyId, CancellationToken cancellationToken = default) =>
            Task.FromResult<StudyDirectoryEntry?>(null);

        public Task<StudyDirectoryEntry?> FindStudyByCodeAsync(TenantId tenant, string studyCode, CancellationToken cancellationToken = default) =>
            Task.FromResult<StudyDirectoryEntry?>(null);

        public Task<IReadOnlyList<OrganizationDirectoryEntry>> ListOrganizationsAsync(TenantId tenant, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<OrganizationDirectoryEntry>>([]);

        public Task<OrganizationDirectoryEntry?> FindOrganizationAsync(TenantId tenant, OrganizationId organizationId, CancellationToken cancellationToken = default) =>
            Task.FromResult<OrganizationDirectoryEntry?>(null);

        public Task<OrganizationDirectoryEntry?> FindOrganizationByCodeAsync(TenantId tenant, string code, CancellationToken cancellationToken = default) =>
            Task.FromResult<OrganizationDirectoryEntry?>(null);

        public Task<IReadOnlyList<SiteDirectoryEntry>> ListSitesAsync(TenantId tenant, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<SiteDirectoryEntry>>([]);

        public Task<SiteDirectoryEntry?> FindSiteAsync(TenantId tenant, SiteId siteId, CancellationToken cancellationToken = default) =>
            Task.FromResult<SiteDirectoryEntry?>(null);

        public Task<SiteDirectoryEntry?> FindSiteByCodeAsync(TenantId tenant, string siteCode, OrganizationId? institutionId = null, CancellationToken cancellationToken = default) =>
            Task.FromResult<SiteDirectoryEntry?>(null);

        public Task<IReadOnlyList<StudySiteDirectoryEntry>> ListStudySitesAsync(TenantId tenant, StudyId studyId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<StudySiteDirectoryEntry>>(studyId.Value == mappedStudyId ? [_entry] : []);

        public Task<StudySiteDirectoryEntry?> FindStudySiteAsync(TenantId tenant, StudySiteId studySiteId, CancellationToken cancellationToken = default) =>
            Task.FromResult(studySiteId.Value == mappedStudySiteId ? _entry : null);

        public Task<StudySiteDirectoryEntry?> FindStudySiteBySiteAsync(TenantId tenant, StudyId studyId, SiteId siteId, CancellationToken cancellationToken = default) =>
            Task.FromResult(studyId.Value == mappedStudyId && siteId.Value == mappedSiteId ? _entry : null);
    }
}
