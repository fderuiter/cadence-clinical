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

using Cadence.Kernel;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.Protocol.Import;

namespace Cadence.Products.Blueprint.Compiler;

/// <summary>Serialized entry metadata for a Blueprint-staged code-system version.</summary>
internal sealed record BlueprintStagedTerminologyEntryDescriptor(
    string Code,
    string Display,
    string? GroupCode,
    string? SubmissionValue,
    string? Definition,
    IReadOnlyList<string>? Synonyms);

/// <summary>Serialized package provenance metadata for a Blueprint-staged code-system version.</summary>
internal sealed record BlueprintStagedTerminologyPackageDescriptor(
    string Sha256,
    string FileName,
    string SourceUri,
    long ByteLength,
    string Format);

/// <summary>
/// Persisted descriptor for a tenant-scoped <c>CodeSystem</c> and immutable <c>CodeSystemVersion</c> staged during
/// Blueprint compilation for authoritative registration in Core Kernel during promotion.
/// </summary>
internal sealed record BlueprintStagedCodeSystemVersionDescriptor(
    Guid CodeSystemVersionId,
    Guid CodeSystemId,
    string SystemUri,
    string SystemName,
    string Publisher,
    string License,
    string VersionLabel,
    DateOnly ReleasedOn,
    BlueprintStagedTerminologyPackageDescriptor Package,
    IReadOnlyList<BlueprintStagedTerminologyEntryDescriptor> Entries);

/// <summary>
/// Per-compilation terminology resolution session that resolves existing tenant <c>CodeSystemVersion</c>s via
/// <see cref="IConceptRegistry"/>, detects conflicting definitions fail-closed, and stages new content-addressed
/// codelist versions for authoritative registration during Blueprint promotion.
/// </summary>
internal sealed class BlueprintTerminologyResolutionSession(TenantId tenant, IConceptRegistry? conceptRegistry)
{
    private const string DefaultSystemName = "Protocol Imported Codelists";
    private const string DefaultPublisher = "Cadence Blueprint Compiler";
    private const string CodelistPackageFormat = "application/vnd.cadence.codelist+json";

    private readonly TenantId _tenant = tenant;
    private readonly IConceptRegistry? _conceptRegistry = conceptRegistry;
    private readonly Dictionary<string, ProtocolTerminologyResolution> _resolvedByKey = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _logicalDigestByKey = new(StringComparer.Ordinal);
    private readonly Dictionary<Guid, BlueprintStagedCodeSystemVersionDescriptor> _stagedVersions = [];

    private readonly List<string> _conflictMessages = [];

    /// <summary>True when one or more conflicting terminology definitions were detected during compilation.</summary>
    public bool HasConflicts => _conflictMessages.Count > 0;

    /// <summary>Recorded conflict diagnostics detected during compilation.</summary>
    public IReadOnlyList<string> ConflictMessages => _conflictMessages;

    /// <summary>Deterministically ordered list of staged code-system versions requiring Core Kernel registration on promotion.</summary>
    public IReadOnlyList<BlueprintStagedCodeSystemVersionDescriptor> GetOrderedStagedVersions() =>
        [.. _stagedVersions.Values.OrderBy(static v => v.CodeSystemVersionId)];

