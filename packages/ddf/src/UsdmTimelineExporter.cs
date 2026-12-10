using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Design;

namespace Cadence.Ddf;

/// <summary>
/// Exports a canonical <see cref="ProtocolDesign"/> schedule into a lossless CDISC USDM 4.0 JSON timeline payload
/// preserving epochs, encounters, activities, scheduled activity instances, and timing constraints (<c>CORE-FEAT-710</c>).
/// </summary>
public sealed class UsdmTimelineExporter : IUsdmTimelineExporter
{
    /// <summary>Shared stateless exporter instance.</summary>
    public static UsdmTimelineExporter Instance { get; } = new();

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <inheritdoc />
    public string ExportTimelineJson(ProtocolDesign design, string? studyId = null, string? studyName = null) =>
        Export(design, studyId, studyName);

    /// <summary>Serializes <paramref name="design"/> as a USDM 4.0 wrapper JSON document.</summary>
    public static string Export(ProtocolDesign design, string? studyId = null, string? studyName = null)
    {
        ArgumentNullException.ThrowIfNull(design);

        var resolvedStudyId = string.IsNullOrWhiteSpace(studyId) ? "Study_1" : studyId.Trim();
        var resolvedTitle = string.IsNullOrWhiteSpace(design.Title) ? "Untitled Study" : design.Title.Trim();
        var resolvedStudyName = string.IsNullOrWhiteSpace(studyName) ? resolvedTitle : studyName.Trim();

        var orderedEpochs = design.Epochs.OrderBy(e => e.Order).ThenBy(e => e.Id, StringComparer.Ordinal).ToList();
        var epochsArray = new JsonArray();
        for (var i = 0; i < orderedEpochs.Count; i++)
        {
            var epoch = orderedEpochs[i];
            var obj = new JsonObject
            {
                ["id"] = epoch.Id,
                ["name"] = epoch.Name,
                ["instanceType"] = "StudyEpoch",
            };
            if (i > 0)
            {
                obj["previousId"] = orderedEpochs[i - 1].Id;
            }

            if (i + 1 < orderedEpochs.Count)
            {
                obj["nextId"] = orderedEpochs[i + 1].Id;
            }

            epochsArray.Add(obj);
        }

        var encountersArray = new JsonArray();
        var instancesArray = new JsonArray();
        foreach (var planned in design.PlannedActivities)
        {
            var encounterId = $"Encounter_{planned.Id}";
            encountersArray.Add(BuildEncounter(encounterId, planned));

            var actIds = new JsonArray();
            foreach (var specId in planned.CollectionSpecIds)
            {
                actIds.Add(specId);
            }

            instancesArray.Add(new JsonObject
            {
                ["id"] = planned.Id,
                ["name"] = planned.Name,
                ["instanceType"] = "ScheduledActivityInstance",
                ["epochId"] = planned.EpochId,
                ["encounterId"] = encounterId,
                ["activityIds"] = actIds,
            });
        }

        var activitiesArray = new JsonArray();
        foreach (var spec in design.CollectionSpecs)
        {
            activitiesArray.Add(new JsonObject
            {
                ["id"] = spec.Id,
                ["name"] = spec.Name,
                ["instanceType"] = "Activity",
            });
        }

        var timingsArray = BuildTimings(design.PlannedActivities);

        var scheduleTimeline = new JsonObject
        {
            ["id"] = "ScheduleTimeline_1",
            ["name"] = "Main Timeline",
            ["mainTimeline"] = true,
            ["instanceType"] = "ScheduleTimeline",
            ["instances"] = instancesArray,
            ["timings"] = timingsArray,
        };

        var studyDesign = new JsonObject
        {
            ["id"] = "StudyDesign_1",
            ["instanceType"] = "InterventionalStudyDesign",
            ["epochs"] = epochsArray,
            ["encounters"] = encountersArray,
            ["activities"] = activitiesArray,
            ["scheduleTimelines"] = new JsonArray(scheduleTimeline),
        };

        var studyVersion = new JsonObject
        {
            ["id"] = "StudyVersion_1",
            ["instanceType"] = "StudyVersion",
            ["titles"] = new JsonArray(new JsonObject
            {
                ["id"] = "Title_1",
                ["text"] = resolvedTitle,
                ["type"] = new JsonObject
                {
                    ["code"] = "C207616",
                    ["decode"] = "Official Study Title",
                },
            }),
            ["studyDesigns"] = new JsonArray(studyDesign),
        };

        var wrapper = new JsonObject
        {
            ["usdmVersion"] = "4.0.0",
            ["study"] = new JsonObject
            {
                ["id"] = resolvedStudyId,
                ["name"] = resolvedStudyName,
                ["instanceType"] = "Study",
                ["versions"] = new JsonArray(studyVersion),
            },
        };

        return wrapper.ToJsonString(SerializerOptions);
    }

