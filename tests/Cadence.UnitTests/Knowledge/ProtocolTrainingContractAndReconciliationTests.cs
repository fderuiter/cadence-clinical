using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Knowledge.Application;
using Cadence.Apps.Knowledge.Domain;
using Cadence.Apps.Knowledge.Endpoints;
using Cadence.Apps.Knowledge.Infrastructure;
using Cadence.Apps.Knowledge.Infrastructure.Persistence;
using Cadence.Database.Tenancy;
using Cadence.Kernel;
using Cadence.Kernel.Api;
using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.References;
using Cadence.Kernel.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;
using Cadence.Security.Authentication;
using Cadence.Security.DependencyInjection;
using Cadence.Security.Rbac;
using Cadence.Testing;
using Cadence.Testing.Time;

using FluentAssertions;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using Xunit;

namespace Cadence.UnitTests.Knowledge;

/// <summary>
/// Live HTTP contract tests wiring <see cref="HttpKnowledgeKernelTrustClient"/> directly to
/// <see cref="KernelTrustEndpoints"/> and <see cref="AuthorityEvaluator"/>:
/// 1. Forward-looking protocol-training completions use <see cref="KernelRecordQualificationContract.ForProtocolTraining"/>,
///    persist <see cref="QualificationKind.ProtocolTraining"/> with an exact <see cref="ProtocolVersionId"/>,
///    and unlock all six Folio capture capabilities while enforcing <c>K-AUTH-6</c> on untrained amendments.
/// 2. Core fails closed with HTTP <c>422</c> (<c>K.Qualification.ProtocolVersionMismatch</c>) on any non-
///    <see cref="QualificationKind.ProtocolTraining"/> request carrying protocol selectors while preserving
///    non-protocol <see cref="QualificationKind.Training"/> registrations.
/// 3. Idempotent two-pass GxP reconciliation repairs historical <c>COMPLETED</c> assignments linked to
///    null-version <see cref="QualificationKind.Training"/> records without regenerating TMF <c>05.02.04</c>
///    certificates or mutating historical <c>K-AUTH-3</c> bitemporal periods.
/// </summary>
[Trait("Category", "Unit")]
public sealed class ProtocolTrainingContractAndReconciliationTests
{
    private const string StudyCode = "CARDIO-2026";
    private const string SiteCode = "SITE-01";
    private const string CrcUserId = "crc@site.test";
    private const string AdminUserId = "ops-admin@sponsor.test";
    private const string TenantCode = "tenant-reconcile";

    private static readonly DateTimeOffset T0 = new(2026, 10, 7, 10, 0, 0, TimeSpan.Zero);

    private static readonly string[] SixCaptureCapabilities =
    [
        "participant.screen",
        "observation.record",
        "observation.correct",
        "collection.open",
        "collection.record",
        "collection.sign",
    ];

