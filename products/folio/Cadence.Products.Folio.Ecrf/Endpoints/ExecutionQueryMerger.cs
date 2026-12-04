using System;
using System.Collections.Generic;
using System.Linq;

using Cadence.Kernel;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.References;
using Cadence.Products.Folio.Ecrf.Domain;

namespace Cadence.Products.Folio.Ecrf.Endpoints;

internal static class ExecutionQueryMerger
{
    internal static (int OpenCount, int AnsweredCount) Merge(
        IReadOnlySet<AssertionId> activeQueryAssertionIds,
        IReadOnlySet<AssertionId>? answeredQueryAssertionIds,
        IReadOnlyCollection<(Guid KernelQueryId, FormQueryStatus Status)> executionQueries)
    {
        var ownedKernelIds = executionQueries.Select(q => AssertionId.FromGuid(q.KernelQueryId)).ToHashSet();
        var unownedActiveCount = 0;
        var unownedAnsweredCount = 0;
        foreach (var assertionId in activeQueryAssertionIds)
        {
            if (ownedKernelIds.Contains(assertionId))
            {
                continue;
            }

            unownedActiveCount++;
            if (answeredQueryAssertionIds?.Contains(assertionId) ?? false)
            {
                unownedAnsweredCount++;
            }
        }

        var kernelOpen = unownedActiveCount - unownedAnsweredCount;
        var execOpen = executionQueries.Count(q => q.Status == FormQueryStatus.Open);
        var execAnswered = executionQueries.Count(q => q.Status == FormQueryStatus.Answered);
        return (kernelOpen + execOpen, unownedAnsweredCount + execAnswered);
    }

    internal static (int OpenCount, int AnsweredCount) Merge(
        IReadOnlyList<AssertionView> kernelAssertions,
        IReadOnlyCollection<(Guid KernelQueryId, FormQueryStatus Status)> executionQueries)
    {
        var ownedKernelIds = executionQueries.Select(q => q.KernelQueryId).ToHashSet();
        var kernelActiveIds = kernelAssertions
            .Where(a => a.Kind == AssertionKind.Queried
                && a.RetractedAt is null
                && !ownedKernelIds.Contains(a.AssertionId.Value))
            .Select(a => a.AssertionId.Value)
            .ToHashSet();
        var kernelAnsweredIds = kernelActiveIds.Count == 0
            ? []
            : kernelAssertions
                .Where(a => a.Kind == AssertionKind.QueryAnswered
                    && a.RetractedAt is null
                    && a.Target.Kind == NodeKinds.Assertion
                    && kernelActiveIds.Contains(a.Target.Id))
                .Select(a => a.Target.Id)
                .ToHashSet();
        var kernelOpen = kernelActiveIds.Count - kernelAnsweredIds.Count;
        var kernelAnswered = kernelAnsweredIds.Count;
        var execOpen = executionQueries.Count(q => q.Status == FormQueryStatus.Open);
        var execAnswered = executionQueries.Count(q => q.Status == FormQueryStatus.Answered);
        return (kernelOpen + execOpen, kernelAnswered + execAnswered);
    }
}
