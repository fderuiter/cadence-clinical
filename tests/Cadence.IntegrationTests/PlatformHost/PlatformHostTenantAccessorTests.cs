using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Database.Tenancy;
using Cadence.Security.Authentication;
using Cadence.Security.Rbac;
using Cadence.Testing;

using FluentAssertions;

using Microsoft.AspNetCore.Http;

using Xunit;

namespace Cadence.IntegrationTests.PlatformHost;

/// <summary>
/// PlatformHost-level tenant accessor tests verifying that the authenticated gateway principal
/// takes precedence over raw JWT claims and fails closed when the gateway tenant is unknown.
/// </summary>
public sealed class PlatformHostTenantAccessorTests
{
    [Fact]
    [KernelRule("K-SCOPE-1")]
    public void PlatformHost_GatewayTenantDiffersFromRawTenantClaim_ResolvesGatewayTenantAndFailsClosed()
    {
        Guid gatewayTenantId = Guid.CreateVersion7();
        Guid spoofedClaimTenantId = Guid.CreateVersion7();

        var resolver = new StubTenantCodeResolver(new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase)
        {
            ["tenant-gateway"] = gatewayTenantId,
            [spoofedClaimTenantId.ToString("D")] = spoofedClaimTenantId,
        });

        // Case 1: Gateway principal tenant differs from raw tenant_id claim -> gateway principal wins.
        var httpContextWithValidGateway = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim("sub", "staff-user-1"),
                new Claim("tenant_id", spoofedClaimTenantId.ToString("D")),
            ],
            "TestAuth")),
        };
        httpContextWithValidGateway.Items[GatewayAuthenticationHandler.PrincipalItemKey] = new Principal
        {
            UserId = "staff-user-1",
            TenantId = "tenant-gateway",
            Roles = ["crc"],
            RawRoles = ["crc"],
        };

        var accessorWithValidGateway = new CurrentTenantAccessor(
            resolver,
            new HttpContextAccessor { HttpContext = httpContextWithValidGateway });
        accessorWithValidGateway.GetCurrentTenantId().Should().Be(gatewayTenantId);

        // Case 2: Gateway principal tenant is unknown while raw tenant_id claim is a valid GUID -> fails closed (null).
        var httpContextWithUnknownGateway = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim("sub", "staff-user-1"),
                new Claim("tenant_id", spoofedClaimTenantId.ToString("D")),
            ],
            "TestAuth")),
        };
        httpContextWithUnknownGateway.Items[GatewayAuthenticationHandler.PrincipalItemKey] = new Principal
        {
            UserId = "staff-user-1",
            TenantId = "tenant-unknown",
            Roles = ["crc"],
            RawRoles = ["crc"],
        };

        var accessorWithUnknownGateway = new CurrentTenantAccessor(
            resolver,
            new HttpContextAccessor { HttpContext = httpContextWithUnknownGateway });
        accessorWithUnknownGateway.GetCurrentTenantId().Should().BeNull();
    }

    private sealed class StubTenantCodeResolver(IReadOnlyDictionary<string, Guid> map) : ITenantCodeResolver
    {
        public Guid? ResolveTenantId(string tenantCode) =>
            map.TryGetValue(tenantCode, out Guid id) ? id : null;

        public ValueTask<Guid?> ResolveTenantIdAsync(string tenantCode, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(ResolveTenantId(tenantCode));

        public Task<IReadOnlyList<Guid>> ListActiveTenantIdsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Guid>>(map.Values.Distinct().ToArray());
    }
}
