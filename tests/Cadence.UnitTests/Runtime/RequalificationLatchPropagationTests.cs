using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Persistence.Runtime;
using Cadence.Kernel.References;
using Cadence.Kernel.Runtime;
using Cadence.Kernel.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;
using Cadence.Security.Authentication;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;

using FluentAssertions;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Xunit;

namespace Cadence.UnitTests.Runtime;

/// <summary>
/// Verifies durable cluster-wide requalification latch persistence across restarts, multi-replica fan-out
/// (both healthy and unhealthy local replicas), and platform-scoped authorization + audit recording on
/// <c>Cadence.Kernel.Host</c> (<c>CORE-FEAT-750</c>).
/// </summary>
public sealed class RequalificationLatchPropagationTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 12, 18, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task RestartSurvival_LatchedFamilyRemainsBlockedOnFreshEvaluator_UntilExplicitRequalify()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var clock = new FixedClock(FixedNow);
        var sharedStore = new InMemoryOperationFamilyRequalificationLatchStore(clock);

        var probeBeforeRestart = new ToggleableCachedProbe { Healthy = false };
        var evaluatorBeforeRestart = new KernelOperationFamilyReadinessEvaluator(
            [probeBeforeRestart],
            clock,
            hostIdentity: new RuntimeHostIdentity("replica-a"),
            latchStore: sharedStore);

        OperationFamilyReadiness failedAdmission = await evaluatorBeforeRestart.EvaluateAdmissionAsync(
            OperationFamily.ClinicalWrite, ct);
        failedAdmission.Status.Should().Be(OperationFamilyStatus.Unready);
        failedAdmission.RequiresRequalification.Should().BeTrue();
        failedAdmission.IsAdmissible.Should().BeFalse();

        // Simulate process restart after dependency silently recovers: brand-new evaluator with empty local state.
        var probeAfterRestart = new ToggleableCachedProbe { Healthy = true };
        var evaluatorAfterRestart = new KernelOperationFamilyReadinessEvaluator(
            [probeAfterRestart],
            clock,
            hostIdentity: new RuntimeHostIdentity("replica-a-restarted"),
            latchStore: sharedStore);

        OperationFamilyReadiness postRestartAdmission = await evaluatorAfterRestart.EvaluateAdmissionAsync(
            OperationFamily.ClinicalWrite, ct);
        postRestartAdmission.Status.Should().Be(OperationFamilyStatus.Requalifying);
        postRestartAdmission.RequiresRequalification.Should().BeTrue();
        postRestartAdmission.IsAdmissible.Should().BeFalse();

        // Explicit audited requalification clears the durable latch and records actor + reason.
        OperationFamilyReadiness requalified = await evaluatorAfterRestart.RequalifyAsync(
            OperationFamily.ClinicalWrite,
            actorId: "platform-admin@cadence.test",
            reason: "Verified DB and validation recovery after restart.",
            cancellationToken: ct);
        requalified.Status.Should().Be(OperationFamilyStatus.Ready);
        requalified.RequiresRequalification.Should().BeFalse();
        requalified.IsAdmissible.Should().BeTrue();

        OperationFamilyLatchState? durableState = await sharedStore.GetStateAsync(OperationFamily.ClinicalWrite, ct);
        durableState.Should().NotBeNull();
        durableState!.RequiresRequalification.Should().BeFalse();
        durableState.ActorId.Should().Be("platform-admin@cadence.test");
        durableState.Reason.Should().Be("Verified DB and validation recovery after restart.");
    }

    [Fact]
    public async Task MultiReplicaFanOut_RequalifyOnReplicaB_ClearsLatchOnHealthyReplicaA_AfterFreshLocalProbe()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var clock = new FixedClock(FixedNow);
        var sharedStore = new InMemoryOperationFamilyRequalificationLatchStore(clock);

        var probeA = new ToggleableCachedProbe { Healthy = false };
        var probeB = new ToggleableCachedProbe { Healthy = true };

        var replicaA = new KernelOperationFamilyReadinessEvaluator(
            [probeA], clock, hostIdentity: new RuntimeHostIdentity("replica-a"), latchStore: sharedStore);
        var replicaB = new KernelOperationFamilyReadinessEvaluator(
            [probeB], clock, hostIdentity: new RuntimeHostIdentity("replica-b"), latchStore: sharedStore);

        // Replica A fails and latches ClinicalWrite cluster-wide.
        OperationFamilyReadiness replicaAFailed = await replicaA.EvaluateAdmissionAsync(OperationFamily.ClinicalWrite, ct);
        replicaAFailed.IsAdmissible.Should().BeFalse();
        replicaAFailed.RequiresRequalification.Should().BeTrue();

        // Replica B also observes the cluster-wide latch even though its own local probe is healthy.
        OperationFamilyReadiness replicaBLatched = await replicaB.EvaluateAdmissionAsync(OperationFamily.ClinicalWrite, ct);
        replicaBLatched.Status.Should().Be(OperationFamilyStatus.Requalifying);
        replicaBLatched.IsAdmissible.Should().BeFalse();

        // Replica A's dependency recovers, though its cached probe still holds the stale unhealthy result.
        probeA.Healthy = true;
        int probeCountBeforeFanOut = probeA.ProbeCount;

        // Platform operator requalifies on Replica B.
        OperationFamilyReadiness replicaBRequalified = await replicaB.RequalifyAsync(
            OperationFamily.ClinicalWrite,
            actorId: "sysadmin-ops@cadence.test",
            reason: "Cluster incident INC-42 resolved.",
            cancellationToken: ct);
        replicaBRequalified.IsAdmissible.Should().BeTrue();

        // Replica A observes the newer durable requalification sequence, invalidates its local cache,
        // runs a fresh local probe, clears its latch, and resumes writes.
        OperationFamilyReadiness replicaAAfterFanOut = await replicaA.EvaluateAdmissionAsync(
            OperationFamily.ClinicalWrite, ct);
        replicaAAfterFanOut.Status.Should().Be(OperationFamilyStatus.Ready);
        replicaAAfterFanOut.RequiresRequalification.Should().BeFalse();
        replicaAAfterFanOut.IsAdmissible.Should().BeTrue();
        probeA.InvalidateCount.Should().BeGreaterThan(0);
        probeA.ProbeCount.Should().BeGreaterThan(probeCountBeforeFanOut);
    }

    [Fact]
    public async Task MultiReplicaFanOut_RequalifyOnReplicaB_KeepsUnhealthyReplicaAFailClosed()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var clock = new FixedClock(FixedNow);
        var sharedStore = new InMemoryOperationFamilyRequalificationLatchStore(clock);

        var probeA = new ToggleableCachedProbe { Healthy = false };
        var probeB = new ToggleableCachedProbe { Healthy = true };

        var replicaA = new KernelOperationFamilyReadinessEvaluator(
            [probeA], clock, hostIdentity: new RuntimeHostIdentity("replica-a"), latchStore: sharedStore);
        var replicaB = new KernelOperationFamilyReadinessEvaluator(
            [probeB], clock, hostIdentity: new RuntimeHostIdentity("replica-b"), latchStore: sharedStore);

        // Replica A fails and latches.
        (await replicaA.EvaluateAdmissionAsync(OperationFamily.ClinicalWrite, ct)).IsAdmissible.Should().BeFalse();

        // Replica B is healthy and succeeds requalification.
        OperationFamilyReadiness replicaBRequalified = await replicaB.RequalifyAsync(
            OperationFamily.ClinicalWrite,
            actorId: "sysadmin-ops@cadence.test",
            reason: "Replica B verified healthy.",
            cancellationToken: ct);
        replicaBRequalified.IsAdmissible.Should().BeTrue();

        // Replica A is STILL locally unhealthy; when it runs its fresh local probe, it MUST stay fail-closed.
        OperationFamilyReadiness replicaAStillUnhealthy = await replicaA.EvaluateAdmissionAsync(
            OperationFamily.ClinicalWrite, ct);
        replicaAStillUnhealthy.Status.Should().Be(OperationFamilyStatus.Unready);
        replicaAStillUnhealthy.RequiresRequalification.Should().BeTrue();
        replicaAStillUnhealthy.IsAdmissible.Should().BeFalse();
    }

    [Fact]
    public async Task KernelHostRequalify_RequiresPlatformOperatorRoleAndCapability_AndAuditsActorAndReason()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var tenantId = TenantId.New();
        var clock = new FixedClock(FixedNow);
        var sharedStore = new InMemoryOperationFamilyRequalificationLatchStore(clock);
        var probe = new ToggleableCachedProbe { Healthy = false };
        var authorityStore = new InMemoryAuthorityStore();
        var incidentLog = new RecordingOperationalIncidentLog();
        var tenantDirectory = new FakeTenantDirectory(tenantId.Value.ToString("D"), tenantId);

        const string tenantOperatorSub = "tenant-ops-01";
        const string sysadminWithoutCapSub = "sysadmin-nocap-01";
        const string platformAdminSub = "platform-ops-01";

        authorityStore.AddGrant(IssueGrant(tenantId, Actor.Person(tenantOperatorSub), "core.operations.manage"));
        authorityStore.AddGrant(IssueGrant(tenantId, Actor.Person(platformAdminSub), "core.operations.manage"));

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
                        services.AddSingleton<IOperationFamilyRequalificationLatchStore>(sharedStore);
                        services.AddSingleton<IOperationFamilyReadinessDependency>(probe);
                        services.RemoveAll<ITenantDirectory>();
                        services.AddSingleton<ITenantDirectory>(tenantDirectory);
                        services.RemoveAll<IAuthorityStore>();
                        services.AddSingleton<IAuthorityStore>(authorityStore);
                        services.RemoveAll<IOperationalIncidentLog>();
                        services.AddSingleton<IOperationalIncidentLog>(incidentLog);
                    }));

        // Trip and latch ClinicalWrite, then recover the underlying probe.
        using HttpClient adminClient = factory.CreateSignedClient(
            new GatewayIdentity(platformAdminSub, ["platform_admin"], [], TenantId: tenantId.Value.ToString("D")));
        HttpResponseMessage blockedWrite = await adminClient.PostAsJsonAsync(
            "/api/v1/kernel/studies",
            new { code = "STUDY-LATCH", title = "Latch trigger" },
            ct);
        blockedWrite.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);

        probe.Healthy = true;

        // 1. Tenant-scoped holder of core.operations.manage (without platform-operator role) is denied 403.
        using HttpClient tenantOpsClient = factory.CreateSignedClient(
            new GatewayIdentity(tenantOperatorSub, ["monitor"], [], TenantId: tenantId.Value.ToString("D")));
        HttpResponseMessage tenantDenied = await tenantOpsClient.PostAsJsonAsync(
            "/api/v1/kernel/operations/requalify",
            new { family = "ClinicalWrite", reason = "Tenant user attempting host-wide requalify" },
            ct);
        tenantDenied.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 2. Platform-operator role WITHOUT core.operations.manage grant is also denied 403.
        using HttpClient noCapClient = factory.CreateSignedClient(
            new GatewayIdentity(sysadminWithoutCapSub, ["sysadmin"], [], TenantId: tenantId.Value.ToString("D")));
        HttpResponseMessage noCapDenied = await noCapClient.PostAsJsonAsync(
            "/api/v1/kernel/operations/requalify",
            new { family = "ClinicalWrite", reason = "Sysadmin without manage capability" },
            ct);
        noCapDenied.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Latch is still active after both denied attempts.
        (await sharedStore.GetStateAsync(OperationFamily.ClinicalWrite, ct))!
            .RequiresRequalification.Should().BeTrue();

        // 3. Platform operator WITH core.operations.manage succeeds, clears durable latch, and audits incident.
        HttpResponseMessage allowed = await adminClient.PostAsJsonAsync(
            "/api/v1/kernel/operations/requalify",
            new { family = "ClinicalWrite", reason = "INC-99 verified healthy across cluster" },
            ct);
        allowed.StatusCode.Should().Be(HttpStatusCode.OK);
        JsonElement body = await allowed.Content.ReadFromJsonAsync<JsonElement>(ct);
        body.GetProperty("is_admissible").GetBoolean().Should().BeTrue();
        body.GetProperty("requires_requalification").GetBoolean().Should().BeFalse();

        OperationFamilyLatchState? clearedState = await sharedStore.GetStateAsync(OperationFamily.ClinicalWrite, ct);
        clearedState.Should().NotBeNull();
        clearedState!.RequiresRequalification.Should().BeFalse();
        clearedState.ActorId.Should().Be(platformAdminSub);
        clearedState.Reason.Should().Be("INC-99 verified healthy across cluster");

        incidentLog.Records.Should().ContainSingle(r =>
            r.Category == "runtime.requalification"
            && r.AffectedFamily == OperationFamily.ClinicalWrite
            && r.Summary.Contains(platformAdminSub, StringComparison.Ordinal)
            && r.Summary.Contains("INC-99 verified healthy across cluster", StringComparison.Ordinal));
    }

    private static Grant IssueGrant(TenantId tenantId, Actor grantee, string capability)
    {
        CommandResult<Grant> result = Grant.Issue(
            GrantId.New(),
            tenantId,
            grantee,
            capability,
            roleId: null,
            AuthorityScope.Tenant(),
            validFrom: FixedNow.AddMinutes(-5),
            validTo: null,
            withGrantOption: false,
            parentGrantId: null,
            issuedBy: Actor.ServiceAccount("platform-admin"),
            recordedAt: FixedNow.AddMinutes(-5));
        result.IsSuccess.Should().BeTrue();
        return result.Value!;
    }

    private sealed class FixedClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow => utcNow;
    }

    private sealed class ToggleableCachedProbe : IOperationFamilyReadinessDependency, ICachedReadinessDependency
    {
        private static readonly IReadOnlySet<OperationFamily> Families = new HashSet<OperationFamily>
        {
            OperationFamily.ClinicalWrite,
        };

        private DependencyProbeResult? _cached;

        public bool Healthy { get; set; } = true;

        public int ProbeCount { get; private set; }

        public int InvalidateCount { get; private set; }

        public string Name => "unit-test-cached-clinical-write-probe";

        public IReadOnlySet<OperationFamily> AffectedFamilies => Families;

        public void InvalidateCache()
        {
            InvalidateCount++;
            _cached = null;
        }

        public Task<DependencyProbeResult> ProbeAsync(CancellationToken cancellationToken = default)
        {
            if (_cached is not null)
            {
                return Task.FromResult(_cached);
            }

            ProbeCount++;
            _cached = new DependencyProbeResult(
                Name,
                IsHealthy: Healthy,
                Reason: Healthy ? "Healthy" : "Injected unit-test readiness failure.",
                CheckedAtUtc: FixedNow);
            return Task.FromResult(_cached);
        }
    }

    private sealed class FakeTenantDirectory(string expectedCode, TenantId tenantId) : ITenantDirectory
    {
        public Task<TenantId?> FindActiveByCodeAsync(string code, CancellationToken cancellationToken) =>
            Task.FromResult(string.Equals(code, expectedCode, StringComparison.OrdinalIgnoreCase)
                ? tenantId
                : (TenantId?)null);
    }

    private sealed class InMemoryAuthorityStore : IAuthorityStore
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

    private sealed class RecordingOperationalIncidentLog : IOperationalIncidentLog
    {
        public List<OperationalIncidentRecord> Records { get; } = [];

        public Task<OperationalIncidentRecord> RecordAsync(
            OperationalIncidentRecord incident,
            CancellationToken cancellationToken = default)
        {
            Records.Add(incident);
            return Task.FromResult(incident);
        }

        public Task<IReadOnlyList<OperationalIncidentRecord>> ListAsync(
            OperationalIncidentQuery query,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<OperationalIncidentRecord>>(Records);
    }
}
