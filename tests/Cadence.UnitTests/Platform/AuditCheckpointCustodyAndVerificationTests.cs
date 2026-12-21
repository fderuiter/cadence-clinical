using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Amazon.S3;
using Amazon.S3.Model;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Kernel;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Persistence.Audit;
using Cadence.Security.Audit;
using Cadence.Security.DependencyInjection;
using Cadence.Storage;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;
using Cadence.Testing.Time;
using Cadence.TestSupport.Database;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

using NSubstitute;

using Xunit;

namespace Cadence.UnitTests.Platform;

/// <summary>
/// Unit tests for independent S3/WORM audit checkpoint custody, fail-closed startup guards,
/// retired key trust store rotation, and Platform host multi-schema checkpoint source + seal verification
/// (<c>PLAT-FEAT-703</c>, <c>CAD-3285</c>).
/// </summary>
[Trait("Category", "Unit")]
public sealed class AuditCheckpointCustodyAndVerificationTests
{
    private static readonly DateTimeOffset BaseUtc = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

    [Fact(DisplayName = "S3WormAuditCheckpointCustodySink publishes canonical JSON with SHA-256 checksum, IfNoneMatch=*, SSE, and Compliance Object Lock")]
    public async Task S3WormSinkPublishesCanonicalJsonWithObjectLockAndChecksums()
    {
        var clock = new FakeClock(BaseUtc);
        var s3 = Substitute.For<IAmazonS3>();
        PutObjectRequest? capturedRequest = null;
        byte[]? capturedPayload = null;

        s3.PutObjectAsync(Arg.Any<PutObjectRequest>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                capturedRequest = callInfo.Arg<PutObjectRequest>();
                using var ms = new MemoryStream();
                capturedRequest.InputStream.CopyTo(ms);
                capturedPayload = ms.ToArray();
                return Task.FromResult(new PutObjectResponse { HttpStatusCode = HttpStatusCode.OK });
            });

        var options = new AuditCheckpointCustodyOptions
        {
            Provider = "s3",
            BucketName = "cadence-worm-custody",
            Region = "us-east-1",
            ServerSideEncryption = "AES256",
            ObjectLockMode = "Compliance",
            RetentionDays = 3650,
        };

        var sink = new S3WormAuditCheckpointCustodySink(s3, options, clock);
        AuditCheckpointEnvelope checkpoint = CreateSignedCheckpoint(out _, out _);

        await sink.PublishAsync(checkpoint, TestContext.Current.CancellationToken);

        sink.IsIndependentDurableCustody.Should().BeTrue();
        sink.ProviderName.Should().Be("s3-worm");
        capturedRequest.Should().NotBeNull();
        capturedRequest!.BucketName.Should().Be("cadence-worm-custody");
        capturedRequest.Key.Should().Be(S3WormAuditCheckpointCustodySink.BuildObjectKey(checkpoint));
        capturedRequest.ContentType.Should().Be("application/json");
        capturedRequest.IfNoneMatch.Should().Be("*");
        capturedRequest.ServerSideEncryptionMethod.Should().Be(ServerSideEncryptionMethod.AES256);
        capturedRequest.ObjectLockMode.Should().Be(ObjectLockMode.Compliance);
        capturedRequest.ObjectLockRetainUntilDate.Should().Be(BaseUtc.AddDays(3650).UtcDateTime);

