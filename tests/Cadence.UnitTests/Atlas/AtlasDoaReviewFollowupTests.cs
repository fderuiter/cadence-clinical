using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Signatures;
using Cadence.Core.GxP.Time;
using Cadence.Kernel;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Trust;
using Cadence.Products.Atlas.Contracts;
using Cadence.Products.Atlas.Delegation;
using Cadence.Products.Atlas.Persistence;
using Cadence.Testing;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Xunit;

namespace Cadence.UnitTests.Atlas;

/// <summary>
/// Targeted unit tests proving remediation of PR #6592 follow-up review findings:
/// strict StudySite scope resolution without widening to Study, deterministic idempotent grant retries,
/// post-dispatch HTTP failure compensation with error logging and audit trail, legacy pre-upgrade DoA
/// revocation when <c>KernelGrantId</c> is null, and consistent remote kernel wiring in <c>Platform.Host</c>.
/// </summary>
[Trait("Category", "Unit")]
public sealed class AtlasDoaReviewFollowupTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    [GxPRequirement("ATLA-FEAT-751")]
    [GxPRequirement("SRS-SYS-005")]
    public async Task KernelTrustAuthorityBridge_ResolvesSiteIdToStudySiteId_AndFailsClosedWithoutWideningToStudy()
    {
        var tenantId = ClinicalTenantId.New();
        var studyId = ClinicalStudyId.New();
        var siteId = ClinicalSiteId.New();
        Guid studySiteGuid = Guid.CreateVersion7();
        Guid parentGrantGuid = Guid.CreateVersion7();
        var clock = new FixedClock(new DateTimeOffset(2026, 12, 15, 6, 0, 0, TimeSpan.Zero));
        var sender = new RecordingKernelCommandSender(clock);
        var trustReader = new EmptyTrustReader();
        var evaluator = new StaticEvaluator(true);
        var directory = new MappingStudyDirectory(studyId.Value, siteId.Value, studySiteGuid);

        var bridge = new KernelTrustAuthorityBridge(sender, trustReader, evaluator, clock, directory);

        // 1. Passing kernel SiteId (different from StudySiteId) resolves to AuthorityScope.StudySite(studySiteGuid).
        GxPAuthorityMutationResult result = await bridge.GrantAsync(
            new GxPAuthorityGrantRequest(
                tenantId,
                "pi-1",
                "crc-1",
                "collection.record",
                studyId,
                siteId,
                ScopeKey: null,
                ReasonForChange: "Site-level DoA delegation",
                IdempotencyKey: "idem-site-resolve-1",
                WithGrantOption: false,
                ParentGrantId: parentGrantGuid),
            Ct);

        result.GrantId.Should().NotBeEmpty();
        DelegateGrant dispatched = sender.Commands.Should().ContainSingle().Which.Should().BeOfType<DelegateGrant>().Subject;
        dispatched.Scope.Level.Should().Be(ScopeLevel.StudySite);
        dispatched.Scope.TargetId.Should().Be(studySiteGuid);

        // 2. Passing an unknown SiteId fails closed with KeyNotFoundException and NEVER widens to Study scope.
        sender.Commands.Clear();
        Func<Task> unknownSiteGrant = () => bridge.GrantAsync(
            new GxPAuthorityGrantRequest(
                tenantId,
                "pi-1",
                "crc-1",
                "collection.record",
                studyId,
                ClinicalSiteId.New(),
                ScopeKey: null,
                ReasonForChange: "Attempt grant with unlinked site",
                IdempotencyKey: "idem-site-unknown",
                WithGrantOption: false,
                ParentGrantId: parentGrantGuid),
            Ct);

        await unknownSiteGrant.Should().ThrowAsync<KeyNotFoundException>();
        sender.Commands.Should().BeEmpty("unresolved site keys must never widen to Study or Tenant scope");
    }

    [Fact]
    [GxPRequirement("ATLA-FEAT-751")]
    [GxPRequirement("ATLA-FEAT-752")]
    public async Task GrantDelegation_RetryAfterLostResponse_ProducesSingleActiveKernelGrant()
    {
        using AtlasDbContext db = CreateInMemoryAtlasDb();
        var clock = new FixedClock(new DateTimeOffset(2026, 12, 15, 6, 10, 0, TimeSpan.Zero));
        var port = new IdempotentGrantStorePort();
        var audit = new RecordingAuditService { FailNextGrant = true };
        var sig = new SimpleSignatureService(clock);
        var service = new AtlasDelegationService(db, port, new AlwaysWritableLock(), clock, audit, sig);

        var tenantId = ClinicalTenantId.New();
        var studyId = ClinicalStudyId.New();
        var siteId = ClinicalSiteId.New();
        var caller = CreateCaller("pi-retry", tenantId, studyId, siteId);
        var request = new DoaAssignmentRequest(
            tenantId,
            studyId,
            siteId,
            "crc-retry",
            "collection.record",
            "SITE-RETRY-01",
            "Dr. PI",
            "DELEGATE_DOA",
            "Delegate data entry");

        // Simulate a lost response where kernel committed, compensation could not run (process crash),
        // and the client retries the exact same assignment.
        port.SkipCompensation = true;
        Func<Task> firstAttempt = () => service.GrantDelegationAsync(caller, request, Ct);
        await firstAttempt.Should().ThrowAsync<InvalidOperationException>();
        port.ActiveGrantsByIdempotencyKey.Should().HaveCount(1);

        audit.FailNextGrant = false;
        port.SkipCompensation = false;
        DoaPropagationReceipt secondAttempt = await service.GrantDelegationAsync(caller, request, Ct);

        secondAttempt.Status.Should().Be("Active");
        port.ActiveGrantsByIdempotencyKey.Should().HaveCount(1, "retry must reuse deterministic idempotency key and produce one kernel grant");
        port.ObservedIdempotencyKeys.Distinct().Should().HaveCount(1);

        AtlasDoaAssignmentRecord persisted = await db.DoaAssignmentRecords.SingleAsync(Ct);
        persisted.KernelGrantId.Should().Be(port.ActiveGrantsByIdempotencyKey.Values.Single());
    }

    [Fact]
    [GxPRequirement("ATLA-FEAT-751")]
    [GxPRequirement("ATLA-FEAT-752")]
    public async Task GrantDelegation_WhenHttpBridgeThrowsAfterKernelAccepted_CompensatesAndRevokesGrant()
    {
        using AtlasDbContext db = CreateInMemoryAtlasDb();
        var clock = new FixedClock(new DateTimeOffset(2026, 12, 15, 6, 20, 0, TimeSpan.Zero));
        var tenantId = ClinicalTenantId.New();
        var studyId = ClinicalStudyId.New();
        var siteId = ClinicalSiteId.New();
        Guid parentGrantId = Guid.CreateVersion7();

        Guid? committedOnRemoteKernel = null;
        var revokedOnRemoteKernel = new List<Guid>();

        var handler = new DelegateHttpMessageHandler(async (req, ct) =>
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
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json"),
                };
            }

            if (req.Method == HttpMethod.Post && req.RequestUri!.AbsolutePath == $"/api/v1/kernel/grants/{parentGrantId:D}/delegate")
            {
                string body = await req.Content!.ReadAsStringAsync(ct);
                using JsonDocument doc = JsonDocument.Parse(body);
                committedOnRemoteKernel = doc.RootElement.GetProperty("grant_id").GetGuid();
                // Simulate transport failure AFTER the remote kernel committed the grant.
                throw new HttpRequestException("Simulated connection reset after kernel commit.");
            }

            if (req.Method == HttpMethod.Post && req.RequestUri!.AbsolutePath.EndsWith("/revoke", StringComparison.Ordinal))
            {
                string[] segments = req.RequestUri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
                revokedOnRemoteKernel.Add(Guid.Parse(segments[^2]));
                return new HttpResponseMessage(HttpStatusCode.OK);
            }

            return new HttpResponseMessage(HttpStatusCode.BadRequest);
        });

        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://kernel.internal") };
        var httpBridge = new HttpKernelTrustAuthorityBridge(httpClient, clock);
        var audit = new RecordingAuditService();
        var sig = new SimpleSignatureService(clock);
        var service = new AtlasDelegationService(db, httpBridge, new AlwaysWritableLock(), clock, audit, sig);

        var caller = CreateCaller("pi-http", tenantId, studyId, siteId);
        var request = new DoaAssignmentRequest(
            tenantId,
            studyId,
            siteId,
            "crc-http",
            "collection.record",
            siteId.Value.ToString("D"),
            "Dr. PI",
            "DELEGATE_DOA",
            "Delegate over HTTP bridge");

        Func<Task> act = () => service.GrantDelegationAsync(caller, request, Ct);
        await act.Should().ThrowAsync<HttpRequestException>();

        committedOnRemoteKernel.Should().NotBeNull();
        revokedOnRemoteKernel.Should().ContainSingle().Which.Should().Be(committedOnRemoteKernel!.Value);
        (await db.DoaAssignmentRecords.CountAsync(Ct)).Should().Be(0);
    }

    [Fact]
    [GxPRequirement("ATLA-FEAT-752")]
    public async Task GrantDelegation_WhenCompensationFails_LogsErrorAndAppendsAuditEntry()
    {
        using AtlasDbContext db = CreateInMemoryAtlasDb();
        var clock = new FixedClock(new DateTimeOffset(2026, 12, 15, 6, 30, 0, TimeSpan.Zero));
        var port = new FailingCompensationPort();
        var audit = new RecordingAuditService { FailNextGrant = true };
        var sig = new SimpleSignatureService(clock);
        var logger = new CapturingLogger<AtlasDelegationService>();
        var service = new AtlasDelegationService(db, port, new AlwaysWritableLock(), clock, audit, sig, logger: logger);

        var tenantId = ClinicalTenantId.New();
        var studyId = ClinicalStudyId.New();
        var siteId = ClinicalSiteId.New();
        var caller = CreateCaller("pi-comp-fail", tenantId, studyId, siteId);
        var request = new DoaAssignmentRequest(
            tenantId, studyId, siteId, "crc-comp", "collection.record", "SITE-COMP", "Dr. PI", "DELEGATE_DOA", "Test compensation failure");

        Func<Task> act = () => service.GrantDelegationAsync(caller, request, Ct);
        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*Simulated grant audit failure*");

        logger.ErrorEntries.Should().ContainSingle(m => m.Contains("Compensating revocation failed", StringComparison.Ordinal));
        audit.Entries.Should().ContainSingle(e => e.Action == "GRANT_DOA_COMPENSATION_FAILED");
    }

    [Fact]
    [GxPRequirement("ATLA-FEAT-751")]
    [GxPRequirement("ATLA-FEAT-752")]
    public async Task RevokeDelegation_PreUpgradeActiveRecordWithNullKernelGrantId_RevokesLegacyAuthorityStore()
    {
        using AtlasDbContext db = CreateInMemoryAtlasDb();
        var clock = new FixedClock(new DateTimeOffset(2026, 12, 15, 6, 40, 0, TimeSpan.Zero));
        var tenantId = ClinicalTenantId.New();
        var studyId = ClinicalStudyId.New();
        var siteId = ClinicalSiteId.New();
        const string scopeKey = "SITE-LEGACY-01";
        const string crcActor = "crc-legacy-1";

        using ServiceProvider coreServices = new ServiceCollection()
            .AddCadenceCoreGxP()
            .BuildServiceProvider();
        IGxPAuthorityStore legacyStore = coreServices.GetRequiredService<IGxPAuthorityStore>();
        IGxPAuthorityEvaluator evaluator = coreServices.GetRequiredService<IGxPAuthorityEvaluator>();
        legacyStore.Grant(tenantId, crcActor, "collection.record", scopeKey);

        var crcCaller = CreateCaller(crcActor, tenantId, studyId, siteId);
        (await evaluator.IsAuthorizedAsync(crcCaller, "collection.record", scopeKey, Ct))
            .Should().BeTrue("pre-upgrade legacy grant should authorize CRC before revocation");

        // Seed a pre-upgrade Active AtlasDoaAssignmentRecord with KernelGrantId = null.
        db.DoaAssignmentRecords.Add(new AtlasDoaAssignmentRecord
        {
            Id = Guid.CreateVersion7(),
            TenantId = tenantId,
            StudyKey = studyId,
            SiteKey = siteId,
            AssigneeActorId = crcActor,
            Capability = "collection.record",
            ScopeKey = scopeKey,
            KernelGrantId = null,
            Status = "Active",
            EffectiveImmediately = true,
            PropagationLatencyMs = 1.0,
            SignatureReceiptId = Guid.CreateVersion7().ToString("D"),
            AuditBlockHash = "legacy-hash",
            RecordedAtUtc = clock.UtcNow.AddDays(-5),
            CreatedAt = clock.UtcNow.AddDays(-5).UtcDateTime,
            CreatedBy = "pi-legacy",
            ReasonForChange = "Pre-upgrade delegation",
            VersionIndex = 1,
        });
        await db.SaveChangesAsync(Ct);

        var port = new IdempotentGrantStorePort();
        var audit = new RecordingAuditService();
        var sig = new SimpleSignatureService(clock);
        var service = new AtlasDelegationService(
            db,
            port,
            new AlwaysWritableLock(),
            clock,
            audit,
            sig,
            legacyAuthorityStore: legacyStore,
            authorityEvaluator: evaluator);

        var piCaller = CreateCaller("pi-legacy", tenantId, studyId, siteId);
        DoaPropagationReceipt receipt = await service.RevokeDelegationAsync(
            piCaller,
            new DoaRevocationRequest(
                tenantId,
                studyId,
                siteId,
                crcActor,
                "collection.record",
                scopeKey,
                "Dr. PI",
                "REVOKE_DOA",
                "Revoke pre-upgrade legacy DoA"),
            Ct);

        receipt.Status.Should().Be("Revoked");
        receipt.EffectiveImmediately.Should().BeTrue();
        (await evaluator.IsAuthorizedAsync(crcCaller, "collection.record", scopeKey, Ct))
            .Should().BeFalse("revoking a pre-upgrade Active record with null KernelGrantId must revoke the legacy core grant");
    }

    [Fact]
    [GxPRequirement("PLAT-FEAT-701")]
    public void PlatformHost_WhenBothKernelServiceUrlAndPostgresConfigured_UsesConsistentRemoteKernelMode()
    {
        using var factory = new WebApplicationFactory<Cadence.Platform.Host.Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development")
                .UseTestPlatformHostSettings()
                .UseTestDemographicsKey()
                .UseTestRandomizationKey()
                .UseTestCgtBarcodeKey()
                .UseSetting("PlatformHost:EnableKernelPersistence", "true")
                .UseSetting("ConnectionStrings:cadence", TestHostSettings.PostgresConnectionString)
                .UseSetting("KERNEL_SERVICE_URL", "https://kernel.remote.internal")
                .UseSetting("GATEWAY_SECRET", TestSecurityContext.GatewaySecret)
                .UseSetting("AUDIT_LOG_SECRET_KEY", TestSecurityContext.AuditLogSecretKey);
            builder.ConfigureTestServices(services =>
                TestSupport.TestEfServiceProviders.RemoveBackgroundHostedServices(services));
        });

        using IServiceScope scope = factory.Services.CreateScope();
        IGxPAuthorityMutationPort authorityPort = scope.ServiceProvider.GetRequiredService<IGxPAuthorityMutationPort>();
        IGxPClinicalWriteLock writeLock = scope.ServiceProvider.GetRequiredService<IGxPClinicalWriteLock>();

        authorityPort.Should().BeOfType<HttpKernelTrustAuthorityBridge>(
            "when KERNEL_SERVICE_URL is configured, authority mutations must target the remote kernel rather than mixing local and remote modes");
        writeLock.GetType().Name.Should().Be(
            "KernelClinicalWriteLock",
            "when KERNEL_SERVICE_URL is configured, the write lock must also target the remote kernel");
    }

    private static AtlasDbContext CreateInMemoryAtlasDb()
    {
        DbContextOptions<AtlasDbContext> options = new DbContextOptionsBuilder<AtlasDbContext>()
            .UseInMemoryDatabase($"atlas-followup-{Guid.NewGuid():N}")
            .UseInternalServiceProvider(TestSupport.TestEfServiceProviders.InMemoryIgnoringTransactions)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new AtlasDbContext(options);
    }

    private static GxPCallerContext CreateCaller(
        string actorId,
        ClinicalTenantId tenantId,
        ClinicalStudyId studyId,
        ClinicalSiteId siteId) =>
        new(
            actorId,
            tenantId,
            new HashSet<string>(["principal_investigator"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>([siteId.Value.ToString("D")], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>([studyId.Value.ToString("D")], StringComparer.OrdinalIgnoreCase),
            IsParticipant: false,
            ParticipantSubject: null);

    private sealed class FixedClock(DateTimeOffset now) : IGxPClock
    {
        public DateTimeOffset UtcNow => now;
    }

    private sealed class AlwaysWritableLock : IGxPClinicalWriteLock
    {
        public Task<bool> IsWritableAsync(string studyCode, string? siteCode, string? subjectCode, CancellationToken cancellationToken) =>
            Task.FromResult(true);
    }

    private sealed class StaticEvaluator(bool authorized) : IGxPAuthorityEvaluator
    {
        public Task<bool> IsAuthorizedAsync(GxPCallerContext caller, string capability, string? scopeKey, CancellationToken cancellationToken) =>
            Task.FromResult(authorized);
    }

    private sealed class RecordingKernelCommandSender(IGxPClock clock) : IKernelCommandSender
    {
        public List<object> Commands { get; } = [];

        public Task<CommandResult<TResult>> SendAsync<TResult>(
            ICommand<TResult> command,
            CommandMetadata? metadata = null,
            CancellationToken cancellationToken = default)
        {
            Commands.Add(command);
            if (command is DelegateGrant dg && typeof(TResult) == typeof(GrantState))
            {
                var state = new GrantState(dg.GrantId, dg.Grantee, dg.Capability, dg.RoleId, dg.Scope, dg.ParentGrantId, dg.WithGrantOption, dg.ValidFrom, dg.ValidTo, Revoked: false);
                return Task.FromResult(CommandResult<TResult>.Success((TResult)(object)state, clock.UtcNow));
            }

            return Task.FromResult(CommandResult<TResult>.Failure(KernelErrors.AuthorizationDenied));
        }
    }

    private sealed class EmptyTrustReader : IKernelTrustReader
    {
        public Task<IReadOnlyList<KernelRoleReadModel>> ListRolesAsync(TenantId tenant, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<KernelRoleReadModel>>([]);

        public Task<KernelRoleReadModel?> FindRoleByCodeAsync(TenantId tenant, string code, CancellationToken cancellationToken = default) =>
            Task.FromResult<KernelRoleReadModel?>(null);

        public Task<IReadOnlyList<KernelGrantReadModel>> ListGrantsAsync(TenantId tenant, KernelGrantQuery query, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<KernelGrantReadModel>>([]);

        public Task<IReadOnlyList<KernelQualificationReadModel>> ListQualificationsAsync(TenantId tenant, KernelQualificationQuery query, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<KernelQualificationReadModel>>([]);

        public Task<IReadOnlyList<KernelQualificationRequirementReadModel>> ListQualificationRequirementsAsync(TenantId tenant, KernelQualificationRequirementQuery query, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<KernelQualificationRequirementReadModel>>([]);
    }

    private sealed class MappingStudyDirectory(Guid mappedStudyId, Guid mappedSiteId, Guid mappedStudySiteId) : IStudyDirectory
    {
        private readonly StudySiteDirectoryEntry _entry = new(
            StudySiteId.FromGuid(mappedStudySiteId),
            VersionIndex: 1,
            StudyId.FromGuid(mappedStudyId),
            SiteId.FromGuid(mappedSiteId),
            SiteVersionIndex: 1,
            SiteCode: "SITE-MAP-01",
            SiteName: "Mapped Site",
            Country: "US",
            OrganizationId.New(),
            InstitutionVersionIndex: 1,
            InstitutionCode: "INST-01",
            InstitutionName: "Inst",
            Status: "Active",
            StudyCode: "STUDY-MAP-01");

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

    private sealed class IdempotentGrantStorePort : IGxPAuthorityMutationPort
    {
        public Dictionary<string, Guid> ActiveGrantsByIdempotencyKey { get; } = new(StringComparer.Ordinal);

        public List<string> ObservedIdempotencyKeys { get; } = [];

        public bool SkipCompensation { get; set; }

        public Task<GxPDelegatorAuthorityCheck> VerifyDelegatorAuthorityAsync(
            GxPCallerContext caller, string capability, ClinicalStudyId? studyId, ClinicalSiteId? siteId, string? scopeKey, CancellationToken cancellationToken = default) =>
            Task.FromResult(new GxPDelegatorAuthorityCheck(true, Guid.CreateVersion7(), true));

        public Task<GxPAuthorityMutationResult> GrantAsync(GxPAuthorityGrantRequest request, CancellationToken cancellationToken = default)
        {
            ObservedIdempotencyKeys.Add(request.IdempotencyKey);
            if (!ActiveGrantsByIdempotencyKey.TryGetValue(request.IdempotencyKey, out Guid existing))
            {
                existing = request.PlannedGrantId is { } planned && planned != Guid.Empty ? planned : Guid.CreateVersion7();
                ActiveGrantsByIdempotencyKey[request.IdempotencyKey] = existing;
            }

            return Task.FromResult(new GxPAuthorityMutationResult(existing, true, 1.0));
        }

        public Task<GxPAuthorityMutationResult> RevokeAsync(GxPAuthorityRevokeRequest request, CancellationToken cancellationToken = default)
        {
            if (SkipCompensation)
            {
                throw new InvalidOperationException("Simulated lost connection during compensation.");
            }

            Guid target = request.KernelGrantId!.Value;
            string? key = ActiveGrantsByIdempotencyKey.FirstOrDefault(kv => kv.Value == target).Key;
            if (key is not null)
            {
                ActiveGrantsByIdempotencyKey.Remove(key);
            }

            return Task.FromResult(new GxPAuthorityMutationResult(target, true, 1.0));
        }
    }

    private sealed class FailingCompensationPort : IGxPAuthorityMutationPort
    {
        public Task<GxPDelegatorAuthorityCheck> VerifyDelegatorAuthorityAsync(
            GxPCallerContext caller, string capability, ClinicalStudyId? studyId, ClinicalSiteId? siteId, string? scopeKey, CancellationToken cancellationToken = default) =>
            Task.FromResult(new GxPDelegatorAuthorityCheck(true, Guid.CreateVersion7(), true));

        public Task<GxPAuthorityMutationResult> GrantAsync(GxPAuthorityGrantRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(new GxPAuthorityMutationResult(request.PlannedGrantId ?? Guid.CreateVersion7(), true, 1.0));

        public Task<GxPAuthorityMutationResult> RevokeAsync(GxPAuthorityRevokeRequest request, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Simulated kernel outage during compensating revocation.");
    }

    private sealed class RecordingAuditService : IGxPMerkleAuditService<AtlasDbContext>
    {
        public List<GxPAuditEntryInput> Entries { get; } = [];

        public bool FailNextGrant { get; set; }

        public Task<GxPAuditChainEntry> AppendAsync(GxPAuditEntryInput input, CancellationToken cancellationToken = default)
        {
            if (FailNextGrant && string.Equals(input.Action, "GRANT_DOA", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Simulated grant audit failure.");
            }

            Entries.Add(input);
            return Task.FromResult(new GxPAuditChainEntry(
                Guid.CreateVersion7(),
                input.TenantId,
                input.ActorId,
                input.Action,
                input.EntityName,
                input.EntityKey,
                input.ReasonForChange,
                "GENESIS",
                $"block-{Entries.Count}",
                input.OccurredAtUtc));
        }

        public Task<IReadOnlyList<GxPAuditChainEntry>> GetChainAsync(ClinicalTenantId tenantId, string? entityName = null, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<GxPAuditChainEntry>>([]);

        public Task<GxPAuditVerificationResult> VerifyChainAsync(ClinicalTenantId tenantId, string? entityName = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new GxPAuditVerificationResult(true, Entries.Count, null));
    }

    private sealed class SimpleSignatureService(IGxPClock clock) : IGxPESignatureService
    {
        public GxPSignatureReceipt Sign(GxPSignatureRequest request) =>
            new(
                Guid.CreateVersion7(),
                request.TenantId,
                request.SignerId,
                request.Intent,
                request.TargetEntity,
                request.TargetEntityKey,
                request.TargetRevision,
                request.RecordDigest,
                "sig-test",
                clock.UtcNow,
                request.SignerDisplayName,
                request.ReasonForChange,
                request.SignatureTokenId);

        public bool Verify(GxPSignatureReceipt receipt, string expectedRecordDigest, int expectedRevision) =>
            string.Equals(receipt.RecordDigest, expectedRecordDigest, StringComparison.Ordinal)
            && receipt.TargetRevision == expectedRevision;
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<string> ErrorEntries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Error)
            {
                ErrorEntries.Add(formatter(state, exception));
            }
        }
    }

    private sealed class DelegateHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            handler(request, cancellationToken);
    }
}
