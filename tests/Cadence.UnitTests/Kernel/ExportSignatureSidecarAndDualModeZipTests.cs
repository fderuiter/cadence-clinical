using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Api;
using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Exports;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Navigation;
using Cadence.Kernel.References;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;
using Cadence.Cli.Services.Exports;
using Cadence.Security.Exports;

using FluentAssertions;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.UnitTests.Kernel;

/// <summary>
/// Unit tests for dual-mode ZIP archive verification (detached envelope + legacy embedded),
/// online verification endpoint, offline CLI verifier parity, and DI-backed sidecar store wiring
/// (<c>CORE-NFR-710</c>, <c>PLAT-NFR-702</c>).
/// </summary>
[Trait("Category", "Unit")]
public sealed class ExportSignatureSidecarAndDualModeZipTests
{
    private static readonly DateTimeOffset FixedUtc = new(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);

    private static (string PrivatePem, string PublicPem) GenerateKeyPair()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return (ecdsa.ExportPkcs8PrivateKeyPem(), ecdsa.ExportSubjectPublicKeyInfoPem());
    }

    private static byte[] BuildDetachedStudyZip(
        IReadOnlyDictionary<string, byte[]> files,
        IReadOnlyDictionary<string, byte[]>? extraUnlistedEntries = null,
        IReadOnlyDictionary<string, string>? manifestShaOverrides = null)
    {
        var manifestFiles = new List<object>();
        foreach ((string path, byte[] bytes) in files)
        {
            string sha = manifestShaOverrides is not null && manifestShaOverrides.TryGetValue(path, out string? overrideSha)
                ? overrideSha
                : Convert.ToHexStringLower(SHA256.HashData(bytes));
            manifestFiles.Add(new { path, sha256 = sha, size_bytes = bytes.LongLength });
        }

        byte[] manifestBytes = JsonSerializer.SerializeToUtf8Bytes(new { files = manifestFiles });
        using var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteEntry(archive, ProtectedExportCrypto.ManifestEntryName, manifestBytes);
            foreach ((string path, byte[] bytes) in files)
            {
                WriteEntry(archive, path, bytes);
            }

            if (extraUnlistedEntries is not null)
            {
                foreach ((string path, byte[] bytes) in extraUnlistedEntries)
                {
                    WriteEntry(archive, path, bytes);
                }
            }
        }

        return ms.ToArray();
    }

    private static byte[] BuildLegacyEmbeddedSignedZip(AsymmetricProtectedExportSigner signer, string fileName, string content)
    {
        byte[] contentBytes = Encoding.UTF8.GetBytes(content);
        string contentSha = Convert.ToHexStringLower(SHA256.HashData(contentBytes));
        byte[] manifestBytes = JsonSerializer.SerializeToUtf8Bytes(new
        {
            files = new[] { new { path = fileName, sha256 = contentSha, size_bytes = contentBytes.LongLength } },
        });
        string manifestSha = Convert.ToHexStringLower(SHA256.HashData(manifestBytes));
        ProtectedExportSignatureEnvelope sigEnvelope = signer.Sign(new ProtectedExportMetadata(
            manifestSha,
            "application/json; charset=utf-8",
            "study:01960000-0000-7000-8000-000000000001",
            FixedUtc,
            FixedUtc,
            FixedUtc,
            "blinded",
            false));
        byte[] sigBytes = ProtectedExportCrypto.SerializeEnvelopeUtf8(sigEnvelope);

        using var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteEntry(archive, fileName, contentBytes);
            WriteEntry(archive, ProtectedExportCrypto.ManifestEntryName, manifestBytes);
            WriteEntry(archive, ProtectedExportCrypto.ManifestSignatureEntryName, sigBytes);
        }

        return ms.ToArray();
    }

    private static ProtectedExportSignatureEnvelope SignZipBytes(AsymmetricProtectedExportSigner signer, byte[] zipBytes) =>
        signer.Sign(new ProtectedExportMetadata(
            Convert.ToHexStringLower(SHA256.HashData(zipBytes)),
            "application/zip",
            "study:01960000-0000-7000-8000-000000000001",
            FixedUtc,
            FixedUtc,
            FixedUtc,
            "blinded",
            false));

    private static void WriteEntry(ZipArchive archive, string path, byte[] data)
    {
        ZipArchiveEntry entry = archive.CreateEntry(path, CompressionLevel.Optimal);
        using Stream s = entry.Open();
        s.Write(data, 0, data.Length);
    }

    [Fact(DisplayName = "CORE-NFR-710: Dual-mode ZIP verifier validates post-#6808 detached ZIP and detects tampering, unlisted members, and key rotation")]
    public void VerifyZipArchive_DetachedEnvelope_ValidatesMembersAndRejectsTamperingAndUnlistedMembers()
    {
        (string privA, string pubA) = GenerateKeyPair();
        (string privB, string pubB) = GenerateKeyPair();
        var signerA = new AsymmetricProtectedExportSigner(privA, "key-a");
        var verifier = AsymmetricProtectedExportVerifier.Instance;

        var files = new Dictionary<string, byte[]>
        {
            ["data/observations.csv"] = Encoding.UTF8.GetBytes("subject,val\nS1,120\n"),
            ["syntax/load.sas"] = Encoding.UTF8.GetBytes("/* SAS loader */\n"),
        };
        byte[] cleanZip = BuildDetachedStudyZip(files);
        ProtectedExportSignatureEnvelope envelopeA = SignZipBytes(signerA, cleanZip);

        // 1. Valid detached ZIP (seekable stream)
        using (var cleanStream = new MemoryStream(cleanZip, writable: false))
        {
            ExportIntegrityVerificationResult res = verifier.VerifyZipArchive(cleanStream, envelopeA, pubA);
            res.IsValid.Should().BeTrue(res.FailureReason);
            res.VerifiedFileCount.Should().Be(2);
            res.PayloadSha256.Should().Be(envelopeA.PayloadSha256);
        }

        // 2. Valid detached ZIP (non-seekable stream)
        using (var nonSeekable = new NonSeekableReadStream(cleanZip))
        {
            ExportIntegrityVerificationResult res = verifier.VerifyZipArchive(nonSeekable, envelopeA, pubA);
            res.IsValid.Should().BeTrue(res.FailureReason);
            res.VerifiedFileCount.Should().Be(2);
        }

        // 3. Key rotation ring lookup (active + retired) and unknown_key_id rejection
        var ring = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["key-a"] = pubA,
            ["key-b"] = pubB,
        };
        using (var ringStream = new MemoryStream(cleanZip, writable: false))
        {
            ExportIntegrityVerificationResult res = verifier.VerifyZipArchive(ringStream, envelopeA, ring);
            res.IsValid.Should().BeTrue(res.FailureReason);
            res.VerifiedFileCount.Should().Be(2);
        }

        var onlyB = new Dictionary<string, string>(StringComparer.Ordinal) { ["key-b"] = pubB };
        using (var unknownStream = new MemoryStream(cleanZip, writable: false))
        {
            ExportIntegrityVerificationResult res = verifier.VerifyZipArchive(unknownStream, envelopeA, onlyB);
            res.IsValid.Should().BeFalse();
            res.FailureCode.Should().Be("unknown_key_id");
        }

        // 4. 1-byte outer ZIP tamper rejected with payload_digest_mismatch
        byte[] tamperedOuter = [.. cleanZip];
        tamperedOuter[tamperedOuter.Length / 2] ^= 0x01;
        using (var tamperStream = new MemoryStream(tamperedOuter, writable: false))
        {
            ExportIntegrityVerificationResult res = verifier.VerifyZipArchive(tamperStream, envelopeA, pubA);
            res.IsValid.Should().BeFalse();
            res.FailureCode.Should().Be("payload_digest_mismatch");
        }

        // 5. Re-signed ZIP with 1-byte member mismatch against manifest.json rejected with member_digest_mismatch
        byte[] badMemberZip = BuildDetachedStudyZip(
            files,
            manifestShaOverrides: new Dictionary<string, string>
            {
                ["data/observations.csv"] = new string('0', 64),
            });
        ProtectedExportSignatureEnvelope badMemberEnv = SignZipBytes(signerA, badMemberZip);
        using (var badMemberStream = new MemoryStream(badMemberZip, writable: false))
        {
            ExportIntegrityVerificationResult res = verifier.VerifyZipArchive(badMemberStream, badMemberEnv, pubA);
            res.IsValid.Should().BeFalse();
            res.FailureCode.Should().Be("member_digest_mismatch");
            res.FailedEntryPath.Should().Be("data/observations.csv");
        }

        // 6. Re-signed ZIP with unlisted archive member rejected with unlisted_archive_member
        byte[] unlistedZip = BuildDetachedStudyZip(
            files,
            extraUnlistedEntries: new Dictionary<string, byte[]>
            {
                ["rogue.txt"] = Encoding.UTF8.GetBytes("injected"),
            });
        ProtectedExportSignatureEnvelope unlistedEnv = SignZipBytes(signerA, unlistedZip);
        using (var unlistedStream = new MemoryStream(unlistedZip, writable: false))
        {
            ExportIntegrityVerificationResult res = verifier.VerifyZipArchive(unlistedStream, unlistedEnv, pubA);
            res.IsValid.Should().BeFalse();
            res.FailureCode.Should().Be("unlisted_archive_member");
            res.FailedEntryPath.Should().Be("rogue.txt");
        }

        // 7. Legacy embedded-signature ZIP still passes without detached envelope
        var signerB = new AsymmetricProtectedExportSigner(privB, "key-b");
        byte[] legacyZip = BuildLegacyEmbeddedSignedZip(signerB, "study.csv", "a,b\n1,2\n");
        using (var legacyStream = new MemoryStream(legacyZip, writable: false))
        {
            ExportIntegrityVerificationResult res = verifier.VerifyZipArchive(legacyStream, pubB);
            res.IsValid.Should().BeTrue(res.FailureReason);
            res.VerifiedFileCount.Should().Be(1);
        }
    }

    [Fact(DisplayName = "CORE-NFR-710: Online POST /exports/verify supports zip_archive_base64 + envelope and enforces mutual exclusion")]
    public void KernelExportVerificationEndpoint_SupportsDetachedZipAndRejectsInvalidCombinations()
    {
        (string hostPriv, string hostPub) = GenerateKeyPair();
        (string callerPriv, string callerPub) = GenerateKeyPair();
        var hostSigner = new AsymmetricProtectedExportSigner(hostPriv, "host-key-1");
        var callerSigner = new AsymmetricProtectedExportSigner(callerPriv, "caller-key-1");

        var services = new ServiceCollection();
        services.AddSingleton<IProtectedExportSigner>(hostSigner);
        services.AddSingleton<IProtectedExportVerifier>(AsymmetricProtectedExportVerifier.Instance);
        using ServiceProvider sp = services.BuildServiceProvider();

        var ctx = new DefaultHttpContext { RequestServices = sp };
        var actor = new StubCurrentActor();

        byte[] studyZip = BuildDetachedStudyZip(new Dictionary<string, byte[]>
        {
            ["dataset.csv"] = Encoding.UTF8.GetBytes("col\nval\n"),
        });
        ProtectedExportSignatureEnvelope hostEnvelope = SignZipBytes(hostSigner, studyZip);
        ProtectedExportSignatureEnvelope callerEnvelope = SignZipBytes(callerSigner, studyZip);

        // 1. zip_archive_base64 + envelope verified against host key
        var okHostResult = KernelExportVerificationEndpoints.VerifyAsync(
            new KernelVerifyProtectedExportRequest(
                ZipArchiveBase64: Convert.ToBase64String(studyZip),
                Envelope: KernelProtectedExportSignatureEnvelopeDto.From(hostEnvelope)),
            ctx,
            actor);
        var okHost = okHostResult.Result.Should().BeOfType<Ok<KernelProtectedExportVerificationResponse>>().Subject.Value!;
        okHost.IsValid.Should().BeTrue(okHost.FailureReason);
        okHost.VerifiedAgainstHostKey.Should().BeTrue();
        okHost.VerificationScope.Should().Be(KernelExportVerificationEndpoints.HostConfiguredKeyScope);
        okHost.VerifiedFileCount.Should().Be(1);

        // 2. zip_archive_base64 + envelope verified against caller-supplied non-host key
        var okCallerResult = KernelExportVerificationEndpoints.VerifyAsync(
            new KernelVerifyProtectedExportRequest(
                ZipArchiveBase64: Convert.ToBase64String(studyZip),
                Envelope: KernelProtectedExportSignatureEnvelopeDto.From(callerEnvelope),
                PublicKeyPem: callerPub),
            ctx,
            actor);
        var okCaller = okCallerResult.Result.Should().BeOfType<Ok<KernelProtectedExportVerificationResponse>>().Subject.Value!;
        okCaller.IsValid.Should().BeTrue(okCaller.FailureReason);
        okCaller.VerifiedAgainstHostKey.Should().BeFalse();
        okCaller.VerificationScope.Should().Be(KernelExportVerificationEndpoints.CallerSuppliedKeyOnlyScope);

        // 3. zip_archive_base64 + payload_base64 together -> HTTP 400
        var conflictResult = KernelExportVerificationEndpoints.VerifyAsync(
            new KernelVerifyProtectedExportRequest(
                ZipArchiveBase64: Convert.ToBase64String(studyZip),
                PayloadBase64: Convert.ToBase64String("abc"u8.ToArray()),
                Envelope: KernelProtectedExportSignatureEnvelopeDto.From(hostEnvelope)),
            ctx,
            actor);
        conflictResult.Result.Should().BeOfType<ProblemHttpResult>().Subject.StatusCode.Should().Be(StatusCodes.Status400BadRequest);

        // 4. payload_base64 without envelope -> HTTP 400
        var missingEnvResult = KernelExportVerificationEndpoints.VerifyAsync(
            new KernelVerifyProtectedExportRequest(
                PayloadBase64: Convert.ToBase64String("abc"u8.ToArray())),
            ctx,
            actor);
        missingEnvResult.Result.Should().BeOfType<ProblemHttpResult>().Subject.StatusCode.Should().Be(StatusCodes.Status400BadRequest);

        // 5. Legacy embedded-signature ZIP without envelope still passes
        byte[] legacyZip = BuildLegacyEmbeddedSignedZip(hostSigner, "legacy.csv", "x\n1\n");
        var legacyResult = KernelExportVerificationEndpoints.VerifyAsync(
            new KernelVerifyProtectedExportRequest(
                ZipArchiveBase64: Convert.ToBase64String(legacyZip),
                PublicKeyPem: hostPub),
            ctx,
            actor);
        var okLegacy = legacyResult.Result.Should().BeOfType<Ok<KernelProtectedExportVerificationResponse>>().Subject.Value!;
        okLegacy.IsValid.Should().BeTrue(okLegacy.FailureReason);
        okLegacy.VerifiedAgainstHostKey.Should().BeTrue();
    }

    [Fact(DisplayName = "CORE-NFR-710: CliExportVerifier routes ZIPs with --metadata to dual-mode ZIP verification by extension or magic bytes")]
    public void CliExportVerifier_WithMetadataOnZip_ValidatesManifestMembersAndRejectsUnlistedMembers()
    {
        (string privPem, string pubPem) = GenerateKeyPair();
        var signer = new AsymmetricProtectedExportSigner(privPem, "cli-key-1");

        string tempDir = Path.Combine(Path.GetTempPath(), $"cadence-cli-verify-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string pubPath = Path.Combine(tempDir, "export-pub.pem");
            File.WriteAllText(pubPath, pubPem);

            var files = new Dictionary<string, byte[]>
            {
                ["a.csv"] = Encoding.UTF8.GetBytes("k,v\n1,2\n"),
                ["b.csv"] = Encoding.UTF8.GetBytes("k,v\n3,4\n"),
            };
            byte[] cleanZip = BuildDetachedStudyZip(files);
            ProtectedExportSignatureEnvelope cleanEnv = SignZipBytes(signer, cleanZip);

            string zipPath = Path.Combine(tempDir, "study_archive.zip");
            string magicZipPath = Path.Combine(tempDir, "archive_without_ext.bin");
            string sigPath = Path.Combine(tempDir, "export.sig.json");
            File.WriteAllBytes(zipPath, cleanZip);
            File.WriteAllBytes(magicZipPath, cleanZip);
            File.WriteAllBytes(sigPath, ProtectedExportCrypto.SerializeEnvelopeUtf8(cleanEnv));

            // 1. .zip extension routes to dual-mode ZIP verifier and validates all 2 manifest members
            ExportIntegrityVerificationResult zipRes = CliExportVerifier.VerifyFile(zipPath, pubPath, metadataJsonPath: sigPath);
            zipRes.IsValid.Should().BeTrue(zipRes.FailureReason);
            zipRes.VerifiedFileCount.Should().Be(2);

            // 2. PK\x03\x04 magic bytes on non-.zip filename also routes to dual-mode ZIP verifier
            ExportIntegrityVerificationResult magicRes = CliExportVerifier.VerifyFile(magicZipPath, pubPath, metadataJsonPath: sigPath);
            magicRes.IsValid.Should().BeTrue(magicRes.FailureReason);
            magicRes.VerifiedFileCount.Should().Be(2);

            // 3. Re-signed ZIP with unlisted member is rejected by CLI verifier
            byte[] unlistedZip = BuildDetachedStudyZip(
                files,
                extraUnlistedEntries: new Dictionary<string, byte[]>
                {
                    ["extra.txt"] = Encoding.UTF8.GetBytes("unlisted"),
                });
            string unlistedZipPath = Path.Combine(tempDir, "unlisted.zip");
            string unlistedSigPath = Path.Combine(tempDir, "unlisted.sig.json");
            File.WriteAllBytes(unlistedZipPath, unlistedZip);
            File.WriteAllBytes(unlistedSigPath, ProtectedExportCrypto.SerializeEnvelopeUtf8(SignZipBytes(signer, unlistedZip)));

            ExportIntegrityVerificationResult unlistedRes = CliExportVerifier.VerifyFile(unlistedZipPath, pubPath, metadataJsonPath: unlistedSigPath);
            unlistedRes.IsValid.Should().BeFalse();
            unlistedRes.FailureCode.Should().Be("unlisted_archive_member");
            unlistedRes.FailedEntryPath.Should().Be("extra.txt");

            // 4. Plain CSV with --metadata still verifies via VerifyDetached
            byte[] csvBytes = Encoding.UTF8.GetBytes("subject,age\nS1,42\n");
            string csvPath = Path.Combine(tempDir, "study.csv");
            string csvSigPath = Path.Combine(tempDir, "study.csv.sig.json");
            File.WriteAllBytes(csvPath, csvBytes);
            ProtectedExportSignatureEnvelope csvEnv = signer.Sign(new ProtectedExportMetadata(
                Convert.ToHexStringLower(SHA256.HashData(csvBytes)),
                "text/csv; charset=utf-8",
                "study:01960000-0000-7000-8000-000000000001",
                FixedUtc,
                FixedUtc,
                FixedUtc,
                "blinded",
                false));
            File.WriteAllBytes(csvSigPath, ProtectedExportCrypto.SerializeEnvelopeUtf8(csvEnv));

            ExportIntegrityVerificationResult csvRes = CliExportVerifier.VerifyFile(csvPath, pubPath, metadataJsonPath: csvSigPath);
            csvRes.IsValid.Should().BeTrue(csvRes.FailureReason);
            csvRes.VerifiedFileCount.Should().Be(1);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact(DisplayName = "CORE-NFR-710: StreamStudyExportAsync and GetStudyExportSignatureAsync use DI-registered IExportSignatureSidecarStore")]
    public async Task ExportEndpoints_UseRegisteredSidecarStoreFromDi()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        TenantId tenant = TenantId.FromGuid(Guid.CreateVersion7());
        StudyId studyId = StudyId.FromGuid(Guid.CreateVersion7());
        NodeRef studyNode = NodeRef.For(studyId);
        (string privPem, string pubPem) = GenerateKeyPair();
        var signer = new AsymmetricProtectedExportSigner(privPem, "di-store-key-1");
        var customStore = new InMemoryTestSidecarStore();

        var services = new ServiceCollection();
        services.AddSingleton<IProtectedExportSigner>(signer);
        services.AddSingleton<IExportSignatureSidecarStore>(customStore);
        using ServiceProvider sp = services.BuildServiceProvider();

        var snapshot = new StudyExportSnapshot(
            studyId,
            "PROTO-DI",
            "DI Sidecar Study",
            "Phase II",
            FixedUtc,
            FixedUtc,
            [],
            [],
            [],
            [],
            [],
            [],
            [],
            []);

        var exportCtx = new DefaultHttpContext { RequestServices = sp };
        KernelRequestTenant.Set(exportCtx, tenant);
        await using var exportBody = new MemoryStream();
        exportCtx.Response.Body = exportBody;

        await KernelExportEndpoints.StreamStudyExportAsync(
            studyNode.ToString(),
            format: "r_bundle",
            lockFilter: "all",
            asOf: null,
            validAt: null,
            knownAt: null,
            exportCtx,
            new StubNavigator(),
            new StubExportReader(snapshot),
            new StubCommandSender(FixedUtc),
            new AllVisible(),
            new AlwaysPermittedProbe(),
            new StubCurrentActor(),
            new FixedClock(FixedUtc),
            ct);

        string versionId = exportCtx.Response.Headers[KernelExportEndpoints.ExportVersionIdHeader].ToString();
        versionId.Should().NotBeNullOrWhiteSpace();
        customStore.StoreCallCount.Should().Be(1);

        // Prove the process-local fallback was never written to and retrieval uses the DI-registered store
        KernelExportSignatureSidecarStore.Shared
            .TryGet(tenant, studyId, ArtifactVersionId.FromGuid(Guid.Parse(versionId)), out _)
            .Should().BeFalse("DI-registered sidecar store must be used instead of process-local fallback");

        var sigCtx = new DefaultHttpContext { RequestServices = sp };
        KernelRequestTenant.Set(sigCtx, tenant);
        await using var sigBody = new MemoryStream();
        sigCtx.Response.Body = sigBody;

        IResult sigResult = await KernelExportSignatureSidecarStore.GetStudyExportSignatureAsync(
            studyNode.ToString(),
            versionId,
            sigCtx,
            new StubNavigator(),
            new AllVisible(),
            new AlwaysPermittedProbe(),
            new StubCurrentActor(),
            ct);
        await sigResult.ExecuteAsync(sigCtx);

        sigCtx.Response.StatusCode.Should().Be(StatusCodes.Status200OK);
        ProtectedExportSignatureEnvelope? retrieved = ProtectedExportCrypto.DeserializeEnvelope(sigBody.ToArray());
        retrieved.Should().NotBeNull();

        using var zipStream = new MemoryStream(exportBody.ToArray(), writable: false);
        ExportIntegrityVerificationResult verify = AsymmetricProtectedExportVerifier.Instance
            .VerifyZipArchive(zipStream, retrieved!, pubPem);
        verify.IsValid.Should().BeTrue(verify.FailureReason);
        verify.VerifiedFileCount.Should().BeGreaterThan(0);
    }

    private sealed class NonSeekableReadStream(byte[] bytes) : Stream
    {
        private readonly MemoryStream _inner = new(bytes, writable: false);
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => _inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _inner.Dispose();
            }

            base.Dispose(disposing);
        }
    }

    private sealed class InMemoryTestSidecarStore : IExportSignatureSidecarStore
    {
        private readonly ConcurrentDictionary<(TenantId, StudyId, ArtifactVersionId), ProtectedExportSignatureEnvelope> _map = new();
        public int StoreCallCount { get; private set; }

        public Task StoreAsync(TenantId tenant, StudyId studyId, ArtifactVersionId versionId, ProtectedExportSignatureEnvelope envelope, CancellationToken cancellationToken = default)
        {
            StoreCallCount++;
            _map.TryAdd((tenant, studyId, versionId), envelope);
            return Task.CompletedTask;
        }

        public Task<ProtectedExportSignatureEnvelope?> TryGetAsync(TenantId tenant, StudyId studyId, ArtifactVersionId versionId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_map.TryGetValue((tenant, studyId, versionId), out var env) ? env : null);
    }

    private sealed class FixedClock(DateTimeOffset now) : IClock { public DateTimeOffset UtcNow => now; }
    private sealed class StubCurrentActor : ICurrentActor { public Actor? Actor => new(ActorKind.Person, "qa-reviewer"); }
    private sealed class StubNavigator : IKernelNavigator
    {
        public Task<NodeSummary?> ResolveAsync(TenantId tenant, NodeRef node, CancellationToken cancellationToken = default) =>
            Task.FromResult<NodeSummary?>(new NodeSummary(node, node.Kind));
        public Task<IReadOnlyList<ZoomStep>?> GetZoomPathAsync(TenantId tenant, NodeRef node, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ZoomStep>?>([new ZoomStep(node.Kind, node.Kind, node)]);
        public Task<IReadOnlyList<ScopeChild>?> GetChildrenAsync(TenantId tenant, NodeRef node, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ScopeChild>?>([]);
    }

    private sealed class StubExportReader(StudyExportSnapshot snapshot) : IKernelExportReader
    {
        public Task<StudyExportSnapshot?> ReadStudySnapshotAsync(TenantId tenant, StudyId study, DateTimeOffset validAt, DateTimeOffset knownAt, CancellationToken cancellationToken) =>
            Task.FromResult<StudyExportSnapshot?>(snapshot with { ValidAt = validAt, KnownAt = knownAt });
        public Task<EnrollmentCasebookSnapshot?> ReadEnrollmentCasebookAsync(TenantId tenant, EnrollmentId enrollment, DateTimeOffset validAt, DateTimeOffset knownAt, CancellationToken cancellationToken) =>
            Task.FromResult<EnrollmentCasebookSnapshot?>(null);
    }

    private sealed class StubCommandSender(DateTimeOffset now) : IKernelCommandSender
    {
        public Task<CommandResult<TResult>> SendAsync<TResult>(ICommand<TResult> command, CommandMetadata? metadata = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(CommandResult<TResult>.Success(default!, now, Guid.CreateVersion7()));
    }

    private sealed class AllVisible : INodeVisibility
    {
        public ValueTask<IReadOnlyDictionary<NodeRef, MaskReason>> MaskAsync(TenantId tenant, Actor reader, IReadOnlyCollection<NodeRef> nodes, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyDictionary<NodeRef, MaskReason>>(new Dictionary<NodeRef, MaskReason>());
    }

    private sealed class AlwaysPermittedProbe : IAuthorizationProbe
    {
        public ValueTask<AuthorizationDecision> CanIAsync(TenantId tenant, Capability capability, NodeRef resource, CancellationToken cancellationToken) =>
            ValueTask.FromResult(AuthorizationDecision.Permit("unit-test"));
        public ValueTask<IReadOnlyList<CommandAvailability>> GetCommandsAsync(TenantId tenant, NodeRef resource, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<CommandAvailability>>([]);
    }
}
