using System;

namespace Cadence.Products.Atlas.Delegation;

/// <summary>
/// Thrown when a Delegation of Authority mutation targets a clinical study or site that is Frozen, Locked,
/// or whose write-lock status cannot be verified (fail-closed <c>423 Locked</c>).
/// </summary>
public sealed class AtlasClinicalScopeLockedException(string message) : InvalidOperationException(message);

/// <summary>
/// Thrown when a Delegation of Authority revocation cannot resolve an active canonical <c>KernelGrantId</c>
/// (<c>404 Not Found</c> when no prior grant exists; <c>409 Conflict</c> when already revoked or unlinked).
/// </summary>
public sealed class AtlasDoaGrantNotFoundException(string message, bool alreadyRevoked = false) : InvalidOperationException(message)
{
    public bool AlreadyRevoked { get; } = alreadyRevoked;
}
