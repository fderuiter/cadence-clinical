using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Cadence.Ddf;

/// <summary>
/// Collects deterministic <see cref="UsdmImportNote"/> entries for USDM v4 constructs that
/// <see cref="UsdmDesignReader"/> does not carry into <c>ProtocolDesign</c>.
/// </summary>
internal static class UsdmUncarriedReporter
{
    public static void Collect(JsonElement version, JsonElement design, List<UsdmImportNote> notes)
    {
        notes.Add(new UsdmImportNote("activities", "USDM does not say why data is collected; items have no purpose until an author adds one (K-PROT-3)."));

        foreach (var property in (string[])["indications", "biospecimenRetentions", "notes"])
        {
            if (Usdm.Arr(design, property).Count > 0)
            {
                notes.Add(new UsdmImportNote(property, $"{property} are not carried by the protocol design."));
            }
        }

        if (Usdm.Arr(version, "conditions").Count + Usdm.Arr(design, "conditions").Count > 0)
        {
            notes.Add(new UsdmImportNote("conditions", "conditions and conditional collection rules are not carried by the protocol design."));
        }

        var medicalDeviceCount = Usdm.Arr(version, "medicalDevices").Count + Usdm.Arr(design, "medicalDevices").Count;
        if (medicalDeviceCount > 0)
        {
            notes.Add(new UsdmImportNote("medicalDevices", $"medicalDevices ({medicalDeviceCount}) are not carried by the protocol design."));
        }

        NoteUnsupportedInterventions(version, design, notes);
    }

    private static void NoteUnsupportedInterventions(JsonElement version, JsonElement design, List<UsdmImportNote> notes)
    {
        var all = Usdm.Arr(version, "studyInterventions");
        var used = Usdm.Strs(design, "studyInterventionIds");
        var selected = used.Count == 0
            ? all
            : [.. all.Where(i => used.Contains(Usdm.Id(i), StringComparer.Ordinal))];

        foreach (var intervention in selected)
        {
            var interventionId = Usdm.Id(intervention);
            var source = string.IsNullOrWhiteSpace(interventionId) ? "studyInterventions" : interventionId;

            if (ReadInterventionType(intervention) is { } interventionType && !IsSupportedInterventionType(interventionType))
            {
                notes.Add(new UsdmImportNote(
                    source,
                    $"intervention type classification '{interventionType.Display}' is not carried by the protocol design (the intervention itself is still carried)."));
            }

            foreach (var administration in Usdm.Arr(intervention, "administrations"))
            {
                if (Usdm.Text(administration, "medicalDeviceId") is { } medicalDeviceId)
                {
                    var adminId = Usdm.Id(administration);
                    var adminSource = string.IsNullOrWhiteSpace(adminId) ? source : adminId;
                    notes.Add(new UsdmImportNote(
                        adminSource,
                        $"medicalDeviceId '{medicalDeviceId}' is not carried by the protocol design."));
                }
            }
        }
    }

    private static (string? Code, string Display)? ReadInterventionType(JsonElement intervention)
    {
        if (Usdm.Obj(intervention, "type") is { } typeObject)
        {
            if (Usdm.Code(typeObject) is { } code)
            {
                var normalizedCode = string.IsNullOrWhiteSpace(code.Code) ? null : code.Code.Trim();
                var display = string.IsNullOrWhiteSpace(code.Decode) ? normalizedCode : code.Decode.Trim();
                return !string.IsNullOrWhiteSpace(display) ? (normalizedCode, display) : null;
            }

            var decode = Usdm.Text(typeObject, "decode");
            return decode is not null ? (null, decode.Trim()) : null;
        }

        var rawType = Usdm.Text(intervention, "type");
        return rawType is not null ? (null, rawType.Trim()) : null;
    }

    private static bool IsSupportedInterventionType((string? Code, string Display) interventionType)
    {
        if (!string.IsNullOrWhiteSpace(interventionType.Code))
        {
            return string.Equals(interventionType.Code, "C1909", StringComparison.OrdinalIgnoreCase);
        }

        return string.Equals(interventionType.Display, "Pharmacologic Substance", StringComparison.OrdinalIgnoreCase)
            || string.Equals(interventionType.Display, "Pharmacologic", StringComparison.OrdinalIgnoreCase)
            || string.Equals(interventionType.Display, "Drug", StringComparison.OrdinalIgnoreCase);
    }
}
