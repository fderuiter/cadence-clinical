using System;
using System.Linq;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Time;
using Cadence.Database.Tenancy;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Core.GxP.Security;

/// <summary>
/// PostgreSQL-backed <see cref="IGxPAuthorityStore"/> persisting Delegation of Authority grants and explicit
/// revocations in <c>core.authority_grants</c> with forced PostgreSQL Tenant RLS and <see cref="IGxPClock"/>
/// timestamps so revocations propagate immediately across all <c>Cadence.Platform.Host</c> replicas (CORE-NFR-703).
/// </summary>
public sealed class PostgresGxPAuthorityStore(
    IServiceScopeFactory scopeFactory,
    IGxPClock clock) : IGxPAuthorityStore
{
    private readonly IServiceScopeFactory _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
    private readonly IGxPClock _clock = clock ?? throw new ArgumentNullException(nameof(clock));

    /// <inheritdoc />
    public void Grant(ClinicalTenantId tenantId, string actorId, string capability, string? scopeKey = null)
    {
        if (tenantId.IsEmpty || string.IsNullOrWhiteSpace(actorId) || string.IsNullOrWhiteSpace(capability))
        {
            return;
        }

        UpsertEntry(tenantId, actorId, capability, scopeKey, isActive: true);
    }

    /// <inheritdoc />
    public void Revoke(ClinicalTenantId tenantId, string actorId, string capability, string? scopeKey = null)
    {
        if (tenantId.IsEmpty || string.IsNullOrWhiteSpace(actorId) || string.IsNullOrWhiteSpace(capability))
        {
            return;
        }

        UpsertEntry(tenantId, actorId, capability, scopeKey, isActive: false);
    }

    /// <inheritdoc />
    public bool HasGrant(ClinicalTenantId tenantId, string actorId, string capability, string? scopeKey = null)
    {
        if (tenantId.IsEmpty || string.IsNullOrWhiteSpace(actorId) || string.IsNullOrWhiteSpace(capability))
        {
            return false;
        }

        string normActor = Normalize(actorId);
        string normCap = Normalize(capability);
        string normScope = NormalizeScope(scopeKey);

        using IServiceScope scope = _scopeFactory.CreateScope();
        using IDisposable? tenantBinding = BindTenant(scope.ServiceProvider, tenantId);
        CoreAuthorityDbContext db = scope.ServiceProvider.GetRequiredService<CoreAuthorityDbContext>();

        var rows = db.AuthorityGrants.AsNoTracking()
            .Where(g => g.TenantId == tenantId
                && g.ActorId == normActor
                && g.Capability == normCap
                && (g.ScopeKey == normScope || (normScope.Length > 0 && g.ScopeKey == string.Empty)))
            .Select(static g => new { g.ScopeKey, g.IsActive })
            .ToList();

        if (rows.Any(static r => !r.IsActive))
        {
            return false;
        }

        return rows.Any(r => r.IsActive && (r.ScopeKey == normScope || r.ScopeKey == string.Empty));
    }

    /// <inheritdoc />
    public bool IsRevoked(ClinicalTenantId tenantId, string actorId, string capability, string? scopeKey = null)
    {
        if (tenantId.IsEmpty || string.IsNullOrWhiteSpace(actorId) || string.IsNullOrWhiteSpace(capability))
        {
            return false;
        }

        string normActor = Normalize(actorId);
        string normCap = Normalize(capability);
        string normScope = NormalizeScope(scopeKey);

        using IServiceScope scope = _scopeFactory.CreateScope();
        using IDisposable? tenantBinding = BindTenant(scope.ServiceProvider, tenantId);
        CoreAuthorityDbContext db = scope.ServiceProvider.GetRequiredService<CoreAuthorityDbContext>();

        return db.AuthorityGrants.AsNoTracking()
            .Any(g => g.TenantId == tenantId
                && g.ActorId == normActor
                && g.Capability == normCap
                && !g.IsActive
                && (g.ScopeKey == normScope || (normScope.Length > 0 && g.ScopeKey == string.Empty)));
    }

    private void UpsertEntry(
        ClinicalTenantId tenantId,
        string actorId,
        string capability,
        string? scopeKey,
        bool isActive)
    {
        string normActor = Normalize(actorId);
        string normCap = Normalize(capability);
        string normScope = NormalizeScope(scopeKey);
        DateTimeOffset nowUtc = _clock.UtcNow;
        Guid newId = Guid.CreateVersion7();

        using IServiceScope scope = _scopeFactory.CreateScope();
        using IDisposable? tenantBinding = BindTenant(scope.ServiceProvider, tenantId);
        CoreAuthorityDbContext db = scope.ServiceProvider.GetRequiredService<CoreAuthorityDbContext>();

        DateTime createdAt = nowUtc.UtcDateTime;
        string reason = isActive ? "AUTHORITY_GRANTED" : "AUTHORITY_REVOKED";
        db.Database.ExecuteSql(
            $"""
            INSERT INTO core.authority_grants
                (id, tenant_id, actor_id, capability, scope_key, is_active, updated_at_utc, created_at, created_by, reason_for_change, version_index)
            VALUES
                ({newId}, {tenantId.Value}, {normActor}, {normCap}, {normScope}, {isActive}, {nowUtc}, {createdAt}, {normActor}, {reason}, {1L})
            ON CONFLICT (tenant_id, actor_id, capability, scope_key)
            DO UPDATE SET
                is_active = EXCLUDED.is_active,
                updated_at_utc = EXCLUDED.updated_at_utc,
                reason_for_change = EXCLUDED.reason_for_change,
                version_index = core.authority_grants.version_index + 1
            """);
    }

    private static IDisposable? BindTenant(IServiceProvider services, ClinicalTenantId tenantId)
    {
        ITenantScope? tenantScope = services.GetService<ITenantScope>();
        return tenantScope?.Bind(tenantId.Value);
    }

    private static string Normalize(string value) => value.Trim().ToLowerInvariant();

    private static string NormalizeScope(string? scopeKey) =>
        string.IsNullOrWhiteSpace(scopeKey) ? string.Empty : scopeKey.Trim().ToLowerInvariant();
}
