using System;
using System.Text.Json;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Execution;
using Cadence.Kernel.References;
using Cadence.Kernel.Time;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Kernel;

/// <summary>
/// Unit tests for unambiguous clinical time, UTC offset preservation, IANA timezone validation,
/// DST spring-forward gaps, fall-back folds, historic IANA offsets, and date-only / floating wall-clock
/// precision semantics (<c>CORE-NFR-713</c>, <c>PLAT-NFR-708</c>).
/// </summary>
public sealed class TemporalSemanticsTests
{
    [Theory]
    [InlineData("America/New_York", "2026-03-08T02:30:00")]
    [InlineData("America/New_York", "2026-03-08T02:00:00")]
    [InlineData("Europe/Berlin", "2026-03-29T02:30:00")]
    [InlineData("Europe/London", "2026-03-29T01:15:00")]
    public void DateTimeValue_RejectsNonexistentSpringForwardDstGapTimes(string timeZoneId, string localIso)
    {
        var value = new DateTimeValue(localIso, TimeZone: timeZoneId);
        var problem = value.Problem();

        problem.Should().NotBeNull();
        problem.Should().ContainEquivalentOf("spring-forward");
    }

    [Theory]
    [InlineData("America/New_York", "2026-11-01T01:30:00")]
    [InlineData("Europe/Berlin", "2026-10-25T02:30:00")]
    public void DateTimeValue_RejectsUnOffsetFallBackDstFoldTimes(string timeZoneId, string localIso)
    {
        var value = new DateTimeValue(localIso, TimeZone: timeZoneId);
        var problem = value.Problem();

        problem.Should().NotBeNull();
        problem.Should().ContainEquivalentOf("ambiguous");
    }

    [Fact]
    public void DateTimeValue_AcceptsDisambiguatedFallBackDstFoldTimes_WithDistinctUtcInstants()
    {
        var firstOccurrence = new DateTimeValue("2026-11-01T01:30:00-04:00", TimeZone: "America/New_York");
        var secondOccurrence = new DateTimeValue("2026-11-01T01:30:00-05:00", TimeZone: "America/New_York");

        firstOccurrence.Problem().Should().BeNull();
        secondOccurrence.Problem().Should().BeNull();

        TemporalValidator.TryParseIsoDateTime(firstOccurrence.Value, firstOccurrence.TimeZone, allowFractionalSeconds: true, out var parsedFirst, out var err1)
            .Should().BeTrue(err1);
        TemporalValidator.TryParseIsoDateTime(secondOccurrence.Value, secondOccurrence.TimeZone, allowFractionalSeconds: true, out var parsedSecond, out var err2)
            .Should().BeTrue(err2);

        parsedFirst!.UtcInstant.Should().Be(new DateTimeOffset(2026, 11, 1, 5, 30, 0, TimeSpan.Zero));
        parsedFirst.SourceOffsetMinutes.Should().Be(-240);

        parsedSecond!.UtcInstant.Should().Be(new DateTimeOffset(2026, 11, 1, 6, 30, 0, TimeSpan.Zero));
        parsedSecond.SourceOffsetMinutes.Should().Be(-300);
    }

    [Theory]
    [InlineData("America/New_York", "2006-03-15T10:00:00-05:00", true)]   // Pre-2007 US DST rule: March 15 was EST (-05:00)
    [InlineData("America/New_York", "2006-03-15T10:00:00-04:00", false)]  // EDT (-04:00) was invalid on 2006-03-15
    [InlineData("America/Indiana/Indianapolis", "2005-07-01T12:00:00-05:00", true)]  // Pre-2006 Indiana did not observe DST
    [InlineData("America/Indiana/Indianapolis", "2005-07-01T12:00:00-04:00", false)] // -04:00 was invalid in Indiana in 2005
    public void TemporalValidator_EnforcesHistoricIanaOffsets(string timeZoneId, string iso, bool expectedValid)
    {
        var ok = TemporalValidator.TryParseIsoDateTime(iso, timeZoneId, allowFractionalSeconds: true, out var parsed, out var error);

        ok.Should().Be(expectedValid, error ?? "expected validation outcome");
        if (expectedValid)
        {
            parsed.Should().NotBeNull();
            parsed!.TimeZoneId.Should().Be(timeZoneId);
        }
        else
        {
            error.Should().NotBeNullOrWhiteSpace();
        }
    }

    [Theory]
    [InlineData("2026", DateTimePrecision.Year)]
    [InlineData("2026-06", DateTimePrecision.Month)]
    [InlineData("2026-06-15", DateTimePrecision.Day)]
    [InlineData("2026-06-15T09:30", DateTimePrecision.Minute)]
    [InlineData("2026-06-15T09:30:00", DateTimePrecision.Second)]
    public void TemporalValidator_NeverCoercesDateOnlyOrFloatingWallClockToUtc(string iso, DateTimePrecision expectedPrecision)
    {
        var ok = TemporalValidator.TryParseIsoDateTime(iso, timeZoneId: null, allowFractionalSeconds: true, out var parsed, out var error);

        ok.Should().BeTrue(error);
        parsed.Should().NotBeNull();
        parsed!.RawText.Should().Be(iso);
        parsed.Precision.Should().Be(expectedPrecision);
        parsed.UtcInstant.Should().BeNull();
        parsed.SourceOffsetMinutes.Should().BeNull();
        parsed.HasExplicitOffset.Should().BeFalse();
    }

