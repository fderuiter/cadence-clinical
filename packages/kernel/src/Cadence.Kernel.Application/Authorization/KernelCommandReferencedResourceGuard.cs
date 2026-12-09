using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Commands;
using Cadence.Kernel.References;

namespace Cadence.Kernel.Application.Authorization;

/// <summary>
/// Validates that every protected referenced entity named by a kernel command is within the caller's effective scope
/// before the command handler runs or commits any state change (PLAT-FEAT-702). Out-of-scope references fail with
/// <see cref="KernelErrors.ReferencedResourceNotFound"/> so callers receive zero existence signal.
/// </summary>
public interface ICommandReferencedResourceGuard
{
    /// <summary>Returns <c>null</c> when all protected referenced entities are within <paramref name="actor"/>'s effective scope; otherwise returns a uniform refusal error.</summary>
    Task<KernelError?> CheckAsync(Actor actor, ICommand command, CancellationToken cancellationToken);
}

/// <summary>Default kernel implementation of <see cref="ICommandReferencedResourceGuard"/> backed by <see cref="INodeVisibility"/>.</summary>
public sealed class KernelCommandReferencedResourceGuard(INodeVisibility visibility) : ICommandReferencedResourceGuard
{
    /// <summary>Extracts the protected secondary/referenced entities that must be within effective scope for <paramref name="command"/>.</summary>
    public static IReadOnlyList<NodeRef> ExtractReferencedResources(ICommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return command switch
        {
            LinkSiteToStudy link => [NodeRef.For(link.SiteId)],
            ForkProtocolVersion fork => [NodeRef.For(fork.ParentVersionId)],
            CorrectObservation correct => [NodeRef.For(correct.ObservationId)],
            VerifyObservation verify => [NodeRef.For(verify.ObservationId)],
            ReviewObservation review => [NodeRef.For(review.ObservationId)],
            RetractAssertion retract => [NodeRef.For(retract.RetractedId)],
            _ => [],
        };
    }

    /// <inheritdoc />
    public async Task<KernelError?> CheckAsync(Actor actor, ICommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        // Host-local module projection operator (svc:execution-queries) mirrors FormQuery steps into kernel
        // assertions after the originating user command has already been authorized and scoped to the enrollment.
        // It operates via host-local operator capability without a row in kernel.grants.
        if (actor == KernelAuthorityOptions.ExecutionQueryProjectionOperator && command is RetractAssertion)
        {
            return null;
        }

        var referenced = ExtractReferencedResources(command);
        if (referenced.Count == 0)
        {
            return null;
        }

        var masks = await visibility.MaskAsync(command.TenantId, actor, referenced, cancellationToken).ConfigureAwait(false);
        return referenced.Any(r => masks.ContainsKey(r) || masks.ContainsKey(r.Unversioned()))
            ? KernelErrors.ReferencedResourceNotFound
            : null;
    }
}
