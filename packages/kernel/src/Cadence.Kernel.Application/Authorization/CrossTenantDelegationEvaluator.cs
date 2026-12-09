using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Explanations;
using Cadence.Kernel.References;

namespace Cadence.Kernel.Application.Authorization;

/// <summary>
/// Evaluates cross-tenant operations by intersecting active <see cref="CrossTenantDelegation"/>s with the delegator's
/// parent grant chain and current policy in the target tenant (CORE-FEAT-729).
/// </summary>
public interface ICrossTenantDelegationEvaluator
{
    /// <summary>Evaluates whether <paramref name="request"/> is permitted under an active cross-tenant delegation.</summary>
    ValueTask<AuthorizationDecision> EvaluateAsync(
        CrossTenantAuthorizationRequest request,
        CancellationToken cancellationToken);
}

/// <summary>Default empty <see cref="ICrossTenantDelegationStore"/> granting zero cross-tenant delegations.</summary>
public sealed class EmptyCrossTenantDelegationStore : ICrossTenantDelegationStore
{
    /// <inheritdoc />
    public Task<bool> AreTenantsLinkedAsync(TenantId sourceTenant, TenantId targetTenant, CancellationToken cancellationToken) =>
        Task.FromResult(false);

    /// <inheritdoc />
    public Task<IReadOnlyList<CrossTenantDelegation>> FindDelegationsAsync(
        TenantId sourceTenant,
        TenantId targetTenant,
        Actor delegateActor,
        CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<CrossTenantDelegation>>([]);
}

/// <summary>
/// Evaluates explicit, scoped cross-tenant delegations (CORE-FEAT-729, ADR-PLATFORM-20261209-cross-tenant-delegation-and-deferred-workload-reauthorization):
/// <list type="number">
/// <item>Same-tenant requests delegate directly to <see cref="IAuthorizationEvaluator"/>.</item>
/// <item>Cross-tenant requests require an active tenant link AND an explicit active <see cref="CrossTenantDelegation"/>
/// matching <c>(SourceTenantId, TargetTenantId, Principal, Capability, TargetScope)</c> at <c>At</c>. Linkage alone
/// grants zero operations.</item>
/// <item>The delegator's <see cref="CrossTenantDelegation.ParentGrantId"/> in <c>TargetTenantId</c> (and its full grant
/// chain) must still be in effect at <c>(At, KnownAt)</c>, hold <c>WithGrantOption</c>, include the requested
/// capability, and cover the resource's <see cref="ScopePath"/>.</item>
/// <item>Blinded evidence nodes (<c>K-AUTH-4</c>) additionally require <c>enrollment.unblind</c> in both the active
/// delegation and the parent grant.</item>
/// <item>Denials always emit the uniform <see cref="AuthorityEvaluator.GrantCondition"/> with zero restricted metadata.</item>
/// </list>
/// </summary>
public sealed class CrossTenantDelegationEvaluator(
    ICrossTenantDelegationStore delegationStore,
    IAuthorityStore authorityStore,
    IAuthorizationEvaluator sameTenantEvaluator) : ICrossTenantDelegationEvaluator
{
    private const string EnrollmentUnblindToken = "enrollment.unblind";

    /// <inheritdoc />
    public async ValueTask<AuthorizationDecision> EvaluateAsync(
        CrossTenantAuthorizationRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.SourceTenantId == request.TargetTenantId)
        {
            return await sameTenantEvaluator.EvaluateAsync(
                new AuthorizationRequest(
                    request.Principal,
                    request.TargetTenantId,
                    request.Capability,
                    request.Resource,
                    request.At,
                    request.KnownAt),
                cancellationToken).ConfigureAwait(false);
        }

        if (request.Principal.Kind == ActorKind.AutomationAgent && request.Principal.RequestedBy is null)
        {
            return UniformDeny();
        }

        if (!await delegationStore.AreTenantsLinkedAsync(request.SourceTenantId, request.TargetTenantId, cancellationToken).ConfigureAwait(false))
        {
            return UniformDeny();
        }

        var delegations = await delegationStore.FindDelegationsAsync(
            request.SourceTenantId,
            request.TargetTenantId,
            request.Principal.AsIdentity(),
            cancellationToken).ConfigureAwait(false);
        var activeDelegations = delegations
            .Where(d => d.SourceTenantId == request.SourceTenantId
                && d.TargetTenantId == request.TargetTenantId
                && d.Delegate == request.Principal.AsIdentity()
                && d.IsActiveAt(request.At)
                && d.AllowedCapabilities.Contains(request.Capability.Token))
            .ToList();
        if (activeDelegations.Count == 0)
        {
            return UniformDeny();
        }

        var resourcePath = await authorityStore.PathOfAsync(request.TargetTenantId, request.Resource, cancellationToken).ConfigureAwait(false);
        var coveringDelegations = activeDelegations
            .Where(d => d.TargetScope.Covers(resourcePath))
            .ToList();
        if (coveringDelegations.Count == 0)
        {
            return UniformDeny();
        }

        var requiresUnblind = await RequiresUnblindAsync(request, cancellationToken).ConfigureAwait(false);

        var parentIds = coveringDelegations.Select(d => d.ParentGrantId).Distinct().ToList();
        var parentGrants = await authorityStore.FindGrantsAsync(request.TargetTenantId, parentIds, cancellationToken).ConfigureAwait(false);
        var activeParents = parentGrants.Values
            .Where(g => g.WithGrantOption && g.IsInEffect(request.At, request.KnownAt))
            .ToList();
        if (activeParents.Count == 0)
        {
            return UniformDeny();
        }

        var validParentChainIds = await GrantChain.FilterInEffectAsync(
            authorityStore,
            request.TargetTenantId,
            activeParents,
            request.At,
            request.KnownAt,
            cancellationToken).ConfigureAwait(false);

        var roleIds = activeParents
            .Where(g => g.RoleId is not null)
            .Select(g => g.RoleId!.Value)
            .Distinct()
            .ToList();
        var rolesById = roleIds.Count == 0
            ? new Dictionary<RoleId, Role>()
            : (await authorityStore.RolesAsync(request.TargetTenantId, roleIds, cancellationToken).ConfigureAwait(false))
                .ToDictionary(r => r.Id);

        foreach (var delegation in coveringDelegations)
        {
            if (!parentGrants.TryGetValue(delegation.ParentGrantId, out var parent))
            {
                continue;
            }

            if (!parent.WithGrantOption || !validParentChainIds.Contains(parent.Id))
            {
                continue;
            }

            if (!parent.Scope.Covers(resourcePath))
            {
                continue;
            }

            if (!ParentHoldsCapability(parent, request.Capability.Token, rolesById))
            {
                continue;
            }

            if (requiresUnblind
                && (!delegation.AllowedCapabilities.Contains(EnrollmentUnblindToken)
                    || !ParentHoldsCapability(parent, EnrollmentUnblindToken, rolesById)))
            {
                continue;
            }

            return AuthorizationDecision.Permit(
                reason: null,
                EvaluatedCondition.Satisfied(
                    AuthorityEvaluator.GrantCondition,
                    $"Active cross-tenant delegation {delegation.DelegationId:D} intersected with parent grant {parent.Id}.",
                    NodeRef.For(parent.Id)));
        }

        return UniformDeny();
    }

