using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Cadence.Kernel.Knowledge;

/// <summary>
/// Reads the tenant's Concept Registry (spec §6.1). Every lookup names a concept version or a code-system version:
/// there is no overload that resolves "the latest", so a reference can never change meaning under the fact that
/// holds it. Changes go through the kernel commands (<c>DefineConcept</c>, <c>MapConcept</c>, …).
/// </summary>
public interface IConceptRegistry
{
    /// <summary>The concept exactly as it was at <paramref name="concept"/>'s version, or null if there is no such version.</summary>
    Task<ConceptVersionView?> ResolveAsync(TenantId tenant, ConceptRef concept, CancellationToken cancellationToken = default);

    /// <summary>
    /// Every concept in <paramref name="concepts"/> that exists at its pinned version, keyed by <see cref="ConceptRef"/>.
    /// Missing concepts or versions are omitted from the returned dictionary.
    /// </summary>
    async Task<IReadOnlyDictionary<ConceptRef, ConceptVersionView>> ResolveManyAsync(
        TenantId tenant,
        IReadOnlyCollection<ConceptRef> concepts,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(concepts);
        var resolved = new Dictionary<ConceptRef, ConceptVersionView>();
        var seen = new HashSet<ConceptRef>();
        foreach (var concept in concepts)
        {
            if (concept.ConceptId.IsEmpty || !seen.Add(concept))
            {
                continue;
            }

            if (await ResolveAsync(tenant, concept, cancellationToken).ConfigureAwait(false) is { } view)
            {
                resolved[concept] = view;
            }
        }

        return resolved;
    }

    /// <summary>The concept's current version, for authoring a new reference. Facts store the returned <see cref="ConceptRef"/>.</summary>
    Task<ConceptVersionView?> GetCurrentAsync(TenantId tenant, ConceptId concept, CancellationToken cancellationToken = default);

    /// <summary>
    /// The current version of every concept in <paramref name="concepts"/> that exists in the tenant, keyed by
    /// <see cref="ConceptId"/>. Missing concepts are omitted from the returned dictionary.
    /// </summary>
    async Task<IReadOnlyDictionary<ConceptId, ConceptVersionView>> GetCurrentManyAsync(
        TenantId tenant,
        IReadOnlyCollection<ConceptId> concepts,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(concepts);
        var resolved = new Dictionary<ConceptId, ConceptVersionView>();
        var seen = new HashSet<ConceptId>();
        foreach (var concept in concepts)
        {
            if (concept.IsEmpty || !seen.Add(concept))
            {
                continue;
            }

            if (await GetCurrentAsync(tenant, concept, cancellationToken).ConfigureAwait(false) is { } view)
            {
                resolved[concept] = view;
            }
        }

        return resolved;
    }

    /// <summary>
    /// Resolves <see cref="ConceptTextMetadata"/> in batch for every non-empty <see cref="ConceptRef"/> in
    /// <paramref name="concepts"/>, falling back to the concept's current revision when a pinned revision is absent.
    /// </summary>
    async Task<IReadOnlyDictionary<ConceptId, ConceptTextMetadata>> ResolveTextMetadataManyAsync(
        TenantId tenant,
        IReadOnlyCollection<ConceptRef> concepts,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(concepts);
        var distinctRefs = new List<ConceptRef>();
        var seenRefs = new HashSet<ConceptRef>();
        foreach (var concept in concepts)
        {
            if (!concept.ConceptId.IsEmpty && seenRefs.Add(concept))
            {
                distinctRefs.Add(concept);
            }
        }

        if (distinctRefs.Count == 0)
        {
            return new Dictionary<ConceptId, ConceptTextMetadata>();
        }

        var resolved = new Dictionary<ConceptId, ConceptTextMetadata>(distinctRefs.Count);
        var byRef = await ResolveManyAsync(tenant, distinctRefs, cancellationToken).ConfigureAwait(false);
        foreach (var (conceptRef, view) in byRef)
        {
            resolved[conceptRef.ConceptId] = new ConceptTextMetadata(view.ExternalCode, view.PreferredLabel, view.Definition);
        }

        var unresolvedIds = new List<ConceptId>();
        var seenIds = new HashSet<ConceptId>();
        foreach (var conceptRef in distinctRefs)
        {
            if (!resolved.ContainsKey(conceptRef.ConceptId) && seenIds.Add(conceptRef.ConceptId))
            {
                unresolvedIds.Add(conceptRef.ConceptId);
            }
        }

        if (unresolvedIds.Count > 0)
        {
            var currentById = await GetCurrentManyAsync(tenant, unresolvedIds, cancellationToken).ConfigureAwait(false);
            foreach (var (conceptId, view) in currentById)
            {
                resolved[conceptId] = new ConceptTextMetadata(view.ExternalCode, view.PreferredLabel, view.Definition);
            }
        }

        return resolved;
    }

