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

using Cadence.Cli.Services.Compliance;
using Cadence.Cli.Services.Exports;
using Cadence.Cli.Services.Recovery;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Signatures;
using Cadence.Database.Signatures;
using Cadence.Kernel;
using Cadence.Kernel.Api;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Exports;
using Cadence.Kernel.Governance;
using Cadence.Kernel.Recovery;
using Cadence.Kernel.Security;
using Cadence.Kernel.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Security.Exports;

using FluentAssertions;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using Xunit;

namespace Cadence.UnitTests.Kernel;

/// <summary>
/// Unit qualification tests for Unified Kernel Evidence &amp; Compliance Ports:
/// <c>CORE-NFR-704</c>, <c>CORE-NFR-710</c>, and <c>CORE-NFR-701</c>.
/// </summary>
public sealed class KernelEvidenceCompliancePortsTests
{
    private static readonly DateTimeOffset BaseUtc = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);

    [Fact(DisplayName = "CORE-NFR-710: Asymmetric protected export detached signing & 1-byte tamper detection")]
    public void ProtectedExportDetachedSigning_DetectsOneByteTamperAndRejectsPrivateKey()
    {
        (string privatePem, string publicPem) = GenerateKeyPair();
        var signer = new AsymmetricProtectedExportSigner(privatePem, "export-key-test-1");
        var verifier = AsymmetricProtectedExportVerifier.Instance;

        byte[] payload = Encoding.UTF8.GetBytes("""{"study":"STUDY-001","observations":[{"id":"obs-1","value":120}]}""");
        ProtectedExportSignatureEnvelope envelope = signer.Sign(CreateMetadata(payload, "application/json", "study:001"));
        envelope.Algorithm.Should().Be(ProtectedExportCrypto.DefaultAlgorithm);
        envelope.KeyId.Should().Be("export-key-test-1");

        // 1. Clean payload verifies
        ExportIntegrityVerificationResult clean = verifier.VerifyDetached(payload, envelope, publicPem);
        clean.IsValid.Should().BeTrue(clean.FailureReason);
        clean.VerifiedFileCount.Should().Be(1);

        // 2. 1-byte payload tamper rejected
        byte[] tampered = [.. payload];
        tampered[tampered.Length / 2] ^= 0x01;
        ExportIntegrityVerificationResult tamperRes = verifier.VerifyDetached(tampered, envelope, publicPem);
        tamperRes.IsValid.Should().BeFalse();
        tamperRes.FailureCode.Should().Be("payload_digest_mismatch");

        // 3. Wrong public key rejected
        (_, string otherPublicPem) = GenerateKeyPair();
        ExportIntegrityVerificationResult wrongKeyRes = verifier.VerifyDetached(payload, envelope, otherPublicPem);
        wrongKeyRes.IsValid.Should().BeFalse();
        wrongKeyRes.FailureCode.Should().Be("invalid_signature");

        // 4. Private key PEM rejected by verifier
        ExportIntegrityVerificationResult privKeyRes = verifier.VerifyDetached(payload, envelope, privatePem);
        privKeyRes.IsValid.Should().BeFalse();
        privKeyRes.FailureCode.Should().Be("invalid_public_key");
    }

    [Fact(DisplayName = "CORE-NFR-710: Asymmetric protected export ZIP archive detects 1-byte member tamper and unlisted entries")]
    public void ProtectedExportZipArchive_DetectsMemberTamperAndUnlistedEntry()
    {
        (string privatePem, string publicPem) = GenerateKeyPair();
        var signer = new AsymmetricProtectedExportSigner(privatePem, "export-zip-key-1");
        var verifier = AsymmetricProtectedExportVerifier.Instance;

        byte[] cleanZip = BuildSignedArchiveZip(signer, "observations.ndjson", "{\"id\":\"o1\",\"v\":1}\n");

        using (var cleanStream = new MemoryStream(cleanZip, writable: false))
        {
            ExportIntegrityVerificationResult clean = verifier.VerifyZipArchive(cleanStream, publicPem);
            clean.IsValid.Should().BeTrue(clean.FailureReason);
            clean.VerifiedFileCount.Should().Be(1);
        }

        // Tamper 1 byte in observations.ndjson
        byte[] tamperedZip = ModifyZipEntry(cleanZip, "observations.ndjson", bytes =>
        {
            byte[] copy = [.. bytes];
            copy[0] ^= 0x01;
            return copy;
        });
        using (var tamperStream = new MemoryStream(tamperedZip, writable: false))
        {
            ExportIntegrityVerificationResult tampered = verifier.VerifyZipArchive(tamperStream, publicPem);
            tampered.IsValid.Should().BeFalse();
            tampered.FailedEntryPath.Should().Be("observations.ndjson");
        }

        // Inject unlisted entry into signed ZIP
        byte[] extraEntryZip = AddZipEntry(cleanZip, "unlisted.txt", Encoding.UTF8.GetBytes("rogue"));
        using var extraStream = new MemoryStream(extraEntryZip, writable: false);
        ExportIntegrityVerificationResult extra = verifier.VerifyZipArchive(extraStream, publicPem);
        extra.IsValid.Should().BeFalse();
        extra.FailureCode.Should().Be("unlisted_archive_member");
        extra.FailedEntryPath.Should().Be("unlisted.txt");
    }

    [Fact(DisplayName = "CORE-NFR-710: Offline CliExportVerifier verifies ZIP and detached files without DB and rejects 1-byte tamper")]
    public void CliExportVerifier_VerifiesOfflineAndDetectsTamper()
    {
        (string privatePem, string publicPem) = GenerateKeyPair();
        var signer = new AsymmetricProtectedExportSigner(privatePem, "cli-key-1");

        string tempDir = Path.Combine(Path.GetTempPath(), $"cadence-export-verify-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string pubPath = Path.Combine(tempDir, "export.pub.pem");
            File.WriteAllText(pubPath, publicPem);

            string zipPath = Path.Combine(tempDir, "archive.zip");
            File.WriteAllBytes(zipPath, BuildSignedArchiveZip(signer, "data.csv", "subject,value\nS1,120\n"));

            ExportIntegrityVerificationResult cleanZipRes = CliExportVerifier.VerifyFile(zipPath, pubPath);
            cleanZipRes.IsValid.Should().BeTrue(cleanZipRes.FailureReason);

            string payloadPath = Path.Combine(tempDir, "export.json");
            byte[] payload = Encoding.UTF8.GetBytes("{\"ok\":true}");
            File.WriteAllBytes(payloadPath, payload);
            ProtectedExportSignatureEnvelope env = signer.Sign(CreateMetadata(payload, "application/json", "study:cli"));
            string sigPath = Path.Combine(tempDir, "export.sig.json");
            File.WriteAllBytes(sigPath, ProtectedExportCrypto.SerializeEnvelopeUtf8(env));

            CliExportVerifier.VerifyFile(payloadPath, pubPath, metadataJsonPath: sigPath).IsValid.Should().BeTrue();

            // Flip 1 byte in detached file
            payload[2] ^= 0x01;
            File.WriteAllBytes(payloadPath, payload);
            ExportIntegrityVerificationResult tampered = CliExportVerifier.VerifyFile(payloadPath, pubPath, metadataJsonPath: sigPath);
            tampered.IsValid.Should().BeFalse();
            tampered.FailureCode.Should().Be("payload_digest_mismatch");
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact(DisplayName = "CORE-NFR-710: ProtectedExportKeyStartupCheck fails closed outside Development when key is missing")]
    public async Task ProtectedExportKeyStartupCheck_FailsClosedOutsideDevelopment()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var prodEnv = new StubHostEnvironment { EnvironmentName = Environments.Production };
        var devEnv = new StubHostEnvironment { EnvironmentName = Environments.Development };
        var ephemeralSigner = new AsymmetricProtectedExportSigner(privateKeyPem: null);

        Func<Task> prodAct = () => new ProtectedExportKeyStartupCheck(ephemeralSigner, prodEnv).StartAsync(ct);
        await prodAct.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage($"*{ProtectedExportSignerOptions.PrivateKeyPemEnvironmentVariable}*");

        Func<Task> devAct = () => new ProtectedExportKeyStartupCheck(ephemeralSigner, devEnv).StartAsync(ct);
        await devAct.Should().NotThrowAsync();
    }

    [Fact(DisplayName = "CORE-NFR-710: KernelExportVerificationEndpoints enforces actor accountability and host vs caller key scoping")]
    public void KernelExportVerificationEndpoint_EnforcesAccountabilityAndKeyScoping()
    {
        (string privatePem, _) = GenerateKeyPair();
        var signer = new AsymmetricProtectedExportSigner(privatePem, "host-key-1");

        var services = new ServiceCollection()
            .AddSingleton<IProtectedExportSigner>(signer)
            .AddSingleton<IProtectedExportVerifier>(AsymmetricProtectedExportVerifier.Instance)
            .BuildServiceProvider();
        var httpContext = new DefaultHttpContext { RequestServices = services };

        byte[] zipBytes = BuildSignedArchiveZip(signer, "study.json", "{\"study\":\"S1\"}");
        var validRequest = new KernelVerifyProtectedExportRequest(
            ZipArchiveBase64: Convert.ToBase64String(zipBytes),
            PayloadBase64: null,
            Envelope: null,
            PublicKeyPem: null);

        // 1. Unauthenticated caller -> 403 Problem
        var unauthResult = KernelExportVerificationEndpoints.VerifyAsync(
            validRequest,
            httpContext,
            new StubCurrentActor(null));
        unauthResult.Result.Should().BeOfType<ProblemHttpResult>()
            .Which.StatusCode.Should().Be(StatusCodes.Status403Forbidden);

        // 2. Authenticated caller using host key -> VerifiedAgainstHostKey = true
        var okResult = KernelExportVerificationEndpoints.VerifyAsync(
            validRequest,
            httpContext,
            new StubCurrentActor(new Actor(ActorKind.Person, "auditor-1")));
        var okBody = okResult.Result.Should().BeOfType<Ok<KernelProtectedExportVerificationResponse>>().Subject.Value!;
        okBody.IsValid.Should().BeTrue();
        okBody.VerifiedAgainstHostKey.Should().BeTrue();
        okBody.VerificationScope.Should().Be(KernelExportVerificationEndpoints.HostConfiguredKeyScope);

        // 3. Caller-supplied distinct keypair -> CallerSuppliedKeyOnlyScope
        (string otherPriv, string otherPub) = GenerateKeyPair();
        var otherSigner = new AsymmetricProtectedExportSigner(otherPriv, "ext-key-1");
        byte[] otherZip = BuildSignedArchiveZip(otherSigner, "study.json", "{\"study\":\"S2\"}");
        var callerKeyResult = KernelExportVerificationEndpoints.VerifyAsync(
            new KernelVerifyProtectedExportRequest(Convert.ToBase64String(otherZip), null, null, otherPub),
            httpContext,
            new StubCurrentActor(new Actor(ActorKind.Person, "auditor-1")));
        var callerBody = callerKeyResult.Result.Should().BeOfType<Ok<KernelProtectedExportVerificationResponse>>().Subject.Value!;
        callerBody.IsValid.Should().BeTrue();
        callerBody.VerifiedAgainstHostKey.Should().BeFalse();
        callerBody.VerificationScope.Should().Be(KernelExportVerificationEndpoints.CallerSuppliedKeyOnlyScope);
    }

    [Fact(DisplayName = "CORE-NFR-710: PostgresSigTokenUseStore fails closed without floor or guard and protects receipt-referenced tokens")]
    public async Task PostgresSigTokenUseStore_FailClosedAndReceiptGuardedRetention()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var tenant = TenantId.FromGuid(Guid.CreateVersion7());
        var clock = new FakeClock(BaseUtc);

        await using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync(ct);

        // 1. Missing AuditRetentionFloor fails closed (prunes 0)
        using (ServiceProvider sp = new ServiceCollection()
            .AddSingleton<IClock>(clock)
            .AddSingleton<ILegalHoldGuard>(new AlwaysClearLegalHoldGuard())
            .AddSingleton<ITenantDirectory>(new SingleTenantDirectory(tenant))
            .AddSingleton<ISigTokenRetentionGuard>(new StaticRetentionGuard([]))
            .AddDbContext<RetentionTestDbContext>(o => o.UseSqlite(conn))
            .AddCadenceDurableSigTokenStore<RetentionTestDbContext>()
            .BuildServiceProvider())
        {
            using (IServiceScope init = sp.CreateScope())
            {
                await init.ServiceProvider.GetRequiredService<RetentionTestDbContext>().Database.EnsureCreatedAsync(ct);
            }

            var store = (PostgresSigTokenUseStore<RetentionTestDbContext>)sp.GetRequiredService<Cadence.Security.Authentication.ISigTokenUseStore>();
            store.HasAuditRetentionFloor.Should().BeFalse();
            store.IsBackgroundPruningEnabled.Should().BeFalse();

            (await store.TryRecordFirstUseAsync("jti-protected", BaseUtc.AddMinutes(1), ct)).Should().BeTrue();
            (await store.TryRecordFirstUseAsync("jti-unreferenced", BaseUtc.AddMinutes(1), ct)).Should().BeTrue();
            clock.Advance(TimeSpan.FromDays(60));

            (await store.PruneExpiredTokensAsync(ct)).Should().Be(0, "null AuditRetentionFloor must fail closed");
        }

        // 2. Unregistered ISigTokenRetentionGuard fails closed even when AuditRetentionFloor is valid
        IConfiguration cfg = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [SigTokenRetentionOptions.AuditRetentionFloorDaysEnvironmentVariable] = "30",
            })
            .Build();

        using (ServiceProvider sp = new ServiceCollection()
            .AddSingleton<IConfiguration>(cfg)
            .AddSingleton<IClock>(clock)
            .AddSingleton<ILegalHoldGuard>(new AlwaysClearLegalHoldGuard())
            .AddSingleton<ITenantDirectory>(new SingleTenantDirectory(tenant))
            .AddDbContext<RetentionTestDbContext>(o => o.UseSqlite(conn))
            .AddCadenceDurableSigTokenStore<RetentionTestDbContext>()
            .BuildServiceProvider())
        {
            var store = (PostgresSigTokenUseStore<RetentionTestDbContext>)sp.GetRequiredService<Cadence.Security.Authentication.ISigTokenUseStore>();
            store.HasAuditRetentionFloor.Should().BeTrue();
            store.HasRetentionGuard.Should().BeFalse();
            (await store.PruneExpiredTokensAsync(ct)).Should().Be(0, "missing ISigTokenRetentionGuard must fail closed");
        }

        // 3. Receipt-backed guard protects jti-protected and allows pruning only jti-unreferenced
        using (ServiceProvider sp = new ServiceCollection()
            .AddSingleton<IConfiguration>(cfg)
            .AddSingleton<IClock>(clock)
            .AddSingleton<ILegalHoldGuard>(new AlwaysClearLegalHoldGuard())
            .AddSingleton<ITenantDirectory>(new SingleTenantDirectory(tenant))
            .AddSingleton<ISigTokenRetentionGuard>(new StaticRetentionGuard(["jti-protected"]))
            .AddDbContext<RetentionTestDbContext>(o => o.UseSqlite(conn))
            .AddCadenceDurableSigTokenStore<RetentionTestDbContext>()
            .BuildServiceProvider())
        {
            var store = (PostgresSigTokenUseStore<RetentionTestDbContext>)sp.GetRequiredService<Cadence.Security.Authentication.ISigTokenUseStore>();
            store.IsBackgroundPruningEnabled.Should().BeTrue();

            int pruned = await store.PruneExpiredTokensAsync(ct);
            pruned.Should().Be(1);

            using IServiceScope verifyScope = sp.CreateScope();
            var db = verifyScope.ServiceProvider.GetRequiredService<RetentionTestDbContext>();
            List<string> remaining = await db.ConsumedTokens.Select(t => t.TokenId).ToListAsync(ct);
            remaining.Should().Contain("jti-protected");
            remaining.Should().NotContain("jti-unreferenced");
        }
    }

    [Fact(DisplayName = "CORE-NFR-710: CoreSignatureReceiptRetentionGuard protects tokens referenced in core.electronic_signature_receipts")]
    public async Task CoreSignatureReceiptRetentionGuard_ProtectsReferencedTokens()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync(ct);

        using ServiceProvider sp = new ServiceCollection()
            .AddDbContext<CoreSignatureTokenDbContext>(o => o.UseSqlite(conn))
            .AddSingleton<ISigTokenRetentionGuard, CoreSignatureReceiptRetentionGuard>()
            .BuildServiceProvider();

        using (IServiceScope scope = sp.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CoreSignatureTokenDbContext>();
            await db.Database.EnsureCreatedAsync(ct);
            db.ElectronicSignatureReceipts.Add(new ElectronicSignatureReceiptRecord
            {
                SignatureId = Guid.CreateVersion7(),
                TenantId = new ClinicalTenantId(Guid.CreateVersion7()),
                SignerId = "pi-1",
                SignerDisplayName = "Dr. PI",
                Intent = "APPROVE",
                TargetEntity = "CrfRecord",
                TargetEntityKey = "crf-1",
                TargetRevision = 1,
                RecordDigest = "sha256:abc",
                ReasonForChange = "Verified",
                SignatureTokenId = "jti-has-receipt",
                KeyId = "v1",
                SignatureHash = "deadbeef",
                SignedAtUtc = BaseUtc,
            });
            await db.SaveChangesAsync(ct);
        }

        var guard = sp.GetRequiredService<ISigTokenRetentionGuard>();
        IReadOnlySet<string> protectedIds = await guard.GetProtectedTokenIdsAsync(
            ["jti-has-receipt", "jti-orphan"],
            ct);

        protectedIds.Should().Contain("jti-has-receipt");
        protectedIds.Should().NotContain("jti-orphan");
    }

    [Fact(DisplayName = "CORE-NFR-704: Product write-receipt reconciliation enforces 100% correlation and allocate blinding redaction")]
    public void ProductWriteReceiptReconciliation_CorrelatesAndRedactsAllocate()
    {
        var tenant = TenantId.FromGuid(Guid.CreateVersion7());
        var receipts = new List<ProductWriteReceipt>
        {
            new(tenant, "folio", "CrfRecord", "crf-1", 1, "CREATE", "hash-f1"),
            new(tenant, "folio", "CrfRecord", "crf-missing", 1, "CREATE", "hash-missing"),
            new(tenant, "allocate", "TreatmentArm", "ARM-DRUG-A", 1, "CREATE", "hash-a1"),
        };
        var verifiedAudits = new List<VerifiedSchemaAuditReference>
        {
            new("folio", "CrfRecord", "crf-1", 1, "CREATE", "hash-f1"),
            new("allocate", "TreatmentArm", "ARM-DRUG-A", 1, "CREATE", "hash-a1"),
        };

        var unblindedCaller = new RecoveryCallerContext(
            new Actor(ActorKind.Person, "op-1"),
            new HashSet<string>(StringComparer.Ordinal) { RecoveryCapabilities.ReconcileCandidate },
            new HashSet<TenantId> { tenant },
            CanAccessBlindedScope: true);
        var blindedCaller = new RecoveryCallerContext(
            new Actor(ActorKind.Person, "op-2"),
            new HashSet<string>(StringComparer.Ordinal) { RecoveryCapabilities.ReconcileCandidate },
            new HashSet<TenantId> { tenant },
            CanAccessBlindedScope: false);

        var unblindedResults = CliMultiSchemaRecoveryRunner.ReconcileProductWriteReceipts(unblindedCaller, tenant, receipts, verifiedAudits);
        unblindedResults.Should().HaveCount(3);
        unblindedResults[0].HasMatchingAuditTransition.Should().BeTrue();
        unblindedResults[1].HasMatchingAuditTransition.Should().BeFalse();
        unblindedResults[2].HasMatchingAuditTransition.Should().BeTrue();
        unblindedResults[2].EntityName.Should().Be("[REDACTED]");
        unblindedResults[2].EntityId.Should().Be("[REDACTED]");

        var blindedResults = CliMultiSchemaRecoveryRunner.ReconcileProductWriteReceipts(blindedCaller, tenant, receipts, verifiedAudits);
        blindedResults[2].HasMatchingAuditTransition.Should().BeFalse();
        blindedResults[2].EntityId.Should().Be("[REDACTED]");
        blindedResults[2].Discrepancy.Should().NotContain("ARM-DRUG-A");
    }

    [Fact(DisplayName = "CORE-NFR-701: CliComplianceMatrixVerifier passes canonical matrix and fails closed on missing evidence")]
    public void CliComplianceMatrixVerifier_PassesCanonicalAndFailsClosedOnBrokenEvidence()
    {
        string repoRoot = FindRepoRoot();
        ComplianceMatrixVerificationResult canonical = CliComplianceMatrixVerifier.Verify(repoRoot);
        canonical.Verified.Should().BeTrue(string.Join("; ", canonical.Errors));
        canonical.FrameworksChecked.Should().Be(8);
        canonical.ControlsChecked.Should().BeGreaterThanOrEqualTo(8);

        string tempMatrix = Path.Combine(Path.GetTempPath(), $"cadence-bad-matrix-{Guid.NewGuid():N}.json");
        try
        {
            string badJson = File.ReadAllText(Path.Combine(repoRoot, CliComplianceMatrixVerifier.DefaultRelativeMatrixPath))
                .Replace("KernelCommandTransaction.cs", "DoesNotExist_BrokenEvidence.cs", StringComparison.Ordinal);
            File.WriteAllText(tempMatrix, badJson);

            ComplianceMatrixVerificationResult broken = CliComplianceMatrixVerifier.Verify(repoRoot, tempMatrix);
            broken.Verified.Should().BeFalse();
            broken.Errors.Should().Contain(e => e.Contains("DoesNotExist_BrokenEvidence.cs", StringComparison.Ordinal));
        }
        finally
        {
            if (File.Exists(tempMatrix))
            {
                File.Delete(tempMatrix);
            }
        }
    }

    private static (string PrivatePem, string PublicPem) GenerateKeyPair()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return (ecdsa.ExportPkcs8PrivateKeyPem(), ecdsa.ExportSubjectPublicKeyInfoPem());
    }

    private static ProtectedExportMetadata CreateMetadata(byte[] payload, string contentType, string subjectRef) =>
        new(
            PayloadSha256: Convert.ToHexStringLower(SHA256.HashData(payload)),
            ContentType: contentType,
            SubjectRef: subjectRef,
            GeneratedAtUtc: BaseUtc,
            ValidAtUtc: BaseUtc,
            KnownAtUtc: BaseUtc,
            Disclosure: "complete",
            HiddenMoreExist: false);

    private static byte[] BuildSignedArchiveZip(IProtectedExportSigner signer, string fileName, string content)
    {
        byte[] fileBytes = Encoding.UTF8.GetBytes(content);
        string fileSha = Convert.ToHexStringLower(SHA256.HashData(fileBytes));
        byte[] manifestBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            format = "study_archive",
            files = new[]
            {
                new { path = fileName, sha256 = fileSha, byte_length = fileBytes.Length },
            },
        }));

        ProtectedExportSignatureEnvelope env = signer.Sign(CreateMetadata(manifestBytes, "application/zip", "study:1"));

        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteZipEntry(zip, fileName, fileBytes);
            WriteZipEntry(zip, ProtectedExportCrypto.ManifestEntryName, manifestBytes);
            WriteZipEntry(zip, ProtectedExportCrypto.ManifestSignatureEntryName, ProtectedExportCrypto.SerializeEnvelopeUtf8(env));
        }

        return ms.ToArray();
    }

    private static void WriteZipEntry(ZipArchive zip, string path, byte[] bytes)
    {
        ZipArchiveEntry entry = zip.CreateEntry(path, CompressionLevel.Optimal);
        using Stream s = entry.Open();
        s.Write(bytes);
    }

    private static byte[] ModifyZipEntry(byte[] zipBytes, string targetPath, Func<byte[], byte[]> mutator)
    {
        using var input = new MemoryStream(zipBytes, writable: false);
        using var output = new MemoryStream();
        using (var inZip = new ZipArchive(input, ZipArchiveMode.Read))
        using (var outZip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (ZipArchiveEntry entry in inZip.Entries)
            {
                using var buf = new MemoryStream();
                using (Stream s = entry.Open())
                {
                    s.CopyTo(buf);
                }

                byte[] data = string.Equals(entry.FullName, targetPath, StringComparison.Ordinal)
                    ? mutator(buf.ToArray())
                    : buf.ToArray();
                WriteZipEntry(outZip, entry.FullName, data);
            }
        }

        return output.ToArray();
    }

    private static byte[] AddZipEntry(byte[] zipBytes, string newPath, byte[] newBytes)
    {
        using var input = new MemoryStream(zipBytes, writable: false);
        using var output = new MemoryStream();
        using (var inZip = new ZipArchive(input, ZipArchiveMode.Read))
        using (var outZip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (ZipArchiveEntry entry in inZip.Entries)
            {
                using var buf = new MemoryStream();
                using (Stream s = entry.Open())
                {
                    s.CopyTo(buf);
                }

                WriteZipEntry(outZip, entry.FullName, buf.ToArray());
            }

            WriteZipEntry(outZip, newPath, newBytes);
        }

        return output.ToArray();
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Cadence.sln")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate Cadence.sln");
    }

    private sealed class RetentionTestDbContext(DbContextOptions<RetentionTestDbContext> options) : DbContext(options)
    {
        public DbSet<ConsumedSignatureToken> ConsumedTokens => Set<ConsumedSignatureToken>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.ApplyConfiguration(new ConsumedSignatureTokenConfiguration());
            modelBuilder.Entity<ConsumedSignatureToken>(b =>
            {
                b.Property(t => t.RetainUntil).HasConversion(new Microsoft.EntityFrameworkCore.Storage.ValueConversion.DateTimeOffsetToBinaryConverter());
                b.Property(t => t.ConsumedAt).HasConversion(new Microsoft.EntityFrameworkCore.Storage.ValueConversion.DateTimeOffsetToBinaryConverter());
            });
        }
    }

    private sealed class FakeClock(DateTimeOffset start) : IClock
    {
        public DateTimeOffset UtcNow { get; private set; } = start;

        public void Advance(TimeSpan delta) => UtcNow = UtcNow.Add(delta);
    }

    private sealed class AlwaysClearLegalHoldGuard : ILegalHoldGuard
    {
        public Task<LegalHoldEvaluation> EvaluateAsync(LegalHoldCheckRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(new LegalHoldEvaluation(LegalHoldDecision.Clear, "clear", [], [], HoldStateConfirmed: true));

        public Task<DispositionDecisionRecord> RecordDispositionDecisionAsync(DispositionDecisionRecord record, CancellationToken cancellationToken = default) =>
            Task.FromResult(record);
    }

    private sealed class SingleTenantDirectory(TenantId tenant) : ITenantDirectory
    {
        public Task<IReadOnlyList<TenantId>> ListActiveAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<TenantId>>([tenant]);

        public Task<TenantId?> FindActiveByCodeAsync(string code, CancellationToken cancellationToken) =>
            Task.FromResult<TenantId?>(tenant);
    }

    private sealed class StaticRetentionGuard(IEnumerable<string> protectedIds) : ISigTokenRetentionGuard
    {
        private readonly HashSet<string> _protected = new(protectedIds, StringComparer.Ordinal);

        public Task<IReadOnlySet<string>> GetProtectedTokenIdsAsync(
            IReadOnlyCollection<string> candidateTokenIds,
            CancellationToken cancellationToken = default)
        {
            IReadOnlySet<string> result = new HashSet<string>(
                candidateTokenIds.Where(id => _protected.Contains(id)),
                StringComparer.Ordinal);
            return Task.FromResult(result);
        }
    }

    private sealed class StubCurrentActor(Actor? actor) : ICurrentActor
    {
        public Actor? Actor => actor;
    }

    private sealed class StubHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Production;
        public string ApplicationName { get; set; } = "TestHost";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } =
            new Microsoft.Extensions.FileProviders.NullFileProvider();
    }
}
