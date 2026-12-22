using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

using Cadence.Ddf;
using Cadence.Kernel;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Protocol.Design;
using Cadence.Testing;
using Cadence.TestSupport.Kernel.Protocol;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Packages;

/// <summary>
/// Pilot slice CAD-3263 ("Capture expected visits and visit windows from the protocol") mechanics-only fixture
/// expectations for the unmodified synthetic USDM 4.0.0 fixture <c>tests/fixtures/usdm/cdisc_usdm4_full_1.json</c>
/// (<c>SCOPE1</c>). Compares the compiled schedule produced by <see cref="UsdmDesignImporter"/>,
/// <see cref="ExpectedSchedule"/>, and <see cref="ScheduleOfActivities"/> against structured protocol expectations,
/// and explicitly asserts both reported and silently uncarried schedule constructs.
/// </summary>
public sealed class UsdmScheduleExpectationsTests
{
    /// <summary>Expected SHA-256 hex digest of the unmodified <c>tests/fixtures/usdm/cdisc_usdm4_full_1.json</c> fixture.</summary>
    public const string ExpectedFixtureSha256 = "718965c91a369a56b5165766ea1272d57679f1b75d861ba8f98f7952a800714d"; // pragma: allowlist secret

    private static readonly DateOnly ReferenceStart = new(2026, 10, 1);

    private static readonly ExpectedEpochExpectation[] ExpectedEpochs =
    [
        new("StudyEpoch_1", "Screening", 1),
        new("StudyEpoch_2", "Baseline", 2),
        new("StudyEpoch_3", "Treatment", 3),
        new("StudyEpoch_4", "Follow-Up", 4),
    ];

    private static readonly ExpectedVisitExpectation[] ExpectedVisits =
    [
        new(
            InstanceId: "ScheduledActivityInstance_1",
            VisitName: "E1",
            EpochId: "StudyEpoch_1",
            EpochOrder: 1,
            StudyDay: -2,
            WindowBeforeDays: 0,
            WindowAfterDays: 0,
            Locations: [ActivityLocation.Site],
            AssessmentIds: ["Activity_1", "Activity_2", "Activity_3"]),
        new(
            InstanceId: "ScheduledActivityInstance_2",
            VisitName: "E2",
            EpochId: "StudyEpoch_2",
            EpochOrder: 2,
            StudyDay: 1,
            WindowBeforeDays: 0,
            WindowAfterDays: 0,
            Locations: [ActivityLocation.Site],
            AssessmentIds: ["Activity_2"]),
        new(
            InstanceId: "ScheduledActivityInstance_3",
            VisitName: "E3",
            EpochId: "StudyEpoch_3",
            EpochOrder: 3,
            StudyDay: 1,
            WindowBeforeDays: 0,
            WindowAfterDays: 0,
            Locations: [ActivityLocation.Site],
            AssessmentIds: ["Activity_2"]),
        new(
            InstanceId: "ScheduledActivityInstance_4",
            VisitName: "E4",
            EpochId: "StudyEpoch_3",
            EpochOrder: 3,
            StudyDay: 15,
            WindowBeforeDays: 1,
            WindowAfterDays: 1,
            Locations: [ActivityLocation.Site],
            AssessmentIds: ["Activity_2", "Activity_3"]),
        new(
            InstanceId: "ScheduledActivityInstance_5",
            VisitName: "E5",
            EpochId: "StudyEpoch_3",
            EpochOrder: 3,
            StudyDay: 29,
            WindowBeforeDays: 1,
            WindowAfterDays: 1,
            Locations: [ActivityLocation.Site],
            AssessmentIds: ["Activity_4"]),
        new(
            InstanceId: "ScheduledActivityInstance_6",
            VisitName: "E6",
            EpochId: "StudyEpoch_4",
            EpochOrder: 4,
            StudyDay: 43,
            WindowBeforeDays: 3,
            WindowAfterDays: 3,
            Locations: [ActivityLocation.Home, ActivityLocation.Telehealth],
            AssessmentIds: ["Activity_2"]),
    ];

