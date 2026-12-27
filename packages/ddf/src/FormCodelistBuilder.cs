using System;
using System.Collections.Generic;
using System.Linq;

using Cadence.Kernel;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Design;

namespace Cadence.Ddf;

/// <summary>
/// Turns the terminology bindings of a design's items into the codelists of its compiled forms. Items with the same
/// binding share a codelist. A choice the registered codelist does not hold, or has no label for, is listed by its code
/// and reported.
/// </summary>
internal sealed class FormCodelistBuilder(IReadOnlyList<ProtocolFormCodelist> registered, List<ProtocolImportNote> notes)
{
    private readonly Dictionary<TerminologyBinding, (DDFCodelistIR? List, string? Note)> _byBinding = [];
    private readonly HashSet<string> _usedIds = new(StringComparer.Ordinal);
    private readonly List<DDFCodelistIR> _codelists = [];

    /// <summary>The distinct codelists, in the order the items use them.</summary>
    public IReadOnlyList<DDFCodelistIR> Codelists => _codelists;

    /// <summary>The codelist for an item, or null when the binding names nothing a form can show.</summary>
    public DDFCodelistIR? For(string itemId, TerminologyBinding binding)
    {
        if (!_byBinding.TryGetValue(binding, out var built))
        {
            built = Build(binding);
            _byBinding.Add(binding, built);
            if (built.List is not null)
            {
                _codelists.Add(built.List);
            }
        }

        if (built.Note is not null)
        {
            notes.Add(new ProtocolImportNote(itemId, built.Note));
        }

        return built.List;
    }

    private (DDFCodelistIR? List, string? Note) Build(TerminologyBinding binding)
    {
        var content = registered.FirstOrDefault(c =>
            c.CodeSystemVersionId == binding.CodeSystemVersionId
            && string.Equals(c.Codelist, binding.Codelist, StringComparison.Ordinal));
        var labels = (content?.Options ?? [])
            .Where(o => binding.AllowsCode(o.Code))
            .DistinctBy(static o => o.Code, StringComparer.Ordinal)
            .ToDictionary(static o => o.Code, StringComparer.Ordinal);
        string[] codes = [.. (binding.AllowedCodes ?? [.. labels.Keys]).Order(StringComparer.Ordinal)];
        var name = string.IsNullOrWhiteSpace(binding.Codelist) ? null : binding.Codelist;

        if (codes.Length == 0)
        {
            var release = content is null ? "a whole code-system release" : $"the whole release {content.Version} of {content.SystemUri}";
            var source = name is null ? release : $"codelist '{name}'";
            return (
                content is null ? null : Codelist(name ?? content.SystemUri, name, content, []),
                $"choices come from {source} and are not listed; the compiled form takes text, and the code is checked when it is recorded.");
        }

        string[] unlabelled = [.. codes.Where(c => string.IsNullOrWhiteSpace(labels.GetValueOrDefault(c)?.Display))];
        var list = Codelist(
            name!,
            name,
            content,
            [.. codes.Select(c => labels.GetValueOrDefault(c) is { } option && !string.IsNullOrWhiteSpace(option.Display)
                ? new DDFCodeIR(c, option.Display.Trim(), option.SubmissionValue)
                : new DDFCodeIR(c, c, labels.GetValueOrDefault(c)?.SubmissionValue))]);
        return (list, UnlabelledNote(unlabelled, labels.Keys, name!, content));
    }

    /// <summary>A code missing from registered content is likely a mistake in the protocol, so it is told apart from a missing label.</summary>
    private static string? UnlabelledNote(string[] unlabelled, IEnumerable<string> known, string name, ProtocolFormCodelist? content)
    {
        if (unlabelled.Length == 0)
        {
            return null;
        }

        string[] unknown = content is null ? [] : [.. unlabelled.Except(known, StringComparer.Ordinal)];
        return unknown.Length > 0
            ? $"codes ({string.Join(", ", unknown)}) are not in codelist '{name}' of {content!.SystemUri} {content.Version}; the compiled form offers them by code, and the protocol cannot be submitted for review until they are corrected."
            : $"labels for codes ({string.Join(", ", unlabelled)}) of codelist '{name}' are not registered; the compiled form shows the codes.";
    }

    private DDFCodelistIR Codelist(string label, string? codelist, ProtocolFormCodelist? content, IReadOnlyList<DDFCodeIR> codes)
    {
        var id = ProtocolFormCompiler.AllocateUniqueName($"CL.{ProtocolFormCompiler.SanitizeOid(label)}", _usedIds);
        return new DDFCodelistIR(id, label, codes, codelist, content?.SystemUri, content?.Version);
    }
}
