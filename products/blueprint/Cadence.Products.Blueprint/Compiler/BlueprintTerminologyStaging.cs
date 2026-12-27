using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Protocol;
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
internal sealed class BlueprintTerminologyResolutionSession(
    TenantId tenant,
    IConceptRegistry? conceptRegistry,
    DateOnly compileDate)
{
    internal const int DigestPrefixLength = 16;

    internal const string SponsorCodelistSystemUri = "urn:cadence:terminology:protocol-codelists";
    internal const string DefaultSystemName = "Protocol Imported Codelists";
    internal const string DefaultPublisher = "Cadence Blueprint Compiler";
    internal const string CodelistPackageFormat = "application/vnd.cadence.codelist+json";

    private readonly TenantId _tenant = tenant;
    private readonly IConceptRegistry? _conceptRegistry = conceptRegistry;
    private readonly DateOnly _compileDate = compileDate;
    private readonly Dictionary<string, ProtocolTerminologyResolution> _resolvedByKey = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _logicalDigestByKey = new(StringComparer.Ordinal);
    private readonly Dictionary<Guid, BlueprintStagedCodeSystemVersionDescriptor> _stagedVersions = [];

    private readonly List<string> _conflictMessages = [];
    private readonly List<string> _unregisteredMessages = [];
    private readonly List<string> _unavailableMessages = [];
    private readonly List<string> _invalidMessages = [];

    /// <summary>True when one or more conflicting terminology definitions were detected during compilation.</summary>
    public bool HasConflicts => _conflictMessages.Count > 0;

    /// <summary>True when one or more standard terminologies were missing a version or unregistered in Core Kernel.</summary>
    public bool HasUnregisteredStandardTerminology => _unregisteredMessages.Count > 0;

    /// <summary>True when Core Kernel <see cref="IConceptRegistry"/> was unavailable to resolve a standard terminology.</summary>
    public bool HasUnavailableRegistry => _unavailableMessages.Count > 0;

    /// <summary>True when one or more sponsor codelist declarations failed compile-time validation (such as future release dates).</summary>
    public bool HasInvalidTerminology => _invalidMessages.Count > 0;

    /// <summary>True when any blocking terminology resolution error occurred during compilation.</summary>
    public bool HasErrors => HasConflicts || HasUnregisteredStandardTerminology || HasUnavailableRegistry || HasInvalidTerminology;

    /// <summary>Recorded conflict diagnostics detected during compilation.</summary>
    public IReadOnlyList<string> ConflictMessages => _conflictMessages;

    /// <summary>Recorded unregistered or unversioned standard terminology diagnostics detected during compilation.</summary>
    public IReadOnlyList<string> UnregisteredMessages => _unregisteredMessages;

    /// <summary>Recorded registry-unavailable diagnostics detected during compilation.</summary>
    public IReadOnlyList<string> UnavailableMessages => _unavailableMessages;

    /// <summary>Recorded invalid terminology diagnostics detected during compilation.</summary>
    public IReadOnlyList<string> InvalidMessages => _invalidMessages;

    /// <summary>All recorded terminology diagnostics in failure priority order.</summary>
    public IReadOnlyList<string> AllErrorMessages => [.. _conflictMessages, .. _unavailableMessages, .. _invalidMessages, .. _unregisteredMessages];

    /// <summary>Deterministically ordered list of staged code-system versions requiring Core Kernel registration on promotion.</summary>
    public IReadOnlyList<BlueprintStagedCodeSystemVersionDescriptor> GetOrderedStagedVersions() =>
        [.. _stagedVersions.Values.OrderBy(static v => v.CodeSystemVersionId)];

    /// <summary>
    /// The content of the codelists <paramref name="design"/> binds, for its compiled forms: registered versions from
    /// the Concept Registry, and versions this compilation staged, which the registry does not have yet.
    /// </summary>
    public async Task<IReadOnlyList<ProtocolFormCodelist>> GetFormCodelistsAsync(
        ProtocolDesign design,
        CancellationToken cancellationToken)
    {
        IEnumerable<ProtocolFormCodelist> staged = GetOrderedStagedVersions().SelectMany(static version => version.Entries
            .GroupBy(static e => e.GroupCode, StringComparer.Ordinal)
            .Select(group => new ProtocolFormCodelist(
                CodeSystemVersionId.FromGuid(version.CodeSystemVersionId),
                group.Key,
                version.SystemUri,
                version.VersionLabel,
                [.. group.Select(static e => new ProtocolFormCodelistOption(e.Code, e.Display, e.SubmissionValue))])));
        IReadOnlyList<ProtocolFormCodelist> registered = _conceptRegistry is null
            ? []
            : await ProtocolFormCodelists.LoadAsync(_conceptRegistry, _tenant, design, cancellationToken).ConfigureAwait(false);
        return [.. staged, .. registered];
    }

    /// <summary>Resolves an existing tenant code-system version or stages a new content-addressed sponsor-local codelist version.</summary>
    public async ValueTask<ProtocolTerminologyResolution> ResolveAsync(
        ProtocolTerminologyCandidate candidate,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(candidate);

        string? boundedGroup = BlueprintStandardTerminologyResolver.BoundTerminologyToken(candidate.CodelistCode);
        List<CodeSystemEntryData> normalizedEntries = BlueprintStandardTerminologyResolver.NormalizeTerminologyEntries(
            candidate.Entries,
            boundedGroup,
            out string? entryConflict);
        if (entryConflict is not null)
        {
            return RecordConflict(entryConflict);
        }

        if (BlueprintStandardTerminologyResolver.TryResolveStandardTerminologyUris(candidate.CodeSystemUri, out IReadOnlyList<string> standardUris))
        {
            return await ResolveStandardTerminologyAsync(
                candidate,
                candidate.CodeSystemUri!.Trim(),
                candidate.CodeSystemVersion,
                standardUris,
                boundedGroup,
                normalizedEntries,
                cancellationToken).ConfigureAwait(false);
        }

        string? sponsorGroup = boundedGroup
            ?? BlueprintStandardTerminologyResolver.BoundTerminologyToken(candidate.PropertyCode)
            ?? BlueprintStandardTerminologyResolver.BoundTerminologyToken(candidate.PropertyName);
        DateOnly? parsedSponsorVersionDate = null;
        if (BlueprintStandardTerminologyResolver.TryParseVersionDate(candidate.CodeSystemVersion, out DateOnly parsedDate))
        {
            if (parsedDate > _compileDate)
            {
                string label = sponsorGroup ?? candidate.CodelistName;
                return RecordInvalid(
                    $"Sponsor codelist '{label}' version '{candidate.CodeSystemVersion!.Trim()}' parses as future date {parsedDate:yyyy-MM-dd}, which is after compile date {_compileDate:yyyy-MM-dd}.");
            }

            parsedSponsorVersionDate = parsedDate;
        }

        if (_conceptRegistry is not null
            && !string.IsNullOrWhiteSpace(candidate.CodeSystemUri)
            && !string.IsNullOrWhiteSpace(candidate.CodeSystemVersion))
        {
            string trimmedUri = candidate.CodeSystemUri.Trim();
            string trimmedVersion = candidate.CodeSystemVersion.Trim();
            CodeSystemVersionView? preExisting = await _conceptRegistry
                .FindCodeSystemVersionAsync(_tenant, trimmedUri, trimmedVersion, cancellationToken)
                .ConfigureAwait(false);
            if (preExisting is not null)
            {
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

                        return RecordUnregistered(
                            $"Code system '{trimmedUri}' version '{trimmedVersion}' does not contain codelist '{boundedGroup}'.");
                    }

                    return new ProtocolTerminologyResolution(new TerminologyBinding(preExisting.Id));
                }

                if (sponsorGroup is not null)
                {
                    IReadOnlyList<CodeSystemEntryView> existingGroup = await _conceptRegistry
                        .GetGroupAsync(_tenant, preExisting.Id, sponsorGroup, cancellationToken)
                        .ConfigureAwait(false);
                    if (existingGroup.Count > 0)
                    {
                        if (BlueprintStandardTerminologyResolver.EntriesMatch(existingGroup, normalizedEntries, out string? mismatchDetail))
                        {
                            return new ProtocolTerminologyResolution(new TerminologyBinding(preExisting.Id, sponsorGroup));
                        }

                        return RecordConflict(
                            $"Conflicting terminology definition for code system '{trimmedUri}' version '{trimmedVersion}' codelist '{sponsorGroup}': {mismatchDetail}");
                    }
                }
            }
        }

        if (normalizedEntries.Count == 0)
        {
            return new ProtocolTerminologyResolution(null);
        }

        string effectiveGroup = sponsorGroup ?? BlueprintStandardTerminologyResolver.BoundTerminologyToken(candidate.SourceKey) ?? "codelist";
        List<CodeSystemEntryData> groupedEntries = [.. normalizedEntries
            .Select(e => string.Equals(e.GroupCode, effectiveGroup, StringComparison.Ordinal) ? e : e with { GroupCode = effectiveGroup })
            .OrderBy(static e => e.Code, StringComparer.Ordinal)];

        const LicenseClass licence = LicenseClass.Open;
        const string systemUri = SponsorCodelistSystemUri;

        byte[] packageBytes = BlueprintStandardTerminologyResolver.SerializeTerminologyEntries(groupedEntries);
        string digest = Convert.ToHexStringLower(SHA256.HashData(packageBytes));

        if (!string.IsNullOrWhiteSpace(sponsorGroup))
        {
            string logicalKey = $"{sponsorGroup}|{candidate.CodeSystemUri?.Trim() ?? string.Empty}|{candidate.CodeSystemVersion?.Trim() ?? string.Empty}";
            if (_logicalDigestByKey.TryGetValue(logicalKey, out string? priorDigest)
                && !string.Equals(priorDigest, digest, StringComparison.Ordinal))
            {
                return RecordConflict(
                    $"Conflicting terminology definitions within protocol for codelist '{sponsorGroup}' (prior digest '{priorDigest[..DigestPrefixLength]}', conflicting digest '{digest[..DigestPrefixLength]}').");
            }

            _logicalDigestByKey[logicalKey] = digest;
        }

        string versionPrefix = BlueprintStandardTerminologyResolver.SanitizeVersionPrefix(effectiveGroup);
        string versionLabel = $"{versionPrefix}-{digest[..DigestPrefixLength]}";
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

        CodeSystemId codeSystemId = CodeSystemId.FromGuid(
            BlueprintStandardTerminologyResolver.DeriveDeterministicGuid(_tenant.Value, "import-codesystem", systemUri));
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
            BlueprintStandardTerminologyResolver.DeriveDeterministicGuid(_tenant.Value, "import-codesystem-version", $"{systemUri}:{versionLabel}"));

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

        DateOnly releasedOn = parsedSponsorVersionDate ?? _compileDate;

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

    private async ValueTask<ProtocolTerminologyResolution> ResolveStandardTerminologyAsync(
        ProtocolTerminologyCandidate candidate,
        string requestedCodeSystem,
        string? rawVersion,
        IReadOnlyList<string> candidateUris,
        string? boundedGroup,
        List<CodeSystemEntryData> normalizedEntries,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(rawVersion))
        {
            return RecordUnregistered(
                $"Standard terminology '{requestedCodeSystem}' requires an explicit version in the protocol; no version was supplied.");
        }

        string trimmedVersion = rawVersion.Trim();
        if (_conceptRegistry is null)
        {
            return RecordUnavailable(
                $"Standard terminology '{requestedCodeSystem}' version '{trimmedVersion}' cannot be resolved because Core Kernel IConceptRegistry is unavailable.");
        }

        bool isCdiscCt = candidateUris.All(BlueprintStandardTerminologyResolver.IsCdiscCtUri);
        string? mappingNote = null;
        if (boundedGroup is null && isCdiscCt)
        {
            bool hasBcPropertyIdentity = !string.IsNullOrWhiteSpace(candidate.BiomedicalConceptCode)
                || !string.IsNullOrWhiteSpace(candidate.PropertyCode)
                || !string.IsNullOrWhiteSpace(candidate.PropertyName);
            if (!hasBcPropertyIdentity)
            {
                return RecordUnregistered(
                    $"CDISC CT binding for '{requestedCodeSystem}' version '{trimmedVersion}' requires an explicit codelist; whole-release CDISC CT bindings without a codelist are not permitted.");
            }

            if (!CdiscBiomedicalConceptCodelistMap.TryResolve(
                candidate.BiomedicalConceptCode,
                candidate.PropertyCode,
                candidate.PropertyName,
                out PinnedCdiscCodelistMapping? pinnedMapping))
            {
                return RecordUnregistered(
                    $"CDISC CT binding for '{requestedCodeSystem}' version '{trimmedVersion}' (BC '{candidate.BiomedicalConceptCode ?? "(none)"}', property '{candidate.PropertyName ?? candidate.PropertyCode ?? "(none)"}') has no explicit codelist and no pinned CDISC variable-to-codelist mapping.");
            }

            boundedGroup = pinnedMapping.CodelistCode;
            mappingNote = CdiscBiomedicalConceptCodelistMap.FormatImportNote(
                candidate.PropertyName,
                candidate.PropertyCode,
                candidate.BiomedicalConceptCode,
                pinnedMapping);
        }

        string? lastMismatchError = null;
        string? lastMissingCodelistError = null;
        foreach (string candidateUri in candidateUris)
        {
            CodeSystemVersionView? preExisting = await _conceptRegistry
                .FindCodeSystemVersionAsync(_tenant, candidateUri, trimmedVersion, cancellationToken)
                .ConfigureAwait(false);
            if (preExisting is null)
            {
                continue;
            }

            if (boundedGroup is not null)
            {
                IReadOnlyList<CodeSystemEntryView> existingGroup = await _conceptRegistry
                    .GetGroupAsync(_tenant, preExisting.Id, boundedGroup, cancellationToken)
                    .ConfigureAwait(false);
                if (existingGroup.Count == 0)
                {
                    lastMissingCodelistError =
                        $"Standard terminology '{candidateUri}' (requested '{requestedCodeSystem}') version '{trimmedVersion}' does not contain codelist '{boundedGroup}'.";
                    continue;
                }

                if (normalizedEntries.Count == 0)
                {
                    return new ProtocolTerminologyResolution(new TerminologyBinding(preExisting.Id, boundedGroup), Note: mappingNote);
                }

                if (BlueprintStandardTerminologyResolver.ValidateStandardEntries(
                    existingGroup,
                    normalizedEntries,
                    out IReadOnlyList<string>? allowedCodes,
                    out string? groupMismatch))
                {
                    return new ProtocolTerminologyResolution(
                        new TerminologyBinding(preExisting.Id, boundedGroup, allowedCodes),
                        Note: mappingNote);
                }

                lastMismatchError =
                    $"Conflicting terminology definition for standard code system '{candidateUri}' (requested '{requestedCodeSystem}') version '{trimmedVersion}' codelist '{boundedGroup}': {groupMismatch} "
                    + "Standard terminologies cannot be silently modified or extended at compile time; if this is a sponsor-extended codelist, move the extended value set to a sponsor-local codelist URI.";
                continue;
            }

            if (normalizedEntries.Count == 0)
            {
                return new ProtocolTerminologyResolution(new TerminologyBinding(preExisting.Id));
            }

            lastMissingCodelistError =
                $"Standard terminology '{candidateUri}' (requested '{requestedCodeSystem}') version '{trimmedVersion}' requires an explicit codelist code when enumerated entries are supplied.";
        }

        if (lastMismatchError is not null)
        {
            return RecordConflict(lastMismatchError);
        }

        if (lastMissingCodelistError is not null)
        {
            return RecordUnregistered(lastMissingCodelistError);
        }

        return RecordUnregistered(
            $"Standard terminology '{requestedCodeSystem}' version '{trimmedVersion}' is not registered in the tenant's Core Kernel Concept Registry.");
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

    internal static byte[] SerializeTerminologyEntries(IReadOnlyList<CodeSystemEntryData> entries) =>
        BlueprintStandardTerminologyResolver.SerializeTerminologyEntries(entries);

    internal static Guid DeriveDeterministicGuid(Guid tenantId, string scope, string key) =>
        BlueprintStandardTerminologyResolver.DeriveDeterministicGuid(tenantId, scope, key);

    private ProtocolTerminologyResolution RecordConflict(string message)
    {
        _conflictMessages.Add(message);
        return new ProtocolTerminologyResolution(null, ErrorMessage: message);
    }

    private ProtocolTerminologyResolution RecordUnregistered(string message)
    {
        _unregisteredMessages.Add(message);
        return new ProtocolTerminologyResolution(null, ErrorMessage: message);
    }

    private ProtocolTerminologyResolution RecordUnavailable(string message)
    {
        _unavailableMessages.Add(message);
        return new ProtocolTerminologyResolution(null, ErrorMessage: message);
    }

    private ProtocolTerminologyResolution RecordInvalid(string message)
    {
        _invalidMessages.Add(message);
        return new ProtocolTerminologyResolution(null, ErrorMessage: message);
    }
}
