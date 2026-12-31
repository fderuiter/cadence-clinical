using System;
using System.Collections.Generic;
using System.Globalization;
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
using Cadence.Core.Domain.Audit;
using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Recovery;
using Cadence.Core.GxP.Signatures;
using Cadence.Database.Signatures;
using Cadence.Kernel;
using Cadence.Kernel.Api;
using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Exports;
using Cadence.Kernel.Governance;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Navigation;
using Cadence.Kernel.Recovery;
using Cadence.Kernel.References;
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

    [Fact(DisplayName = "CORE-NFR-710: Protected export ZIP verifier rejects duplicate member names including case and separator variants")]
    public void ProtectedExportZipArchive_RejectsDuplicateMembersIncludingNormalizedVariants()
    {
        (string privatePem, string publicPem) = GenerateKeyPair();
        var signer = new AsymmetricProtectedExportSigner(privatePem, "export-dup-key-1");
        var verifier = AsymmetricProtectedExportVerifier.Instance;

        byte[] cleanZip = BuildSignedArchiveZip(signer, "listings/ae.csv", "subject,term\nS1,Headache\n");

        // 1. Exact duplicate member appended with altered content
        byte[] exactDupZip = AddZipEntry(cleanZip, "listings/ae.csv", Encoding.UTF8.GetBytes("subject,term\nS1,ALTERED\n"));
        using (var dupStream = new MemoryStream(exactDupZip, writable: false))
        {
            ExportIntegrityVerificationResult res = verifier.VerifyZipArchive(dupStream, publicPem);
            res.IsValid.Should().BeFalse();
            res.FailureCode.Should().Be("duplicate_archive_member");
            res.FailedEntryPath.Should().Be("listings/ae.csv");
        }

        // 2. Case and backslash separator variant duplicate
        byte[] normalizedDupZip = AddZipEntry(cleanZip, @"LISTINGS\AE.CSV", Encoding.UTF8.GetBytes("subject,term\nS1,ALTERED\n"));
        using (var normStream = new MemoryStream(normalizedDupZip, writable: false))
        {
            ExportIntegrityVerificationResult res = verifier.VerifyZipArchive(normStream, publicPem);
            res.IsValid.Should().BeFalse();
            res.FailureCode.Should().Be("duplicate_archive_member");
            res.FailedEntryPath.Should().Be(@"LISTINGS\AE.CSV");
        }

        // 3. Duplicate manifest.json member
        byte[] dupManifestZip = AddZipEntry(cleanZip, ProtectedExportCrypto.ManifestEntryName, Encoding.UTF8.GetBytes("{}"));
        using (var manifestDupStream = new MemoryStream(dupManifestZip, writable: false))
        {
            ExportIntegrityVerificationResult res = verifier.VerifyZipArchive(manifestDupStream, publicPem);
            res.IsValid.Should().BeFalse();
            res.FailureCode.Should().Be("duplicate_archive_member");
            res.FailedEntryPath.Should().Be(ProtectedExportCrypto.ManifestEntryName);
        }
    }

    [Fact(DisplayName = "CORE-NFR-710: Protected export ZIP verifier rejects oversized compressed member without allocating full payload")]
    public void ProtectedExportZipArchive_RejectsOversizedMemberWithoutFullAllocation()
    {
        (string privatePem, string publicPem) = GenerateKeyPair();
        var signer = new AsymmetricProtectedExportSigner(privatePem, "export-bomb-key-1");
        var verifier = AsymmetricProtectedExportVerifier.Instance;

        // Build a valid signed archive whose manifest declares data.bin = 16 bytes
        byte[] cleanZip = BuildSignedArchiveZip(signer, "data.bin", "0123456789abcdef");

        // Replace data.bin with a 32 MiB stream of zeros (compresses to ~32 KiB) without re-signing manifest
        const long oversizedBytes = 32L * 1024L * 1024L;
        byte[] bombZip;
        using (var input = new MemoryStream(cleanZip, writable: false))
        using (var output = new MemoryStream())
        {
            using (var inZip = new ZipArchive(input, ZipArchiveMode.Read))
            using (var outZip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
            {
                foreach (ZipArchiveEntry entry in inZip.Entries)
                {
                    if (string.Equals(entry.FullName, "data.bin", StringComparison.Ordinal))
                    {
                        ZipArchiveEntry bombEntry = outZip.CreateEntry("data.bin", CompressionLevel.SmallestSize);
                        using Stream s = bombEntry.Open();
                        byte[] chunk = new byte[64 * 1024];
                        for (long written = 0; written < oversizedBytes; written += chunk.Length)
                        {
                            s.Write(chunk, 0, chunk.Length);
                        }
                    }
                    else
                    {
                        using var buf = new MemoryStream();
                        using (Stream s = entry.Open())
                        {
                            s.CopyTo(buf);
                        }

                        WriteZipEntry(outZip, entry.FullName, buf.ToArray());
                    }
                }
            }

            bombZip = output.ToArray();
        }

        // Compressed archive should stay tiny while uncompressed member is 32 MiB
        bombZip.Length.Should().BeLessThan(256 * 1024);

        long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        using var bombStream = new MemoryStream(bombZip, writable: false);
        ExportIntegrityVerificationResult result = verifier.VerifyZipArchive(bombStream, publicPem);
        long allocatedDelta = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;

        result.IsValid.Should().BeFalse();
        result.FailureCode.Should().Be("member_length_mismatch");
        result.FailedEntryPath.Should().Be("data.bin");
        allocatedDelta.Should().BeLessThan(4L * 1024L * 1024L, "verifier must reject oversized member before allocating 32 MiB");
    }

    [Fact(DisplayName = "CORE-NFR-710: Host export verification key ring verifies archives and detached payloads signed by retired keys after rotation")]
    public void KernelExportVerificationEndpoint_VerifiesRetiredKeyAfterRotation()
    {
        (string keyAPriv, string keyAPub) = GenerateKeyPair();
        (string keyBPriv, _) = GenerateKeyPair();
        (string keyCPriv, _) = GenerateKeyPair();

        // Sign archive & detached payload with Key A before rotation
        var signerA = new AsymmetricProtectedExportSigner(keyAPriv, "export-key-a");
        byte[] zipSignedByA = BuildSignedArchiveZip(signerA, "study.json", "{\"study\":\"ROTATION-1\"}");
        byte[] detachedPayload = Encoding.UTF8.GetBytes("{\"study\":\"ROTATION-DETACHED\"}");
        ProtectedExportSignatureEnvelope detachedEnvA = signerA.Sign(
            CreateMetadata(detachedPayload, "application/json", "study:rotation"));

        // Rotate host signer to Key B while keeping Key A in the retired verification key ring (via JSON config helper)
        string retiredJson = JsonSerializer.Serialize(new Dictionary<string, string> { ["export-key-a"] = keyAPub });
        IReadOnlyDictionary<string, string>? parsedRetired = ProtectedExportSignerOptions.ParseRetiredPublicKeysJson(retiredJson);
        var signerB = new AsymmetricProtectedExportSigner(keyBPriv, "export-key-b", parsedRetired);

        var services = new ServiceCollection()
            .AddSingleton<IProtectedExportSigner>(signerB)
            .AddSingleton<IProtectedExportVerifier>(AsymmetricProtectedExportVerifier.Instance)
            .BuildServiceProvider();
        var httpContext = new DefaultHttpContext { RequestServices = services };
        var actor = new StubCurrentActor(new Actor(ActorKind.Person, "inspector-1"));

        // 1. Key A-signed ZIP verifies against Key B host via retired key ring
        var zipRes = KernelExportVerificationEndpoints.VerifyAsync(
            new KernelVerifyProtectedExportRequest(Convert.ToBase64String(zipSignedByA), null, null, null),
            httpContext,
            actor);
        var zipBody = zipRes.Result.Should().BeOfType<Ok<KernelProtectedExportVerificationResponse>>().Subject.Value!;
        zipBody.IsValid.Should().BeTrue(zipBody.FailureReason);
        zipBody.VerifiedAgainstHostKey.Should().BeTrue();
        zipBody.VerificationScope.Should().Be(KernelExportVerificationEndpoints.HostConfiguredKeyScope);

        // 2. Key A-signed detached payload verifies against Key B host via retired key ring
        var detachedRes = KernelExportVerificationEndpoints.VerifyAsync(
            new KernelVerifyProtectedExportRequest(
                null,
                Convert.ToBase64String(detachedPayload),
                KernelProtectedExportSignatureEnvelopeDto.From(detachedEnvA),
                null),
            httpContext,
            actor);
        var detachedBody = detachedRes.Result.Should().BeOfType<Ok<KernelProtectedExportVerificationResponse>>().Subject.Value!;
        detachedBody.IsValid.Should().BeTrue(detachedBody.FailureReason);
        detachedBody.VerifiedAgainstHostKey.Should().BeTrue();
        detachedBody.VerificationScope.Should().Be(KernelExportVerificationEndpoints.HostConfiguredKeyScope);

        // 3. Unknown Key C is rejected with unknown_key_id for both ZIP and detached payloads
        var signerC = new AsymmetricProtectedExportSigner(keyCPriv, "export-key-c");
        byte[] zipSignedByC = BuildSignedArchiveZip(signerC, "study.json", "{\"study\":\"UNKNOWN\"}");
        var unknownZipRes = KernelExportVerificationEndpoints.VerifyAsync(
            new KernelVerifyProtectedExportRequest(Convert.ToBase64String(zipSignedByC), null, null, null),
            httpContext,
            actor);
        var unknownZipBody = unknownZipRes.Result.Should().BeOfType<Ok<KernelProtectedExportVerificationResponse>>().Subject.Value!;
        unknownZipBody.IsValid.Should().BeFalse();
        unknownZipBody.FailureCode.Should().Be("unknown_key_id");
        unknownZipBody.VerifiedAgainstHostKey.Should().BeFalse();
    }

    [Fact(DisplayName = "CORE-NFR-704: Default IRecoverySchemaParticipant.ReconcileWriteReceiptsAsync fails closed when receipts exist for an unimplemented participant")]
    public async Task RecoverySchemaParticipantDefault_FailsClosedWhenReceiptsUnimplemented()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        TenantId tenant = TenantId.FromGuid(Guid.CreateVersion7());
        var caller = new RecoveryCallerContext(
            Actor.Person("recovery-operator"),
            new HashSet<string>(StringComparer.Ordinal) { RecoveryCapabilities.ReconcileCandidate },
            new HashSet<TenantId> { tenant },
            CanAccessBlindedScope: false);

        IRecoverySchemaParticipant unimplemented = new UnimplementedReceiptParticipant("core", requiresBlindingAuthority: false);
        IRecoverySchemaParticipant blindedUnimplemented = new UnimplementedReceiptParticipant("allocate", requiresBlindingAuthority: true);

        var receipts = new List<ProductWriteReceipt>
        {
            new(tenant, "core", "Study", "S-1", 1, "Updated", "hash-1"),
            new(tenant, "allocate", "TreatmentArm", "ARM-SECRET", 2, "Assigned", "hash-2"),
        };

        IReadOnlyList<ProductWriteReceiptReconciliationEntry> coreEntries =
            await unimplemented.ReconcileWriteReceiptsAsync(caller, tenant, receipts, [], ct);
        coreEntries.Should().ContainSingle();
        coreEntries[0].HasMatchingAuditTransition.Should().BeFalse();
        coreEntries[0].Discrepancy.Should().Contain("does not implement");

        IReadOnlyList<ProductWriteReceiptReconciliationEntry> blindedEntries =
            await blindedUnimplemented.ReconcileWriteReceiptsAsync(caller, tenant, receipts, [], ct);
        blindedEntries.Should().ContainSingle();
        blindedEntries[0].HasMatchingAuditTransition.Should().BeFalse();
        blindedEntries[0].EntityName.Should().Be("[REDACTED]");
        blindedEntries[0].EntityId.Should().Be("[REDACTED]");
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

        // 4. Supplying BOTH zip_archive_base64 and detached payload_base64 / envelope -> 400 VerificationRequestInvalid
        byte[] detachedBytes = Encoding.UTF8.GetBytes("{\"study\":\"S3\"}");
        ProtectedExportSignatureEnvelope detachedEnv = signer.Sign(CreateMetadata(detachedBytes, "application/json", "study:s3"));
        var bothZipAndPayload = KernelExportVerificationEndpoints.VerifyAsync(
            new KernelVerifyProtectedExportRequest(
                ZipArchiveBase64: Convert.ToBase64String(zipBytes),
                PayloadBase64: Convert.ToBase64String(detachedBytes),
                Envelope: KernelProtectedExportSignatureEnvelopeDto.From(detachedEnv),
                PublicKeyPem: null),
            httpContext,
            new StubCurrentActor(new Actor(ActorKind.Person, "auditor-1")));
        bothZipAndPayload.Result.Should().BeOfType<ProblemHttpResult>()
            .Which.StatusCode.Should().Be(StatusCodes.Status400BadRequest);

        var bothZipAndEnvelopeOnly = KernelExportVerificationEndpoints.VerifyAsync(
            new KernelVerifyProtectedExportRequest(
                ZipArchiveBase64: Convert.ToBase64String(zipBytes),
                PayloadBase64: null,
                Envelope: KernelProtectedExportSignatureEnvelopeDto.From(detachedEnv),
                PublicKeyPem: null),
            httpContext,
            new StubCurrentActor(new Actor(ActorKind.Person, "auditor-1")));
        var zipWithMismatchedDetachedEnv = bothZipAndEnvelopeOnly.Result
            .Should().BeOfType<Ok<KernelProtectedExportVerificationResponse>>()
            .Subject.Value!;
        zipWithMismatchedDetachedEnv.IsValid.Should().BeFalse();
        zipWithMismatchedDetachedEnv.FailureCode.Should().Be("payload_digest_mismatch");
    }

    [Fact(DisplayName = "CORE-NFR-710: Real KernelExportStreamer.WriteStudyBundleZipAsync ZIP verifies end-to-end via AsymmetricProtectedExportVerifier and CliExportVerifier")]
    public async Task KernelExportStreamerZip_VerifiesEndToEndAndRejectsOneByteMemberTamper()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        (string privatePem, string publicPem) = GenerateKeyPair();
        var signer = new AsymmetricProtectedExportSigner(privatePem, "streamer-e2e-key-1");

        var studyId = StudyId.FromGuid(Guid.CreateVersion7());
        var snapshot = new StudyExportSnapshot(
            StudyId: studyId,
            StudyCode: "CAD-E2E-001",
            StudyTitle: "End-to-End Protected Export Study",
            StudyPhase: "Phase III",
            ValidAt: BaseUtc,
            KnownAt: BaseUtc,
            ProtocolVersions: [],
            StudySites: [],
            Enrollments: [],
            Collections: [],
            Observations: [],
            Locks: [],
            Attestations: [],
            AuditEntries: []);
        var projected = new ProjectedStudyExport(
            Snapshot: snapshot,
            LockFilter: "all",
            GeneratedAt: BaseUtc,
            Rows: [],
            Visibility: new StudyExportVisibility(new Dictionary<NodeRef, MaskReason>(), []),
            VisibleEnrollmentIds: new HashSet<EnrollmentId>(),
            Hidden: KernelHiddenContentResponse.None,
            HiddenScopes: HiddenScopeSummary.None);

        await using var zipMs = new MemoryStream();
        await KernelExportStreamer.WriteStudyBundleZipAsync(
            zipMs,
            projected,
            StudyExportFormat.StudyArchive,
            requestedBy: "inspector-e2e",
            archiveCasebooks: [],
            cancellationToken: ct,
            exportSigner: signer,
            disclosure: "blinded");
        byte[] realZipBytes = zipMs.ToArray();

        // 1. Verify directly via AsymmetricProtectedExportVerifier (validating size_bytes deserialization)
        using (var verifyStream = new MemoryStream(realZipBytes, writable: false))
        {
            ExportIntegrityVerificationResult res = AsymmetricProtectedExportVerifier.Instance.VerifyZipArchive(verifyStream, publicPem);
            res.IsValid.Should().BeTrue(res.FailureReason);
            res.VerifiedFileCount.Should().BeGreaterThanOrEqualTo(5);
        }

        // 2. Verify offline via CliExportVerifier and prove 1-byte member tamper rejection
        byte[] tamperedZipBytes = ModifyZipEntry(realZipBytes, "data/observations.csv", static bytes =>
        {
            byte[] copy = [.. bytes];
            copy[0] ^= 0x01;
            return copy;
        });

        string tempDir = Path.Combine(Path.GetTempPath(), $"cadence-streamer-e2e-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string pubPath = Path.Combine(tempDir, "export.pub.pem");
            string cleanPath = Path.Combine(tempDir, "study_archive.zip");
            string tamperedPath = Path.Combine(tempDir, "study_archive_tampered.zip");
            await File.WriteAllTextAsync(pubPath, publicPem, ct);
            await File.WriteAllBytesAsync(cleanPath, realZipBytes, ct);
            await File.WriteAllBytesAsync(tamperedPath, tamperedZipBytes, ct);

            ExportIntegrityVerificationResult cliClean = CliExportVerifier.VerifyFile(cleanPath, pubPath);
            cliClean.IsValid.Should().BeTrue(cliClean.FailureReason);
            cliClean.VerifiedFileCount.Should().BeGreaterThanOrEqualTo(5);

            ExportIntegrityVerificationResult cliTampered = CliExportVerifier.VerifyFile(tamperedPath, pubPath);
            cliTampered.IsValid.Should().BeFalse();
            cliTampered.FailureCode.Should().Be("member_digest_mismatch");
            cliTampered.FailedEntryPath.Should().Be("data/observations.csv");
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact(DisplayName = "CORE-NFR-710: Detached study and casebook exports emit complete metadata headers to reconstruct and verify signature envelopes")]
    public async Task KernelExportEndpoints_DetachedResponseHeaders_ReconstructAndVerifyEnvelope()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        (string privatePem, string publicPem) = GenerateKeyPair();
        var signer = new AsymmetricProtectedExportSigner(privatePem, "header-verify-key-1");

        var tenant = TenantId.FromGuid(Guid.CreateVersion7());
        var studyId = StudyId.FromGuid(Guid.CreateVersion7());
        var siteId = StudySiteId.FromGuid(Guid.CreateVersion7());
        var enrollmentId = EnrollmentId.FromGuid(Guid.CreateVersion7());
        var participantId = ParticipantId.FromGuid(Guid.CreateVersion7());
        DateTimeOffset validAt = BaseUtc.AddHours(-2);
        DateTimeOffset knownAt = BaseUtc.AddHours(-1);

        var studySnapshot = new StudyExportSnapshot(
            StudyId: studyId,
            StudyCode: "CAD-HDR-001",
            StudyTitle: "Header Verification Study",
            StudyPhase: "Phase II",
            ValidAt: validAt,
            KnownAt: knownAt,
            ProtocolVersions: [],
            StudySites: [],
            Enrollments: [],
            Collections: [],
            Observations: [],
            Locks: [],
            Attestations: [],
            AuditEntries: []);
        var casebookSnapshot = new EnrollmentCasebookSnapshot(
            StudyId: studyId,
            StudyCode: "CAD-HDR-001",
            StudyTitle: "Header Verification Study",
            StudySiteId: siteId,
            SiteCode: "SITE-01",
            SiteName: "Site One",
            EnrollmentId: enrollmentId,
            ParticipantId: participantId,
            SubjectCode: "SUBJ-001",
            StatusAtCut: Cadence.Kernel.Execution.EnrollmentStatus.Enrolled,
            ValidAt: validAt,
            KnownAt: knownAt,
            ProtocolVersions: [],
            Collections: [],
            Observations: [],
            Assertions: [],
            Locks: [],
            Attestations: [],
            AuditEntries: []);

        var services = new ServiceCollection()
            .AddSingleton<IProtectedExportSigner>(signer)
            .BuildServiceProvider();

        var clock = new FakeClock(BaseUtc);
        var actor = new StubCurrentActor(new Actor(ActorKind.Person, "inspector-hdr"));
        var navigator = new StubExportNavigator();
        var exportReader = new StubExportReader(studySnapshot, casebookSnapshot);
        var sender = new StubExportCommandSender();
        var visibility = new StubNodeVisibility();
        var probe = new StubAuthorizationProbe();

        // 1. Detached study CSV export
        var studyCtx = new DefaultHttpContext { RequestServices = services };
        studyCtx.Response.Body = new MemoryStream();
        KernelRequestTenant.Set(studyCtx, tenant);
        string studyRef = NodeRef.For(studyId).ToString();

        await KernelExportEndpoints.StreamStudyExportAsync(
            studyRef, "csv", "all", asOf: null, validAt: validAt, knownAt: knownAt,
            studyCtx, navigator, exportReader, sender, visibility, probe, actor, clock, ct);

        byte[] studyBytes = ((MemoryStream)studyCtx.Response.Body).ToArray();
        ProtectedExportSignatureEnvelope studyEnvelope = ReconstructEnvelopeFromHeaders(
            studyCtx.Response.Headers, studyCtx.Response.ContentType!, studyRef);
        ExportIntegrityVerificationResult studyVerify = AsymmetricProtectedExportVerifier.Instance.VerifyDetached(
            studyBytes, studyEnvelope, publicPem);
        studyVerify.IsValid.Should().BeTrue(studyVerify.FailureReason);

        // 2. Detached participant casebook JSON export
        var casebookCtx = new DefaultHttpContext { RequestServices = services };
        casebookCtx.Response.Body = new MemoryStream();
        KernelRequestTenant.Set(casebookCtx, tenant);
        string enrollmentRef = NodeRef.For(enrollmentId).ToString();

        await KernelExportEndpoints.StreamEnrollmentCasebookAsync(
            enrollmentRef, "json", asOf: null, validAt: validAt, knownAt: knownAt,
            casebookCtx, navigator, exportReader, sender, visibility, probe, actor, clock, ct);

        byte[] casebookBytes = ((MemoryStream)casebookCtx.Response.Body).ToArray();
        ProtectedExportSignatureEnvelope casebookEnvelope = ReconstructEnvelopeFromHeaders(
            casebookCtx.Response.Headers, casebookCtx.Response.ContentType!, enrollmentRef);
        ExportIntegrityVerificationResult casebookVerify = AsymmetricProtectedExportVerifier.Instance.VerifyDetached(
            casebookBytes, casebookEnvelope, publicPem);
        casebookVerify.IsValid.Should().BeTrue(casebookVerify.FailureReason);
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

    [Fact(DisplayName = "CORE-NFR-710: CoreSignatureReceiptRetentionGuard protects tokens referenced in core.electronic_signature_receipts and fails closed without ITenantDirectory")]
    public async Task CoreSignatureReceiptRetentionGuard_ProtectsReferencedTokens()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync(ct);

        TenantId tenant = TenantId.FromGuid(Guid.CreateVersion7());
        using ServiceProvider sp = new ServiceCollection()
            .AddDbContext<CoreSignatureTokenDbContext>(o => o.UseSqlite(conn))
            .AddSingleton<ITenantDirectory>(new SingleTenantDirectory(tenant))
            .AddSingleton<ISigTokenRetentionGuard, CoreSignatureReceiptRetentionGuard>()
            .BuildServiceProvider();

        using (IServiceScope scope = sp.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CoreSignatureTokenDbContext>();
            await db.Database.EnsureCreatedAsync(ct);
            db.ElectronicSignatureReceipts.Add(new ElectronicSignatureReceiptRecord
            {
                SignatureId = Guid.CreateVersion7(),
                TenantId = new ClinicalTenantId(tenant.Value),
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

        // Fail closed (protect all candidates) when ITenantDirectory is unavailable
        using ServiceProvider noTenantDirSp = new ServiceCollection()
            .AddDbContext<CoreSignatureTokenDbContext>(o => o.UseSqlite(conn))
            .AddSingleton<ISigTokenRetentionGuard, CoreSignatureReceiptRetentionGuard>()
            .BuildServiceProvider();
        IReadOnlySet<string> failClosedIds = await noTenantDirSp
            .GetRequiredService<ISigTokenRetentionGuard>()
            .GetProtectedTokenIdsAsync(["jti-has-receipt", "jti-orphan"], ct);
        failClosedIds.Should().Contain(["jti-has-receipt", "jti-orphan"]);
    }

    [Fact(DisplayName = "CORE-NFR-704: PostgresGxPRecoverySchemaParticipant correlates allocate receipts directly for authorized unblinded callers with redacted output")]
    public async Task AllocateRecoveryParticipant_ReconcilesBlindedReceiptsForUnblindedCallerAndBlocksUnauthorized()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        TenantId tenant = TenantId.FromGuid(Guid.CreateVersion7());
        var clinicalTenant = new ClinicalTenantId(tenant.Value);
        DateTime ts = AuditLogEntry.NormalizeTimestamp(BaseUtc.UtcDateTime);
        string blockHash = AuditLogEntry.ComputeBlockHash(
            "RandomizationAllocation", "ARM-SECRET-42", "CREATE", ts, "rand-svc", 1, """{"arm":"B"}""", string.Empty);

        var dbName = $"alloc-receipt-unit-{Guid.NewGuid():N}";
        using ServiceProvider sp = new ServiceCollection()
            .AddDbContext<TestAllocateAuditDbContext>(o => o.UseInMemoryDatabase(dbName))
            .BuildServiceProvider();

        using (IServiceScope seedScope = sp.CreateScope())
        {
            var db = seedScope.ServiceProvider.GetRequiredService<TestAllocateAuditDbContext>();
            var entry = new AuditLogEntry
            {
                Id = Guid.CreateVersion7(),
                EntityName = "RandomizationAllocation",
                EntityId = "ARM-SECRET-42",
                Action = "CREATE",
                Timestamp = ts,
                UserId = "rand-svc",
                ReasonForChange = "Blinded randomization",
                VersionIndex = 1,
                ChangesJson = """{"arm":"B"}""",
                PredecessorHash = string.Empty,
                BlockHash = blockHash,
            };
            db.AuditLogEntries.Add(entry);
            db.Entry(entry).Property("TenantId").CurrentValue = clinicalTenant;
            await db.SaveChangesAsync(ct);
        }

        var participant = new PostgresGxPRecoverySchemaParticipant<TestAllocateAuditDbContext>(
            sp.GetRequiredService<IServiceScopeFactory>(),
            new GxPProductAuditSchema<TestAllocateAuditDbContext>("allocate"));

        var receipts = new List<ProductWriteReceipt>
        {
            new(tenant, "allocate", "RandomizationAllocation", "ARM-SECRET-42", 1, "CREATE", blockHash),
        };

        // 1. Authorized unblinded caller reconciles against allocate.audit_log_entries even with empty verifiedAuditReferences
        var unblindedCaller = new RecoveryCallerContext(
            new Actor(ActorKind.Person, "unblinded-op"),
            new HashSet<string>(StringComparer.Ordinal) { RecoveryCapabilities.ReconcileCandidate },
            new HashSet<TenantId> { tenant },
            CanAccessBlindedScope: true);
        IReadOnlyList<ProductWriteReceiptReconciliationEntry> unblindedResults =
            await participant.ReconcileWriteReceiptsAsync(unblindedCaller, tenant, receipts, [], ct);
        unblindedResults.Should().ContainSingle();
        unblindedResults[0].HasMatchingAuditTransition.Should().BeTrue(unblindedResults[0].Discrepancy);
        unblindedResults[0].EntityName.Should().Be("[REDACTED]");
        unblindedResults[0].EntityId.Should().Be("[REDACTED]");

        // 2. Unauthorized blinded caller still receives RedactedBlindingAuthorityRequired
        var blindedCaller = new RecoveryCallerContext(
            new Actor(ActorKind.Person, "blinded-op"),
            new HashSet<string>(StringComparer.Ordinal) { RecoveryCapabilities.ReconcileCandidate },
            new HashSet<TenantId> { tenant },
            CanAccessBlindedScope: false);
        IReadOnlyList<ProductWriteReceiptReconciliationEntry> blindedResults =
            await participant.ReconcileWriteReceiptsAsync(blindedCaller, tenant, receipts, [], ct);
        blindedResults.Should().ContainSingle();
        blindedResults[0].HasMatchingAuditTransition.Should().BeFalse();
        blindedResults[0].EntityName.Should().Be("[REDACTED]");
        blindedResults[0].EntityId.Should().Be("[REDACTED]");
        blindedResults[0].Discrepancy.Should().Be(
            "Blinded scope authority is required to reconcile non-empty blinded recovery watermarks (details redacted).");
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
            if (File.Exists(Path.Combine(dir.FullName, "Cadence.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate Cadence.slnx");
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

    private static ProtectedExportSignatureEnvelope ReconstructEnvelopeFromHeaders(
        IHeaderDictionary headers,
        string contentType,
        string subjectRef) =>
        new(
            PayloadSha256: headers[KernelExportEndpoints.ContentSha256Header].ToString(),
            ContentType: contentType,
            SubjectRef: subjectRef,
            GeneratedAtUtc: DateTimeOffset.Parse(headers[KernelExportEndpoints.GeneratedAtHeader].ToString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
            ValidAtUtc: DateTimeOffset.Parse(headers[KernelExportEndpoints.ExportValidAtHeader].ToString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
            KnownAtUtc: DateTimeOffset.Parse(headers[KernelExportEndpoints.ExportKnownAtHeader].ToString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
            Disclosure: headers[KernelExportEndpoints.ExportDisclosureHeader].ToString(),
            HiddenMoreExist: bool.Parse(headers[KernelExportEndpoints.HiddenMoreExistHeader].ToString()),
            KeyId: headers[KernelExportEndpoints.ExportKeyIdHeader].ToString(),
            Algorithm: headers[KernelExportEndpoints.ExportSignatureAlgHeader].ToString(),
            EnvelopeVersion: headers[KernelExportEndpoints.ExportEnvelopeVersionHeader].ToString(),
            SignatureBase64: headers[KernelExportEndpoints.ExportSignatureHeader].ToString());

    private sealed class TestAllocateAuditDbContext(DbContextOptions<TestAllocateAuditDbContext> options)
        : GxPModuleDbContext(options, "allocate")
    {
    }

    private sealed class StubExportNavigator : IKernelNavigator
    {
        public Task<NodeSummary?> ResolveAsync(TenantId tenant, NodeRef node, CancellationToken cancellationToken = default) =>
            Task.FromResult<NodeSummary?>(new NodeSummary(node, node.Kind));

        public Task<IReadOnlyList<ZoomStep>?> GetZoomPathAsync(TenantId tenant, NodeRef node, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ZoomStep>?>([new ZoomStep(node.Kind, node.Kind, node)]);

        public Task<IReadOnlyList<ScopeChild>?> GetChildrenAsync(TenantId tenant, NodeRef node, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ScopeChild>?>([]);
    }

    private sealed class StubExportReader(StudyExportSnapshot studySnapshot, EnrollmentCasebookSnapshot casebookSnapshot)
        : IKernelExportReader
    {
        public Task<StudyExportSnapshot?> ReadStudySnapshotAsync(
            TenantId tenant, StudyId study, DateTimeOffset validAt, DateTimeOffset knownAt, CancellationToken cancellationToken) =>
            Task.FromResult<StudyExportSnapshot?>(studySnapshot);

        public Task<EnrollmentCasebookSnapshot?> ReadEnrollmentCasebookAsync(
            TenantId tenant, EnrollmentId enrollment, DateTimeOffset validAt, DateTimeOffset knownAt, CancellationToken cancellationToken) =>
            Task.FromResult<EnrollmentCasebookSnapshot?>(casebookSnapshot);
    }

    private sealed class StubExportCommandSender : IKernelCommandSender
    {
        public Task<CommandResult<TResult>> SendAsync<TResult>(
            ICommand<TResult> command,
            CommandMetadata? metadata = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(CommandResult<TResult>.Success(default!, BaseUtc, Guid.CreateVersion7()));
    }

    private sealed class StubNodeVisibility : INodeVisibility
    {
        public ValueTask<IReadOnlyDictionary<NodeRef, MaskReason>> MaskAsync(
            TenantId tenant, Actor reader, IReadOnlyCollection<NodeRef> nodes, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyDictionary<NodeRef, MaskReason>>(new Dictionary<NodeRef, MaskReason>());
    }

    private sealed class StubAuthorizationProbe : IAuthorizationProbe
    {
        public ValueTask<AuthorizationDecision> CanIAsync(
            TenantId tenant, Capability capability, NodeRef resource, CancellationToken cancellationToken) =>
            ValueTask.FromResult(AuthorizationDecision.Permit("unit-test"));

        public ValueTask<IReadOnlyList<CommandAvailability>> GetCommandsAsync(
            TenantId tenant, NodeRef resource, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<CommandAvailability>>([]);
    }

    private sealed class UnimplementedReceiptParticipant(string schemaName, bool requiresBlindingAuthority)
        : IRecoverySchemaParticipant
    {
        public string SchemaName => schemaName;

        public bool RequiresBlindingAuthority => requiresBlindingAuthority;

        public Task<SchemaAuditWatermark> CaptureWatermarkAsync(
            System.Data.Common.DbConnection connection,
            System.Data.Common.DbTransaction transaction,
            RecoveryCallerContext caller,
            TenantId tenantId,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<RecoverySchemaReconciliationResult> ReconcileSchemaAsync(
            RecoveryCallerContext caller,
            TenantId tenantId,
            SchemaAuditWatermark? expectedWatermark,
            SignatureReceiptWatermark? expectedSignatureWatermark,
            IReadOnlyList<VerifiedSchemaAuditReference> verifiedAuditReferences,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
