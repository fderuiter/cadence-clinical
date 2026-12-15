using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Api;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Persistence;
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
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Xunit;

namespace Cadence.IntegrationTests.Kernel;

/// <summary>
/// Live PostgreSQL 18 integration tests verifying the durable Kernel session activity,
/// refresh-token family rotation/replay-revocation, cross-host actor/session revocation,
/// forced Tenant RLS isolation, tamper-evident 21 CFR Part 11 audit trail entries, and
/// <c>svc:gateway-authority</c>-restricted HTTP control-plane endpoints (CORE-NFR-703).
/// </summary>
[Trait("Category", "Integration")]
public sealed class KernelDurableSessionControlPlanePostgresTests(KernelPostgresFixture fixture)
    : IClassFixture<KernelPostgresFixture>, IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    private readonly KernelProtocolScenario _scenario = new(fixture);
    private WebApplicationFactory<Cadence.Kernel.Host.Program>? _host;

    public void Dispose() => _host?.Dispose();

    [Fact]
    [GxPRequirement("CORE-NFR-703")]
    [KernelRule("K-AUTH-4")]
    [KernelRule("K-PROV-1")]
    public async Task KernelAuthorityControlPlane_PersistsSessionActivityRefreshRotationAndRevocationWithRlsAndAuditChain()
    {
        fixture.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;

        TenantId tenantA = TenantId.New();
        string tenantACode = $"TA-{Guid.NewGuid():N}"[..14];
        await _scenario.OkAsync(
            new ProvisionTenant(tenantA, tenantACode, $"Tenant {tenantACode}", KernelProtocolScenario.Key(), "Control plane test tenant A"),
            ct);

        TenantId tenantB = TenantId.New();
        string tenantBCode = $"TB-{Guid.NewGuid():N}"[..14];
        await _scenario.OkAsync(
            new ProvisionTenant(tenantB, tenantBCode, $"Tenant {tenantBCode}", KernelProtocolScenario.Key(), "Control plane test tenant B"),
            ct);

        DateTimeOffset t0 = new(2026, 12, 14, 18, 0, 0, TimeSpan.Zero);
        const string actorId = "pi-controlplane@site.test";
        const string sessionKey = "sid:sess-durable-01";
        string tokenHash1 = new('a', 64);
        string tokenHash2 = new('b', 64);
        string tokenHash3 = new('c', 64);

        (_, StudyId studyA) = await _scenario.NewStudyAsync(tenantA, ct);
        var roleA = await _scenario.OkAsync(
            new DefineRole(
                tenantA,
                RoleId.New(),
                $"PI_{Guid.NewGuid():N}"[..16].ToUpperInvariant(),
                "Principal Investigator",
                ["study.export"],
                KernelProtocolScenario.Key(),
                "Role setup for durable control plane test"),
            ct);
        await _scenario.OkAsync(
            new IssueGrant(
                tenantA,
                GrantId.New(),
                Actor.Person(actorId),
                null,
                roleA.RoleId,
                AuthorityScope.Study(studyA),
                t0.AddMinutes(-5),
                null,
                false,
                KernelProtocolScenario.Key(),
                "Issue active grant for refresh rotation verification"),
            ct);

        // 1. Durable session activity watermark + Tenant RLS isolation across fresh DI scopes.
        await fixture.AuthorityControlPlane.RecordSessionActivityAsync(tenantA, sessionKey, actorId, t0, ct);

        DateTimeOffset? observedA = await fixture.AuthorityControlPlane.GetSessionActivityAsync(tenantA, sessionKey, ct);
        observedA.Should().Be(t0);

        DateTimeOffset? observedB = await fixture.AuthorityControlPlane.GetSessionActivityAsync(tenantB, sessionKey, ct);
        observedB.Should().BeNull("Tenant B must not observe Tenant A session activity under forced Tenant RLS");

        await fixture.AuthorityControlPlane.ClearSessionActivityAsync(tenantA, sessionKey, t0.AddMinutes(1), ct);
        (await fixture.AuthorityControlPlane.GetSessionActivityAsync(tenantA, sessionKey, ct)).Should().BeNull();

        // 2. Durable refresh-token family issuance, atomic rotation (gen 1 -> gen 2), and reuse-triggered full revocation.
        string familyId = $"rfam.{Guid.NewGuid():N}";
        KernelRefreshFamilyIssueResult issued = await fixture.AuthorityControlPlane.IssueRefreshFamilyAsync(
            tenantA,
            new KernelIssueRefreshFamilyRequest(
                familyId,
                actorId,
                "cadence-web",
                "sess-durable-01",
                IsPrivileged: true,
                HasMfa: true,
                AuthenticatedAt: t0,
                LastActivityAt: t0,
                ExpiresAt: t0.AddHours(8),
                InitialTokenHash: tokenHash1,
                AccessTokenExpiresAt: t0.AddMinutes(5)),
            ct);
        issued.FamilyId.Should().Be(familyId);
        issued.Generation.Should().Be(1);
        (await fixture.AuthorityControlPlane.IsRefreshFamilyRevokedAsync(tenantA, familyId, ct)).Should().BeFalse();

        // Tenant B cannot rotate Tenant A's token hash.
        KernelRefreshRotationResult crossTenantRotate = await fixture.AuthorityControlPlane.RotateRefreshTokenAsync(
            tenantB, tokenHash1, tokenHash2, t0.AddSeconds(10), ct);
        crossTenantRotate.Succeeded.Should().BeFalse();
        crossTenantRotate.StatusCode.Should().Be(401);

        // Tenant A rotates gen 1 -> gen 2.
        KernelRefreshRotationResult rotated = await fixture.AuthorityControlPlane.RotateRefreshTokenAsync(
            tenantA, tokenHash1, tokenHash2, t0.AddSeconds(10), ct);
        rotated.Succeeded.Should().BeTrue();
        rotated.FamilyId.Should().Be(familyId);
        rotated.Generation.Should().Be(2);

        // Retrying gen 1 with the same deterministic replacement hash within the 5-second grace window
        // (simulating a gateway 1s timeout after Kernel commit) succeeds idempotently without revoking the family.
        KernelRefreshRotationResult idempotentRetry = await fixture.AuthorityControlPlane.RotateRefreshTokenAsync(
            tenantA, tokenHash1, tokenHash2, t0.AddSeconds(12), ct);
        idempotentRetry.Succeeded.Should().BeTrue("retry within grace window after gateway timeout must not trigger false reuse alarm");
        idempotentRetry.FamilyId.Should().Be(familyId);
        idempotentRetry.Generation.Should().Be(2);
        (await fixture.AuthorityControlPlane.IsRefreshFamilyRevokedAsync(tenantA, familyId, ct)).Should().BeFalse();

        // Reusing gen 1 tokenHash1 after the grace window (or with a different replacement hash) must detect replay and revoke the entire family!
        KernelRefreshRotationResult replayed = await fixture.AuthorityControlPlane.RotateRefreshTokenAsync(
            tenantA, tokenHash1, tokenHash3, t0.AddSeconds(16), ct);
        replayed.Succeeded.Should().BeFalse();
        replayed.ErrorCode.Should().Be("REFRESH_FAMILY_REVOKED");
        replayed.FamilyId.Should().Be(familyId);

        (await fixture.AuthorityControlPlane.IsRefreshFamilyRevokedAsync(tenantA, familyId, ct)).Should().BeTrue();

        // 3. Cross-host privileged logout revocation + durable audit chain verification.
        KernelRefreshRevokeResult logoutResult = await fixture.AuthorityControlPlane.RevokeActorAsync(
            tenantA,
            actorId,
            "sess-durable-01",
            t0.AddMinutes(2),
            "PRIVILEGED_LOGOUT",
            actorId,
            ct);
        logoutResult.Found.Should().BeTrue();
        logoutResult.AuditEntryId.Should().NotBeNull();

        KernelRevocationCheckResult checkA = await fixture.AuthorityControlPlane.CheckRevocationAsync(
            tenantA,
            actorId,
            "sess-durable-01",
            t0.AddMinutes(2).AddMilliseconds(100),
            authenticatedAt: t0,
            ct);
        checkA.IsRevoked.Should().BeTrue();
        checkA.Reason.Should().Be("PRIVILEGED_LOGOUT");

        KernelRevocationCheckResult checkB = await fixture.AuthorityControlPlane.CheckRevocationAsync(
            tenantB,
            actorId,
            "sess-durable-01",
            t0.AddMinutes(2).AddMilliseconds(100),
            authenticatedAt: t0,
            ct);
        checkB.IsRevoked.Should().BeFalse("Tenant B must not see Tenant A's revocation under forced Tenant RLS");

        // Verify tamper-evident 21 CFR Part 11 audit entries were appended to kernel.audit_entries for Tenant A.
        await using KernelDbContext adminDb = fixture.CreateAdminContext();
        List<string> auditActions = await adminDb.AuditEntries.AsNoTracking()
            .Where(e => e.TenantId == tenantA)
            .Select(e => e.Action)
            .ToListAsync(ct);
        auditActions.Should().Contain(a => a.Contains("Refresh", StringComparison.OrdinalIgnoreCase) || a.Contains("Revoke", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    [GxPRequirement("CORE-NFR-703")]
    [KernelRule("K-AUTH-4")]
    public async Task KernelAuthorityControlEndpoints_RequireServiceIdentityAndServeDurableControlPlaneOverHttp()
    {
        fixture.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;

        TenantId tenant = TenantId.New();
        string tenantCode = $"TH-{Guid.NewGuid():N}"[..14];
        await _scenario.OkAsync(
            new ProvisionTenant(tenant, tenantCode, $"Tenant {tenantCode}", KernelProtocolScenario.Key(), "Control plane HTTP test tenant"),
            ct);
        (_, StudyId study) = await _scenario.NewStudyAsync(tenant, ct);

        FakeClock clock = new(new DateTimeOffset(2026, 12, 14, 19, 0, 0, TimeSpan.Zero));
        Actor actor = Actor.Person($"investigator-{Guid.NewGuid():N}@site.test");

        var role = await _scenario.OkAsync(
            new DefineRole(
                tenant,
                RoleId.New(),
                $"PI_{Guid.NewGuid():N}"[..16].ToUpperInvariant(),
                "Principal Investigator",
                ["study.export"],
                KernelProtocolScenario.Key(),
                "Role setup for HTTP control plane test"),
            ct);
        await _scenario.OkAsync(
            new IssueGrant(
                tenant,
                GrantId.New(),
                actor,
                null,
                role.RoleId,
                AuthorityScope.Study(study),
                clock.UtcNow,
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

        // 1. Regular human caller is forbidden from internal control-plane endpoints.
        using HttpClient regularClient = _host.CreateSignedClient(new GatewayIdentity(actor.Id, ["PI"], [], TenantId: tenantCode));
        using HttpResponseMessage forbiddenActivity = await regularClient.GetAsync(
            $"/api/v1/kernel{KernelAuthorityControlEndpoints.SessionActivityRelativePath}?session_key=sid:test-1",
            ct);
        forbiddenActivity.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 2. Verified svc:gateway-authority caller can record/query session activity and revocations.
        using HttpClient probeClient = _host.CreateSignedClient(
            new GatewayIdentity(TrustOperators.GatewayAuthorityProbe.Id, ["service"], [], TenantId: tenantCode));

        using HttpResponseMessage postActivity = await probeClient.PostAsJsonAsync(
            $"/api/v1/kernel{KernelAuthorityControlEndpoints.SessionActivityRelativePath}",
            new { session_key = "sid:http-sess-1", actor_id = actor.Id, activity_at = clock.UtcNow },
            Json,
            ct);
        postActivity.StatusCode.Should().Be(HttpStatusCode.NoContent);

        using HttpResponseMessage getActivity = await probeClient.GetAsync(
            $"/api/v1/kernel{KernelAuthorityControlEndpoints.SessionActivityRelativePath}?session_key={Uri.EscapeDataString("sid:http-sess-1")}",
            ct);
        getActivity.StatusCode.Should().Be(HttpStatusCode.OK);
        string activityJson = await getActivity.Content.ReadAsStringAsync(ct);
        activityJson.Should().Contain("2026-12-14T19:00:00");

        // 3. Record cross-host logout revocation via internal endpoint -> freshness endpoint immediately reports is_revoked = true.
        using HttpResponseMessage postRevoke = await probeClient.PostAsJsonAsync(
            $"/api/v1/kernel{KernelAuthorityControlEndpoints.RevokeActorRelativePath}",
            new { actor_id = actor.Id, session_id = "http-sess-1", reason = "PRIVILEGED_LOGOUT", revoked_by = actor.Id },
            Json,
            ct);
        postRevoke.StatusCode.Should().Be(HttpStatusCode.OK);

        using HttpResponseMessage freshnessResp = await probeClient.GetAsync(
            $"{KernelAuthorityFreshnessEndpoints.FullPath}?actor_id={Uri.EscapeDataString(actor.Id)}&session_id=http-sess-1",
            ct);
        freshnessResp.StatusCode.Should().Be(HttpStatusCode.OK);
        KernelAuthorityFreshnessResponse? freshness = await freshnessResp.Content.ReadFromJsonAsync<KernelAuthorityFreshnessResponse>(Json, ct);
        freshness.Should().NotBeNull();
        freshness!.IsRevoked.Should().BeTrue("durable logout revocation must immediately reflect on freshness endpoint");
    }
}
