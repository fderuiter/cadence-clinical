using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Cli.Commands;
using Cadence.Kernel;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Recovery;
using Cadence.Kernel.Time;

namespace Cadence.Cli.Services.Recovery;

/// <summary>
/// Executes <c>cadence gxp recovery capture|reconcile|activate</c> with fail-closed exit codes and Native AOT JSON
/// output (<c>CORE-FEAT-753</c>, <c>CORE-FEAT-754</c>, <c>CORE-FEAT-755</c>).
/// </summary>
public static class GxPRecoveryCommandRunner
{
    public const int ExitSuccess = 0;
    public const int ExitError = 1;
    public const int ExitUnauthorized = 2;
    public const int ExitIneligibleOrBlocked = 3;

    public static async Task<int> ExecuteCaptureAsync(
        CaptureCommandOptions options,
        TextWriter stdout,
        TextWriter stderr,
        IKernelBackupCaptureService? captureServiceOverride = null,
        IClock? clock = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var scopeTenants = ParseTenantIds(options.TenantIds);
            var authTenants = options.AuthorizedTenantIds.Count > 0
                ? ParseTenantIds(options.AuthorizedTenantIds)
                : scopeTenants;
            var caps = options.Capabilities.Count > 0
                ? options.Capabilities
                : [RecoveryCapabilities.CaptureBackup];

            var scope = new RecoveryScope(scopeTenants, IncludeBlindedRecords: options.IncludeBlindedRecords);
            var caller = new RecoveryCallerContext(
                Actor.Person(options.ActorId),
                new HashSet<string>(caps, StringComparer.Ordinal),
                new HashSet<TenantId>(authTenants),
                CanAccessBlindedScope: options.CanAccessBlindedScope);

            var authorizer = new CliRecoveryScopeAuthorizer();
            if (authorizer.Authorize(caller, scope, RecoveryCapabilities.CaptureBackup) is { } denial)
            {
                return await WriteFailClosedErrorAsync(stdout, stderr, options.EmitJson, denial.Code, denial.Message, ExitUnauthorized)
                    .ConfigureAwait(false);
            }

            IKernelBackupCaptureService service;
            Func<string, CancellationToken, Task<IReadOnlyList<BackupArtifactDigest>>>? exporter = null;
            if (captureServiceOverride is not null)
            {
                service = captureServiceOverride;
            }
            else
            {
                var connStr = ResolveConnectionString(options.ConnectionString);
                var signer = new CliRecoverySigner(CliRecoverySigner.ResolveSigningKey(options.SigningKey));
                service = new CliBackupCaptureService(connStr, authorizer, signer, clock ?? SystemClock.Instance);
                if (!options.LogicalOnly)
                {
                    exporter = CliBackupCaptureService.CreatePgDumpExporter(connStr, options.OutputDirectory, options.PgDumpExecutable);
                }
            }

            var result = await service.CaptureAsync(
                caller,
                new BackupCaptureRequest(scope, options.ReasonForChange),
                artifactExporter: exporter,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            if (!result.IsSuccess || result.Value is null)
            {
                var code = result.Error?.Code ?? RecoveryErrors.UnauthorizedScope.Code;
                var msg = result.Error?.Message ?? "Backup capture failed.";
                var exit = result.Error == RecoveryErrors.UnauthorizedScope ? ExitUnauthorized : ExitError;
                return await WriteFailClosedErrorAsync(stdout, stderr, options.EmitJson, code, msg, exit).ConfigureAwait(false);
            }

            var manifest = result.Value;
            var (manifestPath, sha256Path) = await CliBackupCaptureService.WritePackageFilesAsync(
                options.OutputDirectory, manifest, cancellationToken).ConfigureAwait(false);

            var eligible = manifest.IsEligibleForActivation && manifest.CompletenessStatus == BackupCompletenessStatus.Complete;
            var output = new CliCaptureOutput(
                Status: eligible ? "Captured" : "IneligibleForActivation",
                BackupId: manifest.BackupId,
                OutputDirectory: Path.GetFullPath(options.OutputDirectory),
                ManifestPath: manifestPath,
                Sha256SumsPath: sha256Path,
                PostgresVersion: manifest.PostgresVersion,
                ConsistencyWatermarkLsn: manifest.ConsistencyWatermarkLsn,
                ExportedSnapshotId: manifest.ExportedSnapshotId,
                ActiveRecoveryEpoch: manifest.ActiveRecoveryEpoch,
                CompletenessStatus: manifest.CompletenessStatus,
                IsEligibleForActivation: manifest.IsEligibleForActivation,
                ArtifactCount: manifest.Artifacts.Count,
                TenantCount: manifest.TenantWatermarks.Count,
                CompletenessFindings: manifest.CompletenessFindings,
                ManifestIntegritySeal: manifest.ManifestIntegritySeal);

            await stdout.WriteLineAsync(RecoveryJsonSerializer.Serialize(output)).ConfigureAwait(false);
            return eligible ? ExitSuccess : ExitIneligibleOrBlocked;
        }
        catch (Exception ex)
        {
            return await WriteFailClosedErrorAsync(stdout, stderr, options.EmitJson, "K.Recovery.CaptureFailed", ex.Message, ExitError)
                .ConfigureAwait(false);
        }
    }

