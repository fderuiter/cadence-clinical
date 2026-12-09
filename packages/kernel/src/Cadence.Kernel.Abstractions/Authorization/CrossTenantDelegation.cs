using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Commands;
using Cadence.Kernel.References;

namespace Cadence.Kernel.Authorization;

/// <summary>
/// A trust relationship between two tenants (CORE-FEAT-729, ADR-PLATFORM-20261209-cross-tenant-delegation-and-deferred-workload-reauthorization).
/// Tenant linkage establishes topology only and grants zero operations by itself.
/// </summary>
/// <param name="SourceTenantId">Tenant from which the delegated principal originates.</param>
/// <param name="TargetTenantId">Tenant owning the protected clinical resources.</param>
/// <param name="Active">Whether the link is currently active.</param>
/// <param name="LinkedAt">Instant when the link was established.</param>
public sealed record TenantLink(
    TenantId SourceTenantId,
    TenantId TargetTenantId,
    bool Active,
    DateTimeOffset LinkedAt);

/// <summary>
/// An explicit, revocable cross-tenant delegation bound to a source tenant, target tenant, delegate principal,
/// parent grant in the target tenant, allowed capabilities, target scope, and validity window (CORE-FEAT-729).
/// </summary>
/// <param name="DelegationId">Unique delegation identifier.</param>
/// <param name="SourceTenantId">Tenant of the delegated principal.</param>
/// <param name="TargetTenantId">Tenant owning the delegated scope and parent grant.</param>
/// <param name="Delegate">The principal in <paramref name="SourceTenantId"/> granted delegated authority.</param>
/// <param name="ParentGrantId">The delegator's parent grant in <paramref name="TargetTenantId"/> (must hold <c>WithGrantOption</c>).</param>
/// <param name="AllowedCapabilities">Explicit capability tokens admitted by this delegation.</param>
/// <param name="TargetScope">Target scope within <paramref name="TargetTenantId"/> covered by this delegation.</param>
/// <param name="ValidFrom">Inclusive start of the delegation validity window.</param>
/// <param name="ValidTo">Optional exclusive end of the delegation validity window.</param>
/// <param name="RevokedAt">Optional revocation instant; once set and <c>&lt;= at</c>, access terminates immediately.</param>
public sealed record CrossTenantDelegation(
    Guid DelegationId,
    TenantId SourceTenantId,
    TenantId TargetTenantId,
    Actor Delegate,
    GrantId ParentGrantId,
    IReadOnlySet<string> AllowedCapabilities,
    AuthorityScope TargetScope,
    DateTimeOffset ValidFrom,
    DateTimeOffset? ValidTo = null,
    DateTimeOffset? RevokedAt = null)
{
    /// <summary>True when this delegation is unrevoked and active at <paramref name="at"/>.</summary>
    public bool IsActiveAt(DateTimeOffset at) =>
        at >= ValidFrom
        && (ValidTo is null || at < ValidTo.Value)
        && (RevokedAt is null || at < RevokedAt.Value);
}

/// <summary>
/// A cross-tenant authorization query evaluated by <c>ICrossTenantDelegationEvaluator</c> (CORE-FEAT-729).
/// </summary>
/// <param name="Principal">The principal attempting the cross-tenant operation.</param>
/// <param name="SourceTenantId">The principal's home tenant.</param>
/// <param name="TargetTenantId">The target tenant owning <paramref name="Resource"/>.</param>
/// <param name="Capability">The requested operation capability.</param>
/// <param name="Resource">The protected resource in <paramref name="TargetTenantId"/>.</param>
/// <param name="At">Valid time at which authority is evaluated (from <see cref="Time.IClock"/>).</param>
/// <param name="KnownAt">Transaction time at which authority is evaluated (from <see cref="Time.IClock"/>).</param>
public sealed record CrossTenantAuthorizationRequest(
    Actor Principal,
    TenantId SourceTenantId,
    TenantId TargetTenantId,
    Capability Capability,
    NodeRef Resource,
    DateTimeOffset At,
    DateTimeOffset KnownAt);

/// <summary>Read store for tenant links and explicit <see cref="CrossTenantDelegation"/> records.</summary>
public interface ICrossTenantDelegationStore
{
    /// <summary>True when an active <see cref="TenantLink"/> connects <paramref name="sourceTenant"/> and <paramref name="targetTenant"/>.</summary>
    Task<bool> AreTenantsLinkedAsync(TenantId sourceTenant, TenantId targetTenant, CancellationToken cancellationToken);

    /// <summary>Returns explicit cross-tenant delegations issued to <paramref name="delegateActor"/> from <paramref name="sourceTenant"/> into <paramref name="targetTenant"/>.</summary>
    Task<IReadOnlyList<CrossTenantDelegation>> FindDelegationsAsync(
        TenantId sourceTenant,
        TenantId targetTenant,
        Actor delegateActor,
        CancellationToken cancellationToken);
}
