using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Gateway;
using Cadence.Kernel;
using Cadence.Kernel.Api;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Security;
using Cadence.Testing.Time;
using Cadence.TestSupport.Kernel.Protocol;

using FluentAssertions;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

using Xunit;

namespace Cadence.IntegrationTests.Kernel;

/// <summary>
/// End-to-end PostgreSQL 18 integration tests verifying the Clinical Kernel authority freshness endpoint
/// (<c>GET /api/v1/kernel/authority/freshness</c>), cross-host <see cref="GatewayAuthorityFreshnessService"/>
/// enforcement within the 1-second revocation deadline, and <see cref="RefreshTokenFamilyService"/> denial
/// within 1 second of a real Kernel <see cref="RevokeGrant"/> commit (PLAT-FEAT-701, CORE-FEAT-731).
/// </summary>
[Trait("Category", "Integration")]
public sealed class KernelAuthorityFreshnessPostgresTests(KernelPostgresFixture fixture)
    : IClassFixture<KernelPostgresFixture>, IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    private readonly KernelProtocolScenario _scenario = new(fixture);
    private WebApplicationFactory<Cadence.Kernel.Host.Program>? _host;

    public void Dispose() => _host?.Dispose();

    [Fact(DisplayName = "KernelAuthorityFreshness_EnforcesRevocationWithinOneSecondAcrossGatewayAndRefreshOnPostgres")]
    [GxPRequirement("PRD-SYS-001")]
    public async Task KernelAuthorityFreshnessEnforcesRevocationWithinOneSecondAcrossGatewayAndRefreshOnPostgres()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;

        var tenant = TenantId.New();
        string tenantCode = $"T-{Guid.NewGuid():N}"[..14];
        await _scenario.OkAsync(
            new ProvisionTenant(tenant, tenantCode, $"Tenant {tenantCode}", KernelProtocolScenario.Key(), "Authority freshness test tenant"),
            ct);
        var (_, study) = await _scenario.NewStudyAsync(tenant, ct);
        var clock = new FakeClock(SystemClock.Instance.UtcNow);
        var actor = Actor.Person($"investigator-{Guid.NewGuid():N}@site.test");

        // 1. Define a role and issue an active bitemporal grant at t = 12:00:00.
        var role = await _scenario.OkAsync(
            new DefineRole(
                tenant,
                RoleId.New(),
                $"PI_{Guid.NewGuid():N}"[..16].ToUpperInvariant(),
                "Principal Investigator",
                ["study.export"],
                KernelProtocolScenario.Key(),
                "Role setup for authority freshness test"),
            ct);

        var grantedAt = clock.UtcNow;
        var grant = await _scenario.OkAsync(
            new IssueGrant(
                tenant,
                GrantId.New(),
                actor,
                null,
                role.RoleId,
                AuthorityScope.Study(study),
                grantedAt,
                null,
                false,
                KernelProtocolScenario.Key(),
                "Issue active grant"),
            ct);

        _host = new WebApplicationFactory<Cadence.Kernel.Host.Program>().WithWebHostBuilder(builder => builder
            .UseTestGatewaySecret()
            .UseTestBiometricLivenessKey()
            .UseSetting("ConnectionStrings:cadence", fixture.ConnectionString)
            .ConfigureServices(services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock))));

        // 2. Non-probe caller cannot access the internal freshness endpoint.
        using var regularClient = _host.CreateSignedClient(new GatewayIdentity(actor.Id, ["PI"], [], TenantId: tenantCode));
        using var nonProbeResp = await regularClient.GetAsync(
            $"{KernelAuthorityFreshnessEndpoints.FullPath}?actor_id={Uri.EscapeDataString(actor.Id)}",
            ct);
        nonProbeResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 3. Verified svc:gateway-authority probe sees active grant on PostgreSQL.
        using var probeClient = _host.CreateSignedClient(
            new GatewayIdentity(TrustOperators.GatewayAuthorityProbe.Id, ["service"], [], TenantId: tenantCode));
        using var activeResp = await probeClient.GetAsync(
            $"{KernelAuthorityFreshnessEndpoints.FullPath}?actor_id={Uri.EscapeDataString(actor.Id)}",
            ct);
        activeResp.StatusCode.Should().Be(HttpStatusCode.OK, await activeResp.Content.ReadAsStringAsync(ct));
        var activePayload = await activeResp.Content.ReadFromJsonAsync<KernelAuthorityFreshnessResponse>(Json, ct);
        activePayload.Should().NotBeNull();
        activePayload!.HasActiveGrant.Should().BeTrue();
        activePayload.ActiveGrantCount.Should().BeGreaterThanOrEqualTo(1);

        // 4. Wire real GatewayAuthorityFreshnessService and RefreshTokenFamilyService against the live Kernel host.
        var factory = new SingleHostHttpClientFactory(_host);
        var signingOptions = Options.Create(new GatewaySigningOptions { Secret = TestSecurityContext.GatewaySecret });
        var freshnessService = new GatewayAuthorityFreshnessService(factory, signingOptions, clock);
        var activityTracker = new InMemorySessionActivityTracker();
        var refreshService = new RefreshTokenFamilyService(freshnessService, activityTracker, clock);

        var initialDecision = await freshnessService.VerifyAsync(tenantCode, actor.Id, "sess-pg-1", ct);
        initialDecision.IsCurrent.Should().BeTrue();
        initialDecision.HasActiveGrant.Should().BeTrue();

        var refreshPair = refreshService.IssueFamily(new RefreshTokenFamilyIssueRequest(
            ActorId: actor.Id,
            TenantCode: tenantCode,
            ClientId: "smart-ehr-app",
            SessionId: "sess-pg-1",
            IsPrivileged: false,
            HasMfa: true,
            AuthenticatedAt: clock.UtcNow,
            SmartPatient: "SUBJ-A",
            SmartScopes: ["patient/Observation.read"]));

        // 5. Commit a real Kernel RevokeGrant effective at current time, then advance clock by 1 second.
        fixture.Clock.Advance(TimeSpan.FromSeconds(1));
        var revokedAt = clock.UtcNow;
        await _scenario.OkAsync(
            new RevokeGrant(
                tenant,
                grant.GrantId,
                revokedAt,
                KernelProtocolScenario.Key(),
                "Investigator departed site"),
            ct);

        clock.Advance(TimeSpan.FromSeconds(1));

        // 6. Within 1 second of revocation, GatewayAuthorityFreshnessService denies with 403 K.Authority.GrantRevoked.
        var afterRevokeDecision = await freshnessService.VerifyAsync(tenantCode, actor.Id, "sess-pg-1", ct);
        afterRevokeDecision.HasActiveGrant.Should().BeFalse();
        afterRevokeDecision.IsRevoked.Should().BeTrue();
        afterRevokeDecision.StatusCode.Should().Be(403);
        afterRevokeDecision.FailureCode.Should().Be("K.Authority.GrantRevoked");

        // 7. Refresh rotation also fails closed within 1 second of the Kernel revocation.
        var refreshAfterRevoke = await refreshService.RotateAsync(refreshPair.RefreshToken, ct);
        refreshAfterRevoke.Succeeded.Should().BeFalse();
        refreshAfterRevoke.StatusCode.Should().Be(403);
        refreshAfterRevoke.ErrorCode.Should().Be("K.Authority.GrantRevoked");
    }

    private sealed class SingleHostHttpClientFactory(WebApplicationFactory<Cadence.Kernel.Host.Program> host) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => host.CreateClient();
    }
}
