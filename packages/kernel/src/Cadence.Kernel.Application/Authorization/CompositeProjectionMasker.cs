using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Commands;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Lineage;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.References;

namespace Cadence.Kernel.Application.Authorization;

/// <summary>
/// Evaluates visibility independently for every nested and referenced resource inside composite clinical read
/// representations (CORE-FEAT-730): observation assertions, locks, audit references, form references, non-governing
/// effective protocol versions, and lineage dependents.
/// </summary>
public interface ICompositeProjectionMasker
{
    /// <summary>
    /// Independently evaluates every nested assertion, lock, audit entry, and form reference in <paramref name="record"/>
    /// against <see cref="INodeVisibility"/> and returns a projected copy containing only authorized nested elements.
    /// </summary>
    Task<ObservationRecord> ProjectObservationAsync(
        TenantId tenant,
        Actor reader,
        ObservationRecord record,
        CancellationToken cancellationToken);

    /// <summary>
    /// Independently evaluates every <see cref="EffectiveVersion"/> against <see cref="INodeVisibility"/> and returns
    /// only those versions <paramref name="reader"/> is authorized to see.
    /// </summary>
    Task<IReadOnlyList<EffectiveVersion>> FilterEffectiveVersionsAsync(
        TenantId tenant,
        Actor reader,
        IReadOnlyList<EffectiveVersion> versions,
        CancellationToken cancellationToken);

    /// <summary>
    /// Projects a <see cref="DependentsReport"/> so restricted (masked) dependents are excluded and every group
    /// <see cref="DependentGroup.Count"/> and <see cref="DependentsReport.Total"/> reflect only authorized objects.
    /// </summary>
    DependentsReport ProjectAuthorizedDependents(DependentsReport report);
}

/// <summary>Default kernel implementation of <see cref="ICompositeProjectionMasker"/>.</summary>
public sealed class CompositeProjectionMasker(INodeVisibility visibility) : ICompositeProjectionMasker
{
    /// <inheritdoc />
    public async Task<ObservationRecord> ProjectObservationAsync(
        TenantId tenant,
        Actor reader,
        ObservationRecord record,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(record);

        var nestedNodes = new HashSet<NodeRef>();
        foreach (var assertion in record.Assertions)
        {
            nestedNodes.Add(NodeRef.For(assertion.AssertionId));
            nestedNodes.Add(assertion.Target.Unversioned());
            if (assertion.RetractedBy is { } retractedBy)
            {
                nestedNodes.Add(NodeRef.For(retractedBy));
            }
        }

        foreach (var lockView in record.Locks)
        {
            nestedNodes.Add(NodeRef.For(lockView.LockId));
            nestedNodes.Add(lockView.Scope.Unversioned());
        }

        if (record.CollectionInstanceId is { IsEmpty: false } formId)
        {
            nestedNodes.Add(NodeRef.For(formId));
        }

        var auditNodeRefs = new Dictionary<long, NodeRef>();
        foreach (var audit in record.Audit)
        {
            if (NodeRef.TryParse(audit.Subject, out var subjectRef))
            {
                var unversioned = subjectRef.Unversioned();
                auditNodeRefs[audit.Sequence] = unversioned;
                nestedNodes.Add(unversioned);
            }
        }

        if (nestedNodes.Count == 0)
        {
            return record;
        }

        var masks = await visibility.MaskAsync(tenant, reader, nestedNodes, cancellationToken).ConfigureAwait(false);
        if (masks.Count == 0)
        {
            return record;
        }

        bool IsVisible(NodeRef node) => !masks.ContainsKey(node.Unversioned());

        var hiddenAssertionCount = 0;
        var visibleAssertions = new List<AssertionView>(record.Assertions.Count);
        foreach (var assertion in record.Assertions)
        {
            if (IsVisible(NodeRef.For(assertion.AssertionId)) && IsVisible(assertion.Target))
            {
                if (assertion.RetractedBy is { } retractor && !IsVisible(NodeRef.For(retractor)))
                {
                    visibleAssertions.Add(assertion with { RetractedBy = null, RetractedAt = null });
                }
                else
                {
                    visibleAssertions.Add(assertion);
                }
            }
            else
            {
                hiddenAssertionCount++;
            }
        }

        var hiddenLockCount = 0;
        var visibleLocks = new List<LockView>(record.Locks.Count);
        foreach (var lockView in record.Locks)
        {
            if (IsVisible(NodeRef.For(lockView.LockId)) && IsVisible(lockView.Scope))
            {
                visibleLocks.Add(lockView);
            }
            else
            {
                hiddenLockCount++;
            }
        }

        var visibleAudit = new List<ObservationAuditView>(record.Audit.Count);
        foreach (var audit in record.Audit)
        {
            if (auditNodeRefs.TryGetValue(audit.Sequence, out var subjectRef) && !IsVisible(subjectRef))
            {
                continue;
            }

            if ((hiddenAssertionCount > 0 || hiddenLockCount > 0)
                && string.Equals(audit.Subject, "Assertion", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            visibleAudit.Add(audit);
        }

        var formMasked = record.CollectionInstanceId is { IsEmpty: false } cid && !IsVisible(NodeRef.For(cid));
        return record with
        {
            Assertions = visibleAssertions,
            Locks = visibleLocks,
            Audit = visibleAudit,
            CollectionInstanceId = formMasked ? null : record.CollectionInstanceId,
            ItemId = formMasked ? null : record.ItemId,
            ExpectedValueKind = formMasked ? null : record.ExpectedValueKind,
            ExpectedUnit = formMasked ? null : record.ExpectedUnit,
            ExpectedCodeSystemVersionId = formMasked ? null : record.ExpectedCodeSystemVersionId,
            ExpectedCodelist = formMasked ? null : record.ExpectedCodelist,
            ExpectedCodelistOptions = formMasked ? null : record.ExpectedCodelistOptions,
        };
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<EffectiveVersion>> FilterEffectiveVersionsAsync(
        TenantId tenant,
        Actor reader,
        IReadOnlyList<EffectiveVersion> versions,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(versions);
        if (versions.Count == 0)
        {
            return [];
        }

        var nodes = versions.Select(v => NodeRef.For(v.ProtocolVersionId)).Distinct().ToList();
        var masks = await visibility.MaskAsync(tenant, reader, nodes, cancellationToken).ConfigureAwait(false);
        if (masks.Count == 0)
        {
            return versions;
        }

        return [.. versions.Where(v => !masks.ContainsKey(NodeRef.For(v.ProtocolVersionId)))];
    }

    /// <inheritdoc />
    public DependentsReport ProjectAuthorizedDependents(DependentsReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        var authorizedGroups = new List<DependentGroup>(report.Groups.Count);
        var authorizedTotal = 0;

        foreach (var group in report.Groups)
        {
            var visibleObjects = group.Objects.Where(o => o.Mask is null && o.Ref is not null).ToList();
            if (visibleObjects.Count == 0)
            {
                continue;
            }

            authorizedGroups.Add(new DependentGroup(group.Kind, visibleObjects.Count, visibleObjects));
            authorizedTotal += visibleObjects.Count;
        }

        return report with
        {
            Groups = authorizedGroups,
            Total = authorizedTotal,
        };
    }
}