    public static async Task<int> ExecuteReconcileAsync(
        ReconcileCommandOptions options,
        TextWriter stdout,
        TextWriter stderr,
        IKernelRecoveryReconciler? reconcilerOverride = null,
        IClock? clock = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (!File.Exists(options.ManifestPath))
            {
                return await WriteFailClosedErrorAsync(stdout, stderr, options.EmitJson, "K.Recovery.ManifestNotFound", "Backup manifest file was not found.", ExitError)
                    .ConfigureAwait(false);
            }

            var manifestJson = await File.ReadAllTextAsync(options.ManifestPath, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
            var manifest = RecoveryJsonSerializer.DeserializeManifest(manifestJson);
            if (manifest is null)
            {
                return await WriteFailClosedErrorAsync(stdout, stderr, options.EmitJson, "K.Recovery.InvalidManifest", "Backup manifest JSON could not be parsed.", ExitError)
                    .ConfigureAwait(false);
            }

            var authTenants = options.AuthorizedTenantIds.Count > 0
                ? ParseTenantIds(options.AuthorizedTenantIds)
                : manifest.DeclaredScope.TenantIds;
            var caps = options.Capabilities.Count > 0
                ? options.Capabilities
                : [RecoveryCapabilities.ReconcileCandidate];

            var caller = new RecoveryCallerContext(
                Actor.Person(options.ActorId),
                new HashSet<string>(caps, StringComparer.Ordinal),
                new HashSet<TenantId>(authTenants),
                CanAccessBlindedScope: options.CanAccessBlindedScope);

            var authorizer = new CliRecoveryScopeAuthorizer();
            if (authorizer.Authorize(caller, manifest.DeclaredScope, RecoveryCapabilities.ReconcileCandidate) is { } denial)
            {
                return await WriteFailClosedErrorAsync(stdout, stderr, options.EmitJson, denial.Code, denial.Message, ExitUnauthorized)
                    .ConfigureAwait(false);
            }

            CliRecoveryReconcilerService.EnsureIsolatedCandidateTarget(options.CandidateConnectionString, options.PrimaryConnectionString);

            var artifactDir = !string.IsNullOrWhiteSpace(options.ArtifactDirectory)
                ? options.ArtifactDirectory
                : Path.GetDirectoryName(Path.GetFullPath(options.ManifestPath)) ?? ".";

            var checksumFailures = await CliRecoveryReconcilerService.VerifyArtifactsOnDiskAsync(manifest, artifactDir, cancellationToken)
                .ConfigureAwait(false);
            var artifactChecksumsValid = checksumFailures.Count == 0;

            var candidateDigest = CliRecoveryReconcilerService.ComputeCandidateDigest(manifest, options.CandidateConnectionString);
            var dumpDir = Path.Combine(artifactDir, "dump");
            if (artifactChecksumsValid && !options.SkipRestore && Directory.Exists(dumpDir) && File.Exists(Path.Combine(dumpDir, "toc.dat")))
            {
                await CliRecoveryReconcilerService.RestoreDirectoryDumpAsync(
                    dumpDir, options.CandidateConnectionString, options.PgRestoreExecutable, cancellationToken).ConfigureAwait(false);
            }

            ReconciliationReport report;
            if (!artifactChecksumsValid)
            {
                var now = KernelTimestamps.ToStoredPrecision((clock ?? SystemClock.Instance).UtcNow);
                report = new ReconciliationReport(
                    Guid.CreateVersion7(now),
                    manifest.BackupId,
                    candidateDigest,
                    now,
                    ReconciliationStatus.Blocked,
                    ManifestIntegrityValid: false,
                    EligibleForActivation: false,
                    Tenants: [],
                    ReceiptOutcomes: [],
                    VersionOutcomes: [],
                    BlockingReasons: checksumFailures,
                    Certificate: null);
            }
            else
            {
                IKernelRecoveryReconciler reconciler = reconcilerOverride ?? new CliRecoveryReconcilerService(
                    DatabaseResetService.ParsePostgresConnectionString("Candidate", options.CandidateConnectionString).ConnectionString,
                    authorizer,
                    new CliRecoverySigner(CliRecoverySigner.ResolveSigningKey(options.SigningKey)),
                    clock ?? SystemClock.Instance);

                var result = await reconciler.ReconcileAsync(
                    caller,
                    manifest,
                    candidateDigest,
                    options.RequireAllChainsSealed,
                    cancellationToken).ConfigureAwait(false);

                if (!result.IsSuccess || result.Value is null)
                {
                    var code = result.Error?.Code ?? RecoveryErrors.ReconciliationBlocked.Code;
                    var msg = result.Error?.Message ?? "Candidate reconciliation failed.";
                    var exit = result.Error == RecoveryErrors.UnauthorizedScope ? ExitUnauthorized : ExitIneligibleOrBlocked;
                    return await WriteFailClosedErrorAsync(stdout, stderr, options.EmitJson, code, msg, exit).ConfigureAwait(false);
                }

                report = result.Value;
            }

            Directory.CreateDirectory(options.OutputDirectory);
            var reportJsonPath = Path.Combine(options.OutputDirectory, "reconciliation-report.json");
            var reportMdPath = Path.Combine(options.OutputDirectory, "reconciliation-report.md");
            string? certPath = null;

            await File.WriteAllTextAsync(reportJsonPath, RecoveryJsonSerializer.Serialize(report), Encoding.UTF8, cancellationToken)
                .ConfigureAwait(false);
            await File.WriteAllTextAsync(reportMdPath, CliRecoveryReconcilerService.RenderMarkdownReport(report), Encoding.UTF8, cancellationToken)
                .ConfigureAwait(false);

            if (report.Status == ReconciliationStatus.Verified && report.Certificate is not null)
            {
                certPath = Path.Combine(options.OutputDirectory, "reconciliation-certificate.json");
                await File.WriteAllTextAsync(certPath, RecoveryJsonSerializer.Serialize(report.Certificate), Encoding.UTF8, cancellationToken)
                    .ConfigureAwait(false);
            }

            var output = new CliReconcileOutput(
                Status: report.Status.ToString(),
                ReportId: report.ReportId,
                BackupId: report.BackupId,
                CandidateDigest: report.CandidateDigest,
                ReconciliationStatus: report.Status,
                ManifestIntegrityValid: report.ManifestIntegrityValid,
                ArtifactChecksumsValid: artifactChecksumsValid,
                EligibleForActivation: report.EligibleForActivation,
                ReportJsonPath: reportJsonPath,
                ReportMarkdownPath: reportMdPath,
                CertificatePath: certPath,
                TenantsChecked: report.Tenants.Count,
                ReceiptsChecked: report.ReceiptOutcomes.Count,
                VersionsChecked: report.VersionOutcomes.Count,
                BlockingReasons: report.BlockingReasons.Select(CliRecoveryRedactor.RedactOperatorText).ToList());

            await stdout.WriteLineAsync(RecoveryJsonSerializer.Serialize(output)).ConfigureAwait(false);
            return report.Status == ReconciliationStatus.Verified ? ExitSuccess : ExitIneligibleOrBlocked;
        }
        catch (Exception ex)
        {
            return await WriteFailClosedErrorAsync(stdout, stderr, options.EmitJson, "K.Recovery.ReconcileFailed", ex.Message, ExitError)
                .ConfigureAwait(false);
        }
    }

