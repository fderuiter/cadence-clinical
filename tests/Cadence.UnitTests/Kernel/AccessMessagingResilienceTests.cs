using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Application.Identity;
using Cadence.Kernel.Application.Messaging;
using Cadence.Kernel.Application.Resilience;
using Cadence.Testing.Time;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Kernel;

/// <summary>
/// Verifies Wave 5 P0 requirements: <c>WORK-FEAT-770</c> (delegated lockout clearance),
/// <c>WORK-FEAT-771</c> (conditional account security state updates),
/// <c>WORK-FEAT-774</c> (inbound message archive/parse-error outcomes), and
/// <c>WORK-NFR-707</c> (60-minute restore rehearsal verification).
/// </summary>
public sealed class AccessMessagingResilienceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 17, 0, 0, TimeSpan.Zero);
    private readonly FakeClock _clock = new(Now);
    private readonly TenantId _tenant = TenantId.New();

    [Fact]
    public async Task WorkFeat770_ClearAccountLockout_StoredRoleAuthorityAndDeniedCases()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new InMemoryAccountSecurityStore();
        var service = new AccountSecurityStewardshipService(store, _clock);

        var siteUser = new AccountSecurityRecord(Guid.CreateVersion7(), _tenant, "SiteCoordinator", isLocked: true, failedAttemptCount: 5);
        var privilegedAdmin = new AccountSecurityRecord(Guid.CreateVersion7(), _tenant, "SystemAdmin", isLocked: true, failedAttemptCount: 7);
        store.Add(siteUser);
        store.Add(privilegedAdmin);

        var siteDelegatedOp = new DelegatedSecurityAuthority(
            "site-admin@site.test",
            new HashSet<string>(StringComparer.Ordinal) { AccountSecurityCapabilities.UnlockAccount },
            new HashSet<string>(StringComparer.Ordinal) { "SiteCoordinator" });
        var noAuthority = new DelegatedSecurityAuthority(
            "viewer@site.test",
            new HashSet<string>(StringComparer.Ordinal),
            new HashSet<string>(StringComparer.Ordinal));

        // Authorized: operator authorized for stored role unlocks account and resets failed attempts
        var unlocked = await service.ClearLockoutAsync(_tenant, siteUser.AccountId, null, siteDelegatedOp, ct);
        unlocked.IsSuccess.Should().BeTrue();
        siteUser.IsLocked.Should().BeFalse();
        siteUser.FailedAttemptCount.Should().Be(0);

        // Boundary: editor lacking authority over stored role submits altered role description -> denied, stays locked
        var spoofed = await service.ClearLockoutAsync(_tenant, privilegedAdmin.AccountId, "SiteCoordinator", siteDelegatedOp, ct);
        spoofed.IsSuccess.Should().BeFalse();
        spoofed.Error.Should().Be(AccountSecurityErrors.Unauthorized);
        privilegedAdmin.IsLocked.Should().BeTrue();
        privilegedAdmin.FailedAttemptCount.Should().Be(7);

        // Missing authority: denied and stays locked
        var denied = await service.ClearLockoutAsync(_tenant, privilegedAdmin.AccountId, null, noAuthority, ct);
        denied.IsSuccess.Should().BeFalse();
        denied.Error.Should().Be(AccountSecurityErrors.Unauthorized);
        privilegedAdmin.IsLocked.Should().BeTrue();
    }

    [Fact]
    public async Task WorkFeat771_GuardAccountSecurityStateUpdates_MatchingStaleAndUnauthorized()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new InMemoryAccountSecurityStore();
        var service = new AccountSecurityStewardshipService(store, _clock);

        var account = new AccountSecurityRecord(Guid.CreateVersion7(), _tenant, "SiteCoordinator", isLocked: false, failedAttemptCount: 2, securityCounterValue: "2");
        store.Add(account);

        var explicitComponent = new DelegatedSecurityAuthority(
            "identity-security-worker",
            new HashSet<string>(StringComparer.Ordinal) { AccountSecurityCapabilities.UpdateSecurityState },
            new HashSet<string>(StringComparer.Ordinal),
            HasExplicitSecurityServiceAuthority: true);
        var generalAdminWithoutExplicitServiceGrant = new DelegatedSecurityAuthority(
            "general-admin@site.test",
            new HashSet<string>(StringComparer.Ordinal) { AccountSecurityCapabilities.UnlockAccount },
            new HashSet<string>(StringComparer.Ordinal) { "SiteCoordinator" },
            HasExplicitSecurityServiceAuthority: false);

        // Authorized: matching expected value updates stored counter
        var updated = await service.UpdateSecurityStateConditionallyAsync(_tenant, account.AccountId, "2", "3", explicitComponent, ct);
        updated.IsSuccess.Should().BeTrue();
        account.SecurityCounterValue.Should().Be("3");

        // Boundary: stale expected value ("2") is rejected and newer stored value ("3") is retained
        var stale = await service.UpdateSecurityStateConditionallyAsync(_tenant, account.AccountId, "2", "4", explicitComponent, ct);
        stale.IsSuccess.Should().BeFalse();
        stale.Error.Should().Be(AccountSecurityErrors.PreconditionFailed);
        account.SecurityCounterValue.Should().Be("3");

        // Missing explicit authority: denied and no state change committed
        var denied = await service.UpdateSecurityStateConditionallyAsync(_tenant, account.AccountId, "3", "0", generalAdminWithoutExplicitServiceGrant, ct);
        denied.IsSuccess.Should().BeFalse();
        denied.Error.Should().Be(AccountSecurityErrors.Unauthorized);
        account.SecurityCounterValue.Should().Be("3");
    }

    [Fact]
    public async Task WorkFeat774_RecordInboundProcessingOutcome_ArchivedParseErrorIdempotencyAndDenied()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new InMemoryInboundMessageStore();
        var service = new InboundMessageProcessorService(store, new JsonPayloadParser(), _clock);
        var workerGrants = new HashSet<string>(StringComparer.Ordinal) { InboundMessagingCapabilities.ProcessInboundMessage };
        var noGrants = new HashSet<string>(StringComparer.Ordinal);

        var validMsg = new InboundMessageRecord(Guid.CreateVersion7(), _tenant, "{\"resourceType\":\"Observation\"}");
        var badMsg = new InboundMessageRecord(Guid.CreateVersion7(), _tenant, "<<<MALFORMED_HL7>>>");
        store.Add(validMsg);
        store.Add(badMsg);

        // Missing authority: denied and message stays queued
        var denied = await service.ProcessMessageAsync(_tenant, validMsg.MessageId, "unauth-worker", noGrants, ct);
        denied.IsSuccess.Should().BeFalse();
        denied.Error.Should().Be(InboundMessagingErrors.Unauthorized);
        validMsg.Outcome.Should().Be(InboundMessageOutcomeKind.Queued);

        // Authorized valid message -> archived outcome recorded once; competing duplicate attempt rejected
        var archived = await service.ProcessMessageAsync(_tenant, validMsg.MessageId, "worker-1", workerGrants, ct);
        archived.IsSuccess.Should().BeTrue();
        validMsg.Outcome.Should().Be(InboundMessageOutcomeKind.Archived);
        validMsg.ArchivedOutcomeCount.Should().Be(1);

        var duplicateAttempt = await service.ProcessMessageAsync(_tenant, validMsg.MessageId, "worker-2", workerGrants, ct);
        duplicateAttempt.IsSuccess.Should().BeFalse();
        duplicateAttempt.Error.Should().Be(InboundMessagingErrors.AlreadyProcessingOrCompleted);
        validMsg.ArchivedOutcomeCount.Should().Be(1);

        // Boundary: unparseable message -> ParseError recorded and zero Archived outcomes
        var failed = await service.ProcessMessageAsync(_tenant, badMsg.MessageId, "worker-1", workerGrants, ct);
        failed.IsSuccess.Should().BeTrue();
        badMsg.Outcome.Should().Be(InboundMessageOutcomeKind.ParseError);
        badMsg.ParseErrorOutcomeCount.Should().Be(1);
        badMsg.ArchivedOutcomeCount.Should().Be(0);
    }

    [Fact]
    public async Task WorkNfr707_RestoreRehearsal_MeetsSixtyMinuteRtoRejectsOverrunAndUnauthorized()
    {
        var ct = TestContext.Current.CancellationToken;
        var opsGrants = new HashSet<string>(StringComparer.Ordinal) { RestoreRehearsalService.ExecuteRehearsalCapability };
        var noGrants = new HashSet<string>(StringComparer.Ordinal);

        // Authorized pre-release rehearsal completing in 18 minutes (< 60 min RTO)
        var fastClock = new FakeClock(Now);
        var fastService = new RestoreRehearsalService(new SimulatedRestoreDrillRunner(fastClock, TimeSpan.FromMinutes(18), merkleIntact: true), fastClock);
        var preRelease = await fastService.ExecuteRehearsalAsync(RestoreExerciseKind.PreRelease, "staging-eu-west", "ops@cadence.test", opsGrants, ct);
        preRelease.IsSuccess.Should().BeTrue();
        preRelease.Value!.WithinRtoBudget.Should().BeTrue();
        preRelease.Value.ElapsedRto.Should().Be(TimeSpan.FromMinutes(18));
        preRelease.Value.AuditMerkleChainIntact.Should().BeTrue();
        preRelease.Value.VerifiedAcknowledgedRevisions.Should().BeGreaterThan(0);

        // Quarterly Annex 11 rehearsal
        var quarterly = await fastService.ExecuteRehearsalAsync(RestoreExerciseKind.QuarterlyAnnex11, "staging-eu-west", "ops@cadence.test", opsGrants, ct);
        quarterly.IsSuccess.Should().BeTrue();
        quarterly.Value!.ExerciseKind.Should().Be(RestoreExerciseKind.QuarterlyAnnex11);

        // Boundary: restore exceeding 60 minutes fails closed with RtoBudgetExceeded
        var slowClock = new FakeClock(Now);
        var slowService = new RestoreRehearsalService(new SimulatedRestoreDrillRunner(slowClock, TimeSpan.FromMinutes(65), merkleIntact: true), slowClock);
        var overrun = await slowService.ExecuteRehearsalAsync(RestoreExerciseKind.PreRelease, "staging-eu-west", "ops@cadence.test", opsGrants, ct);
        overrun.IsSuccess.Should().BeFalse();
        overrun.Error.Should().Be(RestoreRehearsalErrors.RtoBudgetExceeded);

        // Unauthorized caller denied
        var denied = await fastService.ExecuteRehearsalAsync(RestoreExerciseKind.PreRelease, "staging-eu-west", "viewer@cadence.test", noGrants, ct);
        denied.IsSuccess.Should().BeFalse();
        denied.Error.Should().Be(RestoreRehearsalErrors.Unauthorized);
    }

    private sealed class InMemoryAccountSecurityStore : IAccountSecurityStore
    {
        private readonly Dictionary<Guid, AccountSecurityRecord> _records = [];
        public void Add(AccountSecurityRecord r) => _records[r.AccountId] = r;
        public Task<AccountSecurityRecord?> FindAsync(TenantId tenantId, Guid accountId, CancellationToken ct) =>
            Task.FromResult(_records.TryGetValue(accountId, out var r) && r.TenantId == tenantId ? r : null);
        public Task SaveAsync(AccountSecurityRecord record, CancellationToken ct)
        {
            _records[record.AccountId] = record;
            return Task.CompletedTask;
        }
    }

    private sealed class InMemoryInboundMessageStore : IInboundMessageStore
    {
        private readonly Dictionary<Guid, InboundMessageRecord> _records = [];
        public void Add(InboundMessageRecord r) => _records[r.MessageId] = r;
        public Task<InboundMessageRecord?> FindAsync(TenantId tenantId, Guid messageId, CancellationToken ct) =>
            Task.FromResult(_records.TryGetValue(messageId, out var r) && r.TenantId == tenantId ? r : null);
        public Task SaveAsync(InboundMessageRecord record, CancellationToken ct)
        {
            _records[record.MessageId] = record;
            return Task.CompletedTask;
        }
    }

    private sealed class JsonPayloadParser : IInboundMessageParser
    {
        public InboundParseResult TryParse(string rawPayload)
        {
            try
            {
                using var _ = System.Text.Json.JsonDocument.Parse(rawPayload);
                return new InboundParseResult(IsSuccess: true);
            }
            catch (System.Text.Json.JsonException ex)
            {
                return new InboundParseResult(IsSuccess: false, ex.Message);
            }
        }
    }

    private sealed class SimulatedRestoreDrillRunner(FakeClock clock, TimeSpan restoreDuration, bool merkleIntact) : IRestoreDrillRunner
    {
        public Task<RestoreRehearsalStage> CaptureConsistentBackupAsync(CancellationToken ct) =>
            Task.FromResult(new RestoreRehearsalStage("CaptureConsistentBackup", TimeSpan.FromMinutes(2), true, "Snapshot captured"));

        public Task<RestoreRehearsalStage> RestoreIsolatedInstanceAsync(CancellationToken ct)
        {
            clock.Advance(restoreDuration);
            return Task.FromResult(new RestoreRehearsalStage("RestoreIsolatedInstance", restoreDuration, true, "Isolated restore completed"));
        }

        public Task<(RestoreRehearsalStage Stage, int VerifiedRevisions, bool MerkleIntact)> VerifyRestoredIntegrityAsync(CancellationToken ct) =>
            Task.FromResult((new RestoreRehearsalStage("VerifyRestoredIntegrity", TimeSpan.FromSeconds(15), merkleIntact, "Merkle chain verified"), 42, merkleIntact));
    }
}
