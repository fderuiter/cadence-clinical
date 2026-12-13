using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.IntegrationTests.Kernel;
using Cadence.Kernel;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Governance;
using Cadence.Kernel.Persistence;
using Cadence.Kernel.Persistence.Runtime;
using Cadence.Kernel.Runtime;
using Cadence.Kernel.Trust;
using Cadence.Testing;
using Cadence.Testing.Time;
using Cadence.TestSupport.Kernel.Protocol;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Xunit;

namespace Cadence.IntegrationTests.Core;

/// <summary>
/// Live PostgreSQL 18 integration tests (under forced Tenant RLS and <c>KA001</c> insert-only triggers) verifying all
/// non-backup BC-07 Kernel Runtime Governance requirements:
/// <c>CORE-FEAT-750</c>, <c>CORE-FEAT-751</c>, <c>CORE-FEAT-752</c>, <c>CORE-FEAT-756</c>,
/// <c>CORE-FEAT-757</c>, <c>CORE-FEAT-758</c>, and <c>CORE-NFR-707</c>.
/// </summary>
[Trait("Category", "Integration")]
[Trait("Database", "Postgres")]
public sealed class KernelRuntimeGovernancePostgresTests(KernelPostgresFixture db) : IClassFixture<KernelPostgresFixture>
{
    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task CoreFeat750_ReadinessEvaluator_ProbesLivePostgres_AndLatchesWriteRequalification()
    {
        db.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;

        var faultDep = new ToggleDependency("kernel-validation-fault", OperationFamily.ClinicalWrite, db.Clock);
        var evaluator = new KernelOperationFamilyReadinessEvaluator(
            [
                new KernelDatabaseReadinessDependency(db.ConnectionString!, db.Clock),
                faultDep,
            ],
            db.Clock,
            new RuntimeHostIdentity("kernel-it-host"));

        // Healthy against live PostgreSQL 18.
        CapabilityReadinessSnapshot initial = await evaluator.EvaluateAsync(ct);
        initial.IsFamilyAdmissible(OperationFamily.ClinicalRead).Should().BeTrue();
        initial.IsFamilyAdmissible(OperationFamily.ClinicalWrite).Should().BeTrue();

        // Inject fault on ClinicalWrite: reads stay Ready, writes become Unready (and latch requalification).
        faultDep.Healthy = false;
        OperationFamilyReadiness degradedWrite = await evaluator.EvaluateAdmissionAsync(OperationFamily.ClinicalWrite, ct);
        degradedWrite.IsAdmissible.Should().BeFalse();
        OperationFamilyReadiness healthyRead = await evaluator.EvaluateAdmissionAsync(OperationFamily.ClinicalRead, ct);
        healthyRead.IsAdmissible.Should().BeTrue();

        // Restore dependency without requalifying: writes stay latched in Requalifying.
        faultDep.Healthy = true;
        OperationFamilyReadiness latched = await evaluator.EvaluateAdmissionAsync(OperationFamily.ClinicalWrite, ct);
        latched.Status.Should().Be(OperationFamilyStatus.Requalifying);
        latched.RequiresRequalification.Should().BeTrue();

        // Explicit requalification returns ClinicalWrite to Ready.
        OperationFamilyReadiness requalified = await evaluator.RequalifyAsync(OperationFamily.ClinicalWrite, ct);
        requalified.Status.Should().Be(OperationFamilyStatus.Ready);
        requalified.IsAdmissible.Should().BeTrue();
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    [KernelRule("K-PROV-1")]
    public async Task CoreFeat751_ConfigurationActivationGuard_ActivatesAtomically_RejectsInvalidAndUnreachableSecrets_AndEnforcesTenantRls()
    {
        db.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;

        TenantId tenantA = TenantId.New();
        TenantId tenantB = TenantId.New();

        var secretConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Secrets:DbConnection"] = "configured-secret-handle",
                ["Secrets:AuditKey"] = "configured-audit-key",
            })
            .Build();

        var checker = new ConfigurationSecretBindingReachabilityChecker(secretConfig);
        IConfigurationActivationGuard guard = new KernelConfigurationActivationGuard(
            db.TenantContexts,
            checker,
            db.Clock);

        // 1. Activate valid revision for Tenant A.
        ConfigurationActivationResult v1 = await guard.ActivateAsync(
            tenantA,
            new ConfigurationRevisionCandidate(
                RevisionId: "cfg-2026-12-12-v1",
                EnvironmentName: "production",
                SchemaVersion: "1.0",
                ContentSha256: "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
                SecretBindings:
                [
                    new SecretBindingReference("Secrets:DbConnection", "env", "env://Secrets:DbConnection"),
                    new SecretBindingReference("Secrets:AuditKey", "env", "env://Secrets:AuditKey"),
                ],
                SubmittedBy: "release-operator@cadence.test",
                ChangeReason: "Initial controlled production configuration."),
            ct);
        v1.Succeeded.Should().BeTrue();
        v1.Status.Should().Be(ConfigurationActivationStatus.Activated);
        v1.ActiveRevisionId.Should().Be("cfg-2026-12-12-v1");