    private static readonly ExpectedAssessmentExpectation[] ExpectedAssessments =
    [
        new("Activity_1", "Demographics", 4, [0], ["Activity_1.BiomedicalConcept_1", "Activity_1.BiomedicalConcept_2", "Activity_1.BiomedicalConcept_3", "Activity_1.BiomedicalConcept_4"]),
        new("Activity_2", "Procedures", 0, [0, 1, 2, 3, 5], []),
        new("Activity_3", "Optional Weight", 1, [0, 3], ["Activity_3.BiomedicalConcept_5"]),
        new("Activity_4", "Optional", 2, [4], ["Activity_4.BiomedicalConcept_6", "Activity_4.BiomedicalConcept_7"]),
    ];

    private static readonly UsdmImportNote[] ExpectedReportedScheduleNotes =
    [
        new("Timing_2", "the part of PT15M shorter than a day is not carried."),
        new("Timing_2", "the part of PT4H shorter than a day is not carried."),
        new("ScheduledDecisionInstance_1", "decisions and other non-activity instances are not carried."),
        new("conditions", "conditions and conditional collection rules are not carried by the protocol design."),
        new("activities", "USDM does not say why data is collected; items have no purpose until an author adds one (K-PROT-3)."),
    ];

    /// <summary>
    /// Verifies that the synthetic fixture <c>tests/fixtures/usdm/cdisc_usdm4_full_1.json</c> is unchanged and matches
    /// the pinned upstream SHA-256 digest before evaluating schedule expectations.
    /// </summary>
    [Fact(DisplayName = "Fixture_CdiscUsdm4Full1_MatchesPinnedSha256")]
    public async Task FixtureCdiscUsdm4Full1MatchesPinnedSha256()
    {
        var bytes = await File.ReadAllBytesAsync(
            UsdmSamples.PathOf($"{UsdmSamples.CdiscExample}.json"),
            TestContext.Current.CancellationToken);

        Convert.ToHexStringLower(SHA256.HashData(bytes)).Should().Be(ExpectedFixtureSha256);
    }

