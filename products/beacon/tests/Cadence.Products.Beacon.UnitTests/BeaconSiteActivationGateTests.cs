using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Execution;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Database;
using Cadence.Kernel.Execution;
using Cadence.Products.Beacon.Consumers;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Persistence;
using Cadence.Products.Beacon.Security;
using Cadence.Products.Beacon.Subjects;
using Cadence.Testing;
using Cadence.Testing.Time;

using FluentAssertions;

using MassTransit;

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Xunit;

namespace Cadence.Products.Beacon.UnitTests;

public sealed class BeaconSiteActivationGateTests
{
    [Fact]
    [GxPRequirement("PRD-SUB-001")]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-XS-2")]
    public async Task BeaconSubjectService_RefusesNonActivatedSite_EvenWhenEtmfIsComplete_AndAllowsOnceActivated()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        (SqliteConnection sqlite, BeaconDbContext db, FakeGxPClock clock, IGxPMerkleAuditService<BeaconDbContext> audit, AesGcmDemographicsEncryptionService encryptor, IGxPEnrollmentService enrollment, ServiceProvider sp) =
            await CreateDbAsync(ct);
        await using SqliteConnection _ = sqlite;
        await using BeaconDbContext __ = db;
        using ServiceProvider ___ = sp;

        var gate = new ToggleableSiteActivationGate { IsActivated = false, EtmfComplete = true };
        var service = new BeaconSubjectService(db, clock, audit, encryptor, enrollment, siteActivationGate: gate);
        GxPCallerContext caller = CreateCaller();

        // 1. CreateAsync is refused even when eTMF is complete because IsActivated == false.
        Result<SubjectResponse> createBlocked = await service.CreateAsync(
            caller,
            new SubjectCreateRequest(
                "SUBJ-GATE-01",
                "STUDY-BEACON-01",
                "SITE-301",
                new DemographicsPayload("Jane Doe", "1990-05-14", "F", "Asian"),
                IcfSigned: true,
                IcfSignedDate: clock.UtcNow,
                ProtocolVersion: new ProtocolVersionPayload("STUDY-BEACON-01", "v1.0", 1),
                ChangeReason: "Attempt screening before activation"),
            "Attempt screening before activation",
            ct);
        createBlocked.IsFailure.Should().BeTrue();
        createBlocked.Error!.Code.Should().Be("BLOCKED_ENROLLMENT");

        // 2. Activate site -> CreateAsync succeeds.
        gate.IsActivated = true;
        Result<SubjectResponse> created = await service.CreateAsync(
            caller,
            new SubjectCreateRequest(
                "SUBJ-GATE-01",
                "STUDY-BEACON-01",
                "SITE-301",
                new DemographicsPayload("Jane Doe", "1990-05-14", "F", "Asian"),
                IcfSigned: true,
                IcfSignedDate: clock.UtcNow,
                ProtocolVersion: new ProtocolVersionPayload("STUDY-BEACON-01", "v1.0", 1),
                ChangeReason: "Screen after activation"),
            "Screen after activation",
            ct);
        created.IsSuccess.Should().BeTrue();

        // 3. Deactivate site -> AssignSiteAsync and AdvanceStateAsync(ENROLLED) are refused.
        gate.IsActivated = false;
        Result<SubjectResponse> assignBlocked = await service.AssignSiteAsync(
            caller,
            "SUBJ-GATE-01",
            new SubjectSiteAssignmentRequest("SITE-302"),
            "Transfer to inactive site",
            ct);
        assignBlocked.IsFailure.Should().BeTrue();
        assignBlocked.Error!.Code.Should().Be("BLOCKED_ENROLLMENT");

        Result<SubjectResponse> enrollBlocked = await service.AdvanceStateAsync(
            caller,
            "SUBJ-GATE-01",
            new SubjectStateUpdateRequest("ENROLLED", null),
            "Attempt enrollment while site suspended",
            ct);
        enrollBlocked.IsFailure.Should().BeTrue();
        enrollBlocked.Error!.Code.Should().Be("BLOCKED_ENROLLMENT");