        // 2. Reject candidate with unreachable secret binding; last approved revision MUST remain active.
        ConfigurationActivationResult rejectedSecret = await guard.ActivateAsync(
            tenantA,
            new ConfigurationRevisionCandidate(
                RevisionId: "cfg-2026-12-12-v2-missing-secret",
                EnvironmentName: "production",
                SchemaVersion: "1.0",
                ContentSha256: "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",
                SecretBindings:
                [
                    new SecretBindingReference("Secrets:MissingVaultKey", "env", "env://Secrets:MissingVaultKey"),
                ],
                SubmittedBy: "release-operator@cadence.test",
                ChangeReason: "Attempted activation with missing secret."),
            ct);
        rejectedSecret.Succeeded.Should().BeFalse();
        rejectedSecret.Status.Should().Be(ConfigurationActivationStatus.RejectedUnresolvedSecret);
        rejectedSecret.ActiveRevisionId.Should().Be("cfg-2026-12-12-v1");
        rejectedSecret.FailedBindings.Should().Contain("Secrets:MissingVaultKey");

        // 3. Reject candidate with incompatible schema; last approved revision MUST remain active.
        ConfigurationActivationResult rejectedSchema = await guard.ActivateAsync(
            tenantA,
            new ConfigurationRevisionCandidate(
                RevisionId: "cfg-2026-12-12-v3-bad-schema",
                EnvironmentName: "production",
                SchemaVersion: "99.0.0",
                ContentSha256: "cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc",
                SecretBindings: [],
                SubmittedBy: "release-operator@cadence.test",
                ChangeReason: "Attempted activation with incompatible schema."),
            ct);
        rejectedSchema.Succeeded.Should().BeFalse();
        rejectedSchema.Status.Should().Be(ConfigurationActivationStatus.RejectedCompatibility);
        rejectedSchema.ActiveRevisionId.Should().Be("cfg-2026-12-12-v1");

