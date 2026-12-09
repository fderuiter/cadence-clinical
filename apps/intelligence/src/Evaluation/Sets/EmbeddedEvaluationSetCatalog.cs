using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

namespace Cadence.Modules.Intelligence.Evaluation.Sets;

/// <summary>An evaluation set file the server can load, and where it came from.</summary>
/// <param name="Name">Where the file came from, such as its embedded resource name; recorded in the run's server execution statement.</param>
/// <param name="Json">The file's text, exactly as reviewed.</param>
public sealed record EvaluationSetSource(string Name, string Json);

/// <summary>A pinned set the server found and verified, or why it has none.</summary>
/// <param name="Set">The verified set, or null.</param>
/// <param name="Ref">Its identity, equal to the pinned one, or null.</param>
/// <param name="Source">Where it was loaded from, or null.</param>
/// <param name="Errors">Why the pinned set is unavailable; empty when it was found.</param>
public sealed record EvaluationSetResolution(EvaluationSet? Set, EvaluationSetRef? Ref, string? Source, IReadOnlyList<string> Errors)
{
    /// <summary>True when the pinned set was found and verified.</summary>
    public bool Succeeded => Set is not null && Ref is not null && Source is not null && Errors.Count == 0;
}

/// <summary>The evaluation sets the server can run configurations against (ADR-2634 §4.1, §4.4).</summary>
public interface IEvaluationSetCatalog
{
    /// <summary>The set file exactly matching <paramref name="pinned"/> (id, version and content hash), verified, or why there is none.</summary>
    EvaluationSetResolution Resolve(EvaluationSetRef pinned);
}

/// <summary>
/// The evaluation sets shipped inside the Intelligence module's assembly: every embedded resource whose name ends in
/// <see cref="ResourceSuffix"/>, plus any <see cref="EvaluationSetSource"/> registered in the container (for tests and
/// for modules that ship their own sets). A set resolves only when a file loads without errors and its id, version and
/// content hash are the pinned ones (<see cref="EvaluationSetLoader.LoadPinned"/>), so the server never runs a
/// configuration against a set it could not verify. Shipped resources cannot be edited unseen in a deployment.
/// </summary>
public sealed class EmbeddedEvaluationSetCatalog : IEvaluationSetCatalog
{
    /// <summary>The suffix of an embedded resource that holds an evaluation set.</summary>
    public const string ResourceSuffix = ".evalset.json";

    private readonly Lazy<IReadOnlyList<EvaluationSetSource>> _sources;

    /// <summary>A catalog over the module assembly's sets and <paramref name="additional"/> sources.</summary>
    public EmbeddedEvaluationSetCatalog(IEnumerable<EvaluationSetSource> additional)
        : this(typeof(EmbeddedEvaluationSetCatalog).Assembly, additional)
    {
    }

    /// <summary>A catalog over <paramref name="assembly"/>'s embedded sets and <paramref name="additional"/> sources.</summary>
    public EmbeddedEvaluationSetCatalog(Assembly assembly, IEnumerable<EvaluationSetSource> additional)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        ArgumentNullException.ThrowIfNull(additional);
        var extra = additional.ToList();
        _sources = new Lazy<IReadOnlyList<EvaluationSetSource>>(() => [.. Embedded(assembly), .. extra]);
    }

    /// <summary>Every source the catalog reads, embedded resources first.</summary>
    public IReadOnlyList<EvaluationSetSource> Sources => _sources.Value;

    /// <inheritdoc />
    public EvaluationSetResolution Resolve(EvaluationSetRef pinned)
    {
        ArgumentNullException.ThrowIfNull(pinned);
        var errors = new List<string>();
        foreach (var source in Sources)
        {
            var loaded = EvaluationSetLoader.Load(source.Json);
            if (loaded.Ref is not { } found || !string.Equals(found.SetId, pinned.SetId, StringComparison.Ordinal) || found.Version != pinned.Version)
            {
                continue;
            }

            var verified = EvaluationSetLoader.LoadPinned(source.Json, pinned);
            if (verified.Succeeded)
            {
                return new EvaluationSetResolution(verified.Set, verified.Ref, source.Name, []);
            }

            errors.AddRange(verified.Errors.Select(e => $"{source.Name}: {e}"));
        }

        if (errors.Count == 0)
        {
            errors.Add($"No evaluation set {pinned.SetId} v{pinned.Version} ships with this server.");
        }

        return new EvaluationSetResolution(null, null, null, errors);
    }

    private static IEnumerable<EvaluationSetSource> Embedded(Assembly assembly)
    {
        foreach (var name in assembly.GetManifestResourceNames()
            .Where(n => n.EndsWith(ResourceSuffix, StringComparison.Ordinal))
            .Order(StringComparer.Ordinal))
        {
            using var stream = assembly.GetManifestResourceStream(name)
                ?? throw new InvalidOperationException($"Embedded evaluation set '{name}' cannot be read.");
            using var reader = new StreamReader(stream, Encoding.UTF8);
            yield return new EvaluationSetSource(name, reader.ReadToEnd());
        }
    }
}
