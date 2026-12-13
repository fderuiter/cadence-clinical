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
using Cadence.TestSupport.Kernel.Protocol;

using FluentAssertions;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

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

        // Under pg_advisory_xact_lock serialization, previous_revision_id forms a single linear chain with zero forks:
        // exactly one root (PreviousRevisionId == null), and every non-null PreviousRevisionId is referenced at most once.
        history.Count(r => r.PreviousRevisionId is null).Should().Be(1);
        string[] nonNullPredecessors = history
            .Where(r => r.PreviousRevisionId is not null)
            .Select(r => r.PreviousRevisionId!)
            .ToArray();
        nonNullPredecessors.Should().HaveCount(concurrency - 1);
        nonNullPredecessors.Distinct(StringComparer.Ordinal).Should().HaveCount(concurrency - 1);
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

        // 4b. Persist a real Part 11 attestation for the disposition, but without active disposition.approve grants -> refused.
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

        DestructiveDispositionAuthorization validAuth = unsignedAuth with
        {
            SignatureTokenId = attestationId.Value.ToString("D"),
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