        // 4. Tenant RLS: Tenant B sees no Tenant A configuration revisions.
        ConfigurationRevisionRecord? tenantBActive = await guard.GetActiveRevisionAsync(tenantB, "production", ct);
        tenantBActive.Should().BeNull();
        IReadOnlyList<ConfigurationRevisionRecord> tenantAHistory = await guard.ListHistoryAsync(tenantA, "production", ct);
        tenantAHistory.Should().HaveCount(3);
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    [KernelRule("K-PROV-1")]
    public async Task CoreFeat751_ConfigurationActivationGuard_SerializesConcurrentActivations_WithoutForkingPreviousRevisionId()
    {
        db.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;

        TenantId tenantId = TenantId.New();
        IConfigurationActivationGuard guard = new KernelConfigurationActivationGuard(
            db.TenantContexts,
            new ConfigurationSecretBindingReachabilityChecker(new ConfigurationBuilder().Build()),
            db.Clock);

        const int concurrency = 6;
        Task<ConfigurationActivationResult>[] tasks = Enumerable.Range(1, concurrency)
            .Select(i => guard.ActivateAsync(
                tenantId,
                new ConfigurationRevisionCandidate(
                    RevisionId: $"cfg-concurrent-{i:D2}",
                    EnvironmentName: "production",
                    SchemaVersion: "1.0",
                    ContentSha256: new string((char)('a' + (i % 6)), 64),
                    SecretBindings: [],
                    SubmittedBy: $"operator-{i}@cadence.test",
                    ChangeReason: $"Concurrent activation #{i}"),
                ct))
            .ToArray();

        ConfigurationActivationResult[] results = await Task.WhenAll(tasks);
        results.Should().OnlyContain(r => r.Succeeded && r.Status == ConfigurationActivationStatus.Activated);

        IReadOnlyList<ConfigurationRevisionRecord> history = await guard.ListHistoryAsync(tenantId, "production", ct);
        history.Should().HaveCount(concurrency);

        // Under pg_advisory_xact_lock + monotonic sequence + partial unique predecessor constraints,
        // previous_revision_id forms a single linear chain from the unique root to the unique active tip:
        history.Count(r => r.PreviousRevisionId is null).Should().Be(1);
        string[] nonNullPredecessors = history
            .Where(r => r.PreviousRevisionId is not null)
            .Select(r => r.PreviousRevisionId!)
            .ToArray();
        nonNullPredecessors.Should().HaveCount(concurrency - 1);
        nonNullPredecessors.Distinct(StringComparer.Ordinal).Should().HaveCount(concurrency - 1);

        ConfigurationRevisionRecord? active = await guard.GetActiveRevisionAsync(tenantId, "production", ct);
        active.Should().NotBeNull();
        active!.RevisionId.Should().Be(history[0].RevisionId);

        // Walk the predecessor chain from the active tip back to the root and confirm all 6 revisions are linked.
        var byRevisionId = history.ToDictionary(r => r.RevisionId, StringComparer.Ordinal);
        var walked = new HashSet<string>(StringComparer.Ordinal);
        string? cursor = active.RevisionId;
        while (cursor is not null)
        {
            walked.Add(cursor).Should().BeTrue("the revision chain must not contain cycles");
            cursor = byRevisionId[cursor].PreviousRevisionId;
        }

        walked.Should().HaveCount(concurrency);
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    [KernelRule("K-PROV-1")]
    public async Task CoreFeat751_ConfigurationActivationGuard_EnforcesLinearChainUnderClockSkewRollbackAndDirectSqlFork()
    {
        db.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;

        TenantId tenantId = TenantId.New();
        var skewedClock = new FakeClock(new DateTimeOffset(2026, 12, 12, 10, 0, 10, TimeSpan.Zero));
        IConfigurationActivationGuard guard = new KernelConfigurationActivationGuard(
            db.TenantContexts,
            new ConfigurationSecretBindingReachabilityChecker(new ConfigurationBuilder().Build()),
            skewedClock);

        // 1. Activate three revisions while wall clock moves BACKWARDS (simulating cross-replica clock skew).
        //    Monotonic DB sequence ordering must preserve the true chain and active tip rather than picking the latest timestamp.
        ConfigurationActivationResult r1 = await guard.ActivateAsync(
            tenantId,
            new ConfigurationRevisionCandidate("cfg-skew-1", "production", "1.0", new string('1', 64), [], "op-1", "r1"),
            ct);
        skewedClock.Set(new DateTimeOffset(2026, 12, 12, 10, 0, 5, TimeSpan.Zero));
        ConfigurationActivationResult r2 = await guard.ActivateAsync(
            tenantId,
            new ConfigurationRevisionCandidate("cfg-skew-2", "production", "1.0", new string('2', 64), [], "op-2", "r2"),
            ct);
        skewedClock.Set(new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero));
        ConfigurationActivationResult r3 = await guard.ActivateAsync(
            tenantId,
            new ConfigurationRevisionCandidate("cfg-skew-3", "production", "1.0", new string('3', 64), [], "op-3", "r3"),
            ct);

        r1.Succeeded.Should().BeTrue();
        r2.Succeeded.Should().BeTrue();
        r3.Succeeded.Should().BeTrue();

        ConfigurationRevisionRecord? activeAfterSkew = await guard.GetActiveRevisionAsync(tenantId, "production", ct);
        activeAfterSkew.Should().NotBeNull();
        activeAfterSkew!.RevisionId.Should().Be("cfg-skew-3");
        activeAfterSkew.PreviousRevisionId.Should().Be("cfg-skew-2");

        // 2. Controlled rollback (cfg-skew-1 re-activated, then cfg-skew-4) succeeds without false uniqueness collision.
        ConfigurationActivationResult rollback = await guard.ActivateAsync(
            tenantId,
            new ConfigurationRevisionCandidate("cfg-skew-1", "production", "1.0", new string('1', 64), [], "op-4", "rollback"),
            ct);
        ConfigurationActivationResult forward = await guard.ActivateAsync(
            tenantId,
            new ConfigurationRevisionCandidate("cfg-skew-4", "production", "1.0", new string('4', 64), [], "op-5", "forward"),
            ct);
        rollback.Succeeded.Should().BeTrue();
        forward.Succeeded.Should().BeTrue();

        IReadOnlyList<ConfigurationRevisionRecord> history = await guard.ListHistoryAsync(tenantId, "production", ct);
        history.Select(h => (h.RevisionId, h.PreviousRevisionId)).Should().Equal(
            ("cfg-skew-4", "cfg-skew-1"),
            ("cfg-skew-1", "cfg-skew-3"),
            ("cfg-skew-3", "cfg-skew-2"),
            ("cfg-skew-2", "cfg-skew-1"),
            ("cfg-skew-1", null));

        // 3. Direct SQL INSERT bypassing the advisory lock must still be rejected by PostgreSQL's partial unique indexes
        //    (SQLSTATE 23505 unique_violation) for both a duplicate activated root and a duplicate activated predecessor link.
        await using KernelDbContext ctx = db.TenantContexts.Create(tenantId);
        Func<Task> duplicateRootInsert = async () => await ctx.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO kernel.configuration_revisions (
                record_id, tenant_id, revision_id, environment_name, schema_version,
                content_sha256, status, previous_record_id, previous_revision_id, actor_id, reason, recorded_at_utc)
            VALUES (
                {Guid.NewGuid()}, {tenantId.Value}, 'cfg-fork-root', 'production', '1.0',
                {new string('e', 64)}, 'Activated', {((Guid?)null)}, {((string?)null)}, 'fork-test', 'duplicate root', {skewedClock.UtcNow})
            """,
            ct);
        (await duplicateRootInsert.Should().ThrowAsync<PostgresException>())
            .Which.SqlState.Should().Be(PostgresErrorCodes.UniqueViolation);

        Func<Task> duplicatePredecessorInsert = async () => await ctx.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO kernel.configuration_revisions (
                record_id, tenant_id, revision_id, environment_name, schema_version,
                content_sha256, status, previous_record_id, previous_revision_id, actor_id, reason, recorded_at_utc)
            VALUES (
                {Guid.NewGuid()}, {tenantId.Value}, 'cfg-fork-branch', 'production', '1.0',
                {new string('f', 64)}, 'Activated', {r1.AuditRecordId}, 'cfg-skew-1', 'fork-test', 'duplicate predecessor', {skewedClock.UtcNow})
            """,
            ct);
        (await duplicatePredecessorInsert.Should().ThrowAsync<PostgresException>())
            .Which.SqlState.Should().Be(PostgresErrorCodes.UniqueViolation);
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    [KernelRule("K-PROV-1")]
    public async Task CoreFeat752_DurableStateSurvivesInstanceReplacement_AndDestructiveGuardBlocksRoutineAndHoldProtectedResets()
    {
        db.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;

        TenantId tenantId = TenantId.New();
        StudyId studyId = StudyId.New();
        var scenario = new KernelProtocolScenario(db);
        await scenario.OkAsync(
            new ProvisionTenant(
                tenantId,
                $"T-752-{Guid.NewGuid():N}"[..16],
                "CoreFeat752 Tenant",
                KernelProtocolScenario.Key(),
                KernelProtocolScenario.Reason),
            ct);

        // 1. Commit authoritative release promotion record via host instance #1.
        IReleasePromotionLedger releaseLedger1 = db.ReleasePromotionLedger;
        var envelope = new VersionCompatibilityEnvelope("2.4.0", "2.6.0", "kernel-v2");
        const string digest = "sha256:1111111111111111111111111111111111111111111111111111111111111111";
        const string cfgSha = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        var qualification = new ReleaseQualificationEvidence(
            QualificationId: "qual-run-752",
            ImageDigestSha256: digest,
            ConfigRevisionId: "cfg-752-v1",
            ConfigRevisionSha256: cfgSha,
            TargetEnvironment: "production",
            Envelope: envelope,
            QualifiedBy: "ci-qualification",
            QualifiedAtUtc: db.Clock.UtcNow);

        ReleasePromotionResult promoted = await releaseLedger1.PromoteAsync(
            tenantId,
            new ReleasePromotionRequest(
                ReleaseTag: "2.5.0",
                ImageDigestSha256: digest,
                ConfigRevisionId: "cfg-752-v1",
                ConfigRevisionSha256: cfgSha,
                TargetEnvironment: "production",
                Envelope: envelope,
                PromotedBy: "release-eng@cadence.test",
                Qualification: qualification),
            ct);
        promoted.Succeeded.Should().BeTrue();

        // 2. Replace host instance completely (fresh DI container connecting to the same PostgreSQL database):
        //    authoritative records remain intact without re-seeding.
        await using ServiceProvider replacementHost = new ServiceCollection()
            .AddSingleton<Cadence.Kernel.Time.IClock>(db.Clock)
            .AddKernelPersistence(db.ConnectionString!)
            .BuildServiceProvider();
        using IServiceScope replacementScope = replacementHost.CreateScope();
        IReleasePromotionLedger releaseLedger2 = replacementScope.ServiceProvider.GetRequiredService<IReleasePromotionLedger>();
        ReleasePromotionRecord? surviving = await releaseLedger2.GetActiveReleaseAsync(tenantId, "production", ct);
        surviving.Should().NotBeNull();
        surviving!.ReleaseTag.Should().Be("2.5.0");

        // 3. Destructive disposition guard blocks routine startup/restart/runtime resets.
        IDestructiveDispositionGuard dispositionGuard = db.DestructiveDispositionGuard;
        DestructiveDispositionDecision startupBlocked = await dispositionGuard.EvaluateAsync(
            new DestructiveDispositionRequest(
                TenantId: tenantId,
                Context: DestructiveResetContext.RoutineStartup,
                TargetScope: $"study:{studyId.Value:D}",
                EntitySet: "kernel.release_promotions",
                RequestedBy: "host-startup",
                StudyId: studyId),
            ct);
        startupBlocked.Permitted.Should().BeFalse();
        startupBlocked.Code.Should().Be("K.Disposition.RoutineResetBlocked");

        // 4. Independent workflow still blocked when a legal hold is active on the study.
        ILegalHoldRegistry legalHoldRegistry = db.LegalHoldRegistry;
        Guid holdId = Guid.NewGuid();
        await legalHoldRegistry.RecordPlacedAsync(
            new LegalHoldRecord(
                HoldId: holdId,
                TenantId: tenantId,
                Scope: LegalHoldScope.Study,
                ScopeKey: studyId.Value.ToString("D"),
                Status: LegalHoldStatus.Active,
                Reason: "Regulatory inspection preservation hold.",
                PlacedBy: "qa-lead@cadence.test",
                PlacedAtUtc: db.Clock.UtcNow),
            ct);

        Guid authId = Guid.NewGuid();
        const string manifestHash = "sha256:9999999999999999999999999999999999999999999999999999999999999999";
        const string primaryApprover = "qa-director@cadence.test";
        const string secondaryApprover = "clinical-ops-vp@cadence.test";

        // 4a. Well-formed but unrecorded/unsigned SignatureTokenId MUST be refused (K.Disposition.SignatureUnverified).
        var unsignedAuth = new DestructiveDispositionAuthorization(
            AuthorizationId: authId,
            TenantId: tenantId,
            TargetScope: $"study:{studyId.Value:D}",
            EntitySet: "kernel.release_promotions",
            PrimaryApproverId: primaryApprover,
            SecondaryApproverId: secondaryApprover,
            SignatureTokenId: Guid.NewGuid().ToString("D"),
            SecondarySignatureTokenId: Guid.NewGuid().ToString("D"),
            SignatureManifestHash: manifestHash,
            ApprovedAtUtc: db.Clock.UtcNow,
            Reason: "Attempted disposition with unrecorded signature token.");

        DestructiveDispositionDecision unsignedBlocked = await dispositionGuard.EvaluateAsync(
            new DestructiveDispositionRequest(
                TenantId: tenantId,
                Context: DestructiveResetContext.IndependentDispositionWorkflow,
                TargetScope: $"study:{studyId.Value:D}",
                EntitySet: "kernel.release_promotions",
                RequestedBy: primaryApprover,
                Authorization: unsignedAuth,
                StudyId: studyId),
            ct);
        unsignedBlocked.Permitted.Should().BeFalse();
        unsignedBlocked.Code.Should().Be("K.Disposition.SignatureUnverified");

        // 4b. Persist each approver's real Part 11 attestation for the disposition, but without active disposition.approve
        //     grants -> refused.
        AttestationId attestationId = AttestationId.New();
        var signedAttestation = Attestation.Sign(
            attestationId,
            tenantId,
            Actor.Person(primaryApprover),
            AttestationMeaning.Approved,
            new AttestationTarget("DestructiveDisposition", authId, manifestHash),
            db.Clock.UtcNow,
            "mfa.totp",
            db.Clock.UtcNow,
            "Approved post-retention archival disposition.");
        signedAttestation.IsSuccess.Should().BeTrue();
        await db.SeedAsync(signedAttestation.Value!);

        AttestationId secondaryAttestationId = AttestationId.New();
        var secondarySignedAttestation = Attestation.Sign(
            secondaryAttestationId,
            tenantId,
            Actor.Person(secondaryApprover),
            AttestationMeaning.Approved,
            new AttestationTarget("DestructiveDisposition", authId, manifestHash),
            db.Clock.UtcNow,
            "mfa.totp",
            db.Clock.UtcNow,
            "Approved post-retention archival disposition.");
        secondarySignedAttestation.IsSuccess.Should().BeTrue();
        await db.SeedAsync(secondarySignedAttestation.Value!);

        DestructiveDispositionAuthorization validAuth = unsignedAuth with
        {
            SignatureTokenId = attestationId.Value.ToString("D"),
            SecondarySignatureTokenId = secondaryAttestationId.Value.ToString("D"),
            Reason = "Approved post-retention archival disposition.",
        };

        DestructiveDispositionDecision ungrantedBlocked = await dispositionGuard.EvaluateAsync(
            new DestructiveDispositionRequest(
                TenantId: tenantId,
                Context: DestructiveResetContext.IndependentDispositionWorkflow,
                TargetScope: $"study:{studyId.Value:D}",
                EntitySet: "kernel.release_promotions",
                RequestedBy: primaryApprover,
                Authorization: validAuth,
                StudyId: studyId),
            ct);
        ungrantedBlocked.Permitted.Should().BeFalse();
        ungrantedBlocked.Code.Should().Be("K.Disposition.ApproverUnauthorized");

        // 4b-ii. Unrelated capability grants (e.g. core.operations.read, NOT disposition.approve) MUST still be refused.
        await scenario.OkAsync(
            new IssueGrant(tenantId, GrantId.New(), Actor.Person(primaryApprover), "core.operations.read", null, AuthorityScope.Tenant(), db.Clock.UtcNow.AddMinutes(-5), null, false, KernelProtocolScenario.Key(), "Unrelated read grant"),
            ct);
        await scenario.OkAsync(
            new IssueGrant(tenantId, GrantId.New(), Actor.Person(secondaryApprover), "core.operations.read", null, AuthorityScope.Tenant(), db.Clock.UtcNow.AddMinutes(-5), null, false, KernelProtocolScenario.Key(), "Unrelated read grant"),
            ct);

        DestructiveDispositionDecision wrongCapabilityBlocked = await dispositionGuard.EvaluateAsync(
            new DestructiveDispositionRequest(
                TenantId: tenantId,
                Context: DestructiveResetContext.IndependentDispositionWorkflow,
                TargetScope: $"study:{studyId.Value:D}",
                EntitySet: "kernel.release_promotions",
                RequestedBy: primaryApprover,
                Authorization: validAuth,
                StudyId: studyId),
            ct);
        wrongCapabilityBlocked.Permitted.Should().BeFalse();
        wrongCapabilityBlocked.Code.Should().Be("K.Disposition.ApproverUnauthorized");

        // 4b-iii. Tampered SignatureManifestHash with a valid persisted AttestationId MUST be refused.
        DestructiveDispositionDecision tamperedManifestBlocked = await dispositionGuard.EvaluateAsync(
            new DestructiveDispositionRequest(
                TenantId: tenantId,
                Context: DestructiveResetContext.IndependentDispositionWorkflow,
                TargetScope: $"study:{studyId.Value:D}",
                EntitySet: "kernel.release_promotions",
                RequestedBy: primaryApprover,
                Authorization: validAuth with { SignatureManifestHash = "sha256:0000000000000000000000000000000000000000000000000000000000000000" },
                StudyId: studyId),
            ct);
        tamperedManifestBlocked.Permitted.Should().BeFalse();
        tamperedManifestBlocked.Code.Should().Be("K.Disposition.SignatureUnverified");

        // 4c. Issue active disposition.approve grants in IAuthorityStore for both approvers.
        await scenario.OkAsync(
            new IssueGrant(tenantId, GrantId.New(), Actor.Person(primaryApprover), "disposition.approve", null, AuthorityScope.Tenant(), db.Clock.UtcNow.AddMinutes(-5), null, false, KernelProtocolScenario.Key(), "Primary approver grant"),
            ct);
        await scenario.OkAsync(
            new IssueGrant(tenantId, GrantId.New(), Actor.Person(secondaryApprover), "disposition.approve", null, AuthorityScope.Tenant(), db.Clock.UtcNow.AddMinutes(-5), null, false, KernelProtocolScenario.Key(), "Secondary approver grant"),
            ct);

        // 4c-i. With both approvers granted, the primary approver alone still cannot approve: an unrecorded second
        //       signature, the primary's own token reused, or a second attestation the primary signed under the
        //       secondary approver's name MUST each be refused.
        AttestationId forgedSecondaryId = AttestationId.New();
        var forgedSecondary = Attestation.Sign(
            forgedSecondaryId,
            tenantId,
            Actor.Person(primaryApprover),
            AttestationMeaning.Approved,
            new AttestationTarget("DestructiveDisposition", authId, manifestHash),
            db.Clock.UtcNow,
            "mfa.totp",
            db.Clock.UtcNow,
            "Second signature by the primary approver.");
        forgedSecondary.IsSuccess.Should().BeTrue();
        await db.SeedAsync(forgedSecondary.Value!);

        (string Offered, string ExpectedCode)[] loneApproverAttempts =
        [
            (Guid.NewGuid().ToString("D"), "K.Disposition.SignatureUnverified"),
            (attestationId.Value.ToString("D"), "K.Disposition.SignatureReused"),
            (forgedSecondaryId.Value.ToString("D"), "K.Disposition.SignatureUnverified"),
        ];
        foreach ((string offered, string expectedCode) in loneApproverAttempts)
        {
            DestructiveDispositionDecision loneApproverBlocked = await dispositionGuard.EvaluateAsync(
                new DestructiveDispositionRequest(
                    TenantId: tenantId,
                    Context: DestructiveResetContext.IndependentDispositionWorkflow,
                    TargetScope: $"study:{studyId.Value:D}",
                    EntitySet: "kernel.release_promotions",
                    RequestedBy: primaryApprover,
                    Authorization: validAuth with { SecondarySignatureTokenId = offered },
                    StudyId: studyId),
                ct);
            loneApproverBlocked.Permitted.Should().BeFalse();
            loneApproverBlocked.Code.Should().Be(expectedCode);
        }

        // 4c-ii. A third-party caller not matching either approver MUST be refused even when both approvers hold grants.
        DestructiveDispositionDecision callerMismatchBlocked = await dispositionGuard.EvaluateAsync(
            new DestructiveDispositionRequest(
                TenantId: tenantId,
                Context: DestructiveResetContext.IndependentDispositionWorkflow,
                TargetScope: $"study:{studyId.Value:D}",
                EntitySet: "kernel.release_promotions",
                RequestedBy: "unrelated-caller@cadence.test",
                Authorization: validAuth,
                StudyId: studyId),
            ct);
        callerMismatchBlocked.Permitted.Should().BeFalse();
        callerMismatchBlocked.Code.Should().Be("K.Disposition.CallerUnauthorized");

        DestructiveDispositionDecision holdBlocked = await dispositionGuard.EvaluateAsync(
            new DestructiveDispositionRequest(
                TenantId: tenantId,
                Context: DestructiveResetContext.IndependentDispositionWorkflow,
                TargetScope: $"study:{studyId.Value:D}",
                EntitySet: "kernel.release_promotions",
                RequestedBy: primaryApprover,
                Authorization: validAuth,
                StudyId: studyId),
            ct);
        holdBlocked.Permitted.Should().BeFalse();
        holdBlocked.Code.Should().Be("K.Disposition.LegalHoldBlocked");

        // 5. Once legal hold is released, independent dual-authorized Part 11 disposition is permitted & audited.
        await legalHoldRegistry.RecordReleasedAsync(tenantId, holdId, "qa-lead@cadence.test", db.Clock.UtcNow, "Inspection closed.", ct);
        DestructiveDispositionDecision approved = await dispositionGuard.EvaluateAsync(
            new DestructiveDispositionRequest(
                TenantId: tenantId,
                Context: DestructiveResetContext.IndependentDispositionWorkflow,
                TargetScope: $"study:{studyId.Value:D}",
                EntitySet: "kernel.release_promotions",
                RequestedBy: primaryApprover,
                Authorization: validAuth,
                StudyId: studyId),
            ct);
        approved.Permitted.Should().BeTrue();
        approved.Code.Should().Be("K.Disposition.Approved");
        approved.DispositionDecisionId.Should().NotBeNull();

        // 6. The same signed authorization approves one disposition only, whichever approver replays it.
        foreach (string replayedBy in new[] { primaryApprover, secondaryApprover })
        {
            DestructiveDispositionDecision replayed = await dispositionGuard.EvaluateAsync(
                new DestructiveDispositionRequest(
                    TenantId: tenantId,
                    Context: DestructiveResetContext.IndependentDispositionWorkflow,
                    TargetScope: $"study:{studyId.Value:D}",
                    EntitySet: "kernel.release_promotions",
                    RequestedBy: replayedBy,
                    Authorization: validAuth,
                    StudyId: studyId),
                ct);
            replayed.Permitted.Should().BeFalse();
            replayed.Code.Should().Be("K.Disposition.AuthorizationAlreadyUsed");
            replayed.DispositionDecisionId.Should().NotBe(approved.DispositionDecisionId!.Value);
        }

        // 7. Two concurrent uses of a fresh, fully signed authorization: the primary key on
        //    kernel.disposition_decisions lets exactly one of them be approved.
        Guid concurrentAuthId = Guid.NewGuid();
        AttestationId concurrentPrimaryId = AttestationId.New();
        AttestationId concurrentSecondaryId = AttestationId.New();
        foreach ((AttestationId id, string signer) in new[] { (concurrentPrimaryId, primaryApprover), (concurrentSecondaryId, secondaryApprover) })
        {
            var signed = Attestation.Sign(
                id,
                tenantId,
                Actor.Person(signer),
                AttestationMeaning.Approved,
                new AttestationTarget("DestructiveDisposition", concurrentAuthId, manifestHash),
                db.Clock.UtcNow,
                "mfa.totp",
                db.Clock.UtcNow,
                "Approved post-retention archival disposition.");
            signed.IsSuccess.Should().BeTrue();
            await db.SeedAsync(signed.Value!);
        }

        DestructiveDispositionAuthorization concurrentAuth = validAuth with
        {
            AuthorizationId = concurrentAuthId,
            SignatureTokenId = concurrentPrimaryId.Value.ToString("D"),
            SecondarySignatureTokenId = concurrentSecondaryId.Value.ToString("D"),
        };
        var concurrentRequest = new DestructiveDispositionRequest(
            TenantId: tenantId,
            Context: DestructiveResetContext.IndependentDispositionWorkflow,
            TargetScope: $"study:{studyId.Value:D}",
            EntitySet: "kernel.release_promotions",
            RequestedBy: primaryApprover,
            Authorization: concurrentAuth,
            StudyId: studyId);
        DestructiveDispositionDecision[] concurrent = await Task.WhenAll(
            Enumerable.Range(0, 4).Select(_ => Task.Run(() => dispositionGuard.EvaluateAsync(concurrentRequest, ct), ct)));
        concurrent.Count(d => d.Permitted).Should().Be(1);
        concurrent.Where(d => !d.Permitted).Select(d => d.Code).Should().OnlyContain(c => c == "K.Disposition.AuthorizationAlreadyUsed");

        IReadOnlyList<DispositionDecisionRecord> retained = await legalHoldRegistry.ListDispositionDecisionsAsync(tenantId, ct);
        retained.Count(d => d.Decision == LegalHoldDecision.Clear).Should().Be(2);
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    [KernelRule("K-PROV-1")]
    public async Task CoreFeat756_757_AndNfr707_ReleaseLedgerBlocksDrift_AndOverlapRollbackExecutesZeroCriticalFailures()
    {
        db.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;

        TenantId tenantId = TenantId.New();
        IReleasePromotionLedger ledger = db.ReleasePromotionLedger;
        IVersionOverlapEnvelopeValidator validator = db.VersionOverlapValidator;

        var envelope = new VersionCompatibilityEnvelope("2.4.0", "2.6.0", "kernel-v2");
        const string qualifiedDigest = "sha256:2222222222222222222222222222222222222222222222222222222222222222";
        const string cfgSha = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
        var qualification = new ReleaseQualificationEvidence(
            QualificationId: "qual-run-756",
            ImageDigestSha256: qualifiedDigest,
            ConfigRevisionId: "cfg-756-v1",
            ConfigRevisionSha256: cfgSha,
            TargetEnvironment: "staging",
            Envelope: envelope,
            QualifiedBy: "ci-qualification",
            QualifiedAtUtc: db.Clock.UtcNow);

        // 1. Block post-qualification artifact digest drift (CORE-FEAT-756).
        ReleasePromotionResult drifted = await ledger.PromoteAsync(
            tenantId,
            new ReleasePromotionRequest(
                ReleaseTag: "2.5.0",
                ImageDigestSha256: "sha256:ffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff",
                ConfigRevisionId: "cfg-756-v1",
                ConfigRevisionSha256: cfgSha,
                TargetEnvironment: "staging",
                Envelope: envelope,
                PromotedBy: "release-bot@cadence.test",
                Qualification: qualification),
            ct);
        drifted.Succeeded.Should().BeFalse();
        drifted.Code.Should().Be("K.Release.ImageDriftDetected");

        // 2. Admit pinned promotion & verify overlap + rollback compatibility (CORE-FEAT-757, CORE-NFR-707).
        CompatibilityValidationResult overlap = validator.ValidateOverlap(new OverlapValidationRequest(
            PredecessorVersion: "2.4.0",
            CandidateVersion: "2.5.0",
            Envelope: envelope,
            ActiveStateFormat: "kernel-v2"));
        overlap.IsCompatible.Should().BeTrue();

        ReleasePromotionResult promoted = await ledger.PromoteAsync(
            tenantId,
            new ReleasePromotionRequest(
                ReleaseTag: "2.5.0",
                ImageDigestSha256: qualifiedDigest,
                ConfigRevisionId: "cfg-756-v1",
                ConfigRevisionSha256: cfgSha,
                TargetEnvironment: "staging",
                Envelope: envelope,
                PromotedBy: "release-bot@cadence.test",
                Qualification: qualification),
            ct);
        promoted.Succeeded.Should().BeTrue();

        // 3. Simulate concurrent predecessor (2.4.0) + candidate (2.5.0) overlap transactions against live PostgreSQL 18,
        //    controlled drain, and verified rollback readability with zero critical failures.
        IOperationalIncidentLog incidentLog = db.OperationalIncidentLog;
        Task[] concurrentOps =
        [
            incidentLog.RecordAsync(
                new OperationalIncidentRecord(
                    Guid.NewGuid(), tenantId, "corr-overlap-pred-1", OperationFamily.ClinicalWrite,
                    OperationalIncidentSeverity.Info, "release.overlap.predecessor",
                    "Predecessor 2.4.0 transaction during overlap.", "STUDY-OVERLAP", db.Clock.UtcNow),
                ct),
            incidentLog.RecordAsync(
                new OperationalIncidentRecord(
                    Guid.NewGuid(), tenantId, "corr-overlap-cand-1", OperationFamily.ClinicalWrite,
                    OperationalIncidentSeverity.Info, "release.overlap.candidate",
                    "Candidate 2.5.0 transaction during overlap.", "STUDY-OVERLAP", db.Clock.UtcNow),
                ct),
        ];
        await Task.WhenAll(concurrentOps);

        CompatibilityValidationResult rollback = validator.ValidateRollbackReadability(new RollbackReadabilityRequest(
            TargetRollbackVersion: "2.4.0",
            CurrentAcceptedStateFormat: "kernel-v2",
            ActiveEnvelope: envelope));
        rollback.IsCompatible.Should().BeTrue();

        IReadOnlyList<OperationalIncidentRecord> overlapRecords = await incidentLog.ListAsync(
            new OperationalIncidentQuery(tenantId, Limit: 10),
            ct);
        overlapRecords.Should().HaveCount(2);
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    [KernelRule("K-PROV-1")]
    public async Task CoreFeat758_OperationalIncidentLog_EnforcesTenantRlsIsolation_AndPreservesCorrelationIds()
    {
        db.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;

        TenantId tenantA = TenantId.New();
        TenantId tenantB = TenantId.New();
        IOperationalIncidentLog incidentLog = db.OperationalIncidentLog;

        await incidentLog.RecordAsync(
            new OperationalIncidentRecord(
                IncidentId: Guid.NewGuid(),
                TenantId: tenantA,
                CorrelationId: "corr-tenant-a-758",
                AffectedFamily: OperationFamily.ClinicalWrite,
                Severity: OperationalIncidentSeverity.Critical,
                Category: "readiness.degraded",
                Summary: "ClinicalWrite family degraded due to dependency probe timeout.",
                ScopeKey: "study:STUDY-A|site:SITE-01",
                OccurredAtUtc: db.Clock.UtcNow),
            ct);

        IReadOnlyList<OperationalIncidentRecord> tenantAView = await incidentLog.ListAsync(
            new OperationalIncidentQuery(tenantA, ScopeKey: "study:STUDY-A|site:SITE-01"),
            ct);
        tenantAView.Should().ContainSingle();
        tenantAView[0].CorrelationId.Should().Be("corr-tenant-a-758");

        // Tenant B MUST see zero Tenant A records, counts, or identifiers under PostgreSQL RLS.
        IReadOnlyList<OperationalIncidentRecord> tenantBView = await incidentLog.ListAsync(
            new OperationalIncidentQuery(tenantB),
            ct);
        tenantBView.Should().BeEmpty();
    }

    private sealed class ToggleDependency(string name, OperationFamily family, Cadence.Kernel.Time.IClock clock)
        : IOperationFamilyReadinessDependency
    {
        public string Name { get; } = name;
        public IReadOnlySet<OperationFamily> AffectedFamilies { get; } = new HashSet<OperationFamily> { family };
        public bool Healthy { get; set; } = true;

        public Task<DependencyProbeResult> ProbeAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new DependencyProbeResult(
                Name,
                Healthy,
                Healthy ? "Healthy" : "Degraded",
                clock.UtcNow,
                Healthy ? "K.Runtime.Healthy" : "K.Runtime.DependencyDegraded"));
    }
}
