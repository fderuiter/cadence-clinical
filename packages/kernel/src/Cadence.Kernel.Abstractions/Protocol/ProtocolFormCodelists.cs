using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Protocol.Design;

namespace Cadence.Kernel.Protocol;

/// <summary>One choice of a codelist as a compiled form shows it.</summary>
/// <param name="Code">The code that is recorded.</param>
/// <param name="Display">The label a person reads.</param>
/// <param name="SubmissionValue">The value a submission dataset uses, when the terminology states one.</param>
public sealed record ProtocolFormCodelistOption(string Code, string Display, string? SubmissionValue = null);

/// <summary>The registered content behind a <see cref="TerminologyBinding"/>, by which a form names its choices.</summary>
/// <param name="CodeSystemVersionId">The pinned code-system version of the binding.</param>
/// <param name="Codelist">The bound codelist, or null when the binding takes the whole release.</param>
/// <param name="SystemUri">The code system's URI.</param>
/// <param name="Version">The release label of the pinned version.</param>
/// <param name="Options">The codelist's codes; empty for a binding to a whole release.</param>
public sealed record ProtocolFormCodelist(
    CodeSystemVersionId CodeSystemVersionId,
    string? Codelist,
    string SystemUri,
    string Version,
    IReadOnlyList<ProtocolFormCodelistOption> Options);

/// <summary>Reads the codelists a protocol design binds from the Concept Registry for <see cref="IProtocolFormCompiler"/>.</summary>
public static class ProtocolFormCodelists
{
    /// <summary>
    /// Compiles <paramref name="design"/> with the codelists <paramref name="registry"/> has registered for it. Without
    /// a registry the forms still compile, and their notes say which choices have no label.
    /// </summary>
    public static async Task<CompiledProtocolForm?> CompileAsync(
        this IProtocolFormCompiler compiler,
        IConceptRegistry? registry,
        TenantId tenant,
        ProtocolDesign design,
        string studyIdentifier,
        string versionTag,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(compiler);
        var codelists = registry is null
            ? null
            : await LoadAsync(registry, tenant, design, cancellationToken).ConfigureAwait(false);
        return compiler.Compile(design, studyIdentifier, versionTag, codelists);
    }

    /// <summary>
    /// The registered content of every distinct binding in <paramref name="design"/>. A version the registry does not
    /// know is left out, so the compiler reports it.
    /// </summary>
    public static async Task<IReadOnlyList<ProtocolFormCodelist>> LoadAsync(
        IConceptRegistry registry,
        TenantId tenant,
        ProtocolDesign design,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(design);

        var bindings = design.CollectionSpecs
            .SelectMany(static s => s.Items)
            .Where(static i => i.Terminology is not null)
            .Select(static i => (Version: i.Terminology!.CodeSystemVersionId, i.Terminology.Codelist))
            .Distinct()
            .ToList();

        var loaded = new List<ProtocolFormCodelist>(bindings.Count);
        foreach (var (versionId, codelist) in bindings)
        {
            if (await registry.GetCodeSystemVersionAsync(tenant, versionId, cancellationToken).ConfigureAwait(false) is not { } version)
            {
                continue;
            }

            IReadOnlyList<CodeSystemEntryView> entries = string.IsNullOrWhiteSpace(codelist)
                ? []
                : await registry.GetGroupAsync(tenant, versionId, codelist, cancellationToken).ConfigureAwait(false);
            loaded.Add(new ProtocolFormCodelist(
                versionId,
                codelist,
                version.CodeSystemUri,
                version.Version,
                [.. entries.Select(static e => new ProtocolFormCodelistOption(e.Code, e.Display, e.SubmissionValue))]));
        }

        return loaded;
    }
}
