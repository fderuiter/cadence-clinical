using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Execution.Application.Abstractions;
using Cadence.Apps.Execution.Application.Compliance;
using Cadence.Apps.Execution.Domain.Compliance;
using Cadence.Apps.Execution.Domain.Subjects;
using Cadence.Apps.Execution.Infrastructure.Persistence;
using Cadence.Apps.Execution.Infrastructure.Persistence.Repositories;
using Cadence.Database;
using Cadence.Kernel.Time;
using Cadence.Testing;
using Cadence.Testing.Time;
using Cadence.UnitTests.Fixtures.Execution;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;

using Xunit;

namespace Cadence.UnitTests.Execution.Compliance;

/// <summary>
/// Coverage for `MIG-SUBJ-020`'s <see cref="SiteComplianceApplicationService"/>: the eTMF-webhook
/// upsert-vs-create branch with explicit "no audit log row" assertions, the site-activation blocked/success
/// paths with an audit-entry-ordering assertion, and the always-200 compliance-status query for both the
/// row-exists and no-row cases. Uses the real <see cref="SiteComplianceRepository"/> against an EF Core
/// InMemory-backed <see cref="ExecutionDbContext"/> (matching `SiteComplianceRepositoryTests`'/
/// `SiteComplianceCacheConfigurationTests`' own established convention for this aggregate, and no
/// mocking-framework usage appears anywhere else in <c>tests/Cadence.UnitTests/Execution/</c>) plus a hand-rolled
/// <see cref="RecordingAuditLogWriter"/> that records every call for zero-calls/ordering assertions.
/// </summary>
public class SiteComplianceApplicationServiceTests
{
    private static readonly StudyCode Study = new("STUDY-COMPLIANCE-APP");
    private const string SiteId = "SITE-COMPLIANCE-APP";
    private const string Milestone = "SITE_ACTIVATION";

    private static readonly DateTimeOffset FixedActivatedAt = new(2026, 11, 20, 12, 30, 0, TimeSpan.Zero);

    private static ExecutionDbContext CreateContext(string databaseName) =>
        new(new DbContextOptionsBuilder<ExecutionDbContext>()
            .UseInMemoryDatabase(databaseName)
            .AddInterceptors(new GxPAuditInterceptor(() => "user-compliance-1", new FakeClock(FixedActivatedAt)))
            .Options);

    private static SiteComplianceApplicationService CreateService(
        ExecutionDbContext context,
        RecordingAuditLogWriter? auditLog = null,
        IClock? clock = null,
        IKernelLockGuard? lockGuard = null) =>
        new(new SiteComplianceRepository(context),
            auditLog ?? new RecordingAuditLogWriter(),
            new FakeCurrentAuditContextAccessor("user-compliance-1", "system_operation"),
            clock ?? new FakeClock(FixedActivatedAt),
            lockGuard);

    // ---- ApplyEtmfWebhookAsync: create branch ------------------------------------------------------

    [Fact]
    [GxPRequirement("PRD-SYS-001")]
    public async Task ApplyEtmfWebhookAsync_GivenNoExistingRow_CreatesNewRowWithVersionOneAndAuditsTheCaller()
    {
        string databaseName = Guid.NewGuid().ToString();
        var auditLog = new RecordingAuditLogWriter();
        var payload = new EtmfCompletenessWebhookPayload(
            Study.Value, SiteId, Milestone, IsComplete: true, MissingArtifacts: new[] { "Form-A" });

        await using (var context = CreateContext(databaseName))
        {
            var service = CreateService(context, auditLog);
            var result = await service.ApplyEtmfWebhookAsync(payload, TestContext.Current.CancellationToken);
            result.IsSuccess.Should().BeTrue();
        }

        await using var readContext = CreateContext(databaseName);
        var row = await readContext.SiteComplianceCaches.AsNoTracking()
            .SingleAsync(TestContext.Current.CancellationToken);
        row.Version.Should().Be(1);
        row.IsComplete.Should().BeTrue();
        row.MissingDocuments.Should().Equal("Form-A");

        var call = auditLog.Calls.Should().ContainSingle().Which;
        call.Action.Should().Be("ETMF_COMPLIANCE_UPDATE");
        call.EntityName.Should().Be("SiteComplianceCache");
        call.RecordId.Should().Be(row.Id.ToString());
        call.UserId.Should().Be("user-compliance-1");
    }

