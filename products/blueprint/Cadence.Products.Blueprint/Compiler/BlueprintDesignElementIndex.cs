using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Design;

namespace Cadence.Products.Blueprint.Compiler;

/// <summary>
/// Tells a visit from a form in Kernel's findings. A typed protocol design carries no <c>instanceType</c>, so the
/// findings name changed elements by id alone and the designs being compared say what each id is.
/// </summary>
internal sealed class BlueprintDesignElementIndex
{
    private readonly HashSet<string> _forms = new(StringComparer.Ordinal);
    private readonly HashSet<string> _visits = new(StringComparer.Ordinal);

    private BlueprintDesignElementIndex()
    {
    }

    public static async Task<BlueprintDesignElementIndex> LoadAsync(
        IProtocolVersionReader? reader,
        TenantId tenant,
        ProtocolVersionId amended,
        ProtocolVersionId? baseline,
        CancellationToken cancellationToken)
    {
        var index = new BlueprintDesignElementIndex();
        if (reader is null)
        {
            return index;
        }

        index.Add(await reader.GetDesignAsync(tenant, amended, cancellationToken).ConfigureAwait(false));
        if (baseline is { } baselineId)
        {
            index.Add(await reader.GetDesignAsync(tenant, baselineId, cancellationToken).ConfigureAwait(false));
        }

        return index;
    }

    /// <summary>Whether the element is a form or one of its items.</summary>
    public bool IsForm(string elementId) => _forms.Contains(elementId);

    /// <summary>Whether the element is a scheduled activity or an epoch.</summary>
    public bool IsVisit(string elementId) => _visits.Contains(elementId);

    private void Add(ProtocolDesign? design)
    {
        if (design is null)
        {
            return;
        }

        foreach (Epoch epoch in design.Epochs)
        {
            _visits.Add(epoch.Id);
        }

        foreach (PlannedActivity activity in design.PlannedActivities)
        {
            _visits.Add(activity.Id);
        }

        foreach (CollectionSpec form in design.CollectionSpecs)
        {
            _forms.Add(form.Id);
            foreach (CollectionItem item in form.Items)
            {
                _forms.Add(item.Id);
            }
        }
    }
}