        byte[] expectedBytes = S3WormAuditCheckpointCustodySink.SerializeCanonicalEnvelope(checkpoint);
        capturedPayload.Should().Equal(expectedBytes);
        byte[] expectedHash = SHA256.HashData(expectedBytes);
        capturedRequest.ChecksumSHA256.Should().Be(Convert.ToBase64String(expectedHash));
        capturedRequest.Metadata[S3WormAuditCheckpointCustodySink.Sha256MetadataKey]
            .Should().Be(Convert.ToHexStringLower(expectedHash));
    }

    [Fact(DisplayName = "S3WormAuditCheckpointCustodySink supports Governance Object Lock mode")]
    public async Task S3WormSinkSupportsGovernanceObjectLockMode()
    {
        var clock = new FakeClock(BaseUtc);
        var s3 = Substitute.For<IAmazonS3>();
        PutObjectRequest? capturedRequest = null;

        s3.PutObjectAsync(Arg.Any<PutObjectRequest>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                capturedRequest = callInfo.Arg<PutObjectRequest>();
                return Task.FromResult(new PutObjectResponse { HttpStatusCode = HttpStatusCode.OK });
            });

        var options = new AuditCheckpointCustodyOptions
        {
            Provider = "minio",
            BucketName = "cadence-worm-custody",
            ServiceUrl = "http://localhost:9000",
            ObjectLockMode = "Governance",
            RetentionDays = 365,
        };

        var sink = new S3WormAuditCheckpointCustodySink(s3, options, clock);
        AuditCheckpointEnvelope checkpoint = CreateSignedCheckpoint(out _, out _);

        await sink.PublishAsync(checkpoint, TestContext.Current.CancellationToken);

        capturedRequest.Should().NotBeNull();
        capturedRequest!.ObjectLockMode.Should().Be(ObjectLockMode.Governance);
        capturedRequest.ObjectLockRetainUntilDate.Should().Be(BaseUtc.AddDays(365).UtcDateTime);
    }

    [Fact(DisplayName = "S3WormAuditCheckpointCustodySink treats 412 PreconditionFailed as idempotent when stored SHA-256 matches")]
    public async Task S3WormSinkTreatsMatching412AsIdempotent()
    {
        var clock = new FakeClock(BaseUtc);
        var s3 = Substitute.For<IAmazonS3>();
        AuditCheckpointEnvelope checkpoint = CreateSignedCheckpoint(out _, out _);
        byte[] canonicalBytes = S3WormAuditCheckpointCustodySink.SerializeCanonicalEnvelope(checkpoint);
        string expectedHex = Convert.ToHexStringLower(SHA256.HashData(canonicalBytes));

        s3.PutObjectAsync(Arg.Any<PutObjectRequest>(), Arg.Any<CancellationToken>())
            .Returns<Task<PutObjectResponse>>(_ => throw new AmazonS3Exception("Precondition failed")
            {
                StatusCode = HttpStatusCode.PreconditionFailed,
                ErrorCode = "PreconditionFailed",
            });

        var headResponse = new GetObjectMetadataResponse { HttpStatusCode = HttpStatusCode.OK };
        headResponse.Metadata.Add(S3WormAuditCheckpointCustodySink.Sha256MetadataKey, expectedHex);
        s3.GetObjectMetadataAsync("cadence-worm-custody", Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(headResponse));

        var sink = new S3WormAuditCheckpointCustodySink(
            s3,
            new AuditCheckpointCustodyOptions { Provider = "s3", BucketName = "cadence-worm-custody" },
            clock);

        Func<Task> act = () => sink.PublishAsync(checkpoint, TestContext.Current.CancellationToken);
        await act.Should().NotThrowAsync();
    }

    [Fact(DisplayName = "S3WormAuditCheckpointCustodySink throws StorageIntegrityException on 412 when stored SHA-256 differs")]
    public async Task S3WormSinkThrowsStorageIntegrityExceptionOn412DigestMismatch()
    {
        var clock = new FakeClock(BaseUtc);
        var s3 = Substitute.For<IAmazonS3>();
        AuditCheckpointEnvelope checkpoint = CreateSignedCheckpoint(out _, out _);

        s3.PutObjectAsync(Arg.Any<PutObjectRequest>(), Arg.Any<CancellationToken>())
            .Returns<Task<PutObjectResponse>>(_ => throw new AmazonS3Exception("Precondition failed")
            {
                StatusCode = HttpStatusCode.PreconditionFailed,
                ErrorCode = "PreconditionFailed",
            });

        var headResponse = new GetObjectMetadataResponse { HttpStatusCode = HttpStatusCode.OK };
        headResponse.Metadata.Add(S3WormAuditCheckpointCustodySink.Sha256MetadataKey, new string('0', 64));
        s3.GetObjectMetadataAsync("cadence-worm-custody", Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(headResponse));

        var sink = new S3WormAuditCheckpointCustodySink(
            s3,
            new AuditCheckpointCustodyOptions { Provider = "s3", BucketName = "cadence-worm-custody" },
            clock);

        Func<Task> act = () => sink.PublishAsync(checkpoint, TestContext.Current.CancellationToken);
        await act.Should().ThrowAsync<StorageIntegrityException>()
            .WithMessage("*conflicting SHA-256*");
    }

    [Fact(DisplayName = "S3WormAuditCheckpointCustodySink treats 412 as idempotent on retry with matching final-digest, returns stored envelope, and rejects conflicting final-digest")]
    public async Task S3WormSinkHandles412FinalDigestRetryIdempotencyAndConflict()
    {
        var clock = new FakeClock(BaseUtc);
        var s3 = Substitute.For<IAmazonS3>();
        AuditCheckpointEnvelope firstAttempt = CreateSignedCheckpoint(out _, out _);
        AuditCheckpointEnvelope retryAttempt = firstAttempt with
        {
            SealedAtUtc = firstAttempt.SealedAtUtc.AddMinutes(5),
            KeyId = "rotated-k2",
            SignatureBase64 = Convert.ToBase64String(new byte[64]),
        };
        byte[] storedCanonicalBytes = S3WormAuditCheckpointCustodySink.SerializeCanonicalEnvelope(firstAttempt);

        s3.PutObjectAsync(Arg.Any<PutObjectRequest>(), Arg.Any<CancellationToken>())
            .Returns<Task<PutObjectResponse>>(_ => throw new AmazonS3Exception("Precondition failed")
            {
                StatusCode = HttpStatusCode.PreconditionFailed,
                ErrorCode = "PreconditionFailed",
            });

        // Simulate a retry where sealed_at_utc/key_id/signature differed (different full-envelope SHA-256),
        // but final-digest and checkpoint-id match the immutable chain state.
        var matchingHead = new GetObjectMetadataResponse { HttpStatusCode = HttpStatusCode.OK };
        matchingHead.Metadata.Add(S3WormAuditCheckpointCustodySink.Sha256MetadataKey, new string('1', 64));
        matchingHead.Metadata.Add(S3WormAuditCheckpointCustodySink.FinalDigestMetadataKey, retryAttempt.FinalDigest);
        matchingHead.Metadata.Add("checkpoint-id", retryAttempt.CheckpointId.ToString("D"));
        s3.GetObjectMetadataAsync("cadence-worm-custody", Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(matchingHead));
        s3.GetObjectAsync("cadence-worm-custody", Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(new GetObjectResponse
            {
                HttpStatusCode = HttpStatusCode.OK,
                ResponseStream = new MemoryStream(storedCanonicalBytes, writable: false),
            }));

        var sink = new S3WormAuditCheckpointCustodySink(
            s3,
            new AuditCheckpointCustodyOptions { Provider = "s3", BucketName = "cadence-worm-custody" },
            clock);

        AuditCheckpointEnvelope reconciled = await sink.PublishAsync(retryAttempt, TestContext.Current.CancellationToken);
        reconciled.SealedAtUtc.Should().Be(firstAttempt.SealedAtUtc);
        reconciled.KeyId.Should().Be(firstAttempt.KeyId);
        reconciled.SignatureBase64.Should().Be(firstAttempt.SignatureBase64);

        // Now simulate a conflicting final-digest at the same (tenant, chain, count) object key -> must throw!
        var conflictingHead = new GetObjectMetadataResponse { HttpStatusCode = HttpStatusCode.OK };
        conflictingHead.Metadata.Add(S3WormAuditCheckpointCustodySink.Sha256MetadataKey, new string('2', 64));
        conflictingHead.Metadata.Add(S3WormAuditCheckpointCustodySink.FinalDigestMetadataKey, new string('e', 64));
        conflictingHead.Metadata.Add("checkpoint-id", retryAttempt.CheckpointId.ToString("D"));
        s3.GetObjectMetadataAsync("cadence-worm-custody", Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(conflictingHead));

        await sink.Invoking(x => x.PublishAsync(retryAttempt, TestContext.Current.CancellationToken))
            .Should().ThrowAsync<StorageIntegrityException>()
            .WithMessage("*conflicting final digest*");
    }

    [Fact(DisplayName = "AuditCheckpointCustodyStartupCheck fails closed in Production when logging sink is active or retention is below 365 days")]
    public async Task StartupCheckFailsClosedOutsideDevelopmentAndTesting()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var loggingSink = Substitute.For<IAuditCheckpointCustodySink>();
        loggingSink.IsIndependentDurableCustody.Returns(false);
        loggingSink.ProviderName.Returns("logging");

        // Development & Testing allow logging sink
        var devCheck = new AuditCheckpointCustodyStartupCheck(loggingSink, new StubHostEnvironment("Development"));
        await devCheck.Invoking(c => c.StartAsync(ct)).Should().NotThrowAsync();

        var testCheck = new AuditCheckpointCustodyStartupCheck(loggingSink, new StubHostEnvironment("Testing"));
        await testCheck.Invoking(c => c.StartAsync(ct)).Should().NotThrowAsync();

        // Production & Staging reject non-durable logging sink
        var prodCheck = new AuditCheckpointCustodyStartupCheck(loggingSink, new StubHostEnvironment("Production"));
        await prodCheck.Invoking(c => c.StartAsync(ct))
            .Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*Independent durable audit checkpoint custody*");

        var stagingCheck = new AuditCheckpointCustodyStartupCheck(loggingSink, new StubHostEnvironment("Staging"));
        await stagingCheck.Invoking(c => c.StartAsync(ct))
            .Should().ThrowAsync<InvalidOperationException>();

        // Production rejects S3 sink with retention < 365 days
        var shortRetentionOptions = new AuditCheckpointCustodyOptions
        {
            Provider = "s3",
            BucketName = "cadence-worm-custody",
            ObjectLockMode = "Compliance",
            RetentionDays = 30,
        };
        var shortSink = new S3WormAuditCheckpointCustodySink(Substitute.For<IAmazonS3>(), shortRetentionOptions, new FakeClock(BaseUtc));
        var shortProdCheck = new AuditCheckpointCustodyStartupCheck(shortSink, new StubHostEnvironment("Production"));
        await shortProdCheck.Invoking(c => c.StartAsync(ct))
            .Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*365*");

        // Production passes with valid S3 WORM sink and >= 365 days retention
        var validOptions = new AuditCheckpointCustodyOptions
        {
            Provider = "s3",
            BucketName = "cadence-worm-custody",
            ObjectLockMode = "Compliance",
            RetentionDays = 3650,
        };
        var validSink = new S3WormAuditCheckpointCustodySink(Substitute.For<IAmazonS3>(), validOptions, new FakeClock(BaseUtc));
        var validProdCheck = new AuditCheckpointCustodyStartupCheck(validSink, new StubHostEnvironment("Production"));
        await validProdCheck.Invoking(c => c.StartAsync(ct)).Should().NotThrowAsync();
    }

    [Fact(DisplayName = "AuditCheckpointTrustStore resolves active and retired keys and rejects invalid JSON/PEMs")]
    public void TrustStoreResolvesActiveAndRetiredKeysAndRejectsMalformedInput()
    {
        (string activePriv, string activePub) = GenerateEcdsaKeyPair();
        (string retiredPriv, string retiredPub) = GenerateEcdsaKeyPair();

        var activeSigner = new AsymmetricAuditCheckpointSigner(activePriv, "audit-key-v2");
        var retiredSigner = new AsymmetricAuditCheckpointSigner(retiredPriv, "audit-key-v1");

        string retiredJson = JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["audit-key-v1"] = retiredPub,
        });

        IConfiguration config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [AuditCheckpointSignerOptions.PrivateKeyPemEnvironmentVariable] = activePriv,
                [AuditCheckpointSignerOptions.PublicKeyPemEnvironmentVariable] = activePub,
                [AuditCheckpointSignerOptions.KeyIdEnvironmentVariable] = "audit-key-v2",
                [AuditCheckpointSignerOptions.RetiredPublicKeysJsonEnvironmentVariable] = retiredJson,
            })
            .Build();

        var services = new ServiceCollection();
        services.AddAuditCheckpointSigning(config);
        using ServiceProvider provider = services.BuildServiceProvider();

        IAuditCheckpointTrustStore trustStore = provider.GetRequiredService<IAuditCheckpointTrustStore>();
        IAuditCheckpointVerifier verifier = provider.GetRequiredService<IAuditCheckpointVerifier>();

        trustStore.TrustedKeyIds.Should().Contain(["audit-key-v2", "audit-key-v1"]);
        trustStore.TryGetPublicKeyPem("audit-key-v2", out string? resolvedActive).Should().BeTrue();
        resolvedActive.Should().Be(activePub);
        trustStore.TryGetPublicKeyPem("audit-key-v1", out string? resolvedRetired).Should().BeTrue();
        resolvedRetired.Should().Be(retiredPub);
        trustStore.TryGetPublicKeyPem("unknown-key", out _).Should().BeFalse();

        var tenantId = TenantId.New();
        AuditCheckpointEnvelope retiredEnvelope = retiredSigner.Sign(
            Guid.CreateVersion7(),
            tenantId,
            $"kernel.audit.{tenantId.Value:D}",
            5,
            new string('a', 64),
            BaseUtc,
            BaseUtc,
            "svc:audit-sealer");

        verifier.VerifySignature(retiredEnvelope, resolvedRetired!, out string? okReason).Should().BeTrue();
        okReason.Should().BeNull();
        verifier.VerifySignature(retiredEnvelope, resolvedActive!, out string? failReason).Should().BeFalse();
        failReason.Should().NotBeNullOrWhiteSpace();

        // Invalid JSON throws ArgumentException
        Action badJson = () => AuditCheckpointSignerOptions.ParseRetiredPublicKeysJson("{not-json");
        badJson.Should().Throw<ArgumentException>();

        // Invalid PEM throws ArgumentException
        Action badPem = () => new AuditCheckpointTrustStore(
            activeSigner,
            new Dictionary<string, string> { ["bad-key"] = "not-a-pem" });
        badPem.Should().Throw<ArgumentException>();
    }

    [Fact(DisplayName = "PlatformProductAuditCheckpointSource redacts allocate failure diagnostics and orders schemas deterministically")]
    public async Task PlatformProductAuditCheckpointSourceOrdersSchemasAndRedactsAllocate()
    {
        using WebApplicationFactory<Cadence.Platform.Host.Program> factory = new WebApplicationFactory<Cadence.Platform.Host.Program>()
            .WithWebHostBuilder(builder => builder
                .UseTestGatewaySecret()
                .UseTestDemographicsKey().UseTestRandomizationKey().UseTestCgtBarcodeKey()
                .UseTestBiometricLivenessKey().UseTestBeaconComprehensionKey()
                .UseTestPostgresConnectionString()
                .UseTestAuditCheckpointCustody()
                .UseSetting("PlatformHost:EnableKernelPersistence", "true")
                .ConfigureTestServices(services =>
                {
                    TestEfServiceProviders.RemoveBackgroundHostedServices(services);
                    services.RemoveAll<IGxPProductAuditVerifier>();
                    services.AddSingleton<IGxPProductAuditVerifier>(
                        new StubSchemaVerifier("vigil", verified: true, count: 4, root: new string('v', 64), failureReason: null));
                    services.AddSingleton<IGxPProductAuditVerifier>(
                        new StubSchemaVerifier("allocate", verified: false, count: 2, root: new string('a', 64), failureReason: "ARM-A Kit#9988 Subject-42 mismatch"));
                }));

        IEnumerable<IAuditCheckpointChainSource> sources = factory.Services.GetServices<IAuditCheckpointChainSource>();
        sources.Should().NotBeEmpty();

        var tenantId = TenantId.New();
        IReadOnlyList<AuditCheckpointChainSnapshot> snapshots = await sources.First()
            .InspectTenantChainsAsync(tenantId, TestContext.Current.CancellationToken);

        snapshots.Select(s => s.SchemaName).Should().Equal("allocate", "vigil");
        snapshots[0].IsIntact.Should().BeFalse();
        snapshots[0].Problem.Should().NotContain("ARM-A").And.NotContain("Kit#9988").And.NotContain("Subject-42");
        snapshots[0].Problem.Should().Contain("Blinded allocate");
        snapshots[1].IsIntact.Should().BeTrue();
        snapshots[1].ChainId.Should().Be($"vigil.audit.{tenantId.Value:D}");
        snapshots[1].EntryCount.Should().Be(4);
    }

    [Fact(DisplayName = "PlatformDurableAuditVerifier fails closed when schema seal verification fails and redacts allocate seal diagnostics")]
    public async Task PlatformDurableAuditVerifierFailsClosedOnTamperedSchemaSealAndRedactsAllocate()
    {
        var tenantGuid = Guid.Parse("55555555-5555-5555-5555-555555555555");
        var inspector = Substitute.For<IKernelAuditChainInspectionService>();

        inspector.InspectAsync(new TenantId(tenantGuid), Arg.Any<CancellationToken>())
            .Returns(new KernelAuditChainInspectionResult(
                IsIntact: true,
                EntriesChecked: 3,
                LatestSealSequence: 3,
                LastHash: new string('k', 64),
                BrokenAtSequence: null,
                Problem: null,
                OrderedEntryHashes: [new string('1', 64), new string('2', 64), new string('3', 64)],
                LatestVerifiedSealSequence: 3,
                LatestSealKeyId: "audit-k1",
                SealSignatureVerified: true));

        inspector.InspectSchemaSealsAsync(new TenantId(tenantGuid), "allocate", 2, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new SchemaSealInspectionResult(
                SchemaName: "allocate",
                IsIntact: false,
                LatestSealSequence: 2,
                SealSignatureVerified: false,
                LatestSealKeyId: "audit-k1",
                Problem: "Seal #2 signature failed for ARM-B Kit-42"));

        using WebApplicationFactory<Cadence.Platform.Host.Program> factory = new WebApplicationFactory<Cadence.Platform.Host.Program>()
            .WithWebHostBuilder(builder => builder
                .UseTestGatewaySecret()
                .UseTestDemographicsKey().UseTestRandomizationKey().UseTestCgtBarcodeKey()
                .UseTestBiometricLivenessKey().UseTestBeaconComprehensionKey()
                .UseTestPostgresConnectionString()
                .UseTestAuditCheckpointCustody()
                .UseSetting("PlatformHost:EnableKernelPersistence", "true")
                .ConfigureTestServices(services =>
                {
                    TestEfServiceProviders.RemoveBackgroundHostedServices(services);
                    services.RemoveAll<IKernelAuditChainInspectionService>();
                    services.AddSingleton(inspector);
                    services.RemoveAll<IGxPProductAuditVerifier>();
                    services.AddSingleton<IGxPProductAuditVerifier>(
                        new StubSchemaVerifier("allocate", verified: true, count: 2, root: new string('a', 64), failureReason: null));
                }));

        IGxPDurableAuditVerifier verifier = factory.Services.GetRequiredService<IGxPDurableAuditVerifier>();
        GxPDurableAuditVerificationResult result = await verifier.VerifyAsync(
            new ClinicalTenantId(tenantGuid),
            cancellationToken: TestContext.Current.CancellationToken);

        result.Verified.Should().BeFalse();
        result.Status.Should().Be(GxPAuditVerificationStatus.Tampered);
        result.FailureReason.Should().Contain("Blinded allocate");
        result.FailureReason.Should().NotContain("ARM-B").And.NotContain("Kit-42");
    }

    private static AuditCheckpointEnvelope CreateSignedCheckpoint(out string privatePem, out string publicPem)
    {
        (privatePem, publicPem) = GenerateEcdsaKeyPair();
        var signer = new AsymmetricAuditCheckpointSigner(privatePem, "audit-k1");
        var tenantId = TenantId.New();
        return signer.Sign(
            Guid.CreateVersion7(),
            tenantId,
            $"kernel.audit.{tenantId.Value:D}",
            12,
            new string('f', 64),
            BaseUtc.AddMinutes(-5),
            BaseUtc,
            "svc:audit-sealer");
    }

    private static (string PrivatePem, string PublicPem) GenerateEcdsaKeyPair()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return (ecdsa.ExportPkcs8PrivateKeyPem(), ecdsa.ExportSubjectPublicKeyInfoPem());
    }

    private sealed class StubHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "Cadence.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class StubSchemaVerifier(
        string schemaName,
        bool verified,
        long count,
        string root,
        string? failureReason) : IGxPProductAuditVerifier
    {
        public string SchemaName => schemaName;

        public Task<GxPSchemaAuditVerificationResult> VerifySchemaAsync(
            ClinicalTenantId tenantId,
            string? entityName = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new GxPSchemaAuditVerificationResult(
                SchemaName: schemaName,
                Verified: verified,
                Status: verified ? GxPAuditVerificationStatus.Verified : GxPAuditVerificationStatus.Tampered,
                VerifiedCount: count,
                SchemaMerkleRootSha256: root,
                FailureReason: failureReason));
    }
}
