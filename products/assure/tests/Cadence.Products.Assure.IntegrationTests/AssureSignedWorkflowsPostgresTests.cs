using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Signatures;
using Cadence.Database.Audit;
using Cadence.Database.Tenancy;
using Cadence.Products.Assure.Contracts;
using Cadence.Products.Assure.Endpoints;
using Cadence.Products.Assure.Persistence;
using Cadence.Testing;
using Cadence.Testing.Security;
using Cadence.TestSupport.Hosting;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Xunit;

namespace Cadence.Products.Assure.IntegrationTests;

/// <summary>
/// Live PostgreSQL integration tests proving Part 11 JTI-bound Core signature receipts,
/// cryptographic inspection binder verification, <c>KT001</c> append-only trigger enforcement,
/// and atomic transaction rollback on write failure for Cadence Assure.
/// </summary>
[Trait("Category", "Integration")]
public sealed class AssureSignedWorkflowsPostgresTests(AssurePostgresFixture fixture) : IClassFixture<AssurePostgresFixture>
{
    private static readonly JsonSerializerOptions SnakeCaseJson = AssurePostgresFixture.SnakeCaseJson;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    [KernelRule("K-PROV-1")]
    [KernelRule("K-TRUTH-1")]
    public async Task AssureSignedWorkflows_PersistJtiBoundCoreReceipts_VerifyBinderCryptographically_AndRollBackAtomicallyOnWriteFailure()
    {
        fixture.SkipIfUnavailable();
        string adminConn = fixture.AdminDatabaseConnectionString!;

        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        await AssurePostgresFixture.RegisterCanonicalTenantAsync(adminConn, tenantKey, Ct);

        var kernelLock = new AssurePostgresFixture.TestKernelLockState();
        var admin = TestSecurityContext.Identity("assure-part11-01", "sysadmin") with { TenantId = tenantKey.ToString() };

        await using SingleProductTestHost host = await AssurePostgresFixture.StartHostAsync(adminConn, kernelLock, cancellationToken: Ct);
        AssurePostgresFixture.GrantAllAssureCapabilities(host.Services, tenantKey, admin.UserId, studyKey);
        using HttpClient adminClient = host.CreateSignedClient(admin);

        // 1. Assemble inspection binder with X-Sig-Token -> durable Core receipt with matching jti.
        string binderSigToken = TestSecurityContext.CreateSigToken(admin.UserId, "/api/v1/assure/inspection-binder", "ATTEST_INSPECTION_BINDER");
        string binderJti = ExtractJwtJti(binderSigToken);
        InspectionBinderSummary binderSummary;
        using (var binderReq = AssurePostgresFixture.CreateJsonRequest(
            HttpMethod.Post,
            "/api/v1/assure/inspection-binder",
            new AssureEndpoints.InspectionBinderRequest(tenantKey, studyKey, "Dr. QA Lead", "FDA pre-inspection binder", "ONCO-901"),
            reason: "Assemble Part 11 inspection binder",
            idempotencyKey: "binder-p11-001",
            sigToken: binderSigToken))
        {
            HttpResponseMessage resp = await adminClient.SendAsync(binderReq, Ct);
            string body = await resp.Content.ReadAsStringAsync(Ct);
            resp.StatusCode.Should().Be(HttpStatusCode.OK, body);
            binderSummary = JsonSerializer.Deserialize<InspectionBinderSummary>(body, SnakeCaseJson)!;
        }

        (await GetSignatureTokenIdForReceiptAsync(adminConn, Guid.Parse(binderSummary.SignatureReceiptId), Ct))
            .Should().Be(binderJti, "inspection binder Core receipt must bind the consumed X-Sig-Token jti");

        // Verify intact binder via HTTP endpoint.
        InspectionBinderVerificationResult? intactVerify = await adminClient.GetFromJsonAsync<InspectionBinderVerificationResult>(
            $"/api/v1/assure/inspection-binders/{binderSummary.BinderId:D}/verify", SnakeCaseJson, Ct);
        intactVerify.Should().NotBeNull();
        intactVerify!.Verified.Should().BeTrue(
            "intact binder should verify (FailureReason={0}, Pdf={1}, Sig={2}, Merkle={3}, Anchor={4}, Manifest={5})",
            intactVerify.FailureReason,
            intactVerify.PdfSha256Valid,
            intactVerify.SignatureReceiptValid,
            intactVerify.MerkleProofsValid,
            intactVerify.KernelSealAnchorValid,
            intactVerify.CsaManifestValid);
        intactVerify.PdfSha256Valid.Should().BeTrue();
        intactVerify.CsaManifestValid.Should().BeTrue();
        intactVerify.SignatureReceiptValid.Should().BeTrue();
        intactVerify.MerkleProofsValid.Should().BeTrue();

        // Confirm KT001 append-only trigger on assure.inspection_binders remains intact after additive migration.
        await using (var pg = new NpgsqlConnection(adminConn))
        {
            await pg.OpenAsync(Ct);
            await using var mutate = new NpgsqlCommand(
                "UPDATE assure.inspection_binders SET \"ReasonForChange\" = 'tamper' WHERE \"Id\" = @id",
                pg);
            mutate.Parameters.AddWithValue("id", binderSummary.BinderId);
            Func<Task> attempt = async () => { await mutate.ExecuteNonQueryAsync(Ct); };
            (await attempt.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be("KT001");
        }

        // 2. Release disposition with X-Sig-Token -> durable Core receipt with matching jti.
        string dispSigToken = TestSecurityContext.CreateSigToken(admin.UserId, "/api/v1/assure/release-dispositions", "ATTEST_RELEASE_DISPOSITION");
        string dispJti = ExtractJwtJti(dispSigToken);
        ReleaseDispositionSummary dispSummary;
        using (var dispReq = AssurePostgresFixture.CreateJsonRequest(
            HttpMethod.Post,
            "/api/v1/assure/release-dispositions",
            new ReleaseDispositionRequest(
                tenantKey,
                studyKey,
                "REV-2026.2",
                "High",
                "All validation evidence verified",
                "Residual risk acceptable",
                RequiredActivitiesSatisfied: true,
                LinkedCapaIds: null,
                LinkedKriEvaluationIds: null,
                ReasonForChange: "Approve release"),
            reason: "Approve release disposition",
            idempotencyKey: "disp-p11-001",
            sigToken: dispSigToken))
        {
            HttpResponseMessage resp = await adminClient.SendAsync(dispReq, Ct);
            resp.StatusCode.Should().Be(HttpStatusCode.OK);
            dispSummary = (await resp.Content.ReadFromJsonAsync<ReleaseDispositionSummary>(SnakeCaseJson, Ct))!;
        }

        dispSummary.SignatureReceiptId.Should().NotBeNullOrWhiteSpace();
        (await GetSignatureTokenIdForReceiptAsync(adminConn, Guid.Parse(dispSummary.SignatureReceiptId!), Ct))
            .Should().Be(dispJti, "release disposition Core receipt must bind the consumed X-Sig-Token jti");

        // 3. Study lock with X-Sig-Token -> durable Core receipt with matching jti.
        string lockSigToken = TestSecurityContext.CreateSigToken(admin.UserId, "/api/v1/assure/lock", "LOCK_STUDY_DATABASE");
        string lockJti = ExtractJwtJti(lockSigToken);
        using (var lockReq = AssurePostgresFixture.CreateJsonRequest(
            HttpMethod.Post,
            "/api/v1/assure/lock",
            new AssureEndpoints.StudyLockRequest(tenantKey, studyKey, "Dr. QA Lead", "Final study lock"),
            reason: "Final study lock",
            idempotencyKey: "lock-p11-001",
            sigToken: lockSigToken))
        {
            HttpResponseMessage resp = await adminClient.SendAsync(lockReq, Ct);
            resp.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        (await CountReceiptsForTokenAsync(adminConn, tenantKey, lockJti, "LOCK_STUDY_DATABASE", Ct))
            .Should().Be(1L, "study lock Core receipt must be persisted atomically with the consumed X-Sig-Token jti");

        // 4. Deleting the Core receipt row must cause VerifyInspectionBinderAsync to fail closed.
        await using (var pg = new NpgsqlConnection(adminConn))
        {
            await pg.OpenAsync(Ct);
            await using var del = new NpgsqlCommand(
                "DELETE FROM core.electronic_signature_receipts WHERE \"SignatureId\" = @id",
                pg);
            del.Parameters.AddWithValue("id", Guid.Parse(binderSummary.SignatureReceiptId));
            await del.ExecuteNonQueryAsync(Ct);
        }

        InspectionBinderVerificationResult? missingReceiptVerify = await adminClient.GetFromJsonAsync<InspectionBinderVerificationResult>(
            $"/api/v1/assure/inspection-binders/{binderSummary.BinderId:D}/verify", SnakeCaseJson, Ct);
        missingReceiptVerify.Should().NotBeNull();
        missingReceiptVerify!.Verified.Should().BeFalse("missing Core signature receipt must fail binder verification");
        missingReceiptVerify.SignatureReceiptValid.Should().BeFalse();

        // 5. Atomic rollback: a write failure inside ExecuteGxPProductWriteAsync must roll back the enlisted Core signature receipt (zero orphaned receipts).
        string rollbackJti = $"jti-rollback-{Guid.NewGuid():N}";
        await using (AsyncServiceScope scope = host.Services.CreateAsyncScope())
        {
            using IDisposable tenantBinding = scope.ServiceProvider
                .GetRequiredService<ITenantScope>()
                .Bind(tenantKey.Value);
            using IDisposable actorBinding = AmbientAuditActorScope.BeginScope(
                "svc:assure-rollback-test",
                "Duplicate binder code rollback test");
            AssureDbContext db = scope.ServiceProvider.GetRequiredService<AssureDbContext>();
            IGxPESignatureService sigService = scope.ServiceProvider.GetRequiredService<IGxPESignatureService>();
            Func<Task> failingWrite = () => db.ExecuteGxPProductWriteAsync<Guid>(_ =>
            {
                sigService.Sign(new GxPSignatureRequest(
                    tenantKey,
                    admin.UserId,
                    "Dr. QA Lead",
                    "ATTEST_INSPECTION_BINDER",
                    "AssureInspectionBinder",
                    Guid.CreateVersion7().ToString("D"),
                    1,
                    new string('a', 64),
                    "Simulated write failure",
                    rollbackJti));

                // Trigger a unique-constraint failure on (tenant_id, study_key, BinderCode) using existing ASSU-BND-0001.
                db.InspectionBinders.Add(new AssureInspectionBinder
                {
                    Id = Guid.CreateVersion7(),
                    TenantId = tenantKey,
                    StudyKey = studyKey,
                    BinderCode = binderSummary.BinderCode,
                    StudyCode = "ONCO-901",
                    Format = "PDF/A-2b",
                    MerkleRootSha256 = new string('a', 64),
                    BinderDigestSha256 = new string('b', 64),
                    PdfContentBytes = [0x25, 0x50, 0x44, 0x46],
                    MerkleProofsJson = "[]",
                    CasebookDigestsJson = "[]",
                    CsaManifestJson = "{}",
                    ManifestDigestSha256 = new string('c', 64),
                    SignerActorId = admin.UserId,
                    SignerDisplayName = "Dr. QA Lead",
                    SignatureReceiptId = Guid.CreateVersion7().ToString("D"),
                    SignatureHash = new string('d', 64),
                    SignatureKeyId = "v1",
                    SignatureTokenId = rollbackJti,
                    AuditBlockHash = new string('e', 64),
                    AssembledAtUtc = DateTimeOffset.UnixEpoch,
                    CreatedAt = DateTime.UnixEpoch,
                    CreatedBy = admin.UserId,
                    ReasonForChange = "Duplicate binder code rollback test",
                    VersionIndex = 1,
                });
                return Task.FromResult(Guid.Empty);
            }, Ct);

            await failingWrite.Should().ThrowAsync<DbUpdateException>();
        }

        (await CountReceiptsForTokenAsync(adminConn, tenantKey, rollbackJti, "ATTEST_INSPECTION_BINDER", Ct))
            .Should().Be(0L, "failed product write transaction must roll back the enlisted Core signature receipt with zero orphans");
    }

    private static string ExtractJwtJti(string jwt)
    {
        string[] parts = jwt.Split('.');
        parts.Length.Should().Be(3);
        string payload = parts[1].Replace('-', '+').Replace('_', '/');
        int mod = payload.Length % 4;
        if (mod > 0)
        {
            payload = payload.PadRight(payload.Length + (4 - mod), '=');
        }

        byte[] jsonBytes = Convert.FromBase64String(payload);
        using JsonDocument doc = JsonDocument.Parse(jsonBytes);
        return doc.RootElement.GetProperty("jti").GetString()!;
    }

    private static async Task<string?> GetSignatureTokenIdForReceiptAsync(string connection, Guid signatureId, CancellationToken ct)
    {
        await using var pg = new NpgsqlConnection(connection);
        await pg.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(
            "SELECT \"SignatureTokenId\" FROM core.electronic_signature_receipts WHERE \"SignatureId\" = @id",
            pg);
        cmd.Parameters.AddWithValue("id", signatureId);
        object? result = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return result as string;
    }

    private static async Task<long> CountReceiptsForTokenAsync(
        string connection,
        ClinicalTenantId tenantKey,
        string signatureTokenId,
        string intent,
        CancellationToken ct)
    {
        await using var pg = new NpgsqlConnection(connection);
        await pg.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(
            "SELECT COUNT(*) FROM core.electronic_signature_receipts WHERE tenant_id = @tenant AND \"SignatureTokenId\" = @token AND \"Intent\" = @intent",
            pg);
        cmd.Parameters.AddWithValue("tenant", tenantKey.Value);
        cmd.Parameters.AddWithValue("token", signatureTokenId);
        cmd.Parameters.AddWithValue("intent", intent);
        return (long)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
    }
}