    [Fact]
    public async Task ApplyEtmfWebhookAsync_GivenNoExistingRowAndNullMissingArtifacts_CreatesRowWithEmptyMissingDocuments()
    {
        string databaseName = Guid.NewGuid().ToString();
        var payload = new EtmfCompletenessWebhookPayload(
            Study.Value, SiteId, Milestone, IsComplete: false, MissingArtifacts: null);

        await using (var context = CreateContext(databaseName))
        {
            var service = CreateService(context);
            await service.ApplyEtmfWebhookAsync(payload, TestContext.Current.CancellationToken);
        }

        await using var readContext = CreateContext(databaseName);
        var row = await readContext.SiteComplianceCaches.AsNoTracking()
            .SingleAsync(TestContext.Current.CancellationToken);
        row.MissingDocuments.Should().BeEmpty();
    }

    // ---- ApplyEtmfWebhookAsync: upsert (update) branch ---------------------------------------------

    [Fact]
    [GxPRequirement("PRD-SYS-001")]
    public async Task ApplyEtmfWebhookAsync_GivenExistingRowForSameKey_IncrementsVersionAndAuditsTheCaller()
    {
        string databaseName = Guid.NewGuid().ToString();
        var auditLog = new RecordingAuditLogWriter();

        await using (var seed = CreateContext(databaseName))
        {
            seed.SiteComplianceCaches.Add(SiteComplianceCache.Create(
                Study, new SiteCode(SiteId), Milestone, isComplete: false, new[] { "Form-A" }));
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var payload = new EtmfCompletenessWebhookPayload(
            Study.Value, SiteId, Milestone, IsComplete: true, MissingArtifacts: Array.Empty<string>());

        await using (var context = CreateContext(databaseName))
        {
            var service = CreateService(context, auditLog);
            var result = await service.ApplyEtmfWebhookAsync(payload, TestContext.Current.CancellationToken);
            result.IsSuccess.Should().BeTrue();
        }

        await using var readContext = CreateContext(databaseName);
        var row = await readContext.SiteComplianceCaches.AsNoTracking()
            .SingleAsync(TestContext.Current.CancellationToken);
        row.Version.Should().Be(2, "an upsert against an existing row increments the legacy plain-integer counter");
        row.IsComplete.Should().BeTrue();
        row.MissingDocuments.Should().BeEmpty("ApplyWebhookUpdate always fully replaces, never merges");

        var call = auditLog.Calls.Should().ContainSingle("both webhook branches audit the change").Which;
        call.Action.Should().Be("ETMF_COMPLIANCE_UPDATE");
        call.RecordId.Should().Be(row.Id.ToString());
        call.UserId.Should().Be("user-compliance-1");
    }

    [Fact]
    public async Task ApplyEtmfWebhookAsync_GivenNullSiteIdWithNoExistingRow_SucceedsAsNoOpSinceAggregateCannotRepresentASitelessRow()
    {
        // EtmfCompletenessWebhookPayload.SiteId is documented nullable ("study-level milestones are a
        // legitimate case"), but SiteComplianceCache.SiteCode (MIG-SUBJ-006) is non-nullable -- a
        // pre-existing gap between already-merged tickets, out of this ticket's scope to resolve (see this
        // ticket's own final report). The safest available behavior is a documented no-op: no exception, no
        // fabricated site, and -- per the "always upserts" contract -- still a successful result.
        string databaseName = Guid.NewGuid().ToString();
        var auditLog = new RecordingAuditLogWriter();
        var payload = new EtmfCompletenessWebhookPayload(
            Study.Value, SiteId: null, Milestone, IsComplete: true, MissingArtifacts: new[] { "Form-A" });

        await using var context = CreateContext(databaseName);
        var service = CreateService(context, auditLog);

        var result = await service.ApplyEtmfWebhookAsync(payload, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        (await context.SiteComplianceCaches.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        auditLog.Calls.Should().BeEmpty();
    }

    // ---- ActivateSiteAsync: blocked path ------------------------------------------------------------

    [Fact]
    [GxPRequirement("PRD-SYS-001")]
    public async Task ActivateSiteAsync_GivenNoComplianceRow_FailsWithBlockedActivationAndWritesAuditEntryFirst()
    {
        string databaseName = Guid.NewGuid().ToString();
        var auditLog = new RecordingAuditLogWriter();

        await using var context = CreateContext(databaseName);
        var service = CreateService(context, auditLog);

        var result = await service.ActivateSiteAsync(
            SiteId, new SiteActivationRequest(Study.Value), TestContext.Current.CancellationToken);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("BLOCKED_ACTIVATION");

        auditLog.Calls.Should().ContainSingle();
        auditLog.Calls[0].Action.Should().Be("BLOCKED_ACTIVATION");
        auditLog.Calls[0].EntityName.Should().Be("SiteComplianceCache");
        auditLog.Calls[0].RecordId.Should().Be(SiteId);
        auditLog.Calls[0].UserId.Should().Be("user-compliance-1");
    }

    [Fact]
    [GxPRequirement("PRD-SYS-001")]
    public async Task ActivateSiteAsync_GivenIncompleteComplianceRow_FailsWithBlockedActivationAndWritesAuditEntry()
    {
        string databaseName = Guid.NewGuid().ToString();
        var auditLog = new RecordingAuditLogWriter();

        await using (var seed = CreateContext(databaseName))
        {
            seed.SiteComplianceCaches.Add(SiteComplianceCache.Create(
                Study, new SiteCode(SiteId), Milestone, isComplete: false, new[] { "1572" }));
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var context = CreateContext(databaseName);
        var service = CreateService(context, auditLog);

        var result = await service.ActivateSiteAsync(
            SiteId, new SiteActivationRequest(Study.Value), TestContext.Current.CancellationToken);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("BLOCKED_ACTIVATION");
        auditLog.Calls.Should().ContainSingle(c => c.Action == "BLOCKED_ACTIVATION");
    }

    [Fact]
    [GxPRequirement("PRD-SYS-001")]
    public async Task ActivateSiteAsync_BlockedPath_AuditEntryIsDurablyCommittedBeforeTheFailureIsObservedByTheCaller()
    {
        // Strongest form of the "writes the audit entry before returning the failure" acceptance criterion:
        // IAuditLogWriter.WriteAsync only labels the next save (#4768), so a real EfAuditLogWriter + a
        // fresh, independent ExecutionDbContext re-query after ActivateSiteAsync returns proves the entry
        // was actually committed -- not merely staged -- by the time the caller observes the failure result.
        string databaseName = Guid.NewGuid().ToString();

        await using (var context = CreateContext(databaseName))
        {
            var service = new SiteComplianceApplicationService(
                new SiteComplianceRepository(context),
                new EfAuditLogWriter(context),
                new FakeCurrentAuditContextAccessor("user-compliance-1", "system_operation"),
                new FakeClock(FixedActivatedAt));

            var result = await service.ActivateSiteAsync(
                SiteId, new SiteActivationRequest(Study.Value), TestContext.Current.CancellationToken);

            result.IsFailure.Should().BeTrue();
        }

        await using var readContext = CreateContext(databaseName);
        var entry = await readContext.AuditLogEntries.AsNoTracking()
            .SingleAsync(TestContext.Current.CancellationToken);
        entry.Action.Should().Be("BLOCKED_ACTIVATION");
        entry.EntityId.Should().Be(SiteId);
    }

    // ---- ActivateSiteAsync: success path -------------------------------------------------------------

    [Fact]
    [GxPRequirement("PRD-SYS-001")]
    public async Task ActivateSiteAsync_GivenCompliantSite_SucceedsWritesSiteActivationAuditEntryAndDoesNotFlipIsComplete()
    {
        string databaseName = Guid.NewGuid().ToString();
        var auditLog = new RecordingAuditLogWriter();

        await using (var seed = CreateContext(databaseName))
        {
            seed.SiteComplianceCaches.Add(SiteComplianceCache.Create(
                Study, new SiteCode(SiteId), Milestone, isComplete: true, Array.Empty<string>()));
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using (var context = CreateContext(databaseName))
        {
            var service = CreateService(context, auditLog);
            var result = await service.ActivateSiteAsync(
                SiteId, new SiteActivationRequest(Study.Value), TestContext.Current.CancellationToken);

            result.IsSuccess.Should().BeTrue();
        }

        auditLog.Calls.Should().ContainSingle();
        auditLog.Calls[0].Action.Should().Be("SITE_ACTIVATION");

        // ActivateSiteAsync never itself flips IsComplete -- only the eTMF webhook does that.
        await using var readContext = CreateContext(databaseName);
        var row = await readContext.SiteComplianceCaches.AsNoTracking()
            .SingleAsync(TestContext.Current.CancellationToken);
        auditLog.Calls[0].RecordId.Should().Be(row.Id.ToString());
        row.IsComplete.Should().BeTrue();
        row.IsActivated.Should().BeTrue();
        row.ActivatedAt.Should().Be(FixedActivatedAt);
        row.ActivatedBy.Should().Be("user-compliance-1");
        row.Version.Should().Be(1, "activation must not touch the compliance row's own version counter");
    }

    [Fact]
    [GxPRequirement("PRD-SYS-001")]
    public async Task ActivateSiteAsync_CalledTwiceOnCompliantSite_IsIdempotentAcrossReloadsAndWritesSingleAuditEntry()
    {
        string databaseName = Guid.NewGuid().ToString();
        var clock = new FakeClock(FixedActivatedAt);

        await using (var seed = CreateContext(databaseName))
        {
            seed.SiteComplianceCaches.Add(SiteComplianceCache.Create(
                Study, new SiteCode(SiteId), Milestone, isComplete: true, Array.Empty<string>()));
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        // First activation persists state and writes exactly one SITE_ACTIVATION entry.
        await using (var firstCtx = CreateContext(databaseName))
        {
            var service = new SiteComplianceApplicationService(
                new SiteComplianceRepository(firstCtx),
                new EfAuditLogWriter(firstCtx),
                new FakeCurrentAuditContextAccessor("sponsor-dm-1", "Initial activation sign-off"),
                clock);

            var firstResult = await service.ActivateSiteAsync(
                SiteId, new SiteActivationRequest(Study.Value), TestContext.Current.CancellationToken);
            firstResult.IsSuccess.Should().BeTrue();
        }

        // Second activation at a later time is a clean no-op: returns true without adding duplicate audit rows.
        clock.Advance(TimeSpan.FromHours(1));
        await using (var secondCtx = CreateContext(databaseName))
        {
            var service = new SiteComplianceApplicationService(
                new SiteComplianceRepository(secondCtx),
                new EfAuditLogWriter(secondCtx),
                new FakeCurrentAuditContextAccessor("sponsor-dm-2", "Duplicate retry"),
                clock);

            var secondResult = await service.ActivateSiteAsync(
                SiteId, new SiteActivationRequest(Study.Value), TestContext.Current.CancellationToken);
            secondResult.IsSuccess.Should().BeTrue();

            var status = await service.GetComplianceStatusAsync(
                SiteId, Study.Value, Milestone, TestContext.Current.CancellationToken);
            status.IsActivated.Should().BeTrue();
            status.ActivatedAt.Should().Be(FixedActivatedAt);
            status.ActivatedBy.Should().Be("sponsor-dm-1");
        }

        await using var auditCtx = CreateContext(databaseName);
        var activationEntries = await auditCtx.AuditLogEntries.AsNoTracking()
            .Where(e => e.Action == "SITE_ACTIVATION")
            .ToListAsync(TestContext.Current.CancellationToken);
        activationEntries.Should().ContainSingle();
        activationEntries[0].UserId.Should().Be("sponsor-dm-1");
    }

    // ---- GetComplianceStatusAsync: always-200, no Result<T> wrapper --------------------------------

    [Fact]
    public void GetComplianceStatusAsync_MethodSignature_HasNoFailureReturnPath()
    {
        // Direct boundary check for the acceptance criterion's own wording: "verify the method signature
        // itself has no failure return path" -- the interface method must return the response directly,
        // never wrapped in Result<T>.
        MethodInfo method = typeof(ISiteComplianceApplicationService)
            .GetMethod(nameof(ISiteComplianceApplicationService.GetComplianceStatusAsync))!;

        method.ReturnType.Should().Be(typeof(Task<ComplianceStatusResponse>));
    }

    [Fact]
    public async Task GetComplianceStatusAsync_GivenNoExistingRow_ReturnsIncompleteWithEmptyMissingDocumentsAndNoException()
    {
        await using var context = CreateContext(Guid.NewGuid().ToString());
        var service = CreateService(context);

        ComplianceStatusResponse response = await service.GetComplianceStatusAsync(
            SiteId, Study.Value, Milestone, TestContext.Current.CancellationToken);

        response.IsComplete.Should().BeFalse();
        response.MissingDocuments.Should().BeEmpty();
        response.StudyId.Should().Be(Study);
        response.Milestone.Should().Be(Milestone);
    }

    [Fact]
    public async Task GetComplianceStatusAsync_GivenExistingRow_ReturnsItsCurrentState()
    {
        string databaseName = Guid.NewGuid().ToString();
        await using (var seed = CreateContext(databaseName))
        {
            seed.SiteComplianceCaches.Add(SiteComplianceCache.Create(
                Study, new SiteCode(SiteId), Milestone, isComplete: true, new[] { "Form-B" }));
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var context = CreateContext(databaseName);
        var service = CreateService(context);

        var response = await service.GetComplianceStatusAsync(
            SiteId, Study.Value, Milestone, TestContext.Current.CancellationToken);

        response.IsComplete.Should().BeTrue();
        response.MissingDocuments.Should().Equal("Form-B");
        response.SiteId.Should().Be(new SiteCode(SiteId));
    }

    [Fact]
    public async Task ApplyEtmfWebhookAsync_And_ActivateSiteAsync_WhenKernelLockGuardReportsLocked_ReturnObservationLockedWithoutWrites()
    {
        string databaseName = Guid.NewGuid().ToString();
        var auditLog = new RecordingAuditLogWriter();
        var lockGuard = new AlwaysLockedGuard();

        await using var context = CreateContext(databaseName);
        var service = CreateService(context, auditLog, lockGuard: lockGuard);

        var webhookResult = await service.ApplyEtmfWebhookAsync(
            new EtmfCompletenessWebhookPayload(Study.Value, SiteId, Milestone, IsComplete: true, MissingArtifacts: []),
            TestContext.Current.CancellationToken);
        webhookResult.IsFailure.Should().BeTrue();
        webhookResult.Error!.Code.Should().Be("K.Observation.Locked");

        var activateResult = await service.ActivateSiteAsync(
            SiteId,
            new SiteActivationRequest(Study.Value),
            TestContext.Current.CancellationToken);
        activateResult.IsFailure.Should().BeTrue();
        activateResult.Error!.Code.Should().Be("K.Observation.Locked");

        (await context.SiteComplianceCaches.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        auditLog.Calls.Should().BeEmpty("locked compliance mutations must short-circuit before writing BLOCKED_ACTIVATION or ETMF_COMPLIANCE_UPDATE audit rows");
    }

    // ---- ApplyEtmfWebhookBatchAsync: batch upsert, unchanged-row skip & lock check ------------------

    [Fact]
    [GxPRequirement("PRD-SYS-001")]
    public async Task ApplyEtmfWebhookBatchAsync_SkipsUnchangedExistingSites_PreservingVersionPeriodsAndAuditChain_WhileCommittingChangedAndNewSitesOnce()
    {
        var ct = TestContext.Current.CancellationToken;
        string databaseName = Guid.NewGuid().ToString();
        var clock = new FakeClock(FixedActivatedAt);

        // Seed SITE-A (already complete, Version=1) and SITE-B (incomplete with ["1572"], Version=1), with initial periods & audits.
        await using (var seedCtx = CreateContext(databaseName))
        {
            var seedService = new SiteComplianceApplicationService(
                new SiteComplianceRepository(seedCtx),
                new EfAuditLogWriter(seedCtx),
                new FakeCurrentAuditContextAccessor("svc:etmf", "Initial startup baseline"),
                clock);

            (await seedService.ApplyEtmfWebhookBatchAsync(
                new EtmfCompletenessBatchWebhookPayload(
                    Study,
                    Milestone,
                    [
                        new EtmfSiteCompletenessItem(new SiteCode("SITE-A"), IsComplete: true, MissingArtifacts: []),
                        new EtmfSiteCompletenessItem(new SiteCode("SITE-B"), IsComplete: false, MissingArtifacts: ["FDA Form 1572"]),
                    ]),
                ct)).IsSuccess.Should().BeTrue();
        }

        // Advance clock and send a batch where SITE-A is unchanged, SITE-B flips to complete, and SITE-C is newly created.
        clock.Advance(TimeSpan.FromMinutes(15));
        await using (var batchCtx = new ExecutionDbContext(new DbContextOptionsBuilder<ExecutionDbContext>()
            .UseInMemoryDatabase(databaseName)
            .AddInterceptors(new GxPAuditInterceptor(() => "svc:etmf", clock))
            .Options))
        {
            var batchService = new SiteComplianceApplicationService(
                new SiteComplianceRepository(batchCtx),
                new EfAuditLogWriter(batchCtx),
                new FakeCurrentAuditContextAccessor("svc:etmf", "Central protocol approved"),
                clock);

            var batchResult = await batchService.ApplyEtmfWebhookBatchAsync(
                new EtmfCompletenessBatchWebhookPayload(
                    Study,
                    Milestone,
                    [
                        new EtmfSiteCompletenessItem(new SiteCode("SITE-A"), IsComplete: true, MissingArtifacts: []),
                        new EtmfSiteCompletenessItem(new SiteCode("SITE-B"), IsComplete: true, MissingArtifacts: []),
                        new EtmfSiteCompletenessItem(new SiteCode("SITE-C"), IsComplete: false, MissingArtifacts: ["IRB Approval"]),
                    ]),
                ct);
            batchResult.IsSuccess.Should().BeTrue();
        }

        await using var readCtx = CreateContext(databaseName);
        var caches = await readCtx.SiteComplianceCaches.AsNoTracking().ToListAsync(ct);
        caches.Should().HaveCount(3);

        var siteA = caches.Single(c => c.SiteCode == new SiteCode("SITE-A"));
        var siteB = caches.Single(c => c.SiteCode == new SiteCode("SITE-B"));
        var siteC = caches.Single(c => c.SiteCode == new SiteCode("SITE-C"));

        siteA.Version.Should().Be(1, "unchanged existing site row must be skipped without incrementing Version");
        siteB.Version.Should().Be(2, "changed existing site row must increment Version");
        siteB.IsComplete.Should().BeTrue();
        siteC.Version.Should().Be(1, "newly created site row starts at Version 1");
        siteC.MissingDocuments.Should().Equal("IRB Approval");

        var periods = await readCtx.SiteActivationPeriods.AsNoTracking().ToListAsync(ct);
        periods.Count(p => p.SiteComplianceCacheId == siteA.Id).Should().Be(1, "unchanged site must not append duplicate SiteActivationPeriod rows");
        periods.Count(p => p.SiteComplianceCacheId == siteB.Id).Should().Be(3, "changed site closes recorded period, writes closed-valid prior period, and opens new active bitemporal period");
        periods.Count(p => p.SiteComplianceCacheId == siteB.Id && p.ValidPeriod.UpperBoundInfinite && p.RecordedPeriod.UpperBoundInfinite).Should().Be(1);
        periods.Count(p => p.SiteComplianceCacheId == siteC.Id).Should().Be(1);

        var audits = await readCtx.AuditLogEntries.AsNoTracking()
            .Where(a => a.Action == "ETMF_COMPLIANCE_UPDATE")
            .ToListAsync(ct);
        audits.Count(a => a.EntityId == siteA.Id.ToString()).Should().Be(1, "unchanged site must not append duplicate ETMF_COMPLIANCE_UPDATE audit rows");
        audits.Count(a => a.EntityId == siteB.Id.ToString()).Should().Be(2);
        audits.Count(a => a.EntityId == siteC.Id.ToString()).Should().Be(1);
    }

    [Fact]
    public async Task ApplyEtmfWebhookBatchAsync_WhenAllSitesUnchanged_SkipsSaveChangesCompletely()
    {
        var ct = TestContext.Current.CancellationToken;
        var repo = new Cadence.TestSupport.Execution.Fakes.InMemorySiteComplianceRepository();
        await repo.AddAsync(
            SiteComplianceCache.Create(Study, new SiteCode("SITE-A"), Milestone, isComplete: false, ["1572", "CV"]),
            ct);

        var auditLog = new RecordingAuditLogWriter();
        var service = new SiteComplianceApplicationService(
            repo,
            auditLog,
            new FakeCurrentAuditContextAccessor("svc:etmf", "No-op sync"),
            new FakeClock(FixedActivatedAt));

        var result = await service.ApplyEtmfWebhookBatchAsync(
            new EtmfCompletenessBatchWebhookPayload(
                Study,
                Milestone,
                [new EtmfSiteCompletenessItem(new SiteCode("SITE-A"), IsComplete: false, MissingArtifacts: ["1572", "CV"])]),
            ct);

        result.IsSuccess.Should().BeTrue();
        repo.SaveChangesCallCount.Should().Be(0, "when zero site compliance rows change, SaveChangesAsync must not be invoked");
        repo.Periods.Should().BeEmpty();
        auditLog.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task ApplyEtmfWebhookBatchAsync_WhenKernelLockGuardReportsLocked_ReturnsObservationLockedWithoutWrites()
    {
        var ct = TestContext.Current.CancellationToken;
        string databaseName = Guid.NewGuid().ToString();
        var auditLog = new RecordingAuditLogWriter();
        var lockGuard = new AlwaysLockedGuard();

        await using var context = CreateContext(databaseName);
        var service = CreateService(context, auditLog, lockGuard: lockGuard);

        var result = await service.ApplyEtmfWebhookBatchAsync(
            new EtmfCompletenessBatchWebhookPayload(
                Study,
                Milestone,
                [
                    new EtmfSiteCompletenessItem(new SiteCode("SITE-1"), IsComplete: true, MissingArtifacts: []),
                    new EtmfSiteCompletenessItem(new SiteCode("SITE-2"), IsComplete: true, MissingArtifacts: []),
                ]),
            ct);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("K.Observation.Locked");
        (await context.SiteComplianceCaches.CountAsync(ct)).Should().Be(0);
        auditLog.Calls.Should().BeEmpty();
    }

    // ---- AttestSiteReadinessAsync: Capture self-attested readiness & Orbit conflict ------------------

    [Fact]
    [GxPRequirement("PRD-SYS-001")]
    public async Task AttestSiteReadinessAsync_InNonOrbitWorkspace_PersistsCompletenessPeriodAndAudit_AndUnblocksSubjectEnrollment()
    {
        var ct = TestContext.Current.CancellationToken;
        string databaseName = Guid.NewGuid().ToString();
        var clock = new FakeClock(FixedActivatedAt);

        await using (var context = new ExecutionDbContext(new DbContextOptionsBuilder<ExecutionDbContext>()
            .UseInMemoryDatabase(databaseName)
            .AddInterceptors(new GxPAuditInterceptor(() => "sponsor-dm-1", clock))
            .Options))
        {
            var service = new SiteComplianceApplicationService(
                new SiteComplianceRepository(context),
                new EfAuditLogWriter(context),
                new FakeCurrentAuditContextAccessor("sponsor-dm-1", "Verified external ISF regulatory binder"),
                clock);

            var attestResult = await service.AttestSiteReadinessAsync(
                SiteId,
                new SiteReadinessAttestationRequest(
                    Study,
                    [
                        SiteReadinessAttestationRequest.IrbIecApproval,
                        SiteReadinessAttestationRequest.InvestigatorProtocolSignature,
                        SiteReadinessAttestationRequest.DelegationQualificationLog,
                        SiteReadinessAttestationRequest.SiteInitiationReadiness,
                    ]),
                workspaceHasOrbit: false,
                ct);

            attestResult.IsSuccess.Should().BeTrue(attestResult.Error?.Description);
        }

        await using var verifyContext = CreateContext(databaseName);
        var cache = await verifyContext.SiteComplianceCaches.AsNoTracking().SingleAsync(ct);
        cache.IsComplete.Should().BeTrue();
        cache.MissingDocuments.Should().BeEmpty();
        cache.IsActivated.Should().BeTrue();
        cache.ActivatedBy.Should().Be("sponsor-dm-1");
        cache.ActivatedAt.Should().Be(FixedActivatedAt);

        var periods = await verifyContext.SiteActivationPeriods.AsNoTracking()
            .Where(p => p.SiteComplianceCacheId == cache.Id)
            .ToListAsync(ct);
        periods.Should().ContainSingle();
        periods[0].IsComplete.Should().BeTrue();
        periods[0].IsActivated.Should().BeTrue();
        periods[0].ActivatedBy.Should().Be("sponsor-dm-1");
        periods[0].ReasonForChange.Should().Be("Verified external ISF regulatory binder");

        var auditEntry = await verifyContext.AuditLogEntries.AsNoTracking()
            .SingleAsync(e => e.Action == "SPONSOR_READINESS_ATTESTATION", ct);
        auditEntry.EntityId.Should().Be(cache.Id.ToString());
        auditEntry.UserId.Should().Be("sponsor-dm-1");
        auditEntry.ChangesJson.Should().Contain(SiteReadinessAttestationRequest.IrbIecApproval)
            .And.Contain(SiteReadinessAttestationRequest.InvestigatorProtocolSignature)
            .And.Contain(SiteReadinessAttestationRequest.DelegationQualificationLog)
            .And.Contain(SiteReadinessAttestationRequest.SiteInitiationReadiness);

        // Verify a screened subject at the attested site can now transition to ENROLLED via SubjectApplicationService.
        var subjectService = new Cadence.Apps.Execution.Application.Subjects.SubjectApplicationService(
            new SubjectRepository(verifyContext),
            new ConsentRepository(verifyContext),
            new SiteComplianceRepository(verifyContext),
            new Cadence.UnitTests.Fixtures.Execution.FakeDemographicsEncryptionService(),
            new RecordingAuditLogWriter(),
            new FakeCurrentAuditContextAccessor("crc-1", "Enroll screened participant"));

        var created = await subjectService.CreateAsync(
            new Cadence.Apps.Execution.Application.Subjects.SubjectCreateRequest("SUBJ-ATTEST-01", Study.Value, SiteId, null),
            ct);
        created.IsSuccess.Should().BeTrue();

        var enrolled = await subjectService.AdvanceStateAsync(
            "SUBJ-ATTEST-01",
            new Cadence.Apps.Execution.Application.Subjects.SubjectStateUpdateRequest("ENROLLED", null),
            "Enroll screened participant",
            ct);
        enrolled.IsSuccess.Should().BeTrue(enrolled.Error?.Description);
        enrolled.Value!.Status.Should().Be("ENROLLED");
    }

    [Fact]
    public async Task AttestSiteReadinessAsync_WhenWorkspaceHoldsOrbit_RejectsWithConflictAndWritesNothing()
    {
        var ct = TestContext.Current.CancellationToken;
        string databaseName = Guid.NewGuid().ToString();
        var auditLog = new RecordingAuditLogWriter();

        await using var context = CreateContext(databaseName);
        var service = CreateService(context, auditLog);

        var result = await service.AttestSiteReadinessAsync(
            SiteId,
            new SiteReadinessAttestationRequest(Study, SiteReadinessAttestationRequest.RequiredArtifacts),
            workspaceHasOrbit: true,
            ct);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("ORBIT_ETMF_REQUIRED");
        result.Error.Type.Should().Be(Cadence.Core.Domain.ErrorType.Conflict);
        (await context.SiteComplianceCaches.CountAsync(ct)).Should().Be(0);
        (await context.SiteActivationPeriods.CountAsync(ct)).Should().Be(0);
        auditLog.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task AttestSiteReadinessAsync_WhenChecklistIsIncomplete_RejectsWithValidationErrorAndWritesNothing()
    {
        var ct = TestContext.Current.CancellationToken;
        string databaseName = Guid.NewGuid().ToString();
        var auditLog = new RecordingAuditLogWriter();

        await using var context = CreateContext(databaseName);
        var service = CreateService(context, auditLog);

        var result = await service.AttestSiteReadinessAsync(
            SiteId,
            new SiteReadinessAttestationRequest(
                Study,
                [SiteReadinessAttestationRequest.IrbIecApproval]),
            workspaceHasOrbit: false,
            ct);

        result.IsFailure.Should().BeTrue();
        result.Error!.Code.Should().Be("INCOMPLETE_READINESS_CHECKLIST");
        result.Error.Type.Should().Be(Cadence.Core.Domain.ErrorType.Validation);
        (await context.SiteComplianceCaches.CountAsync(ct)).Should().Be(0);
        auditLog.Calls.Should().BeEmpty();
    }

    private sealed class AlwaysLockedGuard : IKernelLockGuard
    {
        public Task<Cadence.Core.Domain.Result<bool>> EnsureUnlockedAsync(
            string? studyCode,
            string? siteCode = null,
            string? subjectCode = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<Cadence.Core.Domain.Result<bool>>(
                Cadence.Core.Domain.DomainError.Conflict("K.Observation.Locked", "Scope is frozen or locked."));

        public Task<Cadence.Core.Domain.Result<bool>> EnsureUnlockedForServiceAsync(
            ServiceAccount serviceAccount,
            string? tenantCode,
            string? studyCode,
            string? siteCode = null,
            string? subjectCode = null,
            CancellationToken cancellationToken = default) =>
            EnsureUnlockedAsync(studyCode, siteCode, subjectCode, cancellationToken);
    }
}
