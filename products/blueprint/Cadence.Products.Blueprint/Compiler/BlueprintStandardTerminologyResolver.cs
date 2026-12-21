using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Knowledge;

namespace Cadence.Products.Blueprint.Compiler;

/// <summary>
/// Pure helper methods for recognizing standard terminologies, normalizing codelist entries, matching entries against
/// Core Kernel <see cref="IConceptRegistry"/>, and computing deterministic content-addressed identifiers.
/// </summary>
internal static class BlueprintStandardTerminologyResolver
{
    private static readonly string[] CdiscCtFallbackUris =
    [
        KnownCodeSystems.NciThesaurus,
        KnownCodeSystems.SdtmCt,
        KnownCodeSystems.CdashCt,
        KnownCodeSystems.ProtocolCt,
    ];

    private static readonly Dictionary<string, string> StandardNameAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["NCI Thesaurus"] = KnownCodeSystems.NciThesaurus,
        ["NCIt"] = KnownCodeSystems.NciThesaurus,
        ["LOINC"] = KnownCodeSystems.Loinc,
        ["UCUM"] = KnownCodeSystems.Ucum,
        ["SNOMED"] = KnownCodeSystems.SnomedCt,
        ["SNOMED CT"] = KnownCodeSystems.SnomedCt,
        ["SNOMED-CT"] = KnownCodeSystems.SnomedCt,
        ["SNOMEDCT"] = KnownCodeSystems.SnomedCt,
        ["RxNorm"] = KnownCodeSystems.RxNorm,
        ["ICD-10"] = KnownCodeSystems.Icd10,
        ["ICD10"] = KnownCodeSystems.Icd10,
        ["ICD-11"] = KnownCodeSystems.Icd11,
        ["ICD11"] = KnownCodeSystems.Icd11,
        ["MedDRA"] = KnownCodeSystems.MedDra,
        ["WHODrug"] = KnownCodeSystems.WhoDrug,
        ["WHO Drug"] = KnownCodeSystems.WhoDrug,
        [KnownCodeSystems.NciThesaurus] = KnownCodeSystems.NciThesaurus,
        [KnownCodeSystems.Loinc] = KnownCodeSystems.Loinc,
        [KnownCodeSystems.Ucum] = KnownCodeSystems.Ucum,
        [KnownCodeSystems.SnomedCt] = KnownCodeSystems.SnomedCt,
        [KnownCodeSystems.RxNorm] = KnownCodeSystems.RxNorm,
        [KnownCodeSystems.Icd10] = KnownCodeSystems.Icd10,
        [KnownCodeSystems.Icd11] = KnownCodeSystems.Icd11,
        [KnownCodeSystems.MedDra] = KnownCodeSystems.MedDra,
        [KnownCodeSystems.WhoDrug] = KnownCodeSystems.WhoDrug,
    };

    /// <summary>
    /// Recognizes standard terminologies explicitly (CDISC CT forms and <see cref="KnownCodeSystems"/>) without
    /// misclassifying arbitrary sponsor-local <c>http(s)</c> URIs as standard.
    /// </summary>
    internal static bool TryResolveStandardTerminologyUris(string? rawCodeSystem, out IReadOnlyList<string> candidateUris)
    {
        if (string.IsNullOrWhiteSpace(rawCodeSystem))
        {
            candidateUris = [];
            return false;
        }

        string trimmed = rawCodeSystem.Trim();
        if (string.Equals(trimmed, "http://www.cdisc.org", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "https://www.cdisc.org", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "CDISC", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "CDISC CT", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "CDISC-CT", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "NCI", StringComparison.OrdinalIgnoreCase))
        {
            candidateUris = CdiscCtFallbackUris;
            return true;
        }

        if (StandardNameAliases.TryGetValue(trimmed, out string? aliasedUri))
        {
            candidateUris = [aliasedUri];
            return true;
        }

        // KnownCodeSystems.UriFor accepts any absolute http(s) URI, so only treat it as standard when
        // KnownCodeSystems.RequiredLicence explicitly recognizes the canonical URI (KnownCodeSystems or CDISC CT package).
        if (KnownCodeSystems.UriFor(trimmed) is { } canonical
            && KnownCodeSystems.RequiredLicence(canonical) is not null)
        {
            candidateUris = [canonical];
            return true;
        }

        // Also match CDISC CT package names case-insensitively (e.g. "SDTMCT" or mixed-case package prefix).
        string lowered = trimmed.ToLowerInvariant();
        if (KnownCodeSystems.UriFor(lowered) is { } lowerCanonical
            && KnownCodeSystems.TryGetCdiscCtPackage(lowerCanonical, out _))
        {
            candidateUris = [lowerCanonical];
            return true;
        }

        candidateUris = [];
        return false;
    }

    internal static async ValueTask<(bool Matched, string? MismatchDetail)> EntriesMatchByLookupAsync(
        IConceptRegistry conceptRegistry,
        TenantId tenant,
        CodeSystemVersionId versionId,
        IReadOnlyList<CodeSystemEntryData> candidateEntries,
        CancellationToken cancellationToken)
    {
        foreach (CodeSystemEntryData candidate in candidateEntries)
        {
            IReadOnlyList<CodeSystemEntryView> found = await conceptRegistry
                .LookupAsync(tenant, new Coding(versionId, candidate.Code), cancellationToken)
                .ConfigureAwait(false);
            if (found.Count == 0)
            {
                return (false, $"code '{candidate.Code}' is not present in the registered code-system version.");
            }

            bool exactMatch = found.Any(existing =>
                string.Equals(existing.Display, candidate.Display, StringComparison.Ordinal)
                && (candidate.SubmissionValue is null
                    || string.Equals(existing.SubmissionValue, candidate.SubmissionValue, StringComparison.Ordinal)));
            if (!exactMatch)
            {
                CodeSystemEntryView first = found[0];
                return (false, $"code '{candidate.Code}' display '{candidate.Display}' conflicts with registered display '{first.Display}'.");
            }
        }

        return (true, null);
    }

    internal static bool EntriesMatch(
        IReadOnlyList<CodeSystemEntryView> existingGroup,
        IReadOnlyList<CodeSystemEntryData> candidateEntries,
        out string? mismatchDetail)
    {
        var existingByCode = existingGroup.ToDictionary(static e => e.Code, StringComparer.Ordinal);
        if (existingByCode.Count != candidateEntries.Count)
        {
            mismatchDetail = $"registered codelist has {existingByCode.Count} entries, protocol supplied {candidateEntries.Count}.";
            return false;
        }

        foreach (CodeSystemEntryData candidate in candidateEntries)
        {
            if (!existingByCode.TryGetValue(candidate.Code, out CodeSystemEntryView? existing))
            {
                mismatchDetail = $"code '{candidate.Code}' is not present in the registered codelist.";
                return false;
            }

            if (!string.Equals(existing.Display, candidate.Display, StringComparison.Ordinal))
            {
                mismatchDetail = $"code '{candidate.Code}' display '{candidate.Display}' conflicts with registered display '{existing.Display}'.";
                return false;
            }

            if (candidate.SubmissionValue is not null
                && !string.Equals(existing.SubmissionValue, candidate.SubmissionValue, StringComparison.Ordinal))
            {
                mismatchDetail = $"code '{candidate.Code}' submission value '{candidate.SubmissionValue}' conflicts with registered '{existing.SubmissionValue ?? "(none)"}'.";
                return false;
            }
        }

        mismatchDetail = null;
        return true;
    }

    internal static string? BoundTerminologyToken(string? rawToken)
    {
        if (string.IsNullOrWhiteSpace(rawToken))
        {
            return null;
        }

        string trimmed = rawToken.Trim();
        if (trimmed.Length <= 64)
        {
            return trimmed;
        }

        string suffix = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(trimmed)))[..8];
        return $"{trimmed[..55]}-{suffix}";
    }

    internal static List<CodeSystemEntryData> NormalizeTerminologyEntries(
        IReadOnlyList<CodeSystemEntryData>? rawEntries,
        string? defaultGroup,
        out string? conflictError)
    {
        conflictError = null;
        if (rawEntries is null || rawEntries.Count == 0)
        {
            return [];
        }

        var normalized = new List<CodeSystemEntryData>(rawEntries.Count);
        var seen = new Dictionary<(string? Group, string Code), CodeSystemEntryData>();
        foreach (CodeSystemEntryData entry in rawEntries)
        {
            if (entry is null || string.IsNullOrWhiteSpace(entry.Code))
            {
                continue;
            }

            string rawCode = entry.Code.Trim();
            string boundedCode = BoundTerminologyToken(rawCode)!;
            string? group = BoundTerminologyToken(entry.GroupCode) ?? defaultGroup;

            string display = string.IsNullOrWhiteSpace(entry.Display) ? rawCode : entry.Display.Trim();
            if (display.Length > 1000)
            {
                display = display[..1000];
            }

            string? submission = null;
            if (!string.IsNullOrWhiteSpace(entry.SubmissionValue))
            {
                submission = entry.SubmissionValue.Trim();
            }
            else if (!string.Equals(boundedCode, rawCode, StringComparison.Ordinal))
            {
                submission = rawCode;
            }

            if (submission is { Length: > 255 })
            {
                submission = submission[..255];
            }

            string? definition = string.IsNullOrWhiteSpace(entry.Definition) ? null : entry.Definition.Trim();
            var candidate = new CodeSystemEntryData(
                boundedCode,
                display,
                GroupCode: group,
                SubmissionValue: submission,
                Definition: definition,
                Synonyms: entry.Synonyms);

            if (seen.TryGetValue((group, boundedCode), out CodeSystemEntryData? prior))
            {
                if (!string.Equals(prior.Display, candidate.Display, StringComparison.Ordinal)
                    || !string.Equals(prior.SubmissionValue, candidate.SubmissionValue, StringComparison.Ordinal)
                    || !string.Equals(prior.Definition, candidate.Definition, StringComparison.Ordinal))
                {
                    conflictError = $"Conflicting duplicate code '{boundedCode}' in codelist '{group ?? "(none)"}': '{prior.Display}' vs '{candidate.Display}'.";
                    return [];
                }

                continue;
            }

            seen[(group, boundedCode)] = candidate;
            normalized.Add(candidate);
        }

        return normalized;
    }

    internal static byte[] SerializeTerminologyEntries(IReadOnlyList<CodeSystemEntryData> entries)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartArray();
            foreach (CodeSystemEntryData entry in entries)
            {
                writer.WriteStartObject();
                writer.WriteString("code", entry.Code);
                writer.WriteString("display", entry.Display);
                if (entry.GroupCode is not null)
                {
                    writer.WriteString("group", entry.GroupCode);
                }

                if (entry.SubmissionValue is not null)
                {
                    writer.WriteString("submissionValue", entry.SubmissionValue);
                }

                if (entry.Definition is not null)
                {
                    writer.WriteString("definition", entry.Definition);
                }

                writer.WriteEndObject();
            }

            writer.WriteEndArray();
        }

        return stream.ToArray();
    }

    internal static string SanitizeVersionPrefix(string raw)
    {
        var sb = new StringBuilder();
        foreach (char ch in raw)
        {
            if (char.IsAsciiLetterOrDigit(ch) || ch is '.' or '_' or '-')
            {
                sb.Append(ch);
            }
            else if (sb.Length > 0 && sb[^1] != '-')
            {
                sb.Append('-');
            }

            if (sb.Length >= 32)
            {
                break;
            }
        }

        string prefix = sb.ToString().Trim('-', '.', '_');
        return string.IsNullOrEmpty(prefix) ? "codelist" : prefix;
    }

    internal static Guid DeriveDeterministicGuid(Guid tenantId, string scope, string key)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{tenantId:D}|{scope}|{key}"));
        Span<byte> bytes = stackalloc byte[16];
        hash.AsSpan(0, 16).CopyTo(bytes);
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x50);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return new Guid(bytes);
    }
}
