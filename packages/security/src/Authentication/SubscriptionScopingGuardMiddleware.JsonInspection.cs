using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Cadence.Security.Authentication;

public sealed partial class SubscriptionScopingGuardMiddleware
{
    private const int MaxEmbeddedJsonDepth = 8;

    private static string? InspectJsonElement(
        JsonElement element,
        TenantScopingCaps scoping,
        string? parentPropertyName,
        int embeddedDepth)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                {
                    string? violation = InspectJsonObjectProperties(element, scoping);
                    if (violation is not null)
                    {
                        return violation;
                    }

                    foreach (JsonProperty prop in element.EnumerateObject())
                    {
                        violation = InspectJsonElement(prop.Value, scoping, prop.Name, embeddedDepth);
                        if (violation is not null)
                        {
                            return violation;
                        }
                    }

                    return null;
                }

            case JsonValueKind.Array:
                {
                    foreach (JsonElement item in element.EnumerateArray())
                    {
                        string? violation = InspectJsonElement(item, scoping, parentPropertyName: null, embeddedDepth);
                        if (violation is not null)
                        {
                            return violation;
                        }
                    }

                    return null;
                }

            case JsonValueKind.String:
                return InspectEmbeddedJsonString(element, scoping, parentPropertyName, embeddedDepth);