    [Fact]
    public void DateTimeValue_JsonWireShape_OmitsNullTimeZoneAndRoundTripsPopulatedTimeZone()
    {
        var options = JsonSerializerOptions.Web;
        var withoutZone = new DateTimeValue("2026-06-15");
        var jsonWithoutZone = JsonSerializer.Serialize<ObservationValue>(withoutZone, options);
        jsonWithoutZone.Should().NotContain("timeZone");

        var withZone = new DateTimeValue("2026-06-15T09:30:00-04:00", TimeZone: "America/New_York");
        var jsonWithZone = JsonSerializer.Serialize<ObservationValue>(withZone, options);
        jsonWithZone.Should().Contain("\"timeZone\":\"America/New_York\"");

        var roundTripped = JsonSerializer.Deserialize<ObservationValue>(jsonWithZone, options).Should().BeOfType<DateTimeValue>().Subject;
        roundTripped.Value.Should().Be("2026-06-15T09:30:00-04:00");
        roundTripped.TimeZone.Should().Be("America/New_York");
    }

    [Theory]
    [InlineData(-300, "America/New_York", "2026-01-15T09:30:00.0000000-05:00")]
    [InlineData(330, "Asia/Kolkata", "2026-01-15T20:00:00.0000000+05:30")]
    [InlineData(345, "Asia/Kathmandu", "2026-01-15T20:15:00.0000000+05:45")]
    [InlineData(540, "Asia/Tokyo", "2026-01-15T23:30:00.0000000+09:00")]
    public void ClinicalInstant_RoundTripsNonUtcOffsetsLosslessly(short offsetMinutes, string timeZoneId, string expectedIso)
    {
        var utc = new DateTimeOffset(2026, 1, 15, 14, 30, 0, TimeSpan.Zero);
        var source = utc.ToOffset(TimeSpan.FromMinutes(offsetMinutes));

        var ok = ClinicalInstant.TryCreate(source, timeZoneId, out var instant, out var error);

        ok.Should().BeTrue(error);
        instant.Should().NotBeNull();
        instant!.UtcInstant.Should().Be(utc);
        instant.SourceOffsetMinutes.Should().Be(offsetMinutes);
        instant.TimeZoneId.Should().Be(timeZoneId);
        instant.ToSourceDateTimeOffset().Should().Be(source);
        instant.ToSourceDateTimeOffset().Offset.Should().Be(TimeSpan.FromMinutes(offsetMinutes));
        instant.FormatWithSourceOffset().Should().Be(expectedIso);

        var restored = ClinicalInstant.FromStored(instant.UtcInstant, instant.SourceOffsetMinutes, instant.TimeZoneId);
        restored.FormatWithSourceOffset().Should().Be(expectedIso);
    }

    [Fact]
    public void ClinicalInstant_RejectsMismatchedOffsetForZoneAndInvalidZone()
    {
        var summerNyWrongOffset = new DateTimeOffset(2026, 7, 15, 10, 0, 0, TimeSpan.FromHours(-5));
        ClinicalInstant.TryCreate(summerNyWrongOffset, "America/New_York", out _, out var mismatchError)
            .Should().BeFalse();
        mismatchError.Should().Contain("does not match IANA time zone");

        var validInstant = new DateTimeOffset(2026, 7, 15, 10, 0, 0, TimeSpan.Zero);
        ClinicalInstant.TryCreate(validInstant, "Mars/Olympus_Mons", out _, out var invalidZoneError)
            .Should().BeFalse();
        invalidZoneError.Should().Contain("not a recognized IANA time zone");
    }

    [Fact]
    public void SiteAndStudySite_ValidateAndPersistIanaTimeZone()
    {
        var tenant = TenantId.FromGuid(Guid.NewGuid());
        var inst = OrganizationId.FromGuid(Guid.NewGuid());
        var study = StudyId.FromGuid(Guid.NewGuid());
        var siteId = SiteId.FromGuid(Guid.NewGuid());
        var studySiteId = StudySiteId.FromGuid(Guid.NewGuid());

        var site = new Site(siteId, tenant, inst, "SITE-NY", "NYC Clinical Center", "US", "admin", "Create site", "America/New_York");
        site.TimeZone.Should().Be("America/New_York");

        var studySite = new StudySite(studySiteId, tenant, study, siteId, "admin", "Link site", "Selected", "Asia/Tokyo");
        studySite.TimeZone.Should().Be("Asia/Tokyo");

        Action invalidSite = () => _ = new Site(siteId, tenant, inst, "SITE-BAD", "Bad Site", "US", "admin", "Invalid TZ", "Not/A_Real_Zone");
        invalidSite.Should().Throw<ArgumentException>().WithMessage("*IANA*");

        Action invalidOverride = () => studySite.SetTimeZone("Invalid/Zone", "Invalid TZ");
        invalidOverride.Should().Throw<ArgumentException>().WithMessage("*IANA*");
    }

