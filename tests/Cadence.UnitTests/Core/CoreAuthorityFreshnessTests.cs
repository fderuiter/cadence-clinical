using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Kernel;
using Cadence.Kernel.Trust;

using FluentAssertions;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.UnitTests.Core;

public sealed class CoreAuthorityFreshnessTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 14, 18, 0, 0, TimeSpan.Zero);

    [Fact]
    [Trait("Category", "GxP_OQ")]
    public async Task IsAuthorizedAsync_AllowsFreshGrantedCallerWithinOneSecond()
    {
        var clock = new FixedGxPClock(BaseTime);
        (IGxPAuthorityStore store, IGxPAuthorityEvaluator evaluator) = BuildEvaluator(clock, new StubControlPlane(isRevoked: false));
        var tenantId = ClinicalTenantId.New();
        store.Grant(tenantId, "pi-user", "folio.crf.sign", "study:s1");

        GxPCallerContext caller = CreateCaller(tenantId, "pi-user", authorityCheckedAt: BaseTime.AddMilliseconds(-500));

        bool allowed = await evaluator.IsAuthorizedAsync(caller, "folio.crf.sign", "study:s1", TestContext.Current.CancellationToken);

        allowed.Should().BeTrue();
    }

    [Fact]
    [Trait("Category", "GxP_OQ")]
    public async Task IsAuthorizedAsync_FailsClosedWhenAuthorityCheckedAtExceedsOneSecond()
    {
        var clock = new FixedGxPClock(BaseTime);
        (IGxPAuthorityStore store, IGxPAuthorityEvaluator evaluator) = BuildEvaluator(clock, new StubControlPlane(isRevoked: false));
        var tenantId = ClinicalTenantId.New();
        store.Grant(tenantId, "pi-user", "folio.crf.sign", "study:s1");

        GxPCallerContext caller = CreateCaller(tenantId, "pi-user", authorityCheckedAt: BaseTime.AddMilliseconds(-1001));

        bool allowed = await evaluator.IsAuthorizedAsync(caller, "folio.crf.sign", "study:s1", TestContext.Current.CancellationToken);

        allowed.Should().BeFalse("authority checked timestamp older than 1 second must fail closed");
    }

    [Fact]
    [Trait("Category", "GxP_OQ")]
    public async Task IsAuthorizedAsync_FailsClosedWhenAuthorityCheckedAtExceedsFutureClockSkew()
    {
        var clock = new FixedGxPClock(BaseTime);
        (IGxPAuthorityStore store, IGxPAuthorityEvaluator evaluator) = BuildEvaluator(clock, new StubControlPlane(isRevoked: false));
        var tenantId = ClinicalTenantId.New();
        store.Grant(tenantId, "pi-user", "folio.crf.sign", "study:s1");

        GxPCallerContext caller = CreateCaller(tenantId, "pi-user", authorityCheckedAt: BaseTime.AddMilliseconds(500));

        bool allowed = await evaluator.IsAuthorizedAsync(caller, "folio.crf.sign", "study:s1", TestContext.Current.CancellationToken);

        allowed.Should().BeFalse("future-skewed X-Authority-Checked-At beyond 250ms must fail closed");
    }

    [Fact]
    [Trait("Category", "GxP_OQ")]
    public async Task IsAuthorizedAsync_FailsClosedWhenDurableKernelRevocationIsActive()
    {
        var clock = new FixedGxPClock(BaseTime);
        (IGxPAuthorityStore store, IGxPAuthorityEvaluator evaluator) = BuildEvaluator(clock, new StubControlPlane(isRevoked: true));
        var tenantId = ClinicalTenantId.New();
        store.Grant(tenantId, "pi-user", "folio.crf.sign", "study:s1");

        GxPCallerContext caller = CreateCaller(tenantId, "pi-user", authorityCheckedAt: BaseTime.AddMilliseconds(-100));

        bool allowed = await evaluator.IsAuthorizedAsync(caller, "folio.crf.sign", "study:s1", TestContext.Current.CancellationToken);

        allowed.Should().BeFalse("durable Kernel revocation must override any cached or local grant");
    }

    [Fact]
    [Trait("Category", "GxP_OQ")]
    public async Task IsAuthorizedAsync_FailsClosedWhenControlPlaneThrows()
    {
        var clock = new FixedGxPClock(BaseTime);
        (IGxPAuthorityStore store, IGxPAuthorityEvaluator evaluator) = BuildEvaluator(clock, new StubControlPlane(throwOnCheck: true));
        var tenantId = ClinicalTenantId.New();
        store.Grant(tenantId, "pi-user", "folio.crf.sign", "study:s1");

        GxPCallerContext caller = CreateCaller(tenantId, "pi-user", authorityCheckedAt: BaseTime.AddMilliseconds(-100));

        bool allowed = await evaluator.IsAuthorizedAsync(caller, "folio.crf.sign", "study:s1", TestContext.Current.CancellationToken);

        allowed.Should().BeFalse("authority evaluator must fail closed when Kernel revocation check fails");
    }

    [Fact]
    [Trait("Category", "GxP_OQ")]
    public async Task IsAuthorizedAsync_FailsClosedWhenStoreExplicitlyRevokesGrant()
    {
        var clock = new FixedGxPClock(BaseTime);
        (IGxPAuthorityStore store, IGxPAuthorityEvaluator evaluator) = BuildEvaluator(clock, new StubControlPlane(isRevoked: false));
        var tenantId = ClinicalTenantId.New();
        store.Grant(tenantId, "pi-user", "folio.crf.sign", "study:s1");
        store.Revoke(tenantId, "pi-user", "folio.crf.sign", "study:s1");

        GxPCallerContext caller = CreateCaller(tenantId, "pi-user", authorityCheckedAt: BaseTime.AddMilliseconds(-100));

        bool allowed = await evaluator.IsAuthorizedAsync(caller, "folio.crf.sign", "study:s1", TestContext.Current.CancellationToken);

        allowed.Should().BeFalse("explicitly revoked capability in Core authority store must fail closed");
    }

    private static (IGxPAuthorityStore Store, IGxPAuthorityEvaluator Evaluator) BuildEvaluator(
        IGxPClock clock,
        IKernelAuthorityControlPlane controlPlane)
    {
        var services = new ServiceCollection();
        services.AddSingleton(clock);
        services.AddSingleton(controlPlane);
        services.AddCadenceCoreGxP();
        ServiceProvider provider = services.BuildServiceProvider();
        return (
            provider.GetRequiredService<IGxPAuthorityStore>(),
            provider.GetRequiredService<IGxPAuthorityEvaluator>());
    }

    private static GxPCallerContext CreateCaller(
        ClinicalTenantId tenantId,
        string actorId,
        DateTimeOffset? authorityCheckedAt) =>
        new(
            actorId,
            tenantId,
            new HashSet<string>(["investigator"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["site-1"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["study:s1"], StringComparer.OrdinalIgnoreCase),
            IsParticipant: false,
            ParticipantSubject: null,
            DisplayName: "Dr. PI",
            AuthorityCheckedAt: authorityCheckedAt,
            SessionId: "sess-core-1",
            AuthenticatedAt: BaseTime.AddMinutes(-5));

    private sealed class FixedGxPClock(DateTimeOffset utcNow) : IGxPClock
    {
        public DateTimeOffset UtcNow { get; set; } = utcNow;
    }

    private sealed class StubControlPlane(bool isRevoked = false, bool throwOnCheck = false) : IKernelAuthorityControlPlane
    {
        public Task<DateTimeOffset?> GetSessionActivityAsync(TenantId tenantId, string sessionKey, CancellationToken cancellationToken = default) =>
            Task.FromResult<DateTimeOffset?>(null);

        public Task RecordSessionActivityAsync(TenantId tenantId, string sessionKey, string actorId, DateTimeOffset activityAt, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task ClearSessionActivityAsync(TenantId tenantId, string sessionKey, DateTimeOffset clearedAt, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<KernelRevocationCheckResult> CheckRevocationAsync(
            TenantId tenantId,
            string actorId,
            string? sessionId,
            DateTimeOffset now,
            DateTimeOffset? authenticatedAt = null,
            CancellationToken cancellationToken = default)
        {
            if (throwOnCheck)
            {
                throw new InvalidOperationException("Simulated Kernel control-plane outage.");
            }

            return Task.FromResult(isRevoked
                ? new KernelRevocationCheckResult(true, BaseTime.AddSeconds(-2), "PRIVILEGED_LOGOUT", "session")
                : new KernelRevocationCheckResult(false, null, null, null));
        }

        public Task<KernelRevocationRecordResult> RecordRevocationAsync(
            TenantId tenantId,
            string actorId,
            string? sessionId,
            DateTimeOffset revokedAt,
            string reason,
            string revokedBy,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<KernelRefreshFamilyIssueResult> IssueRefreshFamilyAsync(
            TenantId tenantId,
            KernelIssueRefreshFamilyRequest request,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<KernelRefreshRotationResult> RotateRefreshTokenAsync(
            TenantId tenantId,
            string presentedTokenHash,
            string replacementTokenHash,
            DateTimeOffset now,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<KernelRefreshRevokeResult> RevokeRefreshFamilyAsync(
            TenantId tenantId,
            string familyId,
            string? expectedActorId,
            DateTimeOffset revokedAt,
            string reason,
            string revokedBy,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<KernelRefreshRevokeResult> RevokeActorAsync(
            TenantId tenantId,
            string actorId,
            string? sessionId,
            DateTimeOffset revokedAt,
            string reason,
            string revokedBy,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<bool> IsRefreshFamilyRevokedAsync(
            TenantId tenantId,
            string familyId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(false);
    }
}