    public static async Task<int> ExecuteActivateAsync(
        ActivateCommandOptions options,
        TextWriter stdout,
        TextWriter stderr,
        IKernelRecoveryActivationService? activationServiceOverride = null,
        Func<long, CancellationToken, Task<WriteAuthorityStatus>>? alignmentCheckOverride = null,
        IClock? clock = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (!File.Exists(options.CertificatePath))
            {
                return await WriteFailClosedErrorAsync(stdout, stderr, options.EmitJson, RecoveryErrors.InvalidCertificate.Code, "Reconciliation certificate file was not found.", ExitIneligibleOrBlocked)
                    .ConfigureAwait(false);
            }

            var certJson = await File.ReadAllTextAsync(options.CertificatePath, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
            var certificate = RecoveryJsonSerializer.DeserializeCertificate(certJson);
            if (certificate is null)
            {
                return await WriteFailClosedErrorAsync(stdout, stderr, options.EmitJson, RecoveryErrors.InvalidCertificate.Code, "Reconciliation certificate JSON could not be parsed.", ExitIneligibleOrBlocked)
                    .ConfigureAwait(false);
            }

            var scopeTenants = ParseTenantIds(options.TenantIds);
            var authTenants = options.AuthorizedTenantIds.Count > 0
                ? ParseTenantIds(options.AuthorizedTenantIds)
                : scopeTenants;
            var caps = options.Capabilities.Count > 0
                ? options.Capabilities
                : [RecoveryCapabilities.ActivateRecovery];

            var scope = new RecoveryScope(scopeTenants);
            var caller = new RecoveryCallerContext(
                Actor.Person(options.ActorId),
                new HashSet<string>(caps, StringComparer.Ordinal),
                new HashSet<TenantId>(authTenants));

            var authorizer = new CliRecoveryScopeAuthorizer();
            if (authorizer.Authorize(caller, scope, RecoveryCapabilities.ActivateRecovery) is { } denial)
            {
                return await WriteFailClosedErrorAsync(stdout, stderr, options.EmitJson, denial.Code, denial.Message, ExitUnauthorized)
                    .ConfigureAwait(false);
            }

            IKernelRecoveryActivationService service;
            Func<long, CancellationToken, Task<WriteAuthorityStatus>> alignmentCheck;
            if (activationServiceOverride is not null)
            {
                service = activationServiceOverride;
                alignmentCheck = alignmentCheckOverride
                    ?? ((epoch, _) => Task.FromResult(new WriteAuthorityStatus(true, epoch, epoch, $"Write authority aligned at recovery epoch {epoch}.")));
            }
            else
            {
                var connStr = ResolveConnectionString(options.ConnectionString);
                var signer = new CliRecoverySigner(CliRecoverySigner.ResolveSigningKey(options.SigningKey));
                var cliService = new CliRecoveryActivationService(connStr, authorizer, signer, clock ?? SystemClock.Instance);
                service = cliService;
                alignmentCheck = alignmentCheckOverride ?? cliService.VerifyWriteAuthorityAlignmentAsync;
            }

            var request = new RecoveryActivationRequest(
                scope,
                certificate.BackupId,
                certificate.CandidateDigest,
                certificate,
                options.ReasonForChange);

            var result = await service.ActivateAsync(caller, request, cancellationToken).ConfigureAwait(false);
            if (!result.IsSuccess || result.Value is null)
            {
                var code = result.Error?.Code ?? RecoveryErrors.InvalidCertificate.Code;
                var msg = result.Error?.Message ?? "Recovery activation failed.";
                var exit = result.Error == RecoveryErrors.UnauthorizedScope ? ExitUnauthorized : ExitIneligibleOrBlocked;
                return await WriteFailClosedErrorAsync(stdout, stderr, options.EmitJson, code, msg, exit).ConfigureAwait(false);
            }

            var outcome = result.Value;
            var authority = await alignmentCheck(outcome.ActiveEpoch, cancellationToken).ConfigureAwait(false);

            var output = new CliActivateOutput(
                Status: authority.IsAligned ? "Activated" : "FencingMisaligned",
                PreviousEpoch: outcome.PreviousEpoch,
                ActiveEpoch: outcome.ActiveEpoch,
                BackupId: outcome.BackupId,
                CertificateId: outcome.CertificateId,
                ActivatedAtUtc: outcome.ActivatedAtUtc,
                WriteAuthority: authority,
                FencingAuditSequences: outcome.FencingAuditSequences);

            var payload = RecoveryJsonSerializer.Serialize(output);
            if (!string.IsNullOrWhiteSpace(options.OutputFile))
            {
                var dir = Path.GetDirectoryName(Path.GetFullPath(options.OutputFile));
                if (!string.IsNullOrWhiteSpace(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                await File.WriteAllTextAsync(options.OutputFile, payload, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
            }

            await stdout.WriteLineAsync(payload).ConfigureAwait(false);
            return authority.IsAligned ? ExitSuccess : ExitIneligibleOrBlocked;
        }
        catch (Exception ex)
        {
            return await WriteFailClosedErrorAsync(stdout, stderr, options.EmitJson, "K.Recovery.ActivateFailed", ex.Message, ExitError)
                .ConfigureAwait(false);
        }
    }

    private static async Task<int> WriteFailClosedErrorAsync(
        TextWriter stdout,
        TextWriter stderr,
        bool emitJson,
        string code,
        string message,
        int exitCode)
    {
        var payload = new CliRecoveryErrorOutput("Failed", code, CliRecoveryRedactor.RedactOperatorText(message), exitCode);
        var serialized = RecoveryJsonSerializer.Serialize(payload);
        await (emitJson ? stdout : stderr).WriteLineAsync(serialized).ConfigureAwait(false);
        return exitCode;
    }

    private static string ResolveConnectionString(string? explicitConnection)
    {
        if (!string.IsNullOrWhiteSpace(explicitConnection))
        {
            return DatabaseResetService.ParsePostgresConnectionString("Recovery", explicitConnection).ConnectionString;
        }

        return DatabaseResetService.ResolvePostgresConnectionString();
    }

    private static List<TenantId> ParseTenantIds(IReadOnlyList<string> rawIds)
    {
        var parsed = new List<TenantId>(rawIds.Count);
        foreach (var raw in rawIds)
        {
            if (!Guid.TryParse(raw, out var guid) || guid == Guid.Empty)
            {
                throw new InvalidOperationException($"Invalid tenant UUID: '{raw}'.");
            }

            parsed.Add(new TenantId(guid));
        }

        return parsed;
    }
}