    [Fact]
    public void ObservationAndEnrollment_CaptureSourceOffsetAndTimeZoneWithoutAlteringCanonicalContentHash()
    {
        var tenant = TenantId.FromGuid(Guid.NewGuid());
        var study = StudyId.FromGuid(Guid.NewGuid());
        var studySite = StudySiteId.FromGuid(Guid.NewGuid());
        var participant = ParticipantId.FromGuid(Guid.NewGuid());
        var enrollmentId = EnrollmentId.FromGuid(Guid.NewGuid());
        var observedAtOffset = new DateTimeOffset(2026, 6, 15, 9, 30, 0, TimeSpan.FromHours(-4));
        var recordedAtOffset = new DateTimeOffset(2026, 6, 15, 19, 5, 0, TimeSpan.FromMinutes(330));

        var obsResult = Observation.Record(
            ObservationId.FromGuid(Guid.NewGuid()),
            tenant,
            enrollmentId,
            participant,
            study,
            new Cadence.Kernel.Knowledge.ConceptRef(ConceptId.FromGuid(Guid.NewGuid()), 1),
            new QuantityValue(122m, "mm[Hg]"),
            observedAtOffset,
            "Initial capture",
            "crc-1",
            recordedAtOffset,
            observedAtTimeZone: "America/New_York",
            recordedAtTimeZone: "Asia/Kolkata");
        obsResult.IsSuccess.Should().BeTrue();
        var obs = obsResult.Value!;

        obs.ObservedAt.Offset.Should().Be(TimeSpan.Zero);
        obs.ObservedAtOffsetMinutes.Should().Be(-240);
        obs.ObservedAtTimeZone.Should().Be("America/New_York");
        obs.Revisions.Should().ContainSingle();
        obs.Revisions[0].RecordedAtOffsetMinutes.Should().Be(330);
        obs.Revisions[0].RecordedAtTimeZone.Should().Be("Asia/Kolkata");

        // Enrollment content hash must remain identical regardless of source offset representation of the same UTC instant.
        var screenedUtc = new DateTimeOffset(2026, 6, 15, 13, 30, 0, TimeSpan.Zero);
        var screenedEdt = screenedUtc.ToOffset(TimeSpan.FromHours(-4));
        var eUtc = Enrollment.Screen(enrollmentId, tenant, participant, study, studySite, SubjectCode.From("SUBJ-001"), screenedUtc, screenedUtc).Value!;
        var eEdt = Enrollment.Screen(enrollmentId, tenant, participant, study, studySite, SubjectCode.From("SUBJ-001"), screenedEdt, screenedUtc, timeZone: "America/New_York").Value!;

        eEdt.StatusSinceOffsetMinutes.Should().Be(-240);
        eEdt.StatusSinceTimeZone.Should().Be("America/New_York");
        eEdt.ContentHash.Should().Be(eUtc.ContentHash);
    }

    [Fact]
    public async Task FindUnverifiedSdvTargets_NeverCoalescesLatestRecordedAtWithObservedAt()
    {
        var tenant = TenantId.FromGuid(Guid.NewGuid());
        var obsId = ObservationId.FromGuid(Guid.NewGuid());
        var observedAt = new DateTimeOffset(2026, 3, 14, 9, 30, 0, TimeSpan.Zero);
        var recordWithoutRevisions = new ObservationRecord(
            obsId,
            EnrollmentId.FromGuid(Guid.NewGuid()),
            ParticipantId.FromGuid(Guid.NewGuid()),
            StudyId.FromGuid(Guid.NewGuid()),
            new Cadence.Kernel.Knowledge.ConceptRef(ConceptId.FromGuid(Guid.NewGuid()), 1),
            new QuantityValue(120m, "mm[Hg]"),
            observedAt,
            Version: 1,
            Locks: [],
            Revisions: [],
            Assertions: [],
            Audit: [],
            ObservedAtOffsetMinutes: -240,
            ObservedAtTimeZone: "America/New_York");

        IObservationRecords records = new InMemorySingleObservationRecords(recordWithoutRevisions);
        var targets = await records.FindUnverifiedSdvTargetsAsync(
            tenant,
            [obsId],
            static (_, _) => ValueTask.FromResult(true),
            TestContext.Current.CancellationToken);

        targets.Should().ContainKey(obsId);
        targets[obsId].LatestRecordedAt.Should().BeNull("receipt time must never fall back to clinical ObservedAt");
        targets[obsId].ObservedAt.Should().Be(observedAt);
    }

    private sealed class InMemorySingleObservationRecords(ObservationRecord record) : IObservationRecords
    {
        public Task<ObservationRecord?> FindAsync(TenantId tenant, ObservationId observation, System.Threading.CancellationToken cancellationToken) =>
            Task.FromResult<ObservationRecord?>(observation == record.ObservationId ? record : null);
    }
}