            default:
                return null;
        }
    }

    private static string? InspectEmbeddedJsonString(
        JsonElement element,
        TenantScopingCaps scoping,
        string? parentPropertyName,
        int embeddedDepth)
    {
        if (element.GetString() is not { } raw || string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        bool isExplicitJsonCarrier = IsExplicitJsonCarrierProperty(parentPropertyName);
        ReadOnlySpan<char> trimmed = raw.AsSpan().Trim();
        bool looksLikeJsonPayload = trimmed.Length >= 2
            && ((trimmed[0] == '{' && trimmed[^1] == '}')
                || (trimmed[0] == '[' && trimmed[^1] == ']')
                || (trimmed[0] == '"' && trimmed[^1] == '"' && (trimmed.Contains('{') || trimmed.Contains('['))));

        if (!isExplicitJsonCarrier && !looksLikeJsonPayload)
        {
            return null;
        }

        try
        {
            using var embeddedDoc = JsonDocument.Parse(raw, InspectionJsonOptions);
            if (embeddedDoc.RootElement.ValueKind is JsonValueKind.Object or JsonValueKind.Array or JsonValueKind.String)
            {
                if (embeddedDepth >= MaxEmbeddedJsonDepth)
                {
                    return "Embedded JSON payload exceeds maximum nesting depth for workspace subscription scoping inspection.";
                }

                return InspectJsonElement(embeddedDoc.RootElement, scoping, parentPropertyName: null, embeddedDepth + 1);
            }

            return null;
        }
        catch (JsonException ex)
        {
            if (isExplicitJsonCarrier || ex.Message.Contains("depth", StringComparison.OrdinalIgnoreCase))
            {
                return "Embedded JSON payload is malformed or exceeds maximum nesting depth and cannot be verified against workspace subscription scoping caps.";
            }

            return null;
        }
    }

    private static bool IsExplicitJsonCarrierProperty(string? propertyName) =>
        propertyName is not null
        && (string.Equals(propertyName, "usdmJson", StringComparison.OrdinalIgnoreCase)
            || string.Equals(propertyName, "usdm_json", StringComparison.OrdinalIgnoreCase)
            || string.Equals(propertyName, "rawUsdmJson", StringComparison.OrdinalIgnoreCase)
            || string.Equals(propertyName, "raw_usdm_json", StringComparison.OrdinalIgnoreCase)
            || string.Equals(propertyName, "protocolJson", StringComparison.OrdinalIgnoreCase)
            || string.Equals(propertyName, "protocol_json", StringComparison.OrdinalIgnoreCase)
            || string.Equals(propertyName, "designJson", StringComparison.OrdinalIgnoreCase)
            || string.Equals(propertyName, "design_json", StringComparison.OrdinalIgnoreCase));

    private static string? InspectJsonObjectProperties(JsonElement obj, TenantScopingCaps scoping)
    {
        if (scoping.Countries.Count > 0)
        {
            string? countryViolation = InspectCountryProperties(obj, scoping.Countries);
            if (countryViolation is not null)
            {
                return countryViolation;
            }
        }

        if (!string.IsNullOrWhiteSpace(scoping.StudyPhase))
        {
            string? phaseViolation = InspectStudyPhaseProperties(obj, scoping.StudyPhase);
            if (phaseViolation is not null)
            {
                return phaseViolation;
            }
        }

        if ((TryGetPositiveInt(obj, "study_duration_months", out int duration)
                || TryGetPositiveInt(obj, "studyDurationMonths", out duration)
                || TryGetPositiveInt(obj, "planned_duration_months", out duration)
                || TryGetPositiveInt(obj, "plannedDurationMonths", out duration))
            && duration > scoping.StudyDurationMonths)
        {
            return $"Study duration ({duration} months) exceeds the workspace subscription's contracted cap ({scoping.StudyDurationMonths} months).";
        }

        if ((TryGetPositiveInt(obj, "planned_sites", out int sites)
                || TryGetPositiveInt(obj, "plannedSites", out sites)
                || TryGetPositiveInt(obj, "target_site_count", out sites)
                || TryGetPositiveInt(obj, "targetSiteCount", out sites)
                || TryGetPositiveInt(obj, "site_count", out sites)
                || TryGetPositiveInt(obj, "siteCount", out sites))
            && sites > scoping.SiteCount)
        {
            return $"Planned site count ({sites}) exceeds the workspace subscription's contracted cap ({scoping.SiteCount}).";
        }

        if ((TryGetPositiveInt(obj, "planned_enrollment", out int participants)
                || TryGetPositiveInt(obj, "plannedEnrollment", out participants)
                || TryGetPositiveInt(obj, "target_enrollment", out participants)
                || TryGetPositiveInt(obj, "targetEnrollment", out participants)
                || TryGetPositiveInt(obj, "participant_count", out participants)
                || TryGetPositiveInt(obj, "participantCount", out participants))
            && participants > scoping.ParticipantCount)
        {
            return $"Planned participant count ({participants}) exceeds the workspace subscription's contracted cap ({scoping.ParticipantCount}).";
        }

        if ((TryGetPositiveInt(obj, "active_study_count", out int activeStudies)
                || TryGetPositiveInt(obj, "activeStudyCount", out activeStudies))
            && activeStudies > scoping.ActiveStudyCount)
        {
            return $"Active study count ({activeStudies}) exceeds the workspace subscription's contracted cap ({scoping.ActiveStudyCount}).";
        }

        return null;
    }

    private static string? InspectCountryProperties(JsonElement obj, IReadOnlyList<string> allowedCountries)
    {
        ReadOnlySpan<string> countryKeys = ["country", "country_code", "countryCode", "iso_country_code", "isoCountryCode"];
        foreach (string key in countryKeys)
        {
            if (!obj.TryGetProperty(key, out JsonElement prop))
            {
                continue;
            }

            if (prop.ValueKind == JsonValueKind.String
                && prop.GetString() is { } rawCountry
                && !string.IsNullOrWhiteSpace(rawCountry))
            {
                string trimmed = rawCountry.Trim();
                if (!IsContractedCountry(trimmed, allowedCountries))
                {
                    return FormatCountryViolation(trimmed, allowedCountries);
                }
            }
            else if (prop.ValueKind == JsonValueKind.Object
                && TryExtractUsdmCodeCandidates(prop, out List<string> candidates)
                && !candidates.Any(c => IsContractedCountry(c, allowedCountries)))
            {
                return FormatCountryViolation(candidates[0], allowedCountries);
            }
        }

        if (obj.TryGetProperty("countries", out JsonElement countriesEl) && countriesEl.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in countriesEl.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String
                    && item.GetString() is { } entry
                    && !string.IsNullOrWhiteSpace(entry)
                    && !IsContractedCountry(entry.Trim(), allowedCountries))
                {
                    return FormatCountryViolation(entry.Trim(), allowedCountries);
                }

                if (item.ValueKind == JsonValueKind.Object
                    && TryExtractUsdmCodeCandidates(item, out List<string> candidates)
                    && !candidates.Any(c => IsContractedCountry(c, allowedCountries)))
                {
                    return FormatCountryViolation(candidates[0], allowedCountries);
                }
            }
        }

        return null;
    }

    private static string? InspectStudyPhaseProperties(JsonElement obj, string contractedPhase)
    {
        ReadOnlySpan<string> phaseKeys = ["study_phase", "studyPhase", "phase"];
        foreach (string key in phaseKeys)
        {
            if (!obj.TryGetProperty(key, out JsonElement prop))
            {
                continue;
            }

            if (prop.ValueKind == JsonValueKind.String
                && prop.GetString() is { } rawPhase
                && !string.IsNullOrWhiteSpace(rawPhase))
            {
                string trimmed = rawPhase.Trim();
                if (!string.Equals(trimmed, contractedPhase, StringComparison.OrdinalIgnoreCase))
                {
                    return $"Study phase '{trimmed}' does not match the workspace subscription's contracted phase ('{contractedPhase}').";
                }
            }
            else if (prop.ValueKind == JsonValueKind.Object
                && !string.Equals(key, "phase", StringComparison.Ordinal)
                && TryExtractUsdmCodeCandidates(prop, out List<string> candidates)
                && !candidates.Any(c => string.Equals(c, contractedPhase, StringComparison.OrdinalIgnoreCase)))
            {
                return $"Study phase '{candidates[0]}' does not match the workspace subscription's contracted phase ('{contractedPhase}').";
            }
        }

        return null;
    }

    private static bool TryExtractUsdmCodeCandidates(JsonElement codeOrAliasObj, out List<string> candidates)
    {
        candidates = [];
        if (codeOrAliasObj.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        if (codeOrAliasObj.TryGetProperty("standardCode", out JsonElement stdCode) && stdCode.ValueKind == JsonValueKind.Object)
        {
            AppendCodeAndDecode(stdCode, candidates);
        }

        AppendCodeAndDecode(codeOrAliasObj, candidates);
        return candidates.Count > 0;
    }

    private static void AppendCodeAndDecode(JsonElement codeObj, List<string> candidates)
    {
        if (TryGetNonBlankString(codeObj, "decode", out string? decode) && !candidates.Contains(decode!, StringComparer.OrdinalIgnoreCase))
        {
            candidates.Add(decode!);
        }

        if (TryGetNonBlankString(codeObj, "code", out string? code) && !candidates.Contains(code!, StringComparer.OrdinalIgnoreCase))
        {
            candidates.Add(code!);
        }
    }

    private static string FormatCountryViolation(string candidate, IReadOnlyList<string> allowedCountries) =>
        $"Country '{candidate}' is outside the workspace subscription's contracted countries ({string.Join(", ", allowedCountries)}).";

    private static bool IsContractedCountry(string candidate, IReadOnlyList<string> allowed) =>
        allowed.Any(c => string.Equals(c, candidate, StringComparison.OrdinalIgnoreCase));

    private static bool TryGetNonBlankString(JsonElement obj, string propertyName, out string? value)
    {
        if (obj.TryGetProperty(propertyName, out JsonElement prop)
            && prop.ValueKind == JsonValueKind.String
            && prop.GetString() is { } raw
            && !string.IsNullOrWhiteSpace(raw))
        {
            value = raw.Trim();
            return true;
        }

        value = null;
        return false;
    }

    private static bool TryGetPositiveInt(JsonElement obj, string propertyName, out int value)
    {
        if (obj.TryGetProperty(propertyName, out JsonElement prop)
            && prop.ValueKind == JsonValueKind.Number
            && prop.TryGetInt32(out int parsed)
            && parsed > 0)
        {
            value = parsed;
            return true;
        }

        value = 0;
        return false;
    }
}
