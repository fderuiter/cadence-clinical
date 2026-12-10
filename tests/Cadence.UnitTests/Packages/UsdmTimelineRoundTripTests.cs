using System;
using System.Linq;
using System.Threading.Tasks;

using Cadence.Ddf;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Protocol.Design;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Packages;

/// <summary>
/// Unit verification for <c>CORE-FEAT-710</c>: lossless USDM 4.0 timeline export and round-trip import, plus structured
/// findings on unresolved epoch, encounter, activity, and timing anchor references.
/// </summary>
[Trait("Category", "Unit")]
public sealed class UsdmTimelineRoundTripTests
{
    [Fact(DisplayName = "UsdmTimelineExporter_RoundTripsScheduleRelationshipsAndTimingWindowsLosslessly")]
    public async Task RoundTripsScheduleRelationshipsAndTimingWindowsLosslessly()
    {
        var original = new ProtocolDesign
        {
            Title = "Phase 2 Timeline Study",
            Epochs =
            [
                new Epoch("EP_SCR", "Screening", 1),
                new Epoch("EP_TRT", "Treatment", 2),
                new Epoch("EP_FUP", "Follow-up", 3),
            ],
            PlannedActivities =
            [
                new PlannedActivity("V_SCR", "Screening", "EP_SCR", [ActivityLocation.Site], [], new ActivityTiming(-14, 3, 0)),
                new PlannedActivity("V_D1", "Day 1 Baseline", "EP_TRT", [ActivityLocation.Site], [], new ActivityTiming(1, 0, 0)),
                new PlannedActivity("V_W2", "Week 2", "EP_TRT", [ActivityLocation.Site], [], new ActivityTiming(15, 2, 2)),
                new PlannedActivity("V_EOS", "End of Study", "EP_FUP", [ActivityLocation.Site], [], new ActivityTiming(29, 3, 5)),
            ],
        };

        var exporter = new UsdmTimelineExporter();
        var exportedJson = exporter.ExportTimelineJson(original, studyId: "STUDY-RT-1", studyName: "RT-001");

        var imported = await UsdmDesignImporter.ImportAsync(
            exportedJson,
            static (_, _) => Task.FromResult<ConceptRef?>(null),
            cancellationToken: TestContext.Current.CancellationToken);

        imported.Problems.Should().BeEmpty();
        imported.Design.Should().NotBeNull();
        imported.Design!.Epochs.Should().HaveCount(3);
        imported.Design.Epochs.Select(e => e.Name).Should().ContainInOrder("Screening", "Treatment", "Follow-up");

        imported.Design.PlannedActivities.Should().HaveCount(4);
        imported.Design.PlannedActivities.Select(a => a.Name).Should().ContainInOrder("Screening", "Day 1 Baseline", "Week 2", "End of Study");
        imported.Design.PlannedActivities.Select(a => a.Timing!.Day).Should().ContainInOrder(-14, 1, 15, 29);
        imported.Design.PlannedActivities[0].Timing!.WindowBefore.Should().Be(3);
        imported.Design.PlannedActivities[0].Timing!.WindowAfter.Should().Be(0);
        imported.Design.PlannedActivities[2].Timing!.WindowBefore.Should().Be(2);
        imported.Design.PlannedActivities[2].Timing!.WindowAfter.Should().Be(2);
        imported.Design.PlannedActivities[3].Timing!.WindowBefore.Should().Be(3);
        imported.Design.PlannedActivities[3].Timing!.WindowAfter.Should().Be(5);
    }

    [Fact(DisplayName = "UsdmDesignImporter_EmitsStructuredFindings_ForUnresolvedEpochEncounterActivityAndTimingAnchor")]
    public async Task EmitsStructuredFindingsForUnresolvedRelationships()
    {
        const string brokenUsdm = """
            {
              "usdmVersion": "4.0.0",
              "study": {
                "id": "Study_Broken",
                "name": "BROKEN-001",
                "versions": [
                  {
                    "id": "StudyVersion_1",
                    "studyDesigns": [
                      {
                        "id": "StudyDesign_1",
                        "epochs": [{ "id": "Epoch_1", "name": "Screening" }],
                        "encounters": [{ "id": "Encounter_1", "name": "Visit 1" }],
                        "activities": [{ "id": "Activity_1", "name": "Vitals" }],
                        "scheduleTimelines": [
                          {
                            "id": "Timeline_1",
                            "mainTimeline": true,
                            "instances": [
                              {
                                "id": "SAI_1",
                                "instanceType": "ScheduledActivityInstance",
                                "name": "Broken Visit",
                                "epochId": "Epoch_UNKNOWN",
                                "encounterId": "Encounter_UNKNOWN",
                                "activityIds": ["Activity_UNKNOWN"]
                              }
                            ],
                            "timings": [
                              {
                                "id": "Timing_1",
                                "relativeFromScheduledInstanceId": "SAI_1",
                                "relativeToScheduledInstanceId": "SAI_UNKNOWN",
                                "value": "P7D"
                              }
                            ]
                          }
                        ]
                      }
                    ]
                  }
                ]
              }
            }
            """;

        var result = await UsdmDesignImporter.ImportAsync(
            brokenUsdm,
            static (_, _) => Task.FromResult<ConceptRef?>(null),
            cancellationToken: TestContext.Current.CancellationToken);

        result.Problems.Should().Contain(p => p.Contains("Epoch_UNKNOWN", StringComparison.Ordinal));
        result.Problems.Should().Contain(p => p.Contains("Encounter_UNKNOWN", StringComparison.Ordinal));
        result.Problems.Should().Contain(p => p.Contains("Activity_UNKNOWN", StringComparison.Ordinal));
        result.Problems.Should().Contain(p => p.Contains("SAI_UNKNOWN", StringComparison.Ordinal));
    }
}
