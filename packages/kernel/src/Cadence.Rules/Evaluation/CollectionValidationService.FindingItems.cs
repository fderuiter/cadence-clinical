using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Validation;
using Cadence.Rules.Packs;

namespace Cadence.Rules.Evaluation;

/// <content>Which item of a form a rule violation is about.</content>
public sealed partial class CollectionValidationService
{
    /// <summary>
    /// The form item a violation is about: the item the rule declares (<c>applicability.variable</c>) when the form has it,
    /// otherwise the first item its condition reads. Previews and recorded findings share it, so both name the same item.
    /// </summary>
    private static string? ResolvePrimaryItemId(IndexedCollectionForm form, Rule? rule, ReadOnlySpan<RuleObservedValue> observed) =>
        ResolveDeclaredItemId(form, rule?.Applicability.Variable) ?? ResolveConditionItemId(form, observed);

    private static string? ResolveDeclaredItemId(IndexedCollectionForm form, string? declared)
    {
        if (string.IsNullOrWhiteSpace(declared))
        {
            return null;
        }

        var stripped = TryStripSpecPrefix(declared, form.CollectionSpecId, out var bare) ? bare : null;
        string? match = null;
        for (var i = 0; i < form.Items.Count; i++)
        {
            var itemId = form.Items[i].Id;
            if (string.Equals(itemId, declared, StringComparison.Ordinal))
            {
                match = itemId;
                break;
            }

            if (stripped is not null && string.Equals(itemId, stripped, StringComparison.Ordinal))
            {
                match = itemId;
            }
        }

        return match is not null && match.Length <= FindingTarget.MaxNameLength ? match : null;
    }

    private static string? ResolveConditionItemId(IndexedCollectionForm form, ReadOnlySpan<RuleObservedValue> observed)
    {
        for (var i = 0; i < observed.Length; i++)
        {
            var variable = observed[i].Variable;
            if (form.OwnValues.ContainsKey(variable))
            {
                return variable;
            }

            if (TryStripSpecPrefix(variable, form.CollectionSpecId, out var stripped) && form.OwnValues.ContainsKey(stripped))
            {
                return stripped;
            }
        }

        if (form.Items.Count > 0)
        {
            return form.Items[0].Id;
        }

        var fallback = observed.Length > 0 ? observed[0].Variable : null;
        return fallback is not null && fallback.Length <= FindingTarget.MaxNameLength ? fallback : null;
    }

    /// <summary>The item each unresolved finding of the study is on, by the rule and record that raised it.</summary>
    private async Task<Dictionary<(string PackKey, string RuleId, string Dataset, string RecordKey), string?>> ListUnresolvedVariablesAsync(
        TenantId tenant, StudyId studyId, FindingPage firstPage, CancellationToken cancellationToken)
    {
        var unresolved = new Dictionary<(string PackKey, string RuleId, string Dataset, string RecordKey), string?>();
        var page = firstPage;
        var read = 0;
        while (true)
        {
            foreach (var finding in page.Findings.Where(f => f.Status != FindingStatus.Resolved && f.Target.Kind == FindingTargetKind.DatasetRecord))
            {
                unresolved.TryAdd((finding.PackKey, finding.RuleId, finding.Target.Dataset, finding.Target.Key), finding.Target.Variable);
            }

            read += page.Findings.Count;
            if (page.Findings.Count == 0 || read >= page.Total)
            {
                return unresolved;
            }

            page = await findings.ListAsync(
                tenant,
                new FindingQuery(studyId) { Stage = ValidationStage.Collection, Skip = read, Take = FindingQuery.MaxTake },
                cancellationToken).ConfigureAwait(false);
        }
    }
}
