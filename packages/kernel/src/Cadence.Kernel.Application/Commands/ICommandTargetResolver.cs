using System;

using Cadence.Kernel.Commands;
using Cadence.Kernel.References;

namespace Cadence.Kernel.Application.Commands;

/// <summary>
/// Resolves the target <see cref="NodeRef"/> for authorization denial explanations when a command's target cannot be
/// inferred solely from its <see cref="Authorization.KernelCommandCatalog"/> resource property.
/// </summary>
public interface ICommandTargetResolver
{
    /// <summary>Returns <see langword="true"/> when this resolver handles <paramref name="commandType"/>.</summary>
    bool CanResolve(Type commandType);

    /// <summary>Resolves the target <see cref="NodeRef"/> for <paramref name="command"/>, or <see langword="null"/>.</summary>
    NodeRef? ResolveTarget(ICommand command);
}