    private async Task<bool> RequiresUnblindAsync(CrossTenantAuthorizationRequest request, CancellationToken cancellationToken)
    {
        if (string.Equals(request.Capability.Token, EnrollmentUnblindToken, StringComparison.Ordinal))
        {
            return false;
        }

        var unversioned = request.Resource.Unversioned();
        if (unversioned.Kind is not (NodeKinds.Observation or NodeKinds.ValidationFinding or NodeKinds.Assertion or NodeKinds.FormQuery))
        {
            return false;
        }

        var classified = await authorityStore.InspectEvidenceNodesAsync(
            request.TargetTenantId,
            [unversioned],
            cancellationToken).ConfigureAwait(false);
        return classified.TryGetValue(unversioned, out var info) && info.IsBlinded;
    }

    private static bool ParentHoldsCapability(Grant parent, string capabilityToken, IReadOnlyDictionary<RoleId, Role> rolesById)
    {
        if (string.Equals(parent.Capability, capabilityToken, StringComparison.Ordinal))
        {
            return true;
        }

        return parent.RoleId is { } roleId
            && rolesById.TryGetValue(roleId, out var role)
            && role.Capabilities.Contains(capabilityToken);
    }

    private static AuthorizationDecision UniformDeny() =>
        AuthorizationDecision.Deny(
            "No active grant or cross-tenant delegation covers this operation.",
            EvaluatedCondition.Unsatisfied(
                AuthorityEvaluator.GrantCondition,
                "Hold an active grant or explicit cross-tenant delegation covering this operation and scope."));
}
