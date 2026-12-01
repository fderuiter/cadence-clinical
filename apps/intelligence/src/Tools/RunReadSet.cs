using System.Collections.Generic;
using System.Linq;

using Cadence.Kernel.References;

namespace Cadence.Modules.Intelligence.Tools;

/// <summary>
/// What one agent run has read (ADR-2633 §4.6): every visible NodeRef a tool returned and, for observations, the
/// canonical JSON of the value it returned. The citation verifier (K-AI-4) checks the run's output against it. Masked
/// objects are never recorded, so a claim can never cite something the agent was not shown. Tools may run in parallel,
/// so it is thread-safe.
/// </summary>
public sealed class RunReadSet
{
    private readonly Lock gate = new();
    private readonly HashSet<NodeRef> nodes = [];
    private readonly Dictionary<(string Kind, Guid Id, long? Version), string> values = [];
    private readonly Dictionary<(string Kind, Guid Id), string> latestValues = [];

    /// <summary>Every object read, in no particular order.</summary>
    public IReadOnlyCollection<NodeRef> Nodes
    {
        get
        {
            lock (gate)
            {
                return [.. nodes];
            }
        }
    }

    /// <summary>Records that the run was shown <paramref name="node"/>.</summary>
    public void Record(NodeRef node)
    {
        ArgumentNullException.ThrowIfNull(node);
        lock (gate)
        {
            nodes.Add(node);
        }
    }

    /// <summary>Records that the run was shown <paramref name="node"/> with the value whose fingerprint is <paramref name="valueFingerprint"/>.</summary>
    public void RecordValue(NodeRef node, string valueFingerprint)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentException.ThrowIfNullOrEmpty(valueFingerprint);
        lock (gate)
        {
            nodes.Add(node);
            values[(node.Kind, node.Id, node.Version)] = valueFingerprint;
            latestValues[(node.Kind, node.Id)] = valueFingerprint;
        }
    }

    /// <summary>
    /// True when the run read <paramref name="cited"/>: the same kind and id and, when the citation names a version, a
    /// read of exactly that version.
    /// </summary>
    public bool HasRead(NodeRef cited)
    {
        ArgumentNullException.ThrowIfNull(cited);
        lock (gate)
        {
            return nodes.Any(n => n.Kind == cited.Kind && n.Id == cited.Id && (cited.Version is null || n.Version == cited.Version));
        }
    }

    /// <summary>
    /// True when the run read more than one version (or conflicting value snapshots) of <paramref name="node"/>'s object,
    /// requiring callers to pin an explicit <c>@version</c> rather than guessing from an unpinned reference.
    /// </summary>
    public bool HasMultipleVersions(NodeRef node)
    {
        ArgumentNullException.ThrowIfNull(node);
        lock (gate)
        {
            var distinctVersions = nodes
                .Where(n => n.Kind == node.Kind && n.Id == node.Id && n.Version is not null)
                .Select(n => n.Version!.Value)
                .Distinct()
                .Count();
            if (distinctVersions > 1)
            {
                return true;
            }

            return values
                .Where(kv => kv.Key.Kind == node.Kind && kv.Key.Id == node.Id)
                .Select(kv => kv.Value)
                .Distinct(StringComparer.Ordinal)
                .Count() > 1;
        }
    }

    /// <summary>
    /// The fingerprint of the value the run was shown for <paramref name="node"/>, or null when it was shown none. An
    /// explicit <see cref="NodeRef.Version"/> matches only that version; an unpinned reference falls back to the latest
    /// value read for that object.
    /// </summary>
    public string? ValueOf(NodeRef node)
    {
        ArgumentNullException.ThrowIfNull(node);
        lock (gate)
        {
            if (node.Version is not null)
            {
                return values.GetValueOrDefault((node.Kind, node.Id, node.Version));
            }

            return values.TryGetValue((node.Kind, node.Id, null), out var exact)
                ? exact
                : latestValues.GetValueOrDefault((node.Kind, node.Id));
        }
    }
}
