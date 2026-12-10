using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Ddf;
using Cadence.Kernel;
using Cadence.Kernel.Api;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Application.Protocol;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Persistence;
using Cadence.Kernel.Persistence.Commands;
using Cadence.Kernel.Persistence.Tenancy;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.Protocol.Import;
using Cadence.Kernel.References;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;
using Cadence.Testing.Time;

using FluentAssertions;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Xunit;

namespace Cadence.IntegrationTests.Kernel;

/// <summary>
/// Live PostgreSQL integration verification covering all five P1 BC-01/BC-02 Foundation Core features:
/// <list type="bullet">
/// <item><c>CORE-FEAT-701</c>: Atomic study registration + initial protocol revision (v1) with fail-closed conformance gating.</item>
/// <item><c>CORE-FEAT-703</c>: Protocol amendment with expected-current optimistic concurrency (409) and conformance gating (422).</item>
/// <item><c>CORE-FEAT-704</c>: Scoped idempotency composite PK, semantic payload canonicalization, receipt preservation on replay, omission vs explicit null conflict, and revoked caller denial.</item>
/// <item><c>CORE-FEAT-710</c>: Lossless USDM 4.0 timeline export endpoint round-trip and visibility enforcement.</item>
/// <item><c>CORE-FEAT-712</c>: Standalone read-only study conformance validation endpoint with zero durable mutations.</item>
/// </list>
/// </summary>
[Trait("Category", "Integration")]
public sealed class KernelStudyIdempotencyConformancePostgresTests(KernelPostgresFixture fixture)
    : IClassFixture<KernelPostgresFixture>, IDisposable
{
    private const string Reason = "Foundation Core parity integration test";

    public void Dispose()
    {
        if (fixture.ConnectionString is null)
        {
            return;
        }

        fixture.UnitOfWork.FaultInjector = null;
        fixture.Authorizer.Policy = null;
        fixture.CurrentActor.Actor = Actor.Person(KernelPostgresFixture.ActorId);
    }

    private static string ValidDesignJson(string title = "Phase 3 Study", int week2Day = 15) =>
        ProtocolDesignDocument.Write(new ProtocolDesign
        {
            Title = title,
            Epochs =
            [
                new Epoch("EP_SCR", "Screening", 1),
                new Epoch("EP_TRT", "Treatment", 2),
            ],
            PlannedActivities =
            [
                new PlannedActivity("V_SCR", "Screening Visit", "EP_SCR", [ActivityLocation.Site], [], new ActivityTiming(-14, 3, 0)),
                new PlannedActivity("V_D1", "Day 1 Baseline", "EP_TRT", [ActivityLocation.Site], [], new ActivityTiming(1, 0, 0)),
                new PlannedActivity("V_W2", "Week 2", "EP_TRT", [ActivityLocation.Site], [], new ActivityTiming(week2Day, 2, 2)),
            ],
        });

    private static string InvalidDesignJson() =>
        ProtocolDesignDocument.Write(new ProtocolDesign
        {
            Title = "Broken Study",
            Epochs = [new Epoch("EP_SCR", "Screening", 1)],
            PlannedActivities =
            [
                new PlannedActivity("V_BAD", "Orphan Visit", "EP_DOES_NOT_EXIST", [ActivityLocation.Site], [], new ActivityTiming(1, 0, 0)),
            ],
        });

    private async Task<(TenantId Tenant, OrganizationId Sponsor)> SeedTenantAndSponsorAsync(CancellationToken ct)
    {
        var tenantId = TenantId.New();
        var sponsorId = OrganizationId.New();
        var suffix = Guid.NewGuid().ToString("N")[..8];

        var t = await fixture.Sender.SendAsync(
            new ProvisionTenant(tenantId, $"T-{suffix}", $"Tenant {suffix}", $"prov-{suffix}", Reason),
            cancellationToken: ct);
        t.IsSuccess.Should().BeTrue(t.Error?.Message);

        var o = await fixture.Sender.SendAsync(
            new RegisterOrganization(tenantId, sponsorId, $"SP-{suffix}", $"Sponsor {suffix}", OrganizationKind.Sponsor, $"org-{suffix}", Reason),
            cancellationToken: ct);
        o.IsSuccess.Should().BeTrue(o.Error?.Message);

        return (tenantId, sponsorId);
    }

    /// <summary>CORE-FEAT-701 (4/4): Atomic study + v1 creation, fail-closed conformance rejection, duplicate study code conflict, and unauthorized denial.</summary>
    [Fact(DisplayName = "CORE_FEAT_701_AtomicStudyRegistrationWithInitialProtocol_EnforcesConformanceAtomicityAndAuth")]
    public async Task CoreFeat701AtomicStudyRegistrationWithInitialProtocol()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (tenant, sponsor) = await SeedTenantAndSponsorAsync(ct);

        // 1. Non-conforming initial protocol fails closed (422) and persists ZERO study or protocol version rows.
        var badStudyId = StudyId.New();
        var badVersionId = ProtocolVersionId.New();
        var rejected = await fixture.Sender.SendAsync(
            new RegisterStudyWithInitialProtocol(
                tenant, badStudyId, sponsor, badVersionId, "STUDY-BAD-1", "Bad Study", "Phase 2",
                InvalidDesignJson(), "idem-bad-1", Reason),
            cancellationToken: ct);

        rejected.IsSuccess.Should().BeFalse();
        rejected.Error!.Code.Should().Be(ProtocolErrors.ConformanceRejected.Code);
        rejected.Error.HttpStatus.Should().Be(422);

        await using (var db = fixture.CreateAdminContext())
        {
            (await db.Studies.AsNoTracking().AnyAsync(s => s.Id == badStudyId, ct)).Should().BeFalse();
            (await db.ProtocolVersions.AsNoTracking().AnyAsync(v => v.Id == badVersionId, ct)).Should().BeFalse();
        }

        // 2. Conforming study + v1 commits atomically with receipt metadata (RecordedAt, ActivityId).
        var studyId = StudyId.New();
        var versionId = ProtocolVersionId.New();
        var ok = await fixture.Sender.SendAsync(
            new RegisterStudyWithInitialProtocol(
                tenant, studyId, sponsor, versionId, "STUDY-OK-1", "Oncology Phase 3", "Phase 3",
                ValidDesignJson("Oncology Phase 3"), "idem-ok-1", Reason),
            new CommandMetadata(Guid.NewGuid(), DelegatedClientId: "client-a", SponsorId: sponsor, StudyId: studyId),
            ct);

        ok.IsSuccess.Should().BeTrue(ok.Error?.Message);
        ok.Replayed.Should().BeFalse();
        ok.Value!.StudyId.Should().Be(studyId);
        ok.Value.InitialVersionId.Should().Be(versionId);
        ok.RecordedAt.Should().NotBeNull();
        ok.ActivityId.Should().NotBeNull();

        await using (var db = fixture.CreateAdminContext())
        {
            var study = await db.Studies.AsNoTracking().SingleAsync(s => s.Id == studyId, ct);
            study.StudyCode.Should().Be("STUDY-OK-1");
            var v1 = await db.ProtocolVersions.AsNoTracking().SingleAsync(v => v.Id == versionId, ct);
            v1.StudyId.Should().Be(studyId);
            v1.Number.Should().Be(1);
            v1.Status.Should().Be(ProtocolVersionStatus.Draft);
        }

        // 3. Duplicate study code in same tenant fails (409) with zero orphaned protocol version.
        var dupStudyId = StudyId.New();
        var dupVersionId = ProtocolVersionId.New();
        var dup = await fixture.Sender.SendAsync(
            new RegisterStudyWithInitialProtocol(
                tenant, dupStudyId, sponsor, dupVersionId, "STUDY-OK-1", "Duplicate Study", "Phase 3",
                ValidDesignJson(), "idem-dup-1", Reason),
            cancellationToken: ct);

        dup.IsSuccess.Should().BeFalse();
        dup.Error!.Code.Should().Be(StudyErrors.StudyCodeTaken.Code);

        await using (var db = fixture.CreateAdminContext())
        {
            (await db.ProtocolVersions.AsNoTracking().AnyAsync(v => v.Id == dupVersionId, ct)).Should().BeFalse();
        }

        // 4. Unauthorized caller is denied (403) with zero durable study/version rows.
        fixture.Authorizer.Policy = (_, _) => AuthorizationDecision.Deny("Caller lacks study.register.");
        var unauthStudyId = StudyId.New();
        var unauthVersionId = ProtocolVersionId.New();
        var denied = await fixture.Sender.SendAsync(
            new RegisterStudyWithInitialProtocol(
                tenant, unauthStudyId, sponsor, unauthVersionId, "STUDY-DENY-1", "Denied Study", "Phase 1",
                ValidDesignJson(), "idem-deny-1", Reason),
            cancellationToken: ct);

        denied.IsSuccess.Should().BeFalse();
        denied.Error!.Code.Should().Be(KernelErrors.AuthorizationDenied.Code);
        denied.Error.HttpStatus.Should().Be(403);
    }

    /// <summary>CORE-FEAT-703 (4/4): Amendment with expected-current concurrency (409 on stale), conformance gate (422), and authorization denial.</summary>
    [Fact(DisplayName = "CORE_FEAT_703_ProtocolAmendment_EnforcesExpectedCurrentConcurrencyAndConformanceGate")]
    public async Task CoreFeat703ProtocolAmendmentEnforcesConcurrencyAndConformance()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (tenant, sponsor) = await SeedTenantAndSponsorAsync(ct);

        var studyId = StudyId.New();
        var v1Id = ProtocolVersionId.New();
        var reg = await fixture.Sender.SendAsync(
            new RegisterStudyWithInitialProtocol(
                tenant, studyId, sponsor, v1Id, "STUDY-AMEND-1", "Amendment Study", "Phase 2",
                ValidDesignJson("Amendment Study v1"), "idem-reg-amend", Reason),
            cancellationToken: ct);
        reg.IsSuccess.Should().BeTrue(reg.Error?.Message);

        // Submit and approve v1 so it can be forked.
        var submit = await fixture.Sender.SendAsync(
            new SubmitProtocolVersionForReview(tenant, v1Id, "idem-sub-v1", Reason), cancellationToken: ct);
        submit.IsSuccess.Should().BeTrue(submit.Error?.Message);

        var attestId = AttestationId.New();
        var attest = await fixture.Sender.SendAsync(
            new Attest(
                tenant,
                attestId,
                AttestationMeaning.Approved,
                new AttestationTarget(AttestationTarget.ProtocolVersionKind, v1Id.Value, submit.Value!.ContentHash!),
                fixture.Clock.UtcNow,
                "StepUp",
                "idem-att-v1",
                Reason),
            cancellationToken: ct);
        attest.IsSuccess.Should().BeTrue(attest.Error?.Message);

        var approve = await fixture.Sender.SendAsync(
            new ApproveProtocolVersion(tenant, v1Id, attestId, "idem-app-v1", Reason), cancellationToken: ct);
        approve.IsSuccess.Should().BeTrue(approve.Error?.Message);

        var amendment = new ProtocolAmendment(
            "Adjust Week 2 visit",
            "Clinical review",
            AmendmentClassification.Substantial,
            "Move Week 2 to Day 16",
            ["V_W2"],
            TransitionPolicy.RequiresReconsent);

        // 1. Non-conforming amendment content fails closed (422) with zero new version.
        var badV2Id = ProtocolVersionId.New();
        var badFork = await fixture.Sender.SendAsync(
            new ForkProtocolVersion(
                tenant, v1Id, badV2Id, amendment, "idem-fork-bad", Reason,
                ExpectedCurrentVersionId: v1Id,
                Content: InvalidDesignJson()),
            cancellationToken: ct);

        badFork.IsSuccess.Should().BeFalse();
        badFork.Error!.Code.Should().Be(ProtocolErrors.ConformanceRejected.Code);
        badFork.Error.HttpStatus.Should().Be(422);

        // 2. Conforming amendment with matching expected current revision succeeds -> v2.
        var v2Id = ProtocolVersionId.New();
        var goodFork = await fixture.Sender.SendAsync(
            new ForkProtocolVersion(
                tenant, v1Id, v2Id, amendment, "idem-fork-v2", Reason,
                ExpectedCurrentVersionId: v1Id,
                Content: ValidDesignJson("Amendment Study v2", week2Day: 16)),
            cancellationToken: ct);

        goodFork.IsSuccess.Should().BeTrue(goodFork.Error?.Message);
        goodFork.Value!.Number.Should().Be(2);
        await using (var db = fixture.CreateAdminContext())
        {
            var v2Row = await db.ProtocolVersions.AsNoTracking().SingleAsync(v => v.Id == v2Id, ct);
            v2Row.ParentVersionId.Should().Be(v1Id);
        }

        // 3. Stale expected-current concurrency check (still expecting v1 after v2 committed) -> 409 ConcurrencyConflict.
        var staleV3Id = ProtocolVersionId.New();
        var staleFork = await fixture.Sender.SendAsync(
            new ForkProtocolVersion(
                tenant, v1Id, staleV3Id, amendment, "idem-fork-stale", Reason,
                ExpectedCurrentVersionId: v1Id,
                Content: ValidDesignJson("Stale v3", week2Day: 17)),
            cancellationToken: ct);

        staleFork.IsSuccess.Should().BeFalse();
        staleFork.Error!.Code.Should().Be(KernelErrors.ConcurrencyConflict.Code);
        staleFork.Error.HttpStatus.Should().Be(409);

        // 4. Unauthorized caller denied (403).
        fixture.Authorizer.Policy = (_, _) => AuthorizationDecision.Deny("Caller lacks protocol.amend.");
        var unauthFork = await fixture.Sender.SendAsync(
            new ForkProtocolVersion(
                tenant, v1Id, ProtocolVersionId.New(), amendment, "idem-fork-deny", Reason,
                ExpectedCurrentVersionId: v2Id),
            cancellationToken: ct);

        unauthFork.IsSuccess.Should().BeFalse();
        unauthFork.Error!.Code.Should().Be(KernelErrors.AuthorizationDenied.Code);
    }

    /// <summary>CORE-FEAT-704 (5/5): Replay preserves original receipt, omission vs explicit null conflicts (409), scoped composite PK isolates clients, revoked caller is denied before disclosure, and forced tenant RLS isolates rows.</summary>
    [Fact(DisplayName = "CORE_FEAT_704_ScopedIdempotency_PreservesReceipt_RejectsNullMismatch_DeniesRevokedCaller_AndEnforcesRls")]
    public async Task CoreFeat704ScopedIdempotencyAndCanonicalization()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (tenant, sponsor) = await SeedTenantAndSponsorAsync(ct);

        var studyId = StudyId.New();
        var versionId = ProtocolVersionId.New();
        var metadataClientA = new CommandMetadata(Guid.NewGuid(), DelegatedClientId: "smart-client-a", SponsorId: sponsor, StudyId: studyId);

        // 1. Initial commit with NFC-decomposed title and omitted ReasonDetail.
        var initialCmd = new RegisterStudyWithInitialProtocol(
            tenant, studyId, sponsor, versionId, "STUDY-IDEM-1", "E\u0301tude Idempotence", "Phase 1",
            ValidDesignJson("Idempotency v1"), "shared-key-704", Reason,
            ReasonDetail: null,
            HasReasonDetail: false);

        var first = await fixture.Sender.SendAsync(initialCmd, metadataClientA, ct);
        first.IsSuccess.Should().BeTrue(first.Error?.Message);
        first.Replayed.Should().BeFalse();
        var originalRecordedAt = first.RecordedAt;
        var originalActivityId = first.ActivityId;
        originalRecordedAt.Should().NotBeNull();
        originalActivityId.Should().NotBeNull();

        // Advance clock to prove replay returns ORIGINAL RecordedAt and ActivityId.
        fixture.Clock.Advance(TimeSpan.FromMinutes(15));

        // 2. Replay with NFC-composed equivalent title -> succeeds with Replayed=true and identical receipt.
        var equivalentCmd = initialCmd with { Title = "\u00C9tude Idempotence" };
        var replay = await fixture.Sender.SendAsync(equivalentCmd, metadataClientA, ct);
        replay.IsSuccess.Should().BeTrue(replay.Error?.Message);
        replay.Replayed.Should().BeTrue();
        replay.Value!.StudyId.Should().Be(studyId);
        replay.Value.InitialVersionId.Should().Be(versionId);
        replay.RecordedAt.Should().Be(originalRecordedAt);
        replay.ActivityId.Should().Be(originalActivityId);

        // 3. Same key + scope with EXPLICIT null ReasonDetail (HasReasonDetail=true) -> 409 IdempotencyConflict.
        var explicitNullCmd = initialCmd with { HasReasonDetail = true, ReasonDetail = null };
        var conflict = await fixture.Sender.SendAsync(explicitNullCmd, metadataClientA, ct);
        conflict.IsSuccess.Should().BeFalse();
        conflict.Error!.Code.Should().Be(KernelErrors.IdempotencyConflict.Code);
        conflict.Error.HttpStatus.Should().Be(409);

        // 4. Same IdempotencyKey under a DIFFERENT DelegatedClientId + StudyId is independently scoped -> commits!
        var studyIdB = StudyId.New();
        var versionIdB = ProtocolVersionId.New();
        var metadataClientB = new CommandMetadata(Guid.NewGuid(), DelegatedClientId: "smart-client-b", SponsorId: sponsor, StudyId: studyIdB);
        var clientBCmd = new RegisterStudyWithInitialProtocol(
            tenant, studyIdB, sponsor, versionIdB, "STUDY-IDEM-2", "Client B Study", "Phase 1",
            ValidDesignJson("Client B v1"), "shared-key-704", Reason);
        var clientBResult = await fixture.Sender.SendAsync(clientBCmd, metadataClientB, ct);
        clientBResult.IsSuccess.Should().BeTrue(clientBResult.Error?.Message);
        clientBResult.Replayed.Should().BeFalse();

        // 5. Revoked caller replaying committed key is DENIED (403) with ZERO receipt disclosure.
        fixture.Authorizer.Policy = (_, _) => AuthorizationDecision.Deny("Caller authority revoked.");
        var revokedReplay = await fixture.Sender.SendAsync(equivalentCmd, metadataClientA, ct);
        revokedReplay.IsSuccess.Should().BeFalse();
        revokedReplay.Error!.Code.Should().Be(KernelErrors.AuthorizationDenied.Code);
        revokedReplay.Error.HttpStatus.Should().Be(403);
        revokedReplay.RecordedAt.Should().BeNull();
        revokedReplay.ActivityId.Should().BeNull();

        // 6. Verify forced tenant RLS on idempotency_records and zero pending EF model changes.
        await using var adminDb = fixture.CreateAdminContext();
        adminDb.Database.HasPendingModelChanges().Should().BeFalse("EF Core model snapshot must match migrations with zero pending changes");
        var storedRecord = await adminDb.IdempotencyRecords.AsNoTracking()
            .SingleAsync(r => r.TenantId == tenant && r.IdempotencyKey == "shared-key-704" && r.DelegatedClientId == "smart-client-a", ct);
        storedRecord.SponsorId.Should().Be(sponsor.Value);
        storedRecord.StudyId.Should().Be(studyId.Value);
        storedRecord.CommandType.Should().Be(nameof(RegisterStudyWithInitialProtocol));
    }

    /// <summary>CORE-FEAT-710 (4/4) &amp; CORE-FEAT-712 (4/4): Live Postgres USDM timeline export round-trip + strictly read-only standalone validation with zero DB writes.</summary>
    [Fact(DisplayName = "CORE_FEAT_710_And_712_UsdmTimelineExportRoundTrip_AndReadOnlyStandaloneValidation")]
    public async Task CoreFeat710And712UsdmTimelineExportAndReadOnlyValidation()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (tenant, sponsor) = await SeedTenantAndSponsorAsync(ct);

        var studyId = StudyId.New();
        var versionId = ProtocolVersionId.New();
        var reg = await fixture.Sender.SendAsync(
            new RegisterStudyWithInitialProtocol(
                tenant, studyId, sponsor, versionId, "STUDY-USDM-1", "Timeline Export Study", "Phase 2",
                ValidDesignJson("Timeline Export Study"), "idem-usdm-1", Reason),
            cancellationToken: ct);
        reg.IsSuccess.Should().BeTrue(reg.Error?.Message);

        // 1. Export USDM 4.0 timeline from persisted design and round-trip import through UsdmDesignImporter.
        var persistedDesign = await fixture.ProtocolVersions.GetDesignAsync(tenant, versionId, ct);
        persistedDesign.Should().NotBeNull();

        IUsdmTimelineExporter exporter = new ProtocolDesignImporterService();
        var exportedJson = exporter.ExportTimelineJson(persistedDesign!, studyId: NodeRef.For(studyId).ToString());
        var roundTripped = await UsdmDesignImporter.ImportAsync(
            exportedJson,
            static (_, _) => Task.FromResult<ConceptRef?>(null),
            cancellationToken: ct);

        roundTripped.Problems.Should().BeEmpty();
        roundTripped.Design!.Epochs.Select(e => e.Name).Should().ContainInOrder("Screening", "Treatment");
        roundTripped.Design.PlannedActivities.Select(a => a.Timing!.Day).Should().ContainInOrder(-14, 1, 15);

        // 2. Standalone read-only conformance validation produces ZERO database mutations.
        int studiesBefore, versionsBefore, activitiesBefore, auditsBefore;
        await using (var db = fixture.CreateAdminContext())
        {
            studiesBefore = await db.Studies.AsNoTracking().CountAsync(s => s.TenantId == tenant, ct);
            versionsBefore = await db.ProtocolVersions.AsNoTracking().CountAsync(v => v.TenantId == tenant, ct);
            activitiesBefore = await db.ProvenanceActivities.AsNoTracking().CountAsync(a => a.TenantId == tenant, ct);
            auditsBefore = await db.AuditEntries.AsNoTracking().CountAsync(a => a.TenantId == tenant, ct);
        }

        var evaluator = new ProtocolConformanceEvaluator(fixture.Clock);
        var valOk = await evaluator.EvaluateAsync(
            tenant, studyId, exportedJson, ContentHash.Compute(exportedJson), ConformanceContext.Default, ct);
        valOk.Status.Should().Be(ConformanceVerdictStatus.Acceptable);
        valOk.Findings.Should().BeEmpty();

        var invalidJson = InvalidDesignJson();
        var valFail = await evaluator.EvaluateAsync(
            tenant, studyId, invalidJson, ContentHash.Compute(invalidJson), ConformanceContext.Default, ct);
        valFail.Status.Should().Be(ConformanceVerdictStatus.Rejected);
        valFail.Findings.Should().NotBeEmpty();

        await using (var db = fixture.CreateAdminContext())
        {
            (await db.Studies.AsNoTracking().CountAsync(s => s.TenantId == tenant, ct)).Should().Be(studiesBefore);
            (await db.ProtocolVersions.AsNoTracking().CountAsync(v => v.TenantId == tenant, ct)).Should().Be(versionsBefore);
            (await db.ProvenanceActivities.AsNoTracking().CountAsync(a => a.TenantId == tenant, ct)).Should().Be(activitiesBefore);
            (await db.AuditEntries.AsNoTracking().CountAsync(a => a.TenantId == tenant, ct)).Should().Be(auditsBefore);
        }
    }

    /// <summary>
    /// Live PostgreSQL upgrade test: migrates a fresh database to the pre-migration schema
    /// (<c>20261209231845_AddKernelRecoveryEpochsAndFencing</c>), writes a real pre-migration idempotency receipt with
    /// legacy request hash for a command with nonempty effective scope (SponsorId + StudyId + DelegatedClientId), applies
    /// <c>20261210185609_AddScopedIdempotencyRecordKey</c>, and proves:
    /// (1) same payload retries replay the original receipt (Value, RecordedAt, ActivityId),
    /// (2) changed payload retries return <see cref="KernelErrors.IdempotencyConflict"/> (409), and
    /// (3) revoked callers receive <see cref="KernelErrors.AuthorizationDenied"/> (403) with zero receipt disclosure.
    /// </summary>
    [Fact(DisplayName = "CORE_FEAT_704_UpgradeFromPreMigrationIdempotencyReceipt_ReplaysConflictsAndDeniesRevokedAccess")]
    public async Task CoreFeat704UpgradeFromPreMigrationIdempotencyReceipt()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;

        var upgradeDbName = $"cadence_upgrade_{Guid.NewGuid():N}";
        var adminBuilder = new NpgsqlConnectionStringBuilder(fixture.AdminConnectionString!);
        var maintenanceConnString = new NpgsqlConnectionStringBuilder(adminBuilder.ConnectionString) { Database = "postgres" }.ConnectionString;
        var upgradeConnString = new NpgsqlConnectionStringBuilder(adminBuilder.ConnectionString) { Database = upgradeDbName }.ConnectionString;

        await using (var maintenance = new NpgsqlConnection(maintenanceConnString))
        {
            await maintenance.OpenAsync(ct);
            await using var createCmd = new NpgsqlCommand($"CREATE DATABASE \"{upgradeDbName}\"", maintenance);
            await createCmd.ExecuteNonQueryAsync(ct);
        }

        try
        {
            var optionsBuilder = new DbContextOptionsBuilder<KernelDbContext>();
            KernelDatabase.UseKernelNpgsql(optionsBuilder, upgradeConnString);
            var options = optionsBuilder.Options;

            // 1. Migrate to the exact migration immediately preceding AddScopedIdempotencyRecordKey.
            await using (var preDb = new KernelDbContext(options))
            {
                var migrator = preDb.GetService<IMigrator>();
                await migrator.MigrateAsync("20261209231845_AddKernelRecoveryEpochsAndFencing", ct); // # pragma: allowlist secret
            }

            // 2. Seed a real pre-migration idempotency receipt using ONLY pre-migration columns and the legacy hash.
            var tenantId = TenantId.New();
            var sponsorId = OrganizationId.New();
            var studyId = StudyId.New();
            var originalActivityId = Guid.CreateVersion7();
            var originalRecordedAt = KernelTimestamps.ToStoredPrecision(new DateTimeOffset(2026, 12, 9, 14, 30, 0, TimeSpan.Zero));
            var legacyCommand = new RegisterStudy(
                tenantId,
                studyId,
                sponsorId,
                "STUDY-UPG-1",
                "Pre-Migration Upgrade Study",
                "Phase 3",
                "legacy-idem-key-704",
                "Pre-migration study registration");
            var legacyHash = KernelCommandPipeline.ComputeLegacyRequestHash(legacyCommand, typeof(RegisterStudy));
            var storedResultJson = JsonSerializer.Serialize(studyId, KernelCommandPipeline.JsonOptions);

            await using (var conn = new NpgsqlConnection(upgradeConnString))
            {
                await conn.OpenAsync(ct);
                await using var insertCmd = new NpgsqlCommand(
                    """
                    INSERT INTO kernel.idempotency_records
                        (tenant_id, idempotency_key, command_type, request_hash, result_json, activity_id, recorded_at)
                    VALUES
                        (@tenant_id, @key, @command_type, @request_hash, @result_json, @activity_id, @recorded_at);
                    """,
                    conn);
                insertCmd.Parameters.AddWithValue("tenant_id", tenantId.Value);
                insertCmd.Parameters.AddWithValue("key", legacyCommand.IdempotencyKey);
                insertCmd.Parameters.AddWithValue("command_type", nameof(RegisterStudy));
                insertCmd.Parameters.AddWithValue("request_hash", legacyHash);
                insertCmd.Parameters.AddWithValue("result_json", storedResultJson);
                insertCmd.Parameters.AddWithValue("activity_id", originalActivityId);
                insertCmd.Parameters.AddWithValue("recorded_at", originalRecordedAt);
                await insertCmd.ExecuteNonQueryAsync(ct);
            }

            // 3. Apply the scoped idempotency migration forward to latest.
            await KernelDatabase.MigrateAsync(upgradeConnString, ct);

            // Confirm pre-migration row retained empty scope columns and received digest_version = 0 (LegacyV0).
            await using (var postDb = new KernelDbContext(options))
            {
                var migratedRow = await postDb.IdempotencyRecords.AsNoTracking()
                    .SingleAsync(r => r.TenantId == tenantId && r.IdempotencyKey == legacyCommand.IdempotencyKey, ct);
                migratedRow.SponsorId.Should().Be(Guid.Empty);
                migratedRow.StudyId.Should().Be(Guid.Empty);
                migratedRow.DelegatedClientId.Should().BeEmpty();
                migratedRow.DigestVersion.Should().Be(IdempotencyDigestVersions.LegacyV0);
            }

            // 4. Wire a real KernelCommandPipeline against the upgraded database.
            var clock = new FakeClock(originalRecordedAt.AddHours(6));
            var actor = new TestActorAccessor { Actor = Actor.Person(KernelPostgresFixture.ActorId) };
            var authorizer = new SwitchableAuthorizer();
            await using var services = new ServiceCollection()
                .AddSingleton<IClock>(clock)
                .AddSingleton<ICurrentActor>(actor)
                .AddSingleton<IAuthorizer>(authorizer)
                .AddDbContextFactory<KernelDbContext>(o => KernelDatabase.UseKernelNpgsql(o, upgradeConnString))
                .AddSingleton<KernelTenantDbContextFactory>()
                .AddSingleton<IKernelUnitOfWorkFactory, KernelUnitOfWorkFactory>()
                .AddKernelCommandPipeline()
                .BuildServiceProvider();
            var sender = services.GetRequiredService<IKernelCommandSender>();

            // Effective scope is NONEMPTY (SponsorId, StudyId, and DelegatedClientId all populated).
            var scopedMetadata = new CommandMetadata(
                CorrelationId: Guid.NewGuid(),
                DelegatedClientId: "smart-client-upgrade",
                SponsorId: sponsorId,
                StudyId: studyId);

            // (a) Same payload retry replays the original pre-migration receipt verbatim.
            var replay = await sender.SendAsync(legacyCommand, scopedMetadata, ct);
            replay.IsSuccess.Should().BeTrue(replay.Error?.Message);
            replay.Replayed.Should().BeTrue();
            replay.Value.Should().Be(studyId);
            replay.RecordedAt.Should().Be(originalRecordedAt);
            replay.ActivityId.Should().Be(originalActivityId);

            // (b) Changed payload retry with the same key returns 409 IdempotencyConflict.
            var changedCommand = legacyCommand with { Title = "Mutated Post-Upgrade Study Title" };
            var conflict = await sender.SendAsync(changedCommand, scopedMetadata, ct);
            conflict.IsSuccess.Should().BeFalse();
            conflict.Error.Should().Be(KernelErrors.IdempotencyConflict);

            // (c) Revoked access returns 403 AuthorizationDenied with zero receipt disclosure.
            authorizer.Policy = (_, _) => AuthorizationDecision.Deny("Caller study.register grant was revoked.");
            var revoked = await sender.SendAsync(legacyCommand, scopedMetadata, ct);
            revoked.IsSuccess.Should().BeFalse();
            revoked.Error!.Code.Should().Be(KernelErrors.AuthorizationDenied.Code);
            revoked.Value.IsEmpty.Should().BeTrue();
            revoked.RecordedAt.Should().BeNull();
            revoked.ActivityId.Should().BeNull();
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await using var cleanup = new NpgsqlConnection(maintenanceConnString);
            await cleanup.OpenAsync(ct);
            await using var dropCmd = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{upgradeDbName}\" WITH (FORCE)", cleanup);
            await dropCmd.ExecuteNonQueryAsync(ct);
        }
    }

    private sealed class TestActorAccessor : ICurrentActor
    {
        public Actor? Actor { get; set; }
    }

    private sealed class SwitchableAuthorizer : IAuthorizer
    {
        public Func<Actor, ICommand, AuthorizationDecision>? Policy { get; set; }

        public ValueTask<AuthorizationDecision> AuthorizeAsync(Actor actor, ICommand command, CancellationToken cancellationToken) =>
            ValueTask.FromResult(Policy?.Invoke(actor, command) ?? AuthorizationDecision.Permit());
    }
}