        // 4. Re-activate site -> AdvanceStateAsync(ENROLLED) succeeds.
        gate.IsActivated = true;
        Result<SubjectResponse> enrolled = await service.AdvanceStateAsync(
            caller,
            "SUBJ-GATE-01",
            new SubjectStateUpdateRequest("ENROLLED", null),
            "Enroll at active site",
            ct);
        enrolled.IsSuccess.Should().BeTrue();
        enrolled.Value!.Status.Should().Be("ENROLLED");
    }

    [Fact]
    [GxPRequirement("PRD-SUB-001")]
    [KernelRule("K-TRUTH-1")]
    public async Task EConsentCompletedConsumer_RejectsNonActivatedSite_AndAutoEnrollsOnlyWhenActivated()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        (SqliteConnection sqlite, BeaconDbContext db, FakeGxPClock clock, IGxPMerkleAuditService<BeaconDbContext> audit, AesGcmDemographicsEncryptionService _, IGxPEnrollmentService enrollment, ServiceProvider sp) =
            await CreateDbAsync(ct);
        await using SqliteConnection __ = sqlite;
        await using BeaconDbContext ___ = db;
        using ServiceProvider ____ = sp;

        var gate = new ToggleableSiteActivationGate { IsActivated = false, EtmfComplete = true };
        var consumer = new EConsentCompletedConsumer(
            db,
            clock,
            audit,
            sp,
            NullLogger<EConsentCompletedConsumer>.Instance,
            enrollment,
            siteActivationGate: gate);

        var headers = new DictionarySendHeaders(new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
        {
            ["X-Tenant-Id"] = "cadence-local",
            ["X-Subscription-Status"] = "ACTIVE",
        });

        var evt = new EConsentCompletedEvent("SUBJ-EC-GATE-01", "STUDY-BEACON-02", "SITE-401", "v1.0", 1, clock.UtcNow);
        var consumeCtx = NSubstitute.Substitute.For<ConsumeContext<EConsentCompletedEvent>>();
        NSubstitute.SubstituteExtensions.Returns(consumeCtx.Message, evt);
        NSubstitute.SubstituteExtensions.Returns(consumeCtx.Headers, headers);
        NSubstitute.SubstituteExtensions.Returns(consumeCtx.CancellationToken, ct);

        // 1. Inactive site (even with EtmfComplete == true) -> rejected via ConsentEventRejectedException.
        Func<Task> consumeInactive = () => consumer.Consume(consumeCtx);
        await consumeInactive.Should().ThrowAsync<ConsentEventRejectedException>();
        (await db.ClinicalSubjects.CountAsync(ct)).Should().Be(0);

        // 2. Activate site -> consumer auto-enrolls the subject.
        gate.IsActivated = true;
        await consumer.Consume(consumeCtx);
        ClinicalSubject? saved = await db.ClinicalSubjects.AsNoTracking().SingleOrDefaultAsync(ct);
        saved.Should().NotBeNull();
        saved!.Status.Should().Be(SubjectState.Enrolled);
        saved.SiteCode.Should().NotBeNull();
        saved.SiteCode!.Value.Value.Should().Be("SITE-401");
    }

    private static async Task<(SqliteConnection, BeaconDbContext, FakeGxPClock, IGxPMerkleAuditService<BeaconDbContext>, AesGcmDemographicsEncryptionService, IGxPEnrollmentService, ServiceProvider)>
        CreateDbAsync(CancellationToken ct)
    {
        var clock = new FakeGxPClock(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        var sp = new ServiceCollection()
            .AddSingleton<IGxPClock>(clock)
            .AddCadenceCoreGxP()
            .BuildServiceProvider();
        IGxPMerkleAuditService<BeaconDbContext> audit = sp.GetRequiredService<IGxPMerkleAuditService<BeaconDbContext>>();
        IGxPEnrollmentService enrollment = sp.GetRequiredService<IGxPEnrollmentService>();

        byte[] key = RandomNumberGenerator.GetBytes(32);
        var keyProvider = new HkdfDemographicsKeyProvider(
            Options.Create(new DemographicsEncryptionOptions { KeyBase64 = Convert.ToBase64String(key) }));
        var encryptor = new AesGcmDemographicsEncryptionService(keyProvider);

        var sqlite = new SqliteConnection("DataSource=:memory:");
        await sqlite.OpenAsync(ct);

        DbContextOptions<BeaconDbContext> options = new DbContextOptionsBuilder<BeaconDbContext>()
            .UseSqlite(sqlite)
            .UseInternalServiceProvider(Cadence.TestSupport.Database.TestEfServiceProviders.Sqlite)
            .AddInterceptors(new GxPAuditInterceptor(() => "crc-01", new FakeClock(clock.UtcNow)))
            .Options;
        var db = new BeaconDbContext(options);
        await db.Database.EnsureCreatedAsync(ct);
        return (sqlite, db, clock, audit, encryptor, enrollment, sp);
    }

    private static GxPCallerContext CreateCaller() =>
        new(
            "crc-01",
            ClinicalTenantId.New(),
            new HashSet<string>(["CRC"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            false,
            null);

    private sealed class ToggleableSiteActivationGate : ISiteActivationGate
    {
        public bool IsActivated { get; set; }

        public bool EtmfComplete { get; set; }

        public Task<SiteActivationStatus> IsSiteActivatedAsync(
            Cadence.Kernel.TenantId tenantId,
            string studyKey,
            string siteKey,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(IsActivated
                ? SiteActivationStatus.Activated(new DateTimeOffset(2026, 12, 1, 11, 0, 0, TimeSpan.Zero))
                : SiteActivationStatus.NotActivated($"Site {siteKey} is not activated.", etmfComplete: EtmfComplete));
    }

    private sealed class DictionarySendHeaders(IDictionary<string, object> values) : Headers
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
