using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Signatures;
using Cadence.Core.GxP.Time;
using Cadence.Database;
using Cadence.Products.Beacon.Consent;
using Cadence.Products.Beacon.Consumers;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Epro;
using Cadence.Products.Beacon.OfflineSync;
using Cadence.Products.Beacon.Persistence;
using Cadence.Products.Beacon.Security;
using Cadence.Products.Beacon.Subjects;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Security;
using Cadence.Testing.Time;

using FluentAssertions;

using MassTransit;

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using NSubstitute;

using Xunit;

namespace Cadence.Products.Beacon.UnitTests;

/// <summary>
/// Unit tests for <see cref="BeaconStaffSiteScopeGuard"/>, service-layer defense-in-depth site checks,
/// fail-closed <see cref="EConsentCompletedConsumer"/> tenant resolution, and <see cref="BeaconCursorCodec"/>
/// bounded keyset pagination.
/// </summary>
public sealed class BeaconSiteScopeAndPaginationUnitTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 15, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    [GxPRequirement("BEAC-NFR-701")]
    public async Task BeaconStaffSiteScopeGuard_EnforcesGuidAndNonGuidSites_AndFailsClosedWhenUnresolvable()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using BeaconDbContext db = CreateInMemoryDb();
        var guard = new BeaconStaffSiteScopeGuard(db);

        ClinicalTenantId tenant = ClinicalTenantId.New();
        ClinicalStudyId study = ClinicalStudyId.New();
        ClinicalSiteId siteA = ClinicalSiteId.New();
        ClinicalSiteId siteB = ClinicalSiteId.New();
        ClinicalParticipantId participantA = ClinicalParticipantId.New();
        ClinicalParticipantId participantB = ClinicalParticipantId.New();
        ClinicalParticipantId orphanParticipant = ClinicalParticipantId.New();

        db.ConsentRecords.AddRange(
            CreateConsentRecord(tenant, study, siteA, participantA),
            CreateConsentRecord(tenant, study, siteB, participantB));

        ClinicalSubject nonGuidSubjectA = ClinicalSubject.Create(
            tenant, new BeaconSubjectCode("SUBJ-NG-A"), new BeaconStudyCode(study.ToString()),
            new BeaconSiteCode("SITE-ALPHA"), 0, null, null, null);
        nonGuidSubjectA.CreatedAt = FixedNow.UtcDateTime;
        nonGuidSubjectA.CreatedBy = "crc-a";
        nonGuidSubjectA.ReasonForChange = "Seed Site Alpha subject";
        ClinicalSubject nonGuidSubjectB = ClinicalSubject.Create(
            tenant, new BeaconSubjectCode("SUBJ-NG-B"), new BeaconStudyCode(study.ToString()),
            new BeaconSiteCode("SITE-BETA"), 1, null, null, null);
        nonGuidSubjectB.CreatedAt = FixedNow.UtcDateTime;
        nonGuidSubjectB.CreatedBy = "crc-b";
        nonGuidSubjectB.ReasonForChange = "Seed Site Beta subject";
        db.ClinicalSubjects.AddRange(nonGuidSubjectA, nonGuidSubjectB);
        await db.SaveChangesAsync(ct);

        GxPCallerContext siteACaller = StaffCaller(tenant, [siteA.ToString(), "SITE-ALPHA"]);
        GxPCallerContext emptySiteCaller = StaffCaller(tenant, []);
        GxPCallerContext wildcardCaller = StaffCaller(tenant, ["*"]);

        (await guard.CanAccessParticipantAsync(siteACaller, tenant, study, participantA, scopeGuard: null, ct)).Should().BeTrue();
        (await guard.CanAccessParticipantAsync(siteACaller, tenant, study, participantB, scopeGuard: null, ct)).Should().BeFalse();
        (await guard.CanAccessParticipantAsync(siteACaller, tenant, study, nonGuidSubjectA.Id.AsParticipantId(), scopeGuard: null, ct)).Should().BeTrue();
        (await guard.CanAccessParticipantAsync(siteACaller, tenant, study, nonGuidSubjectB.Id.AsParticipantId(), scopeGuard: null, ct)).Should().BeFalse();
        (await guard.CanAccessParticipantAsync(siteACaller, tenant, study, orphanParticipant, scopeGuard: null, ct)).Should().BeFalse();
        (await guard.CanAccessParticipantAsync(emptySiteCaller, tenant, study, participantA, scopeGuard: null, ct)).Should().BeFalse();

        (await guard.CanAccessParticipantAsync(wildcardCaller, tenant, study, participantA, scopeGuard: null, ct)).Should().BeTrue();
        (await guard.CanAccessParticipantAsync(wildcardCaller, tenant, study, participantB, scopeGuard: null, ct)).Should().BeTrue();
        (await guard.CanAccessParticipantAsync(wildcardCaller, tenant, study, orphanParticipant, scopeGuard: null, ct)).Should().BeTrue();
    }

    [Fact]
    [GxPRequirement("BEAC-NFR-701")]
    public async Task BeaconConsentService_DirectCalls_EnforceStaffSiteScope_OnRequireReconsentAndRevokeEligibility()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var clock = new FakeGxPClock(FixedNow);
        await using ServiceProvider sp = BuildCoreGxPServices(clock);
        await using BeaconDbContext db = CreateInMemoryDb();

        var consentService = new BeaconConsentService(
            db,
            clock,
            sp.GetRequiredService<IGxPMerkleAuditService<BeaconDbContext>>(),
            sp.GetRequiredService<IGxPESignatureService>(),
            new SigTokenUseStoreGxPAdapter(new ReplayCache(new FakeClock(FixedNow))),
            new BiometricLivenessGxPVerifier(TestSecurityContext.BiometricLivenessOptions),
            Options.Create(new BeaconComprehensionOptions { KeyBase64 = TestSecurityContext.BeaconComprehensionKeyBase64 }),
            AlwaysWritableClinicalLock.Instance);

        ClinicalTenantId tenant = ClinicalTenantId.New();
        ClinicalStudyId study = ClinicalStudyId.New();
        ClinicalSiteId siteA = ClinicalSiteId.New();
        ClinicalSiteId siteB = ClinicalSiteId.New();
        ClinicalParticipantId participantA = ClinicalParticipantId.New();
        ClinicalParticipantId participantB = ClinicalParticipantId.New();

        db.ConsentRecords.AddRange(
            CreateConsentRecord(tenant, study, siteA, participantA),
            CreateConsentRecord(tenant, study, siteB, participantB));
        await db.SaveChangesAsync(ct);

        GxPCallerContext siteACaller = StaffCaller(tenant, [siteA.ToString()]);

        Func<Task> crossSiteReconsent = () => consentService.RequireReconsentAsync(
            siteACaller, tenant, study, participantB, "ICF-MAIN", "v2.0", "Amendment v2", ct);
        await crossSiteReconsent.Should().ThrowAsync<UnauthorizedAccessException>();

        Func<Task> crossSiteRevoke = () => consentService.RevokeEligibilityAsync(
            siteACaller, tenant, study, participantB, "Screen failure", ct);
        await crossSiteRevoke.Should().ThrowAsync<UnauthorizedAccessException>();

        await consentService.RequireReconsentAsync(
            siteACaller, tenant, study, participantA, "ICF-MAIN", "v2.0", "Amendment v2", ct);
        ParticipantEligibilityStatus revoked = await consentService.RevokeEligibilityAsync(
            siteACaller, tenant, study, participantA, "Screen failure", ct);
        revoked.IsEligible.Should().BeFalse();
    }

    [Fact]
    [GxPRequirement("BEAC-NFR-701")]
    public async Task BeaconSubjectService_ReconsentAmendmentAsync_EnforcesSiteScopeDefenseInDepth()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var clock = new FakeGxPClock(FixedNow);
        await using ServiceProvider sp = BuildCoreGxPServices(clock);
        await using var sqlite = new SqliteConnection("DataSource=:memory:");
        await sqlite.OpenAsync(ct);
        DbContextOptions<BeaconDbContext> sqliteOptions = new DbContextOptionsBuilder<BeaconDbContext>()
            .UseSqlite(sqlite)
            .UseInternalServiceProvider(Cadence.TestSupport.Database.TestEfServiceProviders.Sqlite)
            .AddInterceptors(new GxPAuditInterceptor(() => "crc-site-a", new FakeClock(clock.UtcNow)))
            .Options;
        await using var db = new BeaconDbContext(sqliteOptions);
        await db.Database.EnsureCreatedAsync(ct);

        byte[] key = RandomNumberGenerator.GetBytes(32);
        var encryptor = new AesGcmDemographicsEncryptionService(
            new HkdfDemographicsKeyProvider(Options.Create(new DemographicsEncryptionOptions { KeyBase64 = Convert.ToBase64String(key) })));
        var subjectService = new BeaconSubjectService(
            db, clock, sp.GetRequiredService<IGxPMerkleAuditService<BeaconDbContext>>(), encryptor, AlwaysWritableClinicalLock.Instance);

        ClinicalTenantId tenant = ClinicalTenantId.New();
        GxPCallerContext wildcard = StaffCaller(tenant, ["*"]);
        GxPCallerContext siteACaller = StaffCaller(tenant, ["SITE-A"]);

        Result<SubjectResponse> subjA = await subjectService.CreateAsync(
            wildcard, new SubjectCreateRequest("SUBJ-A", "STUDY-RECON", "SITE-A"), "Seed A", ct);
        Result<SubjectResponse> subjB = await subjectService.CreateAsync(
            wildcard, new SubjectCreateRequest("SUBJ-B", "STUDY-RECON", "SITE-B"), "Seed B", ct);
        subjA.IsSuccess.Should().BeTrue();
        subjB.IsSuccess.Should().BeTrue();

        Result<SubjectConsentResponse> denied = await subjectService.ReconsentAmendmentAsync(
            siteACaller,
            new SubjectReconsentRequest("SUBJ-B", "STUDY-RECON", "v2.0", 2, IcfSigned: true),
            "Amendment re-consent",
            ct);
        denied.IsFailure.Should().BeTrue();
        denied.Error!.Code.Should().Be("BEACON.SCOPE_DENIED");

        Result<SubjectConsentResponse> allowed = await subjectService.ReconsentAmendmentAsync(
            siteACaller,
            new SubjectReconsentRequest("SUBJ-A", "STUDY-RECON", "v2.0", 2, IcfSigned: true),
            "Amendment re-consent",
            ct);
        allowed.IsSuccess.Should().BeTrue();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    [GxPRequirement("BEAC-NFR-701")]
    public async Task EConsentCompletedConsumer_FailsClosed_WhenTenantHeaderIsMissingBlankOrEmptyGuid(string? tenantHeader)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var clock = new FakeGxPClock(FixedNow);
        await using ServiceProvider sp = BuildCoreGxPServices(clock);
        await using BeaconDbContext db = CreateInMemoryDb();

        var consumer = new EConsentCompletedConsumer(
            db,
            clock,
            sp.GetRequiredService<IGxPMerkleAuditService<BeaconDbContext>>(),
            sp,
            NullLogger<EConsentCompletedConsumer>.Instance,
            AlwaysWritableClinicalLock.Instance);

        var headerDict = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        if (tenantHeader is not null)
        {
            headerDict["X-Tenant-Id"] = tenantHeader;
        }

        var evt = new EConsentCompletedEvent("SUBJ-FAIL-01", "STUDY-FAIL-01", "SITE-01", "v1.0", 1, FixedNow);
        ConsumeContext<EConsentCompletedEvent> consumeCtx = Substitute.For<ConsumeContext<EConsentCompletedEvent>>();
        consumeCtx.Message.Returns(evt);
        consumeCtx.Headers.Returns(new DictionaryHeaders(headerDict));
        consumeCtx.CancellationToken.Returns(ct);

        Func<Task> act = () => consumer.Consume(consumeCtx);
        await act.Should().ThrowAsync<ConsentEventRejectedException>()
            .WithMessage("EConsentCompletedEvent requires a non-empty X-Tenant-Id header.");

        (await db.ClinicalSubjects.CountAsync(ct)).Should().Be(0);
        (await db.SubjectConsents.CountAsync(ct)).Should().Be(0);
    }

    [Fact]
    public void BeaconCursorCodec_RoundTripsValidCursor_AndRejectsMalformedInputs()
    {
        Guid id = Guid.CreateVersion7();
        string encoded = BeaconCursorCodec.Encode(FixedNow, id);

        BeaconCursorCodec.TryDecode(encoded, out long ticks, out Guid decodedId).Should().BeTrue();
        ticks.Should().Be(FixedNow.UtcTicks);
        decodedId.Should().Be(id);

        BeaconCursorCodec.TryDecode(null, out _, out _).Should().BeFalse();
        BeaconCursorCodec.TryDecode("   ", out _, out _).Should().BeFalse();
        BeaconCursorCodec.TryDecode("not-valid-base64!!!", out _, out _).Should().BeFalse();
        BeaconCursorCodec.TryDecode(Convert.ToBase64String(new byte[8]), out _, out _).Should().BeFalse();
        BeaconCursorCodec.TryDecode(BeaconCursorCodec.Encode(FixedNow, Guid.Empty), out _, out _).Should().BeFalse();

        BeaconCursorCodec.ClampLimit(null).Should().Be(50);
        BeaconCursorCodec.ClampLimit(0).Should().Be(1);
        BeaconCursorCodec.ClampLimit(-10).Should().Be(1);
        BeaconCursorCodec.ClampLimit(500).Should().Be(200);
        BeaconCursorCodec.ClampLimit(25).Should().Be(25);
    }

    [Fact]
    [GxPRequirement("BEAC-NFR-701")]
    public async Task EproAndOfflinePagination_OrdersDeterministically_FiltersBySite_AndRejectsMalformedCursors()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var clock = new FakeGxPClock(FixedNow);
        await using ServiceProvider sp = BuildCoreGxPServices(clock);
        await using BeaconDbContext db = CreateInMemoryDb();

        var eproService = new BeaconEproIngestionService(
            db, clock, sp.GetRequiredService<IGxPMerkleAuditService<BeaconDbContext>>(), AlwaysWritableClinicalLock.Instance);
        var offlineService = new BeaconOfflineReplayService(
            db, clock, sp.GetRequiredService<IGxPMerkleAuditService<BeaconDbContext>>(), AlwaysWritableClinicalLock.Instance);

        ClinicalTenantId tenant = ClinicalTenantId.New();
        ClinicalStudyId study = ClinicalStudyId.New();
        ClinicalSiteId siteA = ClinicalSiteId.New();
        ClinicalSiteId siteB = ClinicalSiteId.New();
        ClinicalParticipantId participantA = ClinicalParticipantId.New();
        ClinicalParticipantId participantB = ClinicalParticipantId.New();

        db.ConsentRecords.AddRange(
            CreateConsentRecord(tenant, study, siteA, participantA),
            CreateConsentRecord(tenant, study, siteB, participantB));

        // Seed 5 ePRO submissions (two sharing the exact same ServerTimestampUtc to verify Id tie-breaker).
        DateTimeOffset[] subTimes = [FixedNow, FixedNow, FixedNow.AddMinutes(1), FixedNow.AddMinutes(2), FixedNow.AddMinutes(3)];
        for (int i = 0; i < subTimes.Length; i++)
        {
            db.EproSubmissions.Add(new BeaconEproSubmission
            {
                Id = Guid.CreateVersion7(),
                TenantId = tenant,
                StudyKey = study,
                ParticipantKey = participantA,
                DiaryId = $"D-{i}",
                IdempotencyKey = $"idem-sub-{i}",
                ConsentRevision = "v1.0",
                DeviceTimestampUtc = subTimes[i],
                ServerTimestampUtc = subTimes[i],
                AnswersJson = "{}",
                OfflineSyncMarkersJson = "{}",
                SyncStatus = "RESOLVED",
                CreatedAt = subTimes[i].UtcDateTime,
                CreatedBy = participantA.ToString(),
                ReasonForChange = "Seed",
                VersionIndex = 1,
            });

            db.OfflineSubmissionReceipts.Add(new BeaconOfflineSubmissionReceipt
            {
                Id = Guid.CreateVersion7(),
                TenantId = tenant,
                StudyKey = study,
                ParticipantKey = participantA,
                IdempotencyKey = $"idem-off-{i}",
                ConsentRevision = "v1.0",
                PayloadHash = "abc",
                Locale = "en-US",
                CapturedAtUtc = subTimes[i],
                ConfirmedAtUtc = subTimes[i],
                CreatedAt = subTimes[i].UtcDateTime,
                CreatedBy = participantA.ToString(),
                ReasonForChange = "Seed",
                VersionIndex = 1,
            });
        }

        // Seed 3 quarantined & 3 defeated for Site A, plus 2 for Site B.
        for (int i = 0; i < 5; i++)
        {
            ClinicalParticipantId pid = i < 3 ? participantA : participantB;
            DateTimeOffset ts = FixedNow.AddMinutes(i);
            db.EproQuarantinedSubmissions.Add(new BeaconEproQuarantinedSubmission
            {
                Id = Guid.CreateVersion7(),
                TenantId = tenant,
                StudyKey = study,
                ParticipantKey = pid,
                DiaryId = $"Q-{i}",
                IdempotencyKey = $"idem-q-{i}",
                DeviceTimestampUtc = ts,
                AnswersJson = "{}",
                OriginalAnswersJson = "{}",
                OfflineSyncMarkersJson = "{}",
                ValidationErrorsJson = "[\"err\"]",
                Status = "QUARANTINED",
                TriageHistoryJson = "[]",
                UpdatedAtUtc = ts,
                CreatedAt = ts.UtcDateTime,
                CreatedBy = pid.ToString(),
                ReasonForChange = "Seed",
                VersionIndex = 1,
            });

            db.EproDefeatedSubmissions.Add(new BeaconEproDefeatedSubmission
            {
                Id = Guid.CreateVersion7(),
                TenantId = tenant,
                StudyKey = study,
                ParticipantKey = pid,
                DiaryId = $"DF-{i}",
                IdempotencyKey = $"idem-df-{i}",
                WinningSubmissionId = Guid.CreateVersion7(),
                DeviceTimestampUtc = ts,
                AnswersJson = "{}",
                OfflineSyncMarkersJson = "{}",
                Status = "DEFEATED_BY_CONFLICT_RESOLUTION",
                CreatedAt = ts.UtcDateTime,
                CreatedBy = pid.ToString(),
                ReasonForChange = "Seed",
                VersionIndex = 1,
            });
        }

        await db.SaveChangesAsync(ct);

        // Traverse all 5 ePRO submissions with limit=2.
        List<Guid> seenSubs = [];
        string? cursor = null;
        int pages = 0;
        do
        {
            BeaconPage<BeaconEproSubmissionSummary> page = await eproService
                .ListSubmissionsPageAsync(tenant, study, participantA, limit: 2, cursor: cursor, ct);
            seenSubs.AddRange(page.Items.Select(static x => x.Id));
            cursor = page.NextCursor;
            pages++;
            if (page.HasMore)
            {
                cursor.Should().NotBeNullOrWhiteSpace();
            }
        }
        while (cursor is not null);

        pages.Should().Be(3);
        seenSubs.Should().HaveCount(5).And.OnlyHaveUniqueItems();

        // Traverse all 5 offline receipts with limit=2 (ascending).
        List<Guid> seenReceipts = [];
        cursor = null;
        do
        {
            BeaconPage<OfflineSubmissionResult> page = await offlineService
                .ListReceiptsPageAsync(tenant, study, participantA, limit: 2, cursor: cursor, ct);
            seenReceipts.AddRange(page.Items.Select(static x => x.ReceiptId!.Value));
            cursor = page.NextCursor;
        }
        while (cursor is not null);
        seenReceipts.Should().HaveCount(5).And.OnlyHaveUniqueItems();

        // Site-scoped caller sees only Site A quarantined/defeated (3 each), wildcard sees all 5, empty sees 0.
        GxPCallerContext siteACaller = StaffCaller(tenant, [siteA.ToString()]);
        GxPCallerContext wildcardCaller = StaffCaller(tenant, ["*"]);
        GxPCallerContext emptyCaller = StaffCaller(tenant, []);

        (await eproService.ListQuarantinedPageAsync(tenant, study, null, siteACaller, 50, null, ct))
            .Items.Should().HaveCount(3).And.OnlyContain(x => x.ParticipantKey == participantA);
        (await eproService.ListQuarantinedPageAsync(tenant, study, null, wildcardCaller, 50, null, ct))
            .Items.Should().HaveCount(5);
        (await eproService.ListQuarantinedPageAsync(tenant, study, null, emptyCaller, 50, null, ct))
            .Items.Should().BeEmpty();

        (await eproService.ListDefeatedPageAsync(tenant, study, null, siteACaller, 50, null, ct))
            .Items.Should().HaveCount(3).And.OnlyContain(x => x.ParticipantKey == participantA);
        (await eproService.ListDefeatedPageAsync(tenant, study, null, wildcardCaller, 50, null, ct))
            .Items.Should().HaveCount(5);

        // Malformed cursor throws BeaconInvalidCursorException.
        Func<Task> badSub = () => eproService.ListSubmissionsPageAsync(tenant, study, participantA, 10, "bad!!!", ct);
        await badSub.Should().ThrowAsync<BeaconInvalidCursorException>();
        Func<Task> badReceipt = () => offlineService.ListReceiptsPageAsync(tenant, study, participantA, 10, "bad!!!", ct);
        await badReceipt.Should().ThrowAsync<BeaconInvalidCursorException>();
    }

    private static BeaconDbContext CreateInMemoryDb()
    {
        DbContextOptions<BeaconDbContext> options = new DbContextOptionsBuilder<BeaconDbContext>()
            .UseInMemoryDatabase($"BeaconSiteScopeUnit_{Guid.NewGuid():N}")
            .UseInternalServiceProvider(Cadence.TestSupport.Database.TestEfServiceProviders.InMemoryIgnoringTransactions)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .AddInterceptors(new GxPAuditInterceptor(() => "crc-unit-1", new FakeClock(FixedNow)))
            .Options;
        return new BeaconDbContext(options);
    }

    private static ServiceProvider BuildCoreGxPServices(FakeGxPClock clock) =>
        new ServiceCollection()
            .AddSingleton<IGxPClock>(clock)
            .AddCadenceCoreGxP()
            .BuildServiceProvider();

    private static GxPCallerContext StaffCaller(ClinicalTenantId tenant, string[] sites) =>
        new(
            "crc-unit-1",
            tenant,
            new HashSet<string>(["crc"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(sites, StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            IsParticipant: false,
            ParticipantSubject: null,
            DisplayName: "Unit CRC");

    private static BeaconConsentRecord CreateConsentRecord(
        ClinicalTenantId tenant,
        ClinicalStudyId study,
        ClinicalSiteId site,
        ClinicalParticipantId participant) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            TenantId = tenant,
            StudyKey = study,
            SiteKey = site,
            ParticipantKey = participant,
            TemplateCode = "ICF-MAIN",
            ConsentRevision = "v1.0",
            Locale = "en-US",
            ComprehensionScore = 100,
            LivenessScore = 0.99m,
            LivenessMode = "camera",
            LivenessTokenHash = "hash",
            DocumentDigestSha256 = "digest",
            SignatureReceiptId = Guid.CreateVersion7().ToString("D"),
            AuditBlockHash = "blockhash",
            Status = "Active",
            SignedAtUtc = FixedNow,
            CreatedAt = FixedNow.UtcDateTime,
            CreatedBy = participant.ToString(),
            ReasonForChange = "Seed",
            VersionIndex = 1,
        };

    private sealed class DictionaryHeaders(IDictionary<string, object> values) : Headers
    {
        public IEnumerable<KeyValuePair<string, object>> GetAll() => values;
        public bool TryGetHeader(string key, out object value) => values.TryGetValue(key, out value!);
        public T? Get<T>(string key, T? defaultValue = default) where T : class =>
            values.TryGetValue(key, out object? raw) && raw is T typed ? typed : defaultValue;
        public T? Get<T>(string key, T? defaultValue = null) where T : struct =>
            values.TryGetValue(key, out object? raw) && raw is T typed ? typed : defaultValue;
        public IEnumerator<HeaderValue> GetEnumerator()
        {
            foreach (KeyValuePair<string, object> kv in values)
            {
                yield return new HeaderValue(kv.Key, kv.Value);
            }
        }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
