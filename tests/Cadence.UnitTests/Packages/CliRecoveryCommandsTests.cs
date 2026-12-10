using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Cli.Commands;
using Cadence.Cli.Services.Recovery;
using Cadence.Kernel;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Persistence.Recovery;
using Cadence.Kernel.Recovery;
using Cadence.Testing.Time;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Packages;

/// <summary>
/// Unit tests for Native AOT <c>cadence gxp recovery</c> commands (<c>CORE-FEAT-753</c>, <c>CORE-FEAT-754</c>,
/// <c>CORE-FEAT-755</c>): source-generated JSON round-trips, HMAC parity with <see cref="RecoveryManifestSigner"/>,
/// fail-closed exit codes, artifact SHA-256 tamper detection, and blinded/PII redaction.
/// </summary>
public sealed class CliRecoveryCommandsTests : IDisposable
{
    private static readonly byte[] TestKey = Encoding.UTF8.GetBytes("cadence-cli-recovery-unit-test-signing-key-32b!");

    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"cadence-cli-recovery-{Guid.NewGuid():N}");

    public CliRecoveryCommandsTests() => Directory.CreateDirectory(_tempDir);

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void RecoveryJsonContext_RoundTripsAllRecoveryContractsAndCliOutputs()
    {
        var clock = new FakeClock();
        var tenantId = TenantId.New();
        var studyId = StudyId.New();
        var siteId = SiteId.New();
        var participantId = ParticipantId.New();
        var backupId = Guid.CreateVersion7(clock.UtcNow);
        var certId = Guid.CreateVersion7(clock.UtcNow);
        var reportId = Guid.CreateVersion7(clock.UtcNow);
        var activityId = Guid.CreateVersion7(clock.UtcNow);
        var sha = new string('a', 64);

        var manifest = new BackupManifest(
            backupId,
            clock.UtcNow,
            new RecoveryScope([tenantId], studyId, siteId, participantId, IncludeBlindedRecords: false),
            "PostgreSQL 18.0",
            "0/16B3748",
            "00000003-00000012-1",
            ActiveRecoveryEpoch: 2,
            [new TenantAuditWatermark(tenantId, 4, sha, 4, sha, 4, 2)],
            [new BackupArtifactDigest("dump/toc.dat", sha, 1024, "pg_dump_toc")],
            BackupCompletenessStatus.Complete,
            IsEligibleForActivation: true,
            CompletenessFindings: [],
            ManifestIntegritySeal: sha);

        var manifestJson = RecoveryJsonSerializer.Serialize(manifest);
        var manifestRoundTrip = RecoveryJsonSerializer.DeserializeManifest(manifestJson);
        manifestRoundTrip.Should().NotBeNull();
        manifestRoundTrip!.BackupId.Should().Be(backupId);
        manifestRoundTrip.DeclaredScope.TenantIds.Should().ContainSingle().Which.Should().Be(tenantId);
        manifestRoundTrip.DeclaredScope.StudyId.Should().Be(studyId);
        manifestRoundTrip.DeclaredScope.SiteId.Should().Be(siteId);
        manifestRoundTrip.DeclaredScope.ParticipantId.Should().Be(participantId);
        manifestRoundTrip.CompletenessStatus.Should().Be(BackupCompletenessStatus.Complete);

        var cert = new ReconciliationCertificate(
            certId, backupId, sha, clock.UtcNow, "operator@cadence.test", 2, 2, 4, sha);
        var certRoundTrip = RecoveryJsonSerializer.DeserializeCertificate(RecoveryJsonSerializer.Serialize(cert));
        certRoundTrip.Should().Be(cert);

        var report = new ReconciliationReport(
            reportId,
            backupId,
            sha,
            clock.UtcNow,
            ReconciliationStatus.Verified,
            ManifestIntegrityValid: true,
            EligibleForActivation: true,
            [new TenantReconciliationSummary(tenantId, true, 4, 4, true, 2, 2, 0, null)],
            [new ReceiptReconciliationEntry(tenantId, "key-1", "RegisterOrganization", activityId, 1, sha, true, null)],
            [new VersionReconciliationEntry(tenantId, "Organization", "org-1", 1, activityId, 1, sha, true, null)],
            BlockingReasons: [],
            Certificate: cert);
        var reportRoundTrip = RecoveryJsonSerializer.DeserializeReport(RecoveryJsonSerializer.Serialize(report));
        reportRoundTrip.Should().NotBeNull();
        reportRoundTrip!.Status.Should().Be(ReconciliationStatus.Verified);
        reportRoundTrip.Certificate.Should().Be(cert);

        var outcome = new RecoveryActivationOutcome(
            PreviousEpoch: 2,
            ActiveEpoch: 3,
            BackupId: backupId,
            CertificateId: certId,
            ActivatedAtUtc: clock.UtcNow,
            FencingAuditSequences: new Dictionary<TenantId, long> { [tenantId] = 5 });
        var outcomeRoundTrip = RecoveryJsonSerializer.DeserializeActivationOutcome(RecoveryJsonSerializer.Serialize(outcome));
        outcomeRoundTrip.Should().NotBeNull();
        outcomeRoundTrip!.ActiveEpoch.Should().Be(3);
        outcomeRoundTrip.FencingAuditSequences.Should().ContainKey(tenantId).WhoseValue.Should().Be(5);
    }

    [Fact]
    public void CliRecoverySigner_MatchesKernelRecoveryManifestSignerByteForByte()
    {
        var clock = new FakeClock();
        var tenantId = TenantId.New();
        var sha = new string('f', 64);

        var cliSigner = new CliRecoverySigner(TestKey);
        var kernelSigner = new RecoveryManifestSigner(new RecoverySigningOptions { SigningKey = TestKey });

        var manifest = new BackupManifest(
            Guid.CreateVersion7(clock.UtcNow),
            clock.UtcNow,
            new RecoveryScope([tenantId]),
            "PostgreSQL 18.0",
            "0/2000000",
            "00000004-00000001-1",
            1,
            [new TenantAuditWatermark(tenantId, 3, sha, 3, sha, 3, 2)],
            [new BackupArtifactDigest("logical/audit_entries.snap", sha, 128, "audit_entries")],
            BackupCompletenessStatus.Complete,
            true,
            [],
            string.Empty);

        var cliSeal = cliSigner.ComputeManifestSeal(manifest);
        var kernelSeal = kernelSigner.ComputeManifestSeal(manifest);
        cliSeal.Should().Be(kernelSeal);
        kernelSigner.VerifyManifestSeal(manifest with { ManifestIntegritySeal = cliSeal }).Should().BeTrue();
        cliSigner.VerifyManifestSeal(manifest with { ManifestIntegritySeal = kernelSeal }).Should().BeTrue();

        var cert = new ReconciliationCertificate(
            Guid.CreateVersion7(clock.UtcNow),
            manifest.BackupId,
            sha,
            clock.UtcNow,
            "operator@cadence.test",
            2,
            2,
            3,
            string.Empty);

        var cliSig = cliSigner.ComputeCertificateSignature(cert);
        var kernelSig = kernelSigner.ComputeCertificateSignature(cert);
        cliSig.Should().Be(kernelSig);
        kernelSigner.VerifyCertificateSignature(cert with { CertificateSignature = cliSig }).Should().BeTrue();
    }

    [Fact]
    public async Task CaptureCommand_UnauthorizedCaller_FailsClosedWithExitCode2AndZeroLeakedIdentifiers()
    {
        var targetTenant = TenantId.New();
        var differentAuthorizedTenant = TenantId.New();
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        var opts = new CaptureCommandOptions(
            ConnectionString: "Host=localhost;Database=cadence",
            OutputDirectory: Path.Combine(_tempDir, "unauth-out"),
            TenantIds: [targetTenant.Value.ToString("D")],
            AuthorizedTenantIds: [differentAuthorizedTenant.Value.ToString("D")],
            ActorId: "unauth-op@cadence.test",
            Capabilities: [RecoveryCapabilities.CaptureBackup],
            ReasonForChange: "Unauthorized capture test",
            SigningKey: Encoding.UTF8.GetString(TestKey),
            IncludeBlindedRecords: false,
            CanAccessBlindedScope: false,
            LogicalOnly: true,
            PgDumpExecutable: null,
            EmitJson: true);

        var exitCode = await GxPRecoveryCommandRunner.ExecuteCaptureAsync(opts, stdout, stderr, cancellationToken: TestContext.Current.CancellationToken);

        exitCode.Should().Be(GxPRecoveryCommands.ExitUnauthorized);
        var output = stdout.ToString();
        output.Should().Contain(RecoveryErrors.UnauthorizedScope.Code);
        output.Should().NotContain(targetTenant.Value.ToString("D"));
        output.Should().NotContain(differentAuthorizedTenant.Value.ToString("D"));
    }

    [Fact]
    public async Task CaptureCommand_IncompleteBackup_FailsClosedWithExitCode3()
    {
        var clock = new FakeClock();
        var tenantId = TenantId.New();
        var outDir = Path.Combine(_tempDir, "incomplete-out");
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        var stub = new StubCaptureService(new BackupManifest(
            Guid.CreateVersion7(clock.UtcNow),
            clock.UtcNow,
            new RecoveryScope([tenantId]),
            "PostgreSQL 18.0",
            "0/1",
            "snap-1",
            0,
            [],
            [new BackupArtifactDigest("clinical.dump", new string('a', 64), 100, "clinical_records")],
            BackupCompletenessStatus.IneligibleForActivation,
            IsEligibleForActivation: false,
            CompletenessFindings: ["Backup package is missing required integrity evidence category 'audit_entries'."],
            ManifestIntegritySeal: new string('b', 64)));

        var opts = new CaptureCommandOptions(
            ConnectionString: null,
            OutputDirectory: outDir,
            TenantIds: [tenantId.Value.ToString("D")],
            AuthorizedTenantIds: [],
            ActorId: "op@cadence.test",
            Capabilities: [RecoveryCapabilities.CaptureBackup],
            ReasonForChange: "Incomplete capture test",
            SigningKey: null,
            IncludeBlindedRecords: false,
            CanAccessBlindedScope: false,
            LogicalOnly: true,
            PgDumpExecutable: null,
            EmitJson: true);

        var exitCode = await GxPRecoveryCommandRunner.ExecuteCaptureAsync(opts, stdout, stderr, captureServiceOverride: stub, clock: clock, cancellationToken: TestContext.Current.CancellationToken);

        exitCode.Should().Be(GxPRecoveryCommands.ExitIneligibleOrBlocked);
        File.Exists(Path.Combine(outDir, "backup-manifest.json")).Should().BeTrue();
        File.Exists(Path.Combine(outDir, "SHA256SUMS")).Should().BeTrue();
        stdout.ToString().Should().Contain("IneligibleForActivation");
    }

    [Fact]
    public async Task ReconcileCommand_TamperedArtifact_FailsClosedAndEmitsNoCertificate()
    {
        var clock = new FakeClock();
        var tenantId = TenantId.New();
        var pkgDir = Path.Combine(_tempDir, "tampered-pkg");
        var outDir = Path.Combine(_tempDir, "reconcile-out");
        Directory.CreateDirectory(Path.Combine(pkgDir, "dump"));

        var artifactPath = Path.Combine(pkgDir, "dump", "clinical.dat");
        await File.WriteAllTextAsync(artifactPath, "original-clinical-data", TestContext.Current.CancellationToken);
        var (sha, len) = await CliBackupCaptureService.ComputeFileSha256Async(artifactPath, TestContext.Current.CancellationToken);

        var signer = new CliRecoverySigner(TestKey);
        var unsignedManifest = new BackupManifest(
            Guid.CreateVersion7(clock.UtcNow),
            clock.UtcNow,
            new RecoveryScope([tenantId]),
            "PostgreSQL 18.0",
            "0/2",
            "snap-2",
            0,
            [],
            [new BackupArtifactDigest("dump/clinical.dat", sha, len, "clinical_records")],
            BackupCompletenessStatus.Complete,
            true,
            [],
            string.Empty);
        var manifest = unsignedManifest with { ManifestIntegritySeal = signer.ComputeManifestSeal(unsignedManifest) };
        var (manifestPath, _) = await CliBackupCaptureService.WritePackageFilesAsync(pkgDir, manifest, TestContext.Current.CancellationToken);

        // Tamper with the artifact after manifest creation.
        await File.WriteAllTextAsync(artifactPath, "TAMPERED-clinical-data", TestContext.Current.CancellationToken);

        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var opts = new ReconcileCommandOptions(
            ManifestPath: manifestPath,
            ArtifactDirectory: pkgDir,
            CandidateConnectionString: "Host=localhost;Port=5432;Database=cadence_candidate",
            PrimaryConnectionString: "Host=localhost;Port=5432;Database=cadence_primary",
            OutputDirectory: outDir,
            AuthorizedTenantIds: [],
            ActorId: "op@cadence.test",
            Capabilities: [RecoveryCapabilities.ReconcileCandidate],
            SigningKey: Encoding.UTF8.GetString(TestKey),
            CanAccessBlindedScope: false,
            SkipRestore: true,
            RequireAllChainsSealed: true,
            PgRestoreExecutable: null,
            EmitJson: true);

        var exitCode = await GxPRecoveryCommandRunner.ExecuteReconcileAsync(opts, stdout, stderr, clock: clock, cancellationToken: TestContext.Current.CancellationToken);

        exitCode.Should().Be(GxPRecoveryCommands.ExitIneligibleOrBlocked);
        File.Exists(Path.Combine(outDir, "reconciliation-report.json")).Should().BeTrue();
        File.Exists(Path.Combine(outDir, "reconciliation-report.md")).Should().BeTrue();
        File.Exists(Path.Combine(outDir, "reconciliation-certificate.json")).Should().BeFalse();
        stdout.ToString().Should().Contain("SHA-256 mismatch");
    }

    [Fact]
    public void RenderMarkdownReport_RedactsBlindedTreatmentAssignmentsAndIdentityVaultPii()
    {
        var clock = new FakeClock();
        var tenantId = TenantId.New();
        var report = new ReconciliationReport(
            Guid.CreateVersion7(clock.UtcNow),
            Guid.CreateVersion7(clock.UtcNow),
            new string('d', 64),
            clock.UtcNow,
            ReconciliationStatus.Blocked,
            ManifestIntegrityValid: true,
            EligibleForActivation: false,
            [new TenantReconciliationSummary(tenantId, false, 1, 1, true, 1, 1, 1, "mismatch")],
            [],
            [],
            BlockingReasons:
            [
                "Receipt mismatch with treatment_arm=Active-Drug-200mg and randomization_code=RAND-9981 for full_name=Jane Doe ssn=123-45-6789 jane.doe@hospital.org",
            ],
            Certificate: null);

        var markdown = CliRecoveryReconcilerService.RenderMarkdownReport(report);

        markdown.Should().NotContain("Active-Drug-200mg");
        markdown.Should().NotContain("RAND-9981");
        markdown.Should().NotContain("Jane Doe");
        markdown.Should().NotContain("123-45-6789");
        markdown.Should().NotContain("jane.doe@hospital.org");
        markdown.Should().Contain(CliRecoveryRedactor.RedactedPlaceholder);
    }

    [Fact]
    public void EnsureIsolatedCandidateTarget_SameDatabaseAsPrimary_ThrowsFailClosed()
    {
        Action act = () => CliRecoveryReconcilerService.EnsureIsolatedCandidateTarget(
            "Host=localhost;Port=5432;Database=cadence_prod",
            "Host=localhost;Port=5432;Database=cadence_prod");

        act.Should().Throw<InvalidOperationException>().WithMessage("*Isolation violation*");
    }

    [Fact]
    public async Task ActivateCommand_MisalignedWriteAuthority_FailsClosedWithExitCode3()
    {
        var clock = new FakeClock();
        var tenantId = TenantId.New();
        var signer = new CliRecoverySigner(TestKey);
        var backupId = Guid.CreateVersion7(clock.UtcNow);
        var digest = new string('e', 64);

        var unsignedCert = new ReconciliationCertificate(
            Guid.CreateVersion7(clock.UtcNow), backupId, digest, clock.UtcNow, "op@cadence.test", 1, 1, 2, string.Empty);
        var cert = unsignedCert with { CertificateSignature = signer.ComputeCertificateSignature(unsignedCert) };

        var certPath = Path.Combine(_tempDir, "reconciliation-certificate.json");
        await File.WriteAllTextAsync(certPath, RecoveryJsonSerializer.Serialize(cert), TestContext.Current.CancellationToken);

        var stub = new StubActivationService(new RecoveryActivationOutcome(
            PreviousEpoch: 1,
            ActiveEpoch: 2,
            BackupId: backupId,
            CertificateId: cert.CertificateId,
            ActivatedAtUtc: clock.UtcNow,
            FencingAuditSequences: new Dictionary<TenantId, long> { [tenantId] = 3 }));

        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var opts = new ActivateCommandOptions(
            ConnectionString: null,
            CertificatePath: certPath,
            TenantIds: [tenantId.Value.ToString("D")],
            AuthorizedTenantIds: [],
            ActorId: "approver@cadence.test",
            Capabilities: [RecoveryCapabilities.ActivateRecovery],
            ReasonForChange: "Promote verified recovery candidate",
            SigningKey: null,
            OutputFile: null,
            EmitJson: true);

        var exitCode = await GxPRecoveryCommandRunner.ExecuteActivateAsync(
            opts,
            stdout,
            stderr,
            activationServiceOverride: stub,
            alignmentCheckOverride: (epoch, _) => Task.FromResult(new WriteAuthorityStatus(false, epoch, epoch + 1, "Fenced by newer epoch")),
            clock: clock,
            cancellationToken: TestContext.Current.CancellationToken);

        exitCode.Should().Be(GxPRecoveryCommands.ExitIneligibleOrBlocked);
        stdout.ToString().Should().Contain("FencingMisaligned");
    }

    private sealed class StubCaptureService(BackupManifest manifest) : IKernelBackupCaptureService
    {
        public Task<CommandResult<BackupManifest>> CaptureAsync(
            RecoveryCallerContext caller,
            BackupCaptureRequest request,
            Func<string, CancellationToken, Task<IReadOnlyList<BackupArtifactDigest>>>? artifactExporter = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(CommandResult<BackupManifest>.Success(manifest));
    }

    private sealed class StubActivationService(RecoveryActivationOutcome outcome) : IKernelRecoveryActivationService
    {
        public Task<CommandResult<RecoveryActivationOutcome>> ActivateAsync(
            RecoveryCallerContext caller,
            RecoveryActivationRequest request,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(CommandResult<RecoveryActivationOutcome>.Success(outcome));
    }
}