    /// <summary>The CDISC Biomedical Concept with this CDISC concept code, at its current version.</summary>
    Task<ConceptVersionView?> FindBiomedicalConceptAsync(TenantId tenant, string cdiscConceptCode, CancellationToken cancellationToken = default);

    /// <summary>The code system registered for <paramref name="codeSystemUri"/> in the tenant, or null if absent.</summary>
    Task<CodeSystemView?> FindCodeSystemAsync(TenantId tenant, string codeSystemUri, CancellationToken cancellationToken = default) =>
        Task.FromResult<CodeSystemView?>(null);

    /// <summary>The code system registered with <paramref name="codeSystemId"/> in the tenant, or null if absent.</summary>
    Task<CodeSystemView?> GetCodeSystemAsync(TenantId tenant, CodeSystemId codeSystemId, CancellationToken cancellationToken = default) =>
        Task.FromResult<CodeSystemView?>(null);

    /// <summary>A named version of a code system. <paramref name="version"/> is required; a blank one throws.</summary>
    Task<CodeSystemVersionView?> FindCodeSystemVersionAsync(TenantId tenant, string codeSystemUri, string version, CancellationToken cancellationToken = default);

    /// <summary>A code-system version by its typed identifier within the tenant, or null if absent.</summary>
    Task<CodeSystemVersionView?> GetCodeSystemVersionAsync(TenantId tenant, CodeSystemVersionId versionId, CancellationToken cancellationToken = default) =>
        Task.FromResult<CodeSystemVersionView?>(null);

    /// <summary>Every entry for the code in its pinned version, one per group it appears in.</summary>
    Task<IReadOnlyList<CodeSystemEntryView>> LookupAsync(TenantId tenant, Coding coding, CancellationToken cancellationToken = default);

    /// <summary>The entries of one group (a CDISC CT codelist) in the pinned version, in code order.</summary>
    Task<IReadOnlyList<CodeSystemEntryView>> GetGroupAsync(TenantId tenant, CodeSystemVersionId version, string groupCode, CancellationToken cancellationToken = default);

    /// <summary>
    /// The concepts a code means, through confirmed mappings. A LOINC-coded lab result and an eCRF field for the same
    /// Biomedical Concept resolve to the same <see cref="ConceptRef"/>.
    /// </summary>
    Task<IReadOnlyList<ConceptMappingView>> ResolveCodingAsync(TenantId tenant, Coding coding, CancellationToken cancellationToken = default);

    /// <summary>Every mapping of the concept, in any status, across its versions.</summary>
    Task<IReadOnlyList<ConceptMappingView>> GetMappingsAsync(TenantId tenant, ConceptId concept, CancellationToken cancellationToken = default);
}

/// <summary>One version of a concept, with its mapping state derived from its mappings.</summary>
public sealed record ConceptVersionView(
    ConceptRef Concept,
    ConceptOrigin Origin,
    string? ExternalCode,
    ConceptKind Kind,
    string PreferredLabel,
    string Definition,
    ConceptStatus Status,
    int CurrentVersion,
    ConceptMappingState MappingState,
    DateTimeOffset RecordedAt);

/// <summary>A code system registered in a tenant's Concept Registry.</summary>
public sealed record CodeSystemView(
    CodeSystemId Id,
    string Uri,
    string Name,
    string Publisher,
    LicenseClass License);

/// <summary>A code-system version and where it came from.</summary>
public sealed record CodeSystemVersionView(
    CodeSystemVersionId Id,
    CodeSystemId CodeSystemId,
    string CodeSystemUri,
    string Version,
    DateOnly ReleasedOn,
    LicenseClass License,
    string PackageSha256,
    int EntryCount);

/// <summary>One entry of a code-system version.</summary>
public sealed record CodeSystemEntryView(
    CodeSystemVersionId CodeSystemVersionId,
    string Code,
    string Display,
    string? GroupCode,
    string? SubmissionValue,
    string? Definition,
    IReadOnlyList<string> Synonyms);

/// <summary>A mapping between a concept version and a pinned code.</summary>
public sealed record ConceptMappingView(
    ConceptMappingId Id,
    ConceptRef Concept,
    Coding Target,
    MappingRelation Relation,
    MappingStatus Status,
    string Evidence);

/// <summary>
/// Lightweight text metadata of a resolved concept revision (<see cref="ExternalCode"/>,
/// <see cref="PreferredLabel"/>, and <see cref="Definition"/>) without mapping-derivation state.
/// </summary>
/// <param name="ExternalCode">Optional external terminology or concept code.</param>
/// <param name="PreferredLabel">Human-readable preferred label.</param>
/// <param name="Definition">Human-readable definition text.</param>
public readonly record struct ConceptTextMetadata(
    string? ExternalCode,
    string? PreferredLabel,
    string? Definition);