    private static JsonObject BuildEncounter(string encounterId, PlannedActivity planned)
    {
        var envSettings = new JsonArray();
        var contactModes = new JsonArray();

        foreach (var location in planned.Locations)
        {
            switch (location)
            {
                case ActivityLocation.Site:
                    envSettings.Add(CodeObject("C211570", "Clinic"));
                    contactModes.Add(CodeObject("C175574", "In Person"));
                    break;
                case ActivityLocation.Home:
                    envSettings.Add(CodeObject("C18002", "Home"));
                    break;
                case ActivityLocation.Telehealth:
                    contactModes.Add(CodeObject("C171537", "Telephone Call"));
                    break;
                case ActivityLocation.LocalFacility:
                    envSettings.Add(CodeObject("C211571", "Local Facility"));
                    break;
            }
        }

        return new JsonObject
        {
            ["id"] = encounterId,
            ["name"] = planned.Name,
            ["instanceType"] = "Encounter",
            ["environmentalSettings"] = envSettings,
            ["contactModes"] = contactModes,
        };
    }

    private static JsonArray BuildTimings(IReadOnlyList<PlannedActivity> plannedActivities)
    {
        var timings = new JsonArray();
        var timed = plannedActivities.Where(a => a.Timing is not null).ToList();
        if (timed.Count == 0)
        {
            return timings;
        }

        // Prefer the earliest positive-day activity as the fixed anchor so negative pre-study days can be expressed
        // losslessly as "Before" timings relative to the positive anchor.
        var anchor = timed
            .Where(a => a.Timing!.Day > 0)
            .OrderBy(a => a.Timing!.Day)
            .FirstOrDefault() ?? timed[0];
        var anchorDay = ExpectedSchedule.NormalizeStudyDay(anchor.Timing!.Day);
        var timingIndex = 1;

        foreach (var activity in timed)
        {
            var timing = activity.Timing!;
            var day = ExpectedSchedule.NormalizeStudyDay(timing.Day);
            JsonObject obj;

            if (ReferenceEquals(activity, anchor) || (day > 0 && anchorDay < 0))
            {
                obj = new JsonObject
                {
                    ["id"] = $"Timing_{timingIndex++}",
                    ["instanceType"] = "Timing",
                    ["type"] = CodeObject("C201358", "Fixed Reference"),
                    ["value"] = $"P{Math.Abs(day)}D",
                    ["relativeFromScheduledInstanceId"] = activity.Id,
                };
            }
            else if (day < anchorDay)
            {
                // Account for clinical study days skipping day 0 when crossing from positive anchor to negative day.
                var delta = anchorDay > 0 && day < 0 ? anchorDay - day - 1 : anchorDay - day;
                obj = new JsonObject
                {
                    ["id"] = $"Timing_{timingIndex++}",
                    ["instanceType"] = "Timing",
                    ["type"] = CodeObject("C201356", "Before"),
                    ["value"] = $"P{delta}D",
                    ["relativeFromScheduledInstanceId"] = activity.Id,
                    ["relativeToScheduledInstanceId"] = anchor.Id,
                };
            }
            else
            {
                var delta = anchorDay < 0 && day > 0 ? day - anchorDay - 1 : day - anchorDay;
                obj = new JsonObject
                {
                    ["id"] = $"Timing_{timingIndex++}",
                    ["instanceType"] = "Timing",
                    ["type"] = CodeObject("C201357", "After"),
                    ["value"] = $"P{delta}D",
                    ["relativeFromScheduledInstanceId"] = activity.Id,
                    ["relativeToScheduledInstanceId"] = anchor.Id,
                };
            }

            if (timing.WindowBefore > 0)
            {
                obj["windowLower"] = $"P{timing.WindowBefore}D";
            }

            if (timing.WindowAfter > 0)
            {
                obj["windowUpper"] = $"P{timing.WindowAfter}D";
            }

            timings.Add(obj);
        }

        return timings;
    }

    private static JsonObject CodeObject(string code, string decode) =>
        new()
        {
            ["code"] = code,
            ["decode"] = decode,
        };
}
