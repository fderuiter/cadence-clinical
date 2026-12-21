using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.Standards;

namespace Cadence.Standards.Blocks;

/// <summary>A collection specification instantiated for a protocol design, or why it could not be.</summary>
/// <param name="Spec">The specification, when every item resolved.</param>
/// <param name="Problems">What did not resolve; empty on success.</param>
public sealed record CollectionSpecInstantiation(CollectionSpec? Spec, IReadOnlyList<string> Problems)
{
    /// <summary>True when <see cref="Spec"/> was built.</summary>
    public bool IsSuccess => Spec is not null;
}

/// <summary>
/// Turns library content (<see cref="CollectionSpecificationDefinition"/>) into a protocol design's
/// <see cref="CollectionSpec"/> for one tenant (ADR-2503). Each Biomedical Concept C-code resolves to the tenant's
/// concept version and each terminology reference to its pinned code-system version (and codelist, when one is named).
/// Nothing is guessed: a concept, version, codelist, answer-type compatibility check, or Concept Registry lookup
/// failure is reported per item and blocks instantiation (<c>WORK-FEAT-732</c>).
/// </summary>
public static class CollectionSpecificationInstantiator
{
    /// <summary>
    /// Instantiates <paramref name="definition"/> as the design element <paramref name="specId"/>. Item ids become
    /// <c>{specId}.{itemId}</c>, so the same library item can be used more than once in one design.
    /// </summary>
    public static async Task<CollectionSpecInstantiation> InstantiateAsync(
        CollectionSpecificationDefinition definition,
        string specId,
        IConceptRegistry registry,
        TenantId tenant,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(registry);
        if (string.IsNullOrEmpty(specId) || !CollectionSpecificationJson.IsItemId(specId))
        {
            return new(null, [$"'{specId}' is not a valid specification id: it must start with a letter and hold up to {CollectionSpecificationJson.MaxItemIdLength} characters: letters, digits, '_', '-', ':' or '.'."]);
        }

        var problems = new List<string>();
        var items = new List<CollectionItem>(definition.Items.Count);
        foreach (var item in definition.Items)
        {
            int itemProblemsBefore = problems.Count;
            ConceptVersionView? concept = await ResolveConceptFailClosedAsync(
                item,
                registry,
                tenant,
                problems,
                cancellationToken).ConfigureAwait(false);

            TerminologyBinding? binding = null;
            if (item.Terminology is { } reference)
            {
                binding = await ResolveTerminologyFailClosedAsync(
                    item.Id,
                    reference,
                    registry,
                    tenant,
                    problems,
                    cancellationToken).ConfigureAwait(false);
            }

            if (concept is not null)
            {
                IReadOnlyList<FormAssuranceDiagnostic> compatibilityDiagnostics =
                    FormAssuranceValidator.ValidateBindingCompatibility(
                        item.Id,
                        item.AnswerType,
                        item.Unit,
                        item.Terminology is not null,
                        concept);

                foreach (FormAssuranceDiagnostic diagnostic in compatibilityDiagnostics)
                {
                    problems.Add(diagnostic.Message);
                }
            }

            if (concept is not null && (item.Terminology is null || binding is not null) && problems.Count == itemProblemsBefore)
            {
                items.Add(new CollectionItem(
                    Id: $"{specId}.{item.Id}",
                    Concept: concept.Concept,
                    Unit: item.Unit,
                    Terminology: binding,
                    Required: item.Required,
                    ValueKind: item.AnswerType));
            }
        }

        return problems.Count > 0
            ? new(null, problems)
            : new(new CollectionSpec(specId, definition.Name, items), problems);
    }

    private static async Task<ConceptVersionView?> ResolveConceptFailClosedAsync(
        CollectionItemDefinition item,
        IConceptRegistry registry,
        TenantId tenant,
        List<string> problems,
        CancellationToken cancellationToken)
    {
        try
        {
            ConceptVersionView? concept = await registry
                .FindBiomedicalConceptAsync(tenant, item.BiomedicalConcept, cancellationToken)
                .ConfigureAwait(false);
            if (concept is null)
            {
                problems.Add($"Item '{item.Id}': the Concept Registry has no Biomedical Concept {item.BiomedicalConcept}.");
            }

            return concept;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            problems.Add($"Item '{item.Id}': Concept Registry lookup failed for {item.BiomedicalConcept} — certification blocked ({ex.Message}).");
            return null;
        }
    }

    private static async Task<TerminologyBinding?> ResolveTerminologyFailClosedAsync(
        string itemId,
        TerminologyReference reference,
        IConceptRegistry registry,
        TenantId tenant,
        List<string> problems,
        CancellationToken cancellationToken)
    {
        try
        {
            var version = await registry
                .FindCodeSystemVersionAsync(tenant, reference.CodeSystem, reference.Version, cancellationToken)
                .ConfigureAwait(false);
            if (version is null)
            {
                problems.Add($"Item '{itemId}': the Concept Registry has no version {reference.Version} of {reference.CodeSystem}.");
                return null;
            }

            if (reference.Codelist is { } codelist)
            {
                var entries = await registry
                    .GetGroupAsync(tenant, version.Id, codelist, cancellationToken)
                    .ConfigureAwait(false);
                if (entries.Count == 0)
                {
                    problems.Add($"Item '{itemId}': {reference.CodeSystem} version {reference.Version} has no codelist {codelist}.");
                    return null;
                }
            }

            return new TerminologyBinding(version.Id, reference.Codelist);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            problems.Add($"Item '{itemId}': terminology lookup failed for {reference.CodeSystem}@{reference.Version} — certification blocked ({ex.Message}).");
            return null;
        }
    }
}
