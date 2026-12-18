using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Products.Assure.Contracts;
using Cadence.Products.Assure.Endpoints;
using Cadence.Testing;
using Cadence.Testing.Security;
using Cadence.TestSupport.Hosting;

using FluentAssertions;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.Products.Assure.IntegrationTests;

/// <summary>
/// Single-product host integration tests for <see cref="AssureModule"/> against PostgreSQL,
/// verifying fail-closed authorization, <c>CanAccessStudy</c>, <c>X-Change-Reason</c>,
/// durable <c>Idempotency-Key</c>, CAPA close route, Core lock delegation, Wave 2 KRI + Release Disposition,
/// and cross-restart PostgreSQL durability.
/// </summary>
[Trait("Category", "Integration")]
public sealed class AssureModuleIntegrationTests(AssurePostgresFixture fixture) : IClassFixture<AssurePostgresFixture>
{
    private static readonly JsonSerializerOptions SnakeCaseJson = AssurePostgresFixture.SnakeCaseJson;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task AssureEndpoints_FailClosedForAnonymous_UnassignedStudy_AndMissingChangeReason()
    {
        await using SingleProductTestHost host = await AssurePostgresFixture.StartHostAsync(
            AssurePostgresFixture.NonLiveConnection,
            new AssurePostgresFixture.TestKernelLockState(),
            enableDurableAuthority: false,
            cancellationToken: Ct);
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

        using HttpClient anonymousClient = host.CreateClient();
        HttpResponseMessage anonymousResponse = await anonymousClient.PostAsJsonAsync("/api/v1/assure/ctq", request, SnakeCaseJson, Ct);
        anonymousResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Caller lacks assure.ctq.write capability -> 403.
        var nonPrivileged = TestSecurityContext.Identity("cra-no-assure", "CRA") with { TenantId = tenantKey.ToString() };
        using HttpClient craClient = host.CreateSignedClient(nonPrivileged);
        using (var req = AssurePostgresFixture.CreateJsonRequest(HttpMethod.Post, "/api/v1/assure/ctq", request, reason: "Attempt"))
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
        host.Services.GetRequiredService<IGxPAuthorityStore>().Grant(tenantKey, outsideStudy.UserId, "assure.ctq.write");
        using HttpClient outsideClient = host.CreateSignedClient(outsideStudy);
        using (var req = AssurePostgresFixture.CreateJsonRequest(HttpMethod.Post, "/api/v1/assure/ctq", request, reason: "Wrong study"))
        {
            HttpResponseMessage studyForbidden = await outsideClient.SendAsync(req, Ct);
            studyForbidden.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        // Caller has capability and study access, but omits X-Change-Reason -> 400.
        var admin = TestSecurityContext.Identity("qa-missing-reason", "sysadmin") with { TenantId = tenantKey.ToString() };
        host.Services.GetRequiredService<IGxPAuthorityStore>().Grant(tenantKey, admin.UserId, "assure.ctq.write", studyKey.ToString());
        using HttpClient adminClient = host.CreateSignedClient(admin);
        HttpResponseMessage missingReasonResp = await adminClient.PostAsJsonAsync("/api/v1/assure/ctq", request, SnakeCaseJson, Ct);
        missingReasonResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-PROV-1")]
    [KernelRule("K-SCOPE-1")]
    public async Task AssureEndpoints_PostgresDurableLifecycle_Idempotency_CapaClose_LockDelegation_Kri_Disposition_AndRestartDurability()
    {
        fixture.SkipIfUnavailable();
        string adminConn = fixture.AdminDatabaseConnectionString!;

        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        await AssurePostgresFixture.RegisterCanonicalTenantAsync(adminConn, tenantKey, Ct);

        var kernelLock = new AssurePostgresFixture.TestKernelLockState();
        var admin = TestSecurityContext.Identity("assure-admin-01", "sysadmin") with { TenantId = tenantKey.ToString() };

        Guid createdCtqId;
        Guid createdCapaId;
        Guid createdKriPolicyId;
        Guid createdEvaluationId;
        Guid createdDispositionId;

        await using (SingleProductTestHost host = await AssurePostgresFixture.StartHostAsync(adminConn, kernelLock, cancellationToken: Ct))
        {
            AssurePostgresFixture.GrantAllAssureCapabilities(host.Services, tenantKey, admin.UserId, studyKey);
            using HttpClient adminClient = host.CreateSignedClient(admin);

            // 1. Register CtQ with durable Idempotency-Key -> replay returns identical FactorId without duplicate row.
            var ctqPayload = new CtqFactorRegistration(tenantKey, studyKey, "CTQ-001", "Primary endpoint", "Critical", "<= 1%", "Initial CtQ");
            using (var req1 = AssurePostgresFixture.CreateJsonRequest(HttpMethod.Post, "/api/v1/assure/ctq", ctqPayload, reason: "Register CtQ", idempotencyKey: "ctq-idem-001"))
            {
                HttpResponseMessage resp1 = await adminClient.SendAsync(req1, Ct);
                string body1 = await resp1.Content.ReadAsStringAsync(Ct);
                resp1.StatusCode.Should().Be(HttpStatusCode.OK, body1);
                CtqFactorSummary? ctq1 = JsonSerializer.Deserialize<CtqFactorSummary>(body1, SnakeCaseJson);
                ctq1.Should().NotBeNull();
                createdCtqId = ctq1!.FactorId;
            }

            using (var req2 = AssurePostgresFixture.CreateJsonRequest(HttpMethod.Post, "/api/v1/assure/ctq", ctqPayload, reason: "Register CtQ", idempotencyKey: "ctq-idem-001"))
            {
                HttpResponseMessage resp2 = await adminClient.SendAsync(req2, Ct);
                resp2.StatusCode.Should().Be(HttpStatusCode.OK);
                CtqFactorSummary? ctq2 = await resp2.Content.ReadFromJsonAsync<CtqFactorSummary>(SnakeCaseJson, Ct);
                ctq2!.FactorId.Should().Be(createdCtqId);
            }

            // 2. Open CAPA -> blocks lock readiness -> close via POST /api/v1/assure/capas/{capaId}/close.
            var capaPayload = new AssureCapaRequest(tenantKey, studyKey, createdCtqId, "CAPA-001", "Critical", "Missing visit window", "Interim deviation");
            using (var openReq = AssurePostgresFixture.CreateJsonRequest(HttpMethod.Post, "/api/v1/assure/capas", capaPayload, reason: "Open CAPA", idempotencyKey: "capa-open-001"))
            {
                HttpResponseMessage openResp = await adminClient.SendAsync(openReq, Ct);
                openResp.StatusCode.Should().Be(HttpStatusCode.OK);
                AssureCapaSummary? capa = await openResp.Content.ReadFromJsonAsync<AssureCapaSummary>(SnakeCaseJson, Ct);
                createdCapaId = capa!.CapaId;
            }

            using (var blockedReadinessReq = AssurePostgresFixture.CreateJsonRequest(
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

            using (var closeReq = AssurePostgresFixture.CreateJsonRequest(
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
            using (var policyReq = AssurePostgresFixture.CreateJsonRequest(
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

            using (var mapReq = AssurePostgresFixture.CreateJsonRequest(
                HttpMethod.Post,
                "/api/v1/assure/kri/mappings",
                new KriMeasureMappingRequest(tenantKey, studyKey, createdKriPolicyId, "MAP-AE-01", "folio.ae", "participant_key", "site_code", "count(*)", "sum(months)", "{}", "Map KRI"),
                reason: "Create KRI mapping",
                idempotencyKey: "kri-map-001"))
            {
                HttpResponseMessage resp = await adminClient.SendAsync(mapReq, Ct);
                resp.StatusCode.Should().Be(HttpStatusCode.OK);
            }

            using (var evalReq = AssurePostgresFixture.CreateJsonRequest(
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
            using (var dispReq = AssurePostgresFixture.CreateJsonRequest(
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
            using (var readyReq = AssurePostgresFixture.CreateJsonRequest(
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
            using (var lockReq = AssurePostgresFixture.CreateJsonRequest(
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
            AssurePostgresFixture.GrantAllAssureCapabilities(host.Services, tenantKey, admin.UserId, replayStudyKey);
            using (var replayReq = AssurePostgresFixture.CreateJsonRequest(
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
            using HttpRequestMessage lateReq = AssurePostgresFixture.CreateJsonRequest(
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
        await using SingleProductTestHost restartedHost = await AssurePostgresFixture.StartHostAsync(adminConn, kernelLock, cancellationToken: Ct);
        AssurePostgresFixture.GrantAllAssureCapabilities(restartedHost.Services, tenantKey, admin.UserId, studyKey);
        using HttpClient restartedClient = restartedHost.CreateSignedClient(admin);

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
}
