using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.IntegrationTests.Execution;
using Cadence.IntegrationTests.Folio.Ecrf;
using Cadence.Kernel;
using Cadence.Kernel.Api;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Exports;
using Cadence.Kernel.Persistence.Background;
using Cadence.Kernel.Persistence.Evidence;
using Cadence.Kernel.Persistence.Tenancy;
using Cadence.Kernel.References;
using Cadence.Kernel.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Security.Authentication;
using Cadence.Security.Exports;
using Cadence.Testing;
using Cadence.Testing.Security;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

using Npgsql;

using Xunit;

namespace Cadence.IntegrationTests.Kernel;

/// <summary>
/// Live PostgreSQL 18 integration tests for durable detached export signature sidecars
/// (<c>kernel.export_signature_sidecars</c>), forced tenant RLS, insert-only immutability triggers,
/// idempotent inserts, restart durability across fresh hosts, and online dual-mode ZIP verification
/// (<c>CORE-NFR-710</c>, <c>PLAT-NFR-702</c>).
/// </summary>
[Trait("Category", "Integration")]
public sealed class ExportSignatureSidecarPostgresTests(ExecutionFormModulePostgresFixture fixture)
    : IClassFixture<ExecutionFormModulePostgresFixture>
{
    private const string DataManager = "dm@sidecar-durable.test";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        AllowOutOfOrderMetadataProperties = true,
    };

    private readonly KernelCollectionScenario _scenario = new(fixture);

    [Fact(DisplayName = "CORE-NFR-710: PostgresExportSignatureSidecarStore enforces forced RLS, insert-only immutability, and idempotent insert")]
    public async Task SidecarStore_EnforcesForcedRls_InsertOnlyTriggers_AndIdempotentInsert()
    {
        fixture.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;

        TenantId tenantA = TenantId.FromGuid(Guid.CreateVersion7());
        TenantId tenantB = TenantId.FromGuid(Guid.CreateVersion7());
        StudyId studyId = StudyId.FromGuid(Guid.CreateVersion7());
        ArtifactVersionId versionId = ArtifactVersionId.FromGuid(Guid.CreateVersion7());

        DateTimeOffset fixedUtc = new(2026, 12, 30, 14, 0, 0, TimeSpan.Zero);
        var clock = new FixedClock(fixedUtc);
        var store = new PostgresExportSignatureSidecarStore(new KernelConnectionString(fixture.ConnectionString!), clock);

        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var signer = new AsymmetricProtectedExportSigner(ecdsa.ExportPkcs8PrivateKeyPem(), "pg-rls-key-1");
        ProtectedExportSignatureEnvelope original = signer.Sign(new ProtectedExportMetadata(
            PayloadSha256: new string('a', 64),
            ContentType: "application/zip",
            SubjectRef: NodeRef.For(studyId).ToString(),
            GeneratedAtUtc: fixedUtc,
            ValidAtUtc: fixedUtc,
            KnownAtUtc: fixedUtc,
            Disclosure: "blinded",
            HiddenMoreExist: false));

        await store.StoreAsync(tenantA, studyId, versionId, original, ct);

        // 1. Same-tenant read succeeds and preserves exact envelope
        ProtectedExportSignatureEnvelope? fetchedA = await store.TryGetAsync(tenantA, studyId, versionId, ct);
        fetchedA.Should().Be(original);

        // 2. Duplicate StoreAsync for same (tenant_id, study_id, artifact_version_id) is idempotent (ON CONFLICT DO NOTHING)
        ProtectedExportSignatureEnvelope duplicateAttempt = original with { PayloadSha256 = new string('b', 64) };
        await store.StoreAsync(tenantA, studyId, versionId, duplicateAttempt, ct);
        ProtectedExportSignatureEnvelope? afterDuplicate = await store.TryGetAsync(tenantA, studyId, versionId, ct);
        afterDuplicate.Should().Be(original);

        // 3. Cross-tenant read returns null under forced RLS
        ProtectedExportSignatureEnvelope? fetchedB = await store.TryGetAsync(tenantB, studyId, versionId, ct);
        fetchedB.Should().BeNull();

        await using var conn = new NpgsqlConnection(fixture.ConnectionString);
        await conn.OpenAsync(ct);

        // 4. Raw SQL under Tenant B sees 0 rows
        await using (NpgsqlTransaction txB = await conn.BeginTransactionAsync(ct))
        {
            await SetTenantAsync(conn, txB, tenantB, ct);
            await using var countCmd = new NpgsqlCommand(
                "SELECT count(*) FROM kernel.export_signature_sidecars WHERE artifact_version_id = @vid",
                conn,
                txB);
            countCmd.Parameters.AddWithValue("vid", versionId.Value);
            long countForB = (long)(await countCmd.ExecuteScalarAsync(ct))!;
            countForB.Should().Be(0L, "forced RLS must hide Tenant A sidecar rows from Tenant B");
            await txB.RollbackAsync(ct);
        }

        // 5. UPDATE is blocked by insert-only trigger
        await using (NpgsqlTransaction txUpdate = await conn.BeginTransactionAsync(ct))
        {
            await SetTenantAsync(conn, txUpdate, tenantA, ct);
            await using var updateCmd = new NpgsqlCommand(
                "UPDATE kernel.export_signature_sidecars SET disclosure = 'unblinded' WHERE artifact_version_id = @vid",
                conn,
                txUpdate);
            updateCmd.Parameters.AddWithValue("vid", versionId.Value);
            Func<Task> act = async () => await updateCmd.ExecuteNonQueryAsync(ct);
            await act.Should().ThrowAsync<PostgresException>("insert-only trigger must block UPDATE on export_signature_sidecars");
            await txUpdate.RollbackAsync(ct);
        }

        // 6. DELETE is blocked by insert-only trigger
        await using (NpgsqlTransaction txDelete = await conn.BeginTransactionAsync(ct))
        {
            await SetTenantAsync(conn, txDelete, tenantA, ct);
            await using var deleteCmd = new NpgsqlCommand(
                "DELETE FROM kernel.export_signature_sidecars WHERE artifact_version_id = @vid",
                conn,
                txDelete);
            deleteCmd.Parameters.AddWithValue("vid", versionId.Value);
            Func<Task> act = async () => await deleteCmd.ExecuteNonQueryAsync(ct);
            await act.Should().ThrowAsync<PostgresException>("insert-only trigger must block DELETE on export_signature_sidecars");
            await txDelete.RollbackAsync(ct);
        }
    }

    [Fact(DisplayName = "CORE-NFR-710: Streamed study ZIP sidecars survive host restart and verify via online dual-mode POST /exports/verify")]
    public async Task StreamedStudyExports_PersistSidecarsAcrossHostRestart_AndVerifyOnlineDualMode()
    {
        fixture.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;

        string tenantCode = $"T-SID-{Guid.NewGuid():N}"[..16];
        TenantId tenant = TenantId.New();
        await _scenario.Protocol.OkAsync(
            new ProvisionTenant(tenant, tenantCode, "Durable sidecar tenant", KernelProtocolScenario.Key(), KernelProtocolScenario.Reason),
            ct);
        (_, StudyId study) = await _scenario.Protocol.NewStudyAsync(tenant, ct);
        await _scenario.Protocol.OkAsync(
            new IssueGrant(
                tenant,
                GrantId.New(),
                Actor.Person(DataManager),
                "study.export",
                null,
                AuthorityScope.Tenant(),
                SystemClock.Instance.UtcNow.AddMinutes(-5),
                null,
                false,
                KernelProtocolScenario.Key(),
                "Export sidecar test grant"),
            ct);
        string studyRef = NodeRef.For(study).ToString();

        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var sharedHostSigner = new AsymmetricProtectedExportSigner(
            ecdsa.ExportPkcs8PrivateKeyPem(),
            "host-restart-key-1");

        WebApplicationFactory<Cadence.Kernel.Host.Program> CreateHost() =>
            new WebApplicationFactory<Cadence.Kernel.Host.Program>().WithWebHostBuilder(builder => builder
                .UseTestGatewaySecret()
                .UseTestBiometricLivenessKey()
                .UseTestAuditCheckpointKey()
                .UseSetting("ConnectionStrings:cadence", fixture.ConnectionString)
                .ConfigureTestServices(services =>
                {
                    services.RemoveAll<IHostedService>();
                    services.Replace(ServiceDescriptor.Singleton<IProtectedExportSigner>(sharedHostSigner));
                    services.Replace(ServiceDescriptor.Singleton(TestSecurityContext.TestLockCertificateSigner));
                    services.Replace(ServiceDescriptor.Singleton<ILockCertificateSigner>(TestSecurityContext.TestLockCertificateSigner));
                }));

        string[] formats = ["sas_bundle", "r_bundle", "study_archive"];
        var exported = new (string Format, string VersionId, byte[] ZipBytes, int ManifestFileCount)[formats.Length];

        // Host #1 streams the three ZIP export formats
        await using (WebApplicationFactory<Cadence.Kernel.Host.Program> host1 = CreateHost())
        {
            using HttpClient client1 = host1.CreateSignedClient(
                new GatewayIdentity(DataManager, [], [], TenantId: tenantCode));

            for (int i = 0; i < formats.Length; i++)
            {
                using HttpResponseMessage exportRes = await client1.GetAsync(
                    $"/api/v1/kernel/studies/{Uri.EscapeDataString(studyRef)}/exports?format={formats[i]}&lock_filter=all",
                    ct);
                exportRes.StatusCode.Should().Be(HttpStatusCode.OK, $"format {formats[i]} must stream successfully");

                string versionId = exportRes.Headers.GetValues(KernelExportEndpoints.ExportVersionIdHeader).Should().ContainSingle().Subject;
                byte[] zipBytes = await exportRes.Content.ReadAsByteArrayAsync(ct);

                int manifestCount;
                using (var archive = new ZipArchive(new MemoryStream(zipBytes, writable: false), ZipArchiveMode.Read))
                {
                    ZipArchiveEntry? manifestEntry = archive.GetEntry(ProtectedExportCrypto.ManifestEntryName);
                    manifestEntry.Should().NotBeNull();
                    archive.GetEntry(ProtectedExportCrypto.ManifestSignatureEntryName)
                        .Should().BeNull("post-#6808 study ZIPs must keep embedManifestSignature: false");
                    await using Stream ms = await manifestEntry!.OpenAsync(ct);
                    using JsonDocument doc = await JsonDocument.ParseAsync(ms, cancellationToken: ct);
                    manifestCount = doc.RootElement.GetProperty("files").GetArrayLength();
                }

                exported[i] = (formats[i], versionId, zipBytes, manifestCount);
            }
        }

        // Verify all 3 sidecars were durably persisted in PostgreSQL before booting a fresh host
        await using (var conn = new NpgsqlConnection(fixture.ConnectionString))
        {
            await conn.OpenAsync(ct);
            await using NpgsqlTransaction tx = await conn.BeginTransactionAsync(ct);
            await SetTenantAsync(conn, tx, tenant, ct);
            await using var countCmd = new NpgsqlCommand(
                "SELECT count(*) FROM kernel.export_signature_sidecars WHERE study_id = @sid",
                conn,
                tx);
            countCmd.Parameters.AddWithValue("sid", study.Value);
            long persistedCount = (long)(await countCmd.ExecuteScalarAsync(ct))!;
            persistedCount.Should().Be(3L, "all three streamed ZIP exports must persist sidecars in PostgreSQL");
            await tx.RollbackAsync(ct);
        }

        // Boot a brand-new host (fresh DI container) to verify restart durability
        await using WebApplicationFactory<Cadence.Kernel.Host.Program> host2 = CreateHost();
        using HttpClient client2 = host2.CreateSignedClient(
            new GatewayIdentity(DataManager, [], [], TenantId: tenantCode));

        foreach ((string format, string versionId, byte[] zipBytes, int manifestFileCount) in exported)
        {
            using HttpResponseMessage sigRes = await client2.GetAsync(
                $"/api/v1/kernel/studies/{Uri.EscapeDataString(studyRef)}/exports/{Uri.EscapeDataString(versionId)}/signature",
                ct);
            sigRes.StatusCode.Should().Be(HttpStatusCode.OK, $"sidecar for {format} must survive host restart via PostgreSQL");

            KernelProtectedExportSignatureEnvelopeDto? envelopeDto = await sigRes.Content
                .ReadFromJsonAsync<KernelProtectedExportSignatureEnvelopeDto>(Json, ct);
            envelopeDto.Should().NotBeNull();

            using HttpResponseMessage verifyRes = await client2.PostAsJsonAsync(
                "/api/v1/kernel/exports/verify",
                new KernelVerifyProtectedExportRequest(
                    ZipArchiveBase64: Convert.ToBase64String(zipBytes),
                    Envelope: envelopeDto),
                Json,
                ct);
            verifyRes.StatusCode.Should().Be(HttpStatusCode.OK);
            KernelProtectedExportVerificationResponse? verified = await verifyRes.Content
                .ReadFromJsonAsync<KernelProtectedExportVerificationResponse>(Json, ct);
            verified.Should().NotBeNull();
            verified!.IsValid.Should().BeTrue($"{format} ZIP + detached sidecar must verify cleanly ({verified.FailureReason})");
            verified.VerifiedAgainstHostKey.Should().BeTrue();
            verified.VerificationScope.Should().Be(KernelExportVerificationEndpoints.HostConfiguredKeyScope);
            verified.VerifiedFileCount.Should().Be(manifestFileCount);

            // 1-byte tamper detection through online endpoint
            byte[] tampered = [.. zipBytes];
            tampered[tampered.Length / 2] ^= 0x01;
            using HttpResponseMessage tamperRes = await client2.PostAsJsonAsync(
                "/api/v1/kernel/exports/verify",
                new KernelVerifyProtectedExportRequest(
                    ZipArchiveBase64: Convert.ToBase64String(tampered),
                    Envelope: envelopeDto),
                Json,
                ct);
            tamperRes.StatusCode.Should().Be(HttpStatusCode.OK);
            KernelProtectedExportVerificationResponse? tamperBody = await tamperRes.Content
                .ReadFromJsonAsync<KernelProtectedExportVerificationResponse>(Json, ct);
            tamperBody!.IsValid.Should().BeFalse();
            tamperBody.FailureCode.Should().Be("payload_digest_mismatch");
        }
    }

    private static async Task SetTenantAsync(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        TenantId tenant,
        CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("SELECT pg_catalog.set_config(@name, @value, true)", conn, tx);
        cmd.Parameters.AddWithValue("name", TenantIsolationSql.TenantSetting);
        cmd.Parameters.AddWithValue("value", tenant.Value.ToString("D"));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private sealed class FixedClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow => now;
    }
}
