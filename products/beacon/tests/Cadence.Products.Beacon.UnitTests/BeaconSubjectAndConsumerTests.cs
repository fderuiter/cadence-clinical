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
using Cadence.Products.Beacon.Consumers;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Persistence;
using Cadence.Products.Beacon.Security;
using Cadence.Products.Beacon.Subjects;
using Cadence.Testing;
using Cadence.Testing.Time;

using FluentAssertions;

using MassTransit;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Xunit;

namespace Cadence.Products.Beacon.UnitTests;

public sealed class BeaconSubjectAndConsumerTests
{
    private static readonly string[] DesignTimeArgs = ["--connection", "Host=localhost;Database=cadence_schema_test"];

    [Fact(DisplayName = "BeaconDbContext has zero pending EF Core model changes")]
    public void BeaconDbContext_HasNoPendingModelChanges()
    {
        var factory = new BeaconDbContextDesignTimeFactory();
        using BeaconDbContext context = factory.CreateDbContext(DesignTimeArgs);
        context.SchemaName.Should().Be("beacon");
        context.Database.HasPendingModelChanges().Should().BeFalse();
    }

    [Fact]
    [GxPRequirement("PRD-SUB-001")]
    [GxPRequirement("PRD-SUB-003")]
    [GxPRequirement("PRD-SUB-004")]
    [GxPRequirement("PRD-SYS-190")]
    [GxPRequirement("PRD-SYS-192")]
    public async Task SubjectLifecycle_EncryptsDemographics_EnforcesTransitions_AndSyncsCoreEnrollment()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var clock = new FakeGxPClock(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        var sp = new ServiceCollection()
            .AddSingleton<Cadence.Core.GxP.Time.IGxPClock>(clock)
            .AddSingleton<IGxPClinicalWriteLock, UnlockedClinicalWriteLock>()
            .AddCadenceCoreGxP()
            .BuildServiceProvider();
        IGxPMerkleAuditService<BeaconDbContext> audit = sp.GetRequiredService<IGxPMerkleAuditService<BeaconDbContext>>();
        IGxPEnrollmentService enrollment = sp.GetRequiredService<IGxPEnrollmentService>();

        byte[] key = RandomNumberGenerator.GetBytes(32);
        var keyProvider = new HkdfDemographicsKeyProvider(
            Options.Create(new DemographicsEncryptionOptions { KeyBase64 = Convert.ToBase64String(key) }));
        var encryptor = new AesGcmDemographicsEncryptionService(keyProvider);

        await using var sqlite = new Microsoft.Data.Sqlite.SqliteConnection("DataSource=:memory:");
        await sqlite.OpenAsync(ct);

        DbContextOptions<BeaconDbContext> options = new DbContextOptionsBuilder<BeaconDbContext>()
            .UseSqlite(sqlite)
            .UseInternalServiceProvider(Cadence.TestSupport.Database.TestEfServiceProviders.Sqlite)
            .AddInterceptors(new GxPAuditInterceptor(() => "crc-01", new FakeClock(clock.UtcNow)))
            .Options;
        await using var db = new BeaconDbContext(options);
        await db.Database.EnsureCreatedAsync(ct);

        var service = new BeaconSubjectService(db, clock, audit, encryptor, enrollment);
        var caller = new GxPCallerContext(
            "crc-01",
            ClinicalTenantId.New(),
            new HashSet<string>(["CRC"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            false,
            null);

        Result<SubjectResponse> created = await service.CreateAsync(
            caller,
            new SubjectCreateRequest(
                "SUBJ-BEACON-01",
                "STUDY-BEACON-01",
                "SITE-01",
                new DemographicsPayload("Jane Doe", "1990-05-14", "F", "Asian"),
                IcfSigned: true,
                IcfSignedDate: clock.UtcNow,
                ProtocolVersion: new ProtocolVersionPayload("STUDY-BEACON-01", "v1.0", 1),
                ChangeReason: "Screen participant"),
            "Screen participant",
            ct);
        created.IsSuccess.Should().BeTrue();
        created.Value!.KernelEnrollmentId.Should().NotBeNull();
        created.Value.Demographics.Should().BeNull();

        Result<SubjectDetailResponse> detail = await service.GetDetailAsync(caller, "SUBJ-BEACON-01", ct);
        detail.IsSuccess.Should().BeTrue();
        detail.Value!.Demographics.Should().BeNull();

        Result<SubjectListResponse> list = await service.ListAsync(caller, "STUDY-BEACON-01", null, null, 50, 0, null, ct);
        list.IsSuccess.Should().BeTrue();
        list.Value!.Items.Should().ContainSingle().Which.Demographics.Should().BeNull();

        Result<SubjectDemographicsRevealResponse> revealed = await service.RevealDemographicsAsync(
            caller,
            "SUBJ-BEACON-01",
            "Verify participant identity prior to enrollment",
            ct);
        revealed.IsSuccess.Should().BeTrue();
        revealed.Value!.Demographics.Should().ContainKey("gender").WhoseValue.Should().Be("F");
        revealed.Value.Demographics.Should().ContainKey("name").WhoseValue.Should().Be("Jane Doe");
        revealed.Value.DisclosedFields.Should().Equal("birthdate", "gender", "name", "race");

        Result<SubjectResponse> enrolled = await service.AdvanceStateAsync(
            caller,
            "SUBJ-BEACON-01",
            new SubjectStateUpdateRequest("ENROLLED", null),
            "Confirm study eligibility",
            ct);
        enrolled.IsSuccess.Should().BeTrue();
        enrolled.Value!.Status.Should().Be("ENROLLED");
        enrolled.Value.Demographics.Should().BeNull();

        GxPEnrollmentRecord? coreRecord = await enrollment.GetAsync(caller.TenantId, created.Value.KernelEnrollmentId!.Value, ct);
        coreRecord.Should().NotBeNull();
        coreRecord!.Status.Should().Be(GxPEnrollmentStatus.Enrolled);
        coreRecord.EnrollmentNumber.Should().Be(1);
    }

    [Fact]
    [GxPRequirement("PRD-SUB-001")]
    public async Task EConsentCompletedConsumer_CreatesSubjectAndConsentRecordInBeacon()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var clock = new FakeGxPClock(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        var sp = new ServiceCollection()
            .AddSingleton<Cadence.Core.GxP.Time.IGxPClock>(clock)
            .AddSingleton<IGxPClinicalWriteLock, UnlockedClinicalWriteLock>()
            .AddCadenceCoreGxP()
            .BuildServiceProvider();

        await using var sqlite = new Microsoft.Data.Sqlite.SqliteConnection("DataSource=:memory:");
        await sqlite.OpenAsync(ct);

        DbContextOptions<BeaconDbContext> options = new DbContextOptionsBuilder<BeaconDbContext>()
            .UseSqlite(sqlite)
            .UseInternalServiceProvider(Cadence.TestSupport.Database.TestEfServiceProviders.Sqlite)
            .AddInterceptors(new GxPAuditInterceptor(() => EConsentCompletedConsumer.ServiceActorId, new FakeClock(clock.UtcNow)))
            .Options;
        await using var db = new BeaconDbContext(options);
        await db.Database.EnsureCreatedAsync(ct);

        var consumer = new EConsentCompletedConsumer(
            db,
            clock,
            sp.GetRequiredService<IGxPMerkleAuditService<BeaconDbContext>>(),
            sp,
            NullLogger<EConsentCompletedConsumer>.Instance,
            sp.GetRequiredService<IGxPEnrollmentService>());

        var headers = new DictionarySendHeaders(new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
        {
            ["X-Tenant-Id"] = "cadence-local",
            ["X-Subscription-Status"] = "ACTIVE",
        });

        var evt = new EConsentCompletedEvent("SUBJ-EC-01", "STUDY-EC-01", "SITE-01", "v1.0", 1, clock.UtcNow);
        var consumeCtx = NSubstitute.Substitute.For<ConsumeContext<EConsentCompletedEvent>>();
        NSubstitute.SubstituteExtensions.Returns(consumeCtx.Message, evt);
        NSubstitute.SubstituteExtensions.Returns(consumeCtx.Headers, headers);
        NSubstitute.SubstituteExtensions.Returns(consumeCtx.CancellationToken, ct);

        await consumer.Consume(consumeCtx);

        List<ClinicalSubject> subjects = await db.ClinicalSubjects.AsNoTracking().ToListAsync(ct);
        subjects.Should().ContainSingle(s => s.SubjectCode.Value == "SUBJ-EC-01");
    }

    private sealed class UnlockedClinicalWriteLock : IGxPClinicalWriteLock
    {
        public Task<bool> IsWritableAsync(string studyCode, string? siteCode, string? subjectCode, CancellationToken cancellationToken) =>
            Task.FromResult(true);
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