    /// <summary>Resolves an existing tenant code-system version or stages a new content-addressed codelist version.</summary>
    public async ValueTask<ProtocolTerminologyResolution> ResolveAsync(
        ProtocolTerminologyCandidate candidate,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(candidate);

        string? boundedGroup = BoundTerminologyToken(candidate.CodelistCode);
        List<CodeSystemEntryData> normalizedEntries = NormalizeTerminologyEntries(
            candidate.Entries,
            boundedGroup,
            out string? entryConflict);
        if (entryConflict is not null)
        {
            return RecordConflict(entryConflict);
        }

        if (_conceptRegistry is not null
            && !string.IsNullOrWhiteSpace(candidate.CodeSystemUri)
            && !string.IsNullOrWhiteSpace(candidate.CodeSystemVersion))
        {
            string trimmedVersion = candidate.CodeSystemVersion.Trim();
            foreach (string candidateUri in CandidateCodeSystemUris(candidate.CodeSystemUri))
            {
                CodeSystemVersionView? preExisting = await _conceptRegistry
                    .FindCodeSystemVersionAsync(_tenant, candidateUri, trimmedVersion, cancellationToken)
                    .ConfigureAwait(false);
                if (preExisting is null)
                {
                    continue;
                }

                if (normalizedEntries.Count == 0)
                {
                    if (boundedGroup is not null)
                    {
                        IReadOnlyList<CodeSystemEntryView> emptyCheckGroup = await _conceptRegistry
                            .GetGroupAsync(_tenant, preExisting.Id, boundedGroup, cancellationToken)
                            .ConfigureAwait(false);
                        if (emptyCheckGroup.Count > 0)
                        {
                            return new ProtocolTerminologyResolution(new TerminologyBinding(preExisting.Id, boundedGroup));
                        }
                    }

                    return new ProtocolTerminologyResolution(new TerminologyBinding(preExisting.Id));
                }

                if (boundedGroup is not null)
                {
                    IReadOnlyList<CodeSystemEntryView> existingGroup = await _conceptRegistry
                        .GetGroupAsync(_tenant, preExisting.Id, boundedGroup, cancellationToken)
                        .ConfigureAwait(false);
                    if (existingGroup.Count > 0)
                    {
                        if (EntriesMatch(existingGroup, normalizedEntries, out string? mismatchDetail))
                        {
                            return new ProtocolTerminologyResolution(new TerminologyBinding(preExisting.Id, boundedGroup));
                        }

                        return RecordConflict(
                            $"Conflicting terminology definition for code system '{candidateUri}' version '{trimmedVersion}' codelist '{boundedGroup}': {mismatchDetail}");
                    }
                }
            }
        }

        if (normalizedEntries.Count == 0)
        {
            return new ProtocolTerminologyResolution(null);
        }

        string effectiveGroup = boundedGroup ?? BoundTerminologyToken(candidate.SourceKey) ?? "codelist";
        List<CodeSystemEntryData> groupedEntries = [.. normalizedEntries
            .Select(e => string.Equals(e.GroupCode, effectiveGroup, StringComparison.Ordinal) ? e : e with { GroupCode = effectiveGroup })
            .OrderBy(static e => e.Code, StringComparer.Ordinal)];

        LicenseClass licence = InferLicenceClass(candidate.CodeSystemUri);
        string systemUri = licence switch
        {
            LicenseClass.Licensed => "urn:cadence:terminology:protocol-codelists:licensed",
            LicenseClass.AcceptedTerms => "urn:cadence:terminology:protocol-codelists:accepted-terms",
            _ => "urn:cadence:terminology:protocol-codelists",
        };

        byte[] packageBytes = SerializeTerminologyEntries(groupedEntries);
        string digest = Convert.ToHexStringLower(SHA256.HashData(packageBytes));

        if (!string.IsNullOrWhiteSpace(boundedGroup))
        {
            string logicalKey = $"{boundedGroup}|{candidate.CodeSystemUri?.Trim() ?? string.Empty}|{candidate.CodeSystemVersion?.Trim() ?? string.Empty}";
            if (_logicalDigestByKey.TryGetValue(logicalKey, out string? priorDigest)
                && !string.Equals(priorDigest, digest, StringComparison.Ordinal))
            {
                return RecordConflict(
                    $"Conflicting terminology definitions within protocol for codelist '{boundedGroup}' (prior digest '{priorDigest[..16]}', conflicting digest '{digest[..16]}').");
            }

            _logicalDigestByKey[logicalKey] = digest;
        }

        string versionPrefix = SanitizeVersionPrefix(effectiveGroup);
        string versionLabel = $"{versionPrefix}-{digest[..16]}";
        string cacheKey = $"{systemUri}|{versionLabel}|{effectiveGroup}";
        if (_resolvedByKey.TryGetValue(cacheKey, out ProtocolTerminologyResolution? cached))
        {
            return cached;
        }

        if (_conceptRegistry is not null)
        {
            CodeSystemVersionView? existingPinned = await _conceptRegistry
                .FindCodeSystemVersionAsync(_tenant, systemUri, versionLabel, cancellationToken)
                .ConfigureAwait(false);
            if (existingPinned is not null)
            {
                if (!MatchesPinnedVersion(existingPinned, systemUri, versionLabel, licence, digest, groupedEntries.Count))
                {
                    return RecordConflict(
                        $"Existing registered code-system version '{existingPinned.Id}' for '{systemUri}' version '{versionLabel}' conflicts with compiled codelist digest '{digest}'.");
                }

                var reused = new ProtocolTerminologyResolution(new TerminologyBinding(existingPinned.Id, effectiveGroup));
                _resolvedByKey[cacheKey] = reused;
                return reused;
            }
        }

        CodeSystemId codeSystemId = CodeSystemId.FromGuid(DeriveDeterministicGuid(_tenant.Value, "import-codesystem", systemUri));
        if (_conceptRegistry is not null)
        {
            CodeSystemView? existingSystem = await _conceptRegistry
                .FindCodeSystemAsync(_tenant, systemUri, cancellationToken)
                .ConfigureAwait(false);
            if (existingSystem is not null)
            {
                if (existingSystem.License != licence)
                {
                    return RecordConflict(
                        $"Existing registered code system '{systemUri}' has licence class '{existingSystem.License}', conflicting with required licence class '{licence}'.");
                }

                codeSystemId = existingSystem.Id;
            }
        }

        CodeSystemVersionId versionId = CodeSystemVersionId.FromGuid(
            DeriveDeterministicGuid(_tenant.Value, "import-codesystem-version", $"{systemUri}:{versionLabel}"));

        if (_conceptRegistry is not null)
        {
            CodeSystemVersionView? existingById = await _conceptRegistry
                .GetCodeSystemVersionAsync(_tenant, versionId, cancellationToken)
                .ConfigureAwait(false);
            if (existingById is not null)
            {
                if (!MatchesPinnedVersion(existingById, systemUri, versionLabel, licence, digest, groupedEntries.Count))
                {
                    return RecordConflict(
                        $"Existing registered code-system version '{versionId}' conflicts with compiled codelist '{effectiveGroup}' (expected digest '{digest}', found '{existingById.PackageSha256}').");
                }

                var reusedById = new ProtocolTerminologyResolution(new TerminologyBinding(existingById.Id, effectiveGroup));
                _resolvedByKey[cacheKey] = reusedById;
                return reusedById;
            }
        }

        DateOnly releasedOn = !string.IsNullOrWhiteSpace(candidate.CodeSystemVersion)
            && DateOnly.TryParseExact(candidate.CodeSystemVersion.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly parsedRelease)
                ? parsedRelease
                : new DateOnly(2026, 1, 1);

        var descriptor = new BlueprintStagedCodeSystemVersionDescriptor(
            CodeSystemVersionId: versionId.Value,
            CodeSystemId: codeSystemId.Value,
            SystemUri: systemUri,
            SystemName: DefaultSystemName,
            Publisher: DefaultPublisher,
            License: licence.ToString(),
            VersionLabel: versionLabel,
            ReleasedOn: releasedOn,
            Package: new BlueprintStagedTerminologyPackageDescriptor(
                Sha256: digest,
                FileName: $"{versionPrefix}.json",
                SourceUri: systemUri,
                ByteLength: packageBytes.LongLength,
                Format: CodelistPackageFormat),
            Entries: [.. groupedEntries.Select(static e => new BlueprintStagedTerminologyEntryDescriptor(
                e.Code,
                e.Display,
                e.GroupCode,
                e.SubmissionValue,
                e.Definition,
                e.Synonyms))]);

        _stagedVersions.TryAdd(versionId.Value, descriptor);

        var created = new ProtocolTerminologyResolution(new TerminologyBinding(versionId, effectiveGroup));
        _resolvedByKey[cacheKey] = created;
        return created;
    }