    /// <summary>
    /// Imports <c>cdisc_usdm4_full_1.json</c> through <see cref="UsdmDesignImporter"/> and verifies that the compiled
    /// visit order, epoch ordering, whole-day timing offsets, window bounds, locations, and assessment/activity links
    /// match the structured fixture expectations across both <see cref="ExpectedSchedule"/> and
    /// <see cref="ScheduleOfActivities"/>.
    /// </summary>
    [Fact(DisplayName = "CompiledSchedule_MatchesExpectedVisitOrderWindowsAndAssessmentLinks")]
    [KernelRule("K-TIME-7")]
    public async Task CompiledScheduleMatchesExpectedVisitOrderWindowsAndAssessmentLinks()
    {
        var result = await ImportFixtureAsync();
        result.IsSuccess.Should().BeTrue(string.Join("; ", result.Problems));
        var design = result.Design!;

        design.Epochs.Select(e => new ExpectedEpochExpectation(e.Id, e.Name, e.Order))
            .Should().Equal(ExpectedEpochs);

        var plan = ExpectedSchedule.Plan(design);
        plan.Should().Equal(ExpectedVisits.Select(v => new PlannedVisit(
            v.InstanceId,
            v.VisitName,
            v.EpochId,
            v.EpochOrder,
            v.StudyDay,
            v.WindowBeforeDays,
            v.WindowAfterDays)));

        var plannedById = design.PlannedActivities.ToDictionary(a => a.Id, StringComparer.Ordinal);
        foreach (var expected in ExpectedVisits)
        {
            plannedById.Should().ContainKey(expected.InstanceId);
            var actual = plannedById[expected.InstanceId];
            actual.Name.Should().Be(expected.VisitName);
            actual.EpochId.Should().Be(expected.EpochId);
            actual.Locations.Should().Equal(expected.Locations);
            actual.CollectionSpecIds.Should().Equal(expected.AssessmentIds);
            actual.Timing.Should().Be(new ActivityTiming(expected.StudyDay, expected.WindowBeforeDays, expected.WindowAfterDays));
        }

        var specsById = design.CollectionSpecs.ToDictionary(s => s.Id, StringComparer.Ordinal);
        foreach (var expectedAssessment in ExpectedAssessments)
        {
            specsById.Should().ContainKey(expectedAssessment.ActivityId);
            var spec = specsById[expectedAssessment.ActivityId];
            spec.Name.Should().Be(expectedAssessment.Name);
            spec.Items.Should().HaveCount(expectedAssessment.ItemCount);
            spec.Items.Select(i => i.Id).Should().Equal(expectedAssessment.ItemIds);
        }

        var matrix = ScheduleOfActivities.Compile(design);
        matrix.Columns.Select(c => (c.ActivityId, c.Name, c.EpochId, c.StudyDay, c.WindowBefore, c.WindowAfter))
            .Should().Equal(ExpectedVisits.Select(v => (v.InstanceId, v.VisitName, v.EpochId, (int?)v.StudyDay, v.WindowBeforeDays, v.WindowAfterDays)));

        matrix.Rows.Select(r => (r.CollectionSpecId, r.Name, r.Frequency))
            .Should().Equal(ExpectedAssessments.Select(a => (a.ActivityId, a.Name, a.VisitColumnIndices.Length)));

        foreach (var expectedAssessment in ExpectedAssessments)
        {
            var row = matrix.Rows.Single(r => r.CollectionSpecId == expectedAssessment.ActivityId);
            row.Columns.Should().Equal(expectedAssessment.VisitColumnIndices);
            row.ItemIds.Should().Equal(expectedAssessment.ItemIds);
        }

        matrix.Footnotes.Should().Equal(
            new SoaFootnote(1, SoaFootnoteKind.Window, "Window: 1 day either side."),
            new SoaFootnote(2, SoaFootnoteKind.Window, "Window: 3 days either side."),
            new SoaFootnote(3, SoaFootnoteKind.Location, "May take place: at home, by telehealth."));
    }

