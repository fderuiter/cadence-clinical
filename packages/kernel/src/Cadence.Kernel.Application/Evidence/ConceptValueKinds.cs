using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Protocol.Design;

namespace Cadence.Kernel.Application.Evidence;

/// <summary>
/// The value types the governing protocol declares for a concept (spec §10.2, ADR-2623), checked for an observation that
/// belongs to no form instance. A form's values are checked against their own item (<see cref="CollectionItem.Admits"/>);
/// an observation recorded on its own names only its concept, so the items that collect the concept say what it takes.
/// </summary>
/// <remarks>
/// This is a type check and never a range check: a value of the right type is recorded however extreme it is, and rule
/// packs judge it after the commit (K-RULE-3, ADR-2624). It leaves the unit to the value, which carries its own (K-FACT-2).
/// </remarks>
internal static class ConceptValueKinds
{
    /// <summary>
    /// <see cref="ObservationErrors.ValueInvalid"/> when the protocol version governing <paramref name="enrollment"/> at
    /// <paramref name="observedAt"/> collects <paramref name="concept"/> and no item collecting it takes
    /// <paramref name="value"/>'s kind; otherwise null. A missing value fits every concept (K-FACT-3). Nothing is declared
    /// for a concept the design does not collect, when no version governs at that time, or when the version's content does
    /// not read as a design, so any type is recorded then. The concept's version is not compared: a revision changes its
    /// label and definition, not the type of its values.
    /// </summary>
    /// <remarks>
    /// <paramref name="knownAt"/> is when the write is recorded, for a correction too: a correction is a new entry, so it
    /// answers to the protocol known to govern the observed time now, even when the first value was recorded before that
    /// protocol was. The earlier revisions stay as they are.
    /// </remarks>
    public static async Task<KernelError?> RefusalAsync(
        IKernelUnitOfWork work,
        Enrollment enrollment,
        ConceptId concept,
        ObservationValue value,
        DateTimeOffset observedAt,
        DateTimeOffset knownAt,
        CancellationToken cancellationToken)
    {
        if (value is MissingValue
            || await GoverningVersion.ResolveAsync(work, enrollment, observedAt, knownAt, cancellationToken).ConfigureAwait(false) is not { } version)
        {
            return null;
        }

        var specs = ProtocolDesignDocument.Read(version.Content).Design?.CollectionSpecs ?? [];
        var kinds = specs
            .SelectMany(s => s.Items)
            .Where(i => i.Concept.ConceptId == concept)
            .Select(i => i.ExpectedKind)
            .Distinct()
            .ToList();

        // An item without a declared kind takes any kind.
        if (kinds.Count == 0 || kinds.Contains(null) || kinds.Contains(value.Kind))
        {
            return null;
        }

        return ObservationErrors.ValueInvalid.WithMessage(
            $"Protocol version {version.Number} collects concept {concept} as {string.Join(" or ", kinds.Order())}, not as {value.Kind}.");
    }
}