    private static readonly JsonSerializerOptions SnakeJson = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact(DisplayName = "ForwardCompletion_LiveHttpContract_RecordsProtocolTraining_UnlocksSixCaptureCapabilities_AndEnforcesKAuth6OnUntrainedAmendment")]
    [GxPRequirement("PRD-TRN-002")]
    [GxPRequirement("PRD-TRN-004")]
    [KernelRule("K-AUTH-6")]
    public async Task ForwardCompletionLiveHttpContractRecordsProtocolTrainingUnlocksSixCaptureCapabilitiesAndEnforcesKAuth6OnUntrainedAmendment()
    {
        var clock = new FakeClock(T0);
        await using var kernel = await LiveKernelTrustHarness.CreateAsync(clock, Ct);
        using var db = CreateKnowledgeDbContext(nameof(ForwardCompletionLiveHttpContractRecordsProtocolTrainingUnlocksSixCaptureCapabilitiesAndEnforcesKAuth6OnUntrainedAmendment));
        var etmf = new InMemoryEtmfTrainingIngestClient();
        var trustClient = CreateHttpTrustClient(kernel.HttpClient, clock);
        var service = new TrainingCurriculumService(db, new KnowledgeUnitOfWork(db), trustClient, etmf, clock);

        // Before training: all 6 Folio capture capabilities are denied for v1 under K-AUTH-6.
        await AssertAllSixCaptureCapabilitiesAsync(kernel, kernel.ProtocolV1.Id, expectedPermitted: false, expectKAuth6: true);

        var (_, assignment) = SeedCurriculumAndPendingAssignment(db, kernel.Tenant, protocolVersionNumber: 1, "1.0");
        await db.SaveChangesAsync(Ct);

        var completionResult = await service.CompleteAssignmentAsync(
            assignment.Id,
            new CompleteTrainingAssignmentRequest(
                QuizAnswers: [new QuizAnswerDto("q-1", "opt-b")],
                TimeSpentSeconds: 300,
                SignaturePayload: new SignaturePayloadDto(
                    Meaning: "I attest I completed Protocol V1.0 training.",
                    ReasonForChange: "Completed Protocol V1.0 curriculum")),
            CreateSignedCaller(CrcUserId, "site_crc", StudyCode, SiteCode, includeSigToken: true),
            Ct);

        var ok = completionResult.Should().BeOfType<Ok<CompleteTrainingAssignmentResponse>>().Which.Value!;
        ok.KernelQualificationRef.Should().StartWith("qualification:");
        ok.KernelArtifactVersionRef.Should().StartWith("artifact_version:");

        var persistedQual = kernel.Qualifications.Values.Should().ContainSingle().Subject;
        persistedQual.Kind.Should().Be(QualificationKind.ProtocolTraining);
        persistedQual.ProtocolVersionId.Should().Be(kernel.ProtocolV1.Id);
        persistedQual.Code.Should().Be("protocol_training");

        // After v1 completion: all 6 Folio capture capabilities unlock for v1!
        await AssertAllSixCaptureCapabilitiesAsync(kernel, kernel.ProtocolV1.Id, expectedPermitted: true, expectKAuth6: false);

        // Untrained amendment v2 remains denied on all 6 capabilities under K-AUTH-6!
        await AssertAllSixCaptureCapabilitiesAsync(kernel, kernel.ProtocolV2.Id, expectedPermitted: false, expectKAuth6: true);
    }

    [Fact(DisplayName = "KernelTrustEndpoints_RejectsNonProtocolTrainingWithProtocolSelectorsAs422_AndPreservesPlainTraining")]
    [GxPRequirement("PRD-TRN-004")]
    public async Task KernelTrustEndpointsRejectsNonProtocolTrainingWithProtocolSelectorsAs422AndPreservesPlainTraining()
    {
        var clock = new FakeClock(T0);
        await using var kernel = await LiveKernelTrustHarness.CreateAsync(clock, Ct);
        var evidenceRef = kernel.SeedTrainingArtifact();

        var invalidPayloads = new (string Label, KernelRecordQualificationContract Body)[]
        {
            (
                "study_code",
                new KernelRecordQualificationContract(
                    HolderId: CrcUserId,
                    HolderKind: "Person",
                    Kind: "Training",
                    Code: "protocol_training",
                    EvidenceRef: evidenceRef,
                    StudyCode: StudyCode,
                    ValidFrom: T0)
            ),
            (
                "protocol_version_number",
                new KernelRecordQualificationContract(
                    HolderId: CrcUserId,
                    HolderKind: "Person",
                    Kind: "Training",
                    Code: "protocol_training",
                    EvidenceRef: evidenceRef,
                    ProtocolVersionNumber: 1,
                    ValidFrom: T0)
            ),
            (
                "protocol_version_id",
                new KernelRecordQualificationContract(
                    HolderId: CrcUserId,
                    HolderKind: "Person",
                    Kind: "Training",
                    Code: "protocol_training",
                    EvidenceRef: evidenceRef,
                    ProtocolVersionId: kernel.ProtocolV1.Id,
                    ValidFrom: T0)
            ),
            (
                "protocol_version_ref",
                new KernelRecordQualificationContract(
                    HolderId: CrcUserId,
                    HolderKind: "Person",
                    Kind: "Training",
                    Code: "protocol_training",
                    EvidenceRef: evidenceRef,
                    ProtocolVersionRef: NodeRef.For(kernel.ProtocolV1.Id).ToString(),
                    ValidFrom: T0)
            ),
        };

        foreach (var (label, body) in invalidPayloads)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/kernel/qualifications")
            {
                Content = JsonContent.Create(body, options: SnakeJson),
            };
            req.Headers.TryAddWithoutValidation("Idempotency-Key", $"invalid-{label}");
            req.Headers.TryAddWithoutValidation(GatewayHeaders.ChangeReason, ChangeReasonHeader.Encode($"Test invalid {label}"));

            using var res = await kernel.HttpClient.SendAsync(req, Ct);
            res.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity, $"selector '{label}' must be rejected with 422");
            string content = await res.Content.ReadAsStringAsync(Ct);
            content.Should().Contain(QualificationErrors.ProtocolVersionMismatch.Code);
        }

        // Non-protocol Training with NO protocol selectors still succeeds cleanly!
        var plainTraining = new KernelRecordQualificationContract(
            HolderId: CrcUserId,
            HolderKind: "Person",
            Kind: "Training",
            Code: "gcp",
            EvidenceRef: evidenceRef,
            ValidFrom: T0);
        using var plainReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/kernel/qualifications")
        {
            Content = JsonContent.Create(plainTraining, options: SnakeJson),
        };
        plainReq.Headers.TryAddWithoutValidation("Idempotency-Key", "valid-plain-gcp");
        plainReq.Headers.TryAddWithoutValidation(GatewayHeaders.ChangeReason, ChangeReasonHeader.Encode("Record GCP training"));

        using var plainRes = await kernel.HttpClient.SendAsync(plainReq, Ct);
        plainRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = await plainRes.Content.ReadFromJsonAsync<KernelQualificationContract>(SnakeJson, Ct);
        created.Should().NotBeNull();
        created!.Kind.Should().Be(nameof(QualificationKind.Training));
        created.ProtocolVersionId.Should().BeNull();
    }

    [Fact(DisplayName = "ReconcileProtocolTrainingQualifications_RepairsNullVersionTraining_PreservesKAuth3History_UnlocksCapture_AndIsIdempotent")]
    [GxPRequirement("PRD-TRN-002")]
    [GxPRequirement("PRD-TRN-004")]
    [KernelRule("K-AUTH-3")]
    [KernelRule("K-AUTH-6")]
    public async Task ReconcileProtocolTrainingQualificationsRepairsNullVersionTrainingPreservesKAuth3HistoryUnlocksCaptureAndIsIdempotent()
    {
        var clock = new FakeClock(T0);
        await using var kernel = await LiveKernelTrustHarness.CreateAsync(clock, Ct);
        using var db = CreateKnowledgeDbContext(nameof(ReconcileProtocolTrainingQualificationsRepairsNullVersionTrainingPreservesKAuth3HistoryUnlocksCaptureAndIsIdempotent));
        var etmf = new InMemoryEtmfTrainingIngestClient();
        var trustClient = CreateHttpTrustClient(kernel.HttpClient, clock);
        var service = new TrainingCurriculumService(db, new KnowledgeUnitOfWork(db), trustClient, etmf, clock);

        // Seed pre-fix broken state: COMPLETED assignment + certificate pointing to Training with ProtocolVersionId = null.
        string existingArtifactVersionRef = kernel.SeedTrainingArtifact();
        var brokenQualification = kernel.SeedBrokenNullVersionTrainingQualification(CrcUserId, existingArtifactVersionRef, completedAt: T0);
        string brokenQualRef = NodeRef.For(brokenQualification.Id).ToString();

        var (_, assignment, cert) = SeedCompletedAssignmentWithBrokenRef(
            db,
            kernel.Tenant,
            protocolVersionNumber: 1,
            protocolVersion: "1.0",
            completedAt: T0,
            artifactVersionRef: existingArtifactVersionRef,
            qualificationRef: brokenQualRef);
        await db.SaveChangesAsync(Ct);

        // Before reconciliation: CRC is denied on all 6 Folio capture capabilities under K-AUTH-6.
        await AssertAllSixCaptureCapabilitiesAsync(kernel, kernel.ProtocolV1.Id, expectedPermitted: false, expectKAuth6: true);

        // Missing ReasonForChange must fail closed with 400 Bad Request.
        var badRequest = await service.ReconcileProtocolTrainingQualificationsAsync(
            new ReconcileTrainingQualificationsRequest(StudyId: new KernelStudyCode(StudyCode), ReasonForChange: "   "),
            CreateSignedCaller(AdminUserId, "sysadmin", StudyCode, SiteCode),
            Ct);
        badRequest.Should().BeOfType<ProblemHttpResult>().Which.StatusCode.Should().Be(StatusCodes.Status400BadRequest);

        // Advance clock to simulate reconciliation happening later.
        var reconcileTime = T0.AddHours(2);
        clock.Advance(TimeSpan.FromHours(2));

        // Pass 1: Reconcile affected assignment.
        var pass1Result = await service.ReconcileProtocolTrainingQualificationsAsync(
            new ReconcileTrainingQualificationsRequest(
                StudyId: new KernelStudyCode(StudyCode),
                ReasonForChange: "Remediate pre-fix null-version Training qualification to ProtocolTraining"),
            CreateSignedCaller(AdminUserId, "sysadmin", StudyCode, SiteCode),
            Ct);

        var pass1 = pass1Result.Should().BeOfType<Ok<ReconcileTrainingQualificationsResponse>>().Which.Value!;
        pass1.TotalInspected.Should().Be(1);
        pass1.TotalReconciled.Should().Be(1);
        pass1.TotalAlreadyValid.Should().Be(0);
        pass1.TotalSkipped.Should().Be(0);
        pass1.ExecutedAt.Should().Be(reconcileTime);

        var repaired = pass1.ReconciledItems.Should().ContainSingle().Subject;
        repaired.AssignmentId.Should().Be(assignment.Id);
        repaired.PreviousQualificationRef.Should().Be(brokenQualRef);
        repaired.KernelArtifactVersionRef.Should().Be(existingArtifactVersionRef);
        repaired.NewQualificationRef.Should().NotBe(brokenQualRef);

        // Zero duplicate eTMF 05.02.04 certificates ingested!
        etmf.IngestedDocuments.Should().BeEmpty();

        // Local assignment and certificate refs updated; OrgAuditLog written.
        var updatedAssignment = await db.TrainingAssignments.AsNoTracking().SingleAsync(a => a.Id == assignment.Id, Ct);
        updatedAssignment.KernelQualificationRef.Should().Be(repaired.NewQualificationRef);
        updatedAssignment.KernelArtifactVersionRef.Should().Be(existingArtifactVersionRef);

        var updatedCert = await db.TrainingCertificates.AsNoTracking().SingleAsync(c => c.Id == cert.Id, Ct);
        updatedCert.KernelQualificationRef.Should().Be(repaired.NewQualificationRef);

        var auditLogs = await db.OrgAuditLogs.AsNoTracking().Where(l => l.Action == "training.qualification.reconcile").ToListAsync(Ct);
        auditLogs.Should().ContainSingle(l =>
            l.RecordId == assignment.Id
            && l.ActorId == AdminUserId
            && l.Timestamp == reconcileTime
            && l.ReasonForChange == "Remediate pre-fix null-version Training qualification to ProtocolTraining");

        // Core bitemporal K-AUTH-3 history preserved on superseded qualification!
        var oldQual = kernel.Qualifications[brokenQualification.Id];
        oldQual.Periods.Should().HaveCount(2, "revocation must supersede the original period and append a closed-validity period without deleting history");
        oldQual.Periods[0].Period.Recorded.Start.Should().Be(T0);
        oldQual.Periods[0].Period.Recorded.End.Should().Be(reconcileTime);
        oldQual.Periods[1].Period.Valid.Start.Should().Be(T0);
        oldQual.Periods[1].Period.Valid.End.Should().Be(reconcileTime);
        oldQual.Periods[1].Period.Recorded.Start.Should().Be(reconcileTime);

        // New ProtocolTraining qualification in Core reuses existing evidence, preserves ValidFrom = CompletedAt, and binds ProtocolV1.
        var newQual = kernel.Qualifications.Values.Single(q => q.Id != brokenQualification.Id);
        newQual.Kind.Should().Be(QualificationKind.ProtocolTraining);
        newQual.ProtocolVersionId.Should().Be(kernel.ProtocolV1.Id);
        newQual.EvidenceArtifactVersionId.Should().Be(brokenQualification.EvidenceArtifactVersionId);
        newQual.CurrentValidity!.Value.Start.Should().Be(T0);

        // After reconciliation: all 6 Folio capture capabilities unlock for v1, while v2 stays denied!
        await AssertAllSixCaptureCapabilitiesAsync(kernel, kernel.ProtocolV1.Id, expectedPermitted: true, expectKAuth6: false);
        await AssertAllSixCaptureCapabilitiesAsync(kernel, kernel.ProtocolV2.Id, expectedPermitted: false, expectKAuth6: true);

        // Pass 2: Repeat reconciliation must be a safe no-op!
        clock.Advance(TimeSpan.FromMinutes(15));
        int qualCountAfterPass1 = kernel.Qualifications.Count;
        int auditCountAfterPass1 = await db.OrgAuditLogs.CountAsync(Ct);

        var pass2Result = await service.ReconcileProtocolTrainingQualificationsAsync(
            new ReconcileTrainingQualificationsRequest(
                StudyId: new KernelStudyCode(StudyCode),
                ReasonForChange: "Idempotent second pass verification"),
            CreateSignedCaller(AdminUserId, "sysadmin", StudyCode, SiteCode),
            Ct);

        var pass2 = pass2Result.Should().BeOfType<Ok<ReconcileTrainingQualificationsResponse>>().Which.Value!;
        pass2.TotalInspected.Should().Be(1);
        pass2.TotalReconciled.Should().Be(0);
        pass2.TotalAlreadyValid.Should().Be(1);
        pass2.TotalSkipped.Should().Be(0);
        pass2.ReconciledItems.Should().BeEmpty();

        kernel.Qualifications.Count.Should().Be(qualCountAfterPass1);
        (await db.OrgAuditLogs.CountAsync(Ct)).Should().Be(auditCountAfterPass1);
    }

    [Fact]
    public async Task RegisterTrainingQualification_WithNonPositiveProtocolVersion_RecordsGeneralTrainingAndDoesNotCoerceToVersionOne()
    {
        var clock = new FakeClock(T0);
        await using var kernel = await LiveKernelTrustHarness.CreateAsync(clock, Ct);
        var trustClient = CreateHttpTrustClient(kernel.HttpClient, clock);

        var registration = await trustClient.RegisterTrainingQualificationAsync(
            kernel.Tenant,
            TenantCode,
            StudyCode,
            protocolVersionNumber: 0,
            qualificationCode: "gcp_general",
            holderId: CrcUserId,
            title: "General GCP Certificate",
            sha256Hex: new string('a', 64),
            sizeBytes: 512,
            etmfDocumentId: "DOC-050204-GCP-1",
            completedAt: T0,
            reasonForChange: "Completed non-protocol GCP training",
            idempotencyKey: "general-gcp-001",
            Ct);

        registration.QualificationRef.Should().StartWith("qualification:");
        var stored = kernel.Qualifications.Values.Should().ContainSingle().Subject;
        stored.Kind.Should().Be(QualificationKind.Training);
        stored.ProtocolVersionId.Should().BeNull();
        stored.Code.Should().Be("gcp_general");

        Func<Task> invalidProtocolCall = () => trustClient.RecordProtocolTrainingQualificationAsync(
            kernel.Tenant,
            TenantCode,
            StudyCode,
            protocolVersionNumber: 0,
            qualificationCode: "protocol_training",
            holderId: CrcUserId,
            evidenceArtifactVersionRef: registration.ArtifactVersionRef,
            validFrom: T0,
            reasonForChange: "Invalid protocol version number",
            idempotencyKey: "invalid-pv-001",
            Ct);

        await invalidProtocolCall.Should().ThrowAsync<ArgumentOutOfRangeException>();
    }

    private static async Task AssertAllSixCaptureCapabilitiesAsync(
        LiveKernelTrustHarness kernel,
        ProtocolVersionId versionId,
        bool expectedPermitted,
        bool expectKAuth6)
    {
        var evaluator = kernel.CreateAuthorityEvaluator(versionId);
        var siteRef = NodeRef.For(kernel.StudySiteId);
        var now = kernel.Clock.UtcNow;

        foreach (string capToken in SixCaptureCapabilities)
        {
            var decision = await evaluator.EvaluateAsync(
                new AuthorizationRequest(Actor.Person(CrcUserId), kernel.Tenant, new Capability(capToken, VerbClass.Execute), siteRef, now, now),
                Ct);

            decision.Permitted.Should().Be(expectedPermitted, $"capability {capToken} for protocol {versionId}");
            if (expectKAuth6)
            {
                decision.Conditions.Should().Contain(
                    c => !c.Met && c.Code == AuthorityEvaluator.QualificationCondition,
                    $"denial on {capToken} must report K-AUTH-6 qualification condition");
            }
        }
    }

    private static KnowledgeDbContext CreateKnowledgeDbContext(string dbName)
    {
        var options = new DbContextOptionsBuilder<KnowledgeDbContext>()
            .UseInMemoryDatabase($"{dbName}-{Guid.NewGuid():N}")
            .Options;
        var db = new KnowledgeDbContext(options);
        db.Database.EnsureCreated();
        return db;
    }

    private static HttpKnowledgeKernelTrustClient CreateHttpTrustClient(HttpClient httpClient, IClock clock)
    {
        var options = new StaticGatewayOptionsMonitor(new GatewayAuthenticationOptions { GatewaySecret = string.Empty });
        return new HttpKnowledgeKernelTrustClient(httpClient, options, clock);
    }

    private static HttpContext CreateSignedCaller(
        string userId,
        string role,
        string studyId,
        string siteId,
        bool includeSigToken = false)
    {
        var ctx = new DefaultHttpContext();
        ctx.Request.Headers[GatewayHeaders.TenantId] = TenantCode;
        ctx.Items[GatewayAuthenticationHandler.PrincipalItemKey] = new Principal
        {
            UserId = userId,
            Roles = [role],
            AssignedStudies = [studyId],
            AssignedSites = [siteId],
        };
        if (includeSigToken)
        {
            ctx.Items[ElectronicSignatureEndpointFilter.VerifiedTokenItemKey] = new System.IdentityModel.Tokens.Jwt.JwtSecurityToken();
        }

        return ctx;
    }

    private static (TrainingCurriculum Curriculum, TrainingAssignment Assignment) SeedCurriculumAndPendingAssignment(
        KnowledgeDbContext db,
        TenantId tenantId,
        int protocolVersionNumber,
        string protocolVersion)
    {
        var curriculum = new TrainingCurriculum
        {
            Id = $"curr-{Guid.NewGuid():N}",
            TenantId = tenantId,
            StudyId = new KernelStudyCode(StudyCode),
            ProtocolVersion = protocolVersion,
            ProtocolVersionNumber = protocolVersionNumber,
            QualificationCode = "protocol_training",
            PassingScore = 0.8,
            Title = $"Protocol V{protocolVersion} Curriculum",
            QuizQuestionsJson = JsonSerializer.Serialize(
                new List<TrainingQuizQuestionDto>
                {
                    new(
                        "q-1",
                        "Confirm protocol update?",
                        [new TrainingQuizOptionDto("opt-a", "No"), new TrainingQuizOptionDto("opt-b", "Yes")],
                        "opt-b"),
                },
                new JsonSerializerOptions(JsonSerializerDefaults.Web)),
            IsActive = true,
            CreatedAt = T0,
            CreatedBy = AdminUserId,
            ReasonForChange = "Seed curriculum",
        };
        var assignment = new TrainingAssignment
        {
            Id = $"asn-{Guid.NewGuid():N}",
            TenantId = tenantId,
            CurriculumId = curriculum.Id,
            StudyId = new KernelStudyCode(StudyCode),
            SiteId = new KernelSiteCode(SiteCode),
            UserId = CrcUserId,
            UserName = "CRC One",
            UserRole = "SITE_CRC",
            Status = "PENDING",
            CreatedAt = T0,
            CreatedBy = AdminUserId,
            ReasonForChange = "Seed assignment",
        };
        db.TrainingCurricula.Add(curriculum);
        db.TrainingAssignments.Add(assignment);
        return (curriculum, assignment);
    }

    private static (TrainingCurriculum Curriculum, TrainingAssignment Assignment, TrainingCertificate Certificate) SeedCompletedAssignmentWithBrokenRef(
        KnowledgeDbContext db,
        TenantId tenantId,
        int protocolVersionNumber,
        string protocolVersion,
        DateTimeOffset completedAt,
        string artifactVersionRef,
        string qualificationRef)
    {
        var (curriculum, assignment) = SeedCurriculumAndPendingAssignment(db, tenantId, protocolVersionNumber, protocolVersion);
        assignment.Status = "COMPLETED";
        assignment.QuizScore = 1.0;
        assignment.CompletedAt = completedAt;
        assignment.EtmfDocumentId = "DOC-050204-LEGACY01";
        assignment.KernelArtifactVersionRef = artifactVersionRef;
        assignment.KernelQualificationRef = qualificationRef;

        var cert = new TrainingCertificate
        {
            Id = $"cert-{Guid.NewGuid():N}",
            TenantId = tenantId,
            AssignmentId = assignment.Id,
            SignerName = CrcUserId,
            SignerRole = "site_crc",
            Meaning = "Completed training",
            Sha256Seal = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
            EtmfArtifactId = "05.02.04",
            EtmfDocumentId = "DOC-050204-LEGACY01",
            KernelArtifactVersionRef = artifactVersionRef,
            KernelQualificationRef = qualificationRef,
            CreatedAt = completedAt,
        };
        db.TrainingCertificates.Add(cert);
        return (curriculum, assignment, cert);
    }

    private sealed class StaticGatewayOptionsMonitor(GatewayAuthenticationOptions value) : IOptionsMonitor<GatewayAuthenticationOptions>
    {
        public GatewayAuthenticationOptions CurrentValue => value;
        public GatewayAuthenticationOptions Get(string? name) => value;
        public IDisposable? OnChange(Action<GatewayAuthenticationOptions, string?> listener) => null;
    }

    private sealed class LiveKernelTrustHarness : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly Role _crcRole;
        private readonly Grant _crcGrant;
        private readonly ConcurrentDictionary<string, CommandResult<QualificationState>> _idempotencyCache = new(StringComparer.Ordinal);

        public TenantId Tenant { get; }
        public StudyId StudyId { get; } = StudyId.New();
        public SiteId SiteId { get; } = SiteId.New();
        public StudySiteId StudySiteId { get; } = StudySiteId.New();
        public ProtocolVersionSummary ProtocolV1 { get; }
        public ProtocolVersionSummary ProtocolV2 { get; }
        public FakeClock Clock { get; }
        public HttpClient HttpClient { get; }
        public ConcurrentDictionary<ArtifactVersionId, Artifact> ArtifactsByVersion { get; } = new();
        public ConcurrentDictionary<QualificationId, Qualification> Qualifications { get; } = new();

        private LiveKernelTrustHarness(WebApplication app, FakeClock clock, TenantId tenant, ProtocolVersionSummary v1, ProtocolVersionSummary v2)
        {
            _app = app;
            Clock = clock;
            Tenant = tenant;
            ProtocolV1 = v1;
            ProtocolV2 = v2;
            HttpClient = app.GetTestClient();

            _crcRole = Role.Define(
                RoleId.New(),
                Tenant,
                "SITE_CRC",
                "Clinical Research Coordinator",
                SixCaptureCapabilities).Value!;
            _crcGrant = Grant.Issue(
                GrantId.New(),
                Tenant,
                Actor.Person(CrcUserId),
                capability: null,
                roleId: _crcRole.Id,
                scope: AuthorityScope.StudySite(StudySiteId),
                validFrom: T0.AddDays(-1),
                validTo: null,
                withGrantOption: false,
                parentGrantId: null,
                issuedBy: Actor.Person("pi@site.test"),
                recordedAt: T0.AddDays(-1)).Value!;
        }

        public static async Task<LiveKernelTrustHarness> CreateAsync(FakeClock clock, CancellationToken ct)
        {
            var tenant = TenantId.FromGuid(DeterministicTenantCodeResolver.ComputeDeterministicGuid(TenantCode));
            var studyId = StudyId.New();
            var v1 = new ProtocolVersionSummary(
                ProtocolVersionId.New(),
                studyId,
                1,
                null,
                ProtocolVersionStatus.Approved,
                "sha256:v1",
                null,
                AttestationId.New(),
                null);
            var v2 = new ProtocolVersionSummary(
                ProtocolVersionId.New(),
                studyId,
                2,
                v1.Id,
                ProtocolVersionStatus.Approved,
                "sha256:v2",
                "Amendment 1",
                AttestationId.New(),
                null);

            LiveKernelTrustHarness? harness = null;

            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseTestServer();
            builder.Services.ConfigureHttpJsonOptions(options =>
            {
                options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower;
            });
            builder.Services.AddSingleton<IClock>(clock);
            builder.Services.AddSingleton<ICurrentActor>(new FixedCurrentActor(TrustOperators.KnowledgeTrainingOperator));
            builder.Services.AddSingleton<IKernelChangeReason>(new HeaderChangeReason());
            builder.Services.AddSingleton<IKernelTenantResolver>(new FixedTenantResolver(tenant));
            builder.Services.AddSingleton<INodeVisibility>(new AllowAllNodeVisibility());
            builder.Services.AddSingleton<ITenantDirectory>(new SingleTenantDirectory(tenant, TenantCode));
            builder.Services.AddSingleton<IStudyDirectory>(new SingleStudyDirectory(tenant, studyId, StudyCode));
            builder.Services.AddSingleton<IProtocolVersionReader>(new InMemoryProtocolVersionReader(v1, v2));
            builder.Services.AddSingleton<IKernelTrustReader>(_ => new LiveTrustReader(harness!));
            builder.Services.AddSingleton<IKernelCommandSender>(_ => new LiveQualificationCommandSender(harness!));

            var app = builder.Build();

            // Inject resolved tenant into HttpContext for KernelTenantFilter.
            app.Use(async (ctx, next) =>
            {
                ctx.Items["Cadence.Kernel.Tenant"] = tenant;
                await next(ctx).ConfigureAwait(false);
            });

            var kernelGroup = app.MapGroup("/api/v1/kernel");
            kernelGroup.MapKernelTrust();
            kernelGroup.MapPost("/studies/{studyCode}/artifacts", (string studyCode) =>
            {
                string versionRef = harness!.SeedTrainingArtifact();
                return TypedResults.Created(
                    $"/api/v1/kernel/studies/{studyCode}/artifacts/{versionRef}",
                    new { latest_version_ref = versionRef });
            });

            await app.StartAsync(ct).ConfigureAwait(false);
            harness = new LiveKernelTrustHarness(app, clock, tenant, v1, v2);
            return harness;
        }

        public string SeedTrainingArtifact()
        {
            var versionId = ArtifactVersionId.New();
            var artifact = Artifact.Register(
                ArtifactId.New(),
                Tenant,
                ArtifactKind.TrainingRecord,
                StudyId,
                "TMF 05.02.04 Certificate",
                versionId,
                new ArtifactContent(
                    "sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
                    2048,
                    "application/pdf",
                    "etmf://05.02.04/DOC-TEST"),
                recordedAt: Clock.UtcNow).Value!;
            ArtifactsByVersion[versionId] = artifact;
            return NodeRef.For(versionId).ToString();
        }

        public Qualification SeedBrokenNullVersionTrainingQualification(
            string holderId,
            string artifactVersionRef,
            DateTimeOffset completedAt)
        {
            NodeRef.TryParse(artifactVersionRef, out var evNode).Should().BeTrue();
            var evidenceId = ArtifactVersionId.FromGuid(evNode!.Id);
            var qual = Qualification.Record(
                QualificationId.New(),
                Tenant,
                Actor.Person(holderId),
                QualificationKind.Training,
                "protocol_training",
                protocolVersionId: null,
                evidence: evidenceId,
                validFrom: completedAt,
                validTo: null,
                recordedBy: TrustOperators.KnowledgeTrainingOperator,
                recordedAt: completedAt).Value!;
            Qualifications[qual.Id] = qual;
            return qual;
        }

        public AuthorityEvaluator CreateAuthorityEvaluator(ProtocolVersionId protocolVersionId)
        {
            var requirements = SixCaptureCapabilities
                .Select(cap => QualificationRequirement.Define(
                    QualificationRequirementId.New(),
                    Tenant,
                    cap,
                    "protocol_training",
                    protocolVersionId,
                    AuthorityScope.Study(StudyId),
                    validFrom: T0.AddDays(-1),
                    validTo: null,
                    definedBy: Actor.Person("pi@site.test"),
                    recordedAt: T0.AddDays(-1)).Value!)
                .ToList();

            var store = new LiveAuthorityStore(
                StudyId,
                StudySiteId,
                [_crcGrant],
                [_crcRole],
                requirements,
                Qualifications.Values.ToList());
            return new AuthorityEvaluator(store, new KernelAuthorityOptions(new HashSet<string>(["svc:platform"])));
        }

        public CommandResult<QualificationState> HandleRecordQualification(RecordQualification cmd)
        {
            string cacheKey = $"record:{cmd.IdempotencyKey}";
            if (_idempotencyCache.TryGetValue(cacheKey, out var cached))
            {
                return cached;
            }

            if (Qualifications.ContainsKey(cmd.QualificationId))
            {
                return KernelErrors.AlreadyExists;
            }

            if (!ArtifactsByVersion.TryGetValue(cmd.Evidence, out var artifact)
                || artifact.Kind is not (ArtifactKind.TrainingRecord or ArtifactKind.Credential))
            {
                return QualificationErrors.EvidenceInvalid;
            }

            if (cmd.ProtocolVersionId is { } pvId && pvId != ProtocolV1.Id && pvId != ProtocolV2.Id)
            {
                return QualificationErrors.ProtocolVersionUnknown;
            }

            var recorded = Qualification.Record(
                cmd.QualificationId,
                cmd.TenantId,
                cmd.Holder,
                cmd.Kind,
                cmd.Code,
                cmd.ProtocolVersionId,
                cmd.Evidence,
                cmd.ValidFrom,
                cmd.ValidTo,
                TrustOperators.KnowledgeTrainingOperator,
                Clock.UtcNow);
            if (recorded.Value is not { } qual)
            {
                return recorded.Error!;
            }

            Qualifications[qual.Id] = qual;
            var result = CommandResult<QualificationState>.Success(qual.State());
            _idempotencyCache[cacheKey] = result;
            return result;
        }

        public CommandResult<QualificationState> HandleRevokeQualification(RevokeQualification cmd)
        {
            string cacheKey = $"revoke:{cmd.IdempotencyKey}";
            if (_idempotencyCache.TryGetValue(cacheKey, out var cached))
            {
                return cached;
            }

            if (!Qualifications.TryGetValue(cmd.QualificationId, out var qual))
            {
                return KernelErrors.NotFound;
            }

            if (qual.Revoke(cmd.EffectiveAt, Clock.UtcNow) is { } error)
            {
                return error;
            }

            var result = CommandResult<QualificationState>.Success(qual.State());
            _idempotencyCache[cacheKey] = result;
            return result;
        }

        public async ValueTask DisposeAsync()
        {
            HttpClient.Dispose();
            await _app.DisposeAsync().ConfigureAwait(false);
        }
    }

    private sealed class LiveQualificationCommandSender(LiveKernelTrustHarness harness) : IKernelCommandSender
    {
        public Task<CommandResult<TResult>> SendAsync<TResult>(
            ICommand<TResult> command,
            CommandMetadata? metadata = null,
            CancellationToken cancellationToken = default)
        {
            if (command is RecordQualification rec)
            {
                var result = harness.HandleRecordQualification(rec);
                return Task.FromResult((CommandResult<TResult>)(object)result);
            }

            if (command is RevokeQualification rev)
            {
                var result = harness.HandleRevokeQualification(rev);
                return Task.FromResult((CommandResult<TResult>)(object)result);
            }

            throw new NotSupportedException($"Unexpected command type {command.GetType().Name}.");
        }
    }

    private sealed class LiveTrustReader(LiveKernelTrustHarness harness) : IKernelTrustReader
    {
        public Task<IReadOnlyList<KernelRoleReadModel>> ListRolesAsync(TenantId tenant, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<KernelRoleReadModel>>([]);

        public Task<KernelRoleReadModel?> FindRoleByCodeAsync(TenantId tenant, string code, CancellationToken cancellationToken = default) =>
            Task.FromResult<KernelRoleReadModel?>(null);

        public Task<IReadOnlyList<KernelGrantReadModel>> ListGrantsAsync(TenantId tenant, KernelGrantQuery query, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<KernelGrantReadModel>>([]);

        public Task<IReadOnlyList<KernelQualificationReadModel>> ListQualificationsAsync(
            TenantId tenant,
            KernelQualificationQuery query,
            CancellationToken cancellationToken = default)
        {
            var rows = new List<KernelQualificationReadModel>();
            foreach (var qual in harness.Qualifications.Values)
            {
                if (!string.IsNullOrWhiteSpace(query.HolderId)
                    && !string.Equals(qual.Holder.Id, query.HolderId.Trim(), StringComparison.Ordinal))
                {
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(query.Code)
                    && !string.Equals(qual.Code, query.Code.Trim(), StringComparison.Ordinal))
                {
                    continue;
                }

                bool inEffect = qual.IsInEffect(query.ValidAt, query.KnownAt);
                bool revoked = qual.CurrentValidity is null;
                if (!query.IncludeInactive && !inEffect)
                {
                    continue;
                }

                int? pvNum = null;
                if (qual.ProtocolVersionId == harness.ProtocolV1.Id)
                {
                    pvNum = 1;
                }
                else if (qual.ProtocolVersionId == harness.ProtocolV2.Id)
                {
                    pvNum = 2;
                }
                StudyId? studyId = qual.ProtocolVersionId is not null ? harness.StudyId : null;
                string? studyCode = qual.ProtocolVersionId is not null ? StudyCode : null;

                var periods = qual.Periods
                    .Select(p => new KernelBitemporalPeriodReadModel(
                        p.Period.Valid.Start,
                        p.Period.Valid.End,
                        p.Period.Recorded.Start,
                        p.Period.Recorded.End))
                    .ToList();

                rows.Add(new KernelQualificationReadModel(
                    qual.Id,
                    1,
                    qual.Holder.Kind,
                    qual.Holder.Id,
                    qual.Kind,
                    qual.Code,
                    qual.ProtocolVersionId,
                    pvNum,
                    studyId,
                    studyCode,
                    null,
                    qual.EvidenceArtifactVersionId,
                    qual.RecordedBy,
                    inEffect,
                    qual.CurrentValidity?.Start,
                    qual.CurrentValidity?.End,
                    revoked,
                    periods));
            }

            return Task.FromResult<IReadOnlyList<KernelQualificationReadModel>>(rows);
        }

        public Task<IReadOnlyList<KernelQualificationRequirementReadModel>> ListQualificationRequirementsAsync(
            TenantId tenant,
            KernelQualificationRequirementQuery query,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<KernelQualificationRequirementReadModel>>([]);
    }

    private sealed class LiveAuthorityStore(
        StudyId studyId,
        StudySiteId studySiteId,
        IReadOnlyList<Grant> grants,
        IReadOnlyList<Role> definedRoles,
        IReadOnlyList<QualificationRequirement> requirements,
        IReadOnlyList<Qualification> qualifications) : IAuthorityStore
    {
        private static readonly OrganizationId SponsorId = OrganizationId.New();

        public Task<IReadOnlyList<Grant>> GrantsHeldAsync(TenantId tenant, Actor actor, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Grant>>([.. grants.Where(g => g.TenantId == tenant && g.Grantee == actor)]);

        public Task<Grant?> FindGrantAsync(TenantId tenant, GrantId grant, CancellationToken cancellationToken) =>
            Task.FromResult(grants.SingleOrDefault(g => g.TenantId == tenant && g.Id == grant));

        public Task<IReadOnlyList<Role>> RolesAsync(TenantId tenant, IReadOnlyCollection<RoleId> roles, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Role>>([.. definedRoles.Where(r => roles.Contains(r.Id))]);

        public Task<ScopePath> PathOfAsync(TenantId tenant, NodeRef resource, CancellationToken cancellationToken) =>
            Task.FromResult(resource.Kind switch
            {
                NodeKinds.Study => new ScopePath(SponsorId, studyId),
                NodeKinds.StudySite => new ScopePath(SponsorId, studyId, "US", studySiteId),
                NodeKinds.Enrollment => new ScopePath(SponsorId, studyId, "US", studySiteId),
                _ => ScopePath.TenantWide,
            });

        public Task<IReadOnlyDictionary<NodeRef, EvidenceNodeClassification>> InspectEvidenceNodesAsync(
            TenantId tenant,
            IReadOnlyCollection<NodeRef> nodes,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<NodeRef, EvidenceNodeClassification>>(new Dictionary<NodeRef, EvidenceNodeClassification>());

        public Task<IReadOnlyList<ScopePath>> StudySitePathsAsync(TenantId tenant, NodeRef node, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ScopePath>>([new ScopePath(SponsorId, studyId, "US", studySiteId)]);

        public Task<IReadOnlyList<Qualification>> QualificationsHeldAsync(TenantId tenant, Actor actor, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Qualification>>([.. qualifications.Where(q => q.TenantId == tenant && q.Holder == actor)]);

        public Task<IReadOnlyList<QualificationRequirement>> QualificationRequirementsAsync(TenantId tenant, string capability, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<QualificationRequirement>>([.. requirements.Where(r => r.TenantId == tenant && r.Capability == capability)]);

        public Task<IReadOnlyDictionary<ProtocolVersionId, int>> ProtocolVersionNumbersAsync(
            TenantId tenant,
            IReadOnlyCollection<ProtocolVersionId> versions,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<ProtocolVersionId, int>>(versions.ToDictionary(v => v, _ => 1));
    }

    private sealed class FixedCurrentActor(Actor actor) : ICurrentActor
    {
        public Actor? Actor => actor;
    }

    private sealed class HeaderChangeReason : IKernelChangeReason
    {
        public string? Read(HttpContext context)
        {
            string raw = context.Request.Headers[GatewayHeaders.ChangeReason].ToString();
            return string.IsNullOrWhiteSpace(raw) ? null : raw;
        }
    }

    private sealed class FixedTenantResolver(TenantId tenant) : IKernelTenantResolver
    {
        public ValueTask<KernelTenantResolution> ResolveAsync(ClaimsPrincipal caller, CancellationToken cancellationToken) =>
            ValueTask.FromResult(KernelTenantResolution.Resolved(tenant));
    }

    private sealed class AllowAllNodeVisibility : INodeVisibility
    {
        public ValueTask<IReadOnlyDictionary<NodeRef, MaskReason>> MaskAsync(
            TenantId tenant,
            Actor reader,
            IReadOnlyCollection<NodeRef> nodes,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyDictionary<NodeRef, MaskReason>>(new Dictionary<NodeRef, MaskReason>());
    }

    private sealed class SingleTenantDirectory(TenantId tenantId, string expectedCode) : ITenantDirectory
    {
        public Task<TenantId?> FindActiveByCodeAsync(string code, CancellationToken cancellationToken) =>
            Task.FromResult<TenantId?>(
                string.Equals(code, expectedCode, StringComparison.OrdinalIgnoreCase) ? tenantId : null);
    }

    private sealed class SingleStudyDirectory(TenantId tenantId, StudyId expectedStudyId, string expectedStudyCode) : IStudyDirectory
    {
        private readonly StudyDirectoryEntry _entry = new(
            expectedStudyId,
            1,
            expectedStudyCode,
            "Cardio Study",
            "Phase III",
            OrganizationId.New(),
            1,
            "SPONSOR-01",
            "Cardio Sponsor",
            1);

        public Task<IReadOnlyList<StudyDirectoryEntry>> ListStudiesAsync(TenantId tenant, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<StudyDirectoryEntry>>(tenant == tenantId ? [_entry] : []);

        public Task<StudyDirectoryEntry?> FindStudyAsync(TenantId tenant, StudyId studyId, CancellationToken cancellationToken = default) =>
            Task.FromResult<StudyDirectoryEntry?>(tenant == tenantId && studyId == expectedStudyId ? _entry : null);

        public Task<StudyDirectoryEntry?> FindStudyByCodeAsync(TenantId tenant, string studyCode, CancellationToken cancellationToken = default) =>
            Task.FromResult<StudyDirectoryEntry?>(
                tenant == tenantId && string.Equals(studyCode, expectedStudyCode, StringComparison.OrdinalIgnoreCase) ? _entry : null);

        public Task<IReadOnlyList<OrganizationDirectoryEntry>> ListOrganizationsAsync(TenantId tenant, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<OrganizationDirectoryEntry>>([]);

        public Task<OrganizationDirectoryEntry?> FindOrganizationAsync(TenantId tenant, OrganizationId organizationId, CancellationToken cancellationToken = default) =>
            Task.FromResult<OrganizationDirectoryEntry?>(null);

        public Task<OrganizationDirectoryEntry?> FindOrganizationByCodeAsync(TenantId tenant, string code, CancellationToken cancellationToken = default) =>
            Task.FromResult<OrganizationDirectoryEntry?>(null);

        public Task<IReadOnlyList<SiteDirectoryEntry>> ListSitesAsync(TenantId tenant, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<SiteDirectoryEntry>>([]);

        public Task<SiteDirectoryEntry?> FindSiteAsync(TenantId tenant, SiteId siteId, CancellationToken cancellationToken = default) =>
            Task.FromResult<SiteDirectoryEntry?>(null);

        public Task<SiteDirectoryEntry?> FindSiteByCodeAsync(TenantId tenant, string siteCode, OrganizationId? institutionId = null, CancellationToken cancellationToken = default) =>
            Task.FromResult<SiteDirectoryEntry?>(null);

        public Task<IReadOnlyList<StudySiteDirectoryEntry>> ListStudySitesAsync(TenantId tenant, StudyId studyId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<StudySiteDirectoryEntry>>([]);

        public Task<StudySiteDirectoryEntry?> FindStudySiteAsync(TenantId tenant, StudySiteId studySiteId, CancellationToken cancellationToken = default) =>
            Task.FromResult<StudySiteDirectoryEntry?>(null);

        public Task<StudySiteDirectoryEntry?> FindStudySiteBySiteAsync(TenantId tenant, StudyId studyId, SiteId siteId, CancellationToken cancellationToken = default) =>
            Task.FromResult<StudySiteDirectoryEntry?>(null);
    }

    private sealed class InMemoryProtocolVersionReader(params ProtocolVersionSummary[] versions) : IProtocolVersionReader
    {
        public Task<ProtocolVersionSummary?> GetAsync(TenantId tenant, ProtocolVersionId version, CancellationToken cancellationToken) =>
            Task.FromResult(versions.FirstOrDefault(v => v.Id == version));

        public Task<IReadOnlyList<ProtocolVersionSummary>> ListForStudyAsync(TenantId tenant, StudyId study, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ProtocolVersionSummary>>(versions.Where(v => v.StudyId == study).ToList());

        public Task<SoaMatrix?> GetScheduleOfActivitiesAsync(TenantId tenant, ProtocolVersionId version, CancellationToken cancellationToken) =>
            Task.FromResult<SoaMatrix?>(null);
    }
}