    internal static bool MatchesPinnedVersion(
        CodeSystemVersionView existing,
        string expectedSystemUri,
        string expectedVersionLabel,
        LicenseClass expectedLicense,
        string expectedSha256,
        int expectedEntryCount) =>
        string.Equals(existing.CodeSystemUri, expectedSystemUri, StringComparison.Ordinal)
        && string.Equals(existing.Version, expectedVersionLabel, StringComparison.Ordinal)
        && existing.License == expectedLicense
        && string.Equals(existing.PackageSha256, expectedSha256, StringComparison.OrdinalIgnoreCase)
        && existing.EntryCount == expectedEntryCount;

    private ProtocolTerminologyResolution RecordConflict(string message)
    {
        _conflictMessages.Add(message);
        return new ProtocolTerminologyResolution(null, ErrorMessage: message);
    }

    private static bool EntriesMatch(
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

    private static IReadOnlyList<string> CandidateCodeSystemUris(string rawCodeSystem)
    {
        string trimmed = rawCodeSystem.Trim();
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
            foreach (string fallback in (string[])[KnownCodeSystems.NciThesaurus, KnownCodeSystems.SdtmCt, KnownCodeSystems.CdashCt, KnownCodeSystems.ProtocolCt])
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

        string trimmed = rawCodeSystem.Trim();
        if (KnownCodeSystems.UriFor(trimmed) is { } canonical
            && KnownCodeSystems.RequiredLicence(canonical) is { } knownLicence)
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

        string trimmed = rawToken.Trim();
        if (trimmed.Length <= 64)
        {
            return trimmed;
        }

        string suffix = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(trimmed)))[..8];
        return $"{trimmed[..55]}-{suffix}";
    }

    private static List<CodeSystemEntryData> NormalizeTerminologyEntries(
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

    private static byte[] SerializeTerminologyEntries(IReadOnlyList<CodeSystemEntryData> entries)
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

    private static string SanitizeVersionPrefix(string raw)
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

    private static Guid DeriveDeterministicGuid(Guid tenantId, string scope, string key)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{tenantId:D}|{scope}|{key}"));
        Span<byte> bytes = stackalloc byte[16];
        hash.AsSpan(0, 16).CopyTo(bytes);
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x50);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return new Guid(bytes);
    }
}
