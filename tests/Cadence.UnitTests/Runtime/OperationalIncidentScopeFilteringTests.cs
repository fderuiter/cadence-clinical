using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Persistence.Runtime;
using Cadence.Kernel.References;
using Cadence.Kernel.Runtime;
using Cadence.Kernel.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;

using FluentAssertions;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Xunit;

namespace Cadence.UnitTests.Runtime;

/// <summary>
/// Verifies that <c>GET /api/v1/kernel/operations/incidents</c> enforces study/site scope filtering both when
/// <c>scopeKey</c> is provided and when <c>scopeKey</c> is omitted, denies unknown prefixes and empty scope codes,
/// and does not truncate authorized incidents behind newer out-of-scope rows (<c>CORE-FEAT-758</c>).
/// </summary>
public sealed class OperationalIncidentScopeFilteringTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 12, 18, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task KernelHost_ListIncidents_FiltersOutOfScopeAndUnknownPrefixIncidents_WhenScopeKeyOmitted()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var tenantId = TenantId.New();
        const string tenantCode = "TENANT-SCOPE-FLT";
        const string viewerSub = "ops-scoped-viewer";
        var clock = new FixedClock(FixedNow);
        var authorityStore = new StubAuthorityStore();
        var incidentLog = new InMemoryIncidentLog();
        var tenantDirectory = new FakeTenantDirectory(tenantCode, tenantId);

        CommandResult<Grant> grantResult = Grant.Issue(
            GrantId.New(),
            tenantId,
            Actor.Person(viewerSub),
            "core.operations.read",
            roleId: null,
            AuthorityScope.Tenant(),
            validFrom: FixedNow.AddHours(-1),
            validTo: null,
            withGrantOption: false,
            parentGrantId: null,
            issuedBy: Actor.ServiceAccount("platform-admin"),
            recordedAt: FixedNow.AddHours(-1));
        grantResult.IsSuccess.Should().BeTrue();
        authorityStore.AddGrant(grantResult.Value!);

        // Seed allowed, restricted-study, restricted-site, unknown-prefix, and tenant-level incidents.
        await incidentLog.RecordAsync(
            new OperationalIncidentRecord(
                Guid.NewGuid(), tenantId, "corr-allowed-study", OperationFamily.ClinicalWrite,
                OperationalIncidentSeverity.Warning, "readiness.degraded",
                "Allowed study incident.", "study:STUDY-ALLOWED", FixedNow),
            ct);
        await incidentLog.RecordAsync(
            new OperationalIncidentRecord(
                Guid.NewGuid(), tenantId, "corr-allowed-site", OperationFamily.ClinicalWrite,
                OperationalIncidentSeverity.Warning, "readiness.degraded",
                "Allowed site incident.", "site:SITE-001", FixedNow.AddSeconds(1)),
            ct);
        await incidentLog.RecordAsync(
            new OperationalIncidentRecord(
                Guid.NewGuid(), tenantId, "corr-tenant-wide", OperationFamily.ClinicalWrite,
                OperationalIncidentSeverity.Info, "runtime.requalification",
                "Tenant incident.", $"tenant:{tenantId.Value:D}", FixedNow.AddSeconds(2)),
            ct);
        await incidentLog.RecordAsync(
            new OperationalIncidentRecord(
                Guid.NewGuid(), tenantId, "corr-restricted-study", OperationFamily.ClinicalWrite,
                OperationalIncidentSeverity.Critical, "readiness.degraded",
                "Restricted study incident that must never leak.", "study:STUDY-RESTRICTED", FixedNow.AddSeconds(3)),
            ct);
        await incidentLog.RecordAsync(
            new OperationalIncidentRecord(
                Guid.NewGuid(), tenantId, "corr-restricted-site", OperationFamily.ClinicalWrite,
                OperationalIncidentSeverity.Critical, "readiness.degraded",
                "Restricted site incident that must never leak.", "site:SITE-999", FixedNow.AddSeconds(4)),
            ct);
        await incidentLog.RecordAsync(
            new OperationalIncidentRecord(
                Guid.NewGuid(), tenantId, "corr-unknown-prefix", OperationFamily.ClinicalWrite,
                OperationalIncidentSeverity.Critical, "readiness.degraded",
                "Unknown prefix incident that must never leak.", "custom:INTERNAL-SECRET", FixedNow.AddSeconds(5)),
            ct);

        await using WebApplicationFactory<Cadence.Kernel.Host.Program> factory =
            new WebApplicationFactory<Cadence.Kernel.Host.Program>()
                .WithWebHostBuilder(builder => builder
                    .UseTestGatewaySecret()
                    .UseTestBiometricLivenessKey()
                    .UseTestPostgresConnectionString()
                    .ConfigureServices(services =>
                    {
                        services.RemoveAll<IClock>();
                        services.AddSingleton<IClock>(clock);
                        services.RemoveAll<IOperationFamilyRequalificationLatchStore>();
                        services.AddSingleton<IOperationFamilyRequalificationLatchStore>(new InMemoryOperationFamilyRequalificationLatchStore(clock));
                        services.RemoveAll<ITenantDirectory>();
                        services.AddSingleton<ITenantDirectory>(tenantDirectory);
                        services.RemoveAll<IAuthorityStore>();
                        services.AddSingleton<IAuthorityStore>(authorityStore);
                        services.RemoveAll<IOperationalIncidentLog>();
                        services.AddSingleton<IOperationalIncidentLog>(incidentLog);
                    }));

        using HttpClient scopedClient = factory.CreateSignedClient(
            new GatewayIdentity(
                viewerSub,
                ["monitor"],
                ["SITE-001"],
                TenantId: tenantCode,
                StudyIds: ["STUDY-ALLOWED"]));

        // 1. Explicit out-of-scope study, out-of-scope site, empty code, and unknown prefix all fail closed with 403.
        (await scopedClient.GetAsync("/api/v1/kernel/operations/incidents?scopeKey=study:STUDY-RESTRICTED", ct))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await scopedClient.GetAsync("/api/v1/kernel/operations/incidents?scopeKey=site:SITE-999", ct))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await scopedClient.GetAsync("/api/v1/kernel/operations/incidents?scopeKey=study:", ct))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await scopedClient.GetAsync("/api/v1/kernel/operations/incidents?scopeKey=custom:INTERNAL-SECRET", ct))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 2. Explicit in-scope study succeeds and returns only that study's incident.
        HttpResponseMessage allowedStudyResp = await scopedClient.GetAsync(
            "/api/v1/kernel/operations/incidents?scopeKey=study:STUDY-ALLOWED",
            ct);
        allowedStudyResp.StatusCode.Should().Be(HttpStatusCode.OK);
        string allowedStudyBody = await allowedStudyResp.Content.ReadAsStringAsync(ct);
        allowedStudyBody.Should().Contain("corr-allowed-study");
        allowedStudyBody.Should().NotContain("corr-restricted-study");

        // 3. Omitting scopeKey returns ONLY authorized incidents (study:STUDY-ALLOWED, site:SITE-001, tenant:<id>)
        //    and strips restricted-study, restricted-site, and unknown-prefix incidents, even with limit=3.
        HttpResponseMessage unscopedResp = await scopedClient.GetAsync(
            "/api/v1/kernel/operations/incidents?limit=3",
            ct);
        unscopedResp.StatusCode.Should().Be(HttpStatusCode.OK);
        string unscopedBody = await unscopedResp.Content.ReadAsStringAsync(ct);
        unscopedBody.Should().Contain("corr-allowed-study");
        unscopedBody.Should().Contain("corr-allowed-site");
        unscopedBody.Should().Contain("corr-tenant-wide");
        unscopedBody.Should().NotContain("corr-restricted-study");
        unscopedBody.Should().NotContain("STUDY-RESTRICTED");
        unscopedBody.Should().NotContain("corr-restricted-site");
        unscopedBody.Should().NotContain("SITE-999");
        unscopedBody.Should().NotContain("corr-unknown-prefix");
        unscopedBody.Should().NotContain("INTERNAL-SECRET");
    }

    private sealed class FixedClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow => now;
    }

    private sealed class FakeTenantDirectory(string expectedCode, TenantId tenantId) : ITenantDirectory
    {
        public Task<TenantId?> FindActiveByCodeAsync(string code, CancellationToken cancellationToken) =>
            Task.FromResult(string.Equals(code, expectedCode, StringComparison.OrdinalIgnoreCase)
                ? tenantId
                : (TenantId?)null);
    }

    private sealed class StubAuthorityStore : IAuthorityStore
    {
        private readonly List<Grant> _grants = [];

        public void AddGrant(Grant grant) => _grants.Add(grant);

        public Task<IReadOnlyList<Grant>> GrantsHeldAsync(TenantId tenant, Actor actor, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Grant>>(_grants.Where(g => g.TenantId == tenant && g.Grantee == actor).ToList());

        public Task<Grant?> FindGrantAsync(TenantId tenant, GrantId grant, CancellationToken cancellationToken) =>
            Task.FromResult(_grants.SingleOrDefault(g => g.TenantId == tenant && g.Id == grant));

        public Task<IReadOnlyList<Role>> RolesAsync(TenantId tenant, IReadOnlyCollection<RoleId> roles, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Role>>([]);

        public Task<ScopePath> PathOfAsync(TenantId tenant, NodeRef resource, CancellationToken cancellationToken) =>
            Task.FromResult(ScopePath.TenantWide);

        public Task<IReadOnlyList<ScopePath>> StudySitePathsAsync(TenantId tenant, NodeRef node, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ScopePath>>([]);

        public Task<IReadOnlyList<Qualification>> QualificationsHeldAsync(TenantId tenant, Actor actor, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Qualification>>([]);

        public Task<IReadOnlyList<QualificationRequirement>> QualificationRequirementsAsync(TenantId tenant, string capability, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<QualificationRequirement>>([]);
    }

    private sealed class InMemoryIncidentLog : IOperationalIncidentLog
    {
        private readonly ConcurrentBag<OperationalIncidentRecord> _records = [];

        public Task<OperationalIncidentRecord> RecordAsync(OperationalIncidentRecord incident, CancellationToken cancellationToken = default)
        {
            _records.Add(incident);
            return Task.FromResult(incident);
        }

        public Task<IReadOnlyList<OperationalIncidentRecord>> ListAsync(OperationalIncidentQuery query, CancellationToken cancellationToken = default)
        {
            int limit = Math.Clamp(query.Limit, 1, 200);
            IEnumerable<OperationalIncidentRecord> filtered = _records.Where(r => r.TenantId == query.TenantId);
            if (query.AffectedFamily.HasValue)
            {
                filtered = filtered.Where(r => r.AffectedFamily == query.AffectedFamily.Value);
            }

            if (!string.IsNullOrWhiteSpace(query.ScopeKey))
            {
                string scope = query.ScopeKey.Trim();
                filtered = filtered.Where(r => string.Equals(r.ScopeKey, scope, StringComparison.Ordinal));
            }

            return Task.FromResult<IReadOnlyList<OperationalIncidentRecord>>(
                filtered.OrderByDescending(r => r.OccurredAtUtc).Take(limit).ToList());
        }
    }
}
