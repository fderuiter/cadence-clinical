using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Application.Execution;
using Cadence.Kernel.Application.Simulation;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.Protocol.Import;
using Cadence.Kernel.References;
using Cadence.Kernel.Standards;
using Cadence.Kernel.Time;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Cadence.Kernel.Api;

public static partial class KernelStudyImportEndpoints
{
    private static IReadOnlyList<string> CandidateCodeSystemUris(string rawCodeSystem)
    {
        var trimmed = rawCodeSystem.Trim();
        var candidates = new List<string>();
        if (KnownCodeSystems.UriFor(trimmed) is { } canonical)
        {
            candidates.Add(canonical);
        }

        if (!candidates.Contains(trimmed, StringComparer.Ordinal))
        {
            candidates.Add(trimmed);
        }

        if (string.Equals(trimmed, "http://www.cdisc.org", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "https://www.cdisc.org", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "NCI", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "CDISC", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var fallback in (string[])[KnownCodeSystems.NciThesaurus, KnownCodeSystems.SdtmCt, KnownCodeSystems.CdashCt, KnownCodeSystems.ProtocolCt])
            {
                if (!candidates.Contains(fallback, StringComparer.Ordinal))
                {
                    candidates.Add(fallback);
                }
            }
        }

        return candidates;
    }

    private static LicenseClass InferLicenceClass(string? rawCodeSystem)
    {
        if (string.IsNullOrWhiteSpace(rawCodeSystem))
        {
            return LicenseClass.Open;
        }

        var trimmed = rawCodeSystem.Trim();
        if (KnownCodeSystems.UriFor(trimmed) is { } canonical && KnownCodeSystems.RequiredLicence(canonical) is { } knownLicence)
        {
            return knownLicence;
        }

        if (trimmed.Contains("snomed", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("meddra", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("whodrug", StringComparison.OrdinalIgnoreCase))
        {
            return LicenseClass.Licensed;
        }

        if (trimmed.Contains("loinc", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("rxnorm", StringComparison.OrdinalIgnoreCase))
        {
            return LicenseClass.AcceptedTerms;
        }

        return LicenseClass.Open;
    }

    private static string? BoundTerminologyToken(string? rawToken)
    {
        if (string.IsNullOrWhiteSpace(rawToken))
        {
            return null;
        }

        var trimmed = rawToken.Trim();
        if (trimmed.Length <= 64)
        {
            return trimmed;
        }

        var suffix = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(trimmed)))[..8];
        return $"{trimmed[..55]}-{suffix}";
    }

    private static List<CodeSystemEntryData> NormalizeTerminologyEntries(
        IReadOnlyList<CodeSystemEntryData>? rawEntries,
        string? defaultGroup)
    {
        if (rawEntries is null || rawEntries.Count == 0)
        {
            return [];
        }

        var normalized = new List<CodeSystemEntryData>(rawEntries.Count);
        var seen = new HashSet<(string? Group, string Code)>();
        foreach (var entry in rawEntries)
        {
            if (entry is null || string.IsNullOrWhiteSpace(entry.Code))
            {
                continue;
            }

            var rawCode = entry.Code.Trim();
            var boundedCode = BoundTerminologyToken(rawCode)!;
            var group = BoundTerminologyToken(entry.GroupCode) ?? defaultGroup;
            if (!seen.Add((group, boundedCode)))
            {
                continue;
            }

            var display = string.IsNullOrWhiteSpace(entry.Display) ? rawCode : entry.Display.Trim();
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

            normalized.Add(new CodeSystemEntryData(
                boundedCode,
                display,
                GroupCode: group,
                SubmissionValue: submission,
                Definition: string.IsNullOrWhiteSpace(entry.Definition) ? null : entry.Definition.Trim(),
                Synonyms: entry.Synonyms));
        }

        return normalized;
    }

    private static byte[] SerializeTerminologyEntries(IReadOnlyList<CodeSystemEntryData> entries)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartArray();
            foreach (var entry in entries)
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

    private static string SanitizeVersionPrefix(string raw)
    {
        var sb = new StringBuilder();
        foreach (var ch in raw)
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

        var prefix = sb.ToString().Trim('-', '.', '_');
        return string.IsNullOrEmpty(prefix) ? "codelist" : prefix;
    }

}
