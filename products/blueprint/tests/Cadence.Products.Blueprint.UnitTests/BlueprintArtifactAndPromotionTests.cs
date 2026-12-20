using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Ddf;
using Cadence.Kernel;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.Protocol.Import;
using Cadence.Kernel.References;
using Cadence.Kernel.Simulation;
using Cadence.Products.Blueprint.Compiler;
using Cadence.Products.Blueprint.Contracts;
using Cadence.Products.Blueprint.Persistence;
using Cadence.Testing;
using Cadence.TestSupport.Database;

using FluentAssertions;

using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.Products.Blueprint.UnitTests;

/// <summary>
/// Unit tests for immutable Blueprint artifact persistence, version-bound retrieval,
/// Part 11 Kernel promotion bridge, and automatic Kernel version resolution during amendment simulation.
/// </summary>
[Trait("Category", "Unit")]
public sealed class BlueprintArtifactAndPromotionTests
{
    private const string SampleUsdmV4 = """
        {
          "usdmVersion": "4.0.0",
          "study": {
            "id": "Study_USDM_ART_1",
            "name": "CADENCE-USDM-ART",
            "versions": [
              {
                "id": "SV_1",
                "titles": [
                  { "id": "T_1", "text": "USDM Artifact Round-Trip Trial", "type": { "code": "C207616", "decode": "Official Study Title" } }
                ],
                "biomedicalConcepts": [
                  {
                    "id": "BC_HR",
                    "name": "Heart Rate",
                    "label": "Pulse Rate (beats/min)",
                    "code": { "id": "AC_1", "standardCode": { "code": "C49677", "decode": "Heart Rate" } }
                  }
                ],
                "studyDesigns": [
                  {
                    "id": "SD_1",
                    "epochs": [ { "id": "EP_1", "name": "Screening" } ],
                    "encounters": [ { "id": "ENC_1", "name": "Screening Visit" } ],
                    "activities": [
                      { "id": "ACT_VITALS", "name": "Vital Signs Assessment", "biomedicalConceptIds": [ "BC_HR" ] }
                    ],
                    "scheduleTimelines": [
                      {
                        "id": "TL_1",
                        "mainTimeline": true,
                        "entryId": "SAI_1",
                        "instances": [
                          {
                            "id": "SAI_1",
                            "instanceType": "ScheduledActivityInstance",
                            "epochId": "EP_1",
                            "encounterId": "ENC_1",
                            "activityIds": [ "ACT_VITALS" ]
                          }
                        ],
                        "timings": [
                          {
                            "id": "TIM_1",
                            "type": { "code": "C71148", "decode": "Fixed Reference" },
                            "value": "P1D",
                            "relativeFromScheduledInstanceId": "SAI_1",
                            "relativeToScheduledInstanceId": "SAI_1"
                          }
                        ]
                      }
                    ]
                  }
                ]
              }
            ]
          }
        }
        """;

    private static (BlueprintCompilerService Compiler, BlueprintPromotionService Promotion, FakeKernelCommandSender KernelCommands, FakeSimulationEngine Simulation, BlueprintDbContext Db) CreateSut()
    {
        var clock = new FakeGxPClock(new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.Zero));
        var services = new ServiceCollection();
        services.AddSingleton<IGxPClock>(clock);
        services.AddCadenceCoreGxP();
        ServiceProvider sp = services.BuildServiceProvider();

        DbContextOptions<BlueprintDbContext> dbOptions = new DbContextOptionsBuilder<BlueprintDbContext>()
            .UseInMemoryDatabase($"blueprint-art-unit-{Guid.NewGuid():N}")
            .UseInternalServiceProvider(TestEfServiceProviders.InMemoryIgnoringTransactions)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        var db = new BlueprintDbContext(dbOptions);