    /// <summary>
    /// Verifies calendar-date projection, SDTM Day-0 skip, window opening/closing boundaries, and early/in-window/late
    /// timing assessments for the compiled <c>cdisc_usdm4_full_1.json</c> schedule anchored at a deterministic reference start.
    /// </summary>
    [Fact(DisplayName = "CompiledSchedule_ComputesCalendarDatesAndWindowBoundaryAssessments")]
    [KernelRule("K-TIME-7")]
    public async Task CompiledScheduleComputesCalendarDatesAndWindowBoundaryAssessments()
    {
        var result = await ImportFixtureAsync();
        result.IsSuccess.Should().BeTrue(string.Join("; ", result.Problems));
        var design = result.Design!;

        var schedule = ExpectedSchedule.Compute(design, ReferenceStart, asOf: new DateOnly(2026, 10, 15));

        schedule.Select(v => (v.Visit.Name, v.Target, v.WindowStart, v.WindowEnd, v.Status))
            .Should().Equal(
                ("E1", new DateOnly(2026, 9, 29), new DateOnly(2026, 9, 29), new DateOnly(2026, 9, 29), VisitWindowStatus.Closed),
                ("E2", new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 1), VisitWindowStatus.Closed),
                ("E3", new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 1), VisitWindowStatus.Closed),
                ("E4", new DateOnly(2026, 10, 15), new DateOnly(2026, 10, 14), new DateOnly(2026, 10, 16), VisitWindowStatus.Open),
                ("E5", new DateOnly(2026, 10, 29), new DateOnly(2026, 10, 28), new DateOnly(2026, 10, 30), VisitWindowStatus.NotYetOpen),
                ("E6", new DateOnly(2026, 11, 12), new DateOnly(2026, 11, 9), new DateOnly(2026, 11, 15), VisitWindowStatus.NotYetOpen));

        var e4 = schedule[3];
        ExpectedSchedule.Assess(e4, new DateOnly(2026, 10, 13))
            .Should().Match<VisitTimingAssessment>(a => a.Timing == VisitTiming.Early && a.DaysFromTarget == -2 && a.DaysOutsideWindow == 1);
        ExpectedSchedule.Assess(e4, new DateOnly(2026, 10, 14))
            .Should().Match<VisitTimingAssessment>(a => a.Timing == VisitTiming.InWindow && a.DaysFromTarget == -1 && a.DaysOutsideWindow == 0);
        ExpectedSchedule.Assess(e4, new DateOnly(2026, 10, 16))
            .Should().Match<VisitTimingAssessment>(a => a.Timing == VisitTiming.InWindow && a.DaysFromTarget == 1 && a.DaysOutsideWindow == 0);
        ExpectedSchedule.Assess(e4, new DateOnly(2026, 10, 17))
            .Should().Match<VisitTimingAssessment>(a => a.Timing == VisitTiming.Late && a.DaysFromTarget == 2 && a.DaysOutsideWindow == 1);

        var e6 = schedule[5];
        ExpectedSchedule.Assess(e6, new DateOnly(2026, 11, 8))
            .Should().Match<VisitTimingAssessment>(a => a.Timing == VisitTiming.Early && a.DaysFromTarget == -4 && a.DaysOutsideWindow == 1);
        ExpectedSchedule.Assess(e6, new DateOnly(2026, 11, 9))
            .Should().Match<VisitTimingAssessment>(a => a.Timing == VisitTiming.InWindow && a.DaysFromTarget == -3 && a.DaysOutsideWindow == 0);
        ExpectedSchedule.Assess(e6, new DateOnly(2026, 11, 15))
            .Should().Match<VisitTimingAssessment>(a => a.Timing == VisitTiming.InWindow && a.DaysFromTarget == 3 && a.DaysOutsideWindow == 0);
        ExpectedSchedule.Assess(e6, new DateOnly(2026, 11, 16))
            .Should().Match<VisitTimingAssessment>(a => a.Timing == VisitTiming.Late && a.DaysFromTarget == 4 && a.DaysOutsideWindow == 1);
    }

    /// <summary>
    /// Explicitly asserts every unsupported schedule/visit/assessment construct in <c>cdisc_usdm4_full_1.json</c>:
    /// both those reported via <see cref="UsdmImportResult.Notes"/> (sub-day timing/window truncation on <c>Timing_2</c>,
    /// <c>ScheduledDecisionInstance_1</c> branching, <c>conditions</c>, missing K-PROT-3 collection purpose) and the
    /// currently unnoted gaps (encounter transition rules, activity <c>definedProcedures</c>, and timeline entry/exit
    /// metadata) so no limitation is hidden or overclaimed.
    /// </summary>
    [Fact(DisplayName = "CompiledSchedule_ReportsUnsupportedConstructsAndFlagsKnownGaps")]
    public async Task CompiledScheduleReportsUnsupportedConstructsAndFlagsKnownGaps()
    {
        var rawJson = UsdmSamples.CdiscExampleJson();
        var result = await ImportFixtureAsync(rawJson);
        result.IsSuccess.Should().BeTrue(string.Join("; ", result.Problems));
        var design = result.Design!;

        // 1. Unsupported schedule constructs explicitly reported via UsdmImportNote.
        foreach (var expectedNote in ExpectedReportedScheduleNotes)
        {
            result.Notes.Should().Contain(expectedNote);
        }

        // Sub-day timing/window truncation consequence: E2 (PT15M before E3, -4..0h window) collapses to Day 1, 0/0 window.
        var e2 = ExpectedSchedule.Plan(design).Single(v => v.ActivityId == "ScheduledActivityInstance_2");
        var e3 = ExpectedSchedule.Plan(design).Single(v => v.ActivityId == "ScheduledActivityInstance_3");
        e2.StudyDay.Should().Be(e3.StudyDay, "sub-day PT15M offset is dropped and E2 collapses onto Study Day 1 alongside E3");
        e2.EpochOrder.Should().BeLessThan(e3.EpochOrder, "E2 still precedes E3 on the compiled schedule via EpochOrder");
        e2.WindowBefore.Should().Be(0, "sub-day PT4H windowLower is dropped");
        e2.WindowAfter.Should().Be(0, "sub-day PT0H windowUpper is 0 days");

        // 2. Documented unnoted gaps verified directly against the unmodified USDM fixture JSON.
        using var doc = JsonDocument.Parse(rawJson);
        var studyDesign = doc.RootElement
            .GetProperty("study")
            .GetProperty("versions")[0]
            .GetProperty("studyDesigns")[0];

        // Gap A: Encounter transitionStartRule / transitionEndRule are present on Encounter_1 and Encounter_3 but uncarried and unnoted.
        var encountersWithTransitionRules = studyDesign.GetProperty("encounters")
            .EnumerateArray()
            .Where(e =>
                (e.TryGetProperty("transitionStartRule", out var start) && start.ValueKind == JsonValueKind.Object)
                || (e.TryGetProperty("transitionEndRule", out var end) && end.ValueKind == JsonValueKind.Object))
            .Select(e => e.GetProperty("id").GetString())
            .ToList();
        encountersWithTransitionRules.Should().Equal("Encounter_1", "Encounter_3");
        result.Notes.Should().NotContain(
            n => n.Source == "Encounter_1" || n.Source == "Encounter_3",
            "known gap: encounter transitionStartRule/transitionEndRule are not carried and currently emit no import note");

        // Gap B: Activity_2 definedProcedures (Procedure_1 PR1, Procedure_2 PR2) are not carried as CollectionItems and emit no note.
        var activity2Procedures = studyDesign.GetProperty("activities")
            .EnumerateArray()
            .Single(a => a.GetProperty("id").GetString() == "Activity_2")
            .GetProperty("definedProcedures")
            .EnumerateArray()
            .Select(p => p.GetProperty("id").GetString())
            .ToList();
        activity2Procedures.Should().Equal("Procedure_1", "Procedure_2");
        design.CollectionSpecs.Single(s => s.Id == "Activity_2").Items.Should().BeEmpty(
            "known gap: USDM definedProcedures without biomedicalConceptIds do not materialize CollectionItems");
        result.Notes.Should().NotContain(
            n => n.Source == "Activity_2",
            "known gap: uncarried definedProcedures currently emit no import note");

        // Gap C: ScheduleTimeline_1 entryCondition and exits are not carried in ProtocolDesign/ExpectedSchedule.
        var mainTimeline = studyDesign.GetProperty("scheduleTimelines")[0];
        mainTimeline.GetProperty("entryCondition").GetString().Should().Be("Potential subject identified");
        mainTimeline.GetProperty("exits").GetArrayLength().Should().Be(1);
    }

    private static Task<UsdmImportResult> ImportFixtureAsync(string? rawJson = null) =>
        UsdmDesignImporter.ImportAsync(
            rawJson ?? UsdmSamples.CdiscExampleJson(),
            (code, _) => Task.FromResult<ConceptRef?>(ConceptFor(code)),
            cancellationToken: TestContext.Current.CancellationToken);

    private static ConceptRef ConceptFor(string code) =>
        new(new ConceptId(Guid.Parse($"00000000-0000-7000-8000-{code[1..].PadLeft(12, '0')}")), 1);

    private sealed record ExpectedEpochExpectation(string Id, string Name, int Order);

    private sealed record ExpectedVisitExpectation(
        string InstanceId,
        string VisitName,
        string EpochId,
        int EpochOrder,
        int StudyDay,
        int WindowBeforeDays,
        int WindowAfterDays,
        ActivityLocation[] Locations,
        string[] AssessmentIds);

    private sealed record ExpectedAssessmentExpectation(
        string ActivityId,
        string Name,
        int ItemCount,
        int[] VisitColumnIndices,
        string[] ItemIds);
}
