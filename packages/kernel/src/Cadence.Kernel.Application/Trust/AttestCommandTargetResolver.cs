using System;

using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Commands;
using Cadence.Kernel.References;

namespace Cadence.Kernel.Application.Trust;

/// <summary>
/// Resolves the target <see cref="NodeRef"/> for authorization denial explanations on <see cref="Attest"/> commands,
/// preferring the explicit evidence target, then the unversioned scope, then the tenant.
/// </summary>
internal sealed class AttestCommandTargetResolver : ICommandTargetResolver
{
    public bool CanResolve(Type commandType) => commandType == typeof(Attest);

    public NodeRef? ResolveTarget(ICommand command)
    {
        var attest = (Attest)command;
        if (attest.Target is { } evidenceTarget
            && evidenceTarget.Id != Guid.Empty
            && NodeKinds.IsRegistered(evidenceTarget.Kind))
        {
            return new NodeRef(evidenceTarget.Kind, evidenceTarget.Id);
        }

        if (attest.Scope is { } scope)
        {
            return scope.Unversioned();
        }

        return !attest.TenantId.IsEmpty ? NodeRef.For(attest.TenantId) : null;
    }
}
