using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Signatures;
using Cadence.Core.GxP.Time;
using Cadence.Database.Tenancy;
using Cadence.Products.Atlas.Contracts;
using Cadence.Products.Atlas.Delegation;
using Cadence.Products.Atlas.Endpoints;
using Cadence.Products.Atlas.Persistence;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Security;
using Cadence.TestSupport.Database;
using Cadence.TestSupport.Hosting;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.Products.Atlas.UnitTests;

/// <summary>
/// Security hardening unit tests for Atlas Delegation of Authority endpoints and revocation safety:
/// IDOR study/site scope guards, capability-subset &amp; blinding denials, clinical write-lock
/// fail-closed behavior, zero grant fabrication on revocation failure, exact <c>TargetRevision == 1</c>
/// signature binding, and record-bound <c>X-Sig-Token</c> cross-target replay rejection.
/// </summary>
[Trait("Category", "Unit")]
public sealed class AtlasDoaHardeningTests : IAsyncLifetime
{
    private const string StudyCode = "STUDY-HARDEN-01";
    private const string SiteCode = "SITE-HARDEN-01";
    private const string GrantPath = "/api/v1/atlas/delegation/grant";
    private const string RevokePath = "/api/v1/atlas/delegation/revoke";

    private readonly AtlasTestHostHelper.ToggleableClinicalWriteLock _writeLock = new();
    private SingleProductTestHost _host = null!;

    public async ValueTask InitializeAsync()
    {
        _host = await AtlasTestHostHelper.StartAtlasHostAsync(
            $"atlas-doa-harden-{Guid.NewGuid():N}",
            writeLock: _writeLock,
            useInMemorySignatureReceipts: true);

        IGxPAuthorityStore store = _host.Services.GetRequiredService<IGxPAuthorityStore>();
        var tenantId = new ClinicalTenantId(StandaloneTenantModelExtensions.ParseOrEmpty(TestSecurityContext.TenantCode));
        store.Grant(tenantId, "pi-harden-1", "atlas.delegation.manage");
        store.Grant(tenantId, "pi-harden-1", "atlas.delegation.read");
        store.Grant(tenantId, "pi-harden-1", "collection.record", SiteCode);
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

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

        var identity = CreateScopedIdentity(authorizedStudy, authorizedSite);

        // 1. Out-of-scope GET /studies/{otherStudy}/sites/{otherSite} -> 403 Forbidden.
        using (HttpClient client = _host.CreateSignedClient(identity))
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
        using (HttpClient client = _host.CreateSignedClient(identity with { SigToken = grantToken }))
        {
            HttpResponseMessage resp = await client.PostAsJsonAsync(GrantPath, idorGrant, SingleProductTestHost.PlatformJsonOptions, ct);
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
        using (HttpClient client = _host.CreateSignedClient(identity with { SigToken = revokeToken }))
        {
            HttpResponseMessage resp = await client.PostAsJsonAsync(RevokePath, idorRevoke, SingleProductTestHost.PlatformJsonOptions, ct);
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
        using (HttpClient client = _host.CreateSignedClient(identity with { SigToken = escalationToken }))
        {
            HttpResponseMessage resp = await client.PostAsJsonAsync(GrantPath, escalationPayload, SingleProductTestHost.PlatformJsonOptions, ct);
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
        using (HttpClient client = _host.CreateSignedClient(identity with { SigToken = allocateToken }))
        {
            HttpResponseMessage resp = await client.PostAsJsonAsync(GrantPath, allocatePayload, SingleProductTestHost.PlatformJsonOptions, ct);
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
        using (HttpClient client = _host.CreateSignedClient(identity with { SigToken = grantToken }))
        {
            HttpResponseMessage resp = await client.PostAsJsonAsync(GrantPath, grantPayload, SingleProductTestHost.PlatformJsonOptions, ct);
            resp.StatusCode.Should().Be(HttpStatusCode.Locked);
        }

        // Verify zero records persisted while locked.
        using (IServiceScope scope = _host.Services.CreateScope())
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
        using (HttpClient client = _host.CreateSignedClient(identity with { SigToken = activeGrantToken }))
        {
            HttpResponseMessage resp = await client.PostAsJsonAsync(GrantPath, grantPayload, SingleProductTestHost.PlatformJsonOptions, ct);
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
        using (HttpClient client = _host.CreateSignedClient(identity with { SigToken = revokeToken }))
        {
            HttpResponseMessage resp = await client.PostAsJsonAsync(RevokePath, revokePayload, SingleProductTestHost.PlatformJsonOptions, ct);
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

        using HttpClient client = _host.CreateSignedClient(identity with { SigToken = tokenForTargetA });
        HttpResponseMessage resp = await client.PostAsJsonAsync(GrantPath, payloadForTargetB, SingleProductTestHost.PlatformJsonOptions, ct);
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
            .UseInternalServiceProvider(TestEfServiceProviders.InMemoryIgnoringTransactions)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        await using var db = new AtlasDbContext(options);
        var spyPort = new SpyAuthorityMutationPort();
        var clock = new FixedTestGxPClock(new DateTimeOffset(2026, 12, 15, 0, 0, 0, TimeSpan.Zero));
        var signatureService = new CapturingSignatureService(clock);
        var flakeyAudit = new FailingOnRevokeAuditService();
        var service = new AtlasDelegationService(db, spyPort, new AtlasTestHostHelper.ToggleableClinicalWriteLock(), clock, flakeyAudit, signatureService);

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

    private static GatewayIdentity CreateScopedIdentity(ClinicalStudyId studyId, ClinicalSiteId siteId) =>
        new(
            UserId: "pi-harden-1",
            Roles: ["principal_investigator"],
            SiteIds: [SiteCode, siteId.Value.ToString("D")],
            TenantId: TestSecurityContext.TenantCode,
            ChangeReason: "Atlas DoA hardening verification",
            StudyIds: [StudyCode, studyId.Value.ToString("D")]);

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

        public Task<GxPAuditChainEntry> StageAppendAsync(
            AtlasDbContext db,
            GxPAuditEntryInput input,
            CancellationToken cancellationToken = default) =>
            AppendAsync(input, cancellationToken);

        public Task<IReadOnlyList<GxPAuditChainEntry>> GetChainAsync(
            ClinicalTenantId tenantId, string? entityName = null, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<GxPAuditChainEntry>>(_entries);

        public Task<GxPAuditVerificationResult> VerifyChainAsync(
            ClinicalTenantId tenantId, string? entityName = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new GxPAuditVerificationResult(true, _entries.Count, null));
    }
}
