using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Protocol;

namespace Cadence.Kernel.Application.Authorization;

/// <summary>
/// Bounded read-only memoization scope for <see cref="IAuthorityStore"/> lookups within a single streaming export
/// request where grants, roles, qualifications, and structural scope paths are invariant across initial capability
/// probing, snapshot projection, visibility masking, and export audit recording.
/// </summary>
public sealed class AuthorityReadScope : IDisposable
{
    private static readonly AsyncLocal<AuthorityReadScope?> CurrentScope = new();

    private readonly Lock _sync = new();
    private readonly AuthorityReadScope? _previous;
    private readonly Dictionary<Actor, IReadOnlyList<Grant>> _grantsByActor = [];
    private readonly Dictionary<RoleId, Role?> _rolesById = [];
    private readonly Dictionary<Actor, IReadOnlyList<Qualification>> _qualificationsByActor = [];
    private Dictionary<string, IReadOnlyList<QualificationRequirement>>? _requirementsByCapability;
    private readonly Dictionary<(string Kind, Guid Id), ScopePath> _paths = [];
    private readonly Dictionary<ProtocolVersionId, int?> _protocolNumbers = [];
    private bool _disposed;

    private AuthorityReadScope(TenantId tenant, AuthorityReadScope? previous)
    {
        Tenant = tenant;
        _previous = previous;
    }

    /// <summary>Gets the tenant bound to this read scope.</summary>
    public TenantId Tenant { get; }

    /// <summary>Begins an <see cref="AuthorityReadScope"/> bound to <paramref name="tenant"/> on the current async flow.</summary>
    public static AuthorityReadScope Begin(TenantId tenant)
    {
        var scope = new AuthorityReadScope(tenant, CurrentScope.Value);
        CurrentScope.Value = scope;
        return scope;
    }

    /// <summary>Returns the active <see cref="AuthorityReadScope"/> when bound to <paramref name="tenant"/>; otherwise <see langword="null"/>.</summary>
    public static AuthorityReadScope? Current(TenantId tenant) =>
        CurrentScope.Value is { _disposed: false } scope && scope.Tenant == tenant ? scope : null;

    /// <summary>Attempts to read cached grants held by <paramref name="actor"/>.</summary>
    public bool TryGetGrants(Actor actor, out IReadOnlyList<Grant> grants)
    {
        ArgumentNullException.ThrowIfNull(actor);
        lock (_sync)
        {
            if (_grantsByActor.TryGetValue(actor, out var found))
            {
                grants = found;
                return true;
            }
        }

        grants = [];
        return false;
    }

    /// <summary>Stores grants held by <paramref name="actor"/>.</summary>
    public void SetGrants(Actor actor, IReadOnlyList<Grant> grants)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(grants);
        lock (_sync)
        {
            _grantsByActor[actor] = grants;
        }
    }

    /// <summary>Attempts to read a cached role lookup (including negative hits when <paramref name="role"/> is <see langword="null"/>).</summary>
    public bool TryGetRole(RoleId roleId, out Role? role)
    {
        lock (_sync)
        {
            return _rolesById.TryGetValue(roleId, out role);
        }
    }

    /// <summary>Stores resolved roles for <paramref name="queriedIds"/>.</summary>
    public void SetRoles(IReadOnlyCollection<RoleId> queriedIds, IReadOnlyList<Role> found)
    {
        ArgumentNullException.ThrowIfNull(queriedIds);
        ArgumentNullException.ThrowIfNull(found);
        var byId = found.ToDictionary(r => r.Id);
        lock (_sync)
        {
            foreach (var id in queriedIds)
            {
                _rolesById[id] = byId.GetValueOrDefault(id);
            }
        }
    }

    /// <summary>Attempts to read cached qualifications held by <paramref name="actor"/>.</summary>
    public bool TryGetQualifications(Actor actor, out IReadOnlyList<Qualification> qualifications)
    {
        ArgumentNullException.ThrowIfNull(actor);
        lock (_sync)
        {
            if (_qualificationsByActor.TryGetValue(actor, out var found))
            {
                qualifications = found;
                return true;
            }
        }

        qualifications = [];
        return false;
    }

    /// <summary>Stores qualifications held by <paramref name="actor"/>.</summary>
    public void SetQualifications(Actor actor, IReadOnlyList<Qualification> qualifications)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(qualifications);
        lock (_sync)
        {
            _qualificationsByActor[actor] = qualifications;
        }
    }

    /// <summary>Attempts to read cached qualification requirements for <paramref name="capability"/>.</summary>
    public bool TryGetQualificationRequirements(string capability, out IReadOnlyList<QualificationRequirement> requirements)
    {
        ArgumentNullException.ThrowIfNull(capability);
        lock (_sync)
        {
            if (_requirementsByCapability is not null)
            {
                requirements = _requirementsByCapability.TryGetValue(capability, out var found) ? found : [];
                return true;
            }
        }

        requirements = [];
        return false;
    }

    /// <summary>Populates all qualification requirements in the tenant grouped by capability.</summary>
    public void SetAllQualificationRequirements(IReadOnlyList<QualificationRequirement> allTenantRequirements)
    {
        ArgumentNullException.ThrowIfNull(allTenantRequirements);
        var grouped = allTenantRequirements
            .GroupBy(r => r.Capability, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<QualificationRequirement>)g.ToList(), StringComparer.Ordinal);
        lock (_sync)
        {
            _requirementsByCapability = grouped;
        }
    }

    /// <summary>Attempts to read a cached structural <see cref="ScopePath"/> for <c>(kind, id)</c>.</summary>
    public bool TryGetPath(string kind, Guid id, out ScopePath path)
    {
        ArgumentNullException.ThrowIfNull(kind);
        lock (_sync)
        {
            if (_paths.TryGetValue((kind, id), out var found))
            {
                path = found;
                return true;
            }
        }

        path = ScopePath.TenantWide;
        return false;
    }

    /// <summary>Stores a structural <see cref="ScopePath"/> for <c>(kind, id)</c>.</summary>
    public void SetPath(string kind, Guid id, ScopePath path)
    {
        ArgumentNullException.ThrowIfNull(kind);
        ArgumentNullException.ThrowIfNull(path);
        lock (_sync)
        {
            _paths[(kind, id)] = path;
        }
    }

    /// <summary>Attempts to read a cached protocol version number lookup.</summary>
    public bool TryGetProtocolVersionNumber(ProtocolVersionId versionId, out int? number)
    {
        lock (_sync)
        {
            return _protocolNumbers.TryGetValue(versionId, out number);
        }
    }

    /// <summary>Stores resolved protocol version numbers for <paramref name="queriedIds"/>.</summary>
    public void SetProtocolVersionNumbers(
        IReadOnlyCollection<ProtocolVersionId> queriedIds,
        IReadOnlyDictionary<ProtocolVersionId, int> found)
    {
        ArgumentNullException.ThrowIfNull(queriedIds);
        ArgumentNullException.ThrowIfNull(found);
        lock (_sync)
        {
            foreach (var id in queriedIds)
            {
                _protocolNumbers[id] = found.TryGetValue(id, out var number) ? number : null;
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (ReferenceEquals(CurrentScope.Value, this))
        {
            CurrentScope.Value = _previous;
        }
    }
}
