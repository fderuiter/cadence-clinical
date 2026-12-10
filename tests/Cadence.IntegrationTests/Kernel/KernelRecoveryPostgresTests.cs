using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Persistence.Audit;
using Cadence.Kernel.Persistence.Commands;
using Cadence.Kernel.Persistence.Recovery;
using Cadence.Kernel.Persistence.Tenancy;
using Cadence.Kernel.Recovery;
using Cadence.Testing;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Xunit;

namespace Cadence.IntegrationTests.Kernel;

/// <summary>
/// Live PostgreSQL 18 integration tests for Kernel-native logical snapshot backup capture (<c>CORE-FEAT-753</c>),
/// isolated candidate reconciliation (<c>CORE-FEAT-754</c>), and monotonic recovery-epoch write-authority fencing
/// (<c>CORE-FEAT-755</c>). Skipped unless <c>CADENCE_TEST_POSTGRES</c> or <c>CADENCE_TEST_DOCKER=1</c> is set.
/// </summary>
[Trait("Category", "Integration")]
public sealed class KernelRecoveryPostgresTests(KernelPostgresFixture fixture) : IClassFixture<KernelPostgresFixture>
{
    private const string Reason = "Kernel recovery control plane integration verification";

    [Fact(DisplayName = "BackupCapture_ExportsConsistentSnapshot_AndFlagsIncompleteOrUnauthorized")]
    public async Task BackupCaptureExportsConsistentSnapshotAndFlagsIncompleteOrUnauthorized()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;

        var tenant = await SeedCommittedClinicalActivityAsync(ct);
        var scope = new RecoveryScope([tenant]);
        var captureService = fixture.BackupCapture;
        await fixture.AuditChainSealer.SealAsync(tenant, ct);

        // 1. Out-of-scope caller is denied fail-closed with zero leaked identifiers or counts.
        var unauthorizedCaller = new RecoveryCallerContext(
            Actor.Person("unauthorized-op@cadence.test"),
            new HashSet<string>(StringComparer.Ordinal) { RecoveryCapabilities.CaptureBackup },
            new HashSet<TenantId> { TenantId.New() });
        var denied = await captureService.CaptureAsync(unauthorizedCaller, new BackupCaptureRequest(scope, Reason), cancellationToken: ct);
        denied.IsSuccess.Should().BeFalse();
        denied.Error.Should().Be(RecoveryErrors.UnauthorizedScope);
        denied.Error!.Message.Should().NotContain(tenant.Value.ToString());