        IGxPMerkleAuditService<BlueprintDbContext> audit = sp.GetRequiredService<IGxPMerkleAuditService<BlueprintDbContext>>();
        var kernelCommands = new FakeKernelCommandSender();
        var simulation = new FakeSimulationEngine();
        var compiler = new BlueprintCompilerService(
            db,
            clock,
            audit,
            new ProtocolDesignImporterService(),
            new ProtocolFormCompiler(),
            conceptRegistry: null,
            simulationEngine: simulation,
            amendmentImpact: null,
            kernelCommands: kernelCommands);
        var promotion = new BlueprintPromotionService(db, clock, audit, kernelCommands);
        return (compiler, promotion, kernelCommands, simulation, db);
    }

    private static GxPCallerContext DesignerCaller(ClinicalTenantId tenantKey, string actorId = "designer-bp-art") =>
        new(
            actorId,
            tenantKey,
            new HashSet<string>(["sponsor_designer"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            IsParticipant: false,
            ParticipantSubject: null);

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-PROV-1")]
    public async Task CompileProtocol_PersistsImmutableArtifactsAndChecksums_WhileKeepingListLightweight()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var (compiler, _, _, _, db) = CreateSut();
        await using var _ = db;

        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalTenantId otherTenant = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        GxPCallerContext caller = DesignerCaller(tenantKey);

        BlueprintCompilationArtifact compiled = await compiler.CompileProtocolAsync(
            caller,
            new BlueprintCompilationRequest(
                tenantKey,
                studyKey,
                "v1.0",
                SampleUsdmV4,
                [],
                [],
                "Persist compiled bundle",
                PayloadFormat: "usdm_json",
                FileName: "trial.usdm.json"),
            ct);

        compiled.CanonicalUsdmSha256.Should().NotBeNullOrWhiteSpace().And.HaveLength(64);

        IReadOnlyList<BlueprintCompilationArtifact> listed = await compiler.ListCompilationsAsync(tenantKey, studyKey, ct);
        listed.Should().ContainSingle();
        listed[0].OpenRosaXml.Should().BeNull("list endpoint must remain payload-free");
        listed[0].DdfIrJson.Should().BeNull("list endpoint must remain payload-free");
        listed[0].OdmXml.Should().BeNull("list endpoint must remain payload-free");
        listed[0].CanonicalUsdmSha256.Should().Be(compiled.CanonicalUsdmSha256);

        BlueprintCompilationDetail? detail = await compiler.GetCompilationAsync(tenantKey, compiled.BuildId, ct);
        detail.Should().NotBeNull();
        detail!.CanonicalUsdmJson.Should().NotBeNullOrWhiteSpace();
        detail.OpenRosaXml.Should().Be(compiled.OpenRosaXml);
        detail.DdfIrJson.Should().Be(compiled.DdfIrJson);
        detail.OdmXml.Should().Be(compiled.OdmXml);
        detail.ArtifactChecksums.CanonicalUsdmSha256.Should().Be(compiled.CanonicalUsdmSha256);
        detail.ArtifactChecksums.OpenRosaSha256.Should().HaveLength(64);
        detail.ArtifactChecksums.DdfIrSha256.Should().HaveLength(64);
        detail.ArtifactChecksums.OdmXmlSha256.Should().HaveLength(64);

        // Cross-tenant isolation returns null without leaking existence.
        (await compiler.GetCompilationAsync(otherTenant, compiled.BuildId, ct)).Should().BeNull();

        foreach (string artifactType in new[] { "usdm", "openrosa", "ddf-ir", "odm" })
        {
            BlueprintArtifactDownload? download = await compiler.GetCompilationArtifactAsync(tenantKey, compiled.BuildId, artifactType, ct);
            download.Should().NotBeNull();
            download!.Sha256.Should().HaveLength(64);
            download.Content.Should().NotBeNullOrWhiteSpace();
            download.FileName.Should().Contain(studyKey.Value.ToString("D"));
        }

        Func<Task> badType = () => compiler.GetCompilationArtifactAsync(tenantKey, compiled.BuildId, "fhir", ct);
        await badType.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-PROV-1")]
    public async Task PromoteBuild_DispatchesImportProtocolDraftWithStagedConcepts_EnforcesIdempotencyAndTamperCheck()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var (compiler, promotion, kernelCommands, _, db) = CreateSut();
        await using var _ = db;

        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        GxPCallerContext caller = DesignerCaller(tenantKey);

        BlueprintCompilationArtifact compiled = await compiler.CompileProtocolAsync(
            caller,
            new BlueprintCompilationRequest(
                tenantKey,
                studyKey,
                "v1.0",
                SampleUsdmV4,
                [],
                [],
                "Compile before promotion",
                PayloadFormat: "usdm_json"),
            ct);

        var promoteRequest = new BlueprintPromotionRequest(
            tenantKey,
            BlueprintPromotionMode.CreateDraft,
            "Promote USDM v1.0 to Core Kernel");

        BlueprintPromotionResult first = await promotion.PromoteBuildAsync(
            caller,
            compiled.BuildId,
            promoteRequest,
            verifiedSigner: "Dr. Study Designer",
            signatureTokenId: "sig-jti-001",
            ct);

        first.AlreadyPromoted.Should().BeFalse();
        first.KernelProtocolVersionId.Should().NotBeEmpty();
        first.KernelProtocolVersionNumber.Should().Be(1);
        first.PromotedBy.Should().Be("Dr. Study Designer");
        first.PromotionSignatureTokenId.Should().Be("sig-jti-001");
        first.PromotionAuditBlockHash.Should().NotBeNullOrWhiteSpace();

        kernelCommands.SentCommands.Should().ContainSingle();
        kernelCommands.SentCommands[0].Should().BeOfType<ImportProtocolDraft>()
            .Which.StagedConcepts.Should().NotBeEmpty("fallback sponsor concepts must be staged for atomic Kernel commit");

        BlueprintProtocolBuild persistedBuild = await db.ProtocolBuilds.SingleAsync(b => b.Id == compiled.BuildId, ct);
        persistedBuild.VersionIndex.Should().Be(2);
        persistedBuild.KernelProtocolVersionId.Should().Be(first.KernelProtocolVersionId);

        // Idempotent retry returns existing promotion without re-dispatching to Kernel.
        BlueprintPromotionResult retry = await promotion.PromoteBuildAsync(
            caller,
            compiled.BuildId,
            promoteRequest,
            verifiedSigner: "Dr. Study Designer",
            signatureTokenId: "sig-jti-002",
            ct);

        retry.AlreadyPromoted.Should().BeTrue();
        retry.KernelProtocolVersionId.Should().Be(first.KernelProtocolVersionId);
        kernelCommands.SentCommands.Should().HaveCount(1);

        // Conflicting target on already-promoted build throws 409.
        Func<Task> conflicting = () => promotion.PromoteBuildAsync(
            caller,
            compiled.BuildId,
            new BlueprintPromotionRequest(
                tenantKey,
                BlueprintPromotionMode.UpdateExisting,
                "Conflicting target",
                TargetKernelProtocolVersionId: Guid.CreateVersion7()),
            verifiedSigner: "Dr. Study Designer",
            signatureTokenId: "sig-jti-003",
            ct);

        (await conflicting.Should().ThrowAsync<BlueprintPromotionException>())
            .Which.StatusCode.Should().Be(StatusCodes.Status409Conflict);
    }

    [Fact]
    [KernelRule("K-PROV-1")]
    public async Task PromoteBuild_FailsClosedWith422_WhenPersistedUsdmPayloadIsTampered()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var (compiler, promotion, kernelCommands, _, db) = CreateSut();
        await using var _ = db;

        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        GxPCallerContext caller = DesignerCaller(tenantKey);

        BlueprintCompilationArtifact compiled = await compiler.CompileProtocolAsync(
            caller,
            new BlueprintCompilationRequest(
                tenantKey,
                studyKey,
                "v1.0",
                """{"study":"plain-protocol"}""",
                ["V1"],
                ["EC1"],
                "Compile plain protocol"),
            ct);

        // Simulate out-of-band tampering in the artifact row.
        BlueprintCompilationArtifactRecord row = await db.CompilationArtifacts.SingleAsync(a => a.BuildId == compiled.BuildId, ct);
        db.CompilationArtifacts.Remove(row);
        await db.SaveChangesAsync(ct);
        db.CompilationArtifacts.Add(new BlueprintCompilationArtifactRecord
        {
            BuildId = row.BuildId,
            TenantId = row.TenantId,
            StudyKey = row.StudyKey,
            CanonicalUsdmJson = """{"study":"tampered-protocol"}""",
            ImportNotesJson = "[]",
            StagedConceptsJson = "[]",
            CreatedAt = row.CreatedAt,
        });
        await db.SaveChangesAsync(ct);

        Func<Task> promoteTampered = () => promotion.PromoteBuildAsync(
            caller,
            compiled.BuildId,
            new BlueprintPromotionRequest(tenantKey, BlueprintPromotionMode.CreateDraft, "Should fail integrity check"),
            verifiedSigner: "Dr. Integrity",
            signatureTokenId: "sig-jti-tamper",
            ct);

        BlueprintPromotionException ex = (await promoteTampered.Should().ThrowAsync<BlueprintPromotionException>()).Which;
        ex.StatusCode.Should().Be(StatusCodes.Status422UnprocessableEntity);
        ex.ErrorCode.Should().Be("BLUEPRINT.ARTIFACT_INTEGRITY_MISMATCH");
        kernelCommands.SentCommands.Should().BeEmpty();
    }

    [Fact]
    [KernelRule("K-PROT-2")]
    public async Task AnalyzeAmendmentImpact_AutomaticallyResolvesPromotedKernelProtocolVersionId()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var (compiler, promotion, _, simulation, db) = CreateSut();
        await using var _ = db;

        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        GxPCallerContext caller = DesignerCaller(tenantKey);

        BlueprintCompilationArtifact v2Compiled = await compiler.CompileProtocolAsync(
            caller,
            new BlueprintCompilationRequest(
                tenantKey,
                studyKey,
                "v2.0",
                """{"study":"v2-amended"}""",
                ["V1"],
                ["EC1"],
                "Compile v2.0"),
            ct);

        BlueprintPromotionResult promoted = await promotion.PromoteBuildAsync(
            caller,
            v2Compiled.BuildId,
            new BlueprintPromotionRequest(tenantKey, BlueprintPromotionMode.CreateDraft, "Promote v2.0"),
            verifiedSigner: "Dr. Designer",
            signatureTokenId: "sig-jti-v2",
            ct);

        // Omit KernelProtocolVersionId; BlueprintCompilerService must resolve it automatically by TargetVersion.
        AmendmentBlastRadiusReport report = await compiler.AnalyzeAmendmentImpactAsync(
            caller,
            new AmendmentImpactRequest(
                tenantKey,
                studyKey,
                BaselineVersion: "v1.0",
                TargetVersion: "v2.0",
                BaselineVisits: ["V1"],
                TargetVisits: ["V1"],
                BaselineForms: ["DM"],
                TargetForms: ["DM"],
                BaselineEditChecks: [],
                TargetEditChecks: [],
                RegressionCases: [],
                ReasonForChange: "Auto-resolve promoted Kernel version"),
            ct);

        simulation.SimulatedVersionIds.Should().ContainSingle().Which.Value.Should().Be(promoted.KernelProtocolVersionId);
        report.SimulationResultHash.Should().Be("sha256:fake-sim-hash");
    }

    private sealed class FakeKernelCommandSender : IKernelCommandSender
    {
        public List<object> SentCommands { get; } = [];

        public Task<CommandResult<TResult>> SendAsync<TResult>(
            ICommand<TResult> command,
            CommandMetadata? metadata = null,
            CancellationToken cancellationToken = default)
        {
            SentCommands.Add(command);
            if (command is ImportProtocolDraft import)
            {
                var state = new ProtocolVersionState(import.TargetVersionId, import.StudyId, 1, ProtocolVersionStatus.Draft, null);
                return Task.FromResult(CommandResult<TResult>.Success((TResult)(object)state));
            }

            if (command is CreateProtocolDraft create)
            {
                var state = new ProtocolVersionState(create.ProtocolVersionId, create.StudyId, 1, ProtocolVersionStatus.Draft, null);
                return Task.FromResult(CommandResult<TResult>.Success((TResult)(object)state));
            }

            throw new NotSupportedException($"Unexpected command type: {command.GetType().Name}");
        }
    }

    private sealed class FakeSimulationEngine : ISimulationEngine
    {
        public List<ProtocolVersionId> SimulatedVersionIds { get; } = [];

        public Task<CommandResult<SimulationResult>> SimulateAsync(
            TenantId tenant,
            SimulationRequest request,
            CancellationToken cancellationToken)
        {
            if (request.Candidate.VersionId is { } versionId)
            {
                SimulatedVersionIds.Add(versionId);
            }

            var now = new DateTimeOffset(2026, 6, 15, 12, 0, 0, TimeSpan.Zero);
            var scope = NodeRef.For(request.Candidate.VersionId ?? ProtocolVersionId.New(), 1);
            var result = new SimulationResult(
                Scope: scope,
                AsOf: new SimulationAsOf(now, now),
                Candidate: new CandidateSummary(CandidateKind.ProtocolVersion, scope, null, "sha256:fake", null),
                EngineVersions: [new EngineVersion("fake-sim", "1.0")],
                InputHash: "sha256:fake-input",
                ResultHash: "sha256:fake-sim-hash",
                StructuralDiff: [new ElementChange("FORM_VS", "CollectionSpec", ElementChangeKind.Changed, ["items"])],
                ScheduleChanges: [],
                Masked: []);
            return Task.FromResult(CommandResult<SimulationResult>.Success(result));
        }
    }
}
