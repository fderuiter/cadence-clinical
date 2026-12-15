using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Signatures;
using Cadence.IntegrationTests.Database;
using Cadence.Products.Allocate.Persistence;
using Cadence.Products.Assure;
using Cadence.Products.Assure.Contracts;
using Cadence.Products.Assure.Endpoints;
using Cadence.Products.Assure.Persistence;
using Cadence.Products.Atlas.Persistence;
using Cadence.Products.Beacon.Persistence;
using Cadence.Products.Blueprint.Persistence;
using Cadence.Products.Folio.Persistence;
using Cadence.Products.Lens.Persistence;
using Cadence.Products.Vigil.Persistence;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Npgsql;

using Xunit;

namespace Cadence.IntegrationTests.Assure;

/// <summary>
/// Integration tests for <see cref="AssureModule"/> hosted in <c>Cadence.Platform.Host</c> against
/// real PostgreSQL, verifying fail-closed authorization, <c>CanAccessStudy</c>, <c>X-Change-Reason</c>,
/// durable <c>Idempotency-Key</c>, CAPA close route, Core lock delegation, Wave 2 KRI + Release Disposition,
/// and cross-restart PostgreSQL durability.
/// </summary>
[Trait("Category", "Integration")]
public sealed class AssureModuleIntegrationTests(ThrowawayPostgresDatabase database) : IClassFixture<ThrowawayPostgresDatabase>
{
    private const string NonLiveConnection = "Host=localhost;Port=5432;Database=cadence_test;Username=cadence_test";
    private static readonly JsonSerializerOptions SnakeCaseJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task AssureEndpoints_FailClosedForAnonymous_UnassignedStudy_AndMissingChangeReason()
    {
        await using var factory = CreateFactory(NonLiveConnection, new TestKernelLockState());
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();

        var request = new CtqFactorRegistration(
            tenantKey,
            studyKey,
            "CTQ-UNAUTH",
            "Unauthorized CtQ",
            "Critical",
            "0%",
            "Unauthorized attempt");

        using HttpClient anonymousClient = factory.CreateClient();
        HttpResponseMessage anonymousResponse = await anonymousClient.PostAsJsonAsync("/api/v1/assure/ctq", request, SnakeCaseJson, Ct);
        anonymousResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Caller lacks assure.ctq.write capability -> 403.
        var nonPrivileged = TestSecurityContext.Identity("cra-no-assure", "CRA") with { TenantId = tenantKey.ToString() };
        using HttpClient craClient = factory.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(nonPrivileged));
        using (var req = CreateJsonRequest(HttpMethod.Post, "/api/v1/assure/ctq", request, reason: "Attempt"))
        {
            HttpResponseMessage forbiddenResponse = await craClient.SendAsync(req, Ct);
            forbiddenResponse.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        // Caller has capability, but is NOT assigned to target study -> CanAccessStudy returns 403.
        var outsideStudy = TestSecurityContext.Identity("qa-other-study", "sysadmin") with
        {
            TenantId = tenantKey.ToString(),
            StudyIds = [ClinicalStudyId.New().ToString()],
            SiteIds = ["*"],
        };
        factory.Services.GetRequiredService<IGxPAuthorityStore>().Grant(tenantKey, outsideStudy.UserId, "assure.ctq.write");
        using HttpClient outsideClient = factory.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(outsideStudy));
        using (var req = CreateJsonRequest(HttpMethod.Post, "/api/v1/assure/ctq", request, reason: "Wrong study"))
        {
            HttpResponseMessage studyForbidden = await outsideClient.SendAsync(req, Ct);
            studyForbidden.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        // Caller has capability and study access, but omits X-Change-Reason -> 400.
        var admin = TestSecurityContext.Identity("qa-missing-reason", "sysadmin") with { TenantId = tenantKey.ToString() };
        factory.Services.GetRequiredService<IGxPAuthorityStore>().Grant(tenantKey, admin.UserId, "assure.ctq.write", studyKey.ToString());
        using HttpClient adminClient = factory.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(admin));
        HttpResponseMessage missingReasonResp = await adminClient.PostAsJsonAsync("/api/v1/assure/ctq", request, SnakeCaseJson, Ct);
        missingReasonResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-PROV-1")]
    [KernelRule("K-SCOPE-1")]
    public async Task AssureEndpoints_PostgresDurableLifecycle_Idempotency_CapaClose_LockDelegation_Kri_Disposition_AndRestartDurability()
    {
        database.SkipIfUnavailable();
        string adminConn = database.AdminDatabaseConnectionString!;
        await MigrateAsync(adminConn, Ct);

        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        await RegisterCanonicalTenantAsync(adminConn, tenantKey, Ct);

        var kernelLock = new TestKernelLockState();
        var admin = TestSecurityContext.Identity("assure-admin-01", "sysadmin") with { TenantId = tenantKey.ToString() };

        Guid createdCtqId;
        Guid createdCapaId;
        Guid createdKriPolicyId;
        Guid createdEvaluationId;
        Guid createdDispositionId;

        await using (var factory = CreateFactory(adminConn, kernelLock))
        {
            GrantAllAssureCapabilities(factory.Services, tenantKey, admin.UserId, studyKey);
            using HttpClient adminClient = factory.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(admin));

            // 1. Register CtQ with durable Idempotency-Key -> replay returns identical FactorId without duplicate row.
            var ctqPayload = new CtqFactorRegistration(tenantKey, studyKey, "CTQ-001", "Primary endpoint", "Critical", "<= 1%", "Initial CtQ");
            using (var req1 = CreateJsonRequest(HttpMethod.Post, "/api/v1/assure/ctq", ctqPayload, reason: "Register CtQ", idempotencyKey: "ctq-idem-001"))
            {
                HttpResponseMessage resp1 = await adminClient.SendAsync(req1, Ct);
                string body1 = await resp1.Content.ReadAsStringAsync(Ct);
                resp1.StatusCode.Should().Be(HttpStatusCode.OK, body1);
                CtqFactorSummary? ctq1 = JsonSerializer.Deserialize<CtqFactorSummary>(body1, SnakeCaseJson);
                ctq1.Should().NotBeNull();
                createdCtqId = ctq1!.FactorId;
            }

            using (var req2 = CreateJsonRequest(HttpMethod.Post, "/api/v1/assure/ctq", ctqPayload, reason: "Register CtQ", idempotencyKey: "ctq-idem-001"))
            {
                HttpResponseMessage resp2 = await adminClient.SendAsync(req2, Ct);
                resp2.StatusCode.Should().Be(HttpStatusCode.OK);
                CtqFactorSummary? ctq2 = await resp2.Content.ReadFromJsonAsync<CtqFactorSummary>(SnakeCaseJson, Ct);
                ctq2!.FactorId.Should().Be(createdCtqId);
            }

            // 2. Open CAPA -> blocks lock readiness -> close via POST /api/v1/assure/capas/{capaId}/close.
            var capaPayload = new AssureCapaRequest(tenantKey, studyKey, createdCtqId, "CAPA-001", "Critical", "Missing visit window", "Interim deviation");
            using (var openReq = CreateJsonRequest(HttpMethod.Post, "/api/v1/assure/capas", capaPayload, reason: "Open CAPA", idempotencyKey: "capa-open-001"))
            {
                HttpResponseMessage openResp = await adminClient.SendAsync(openReq, Ct);
                openResp.StatusCode.Should().Be(HttpStatusCode.OK);
                AssureCapaSummary? capa = await openResp.Content.ReadFromJsonAsync<AssureCapaSummary>(SnakeCaseJson, Ct);
                createdCapaId = capa!.CapaId;
            }

            using (var blockedReadinessReq = CreateJsonRequest(
                HttpMethod.Post,
                "/api/v1/assure/lock-readiness",
                new LockReadinessRequest(tenantKey, studyKey, "Pre-close readiness"),
                reason: "Evaluate readiness",
                idempotencyKey: "readiness-blocked-001"))
            {
                HttpResponseMessage resp = await adminClient.SendAsync(blockedReadinessReq, Ct);
                resp.StatusCode.Should().Be(HttpStatusCode.OK);
                LockReadinessSnapshot? snap = await resp.Content.ReadFromJsonAsync<LockReadinessSnapshot>(SnakeCaseJson, Ct);
                snap!.IsLockReady.Should().BeFalse();
                snap.Blockers.Should().Contain(b => b.BlockerCode == "ASSURE.OPEN_CAPAS");
            }

            using (var closeReq = CreateJsonRequest(
                HttpMethod.Post,
                $"/api/v1/assure/capas/{createdCapaId:D}/close",
                new AssureEndpoints.CloseCapaRequest(tenantKey, studyKey, "Corrective action verified"),
                reason: "Close verified CAPA",
                idempotencyKey: "capa-close-001"))
            {
                HttpResponseMessage closeResp = await adminClient.SendAsync(closeReq, Ct);
                closeResp.StatusCode.Should().Be(HttpStatusCode.OK);
                AssureCapaSummary? closed = await closeResp.Content.ReadFromJsonAsync<AssureCapaSummary>(SnakeCaseJson, Ct);
                closed!.Status.Should().Be("Closed");
            }

            // 3. Wave 2 KRI Monitoring (bc-01..bc-03): policy -> mapping -> evaluate -> review.
            using (var policyReq = CreateJsonRequest(
                HttpMethod.Post,
                "/api/v1/assure/kri/policies",
                new KriPolicyRequest(tenantKey, studyKey, "KRI-AE-01", "AE Rate", "EventCount", "PatientMonths", "Site", "CountIdentity", 4m, 7m, 10m, 1.5m, "Define KRI"),
                reason: "Create KRI policy",
                idempotencyKey: "kri-pol-001"))
            {
                HttpResponseMessage resp = await adminClient.SendAsync(policyReq, Ct);
                resp.StatusCode.Should().Be(HttpStatusCode.OK);
                KriPolicySummary? pol = await resp.Content.ReadFromJsonAsync<KriPolicySummary>(SnakeCaseJson, Ct);
                createdKriPolicyId = pol!.PolicyId;
            }

            using (var mapReq = CreateJsonRequest(
                HttpMethod.Post,
                "/api/v1/assure/kri/mappings",
                new KriMeasureMappingRequest(tenantKey, studyKey, createdKriPolicyId, "MAP-AE-01", "folio.ae", "participant_key", "site_code", "count(*)", "sum(months)", "{}", "Map KRI"),
                reason: "Create KRI mapping",
                idempotencyKey: "kri-map-001"))
            {
                HttpResponseMessage resp = await adminClient.SendAsync(mapReq, Ct);
                resp.StatusCode.Should().Be(HttpStatusCode.OK);
            }

            using (var evalReq = CreateJsonRequest(
                HttpMethod.Post,
                "/api/v1/assure/kri/evaluations",
                new KriSignalEvaluationRequest(
                    tenantKey,
                    studyKey,
                    createdKriPolicyId,
                    "SNAP-01",
                    [new KriObservationInput("S-1", "SITE-1", true, 2m, 20m)],
                    "Run KRI snapshot"),
                reason: "Evaluate KRI",
                idempotencyKey: "kri-eval-001"))
            {
                HttpResponseMessage resp = await adminClient.SendAsync(evalReq, Ct);
                resp.StatusCode.Should().Be(HttpStatusCode.OK);
                KriSignalEvaluationSummary? eval = await resp.Content.ReadFromJsonAsync<KriSignalEvaluationSummary>(SnakeCaseJson, Ct);
                createdEvaluationId = eval!.EvaluationId;
                eval.SevereGroupCount.Should().Be(0);
            }

            // 4. Wave 2 Release Disposition (bc-09): requires X-Sig-Token and persists ApprovedForRelease.
            string dispSigToken = TestSecurityContext.CreateSigToken(admin.UserId, "/api/v1/assure/release-dispositions", "ATTEST_RELEASE_DISPOSITION");
            using (var dispReq = CreateJsonRequest(
                HttpMethod.Post,
                "/api/v1/assure/release-dispositions",
                new ReleaseDispositionRequest(
                    tenantKey,
                    studyKey,
                    "REV-2026.1",
                    "High",
                    "All IQ/OQ/PQ evidence verified",
                    "Residual risk acceptable",
                    RequiredActivitiesSatisfied: true,
                    LinkedCapaIds: [createdCapaId],
                    LinkedKriEvaluationIds: [createdEvaluationId],
                    ReasonForChange: "Approve release"),
                reason: "Record release disposition",
                idempotencyKey: "disp-001",
                sigToken: dispSigToken))
            {
                HttpResponseMessage resp = await adminClient.SendAsync(dispReq, Ct);
                resp.StatusCode.Should().Be(HttpStatusCode.OK);
                ReleaseDispositionSummary? disp = await resp.Content.ReadFromJsonAsync<ReleaseDispositionSummary>(SnakeCaseJson, Ct);
                disp!.DispositionStatus.Should().Be("ApprovedForRelease");
                disp.ReleaseApproved.Should().BeTrue();
                createdDispositionId = disp.DispositionId;
            }

            // 5. Evaluate clear lock readiness and delegate hard lock to Core with X-Sig-Token.
            using (var readyReq = CreateJsonRequest(
                HttpMethod.Post,
                "/api/v1/assure/lock-readiness",
                new LockReadinessRequest(tenantKey, studyKey, "Final readiness"),
                reason: "Final readiness check",
                idempotencyKey: "readiness-final-001"))
            {
                HttpResponseMessage resp = await adminClient.SendAsync(readyReq, Ct);
                resp.StatusCode.Should().Be(HttpStatusCode.OK);
                LockReadinessSnapshot? snap = await resp.Content.ReadFromJsonAsync<LockReadinessSnapshot>(SnakeCaseJson, Ct);
                snap!.IsLockReady.Should().BeTrue();
            }

            string lockSigToken = TestSecurityContext.CreateSigToken(admin.UserId, "/api/v1/assure/lock", "LOCK_STUDY_DATABASE");
            using (var lockReq = CreateJsonRequest(
                HttpMethod.Post,
                "/api/v1/assure/lock",
                new AssureEndpoints.StudyLockRequest(tenantKey, studyKey, "QA Lead", "Final study lock"),
                reason: "Final study database lock",
                idempotencyKey: "lock-001",
                sigToken: lockSigToken))
            {
                HttpResponseMessage resp = await adminClient.SendAsync(lockReq, Ct);
                resp.StatusCode.Should().Be(HttpStatusCode.OK);
                StudyLockEnforcementResult? lockResult = await resp.Content.ReadFromJsonAsync<StudyLockEnforcementResult>(SnakeCaseJson, Ct);
                lockResult!.IsLocked.Should().BeTrue();
            }

            // Replaying single-use lock token on an unlocked study must fail with 401 (durable PostgreSQL consumed_signature_tokens).
            ClinicalStudyId replayStudyKey = ClinicalStudyId.New();
            GrantAllAssureCapabilities(factory.Services, tenantKey, admin.UserId, replayStudyKey);
            using (var replayReq = CreateJsonRequest(
                HttpMethod.Post,
                "/api/v1/assure/lock",
                new AssureEndpoints.StudyLockRequest(tenantKey, replayStudyKey, "QA Lead", "Replay lock"),
                reason: "Replay lock",
                idempotencyKey: "lock-002",
                sigToken: lockSigToken))
            {
                HttpResponseMessage replayResp = await adminClient.SendAsync(replayReq, Ct);
                replayResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            }

            // Post-lock write must fail with 409 LOCK_ACTIVE via IGxPClinicalWriteLock.
            using HttpRequestMessage lateReq = CreateJsonRequest(
                HttpMethod.Post,
                "/api/v1/assure/ctq",
                new CtqFactorRegistration(tenantKey, studyKey, "CTQ-LATE", "Late", "Minor", "0%", "Late write"),
                reason: "Late write attempt",
                idempotencyKey: "ctq-late-001");
            HttpResponseMessage lateResp = await adminClient.SendAsync(lateReq, Ct);
            lateResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
            (await lateResp.Content.ReadAsStringAsync(Ct)).Should().Contain("LOCK_ACTIVE");
        }