        // 2. Authorized operator captures a consistent PG18 snapshot with valid LSN, snapshot ID, watermarks, and seal.
        var authorizedCaller = AuthorizedCaller(tenant, RecoveryCapabilities.CaptureBackup);
        string? observedSnapshotId = null;
        var captured = await captureService.CaptureAsync(
            authorizedCaller,
            new BackupCaptureRequest(scope, Reason),
            artifactExporter: (snapshotId, _) =>
            {
                observedSnapshotId = snapshotId;
                var sha = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(snapshotId)));
                IReadOnlyList<BackupArtifactDigest> artifacts =
                [
                    new("clinical.dump", sha, 1024, "clinical_records"),
                    new("audit_entries.dump", sha, 512, "audit_entries"),
                    new("audit_chain_heads.dump", sha, 128, "audit_chain_heads"),
                    new("audit_chain_seals.dump", sha, 128, "audit_chain_seals"),
                    new("idempotency_records.dump", sha, 256, "idempotency_records"),
                ];
                return Task.FromResult(artifacts);
            },
            cancellationToken: ct);

        captured.IsSuccess.Should().BeTrue();
        var manifest = captured.Value!;
        manifest.BackupId.Should().NotBeEmpty();
        manifest.ExportedSnapshotId.Should().Be(observedSnapshotId).And.NotBeNullOrWhiteSpace();
        manifest.ConsistencyWatermarkLsn.Should().NotBeNullOrWhiteSpace();
        manifest.PostgresVersion.Should().Contain("PostgreSQL");
        manifest.CompletenessStatus.Should().Be(BackupCompletenessStatus.Complete);
        manifest.IsEligibleForActivation.Should().BeTrue();
        manifest.ManifestIntegritySeal.Should().HaveLength(64);
        manifest.TenantWatermarks.Should().ContainSingle(w => w.TenantId == tenant && w.AuditHeadSequence > 0 && w.IdempotencyRecordCount > 0);

        // 3. Incomplete backup missing audit evidence is flagged IneligibleForActivation.
        var incomplete = await captureService.CaptureAsync(
            authorizedCaller,
            new BackupCaptureRequest(
                scope,
                Reason,
                PreCapturedArtifacts: [new BackupArtifactDigest("clinical.dump", new string('b', 64), 512, "clinical_records")]),
            cancellationToken: ct);
        incomplete.IsSuccess.Should().BeTrue();
        incomplete.Value!.CompletenessStatus.Should().Be(BackupCompletenessStatus.IneligibleForActivation);
        incomplete.Value.IsEligibleForActivation.Should().BeFalse();
        incomplete.Value.CompletenessFindings.Should().Contain(f => f.Contains("audit_entries", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "RecoveryReconciler_VerifiesIntactCandidate_AndBlocksMissingAuditOrSeal")]
    public async Task RecoveryReconcilerVerifiesIntactCandidateAndBlocksMissingAuditOrSeal()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;

        var tenant = await SeedCommittedClinicalActivityAsync(ct);
        var scope = new RecoveryScope([tenant]);
        var captureService = fixture.BackupCapture;
        var reconciler = fixture.RecoveryReconciler;
        var caller = AuthorizedCaller(tenant, RecoveryCapabilities.CaptureBackup, RecoveryCapabilities.ReconcileCandidate);
        var candidateDigest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"candidate-{tenant}")));

        // 1. Before sealing, reconciliation requiring seals deterministically returns Blocked.
        var unsealedCapture = await captureService.CaptureAsync(caller, new BackupCaptureRequest(scope, Reason), cancellationToken: ct);
        unsealedCapture.IsSuccess.Should().BeTrue();
        var blockedUnsealed = await reconciler.ReconcileAsync(caller, unsealedCapture.Value!, candidateDigest, requireAllChainsSealed: true, cancellationToken: ct);
        blockedUnsealed.IsSuccess.Should().BeTrue();
        blockedUnsealed.Value!.Status.Should().Be(ReconciliationStatus.Blocked);
        blockedUnsealed.Value.Certificate.Should().BeNull();
        blockedUnsealed.Value.BlockingReasons.Should().Contain(r => r.Contains("seal", StringComparison.OrdinalIgnoreCase));

        // 2. After sealing, reconciliation passes and emits a signed ReconciliationCertificate.
        await fixture.AuditChainSealer.SealAsync(tenant, ct);
        var sealedCapture = await captureService.CaptureAsync(caller, new BackupCaptureRequest(scope, Reason), cancellationToken: ct);
        sealedCapture.IsSuccess.Should().BeTrue();
        var verified = await reconciler.ReconcileAsync(caller, sealedCapture.Value!, candidateDigest, requireAllChainsSealed: true, cancellationToken: ct);
        verified.IsSuccess.Should().BeTrue();
        verified.Value!.Status.Should().Be(ReconciliationStatus.Verified);
        verified.Value.EligibleForActivation.Should().BeTrue();
        verified.Value.Certificate.Should().NotBeNull();
        verified.Value.Certificate!.BackupId.Should().Be(sealedCapture.Value!.BackupId);
        verified.Value.ReceiptOutcomes.Should().NotBeEmpty().And.OnlyContain(r => r.HasMatchingAuditTransition);
        verified.Value.VersionOutcomes.Should().NotBeEmpty().And.OnlyContain(v => v.HasMatchingAuditTransition);

        // 3. Injecting an acknowledged write receipt with no matching audit transition blocks activation deterministically.
        await using (var adminConn = new NpgsqlConnection(fixture.AdminConnectionString))
        {
            await adminConn.OpenAsync(ct);
            await using var cmd = new NpgsqlCommand(
                """
                SET LOCAL session_replication_role = 'replica';
                INSERT INTO kernel.idempotency_records
                    (tenant_id, idempotency_key, command_type, request_hash, result_json, activity_id, recorded_at)
                VALUES
                    (@tenant, 'orphan-ack-receipt', 'CreateOrganization', repeat('c', 64), '{}', @activity, NOW());
                """,
                adminConn);
            cmd.Parameters.AddWithValue("tenant", tenant.Value);
            cmd.Parameters.AddWithValue("activity", Guid.CreateVersion7());
            await cmd.ExecuteNonQueryAsync(ct);
        }

        var blockedOrphan = await reconciler.ReconcileAsync(caller, sealedCapture.Value!, candidateDigest, requireAllChainsSealed: true, cancellationToken: ct);
        blockedOrphan.IsSuccess.Should().BeTrue();
        blockedOrphan.Value!.Status.Should().Be(ReconciliationStatus.Blocked);
        blockedOrphan.Value.Certificate.Should().BeNull();
        blockedOrphan.Value.ReceiptOutcomes.Should().Contain(r => r.IdempotencyKey == "orphan-ack-receipt" && !r.HasMatchingAuditTransition);
    }

    [Fact(DisplayName = "RecoveryActivation_AdvancesEpoch_FencesStaleWriter_AndGatesReadiness")]
    public async Task RecoveryActivationAdvancesEpochFencesStaleWriterAndGatesReadiness()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;

        var tenant = await SeedCommittedClinicalActivityAsync(ct);
        var scope = new RecoveryScope([tenant]);
        var captureService = fixture.BackupCapture;
        var reconciler = fixture.RecoveryReconciler;
        var activationService = fixture.RecoveryActivation;
        var guard = fixture.WriteAuthorityGuard;
        var caller = AuthorizedCaller(
            tenant,
            RecoveryCapabilities.CaptureBackup,
            RecoveryCapabilities.ReconcileCandidate,
            RecoveryCapabilities.ActivateRecovery);

        await fixture.AuditChainSealer.SealAsync(tenant, ct);
        var manifest = (await captureService.CaptureAsync(caller, new BackupCaptureRequest(scope, Reason), cancellationToken: ct)).Value!;
        var candidateDigest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"promoted-{tenant}")));
        var report = (await reconciler.ReconcileAsync(caller, manifest, candidateDigest, requireAllChainsSealed: true, cancellationToken: ct)).Value!;
        report.Status.Should().Be(ReconciliationStatus.Verified);

        // Activate recovery without aligning the current host to simulate a surviving stale primary writer.
        var priorEpoch = guard.HostEpoch;
        var activation = await activationService.ActivateAsync(
            caller,
            new RecoveryActivationRequest(scope, manifest.BackupId, candidateDigest, report.Certificate!, Reason, AlignCurrentHost: false),
            ct);

        activation.IsSuccess.Should().BeTrue();
        var activeEpoch = activation.Value!.ActiveEpoch;
        activeEpoch.Should().BeGreaterThan(priorEpoch);
        activation.Value.FencingAuditSequences.Should().ContainKey(tenant);

        // Readiness probe reports Unhealthy / fenced while host epoch lags behind authoritative DB epoch.
        var fencedStatus = await guard.CheckAlignmentAsync(ct);
        fencedStatus.IsAligned.Should().BeFalse();
        fencedStatus.ActiveDatabaseEpoch.Should().Be(activeEpoch);

        // Audit chain remains 100% intact after activation appended the RecoveryEpochActivated link.
        var chainBefore = await fixture.AuditChainVerifier.VerifyAsync(tenant, ct);
        chainBefore.IsIntact.Should().BeTrue();

        // Stale writer attempting a committed write via KernelCommandPipeline is deterministically rejected with WriteAuthorityFenced.
        var sender = fixture.Sender;
        var staleWrite = await sender.SendAsync(
            new RegisterOrganization(tenant, OrganizationId.New(), "Fenced Org", "FENCED", OrganizationKind.Sponsor, $"fenced-org-{Guid.NewGuid():N}", Reason),
            cancellationToken: ct);
        staleWrite.IsSuccess.Should().BeFalse();
        staleWrite.Error.Should().Be(KernelErrors.WriteAuthorityFenced);

        // Stale writer attempting a denied write (RecordDenialAsync) is also fenced before mutating audit_entries.
        fixture.Authorizer.Policy = (_, _) => AuthorizationDecision.Deny("fenced denial test");
        var staleDenial = await sender.SendAsync(
            new RegisterOrganization(tenant, OrganizationId.New(), "Fenced Denied Org", "FDENY", OrganizationKind.Sponsor, $"fenced-deny-{Guid.NewGuid():N}", Reason),
            cancellationToken: ct);
        staleDenial.IsSuccess.Should().BeFalse();
        staleDenial.Error.Should().Be(KernelErrors.WriteAuthorityFenced);
        fixture.Authorizer.Policy = (_, _) => AuthorizationDecision.Permit("recovery integration test");

        // Zero persisted mutations and zero audit chain corruption.
        await using (var db = fixture.CreateContext(tenant))
        {
            (await db.Organizations.AsNoTracking().AnyAsync(o => o.Name == "Fenced Org", ct)).Should().BeFalse();
        }

        var chainAfter = await fixture.AuditChainVerifier.VerifyAsync(tenant, ct);
        chainAfter.IsIntact.Should().BeTrue();
        chainAfter.EntriesChecked.Should().Be(chainBefore.EntriesChecked);

        // Aligning the host restores readiness and permits writes under the new authoritative epoch.
        await guard.SyncWithDatabaseAsync(ct);
        (await guard.CheckAlignmentAsync(ct)).IsAligned.Should().BeTrue();

        var alignedWrite = await sender.SendAsync(
            new RegisterOrganization(tenant, OrganizationId.New(), "Aligned Post-Recovery Org", "ALIGN", OrganizationKind.Sponsor, $"aligned-org-{Guid.NewGuid():N}", Reason),
            cancellationToken: ct);
        alignedWrite.IsSuccess.Should().BeTrue();
    }

    private async Task<TenantId> SeedCommittedClinicalActivityAsync(CancellationToken ct)
    {
        var graph = KernelSchemaPostgresTests.NewGraph();
        await fixture.SeedAsync(graph.Tenant);

        // Ensure the fixture's host epoch is synced before seeding commands in case an earlier test advanced the epoch.
        await fixture.WriteAuthorityGuard.SyncWithDatabaseAsync(ct);

        fixture.CurrentActor.Actor = Actor.Person(KernelPostgresFixture.ActorId);
        fixture.Authorizer.Policy = (_, _) => AuthorizationDecision.Permit("recovery integration test");

        var sender = fixture.Sender;
        var orgResult = await sender.SendAsync(
            new RegisterOrganization(
                graph.Tenant.Id,
                OrganizationId.New(),
                $"Recovery Sponsor {Guid.NewGuid():N}",
                $"RS{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}",
                OrganizationKind.Sponsor,
                $"seed-org-{Guid.NewGuid():N}",
                Reason),
            cancellationToken: ct);
        orgResult.IsSuccess.Should().BeTrue();

        return graph.Tenant.Id;
    }

    private static RecoveryCallerContext AuthorizedCaller(TenantId tenant, params string[] capabilities) =>
        new(
            Actor.Person("recovery-operator@cadence.test"),
            new HashSet<string>(capabilities, StringComparer.Ordinal),
            new HashSet<TenantId> { tenant });
}
