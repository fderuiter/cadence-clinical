using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Cli.Services.Exports;
using Cadence.Cli.Services.Recovery;
using Cadence.Core.Domain.Audit;
using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Recovery;
using Cadence.Core.GxP.Signatures;
using Cadence.Database;
using Cadence.Database.Tenancy;
using Cadence.Kernel;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Exports;
using Cadence.Kernel.Persistence;
using Cadence.Kernel.Persistence.Background;
using Cadence.Kernel.Persistence.Recovery;
using Cadence.Kernel.Recovery;
using Cadence.Kernel.Time;
using Cadence.Products.Allocate.Persistence;
using Cadence.Security.Exports;
using Cadence.TestSupport.Database;

using FluentAssertions;

using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Xunit;

using static Cadence.IntegrationTests.Kernel.MultiSchemaRecoveryTestHelpers;

namespace Cadence.IntegrationTests.Kernel;

/// <summary>
/// Live PostgreSQL 18 qualification suite for Unified Write-Authority Transaction Port and Self-Registered
/// Multi-Schema Recovery Reconciliation (<c>CORE-NFR-704</c> 3/3 assertions, <c>CORE-NFR-710</c> 5/5 assertions).
/// Exercises real PostgreSQL 18 <c>KF001</c> multi-schema fencing triggers across <c>core</c> and all 8 product
/// schemas, HTTP 409 <see cref="WriteAuthorityFencedExceptionHandler"/>, zero-RPO isolated candidate reconciliation
/// via both Host (<see cref="KernelBackupCaptureService"/> / <see cref="KernelRecoveryReconciler"/>) and CLI
/// (<see cref="CliBackupCaptureService"/> / <see cref="CliRecoveryReconcilerService"/>), Part 11 / ALCOA+
/// create-amend-esign-export-restore reconstruction with deterministic one-byte tamper detection, and
/// <c>Allocate</c> blinding isolation preservation.
/// </summary>
[Trait("Category", "Integration")]
public sealed class MultiSchemaRecoveryQualificationPostgresTests(KernelPostgresFixture fixture)
    : IClassFixture<KernelPostgresFixture>
{
    private const string Reason = "Multi-schema write-authority and recovery qualification";
    private static readonly byte[] TestSignatureKey = Encoding.UTF8.GetBytes("cadence-test-esig-key-32-bytes!!");
    private static readonly IReadOnlyDictionary<string, byte[]> TestSignatureKeys =
        new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["v1"] = TestSignatureKey };

    [Fact(DisplayName = "MultiSchema_WriteAuthorityFencing_BlocksStaleWritersAcrossAllGovernedTables_AndMapsToHttp409")]
    public async Task MultiSchemaWriteAuthorityFencingBlocksStaleWritersAcrossAllGovernedTablesAndMapsToHttp409()
    {
        fixture.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;

        var tenant = await SeedTenantAsync(ct);
        string adminCs = fixture.AdminConnectionString!;
        string appRole = new NpgsqlConnectionStringBuilder(fixture.ConnectionString!).Username!;
        await ProvisionGovernedSchemasAsync(adminCs, appRole, ct);

        // Idempotency check: re-running EnsureInstalledAsync succeeds cleanly without error.
        await MultiSchemaRecoveryFencingSql.EnsureInstalledAsync(adminCs, cancellationToken: ct);

        // Advance write authority epoch via RecoveryActivation (or direct epoch row) so current epoch becomes stale.
        long priorEpoch = await ReadActiveEpochAsync(fixture.ConnectionString!, ct);
        long activeEpoch = priorEpoch + 1;
        await using (var adminConn = new NpgsqlConnection(adminCs))
        {
            await adminConn.OpenAsync(ct);
            await using var ins = new NpgsqlCommand(
                """
                INSERT INTO kernel.recovery_epochs
                    (epoch_number, backup_id, certificate_id, candidate_digest, activated_by, activated_at, reason_for_change)
                VALUES
                    (@epoch, @backupId, @certId, @digest, @actor, NOW(), @reason)
                """,
                adminConn);
            ins.Parameters.AddWithValue("epoch", activeEpoch);
            ins.Parameters.AddWithValue("backupId", Guid.CreateVersion7());
            ins.Parameters.AddWithValue("certId", Guid.CreateVersion7());
            ins.Parameters.AddWithValue("digest", ComputeExportDigest("epoch-promotion"));
            ins.Parameters.AddWithValue("actor", KernelPostgresFixture.ActorId);
            ins.Parameters.AddWithValue("reason", Reason);
            await ins.ExecuteNonQueryAsync(ct);
        }

        // Keep fixture guard aligned after test completes so other tests in the class are unaffected.
        fixture.WriteAuthorityGuard.SetHostEpoch(activeEpoch);

        long staleEpoch = activeEpoch - 1;

        // 1. Verify direct SQL INSERT with stale writer epoch fails with KF001 on every governed table:
        //    core.audit_log_entries, core.consumed_signature_tokens, core.electronic_signature_receipts,
        //    and <schema>.audit_log_entries for all 8 product schemas.
        await using (var staleConn = new NpgsqlConnection(fixture.ConnectionString!))
        {
            await staleConn.OpenAsync(ct);

            foreach (string schema in new[] { "core" }.Concat(AllProductSchemas))
            {
                await using var tx = await staleConn.BeginTransactionAsync(ct);
                await SetLocalAsync(staleConn, tx, RecoveryEpochSql.WriterEpochSetting, staleEpoch.ToString(), ct);
                Func<Task> staleAuditInsert = () => InsertAuditEntryAsync(
                    staleConn,
                    tx,
                    schema,
                    tenant.Value,
                    "ClinicalRecord",
                    "rec-1",
                    "CREATE",
                    fixture.Clock.UtcNow.UtcDateTime,
                    KernelPostgresFixture.ActorId,
                    Reason,
                    1,
                    """{"val":"stale"}""",
                    string.Empty,
                    ct);

                var ex = await staleAuditInsert.Should().ThrowAsync<PostgresException>(
                    $"schema '{schema}.audit_log_entries' must reject stale writer epoch {staleEpoch}");
                ex.Which.SqlState.Should().Be("KF001");
                await tx.RollbackAsync(ct);
            }

            // core.consumed_signature_tokens
            await using (var tx = await staleConn.BeginTransactionAsync(ct))
            {
                await SetLocalAsync(staleConn, tx, RecoveryEpochSql.WriterEpochSetting, staleEpoch.ToString(), ct);
                await using var cmd = new NpgsqlCommand(
                    """
                    INSERT INTO "core"."consumed_signature_tokens"
                        ("TokenId", "UserId", "TenantId", "ConsumedAtUtc", "ExpiresAtUtc")
                    VALUES ('stale-tok', 'u1', @t, NOW(), NOW() + interval '5 minutes')
                    """,
                    staleConn,
                    tx);
                cmd.Parameters.AddWithValue("t", tenant.Value);
                var ex = await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync(ct));
                ex.SqlState.Should().Be("KF001");
                await tx.RollbackAsync(ct);
            }

            // core.electronic_signature_receipts
            await using (var tx = await staleConn.BeginTransactionAsync(ct))
            {
                await SetLocalAsync(staleConn, tx, RecoveryEpochSql.WriterEpochSetting, staleEpoch.ToString(), ct);
                await using var cmd = new NpgsqlCommand(
                    """
                    INSERT INTO "core"."electronic_signature_receipts"
                        ("SignatureId", "tenant_id", "SignerId", "SignerDisplayName", "Intent",
                         "TargetEntity", "TargetEntityKey", "TargetRevision", "RecordDigest",
                         "ReasonForChange", "SignatureTokenId", "KeyId", "SignatureHash", "SignedAtUtc")
                    VALUES
                        (@id, @t, 'u1', 'Dr. Stale', 'APPROVE', 'FolioCrf', 'crf-1', 1, 'abc',
                         'stale', NULL, 'v1', 'deadbeef', NOW())
                    """,
                    staleConn,
                    tx);
                cmd.Parameters.AddWithValue("id", Guid.CreateVersion7());
                cmd.Parameters.AddWithValue("t", tenant.Value);
                var ex = await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync(ct));
                ex.SqlState.Should().Be("KF001");
                await tx.RollbackAsync(ct);
            }
        }

        // 2. Verify GxPProductWriteTransaction invokes IKernelWriteAuthorityGuard.EnforceOnTransactionAsync
        //    and throws WriteAuthorityFencedException when the writer epoch is stale (zero persisted rows).
        var staleGuard = new KernelWriteAuthorityGuard(new KernelConnectionString(fixture.ConnectionString!));
        staleGuard.SetHostEpoch(staleEpoch);
        var productOpts = new DbContextOptionsBuilder<TestProductAuditDbContext>()
            .UseNpgsql(fixture.ConnectionString!)
            .UseCadenceWriteAuthorityGuard(staleGuard)
            .Options;

        await using var productDb = new TestProductAuditDbContext(productOpts, "folio");
        Func<Task> fencedWrite = () => GxPProductWriteTransaction.PersistAuditedChangesAsync(
            productDb,
            _ =>
            {
                DateTime ts = AuditLogEntry.NormalizeTimestamp(fixture.Clock.UtcNow.UtcDateTime);
                var entry = new AuditLogEntry
                {
                    Id = Guid.CreateVersion7(),
                    EntityName = "FolioCrf",
                    EntityId = "crf-fenced",
                    Action = "CREATE",
                    Timestamp = ts,
                    UserId = KernelPostgresFixture.ActorId,
                    ReasonForChange = Reason,
                    VersionIndex = 1,
                    ChangesJson = """{"status":"fenced"}""",
                    PredecessorHash = string.Empty,
                    BlockHash = AuditLogEntry.ComputeBlockHash(
                        "FolioCrf", "crf-fenced", "CREATE", ts, KernelPostgresFixture.ActorId, 1, """{"status":"fenced"}""", string.Empty),
                };
                productDb.AuditLogEntries.Add(entry);
                productDb.Entry(entry).Property("tenant_id").CurrentValue = tenant.Value;
                return Task.FromResult(entry.Id);
            },
            cancellationToken: ct);

        var fencedEx = await fencedWrite.Should().ThrowAsync<WriteAuthorityFencedException>();
        fencedEx.Which.HostEpoch.Should().Be(staleEpoch);

        // 3. Verify WriteAuthorityFencedExceptionHandler maps to HTTP 409 Conflict with zero schema leaks.
        var httpContext = new DefaultHttpContext();
        httpContext.Response.Body = new MemoryStream();
        var handler = new WriteAuthorityFencedExceptionHandler();
        bool handled = await handler.TryHandleAsync(httpContext, fencedEx.Which, ct);
        handled.Should().BeTrue();
        httpContext.Response.StatusCode.Should().Be(StatusCodes.Status409Conflict);

        httpContext.Response.Body.Position = 0;
        string body = await new StreamReader(httpContext.Response.Body).ReadToEndAsync(ct);
        body.Should().Contain("K.Recovery.WriteAuthorityFenced");
        body.Should().NotContain("folio");
        body.Should().NotContain("audit_log_entries");
        body.Should().NotContain("kernel.recovery_epochs");
    }

    [Fact(DisplayName = "MultiSchema_ZeroRpoFaultInjectionAndCandidateRestore_ReconcilesAllSchemasViaHostAndCli_AndBlocksTamperOrMissingSchema")]
    public async Task MultiSchemaZeroRpoCandidateRestoreReconcilesAllSchemasViaHostAndCliAndBlocksTamperOrMissingSchema()
    {
        fixture.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;

        var tenant = await SeedTenantAsync(ct);
        string adminCs = fixture.AdminConnectionString!;
        string appRole = new NpgsqlConnectionStringBuilder(fixture.ConnectionString!).Username!;
        await ProvisionGovernedSchemasAsync(adminCs, appRole, ct);

        // Read current active epoch for valid writes.
        long activeEpoch = await ReadActiveEpochAsync(fixture.ConnectionString!, ct);
        fixture.WriteAuthorityGuard.SetHostEpoch(activeEpoch);
        var activeGuard = new KernelWriteAuthorityGuard(new KernelConnectionString(fixture.ConnectionString!));
        activeGuard.SetHostEpoch(activeEpoch);

        // 1. Write acknowledged clinical data across kernel + core + folio + atlas.
        var orgId = OrganizationId.New();
        var reg = await fixture.Sender.SendAsync(
            new RegisterOrganization(
                tenant,
                orgId,
                "Multi-Schema Sponsor",
                $"MS{Guid.NewGuid().ToString("N")[..4].ToUpperInvariant()}",
                OrganizationKind.Sponsor,
                $"ms-ack-{Guid.NewGuid():N}",
                Reason),
            cancellationToken: ct);
        reg.IsSuccess.Should().BeTrue(reg.Error?.Message);
        await fixture.AuditChainSealer.SealAsync(tenant, ct);

        await using (var conn = new NpgsqlConnection(fixture.ConnectionString!))
        {
            await conn.OpenAsync(ct);
            await using var tx = await conn.BeginTransactionAsync(ct);
            await activeGuard.EnforceOnTransactionAsync(conn, tx, ct);

            await InsertAuditEntryAsync(
                conn, tx, "core", tenant.Value, "TenantPolicy", "pol-1", "CREATE",
                fixture.Clock.UtcNow.UtcDateTime, KernelPostgresFixture.ActorId, Reason, 1, """{"rpo":0}""", string.Empty, ct);
            await InsertAuditEntryAsync(
                conn, tx, "folio", tenant.Value, "FolioCrf", "crf-100", "CREATE",
                fixture.Clock.UtcNow.UtcDateTime, KernelPostgresFixture.ActorId, Reason, 1, """{"bp":"120/80"}""", string.Empty, ct);
            await InsertAuditEntryAsync(
                conn, tx, "atlas", tenant.Value, "AtlasStudy", "study-100", "CREATE",
                fixture.Clock.UtcNow.UtcDateTime, KernelPostgresFixture.ActorId, Reason, 1, """{"phase":"III"}""", string.Empty, ct);

            await tx.CommitAsync(ct);
        }

        // 2. Provision isolated throwaway candidate PostgreSQL 18 database.
        string candidateDbName = $"cadence_ms_cand_{Guid.NewGuid():N}";
        string candidateRole = $"{candidateDbName}_app";
        string candidatePassword = Guid.NewGuid().ToString("N");
        string serverAdminConn = new NpgsqlConnectionStringBuilder(adminCs) { Database = "postgres" }.ConnectionString;
        string candidateAdminConn = new NpgsqlConnectionStringBuilder(adminCs) { Database = candidateDbName }.ConnectionString;
        string candidateAppConn = new NpgsqlConnectionStringBuilder(adminCs)
        {
            Database = candidateDbName,
            Username = candidateRole,
            Password = candidatePassword,
        }.ConnectionString;

        await PostgresTestServer.ExecuteAdminDdlAsync(serverAdminConn, $"CREATE DATABASE \"{candidateDbName}\"", ct);
        await PostgresTestServer.ExecuteAdminDdlAsync(
            serverAdminConn,
            $"CREATE ROLE \"{candidateRole}\" LOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE PASSWORD '{candidatePassword}'",
            ct);

        try
        {
            await KernelDatabase.MigrateAsync(candidateAdminConn, ct);
            await PostgresTestServer.ExecuteAdminDdlAsync(candidateAdminConn, KernelDatabase.GrantAppRoleSql(candidateRole), ct);
            await ProvisionGovernedSchemasAsync(candidateAdminConn, candidateRole, ct);

            var scope = new RecoveryScope([tenant]);
            var caller = AuthorizedCaller(
                tenant,
                canAccessBlindedScope: false,
                RecoveryCapabilities.CaptureBackup,
                RecoveryCapabilities.ReconcileCandidate,
                RecoveryCapabilities.ActivateRecovery);

            string[] governedSchemas = ["core", "folio", "atlas"];
            var signingKey = Encoding.UTF8.GetBytes("cadence-ms-recovery-signing-key-32b!!");
            var cliSigner = new CliRecoverySigner(signingKey);
            var cliAuthorizer = new CliRecoveryScopeAuthorizer();

            // 3. Capture consistent PG18 snapshot via CLI (multi-schema) and export to isolated candidate DB.
            var cliCapture = new CliBackupCaptureService(
                fixture.ConnectionString!,
                cliAuthorizer,
                cliSigner,
                fixture.Clock,
                governedSchemas);

            var captureResult = await cliCapture.CaptureAsync(
                caller,
                new BackupCaptureRequest(scope, Reason),
                artifactExporter: async (snapshotId, token) =>
                {
                    await CopyMultiSchemaSnapshotAsync(adminCs, candidateAdminConn, snapshotId, tenant, governedSchemas, token);
                    string sha = ComputeExportDigest($"snapshot:{snapshotId}");
                    return
                    [
                        new BackupArtifactDigest("logical/clinical_records.snap", sha, 1024, "clinical_records"),
                        new BackupArtifactDigest("logical/audit_entries.snap", sha, 512, "audit_entries"),
                        new BackupArtifactDigest("logical/audit_chain_heads.snap", sha, 128, "audit_chain_heads"),
                        new BackupArtifactDigest("logical/audit_chain_seals.snap", sha, 128, "audit_chain_seals"),
                        new BackupArtifactDigest("logical/idempotency_records.snap", sha, 256, "idempotency_records"),
                    ];
                },
                cancellationToken: ct);

            captureResult.IsSuccess.Should().BeTrue(captureResult.Error?.Message);
            BackupManifest manifest = captureResult.Value!;
            manifest.SchemaWatermarks.Should().NotBeNull();
            manifest.SchemaWatermarks!.Select(w => w.SchemaName).Should().Contain(["core", "folio", "atlas"]);
            manifest.SignatureWatermarks.Should().NotBeNull();

            // 4. Reconcile isolated candidate DB via CLI reconciler -> Verified across all schemas.
            string candidateDigest = CliRecoveryReconcilerService.ComputeCandidateDigest(manifest, candidateAppConn);
            var cliReconciler = new CliRecoveryReconcilerService(
                candidateAppConn,
                cliAuthorizer,
                cliSigner,
                fixture.Clock,
                governedSchemas,
                TestSignatureKeys);
            var cliReportRes = await cliReconciler.ReconcileAsync(caller, manifest, candidateDigest, requireAllChainsSealed: true, ct);
            cliReportRes.IsSuccess.Should().BeTrue(cliReportRes.Error?.Message);
            cliReportRes.Value!.Status.Should().Be(ReconciliationStatus.Verified);
            cliReportRes.Value.SchemaSummaries.Should().NotBeNull();
            cliReportRes.Value.SchemaSummaries!.Select(s => s.SchemaName).Should().Contain(["atlas", "core", "core.signatures", "folio"]);
            cliReportRes.Value.SchemaSummaries.Should().OnlyContain(s => s.AuditChainIntact && s.DiscrepancyCount == 0);

            // 5. Reconcile isolated candidate DB via Host KernelRecoveryReconciler with self-registered participants -> Verified.
            await using var hostSp = BuildHostRecoveryProvider(candidateAppConn, signingKey, governedSchemas);
            var hostReconciler = hostSp.GetRequiredService<IKernelRecoveryReconciler>();
            var hostReportRes = await hostReconciler.ReconcileAsync(caller, manifest, candidateDigest, requireAllChainsSealed: true, ct);
            hostReportRes.IsSuccess.Should().BeTrue(hostReportRes.Error?.Message);
            hostReportRes.Value!.Status.Should().Be(
                ReconciliationStatus.Verified,
                string.Join("; ", hostReportRes.Value.BlockingReasons));
            hostReportRes.Value.SchemaSummaries.Should().OnlyContain(s => s.AuditChainIntact && s.DiscrepancyCount == 0);

            // 6. Negative fail-closed test A: truncate folio.audit_log_entries -> Blocked.
            await using (var adminCand = new NpgsqlConnection(candidateAdminConn))
            {
                await adminCand.OpenAsync(ct);
                await ExecAsync(adminCand, """DELETE FROM "folio"."audit_log_entries" """, ct);
            }

            var truncatedRes = await cliReconciler.ReconcileAsync(caller, manifest, candidateDigest, requireAllChainsSealed: true, ct);
            truncatedRes.IsSuccess.Should().BeTrue();
            truncatedRes.Value!.Status.Should().Be(ReconciliationStatus.Blocked);
            truncatedRes.Value.EligibleForActivation.Should().BeFalse();

            // 7. Negative fail-closed test B: drop atlas.audit_log_entries -> Blocked (missing schema cannot silently pass).
            await using (var adminCand = new NpgsqlConnection(candidateAdminConn))
            {
                await adminCand.OpenAsync(ct);
                await ExecAsync(adminCand, """DROP TABLE "atlas"."audit_log_entries" """, ct);
            }

            var missingSchemaRes = await cliReconciler.ReconcileAsync(caller, manifest, candidateDigest, requireAllChainsSealed: true, ct);
            missingSchemaRes.IsSuccess.Should().BeTrue();
            missingSchemaRes.Value!.Status.Should().Be(ReconciliationStatus.Blocked);
            missingSchemaRes.Value.BlockingReasons.Should().Contain(r => r.Contains("atlas", StringComparison.Ordinal));
        }
        finally
        {
            await DropCandidateAsync(serverAdminConn, candidateAdminConn, candidateAppConn, candidateDbName, candidateRole, ct);
        }
    }

    [Fact(DisplayName = "Part11_AlcoaPlusRecordReconstruction_VerifiesCreateAmendEsignExportAndRestore_AndDetectsOneByteTamper")]
    public async Task Part11AlcoaPlusRecordReconstructionVerifiesCreateAmendEsignExportAndRestoreAndDetectsOneByteTamper()
    {
        fixture.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;

        var tenant = await SeedTenantAsync(ct);
        string adminCs = fixture.AdminConnectionString!;
        string appRole = new NpgsqlConnectionStringBuilder(fixture.ConnectionString!).Username!;
        await ProvisionGovernedSchemasAsync(adminCs, appRole, ct);

        long activeEpoch = await ReadActiveEpochAsync(fixture.ConnectionString!, ct);
        fixture.WriteAuthorityGuard.SetHostEpoch(activeEpoch);
        var activeGuard = new KernelWriteAuthorityGuard(new KernelConnectionString(fixture.ConnectionString!));
        activeGuard.SetHostEpoch(activeEpoch);

        // Seed kernel record & seal so kernel chain is valid too.
        var reg = await fixture.Sender.SendAsync(
            new RegisterOrganization(
                tenant,
                OrganizationId.New(),
                "ALCOA Clinical Site",
                $"AL{Guid.NewGuid().ToString("N")[..4].ToUpperInvariant()}",
                OrganizationKind.Sponsor,
                $"alcoa-ack-{Guid.NewGuid():N}",
                Reason),
            cancellationToken: ct);
        reg.IsSuccess.Should().BeTrue(reg.Error?.Message);
        await fixture.AuditChainSealer.SealAsync(tenant, ct);

        // 1. Full ALCOA+ lifecycle in folio + core.signatures: Create -> Amend -> E-Sign -> Export.
        string entityName = "FolioVitalSigns";
        string entityId = $"vs-{Guid.NewGuid():N}";
        DateTimeOffset t0 = fixture.Clock.UtcNow;
        string recordDigest = ComputeExportDigest($"{entityName}|{entityId}|systolic=122|diastolic=78");

        Guid signatureId;
        string tokenId;
        AuditLogEntry createEntry;
        AuditLogEntry amendEntry;
        AuditLogEntry esignEntry;

        await using (var conn = new NpgsqlConnection(fixture.ConnectionString!))
        {
            await conn.OpenAsync(ct);
            await using var tx = await conn.BeginTransactionAsync(ct);
            await activeGuard.EnforceOnTransactionAsync(conn, tx, ct);

            createEntry = await InsertAuditEntryAsync(
                conn, tx, "folio", tenant.Value, entityName, entityId, "CREATE",
                t0.UtcDateTime, KernelPostgresFixture.ActorId, "Initial subject vital signs capture",
                1, """{"systolic":120,"diastolic":80}""", string.Empty, ct);

            amendEntry = await InsertAuditEntryAsync(
                conn, tx, "folio", tenant.Value, entityName, entityId, "UPDATE",
                t0.AddSeconds(10).UtcDateTime, KernelPostgresFixture.ActorId, "Corrected cuff reading per source chart",
                2, """{"before":{"systolic":120,"diastolic":80},"after":{"systolic":122,"diastolic":78}}""",
                createEntry.BlockHash, ct);

            (signatureId, tokenId, _) = await InsertSignatureReceiptAndTokenAsync(
                conn, tx, tenant.Value, KernelPostgresFixture.ActorId, "Dr. Principal Investigator",
                "SIGN_CRF", entityName, entityId, 2, recordDigest,
                "PI review and Part 11 sign-off", t0.AddSeconds(20), "v1", TestSignatureKey, ct);

            esignEntry = await InsertAuditEntryAsync(
                conn, tx, "folio", tenant.Value, entityName, entityId, "ESIGN",
                t0.AddSeconds(20).UtcDateTime, KernelPostgresFixture.ActorId, "PI review and Part 11 sign-off",
                3, JsonSerializer.Serialize(new { signatureId, tokenId, recordDigest }),
                amendEntry.BlockHash, ct);

            await tx.CommitAsync(ct);
        }

        // Real asymmetric ECDSA-P256-SHA256 protected export payload & ZIP archive (CORE-NFR-710)
        using var exportKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        string exportPrivPem = exportKey.ExportPkcs8PrivateKeyPem();
        string exportPubPem = exportKey.ExportSubjectPublicKeyInfoPem();
        var exportSigner = new AsymmetricProtectedExportSigner(exportPrivPem, "pg-qual-export-key-1");
        string exportBundle = JsonSerializer.Serialize(new
        {
            entityName,
            entityId,
            createHash = createEntry.BlockHash,
            amendHash = amendEntry.BlockHash,
            esignHash = esignEntry.BlockHash,
            signatureId,
            tokenId,
            recordDigest,
        });
        byte[] exportBundleBytes = Encoding.UTF8.GetBytes(exportBundle);
        string exportBundleSha = Convert.ToHexStringLower(SHA256.HashData(exportBundleBytes));
        var exportMetadata = new ProtectedExportMetadata(
            PayloadSha256: exportBundleSha,
            ContentType: "application/json",
            SubjectRef: $"tenant:{tenant.Value:D}",
            GeneratedAtUtc: t0.AddSeconds(30),
            ValidAtUtc: t0.AddSeconds(30),
            KnownAtUtc: t0.AddSeconds(30),
            Disclosure: "complete",
            HiddenMoreExist: false);
        ProtectedExportSignatureEnvelope exportEnvelope = exportSigner.Sign(exportMetadata);

        byte[] exportZipBytes;
        using (var zipMs = new MemoryStream())
        {
            byte[] manifestBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
            {
                format = "study_archive",
                files = new[] { new { path = "casebook.json", sha256 = exportBundleSha, byte_length = exportBundleBytes.Length } },
            }));
            string manifestSha = Convert.ToHexStringLower(SHA256.HashData(manifestBytes));
            ProtectedExportSignatureEnvelope zipEnvelope = exportSigner.Sign(
                exportMetadata with { PayloadSha256 = manifestSha, ContentType = "application/zip" });
            using (var zip = new ZipArchive(zipMs, ZipArchiveMode.Create, leaveOpen: true))
            {
                await using (var s = await zip.CreateEntry("casebook.json", CompressionLevel.Optimal).OpenAsync(ct))
                {
                    await s.WriteAsync(exportBundleBytes, ct);
                }

                await using (var s = await zip.CreateEntry(ProtectedExportCrypto.ManifestEntryName, CompressionLevel.Optimal).OpenAsync(ct))
                {
                    await s.WriteAsync(manifestBytes, ct);
                }

                await using (var s = await zip.CreateEntry(ProtectedExportCrypto.ManifestSignatureEntryName, CompressionLevel.Optimal).OpenAsync(ct))
                {
                    await s.WriteAsync(ProtectedExportCrypto.SerializeEnvelopeUtf8(zipEnvelope), ct);
                }
            }

            exportZipBytes = zipMs.ToArray();
        }

        // 2. Clone into isolated candidate DB and reconcile via both Host and CLI.
        string candidateDbName = $"cadence_p11_cand_{Guid.NewGuid():N}";
        string candidateRole = $"{candidateDbName}_app";
        string candidatePassword = Guid.NewGuid().ToString("N");
        string serverAdminConn = new NpgsqlConnectionStringBuilder(adminCs) { Database = "postgres" }.ConnectionString;
        string candidateAdminConn = new NpgsqlConnectionStringBuilder(adminCs) { Database = candidateDbName }.ConnectionString;
        string candidateAppConn = new NpgsqlConnectionStringBuilder(adminCs)
        {
            Database = candidateDbName,
            Username = candidateRole,
            Password = candidatePassword,
        }.ConnectionString;

        await PostgresTestServer.ExecuteAdminDdlAsync(serverAdminConn, $"CREATE DATABASE \"{candidateDbName}\"", ct);
        await PostgresTestServer.ExecuteAdminDdlAsync(
            serverAdminConn,
            $"CREATE ROLE \"{candidateRole}\" LOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE PASSWORD '{candidatePassword}'",
            ct);

        try
        {
            await KernelDatabase.MigrateAsync(candidateAdminConn, ct);
            await PostgresTestServer.ExecuteAdminDdlAsync(candidateAdminConn, KernelDatabase.GrantAppRoleSql(candidateRole), ct);
            await ProvisionGovernedSchemasAsync(candidateAdminConn, candidateRole, ct);

            string[] governedSchemas = ["core", "folio"];
            var scope = new RecoveryScope([tenant]);
            var caller = AuthorizedCaller(tenant, false, RecoveryCapabilities.CaptureBackup, RecoveryCapabilities.ReconcileCandidate);
            var signingKey = Encoding.UTF8.GetBytes("cadence-p11-recovery-signing-key-32b!");
            var cliSigner = new CliRecoverySigner(signingKey);
            var cliAuthorizer = new CliRecoveryScopeAuthorizer();

            var cliCapture = new CliBackupCaptureService(fixture.ConnectionString!, cliAuthorizer, cliSigner, fixture.Clock, governedSchemas);
            var captureRes = await cliCapture.CaptureAsync(
                caller,
                new BackupCaptureRequest(scope, Reason),
                artifactExporter: async (snapshotId, token) =>
                {
                    await CopyMultiSchemaSnapshotAsync(adminCs, candidateAdminConn, snapshotId, tenant, governedSchemas, token);
                    string sha = ComputeExportDigest($"snapshot:{snapshotId}");
                    return
                    [
                        new BackupArtifactDigest("logical/clinical_records.snap", sha, 1024, "clinical_records"),
                        new BackupArtifactDigest("logical/audit_entries.snap", sha, 512, "audit_entries"),
                        new BackupArtifactDigest("logical/audit_chain_heads.snap", sha, 128, "audit_chain_heads"),
                        new BackupArtifactDigest("logical/audit_chain_seals.snap", sha, 128, "audit_chain_seals"),
                        new BackupArtifactDigest("logical/idempotency_records.snap", sha, 256, "idempotency_records"),
                    ];
                },
                cancellationToken: ct);
            captureRes.IsSuccess.Should().BeTrue(captureRes.Error?.Message);
            BackupManifest manifest = captureRes.Value!;
            manifest.SignatureWatermarks!.Single().ReceiptCount.Should().Be(1);

            string candidateDigest = CliRecoveryReconcilerService.ComputeCandidateDigest(manifest, candidateAppConn);
            var cliReconciler = new CliRecoveryReconcilerService(
                candidateAppConn, cliAuthorizer, cliSigner, fixture.Clock, governedSchemas, TestSignatureKeys);

            // Clean candidate passes both CLI & Host reconciliation + real asymmetric export verification (detached & ZIP).
            (await cliReconciler.ReconcileAsync(caller, manifest, candidateDigest, true, ct))
                .Value!.Status.Should().Be(ReconciliationStatus.Verified);
            AsymmetricProtectedExportVerifier.Instance
                .VerifyDetached(exportBundleBytes, exportEnvelope, exportPubPem)
                .IsValid.Should().BeTrue();
            using (var cleanZipStream = new MemoryStream(exportZipBytes, writable: false))
            {
                AsymmetricProtectedExportVerifier.Instance
                    .VerifyZipArchive(cleanZipStream, exportPubPem)
                    .IsValid.Should().BeTrue();
            }

            await using var hostSp = BuildHostRecoveryProvider(candidateAppConn, signingKey, governedSchemas);
            var hostReconciler = hostSp.GetRequiredService<IKernelRecoveryReconciler>();
            var hostPart11 = await hostReconciler.ReconcileAsync(caller, manifest, candidateDigest, true, ct);
            hostPart11.Value!.Status.Should().Be(
                ReconciliationStatus.Verified,
                string.Join("; ", hostPart11.Value.BlockingReasons));

            // 3. Deterministic one-byte tamper proof A: flip 1 byte in real signed export payload and verify via both online & offline CLI verifiers.
            byte[] tamperedExportBytes = [.. exportBundleBytes];
            tamperedExportBytes[tamperedExportBytes.Length / 2] ^= 0x01;
            ExportIntegrityVerificationResult detachedTamper = AsymmetricProtectedExportVerifier.Instance
                .VerifyDetached(tamperedExportBytes, exportEnvelope, exportPubPem);
            detachedTamper.IsValid.Should().BeFalse();
            detachedTamper.FailureCode.Should().Be("payload_digest_mismatch");

            string tmpVerifyDir = Path.Combine(Path.GetTempPath(), $"cadence-pg-export-{Guid.NewGuid():N}");
            Directory.CreateDirectory(tmpVerifyDir);
            try
            {
                string pubKeyFile = Path.Combine(tmpVerifyDir, "export.pub.pem");
                string cleanZipFile = Path.Combine(tmpVerifyDir, "clean.zip");
                string tamperedPayloadFile = Path.Combine(tmpVerifyDir, "tampered.json");
                string sigFile = Path.Combine(tmpVerifyDir, "export.sig.json");
                await File.WriteAllTextAsync(pubKeyFile, exportPubPem, ct);
                await File.WriteAllBytesAsync(cleanZipFile, exportZipBytes, ct);
                await File.WriteAllBytesAsync(tamperedPayloadFile, tamperedExportBytes, ct);
                await File.WriteAllBytesAsync(sigFile, ProtectedExportCrypto.SerializeEnvelopeUtf8(exportEnvelope), ct);

                CliExportVerifier.VerifyFile(cleanZipFile, pubKeyFile).IsValid.Should().BeTrue();
                ExportIntegrityVerificationResult cliTamper = CliExportVerifier.VerifyFile(tamperedPayloadFile, pubKeyFile, metadataJsonPath: sigFile);
                cliTamper.IsValid.Should().BeFalse();
                cliTamper.FailureCode.Should().Be("payload_digest_mismatch");
            }
            finally
            {
                Directory.Delete(tmpVerifyDir, recursive: true);
            }

            // 4. Deterministic one-byte tamper proof B: flip 1 character in restored folio.audit_log_entries.ChangesJson.
            await using (var adminCand = new NpgsqlConnection(candidateAdminConn))
            {
                await adminCand.OpenAsync(ct);
                await ExecAsync(
                    adminCand,
                    $"""UPDATE "folio"."audit_log_entries" SET "ChangesJson" = replace("ChangesJson", '122', '123') WHERE "Id" = '{amendEntry.Id:D}'""",
                    ct);
            }

            var auditTamperCli = await cliReconciler.ReconcileAsync(caller, manifest, candidateDigest, true, ct);
            auditTamperCli.Value!.Status.Should().Be(ReconciliationStatus.Blocked);

            (await hostReconciler.ReconcileAsync(caller, manifest, candidateDigest, true, ct))
                .Value!.Status.Should().Be(ReconciliationStatus.Blocked);

            // Restore audit row so we can isolate signature receipt & token tamper proofs.
            await using (var adminCand = new NpgsqlConnection(candidateAdminConn))
            {
                await adminCand.OpenAsync(ct);
                await ExecAsync(
                    adminCand,
                    $"""UPDATE "folio"."audit_log_entries" SET "ChangesJson" = replace("ChangesJson", '123', '122') WHERE "Id" = '{amendEntry.Id:D}'""",
                    ct);

                // 5. Deterministic one-byte tamper proof C: flip 1 byte in restored core.electronic_signature_receipts.ReasonForChange.
                await ExecAsync(
                    adminCand,
                    $"""UPDATE "core"."electronic_signature_receipts" SET "ReasonForChange" = 'PI review and Part 11 sign-ofX' WHERE "SignatureId" = '{signatureId:D}'""",
                    ct);
            }

            (await cliReconciler.ReconcileAsync(caller, manifest, candidateDigest, true, ct))
                .Value!.Status.Should().Be(ReconciliationStatus.Blocked);

            // Restore receipt reason, then delete consumed token -> Blocked!
            await using (var adminCand = new NpgsqlConnection(candidateAdminConn))
            {
                await adminCand.OpenAsync(ct);
                await ExecAsync(
                    adminCand,
                    $"""UPDATE "core"."electronic_signature_receipts" SET "ReasonForChange" = 'PI review and Part 11 sign-off' WHERE "SignatureId" = '{signatureId:D}'""",
                    ct);
                await ExecAsync(
                    adminCand,
                    $"""DELETE FROM "core"."consumed_signature_tokens" WHERE "TokenId" = '{tokenId}'""",
                    ct);
            }

            var missingTokenRes = await cliReconciler.ReconcileAsync(caller, manifest, candidateDigest, true, ct);
            missingTokenRes.Value!.Status.Should().Be(ReconciliationStatus.Blocked);
            missingTokenRes.Value.BlockingReasons.Should().Contain(r => r.Contains("consumed single-use signature token", StringComparison.Ordinal));
        }
        finally
        {
            await DropCandidateAsync(serverAdminConn, candidateAdminConn, candidateAppConn, candidateDbName, candidateRole, ct);
        }
    }

    [Fact(DisplayName = "Allocate_BlindingIsolation_PreservesRestrictiveRlsAndImmutability_AndWithholdsBlindedDataFromNonBlindedCaller")]
    public async Task AllocateBlindingIsolationPreservesRestrictiveRlsAndImmutabilityAndWithholdsBlindedDataFromNonBlindedCaller()
    {
        fixture.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;

        string adminCs = fixture.AdminConnectionString!;
        string serverAdminConn = new NpgsqlConnectionStringBuilder(adminCs) { Database = "postgres" }.ConnectionString;
        string allocDbName = $"cadence_alloc_iso_{Guid.NewGuid():N}";
        string allocAdminConn = new NpgsqlConnectionStringBuilder(adminCs) { Database = allocDbName }.ConnectionString;
        string allocMemberRole = $"cadence_alloc_m_{Guid.NewGuid().ToString("N")[..10]}";
        string allocPassword = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        string allocMemberConn = new NpgsqlConnectionStringBuilder(adminCs)
        {
            Database = allocDbName,
            Username = allocMemberRole,
            Password = allocPassword,
        }.ConnectionString;

        await PostgresTestServer.ExecuteAdminDdlAsync(serverAdminConn, $"CREATE DATABASE \"{allocDbName}\"", ct);
        await PostgresTestServer.ExecuteAdminDdlAsync(
            serverAdminConn,
            $"CREATE ROLE \"{allocMemberRole}\" LOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE PASSWORD '{allocPassword}'",
            ct);

        try
        {
            await KernelDatabase.MigrateAsync(allocAdminConn, ct);
            var allocOpts = new DbContextOptionsBuilder<AllocateDbContext>()
                .UseNpgsql(allocAdminConn)
                .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
                .Options;
            await using (var allocDb = new AllocateDbContext(allocOpts))
            {
                await allocDb.Database.MigrateAsync(ct);
            }

            // Install KF001 fencing triggers alongside Allocate's existing blinding RLS & 23000 immutability triggers.
            await MultiSchemaRecoveryFencingSql.EnsureInstalledAsync(allocAdminConn, cancellationToken: ct);
            await using (var adminConn = new NpgsqlConnection(allocAdminConn))
            {
                await adminConn.OpenAsync(ct);
                await ExecAsync(adminConn, $"GRANT \"{AllocateBlindingIsolationSql.AllocateRoleName}\" TO \"{allocMemberRole}\"", ct);
                await ExecAsync(adminConn, $"GRANT CONNECT ON DATABASE \"{allocDbName}\" TO \"{allocMemberRole}\"", ct);

                // Verify RESTRICTIVE blinding policy and 23000 immutability trigger remain intact on allocate.
                await using var rlsCmd = new NpgsqlCommand(
                    """
                    SELECT COUNT(*) FROM pg_policies
                    WHERE schemaname = 'allocate'
                      AND policyname = 'allocate_blinding_role_barrier'
                      AND permissive = 'RESTRICTIVE'
                    """,
                    adminConn);
                Convert.ToInt32(await rlsCmd.ExecuteScalarAsync(ct)).Should().BeGreaterThan(0);

                await using var trigCmd = new NpgsqlCommand(
                    """
                    SELECT COUNT(*) FROM pg_trigger t
                    JOIN pg_class c ON c.oid = t.tgrelid
                    JOIN pg_namespace n ON n.oid = c.relnamespace
                    WHERE n.nspname = 'allocate' AND c.relname = 'audit_log_entries'
                      AND t.tgname = 'tr_audit_log_entries_write_authority_epoch'
                    """,
                    adminConn);
                Convert.ToInt32(await trigCmd.ExecuteScalarAsync(ct)).Should().Be(1);
            }

            // Insert a valid blinded audit entry under cadence_allocate_role with active epoch + blinding scope.
            var tenant = TenantId.New();
            long activeEpoch = await ReadActiveEpochAsync(allocAdminConn, ct);
            AuditLogEntry allocateAuditEntry;

            await using (var memberConn = new NpgsqlConnection(allocMemberConn))
            {
                await memberConn.OpenAsync(ct);
                await using var tx = await memberConn.BeginTransactionAsync(ct);
                await SetLocalAsync(memberConn, tx, "cadence.tenant_id", tenant.Value.ToString("D"), ct);
                await SetLocalAsync(memberConn, tx, "cadence.blinding_scope", "allocate", ct);
                await SetLocalAsync(memberConn, tx, RecoveryEpochSql.WriterEpochSetting, activeEpoch.ToString(), ct);

                allocateAuditEntry = await InsertAuditEntryAsync(
                    memberConn, tx, "allocate", tenant.Value, "RandomizationAllocation", "alloc-subj-01", "CREATE",
                    fixture.Clock.UtcNow.UtcDateTime, KernelPostgresFixture.ActorId, "Blinded randomization assignment",
                    1, """{"armCode":"ARM-B-SECRET"}""", string.Empty, ct);
                await tx.CommitAsync(ct);
            }

            // 1. Non-blinded caller must receive a withheld watermark (zero leaked count, hash, or arm payload).
            var nonBlindedCaller = AuthorizedCaller(tenant, canAccessBlindedScope: false, RecoveryCapabilities.CaptureBackup, RecoveryCapabilities.ReconcileCandidate);
            await using (var memberConn = new NpgsqlConnection(allocMemberConn))
            {
                await memberConn.OpenAsync(ct);
                await using var tx = await memberConn.BeginTransactionAsync(ct);
                var (watermarks, _) = await CliMultiSchemaRecoveryRunner.CaptureTenantAsync(
                    memberConn, tx, nonBlindedCaller, tenant, ["allocate"], ct);
                await tx.RollbackAsync(ct);

                var allocWm = watermarks.Single(w => w.SchemaName == "allocate");
                allocWm.BlindedScopeWithheld.Should().BeTrue();
                allocWm.EntryCount.Should().Be(0);
                allocWm.SchemaMerkleRootSha256.Should().Be(CliMultiSchemaRecoveryRunner.EmptyMerkleRoot);
            }

            // 2. Authorized blinded caller captures and reconciles allocate.audit_log_entries cleanly.
            var blindedCaller = AuthorizedCaller(tenant, canAccessBlindedScope: true, RecoveryCapabilities.CaptureBackup, RecoveryCapabilities.ReconcileCandidate);
            SchemaAuditWatermark blindedWatermark;
            await using (var memberConn = new NpgsqlConnection(allocMemberConn))
            {
                await memberConn.OpenAsync(ct);
                await using var tx = await memberConn.BeginTransactionAsync(ct);
                var (watermarks, _) = await CliMultiSchemaRecoveryRunner.CaptureTenantAsync(
                    memberConn, tx, blindedCaller, tenant, ["allocate"], ct);
                await tx.RollbackAsync(ct);

                blindedWatermark = watermarks.Single(w => w.SchemaName == "allocate");
                blindedWatermark.BlindedScopeWithheld.Should().BeFalse();
                blindedWatermark.EntryCount.Should().Be(1);
                blindedWatermark.SchemaMerkleRootSha256.Should().NotBe(CliMultiSchemaRecoveryRunner.EmptyMerkleRoot);
            }

            // 3. Reconciling that non-empty blinded watermark with a non-blinded caller fails closed with redacted message.
            await using (var memberConn = new NpgsqlConnection(allocMemberConn))
            {
                await memberConn.OpenAsync(ct);
                await using var tx = await memberConn.BeginTransactionAsync(ct);
                var expectedMap = new Dictionary<(TenantId, string), SchemaAuditWatermark>
                {
                    [(tenant, "allocate")] = blindedWatermark,
                };
                var verifiedRefs = new List<VerifiedSchemaAuditReference>();
                var blockers = new List<string>();
                var (summaries, _) = await CliMultiSchemaRecoveryRunner.ReconcileTenantAsync(
                    memberConn, tx, nonBlindedCaller, tenant, ["allocate"], expectedMap, null, verifiedRefs, blockers, TestSignatureKeys, ct);
                await tx.RollbackAsync(ct);

                summaries.Single(s => s.SchemaName == "allocate").AuditChainIntact.Should().BeFalse();
                blockers.Should().NotBeEmpty();
                string.Join(" ", blockers).Should().NotContain("ARM-B-SECRET");
            }

            // 4. Reconciling an acknowledged allocate receipt with empty verifiedAuditRefs (as produced by ReconcileTenantAsync)
            //    succeeds with redacted output for an authorized unblinded caller and fails closed for a non-blinded caller.
            var allocateReceipts = new List<ProductWriteReceipt>
            {
                new(tenant, "allocate", "RandomizationAllocation", "alloc-subj-01", 1, "CREATE", allocateAuditEntry.BlockHash),
            };
            await using (var memberConn = new NpgsqlConnection(allocMemberConn))
            {
                await memberConn.OpenAsync(ct);
                await using var tx = await memberConn.BeginTransactionAsync(ct);
                IReadOnlyList<ProductWriteReceiptReconciliationEntry> unblindedReceiptRes =
                    await CliMultiSchemaRecoveryRunner.ReconcileProductWriteReceiptsAsync(
                        memberConn, tx, blindedCaller, tenant, allocateReceipts, [], ct);
                IReadOnlyList<ProductWriteReceiptReconciliationEntry> nonBlindedReceiptRes =
                    await CliMultiSchemaRecoveryRunner.ReconcileProductWriteReceiptsAsync(
                        memberConn, tx, nonBlindedCaller, tenant, allocateReceipts, [], ct);
                await tx.RollbackAsync(ct);

                unblindedReceiptRes.Should().ContainSingle();
                unblindedReceiptRes[0].HasMatchingAuditTransition.Should().BeTrue(unblindedReceiptRes[0].Discrepancy);
                unblindedReceiptRes[0].EntityName.Should().Be("[REDACTED]");
                unblindedReceiptRes[0].EntityId.Should().Be("[REDACTED]");

                nonBlindedReceiptRes.Should().ContainSingle();
                nonBlindedReceiptRes[0].HasMatchingAuditTransition.Should().BeFalse();
                nonBlindedReceiptRes[0].EntityName.Should().Be("[REDACTED]");
                nonBlindedReceiptRes[0].EntityId.Should().Be("[REDACTED]");
                nonBlindedReceiptRes[0].Discrepancy.Should().Be(
                    "Blinded scope authority is required to reconcile non-empty blinded recovery watermarks (details redacted).");
            }
        }
        finally
        {
            await DropCandidateAsync(serverAdminConn, allocAdminConn, allocMemberConn, allocDbName, allocMemberRole, ct);
        }
    }

    [Fact(DisplayName = "MultiSchema_LongerRecoveryHistory_VerifiesSignedAuditCheckpointPrefix_InHostAndCliPaths")]
    public async Task MultiSchemaLongerRecoveryHistoryVerifiesSignedAuditCheckpointPrefixInHostAndCliPaths()
    {
        fixture.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;

        var tenant = await SeedTenantAsync(ct);
        string adminCs = fixture.AdminConnectionString!;
        string appCs = fixture.ConnectionString!;
        string appRole = new NpgsqlConnectionStringBuilder(appCs).Username!;
        await ProvisionGovernedSchemasAsync(adminCs, appRole, ct);

        long activeEpoch = await ReadActiveEpochAsync(appCs, ct);
        var caller = AuthorizedCaller(tenant, canAccessBlindedScope: false, RecoveryCapabilities.CaptureBackup, RecoveryCapabilities.ReconcileCandidate);

        // 1. Seed a valid 2-entry audit chain [E1, E2] in folio.audit_log_entries.
        DateTime baseUtc = fixture.Clock.UtcNow.UtcDateTime;
        AuditLogEntry e2;
        await using (var conn = new NpgsqlConnection(appCs))
        {
            await conn.OpenAsync(ct);
            await using var tx = await conn.BeginTransactionAsync(ct);
            await SetLocalAsync(conn, tx, RecoveryEpochSql.WriterEpochSetting, activeEpoch.ToString(), ct);
            var e1 = await InsertAuditEntryAsync(
                conn, tx, "folio", tenant.Value, "FolioCrf", "crf-prefix-1", "CREATE",
                baseUtc, KernelPostgresFixture.ActorId, Reason, 1, """{"step":1}""", string.Empty, ct);
            e2 = await InsertAuditEntryAsync(
                conn, tx, "folio", tenant.Value, "FolioCrf", "crf-prefix-1", "UPDATE",
                baseUtc.AddSeconds(1), KernelPostgresFixture.ActorId, Reason, 2, """{"step":2}""", e1.BlockHash, ct);
            await tx.CommitAsync(ct);
        }

        // Capture signed watermark at length 2 from both Host participant and CLI runner and assert parity.
        using var hostProvider = BuildHostRecoveryProvider(appCs, TestSignatureKey, ["folio"]);
        var hostParticipant = hostProvider.GetServices<IRecoverySchemaParticipant>()
            .Single(p => p.SchemaName == "folio");

        SchemaAuditWatermark signedWatermark;
        await using (var conn = new NpgsqlConnection(appCs))
        {
            await conn.OpenAsync(ct);
            await using var tx = await conn.BeginTransactionAsync(ct);
            signedWatermark = await hostParticipant.CaptureWatermarkAsync(conn, tx, caller, tenant, ct);
            var (cliWatermarks, _) = await CliMultiSchemaRecoveryRunner.CaptureTenantAsync(conn, tx, caller, tenant, ["folio"], ct);
            await tx.RollbackAsync(ct);

            var cliWatermark = cliWatermarks.Single(w => w.SchemaName == "folio");
            signedWatermark.EntryCount.Should().Be(2);
            signedWatermark.LatestBlockHash.Should().Be(e2.BlockHash);
            cliWatermark.Should().Be(signedWatermark);
        }

        async Task<(RecoverySchemaReconciliationResult Host, SchemaReconciliationSummary CliSummary, List<string> CliBlockers)>
            ReconcileBothAsync(SchemaAuditWatermark expectedWatermark)
        {
            var hostResult = await hostParticipant.ReconcileSchemaAsync(
                caller, tenant, expectedWatermark, null, [], ct);

            await using var conn = new NpgsqlConnection(appCs);
            await conn.OpenAsync(ct);
            await using var tx = await conn.BeginTransactionAsync(ct);
            var expectedMap = new Dictionary<(TenantId, string), SchemaAuditWatermark>
            {
                [(tenant, "folio")] = expectedWatermark,
            };
            var cliRefs = new List<VerifiedSchemaAuditReference>();
            var cliBlockers = new List<string>();
            var (cliSummaries, _) = await CliMultiSchemaRecoveryRunner.ReconcileTenantAsync(
                conn, tx, caller, tenant, ["folio"], expectedMap, null, cliRefs, cliBlockers, TestSignatureKeys, ct);
            await tx.RollbackAsync(ct);

            return (hostResult, cliSummaries.Single(s => s.SchemaName == "folio"), cliBlockers);
        }

        // 2. Legitimate continuation: append valid E3 linking to E2.BlockHash -> both Host & CLI accept.
        AuditLogEntry e3;
        await using (var conn = new NpgsqlConnection(appCs))
        {
            await conn.OpenAsync(ct);
            await using var tx = await conn.BeginTransactionAsync(ct);
            await SetLocalAsync(conn, tx, RecoveryEpochSql.WriterEpochSetting, activeEpoch.ToString(), ct);
            e3 = await InsertAuditEntryAsync(
                conn, tx, "folio", tenant.Value, "FolioCrf", "crf-prefix-1", "UPDATE",
                baseUtc.AddSeconds(2), KernelPostgresFixture.ActorId, Reason, 3, """{"step":3}""", e2.BlockHash, ct);
            await tx.CommitAsync(ct);
        }

        var (contHost, contCli, contCliBlockers) = await ReconcileBothAsync(signedWatermark);
        contHost.Summary.AuditChainIntact.Should().BeTrue();
        contHost.Summary.DiscrepancyCount.Should().Be(0);
        contHost.Summary.AuditEntriesChecked.Should().Be(3);
        contHost.BlockingReasons.Should().BeEmpty();
        contCli.AuditChainIntact.Should().BeTrue();
        contCli.DiscrepancyCount.Should().Be(0);
        contCli.AuditEntriesChecked.Should().Be(3);
        contCliBlockers.Should().BeEmpty();

        // 3. Checkpoint mismatch on longer continuation when only LatestBlockHash or only SchemaMerkleRootSha256 differs.
        var badLatestHashWatermark = signedWatermark with { LatestBlockHash = new string('0', 64) };
        var (badHashHost, badHashCli, badHashCliBlockers) = await ReconcileBothAsync(badLatestHashWatermark);
        badHashHost.Summary.AuditChainIntact.Should().BeFalse();
        badHashHost.BlockingReasons.Should().Contain(r => r.Contains("prefix (first 2 of 3 entries)", StringComparison.Ordinal));
        badHashCli.AuditChainIntact.Should().BeFalse();
        badHashCliBlockers.Should().Contain(r => r.Contains("prefix (first 2 of 3 entries)", StringComparison.Ordinal));

        var badMerkleWatermark = signedWatermark with { SchemaMerkleRootSha256 = new string('f', 64) };
        var (badMerkleHost, badMerkleCli, badMerkleCliBlockers) = await ReconcileBothAsync(badMerkleWatermark);
        badMerkleHost.Summary.AuditChainIntact.Should().BeFalse();
        badMerkleHost.BlockingReasons.Should().Contain(r => r.Contains("prefix (first 2 of 3 entries)", StringComparison.Ordinal));
        badMerkleCli.AuditChainIntact.Should().BeFalse();
        badMerkleCliBlockers.Should().Contain(r => r.Contains("prefix (first 2 of 3 entries)", StringComparison.Ordinal));

        // 4. Full-chain validation still runs on continuation: corrupting E3 while prefix [E1, E2] matches must fail closed.
        await using (var adminConn = new NpgsqlConnection(adminCs))
        {
            await adminConn.OpenAsync(ct);
            await using var tx = await adminConn.BeginTransactionAsync(ct);
            await SetLocalAsync(adminConn, tx, RecoveryEpochSql.WriterEpochSetting, activeEpoch.ToString(), ct);
            await using var upd = new NpgsqlCommand(
                """UPDATE "folio"."audit_log_entries" SET "ChangesJson" = '{"step":999}' WHERE "Id" = @id""",
                adminConn,
                tx);
            upd.Parameters.AddWithValue("id", e3.Id);
            await upd.ExecuteNonQueryAsync(ct);
            await tx.CommitAsync(ct);
        }

        var (corruptTailHost, corruptTailCli, corruptTailCliBlockers) = await ReconcileBothAsync(signedWatermark);
        corruptTailHost.Summary.AuditChainIntact.Should().BeFalse();
        corruptTailHost.BlockingReasons.Should().NotBeEmpty();
        corruptTailCli.AuditChainIntact.Should().BeFalse();
        corruptTailCliBlockers.Should().NotBeEmpty();

        // 5. Alternate internally valid 3-entry chain [F1, F2, F3] that does NOT contain the signed backup prefix -> rejected.
        await using (var adminConn = new NpgsqlConnection(adminCs))
        {
            await adminConn.OpenAsync(ct);
            await using var tx = await adminConn.BeginTransactionAsync(ct);
            await SetLocalAsync(adminConn, tx, RecoveryEpochSql.WriterEpochSetting, activeEpoch.ToString(), ct);
            await using (var del = new NpgsqlCommand(
                """DELETE FROM "folio"."audit_log_entries" WHERE "tenant_id" = @t""",
                adminConn,
                tx))
            {
                del.Parameters.AddWithValue("t", tenant.Value);
                await del.ExecuteNonQueryAsync(ct);
            }

            var f1 = await InsertAuditEntryAsync(
                adminConn, tx, "folio", tenant.Value, "FolioCrf", "crf-forged-1", "CREATE",
                baseUtc, KernelPostgresFixture.ActorId, Reason, 1, """{"forged":1}""", string.Empty, ct);
            var f2 = await InsertAuditEntryAsync(
                adminConn, tx, "folio", tenant.Value, "FolioCrf", "crf-forged-1", "UPDATE",
                baseUtc.AddSeconds(1), KernelPostgresFixture.ActorId, Reason, 2, """{"forged":2}""", f1.BlockHash, ct);
            await InsertAuditEntryAsync(
                adminConn, tx, "folio", tenant.Value, "FolioCrf", "crf-forged-1", "UPDATE",
                baseUtc.AddSeconds(2), KernelPostgresFixture.ActorId, Reason, 3, """{"forged":3}""", f2.BlockHash, ct);
            await tx.CommitAsync(ct);
        }

        var (forgedHost, forgedCli, forgedCliBlockers) = await ReconcileBothAsync(signedWatermark);
        forgedHost.Summary.AuditChainIntact.Should().BeFalse();
        forgedHost.Summary.DiscrepancyCount.Should().Be(1);
        forgedHost.BlockingReasons.Should().ContainSingle(r => r.Contains("prefix (first 2 of 3 entries)", StringComparison.Ordinal));
        forgedCli.AuditChainIntact.Should().BeFalse();
        forgedCli.DiscrepancyCount.Should().Be(1);
        forgedCliBlockers.Should().ContainSingle(r => r.Contains("prefix (first 2 of 3 entries)", StringComparison.Ordinal));
    }

    private async Task<TenantId> SeedTenantAsync(CancellationToken ct)
    {
        var graph = KernelSchemaPostgresTests.NewGraph();
        await fixture.SeedAsync(graph.Tenant);
        await fixture.WriteAuthorityGuard.SyncWithDatabaseAsync(ct);
        fixture.CurrentActor.Actor = Actor.Person(KernelPostgresFixture.ActorId);
        fixture.Authorizer.Policy = (_, _) => AuthorizationDecision.Permit("multi-schema qualification");
        return graph.Tenant.Id;
    }

    private static async Task<long> ReadActiveEpochAsync(string connectionString, CancellationToken ct)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand("SELECT COALESCE(MAX(epoch_number), 0) FROM kernel.recovery_epochs", conn);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct));
    }

    private ServiceProvider BuildHostRecoveryProvider(
        string connectionString,
        byte[] signingKey,
        IReadOnlyList<string> schemas)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IClock>(fixture.Clock);
        services.AddKernelPersistence(connectionString);
        services.AddSingleton(new RecoverySigningOptions { SigningKey = signingKey });
        services.AddSingleton<IRecoveryScopeAuthorizer, CliRecoveryScopeAuthorizer>();
        services.AddSingleton<IGxPSignatureKeyProvider>(new StaticSignatureKeyProvider(TestSignatureKeys));
        services.AddDbContext<CoreSignatureTokenDbContext>(o => o.UseNpgsql(connectionString));
        services.AddScoped(_ => new TestProductAuditDbContext(
            new DbContextOptionsBuilder<TestProductAuditDbContext>().UseNpgsql(connectionString).Options,
            "core"));

        foreach (string schema in schemas)
        {
            string s = schema;
            services.AddSingleton<IRecoverySchemaParticipant>(sp =>
                new PostgresGxPRecoverySchemaParticipant<TestProductAuditDbContext>(
                    sp.GetRequiredService<IServiceScopeFactory>(),
                    new GxPProductAuditSchema<TestProductAuditDbContext>(s)));
        }

        services.AddSingleton<IRecoverySchemaParticipant>(sp =>
            new CoreSignatureRecoveryParticipant(
                sp.GetRequiredService<IServiceScopeFactory>(),
                sp.GetRequiredService<IGxPSignatureKeyProvider>()));

        return services.BuildServiceProvider();
    }

    private sealed class StaticSignatureKeyProvider(IReadOnlyDictionary<string, byte[]> keys) : IGxPSignatureKeyProvider
    {
        public string ActiveKeyId => "v1";
        public bool IsExplicitlyConfigured => true;
        public (string KeyId, byte[] Key) GetSigningKey() => ("v1", keys["v1"]);
        public bool TryGetVerificationKey(string keyId, out byte[] key) => keys.TryGetValue(keyId, out key!);
    }

    private sealed class ThrowAtStageFaultInjector(GxPProductTransactionStage targetStage)
        : IGxPProductTransactionFaultInjector
    {
        public int HitCount { get; private set; }

        public ValueTask OnStageAsync(GxPProductTransactionStage stage, CancellationToken cancellationToken = default)
        {
            if (stage == targetStage)
            {
                HitCount++;
                throw new InvalidOperationException($"Injected commit fault at {stage}");
            }

            return ValueTask.CompletedTask;
        }
    }

    [Fact(DisplayName = "CORE-NFR-704: Post-migration KF001 fencing covers all 12 governed tables, durable product write receipts enlist atomically, and Host+CLI recovery gate enforces zero-RPO reconciliation")]
    public async Task PostMigrationFencingAndCommitStageFaults_PreserveZeroRpoAndReceiptReconciliation()
    {
        fixture.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;
        string adminCs = fixture.AdminConnectionString!;
        string appRole = new NpgsqlConnectionStringBuilder(fixture.ConnectionString!).Username!;

        // 1. Provision all governed schemas and install post-migration KF001 fencing triggers.
        await ProvisionAllGovernedSchemasAsync(adminCs, appRole, ct);
        await MultiSchemaRecoveryFencingSql.EnsureInstalledAsync(adminCs, cancellationToken: ct);

        FencingTriggerVerificationResult fencing = await MultiSchemaRecoveryFencingSql.VerifyInstalledAsync(adminCs, cancellationToken: ct);
        fencing.AllPresentTablesFenced.Should().BeTrue("missing KF001 triggers on: " + string.Join(", ", fencing.MissingTables));
        fencing.FencedTables.Count.Should().Be(MultiSchemaRecoveryFencingSql.GovernedTables.Count);
        fencing.FencedTables.Should().Contain("kernel.product_write_receipts");
        fencing.MissingTables.Should().BeEmpty();

        // 2. Seed tenant + kernel baseline so full Host + CLI recovery reconciliation can verify kernel + product schemas.
        var tenant = await SeedTenantAsync(ct);
        long activeEpoch = await ReadActiveEpochAsync(fixture.ConnectionString!, ct);
        fixture.WriteAuthorityGuard.SetHostEpoch(activeEpoch);
        var activeGuard = new KernelWriteAuthorityGuard(new KernelConnectionString(fixture.ConnectionString!));
        activeGuard.SetHostEpoch(activeEpoch);

        var reg = await fixture.Sender.SendAsync(
            new RegisterOrganization(
                tenant,
                OrganizationId.New(),
                "Receipt Qualification Site",
                $"RQ{Guid.NewGuid().ToString("N")[..4].ToUpperInvariant()}",
                OrganizationKind.Sponsor,
                $"receipt-ack-{Guid.NewGuid():N}",
                Reason),
            cancellationToken: ct);
        reg.IsSuccess.Should().BeTrue(reg.Error?.Message);
        await fixture.AuditChainSealer.SealAsync(tenant, ct);

        var receiptStore = new PostgresProductWriteReceiptStore(
            new KernelConnectionString(fixture.ConnectionString!),
            fixture.Clock);

        DbContextOptions BuildProductOptions<TContext>(IKernelWriteAuthorityGuard guard)
            where TContext : DbContext =>
            new DbContextOptionsBuilder<TContext>()
                .UseNpgsql(fixture.ConnectionString!)
                .UseCadenceStandaloneTenancy(new StaticTenantAccessor(tenant.Value), isRelational: true)
                .UseCadenceWriteAuthorityGuard(guard)
                .UseCadenceProductWriteReceiptWriter(receiptStore)
                .AddInterceptors(new GxPAuditInterceptor(() => KernelPostgresFixture.ActorId, fixture.Clock))
                .Options;

        var activeFolioOpts = BuildProductOptions<TestFolioAuditDbContext>(activeGuard);
        var activeAllocateOpts = BuildProductOptions<TestAllocateAuditDbContext>(activeGuard);

        // 3. Commit live folio + allocate product writes through GxPProductWriteTransaction -> durable kernel.product_write_receipts.
        await using (var folioDb = new TestFolioAuditDbContext(activeFolioOpts))
        {
            await GxPProductWriteTransaction.PersistAuditedChangesAsync(
                folioDb,
                _ =>
                {
                    AuditActions.Record(
                        folioDb,
                        new AuditAction(
                            "CrfRecord",
                            "crf-rpo-1",
                            "CREATE",
                            KernelPostgresFixture.ActorId,
                            "Committed eCRF entry",
                            """{"bp":"120/80"}"""));
                    return Task.FromResult(true);
                },
                cancellationToken: ct);
        }

        await using (var allocateDb = new TestAllocateAuditDbContext(activeAllocateOpts))
        {
            await GxPProductWriteTransaction.PersistAuditedChangesAsync(
                allocateDb,
                _ =>
                {
                    AuditActions.Record(
                        allocateDb,
                        new AuditAction(
                            "RandomizationAllocation",
                            "ARM-ACTIVE-1",
                            "CREATE",
                            KernelPostgresFixture.ActorId,
                            "Blinded randomization allocation",
                            """{"arm":"A"}"""));
                    return Task.FromResult(true);
                },
                cancellationToken: ct);
        }

        // 4. Verify KA001 immutability (UPDATE/DELETE rejected) on kernel.product_write_receipts.
        await using (var immutConn = new NpgsqlConnection(adminCs))
        {
            await immutConn.OpenAsync(ct);
            await using var updateCmd = new NpgsqlCommand(
                "UPDATE kernel.product_write_receipts SET action = 'TAMPERED' WHERE tenant_id = @tid",
                immutConn);
            updateCmd.Parameters.AddWithValue("tid", tenant.Value);
            PostgresException updateEx = await Assert.ThrowsAsync<PostgresException>(() => updateCmd.ExecuteNonQueryAsync(ct));
            updateEx.SqlState.Should().Be("KA001");

            await using var deleteCmd = new NpgsqlCommand(
                "DELETE FROM kernel.product_write_receipts WHERE tenant_id = @tid",
                immutConn);
            deleteCmd.Parameters.AddWithValue("tid", tenant.Value);
            PostgresException deleteEx = await Assert.ThrowsAsync<PostgresException>(() => deleteCmd.ExecuteNonQueryAsync(ct));
            deleteEx.SqlState.Should().Be("KA001");
        }

        // 5. Verify KF001 stale-writer fencing rolls back without leaving orphaned product_write_receipts.
        if (activeEpoch > 0)
        {
            var staleGuard = new KernelWriteAuthorityGuard(new KernelConnectionString(fixture.ConnectionString!));
            staleGuard.SetHostEpoch(activeEpoch - 1);
            await using var staleDb = new TestFolioAuditDbContext(BuildProductOptions<TestFolioAuditDbContext>(staleGuard));
            Func<Task> staleWrite = () => GxPProductWriteTransaction.PersistAuditedChangesAsync(
                staleDb,
                _ =>
                {
                    AuditActions.Record(
                        staleDb,
                        new AuditAction(
                            "CrfRecord",
                            "crf-stale-epoch",
                            "CREATE",
                            KernelPostgresFixture.ActorId,
                            "Stale epoch write",
                            """{"stale":true}"""));
                    return Task.FromResult(true);
                },
                cancellationToken: ct);
            await staleWrite.Should().ThrowAsync<WriteAuthorityFencedException>();
        }

        // 6. Fault-injected writes via GxPProductWriteTransaction.PersistAuditedChangesAsync across all 3 commit stages
        // must throw, roll back cleanly (never acknowledged), and leave zero orphan audit rows or write receipts.
        foreach (GxPProductTransactionStage stage in Enum.GetValues<GxPProductTransactionStage>())
        {
            await using var productDb = new TestFolioAuditDbContext(activeFolioOpts);
            var injector = new ThrowAtStageFaultInjector(stage);
            using IDisposable faultScope = GxPProductTransactionFaultInjectorAmbient.Push(injector);

            Func<Task> faultedWrite = () => GxPProductWriteTransaction.PersistAuditedChangesAsync(
                productDb,
                _ =>
                {
                    AuditActions.Record(
                        productDb,
                        new AuditAction(
                            "CrfRecord",
                            $"crf-fault-{stage}",
                            "CREATE",
                            KernelPostgresFixture.ActorId,
                            $"Faulted at {stage}",
                            """{"fault":true}"""));
                    return Task.FromResult(true);
                },
                cancellationToken: ct);

            await faultedWrite.Should().ThrowAsync<InvalidOperationException>()
                .WithMessage($"*Injected commit fault at {stage}*");
            injector.HitCount.Should().Be(1, $"fault injector hook must execute for {stage}");
        }

        // Verify durable ledger has exactly the 2 committed receipts (0 orphans from faulted/stale attempts)
        // and RLS blinding hides allocate receipts from non-blinded reads while boolean probe detects them.
        IReadOnlyList<ProductWriteReceipt> blindedReceipts = await receiptStore.ReadForTenantAsync(
            tenant,
            includeBlindedScope: true,
            cancellationToken: ct);
        blindedReceipts.Should().HaveCount(2, "faulted and stale writes must leave zero orphaned durable receipts");
        blindedReceipts.Select(r => r.SchemaName).Should().BeEquivalentTo("folio", "allocate");

        IReadOnlyList<ProductWriteReceipt> nonBlindedReceipts = await receiptStore.ReadForTenantAsync(
            tenant,
            includeBlindedScope: false,
            cancellationToken: ct);
        nonBlindedReceipts.Should().ContainSingle(r => r.SchemaName == "folio");
        (await receiptStore.HasBlindedReceiptsAsync(tenant, ct)).Should().BeTrue();

        // 7. Capture consistent snapshot into an isolated candidate DB and reconcile through BOTH Host and CLI.
        string candidateDbName = $"cadence_rcpt_cand_{Guid.NewGuid():N}";
        string candidateRole = $"{candidateDbName}_app";
        string candidatePassword = Guid.NewGuid().ToString("N");
        string serverAdminConn = new NpgsqlConnectionStringBuilder(adminCs) { Database = "postgres" }.ConnectionString;
        string candidateAdminConn = new NpgsqlConnectionStringBuilder(adminCs) { Database = candidateDbName }.ConnectionString;
        string candidateAppConn = new NpgsqlConnectionStringBuilder(adminCs)
        {
            Database = candidateDbName,
            Username = candidateRole,
            Password = candidatePassword,
        }.ConnectionString;

        await PostgresTestServer.ExecuteAdminDdlAsync(serverAdminConn, $"CREATE DATABASE \"{candidateDbName}\"", ct);
        await PostgresTestServer.ExecuteAdminDdlAsync(
            serverAdminConn,
            $"CREATE ROLE \"{candidateRole}\" LOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE PASSWORD '{candidatePassword}'",
            ct);

        int verifiedProductReceipts = 0;
        int unmatchedProductReceipts = -1;
        bool hostReconciliationVerified = false;
        bool cliReconciliationVerified = false;
        bool allocateBlindingVerified = false;

        try
        {
            await KernelDatabase.MigrateAsync(candidateAdminConn, ct);
            await PostgresTestServer.ExecuteAdminDdlAsync(candidateAdminConn, KernelDatabase.GrantAppRoleSql(candidateRole), ct);
            await ProvisionGovernedSchemasAsync(candidateAdminConn, candidateRole, ct);

            var scope = new RecoveryScope([tenant]);
            var blindedCaller = AuthorizedCaller(
                tenant,
                canAccessBlindedScope: true,
                RecoveryCapabilities.CaptureBackup,
                RecoveryCapabilities.ReconcileCandidate);
            var nonBlindedCaller = AuthorizedCaller(
                tenant,
                canAccessBlindedScope: false,
                RecoveryCapabilities.ReconcileCandidate);

            string[] governedSchemas = ["core", "folio", "allocate"];
            byte[] signingKey = Encoding.UTF8.GetBytes("cadence-receipt-recovery-key-32b!");
            var cliSigner = new CliRecoverySigner(signingKey);
            var cliAuthorizer = new CliRecoveryScopeAuthorizer();

            var cliCapture = new CliBackupCaptureService(
                fixture.ConnectionString!,
                cliAuthorizer,
                cliSigner,
                fixture.Clock,
                governedSchemas);

            var captureResult = await cliCapture.CaptureAsync(
                blindedCaller,
                new BackupCaptureRequest(scope, Reason),
                artifactExporter: async (snapshotId, token) =>
                {
                    await CopyMultiSchemaSnapshotAsync(adminCs, candidateAdminConn, snapshotId, tenant, governedSchemas, token);
                    string sha = ComputeExportDigest($"receipt-snapshot:{snapshotId}");
                    return
                    [
                        new BackupArtifactDigest("logical/clinical_records.snap", sha, 1024, "clinical_records"),
                        new BackupArtifactDigest("logical/audit_entries.snap", sha, 512, "audit_entries"),
                        new BackupArtifactDigest("logical/audit_chain_heads.snap", sha, 128, "audit_chain_heads"),
                        new BackupArtifactDigest("logical/audit_chain_seals.snap", sha, 128, "audit_chain_seals"),
                        new BackupArtifactDigest("logical/idempotency_records.snap", sha, 256, "idempotency_records"),
                    ];
                },
                cancellationToken: ct);
            captureResult.IsSuccess.Should().BeTrue(captureResult.Error?.Message);
            BackupManifest manifest = captureResult.Value!;
            string candidateDigest = CliRecoveryReconcilerService.ComputeCandidateDigest(manifest, candidateAppConn);

            // 7a. Authorized blinded caller -> Host + CLI both Verified with redacted allocate receipt outcomes.
            var cliReconciler = new CliRecoveryReconcilerService(
                candidateAppConn,
                cliAuthorizer,
                cliSigner,
                fixture.Clock,
                governedSchemas,
                TestSignatureKeys);

            var cliBlindedRes = await cliReconciler.ReconcileAsync(blindedCaller, manifest, candidateDigest, requireAllChainsSealed: true, ct);
            cliBlindedRes.IsSuccess.Should().BeTrue(cliBlindedRes.Error?.Message);
            ReconciliationReport cliBlindedReport = cliBlindedRes.Value!;
            cliBlindedReport.Status.Should().Be(ReconciliationStatus.Verified, string.Join("; ", cliBlindedReport.BlockingReasons));
            cliBlindedReport.Certificate.Should().NotBeNull();
            cliBlindedReport.Certificate!.VerifiedReceipts.Should().BeGreaterThanOrEqualTo(2);
            cliBlindedReport.ProductWriteReceiptOutcomes.Should().NotBeNull();
            cliBlindedReport.ProductWriteReceiptOutcomes!.Should().HaveCount(2);
            cliBlindedReport.ProductWriteReceiptOutcomes.Should().OnlyContain(o => o.HasMatchingAuditTransition);
            cliBlindedReport.ProductWriteReceiptOutcomes.Single(o => o.SchemaName == "allocate").EntityId.Should().Be("[REDACTED]");

            string cliMarkdown = CliRecoveryReconcilerService.RenderMarkdownReport(cliBlindedReport);
            cliMarkdown.Should().Contain("## Product Write Receipt Reconciliation");
            cliMarkdown.Should().Contain("[REDACTED]");
            cliMarkdown.Should().NotContain("ARM-ACTIVE-1");

            await using var hostSp = BuildHostRecoveryProvider(candidateAppConn, signingKey, governedSchemas);
            var hostReconciler = hostSp.GetRequiredService<IKernelRecoveryReconciler>();
            var hostBlindedRes = await hostReconciler.ReconcileAsync(blindedCaller, manifest, candidateDigest, requireAllChainsSealed: true, ct);
            hostBlindedRes.IsSuccess.Should().BeTrue(hostBlindedRes.Error?.Message);
            ReconciliationReport hostBlindedReport = hostBlindedRes.Value!;
            hostBlindedReport.Status.Should().Be(ReconciliationStatus.Verified, string.Join("; ", hostBlindedReport.BlockingReasons));
            hostBlindedReport.Certificate.Should().NotBeNull();
            hostBlindedReport.Certificate!.VerifiedReceipts.Should().BeGreaterThanOrEqualTo(2);
            hostBlindedReport.ProductWriteReceiptOutcomes.Should().NotBeNull();
            hostBlindedReport.ProductWriteReceiptOutcomes!.Should().HaveCount(2);
            hostBlindedReport.ProductWriteReceiptOutcomes.Should().OnlyContain(o => o.HasMatchingAuditTransition);
            hostBlindedReport.ProductWriteReceiptOutcomes.Single(o => o.SchemaName == "allocate").EntityId.Should().Be("[REDACTED]");

            verifiedProductReceipts = hostBlindedReport.ProductWriteReceiptOutcomes.Count(o => o.HasMatchingAuditTransition);
            unmatchedProductReceipts = hostBlindedReport.ProductWriteReceiptOutcomes.Count(o => !o.HasMatchingAuditTransition);
            hostReconciliationVerified = hostBlindedReport.Status == ReconciliationStatus.Verified && hostBlindedReport.Certificate is not null;
            cliReconciliationVerified = cliBlindedReport.Status == ReconciliationStatus.Verified && cliBlindedReport.Certificate is not null;

            // 7b. Non-blinded caller -> Host + CLI both fail closed with RedactedBlindingAuthorityRequired and zero allocate leakage.
            var cliNonBlindedRes = await cliReconciler.ReconcileAsync(nonBlindedCaller, manifest, candidateDigest, requireAllChainsSealed: true, ct);
            cliNonBlindedRes.IsSuccess.Should().BeTrue(cliNonBlindedRes.Error?.Message);
            ReconciliationReport cliNonBlindedReport = cliNonBlindedRes.Value!;
            cliNonBlindedReport.Status.Should().Be(ReconciliationStatus.Blocked);
            cliNonBlindedReport.Certificate.Should().BeNull();
            cliNonBlindedReport.BlockingReasons.Should().Contain(r => r.Contains("Blinded scope authority is required", StringComparison.Ordinal));
            string nonBlindedMd = CliRecoveryReconcilerService.RenderMarkdownReport(cliNonBlindedReport);
            nonBlindedMd.Should().NotContain("ARM-ACTIVE-1");

            var hostNonBlindedRes = await hostReconciler.ReconcileAsync(nonBlindedCaller, manifest, candidateDigest, requireAllChainsSealed: true, ct);
            hostNonBlindedRes.IsSuccess.Should().BeTrue(hostNonBlindedRes.Error?.Message);
            ReconciliationReport hostNonBlindedReport = hostNonBlindedRes.Value!;
            hostNonBlindedReport.Status.Should().Be(ReconciliationStatus.Blocked);
            hostNonBlindedReport.Certificate.Should().BeNull();
            hostNonBlindedReport.BlockingReasons.Should().Contain(r => r.Contains("Blinded scope authority is required", StringComparison.Ordinal));
            string.Join(" ", hostNonBlindedReport.BlockingReasons).Should().NotContain("ARM-ACTIVE-1");

            allocateBlindingVerified =
                cliNonBlindedReport.Status == ReconciliationStatus.Blocked &&
                hostNonBlindedReport.Status == ReconciliationStatus.Blocked &&
                !nonBlindedMd.Contains("ARM-ACTIVE-1", StringComparison.Ordinal) &&
                !cliMarkdown.Contains("ARM-ACTIVE-1", StringComparison.Ordinal);

            // 7c. Missing/tampered audit transition -> Host + CLI both fail closed with Blocked and null Certificate.
            await using (var candAdmin = new NpgsqlConnection(candidateAdminConn))
            {
                await candAdmin.OpenAsync(ct);
                await ExecAsync(candAdmin, """DELETE FROM "folio"."audit_log_entries" """, ct);
            }

            var cliTamperedRes = await cliReconciler.ReconcileAsync(blindedCaller, manifest, candidateDigest, requireAllChainsSealed: true, ct);
            cliTamperedRes.IsSuccess.Should().BeTrue();
            cliTamperedRes.Value!.Status.Should().Be(ReconciliationStatus.Blocked);
            cliTamperedRes.Value.Certificate.Should().BeNull();

            var hostTamperedRes = await hostReconciler.ReconcileAsync(blindedCaller, manifest, candidateDigest, requireAllChainsSealed: true, ct);
            hostTamperedRes.IsSuccess.Should().BeTrue();
            hostTamperedRes.Value!.Status.Should().Be(ReconciliationStatus.Blocked);
            hostTamperedRes.Value.Certificate.Should().BeNull();

            // Verify pre-upgrade ledger coverage start is surfaced on both Host and CLI reports.
            cliBlindedReport.ProductWriteReceiptLedgerCoverageStartUtc.Should().NotBeNull();
            hostBlindedReport.ProductWriteReceiptLedgerCoverageStartUtc.Should().NotBeNull();
            cliMarkdown.Should().Contain("Product Write Receipt Ledger Coverage Start (UTC):");
        }
        finally
        {
            await DropCandidateAsync(serverAdminConn, candidateAdminConn, candidateAppConn, candidateDbName, candidateRole, ct);
        }

        // 8. Emit machine-readable receipt reconciliation evidence when running under Annex 11 rehearsal.
        string? evidenceDir = Environment.GetEnvironmentVariable("CADENCE_TEST_EVIDENCE_DIR");
        if (!string.IsNullOrWhiteSpace(evidenceDir))
        {
            Directory.CreateDirectory(evidenceDir);
            string evidencePath = Path.Combine(evidenceDir, "product-write-receipt-reconciliation.json");
            string payload = JsonSerializer.Serialize(
                new
                {
                    verified_product_receipts = verifiedProductReceipts,
                    unmatched_product_receipts = unmatchedProductReceipts,
                    host_reconciliation_verified = hostReconciliationVerified,
                    cli_reconciliation_verified = cliReconciliationVerified,
                    allocate_blinding_verified = allocateBlindingVerified,
                    governed_fenced_tables_count = fencing.FencedTables.Count,
                },
                new JsonSerializerOptions { WriteIndented = true });
            await File.WriteAllTextAsync(evidencePath, payload + Environment.NewLine, Encoding.UTF8, ct);
        }
    }

    [Fact(DisplayName = "CORE-NFR-704: Direct PostgresGxPMerkleAuditService appends record durable receipts and block Host+CLI recovery when tail is dropped")]
    public async Task DirectMerkleAuditAppend_RecordsReceiptAndBlocksCandidateWhenTailDeleted()
    {
        fixture.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;
        string adminCs = fixture.AdminConnectionString!;
        string appRole = new NpgsqlConnectionStringBuilder(fixture.ConnectionString!).Username!;

        await ProvisionAllGovernedSchemasAsync(adminCs, appRole, ct);
        await MultiSchemaRecoveryFencingSql.EnsureInstalledAsync(adminCs, cancellationToken: ct);

        TenantId tenant = await SeedTenantAsync(ct);
        long activeEpoch = await ReadActiveEpochAsync(fixture.ConnectionString!, ct);
        await fixture.AuditChainSealer.SealAsync(tenant, ct);

        var receiptStore = new PostgresProductWriteReceiptStore(new KernelConnectionString(fixture.ConnectionString!), fixture.Clock);
        var activeGuard = new KernelWriteAuthorityGuard(new KernelConnectionString(fixture.ConnectionString!));
        activeGuard.SetHostEpoch(activeEpoch);

        var beaconServices = new ServiceCollection();
        beaconServices.AddScoped(_ =>
        {
            var builder = new DbContextOptionsBuilder<TestBeaconAuditDbContext>();
            builder
                .UseNpgsql(fixture.ConnectionString!)
                .UseCadenceStandaloneTenancy(new StaticTenantAccessor(tenant.Value), isRelational: true)
                .UseCadenceWriteAuthorityGuard(activeGuard)
                .UseCadenceProductWriteReceiptWriter(receiptStore)
                .AddInterceptors(
                    StandaloneTenantConnectionInterceptor.Instance,
                    StandaloneTenantSaveChangesInterceptor.Instance,
                    new GxPAuditInterceptor(() => KernelPostgresFixture.ActorId, fixture.Clock));
            return new TestBeaconAuditDbContext(builder.Options);
        });
        beaconServices.AddSingleton<IGxPMerkleAuditService<TestBeaconAuditDbContext>, PostgresGxPMerkleAuditService<TestBeaconAuditDbContext>>();

        await using ServiceProvider beaconProvider = beaconServices.BuildServiceProvider();
        IGxPMerkleAuditService<TestBeaconAuditDbContext> beaconAudit =
            beaconProvider.GetRequiredService<IGxPMerkleAuditService<TestBeaconAuditDbContext>>();

        var clinicalTenant = new Cadence.Core.GxP.Identity.ClinicalTenantId(tenant.Value);
        DateTimeOffset t1 = fixture.Clock.UtcNow;
        GxPAuditChainEntry first = await beaconAudit.AppendAsync(
            new GxPAuditEntryInput(
                clinicalTenant,
                KernelPostgresFixture.ActorId,
                "CONSENT_CAPTURED",
                "BeaconConsent",
                "consent-001",
                "Subject eConsent capture",
                """{"version":"1.0"}""",
                t1),
            ct);
        GxPAuditChainEntry second = await beaconAudit.AppendAsync(
            new GxPAuditEntryInput(
                clinicalTenant,
                KernelPostgresFixture.ActorId,
                "DISCLOSURE_DECIDED",
                "BeaconConsent",
                "consent-001",
                "Subject disclosure decision",
                """{"decision":"approved"}""",
                t1.AddSeconds(1)),
            ct);

        IReadOnlyList<ProductWriteReceipt> recordedReceipts =
            await receiptStore.ReadForTenantAsync(tenant, includeBlindedScope: false, ct);
        recordedReceipts.Should().Contain(r => r.SchemaName == "beacon" && r.BlockHash == first.BlockHash);
        recordedReceipts.Should().Contain(r => r.SchemaName == "beacon" && r.BlockHash == second.BlockHash);

        string serverAdminConn = new NpgsqlConnectionStringBuilder(adminCs) { Database = "postgres" }.ConnectionString;
        string candidateDbName = $"cadence_direct_cand_{Guid.NewGuid():N}"[..40];
        string candidateRole = $"cadence_direct_role_{Guid.NewGuid():N}"[..40];
        const string candidatePassword = "cand-password-1234"; // pragma: allowlist secret
        string candidateAdminConn = new NpgsqlConnectionStringBuilder(adminCs) { Database = candidateDbName }.ConnectionString;
        string candidateAppConn = new NpgsqlConnectionStringBuilder(fixture.ConnectionString!)
        {
            Database = candidateDbName,
            Username = candidateRole,
            Password = candidatePassword,
        }.ConnectionString;

        await PostgresTestServer.ExecuteAdminDdlAsync(serverAdminConn, $"CREATE DATABASE \"{candidateDbName}\"", ct);
        await PostgresTestServer.ExecuteAdminDdlAsync(
            serverAdminConn,
            $"CREATE ROLE \"{candidateRole}\" LOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE PASSWORD '{candidatePassword}'",
            ct);

        try
        {
            await KernelDatabase.MigrateAsync(candidateAdminConn, ct);
            await PostgresTestServer.ExecuteAdminDdlAsync(candidateAdminConn, KernelDatabase.GrantAppRoleSql(candidateRole), ct);
            await ProvisionAllGovernedSchemasAsync(candidateAdminConn, candidateRole, ct);

            var scope = new RecoveryScope([tenant]);
            var caller = AuthorizedCaller(
                tenant,
                canAccessBlindedScope: false,
                RecoveryCapabilities.CaptureBackup,
                RecoveryCapabilities.ReconcileCandidate);

            string[] governedSchemas = ["beacon"];
            byte[] signingKey = Encoding.UTF8.GetBytes("cadence-direct-merkle-key-32byte");
            var cliSigner = new CliRecoverySigner(signingKey);
            var cliAuthorizer = new CliRecoveryScopeAuthorizer();

            var cliCapture = new CliBackupCaptureService(
                fixture.ConnectionString!,
                cliAuthorizer,
                cliSigner,
                fixture.Clock,
                governedSchemas);

            var captureRes = await cliCapture.CaptureAsync(
                caller,
                new BackupCaptureRequest(scope, "direct-merkle-append-test"),
                artifactExporter: async (snapshotId, token) =>
                {
                    await CopyMultiSchemaSnapshotAsync(adminCs, candidateAdminConn, snapshotId, tenant, governedSchemas, token);
                    string sha = ComputeExportDigest($"direct-snapshot:{snapshotId}");
                    return
                    [
                        new BackupArtifactDigest("logical/clinical_records.snap", sha, 1024, "clinical_records"),
                        new BackupArtifactDigest("logical/audit_entries.snap", sha, 512, "audit_entries"),
                        new BackupArtifactDigest("logical/audit_chain_heads.snap", sha, 128, "audit_chain_heads"),
                        new BackupArtifactDigest("logical/audit_chain_seals.snap", sha, 128, "audit_chain_seals"),
                        new BackupArtifactDigest("logical/idempotency_records.snap", sha, 256, "idempotency_records"),
                    ];
                },
                cancellationToken: ct);
            captureRes.IsSuccess.Should().BeTrue(captureRes.Error?.Message);
            BackupManifest manifest = captureRes.Value!;
            string candidateDigest = CliRecoveryReconcilerService.ComputeCandidateDigest(manifest, candidateAppConn);

            var cliReconciler = new CliRecoveryReconcilerService(
                candidateAppConn,
                cliAuthorizer,
                cliSigner,
                fixture.Clock,
                governedSchemas);

            await using ServiceProvider hostProvider = BuildHostRecoveryProvider(candidateAppConn, signingKey, governedSchemas);
            IKernelRecoveryReconciler hostReconciler = hostProvider.GetRequiredService<IKernelRecoveryReconciler>();

            // Baseline: intact 2-entry beacon chain verifies on both Host and CLI.
            var cliOk = await cliReconciler.ReconcileAsync(caller, manifest, candidateDigest, requireAllChainsSealed: true, ct);
            cliOk.IsSuccess.Should().BeTrue(cliOk.Error?.Message);
            cliOk.Value!.Status.Should().Be(ReconciliationStatus.Verified, string.Join("; ", cliOk.Value.BlockingReasons));
            cliOk.Value.Certificate.Should().NotBeNull();
            cliOk.Value.ProductWriteReceiptLedgerCoverageStartUtc.Should().NotBeNull();

            var hostOk = await hostReconciler.ReconcileAsync(caller, manifest, candidateDigest, requireAllChainsSealed: true, ct);
            hostOk.IsSuccess.Should().BeTrue(hostOk.Error?.Message);
            hostOk.Value!.Status.Should().Be(ReconciliationStatus.Verified, string.Join("; ", hostOk.Value.BlockingReasons));
            hostOk.Value.Certificate.Should().NotBeNull();
            hostOk.Value.ProductWriteReceiptLedgerCoverageStartUtc.Should().NotBeNull();

            // Drop ONLY the tail entry (entry #2) so the remaining 1-entry chain is still internally valid.
            await using (var candAdmin = new NpgsqlConnection(candidateAdminConn))
            {
                await candAdmin.OpenAsync(ct);
                await using var del = new NpgsqlCommand(
                    """DELETE FROM "beacon"."audit_log_entries" WHERE "BlockHash" = @hash""",
                    candAdmin);
                del.Parameters.AddWithValue("hash", second.BlockHash);
                int deleted = await del.ExecuteNonQueryAsync(ct);
                deleted.Should().Be(1);
            }

            // Both Host and CLI gates MUST block because receipt #2 has no matching audit transition.
            var cliBlocked = await cliReconciler.ReconcileAsync(caller, manifest, candidateDigest, requireAllChainsSealed: true, ct);
            cliBlocked.IsSuccess.Should().BeTrue();
            cliBlocked.Value!.Status.Should().Be(ReconciliationStatus.Blocked);
            cliBlocked.Value.Certificate.Should().BeNull();
            cliBlocked.Value.ProductWriteReceiptOutcomes.Should().Contain(o =>
                o.SchemaName == "beacon" && !o.HasMatchingAuditTransition);

            var hostBlocked = await hostReconciler.ReconcileAsync(caller, manifest, candidateDigest, requireAllChainsSealed: true, ct);
            hostBlocked.IsSuccess.Should().BeTrue();
            hostBlocked.Value!.Status.Should().Be(ReconciliationStatus.Blocked);
            hostBlocked.Value.Certificate.Should().BeNull();
            hostBlocked.Value.ProductWriteReceiptOutcomes.Should().Contain(o =>
                o.SchemaName == "beacon" && !o.HasMatchingAuditTransition);
        }
        finally
        {
            await DropCandidateAsync(serverAdminConn, candidateAdminConn, candidateAppConn, candidateDbName, candidateRole, ct);
        }
    }

    private sealed class TestBeaconAuditDbContext(DbContextOptions<TestBeaconAuditDbContext> options)
        : GxPModuleDbContext(options, "beacon");

    private static async Task ProvisionAllGovernedSchemasAsync(string adminCs, string appRole, CancellationToken ct)
    {
        await ProvisionGovernedSchemasAsync(adminCs, appRole, ct);
        string[] additionalSchemas = ["beacon", "atlas", "assure", "vigil", "lens", "blueprint"];
        await using var conn = new NpgsqlConnection(adminCs);
        await conn.OpenAsync(ct);
        foreach (string schema in additionalSchemas)
        {
            await ExecAsync(conn, $"""CREATE SCHEMA IF NOT EXISTS "{schema}";""", ct);
            await ExecAsync(conn, $"""
                CREATE TABLE IF NOT EXISTS "{schema}"."audit_log_entries" (
                    "Id" uuid PRIMARY KEY,
                    tenant_id uuid NOT NULL,
                    "EntityName" text NOT NULL,
                    "EntityId" text NOT NULL,
                    "Action" text NOT NULL,
                    "TimestampUtc" timestamp with time zone NOT NULL,
                    "UserId" text NOT NULL,
                    "ReasonForChange" text NOT NULL,
                    "VersionIndex" integer NOT NULL,
                    "ChangesJson" text NOT NULL,
                    "PreviousHash" text NOT NULL,
                    "BlockHash" text NOT NULL
                );
                """, ct);
            await ExecAsync(conn, $"""GRANT USAGE ON SCHEMA "{schema}" TO "{appRole}";""", ct);
            await ExecAsync(conn, $"""GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA "{schema}" TO "{appRole}";""", ct);
        }
    }

    private static async Task DropCandidateAsync(
        string serverAdminConn,
        string candidateAdminConn,
        string candidateAppConn,
        string dbName,
        string roleName,
        CancellationToken ct)
    {
        using (var c1 = new NpgsqlConnection(candidateAppConn))
        {
            NpgsqlConnection.ClearPool(c1);
        }

        using (var c2 = new NpgsqlConnection(candidateAdminConn))
        {
            NpgsqlConnection.ClearPool(c2);
        }

        try
        {
            await PostgresTestServer.ExecuteAdminDdlAsync(
                serverAdminConn,
                $"SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = '{dbName}' AND pid <> pg_backend_pid()",
                ct);
            await PostgresTestServer.ExecuteAdminDdlAsync(serverAdminConn, $"DROP DATABASE IF EXISTS \"{dbName}\"", ct);
            await PostgresTestServer.ExecuteAdminDdlAsync(serverAdminConn, $"DROP ROLE IF EXISTS \"{roleName}\"", ct);
        }
        catch (NpgsqlException)
        {
            // Best-effort cleanup of throwaway candidate database.
        }
    }
}