        // 6. Restart durability: spin up a brand-new host against the same PostgreSQL DB and verify all records survived!
        await using var restartedFactory = CreateFactory(adminConn, kernelLock);
        GrantAllAssureCapabilities(restartedFactory.Services, tenantKey, admin.UserId, studyKey);
        using HttpClient restartedClient = restartedFactory.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(admin));

        List<CtqFactorSummary>? ctqs = await restartedClient.GetFromJsonAsync<List<CtqFactorSummary>>(
            $"/api/v1/assure/ctq?studyKey={studyKey.Value:D}", SnakeCaseJson, Ct);
        ctqs.Should().ContainSingle(c => c.FactorId == createdCtqId);

        List<AssureCapaSummary>? capas = await restartedClient.GetFromJsonAsync<List<AssureCapaSummary>>(
            $"/api/v1/assure/capas?studyKey={studyKey.Value:D}", SnakeCaseJson, Ct);
        capas.Should().ContainSingle(c => c.CapaId == createdCapaId && c.Status == "Closed");

        List<KriPolicySummary>? policies = await restartedClient.GetFromJsonAsync<List<KriPolicySummary>>(
            $"/api/v1/assure/kri/policies?studyKey={studyKey.Value:D}", SnakeCaseJson, Ct);
        policies.Should().ContainSingle(p => p.PolicyId == createdKriPolicyId);

        List<ReleaseDispositionSummary>? dispositions = await restartedClient.GetFromJsonAsync<List<ReleaseDispositionSummary>>(
            $"/api/v1/assure/release-dispositions?studyKey={studyKey.Value:D}", SnakeCaseJson, Ct);
        dispositions.Should().ContainSingle(d => d.DispositionId == createdDispositionId && d.ReleaseApproved);
    }

    [Fact]
    [KernelRule("K-PROV-1")]
    [KernelRule("K-TRUTH-1")]
    public async Task AssureSignedWorkflows_PersistJtiBoundCoreReceipts_VerifyBinderCryptographically_AndRollBackAtomicallyOnWriteFailure()
    {
        database.SkipIfUnavailable();
        string adminConn = database.AdminDatabaseConnectionString!;
        await MigrateAsync(adminConn, Ct);

        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        await RegisterCanonicalTenantAsync(adminConn, tenantKey, Ct);

        var kernelLock = new TestKernelLockState();
        var admin = TestSecurityContext.Identity("assure-part11-01", "sysadmin") with { TenantId = tenantKey.ToString() };

        await using var factory = CreateFactory(adminConn, kernelLock);
        GrantAllAssureCapabilities(factory.Services, tenantKey, admin.UserId, studyKey);
        using HttpClient adminClient = factory.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(admin));

        // 1. Assemble inspection binder with X-Sig-Token -> durable Core receipt with matching jti.
        string binderSigToken = TestSecurityContext.CreateSigToken(admin.UserId, "/api/v1/assure/inspection-binder", "ATTEST_INSPECTION_BINDER");
        string binderJti = ExtractJwtJti(binderSigToken);
        InspectionBinderSummary binderSummary;
        using (var binderReq = CreateJsonRequest(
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
        using (var dispReq = CreateJsonRequest(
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
        using (var lockReq = CreateJsonRequest(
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
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            using IDisposable tenantBinding = scope.ServiceProvider
                .GetRequiredService<Cadence.Database.Tenancy.ITenantScope>()
                .Bind(tenantKey.Value);
            using IDisposable actorBinding = Cadence.Database.Audit.AmbientAuditActorScope.BeginScope(
                "svc:assure-rollback-test",
                "Duplicate binder code rollback test");
            AssureDbContext db = scope.ServiceProvider.GetRequiredService<AssureDbContext>();
            Cadence.Core.GxP.Signatures.IGxPESignatureService sigService = scope.ServiceProvider.GetRequiredService<Cadence.Core.GxP.Signatures.IGxPESignatureService>();
            Func<Task> failingWrite = () => db.ExecuteGxPProductWriteAsync<Guid>(_ =>
            {
                sigService.Sign(new Cadence.Core.GxP.Signatures.GxPSignatureRequest(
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

    internal static async Task MigrateAsync(string connection, CancellationToken ct)
    {
        await using (var postgres = new NpgsqlConnection(connection))
        {
            await postgres.OpenAsync(ct).ConfigureAwait(false);
            await using var cmd = new NpgsqlCommand(
                """
                CREATE SCHEMA IF NOT EXISTS allocate;
                CREATE SCHEMA IF NOT EXISTS assure;
                CREATE SCHEMA IF NOT EXISTS atlas;
                CREATE SCHEMA IF NOT EXISTS beacon;
                CREATE SCHEMA IF NOT EXISTS blueprint;
                CREATE SCHEMA IF NOT EXISTS core;
                CREATE SCHEMA IF NOT EXISTS folio;
                CREATE SCHEMA IF NOT EXISTS lens;
                CREATE SCHEMA IF NOT EXISTS vigil;
                """,
                postgres);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        await MigrateDbContextAsync(
            new CoreSignatureTokenDbContext(
                new DbContextOptionsBuilder<CoreSignatureTokenDbContext>()
                    .UseNpgsql(connection, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", CoreSignatureTokenDbContext.CoreSchemaName))
                    .ConfigureWarnings(warnings => warnings.Ignore(RelationalEventId.PendingModelChangesWarning))
                    .Options),
            ct).ConfigureAwait(false);

        await MigrateDbContextAsync(
            new CoreAuditDbContext(
                new DbContextOptionsBuilder<CoreAuditDbContext>()
                    .UseNpgsql(connection, npgsql => npgsql.MigrationsHistoryTable(CoreAuditDbContext.MigrationsHistoryTableName, CoreAuditDbContext.CoreSchemaName))
                    .Options),
            ct).ConfigureAwait(false);

        await MigrateDbContextAsync(
            new CoreAuthorityDbContext(
                new DbContextOptionsBuilder<CoreAuthorityDbContext>()
                    .UseNpgsql(connection, npgsql => npgsql.MigrationsHistoryTable(CoreAuthorityDbContext.MigrationsHistoryTableName, CoreAuthorityDbContext.CoreSchemaName))
                    .Options),
            ct).ConfigureAwait(false);

        await MigrateDbContextAsync(
            new AllocateDbContext(
                new DbContextOptionsBuilder<AllocateDbContext>()
                    .UseNpgsql(connection, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", AllocateDbContext.AllocateSchemaName))
                    .ConfigureWarnings(warnings => warnings.Ignore(RelationalEventId.PendingModelChangesWarning))
                    .Options),
            ct).ConfigureAwait(false);

        await MigrateDbContextAsync(
            new AssureDbContext(
                new DbContextOptionsBuilder<AssureDbContext>()
                    .UseNpgsql(connection, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", AssureDbContext.AssureSchemaName))
                    .ConfigureWarnings(warnings => warnings.Ignore(RelationalEventId.PendingModelChangesWarning))
                    .Options),
            ct).ConfigureAwait(false);

        await MigrateDbContextAsync(
            new AtlasDbContext(
                new DbContextOptionsBuilder<AtlasDbContext>()
                    .UseNpgsql(connection, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", AtlasDbContext.AtlasSchemaName))
                    .ConfigureWarnings(warnings => warnings.Ignore(RelationalEventId.PendingModelChangesWarning))
                    .Options),
            ct).ConfigureAwait(false);

        await MigrateDbContextAsync(
            new BeaconDbContext(
                new DbContextOptionsBuilder<BeaconDbContext>()
                    .UseNpgsql(connection, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", BeaconDbContext.BeaconSchemaName))
                    .ConfigureWarnings(warnings => warnings.Ignore(RelationalEventId.PendingModelChangesWarning))
                    .Options),
            ct).ConfigureAwait(false);

        await MigrateDbContextAsync(
            new BlueprintDbContext(
                new DbContextOptionsBuilder<BlueprintDbContext>()
                    .UseNpgsql(connection, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", BlueprintDbContext.BlueprintSchemaName))
                    .ConfigureWarnings(warnings => warnings.Ignore(RelationalEventId.PendingModelChangesWarning))
                    .Options),
            ct).ConfigureAwait(false);

        await MigrateDbContextAsync(
            new FolioDbContext(
                new DbContextOptionsBuilder<FolioDbContext>()
                    .UseNpgsql(connection, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", FolioDbContext.FolioSchemaName))
                    .ConfigureWarnings(warnings => warnings.Ignore(RelationalEventId.PendingModelChangesWarning))
                    .Options),
            ct).ConfigureAwait(false);

        await MigrateDbContextAsync(
            new LensDbContext(
                new DbContextOptionsBuilder<LensDbContext>()
                    .UseNpgsql(connection, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", LensDbContext.LensSchemaName))
                    .ConfigureWarnings(warnings => warnings.Ignore(RelationalEventId.PendingModelChangesWarning))
                    .Options),
            ct).ConfigureAwait(false);

        await MigrateDbContextAsync(
            new VigilDbContext(
                new DbContextOptionsBuilder<VigilDbContext>()
                    .UseNpgsql(connection, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", VigilDbContext.VigilSchemaName))
                    .ConfigureWarnings(warnings => warnings.Ignore(RelationalEventId.PendingModelChangesWarning))
                    .Options),
            ct).ConfigureAwait(false);
    }

    private static async Task MigrateDbContextAsync(DbContext db, CancellationToken ct)
    {
        await using (db)
        {
            await db.Database.MigrateAsync(ct).ConfigureAwait(false);
        }
    }

    internal static async Task RegisterCanonicalTenantAsync(string connection, ClinicalTenantId tenant, CancellationToken ct)
    {
        await using var postgres = new NpgsqlConnection(connection);
        await postgres.OpenAsync(ct).ConfigureAwait(false);
        await using var insert = new NpgsqlCommand(
            "INSERT INTO kernel.tenants (id, code, name, is_active) VALUES (@id, @code, 'Assure integration test tenant', true)",
            postgres);
        insert.Parameters.AddWithValue("id", tenant.Value);
        insert.Parameters.AddWithValue("code", tenant.ToString());
        await insert.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static void GrantAllAssureCapabilities(IServiceProvider services, ClinicalTenantId tenantKey, string userId, ClinicalStudyId studyKey)
    {
        IGxPAuthorityStore store = services.GetRequiredService<IGxPAuthorityStore>();
        string scope = studyKey.ToString();
        store.Grant(tenantKey, userId, "assure.ctq.write", scope);
        store.Grant(tenantKey, userId, "assure.ctq.read", scope);
        store.Grant(tenantKey, userId, "assure.capa.write", scope);
        store.Grant(tenantKey, userId, "assure.capa.read", scope);
        store.Grant(tenantKey, userId, "assure.lock.readiness", scope);
        store.Grant(tenantKey, userId, "assure.lock.enforce", scope);
        store.Grant(tenantKey, userId, "assure.inspection.export");
        store.Grant(tenantKey, userId, "assure.inspection.export", scope);
        store.Grant(tenantKey, userId, "assure.kri.write", scope);
        store.Grant(tenantKey, userId, "assure.kri.read", scope);
        store.Grant(tenantKey, userId, "assure.kri.evaluate", scope);
        store.Grant(tenantKey, userId, "assure.kri.review", scope);
        store.Grant(tenantKey, userId, "assure.disposition.write", scope);
        store.Grant(tenantKey, userId, "assure.disposition.read", scope);
    }

    private static HttpRequestMessage CreateJsonRequest<T>(
        HttpMethod method,
        string path,
        T body,
        string? reason = null,
        string? idempotencyKey = null,
        string? sigToken = null)
    {
        var req = new HttpRequestMessage(method, path)
        {
            Content = JsonContent.Create(body, options: SnakeCaseJson),
        };
        if (!string.IsNullOrWhiteSpace(reason))
        {
            req.Headers.Add("X-Change-Reason", reason);
        }

        if (!string.IsNullOrWhiteSpace(idempotencyKey))
        {
            req.Headers.Add("Idempotency-Key", idempotencyKey);
        }

        if (!string.IsNullOrWhiteSpace(sigToken))
        {
            req.Headers.Add(GatewayHeaders.SigToken, sigToken);
        }

        return req;
    }

    private static WebApplicationFactory<Cadence.Platform.Host.Program> CreateFactory(
        string connection,
        TestKernelLockState kernelLock) =>
        new WebApplicationFactory<Cadence.Platform.Host.Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development")
                .UseTestGatewaySecret()
                .UseTestBiometricLivenessKey()
                .UseTestPlatformHostSettings(connection);
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["PlatformHost:EnableKernelPersistence"] = "false",
                    ["ConnectionStrings:cadence"] = connection,
                    ["AUDIT_LOG_SECRET_KEY"] = TestSecurityContext.AuditLogSecretKey,
                    ["Security:AuditLogSecretKey"] = TestSecurityContext.AuditLogSecretKey,
                });
            });
            builder.ConfigureServices(services =>
            {
                services.Replace(ServiceDescriptor.Singleton<IGxPKernelLockClient>(kernelLock));
                services.Replace(ServiceDescriptor.Singleton<IGxPClinicalWriteLock>(kernelLock));
            });
        });

    private sealed class TestKernelLockState : IGxPKernelLockClient, IGxPClinicalWriteLock
    {
        private readonly HashSet<ClinicalStudyId> _lockedStudies = [];

        public Task<GxPKernelLockReadiness> GetLockReadinessAsync(
            ClinicalTenantId tenantKey,
            ClinicalStudyId studyKey,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new GxPKernelLockReadiness(
                IsAvailable: true,
                ReadyForLock: true,
                OpenQueryCount: 0,
                UnsignedFormCount: 0,
                UnverifiedValueCount: 0,
                UnopenedVisitCount: 0,
                MissingRequiredItemCount: 0,
                OpenErrorFindingCount: 0,
                ScreeningEnrollmentCount: 0));

        public Task<GxPKernelApplyLockResult> ApplyStudyLockAsync(
            ClinicalTenantId tenantKey,
            ClinicalStudyId studyKey,
            string reasonForChange,
            string idempotencyKey,
            string? sigToken,
            CancellationToken cancellationToken = default)
        {
            _lockedStudies.Add(studyKey);
            return Task.FromResult(new GxPKernelApplyLockResult(
                Succeeded: true,
                AlreadyLocked: false,
                LockRef: $"assertion:{Guid.CreateVersion7():D}",
                AttestationRef: $"attestation:{Guid.CreateVersion7():D}",
                CertificateId: $"cert:{Guid.CreateVersion7():D}",
                LockedAtUtc: DateTimeOffset.UnixEpoch,
                ErrorCode: null,
                Message: null));
        }

        public Task<bool> IsWritableAsync(
            string studyCode,
            string? siteCode,
            string? subjectCode,
            CancellationToken cancellationToken)
        {
            string raw = studyCode.StartsWith("study:", StringComparison.OrdinalIgnoreCase)
                ? studyCode["study:".Length..]
                : studyCode;
            return Task.FromResult(!(Guid.TryParse(raw, out Guid id) && _lockedStudies.Contains(new ClinicalStudyId(id))));
        }
    }
}
