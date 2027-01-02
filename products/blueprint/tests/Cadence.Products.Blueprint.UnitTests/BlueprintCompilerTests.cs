using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Ddf;
using Cadence.Kernel;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.Protocol.Import;
using Cadence.Kernel.Simulation;
using Cadence.Products.Blueprint.Compiler;
using Cadence.Products.Blueprint.Contracts;
using Cadence.Products.Blueprint.Persistence;
using Cadence.Testing;
using Cadence.TestSupport.Database;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.Products.Blueprint.UnitTests;

/// <summary>
/// Unit tests for Cadence Blueprint USDM/ODM compilation, amendment blast-radius analysis,
/// and Blueprint persistence migration invariants.
/// </summary>
[Trait("Category", "Unit")]
public sealed class BlueprintCompilerTests
{
    private const string SampleUsdmV4 = """
        {
          "usdmVersion": "4.0.0",
          "study": {
            "id": "Study_USDM_1",
            "name": "CADENCE-USDM",
            "extensionAttributes": [
              { "url": "https://vendor.example/usdm/edc-layout", "valueString": "compact" }
            ],
            "versions": [
              {
                "id": "SV_1",
                "titles": [
                  { "id": "T_1", "text": "USDM Imported Trial", "type": { "code": "C207616", "decode": "Official Study Title" } }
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

    private const string SampleOdmV132 = """
        <?xml version="1.0" encoding="UTF-8"?>
        <ODM xmlns="http://www.cdisc.org/ns/odm/v1.3" ODMVersion="1.3.2" FileType="Snapshot" FileOID="OID-ODM-BP-1" CreationDateTime="2026-12-01T10:00:00Z">
          <Study OID="S.BP1">
            <GlobalVariables>
              <StudyName>ODM Blueprint Study</StudyName>
              <StudyDescription>ODM v1.3.2 import test</StudyDescription>
              <ProtocolName>BP-ODM-001</ProtocolName>
            </GlobalVariables>
            <MetaDataVersion OID="MDV.1" Name="v1.0">
              <Protocol>
                <StudyEventRef StudyEventOID="SE.SCR" OrderNumber="1" Mandatory="Yes"/>
              </Protocol>
              <StudyEventDef OID="SE.SCR" Name="Screening" Repeating="No" Type="Scheduled">
                <FormRef FormOID="F.VS" OrderNumber="1" Mandatory="Yes"/>
              </StudyEventDef>
              <FormDef OID="F.VS" Name="Vital Signs" Repeating="No">
                <ItemGroupRef ItemGroupOID="IG.VS" OrderNumber="1" Mandatory="Yes"/>
              </FormDef>
              <ItemGroupDef OID="IG.VS" Name="Vital Signs Group" Repeating="No">
                <ItemRef ItemOID="I.HR" OrderNumber="1" Mandatory="Yes"/>
              </ItemGroupDef>
              <ItemDef OID="I.HR" Name="Heart Rate" DataType="integer">
                <Question><TranslatedText xml:lang="en">Heart Rate (bpm)</TranslatedText></Question>
                <RangeCheck Comparator="GE" SoftHard="Hard">
                  <CheckValue>30</CheckValue>
                  <ErrorMessage><TranslatedText xml:lang="en">Heart rate must be at least 30 bpm</TranslatedText></ErrorMessage>
                </RangeCheck>
              </ItemDef>
            </MetaDataVersion>
          </Study>
        </ODM>
        """;

    private static (BlueprintCompilerService Compiler, FakeGxPClock Clock, IGxPMerkleAuditService<BlueprintDbContext> Audit, BlueprintDbContext Db) CreateSut(
        IProtocolFormCompiler? formCompiler = null)
    {
        var clock = new FakeGxPClock(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
        var services = new ServiceCollection();
        services.AddSingleton<IGxPClock>(clock);
        services.AddCadenceCoreGxP();
        ServiceProvider sp = services.BuildServiceProvider();

        DbContextOptions<BlueprintDbContext> dbOptions = new DbContextOptionsBuilder<BlueprintDbContext>()
            .UseInMemoryDatabase($"blueprint-unit-{Guid.NewGuid():N}")
            .UseInternalServiceProvider(TestEfServiceProviders.InMemoryIgnoringTransactions)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        var db = new BlueprintDbContext(dbOptions);

        IGxPMerkleAuditService<BlueprintDbContext> audit = sp.GetRequiredService<IGxPMerkleAuditService<BlueprintDbContext>>();
        var compiler = new BlueprintCompilerService(
            db,
            clock,
            audit,
            AlwaysWritableClinicalLock.Instance,
            new ProtocolDesignImporterService(),
            formCompiler ?? new ProtocolFormCompiler());
        return (compiler, clock, audit, db);
    }

    private static GxPCallerContext DesignerCaller(ClinicalTenantId tenantKey, string actorId = "designer-bp-1") =>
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
    public async Task CompileProtocol_ReplayingIdenticalInputs_ProducesBitForBitIdenticalFingerprintAndMerkleAudit()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var (compiler, clock, audit, db) = CreateSut();
        await using var _ = db;
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        GxPCallerContext caller = DesignerCaller(tenantKey);

        var firstRequest = new BlueprintCompilationRequest(
            tenantKey,
            studyKey,
            "v1.0",
            """{"study":{"version":"1.0","name":"Oncology Phase 3"},"armCount":2}""",
            ["VISIT-SCREEN", "VISIT-DAY1", "VISIT-WEEK4"],
            ["EC-001", "EC-002"],
            "Initial protocol compilation");

        // Equivalent JSON with reordered keys/whitespace and reordered lists must produce identical fingerprint.
        var replayedRequest = new BlueprintCompilationRequest(
            tenantKey,
            studyKey,
            "v1.0",
            """{"armCount": 2, "study": {"name": "Oncology Phase 3", "version": "1.0"}}""",
            ["VISIT-WEEK4", "VISIT-SCREEN", "VISIT-DAY1"],
            ["EC-002", "EC-001"],
            "Deterministic replay verification");

        BlueprintCompilationArtifact first = await compiler.CompileProtocolAsync(caller, firstRequest, ct);
        clock.Advance(TimeSpan.FromMinutes(5));
        BlueprintCompilationArtifact replay = await compiler.CompileProtocolAsync(caller, replayedRequest, ct);

        first.BuildFingerprint.Should().HaveLength(64);
        replay.BuildFingerprint.Should().Be(first.BuildFingerprint);
        replay.ProtocolVersion.Should().Be("v1.0");
        replay.ScheduleOfActivitiesCount.Should().Be(3);
        replay.EditCheckCount.Should().Be(2);
        GxPAuditVerificationResult verifyResult = await audit.VerifyChainAsync(tenantKey, cancellationToken: ct);
        verifyResult.IsValid.Should().BeTrue();
        verifyResult.VerifiedCount.Should().Be(2);
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-PROV-1")]
    public async Task AnalyzeAmendmentImpact_IdentifiesBlastRadiusAndRegressions_WithoutClaimingEvidenceIsPreserved()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var (compiler, _, audit, db) = CreateSut();
        await using var _ = db;
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        GxPCallerContext caller = DesignerCaller(tenantKey);

        var request = new AmendmentImpactRequest(
            tenantKey,
            studyKey,
            BaselineVersion: "v1.0",
            TargetVersion: "v2.0",
            BaselineVisits: ["VISIT-SCREEN", "VISIT-DAY1"],
            TargetVisits: ["VISIT-SCREEN", "VISIT-DAY1", "VISIT-WEEK8"],
            BaselineForms: ["DM", "VS", "AE"],
            TargetForms: ["DM", "VS", "AE", "LAB"],
            BaselineEditChecks: ["EC-001", "EC-002"],
            TargetEditChecks: ["EC-001", "EC-002", "EC-003"],
            RegressionCases:
            [
                new EditCheckRegressionCase("EC-001", "VS", ExpectedTriggered: true, ObservedTriggered: true),
                new EditCheckRegressionCase("EC-002", "AE", ExpectedTriggered: true, ObservedTriggered: false),
            ],
            ReasonForChange: "Protocol Amendment 1 impact analysis");

        AmendmentBlastRadiusReport report = await compiler.AnalyzeAmendmentImpactAsync(caller, request, ct);

        report.AffectedVisits.Should().Equal("VISIT-WEEK8");
        report.AffectedForms.Should().Equal("AE", "LAB");
        report.AffectedEditChecks.Should().Equal("EC-002", "EC-003");
        report.RegressedRuleIds.Should().Equal("EC-002");
        report.PreservesPriorEvidence.Should().BeFalse("no Kernel comparison ran and rule EC-002 regressed");
        report.AuditBlockHash.Should().NotBeNullOrWhiteSpace();
        (await audit.VerifyChainAsync(tenantKey, cancellationToken: ct)).IsValid.Should().BeTrue();
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task CompileProtocol_CrossTenantCaller_IsRejected()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var (compiler, _, _, db) = CreateSut();
        await using var _ = db;
        ClinicalTenantId callerTenant = ClinicalTenantId.New();
        ClinicalTenantId targetTenant = ClinicalTenantId.New();

        var request = new BlueprintCompilationRequest(
            targetTenant,
            ClinicalStudyId.New(),
            "v1.0",
            """{"study":"cross-tenant"}""",
            ["VISIT-1"],
            ["EC-1"],
            "Cross-tenant attempt");

        Func<Task> act = () => compiler.CompileProtocolAsync(DesignerCaller(callerTenant), request, ct);

        await act.Should().ThrowAsync<UnauthorizedAccessException>();
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public void BlueprintDbContext_EnforcesBlueprintSchema_ForcedRlsOnAuditAndDomainTables_AndGxpConventions()
    {
        DbContextOptions<BlueprintDbContext> options = new DbContextOptionsBuilder<BlueprintDbContext>()
            .UseNpgsql("Host=localhost;Database=cadence_blueprint_model_test")
            .Options;

        using var context = new BlueprintDbContext(options);
        context.SchemaName.Should().Be("blueprint");

        IMigrationsAssembly migrations = context.GetService<IMigrationsAssembly>();
        string provider = context.Database.ProviderName!;
        string sql = string.Join(
            Environment.NewLine,
            migrations.Migrations.Values
                .SelectMany(type => migrations.CreateMigration(type, provider).UpOperations.OfType<SqlOperation>())
                .Select(op => op.Sql));

        foreach (string table in new[]
        {
            "audit_log_entries",
            "blueprint_protocol_builds",
            "blueprint_amendment_impacts",
        })
        {
            sql.Should().Contain(GxPTenantRlsSql.EnableForTenantColumn("blueprint", table));
        }

        foreach (Type entityType in new[]
        {
            typeof(BlueprintProtocolBuild),
            typeof(BlueprintAmendmentImpact),
        })
        {
            typeof(IGxPAuditable).IsAssignableFrom(entityType).Should().BeTrue();
            var efEntity = context.Model.FindEntityType(entityType);
            efEntity.Should().NotBeNull();
            efEntity!.GetSchema().Should().Be("blueprint");
            efEntity.FindProperty("TenantId")!.GetColumnName().Should().Be("tenant_id");
            efEntity.FindProperty(nameof(IGxPAuditable.VersionIndex))!.IsConcurrencyToken.Should().BeTrue();
        }
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-PROV-1")]
    public async Task CompileProtocol_UsdmV4Json_CompilesDeterministicArtifactsAndSurfacesUnmappedNotes()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var (compiler, clock, audit, db) = CreateSut();
        await using var _ = db;
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        GxPCallerContext caller = DesignerCaller(tenantKey);

        var request = new BlueprintCompilationRequest(
            tenantKey,
            studyKey,
            "v1.0-usdm",
            SampleUsdmV4,
            [],
            [],
            "USDM v4 deterministic compile",
            PayloadFormat: "usdm_json",
            FileName: "study.usdm.json");

        BlueprintCompilationArtifact first = await compiler.CompileProtocolAsync(caller, request, ct);
        clock.Advance(TimeSpan.FromMinutes(3));
        BlueprintCompilationArtifact replay = await compiler.CompileProtocolAsync(caller, request, ct);

        first.BuildFingerprint.Should().HaveLength(64);
        replay.BuildFingerprint.Should().Be(first.BuildFingerprint);
        first.CompiledFormHash.Should().NotBeNullOrWhiteSpace().And.StartWith("sha256:").And.HaveLength(71);
        replay.CompiledFormHash.Should().Be(first.CompiledFormHash);
        first.OpenRosaXml.Should().Contain("<h:html").And.Contain("Pulse Rate (beats/min)");
        first.DdfIrJson.Should().Contain("Vital Signs Assessment");
        first.OdmXml.Should().Contain("<ODM").And.Contain("http://www.cdisc.org/ns/odm/v1.3");
        first.ScheduleOfActivitiesCount.Should().BeGreaterThanOrEqualTo(1);
        first.ImportNotes.Should().NotBeNull();
        first.ImportNotes!.Should().Contain(n => n.Contains("C49677", StringComparison.Ordinal));
        first.ImportNotes!.Should().Contain(n => n.Contains("edc-layout", StringComparison.Ordinal));
        (await audit.VerifyChainAsync(tenantKey, cancellationToken: ct)).IsValid.Should().BeTrue();
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-PROV-1")]
    public async Task CompileProtocol_UsdmV4WithUnsupportedMedicalDevicesAndInterventionType_SurfacesExplicitImportNotes()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var (compiler, _, _, db) = CreateSut();
        await using var _ = db;
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        GxPCallerContext caller = DesignerCaller(tenantKey);

        JsonNode root = JsonNode.Parse(SampleUsdmV4)!;
        JsonNode version = root["study"]!["versions"]![0]!;
        version["medicalDevices"] = new JsonArray(
            new JsonObject
            {
                ["id"] = "MD_1",
                ["name"] = "Synthetic Patch Device",
                ["instanceType"] = "MedicalDevice",
            });
        version["studyInterventions"] = new JsonArray(
            new JsonObject
            {
                ["id"] = "SI_DEV_1",
                ["name"] = "Synthetic Patch Device Intervention",
                ["type"] = new JsonObject
                {
                    ["id"] = "CODE_DEV",
                    ["code"] = "C16830",
                    ["decode"] = "Device",
                },
                ["administrations"] = new JsonArray(
                    new JsonObject
                    {
                        ["id"] = "ADMIN_DEV_1",
                        ["medicalDeviceId"] = "MD_1",
                    }),
            });
        version["studyDesigns"]![0]!["studyInterventionIds"] = new JsonArray("SI_DEV_1");

        var request = new BlueprintCompilationRequest(
            tenantKey,
            studyKey,
            "v1.0-device-unsupported",
            root.ToJsonString(),
            [],
            [],
            "USDM v4 unsupported medicalDevices and device intervention reporting",
            PayloadFormat: "usdm_json",
            FileName: "synthetic-device.usdm.json");

        BlueprintCompilationArtifact artifact = await compiler.CompileProtocolAsync(caller, request, ct);

        artifact.ImportNotes.Should().NotBeNull();
        artifact.ImportNotes!.Should().Contain(
            "medicalDevices: medicalDevices (1) are not carried by the protocol design.");
        artifact.ImportNotes!.Should().Contain(
            "SI_DEV_1: intervention type classification 'Device' is not carried by the protocol design (the intervention itself is still carried).");
        artifact.ImportNotes!.Should().Contain(
            "ADMIN_DEV_1: medicalDeviceId 'MD_1' is not carried by the protocol design.");
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-PROV-1")]
    public async Task CompileProtocol_OdmV132Xml_ImportsScheduleAndRangeChecksAndCompilesDeterministically()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var (compiler, _, _, db) = CreateSut();
        await using var _ = db;
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        GxPCallerContext caller = DesignerCaller(tenantKey);

        var request = new BlueprintCompilationRequest(
            tenantKey,
            studyKey,
            "v1.0-odm",
            SampleOdmV132,
            [],
            [],
            "ODM v1.3.2 deterministic compile",
            PayloadFormat: "odm_xml",
            FileName: "study.odm.xml");

        BlueprintCompilationArtifact first = await compiler.CompileProtocolAsync(caller, request, ct);
        BlueprintCompilationArtifact replay = await compiler.CompileProtocolAsync(caller, request, ct);

        first.BuildFingerprint.Should().Be(replay.BuildFingerprint);
        first.CompiledFormHash.Should().Be(replay.CompiledFormHash);
        first.OpenRosaXml.Should().Contain("Heart Rate (bpm)");
        first.OdmXml.Should().Contain("<ODM");
        first.ScheduleOfActivitiesCount.Should().BeGreaterThanOrEqualTo(1);
        first.EditCheckCount.Should().BeGreaterThanOrEqualTo(1);
    }

    [Fact]
    public async Task CompileProtocol_MalformedUsdmOrOdm_ThrowsBlueprintCompilationException()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var (compiler, _, _, db) = CreateSut();
        await using var _ = db;
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        GxPCallerContext caller = DesignerCaller(tenantKey);

        var badOdm = new BlueprintCompilationRequest(
            tenantKey,
            studyKey,
            "v1.0-bad-odm",
            "<ODM><Study><Broken",
            [],
            [],
            "Malformed ODM payload",
            PayloadFormat: "odm_xml");

        Func<Task> act = () => compiler.CompileProtocolAsync(caller, badOdm, ct);
        (await act.Should().ThrowAsync<BlueprintCompilationException>())
            .Which.Problems.Should().NotBeEmpty();
    }

    [Fact]
    public async Task CompileProtocol_AccessibilityValidationFailure_ThrowsBlueprintCompilationException()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var (compiler, _, _, db) = CreateSut(new ThrowingAccessibilityFormCompiler());
        await using var _ = db;
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        GxPCallerContext caller = DesignerCaller(tenantKey);

        var request = new BlueprintCompilationRequest(
            tenantKey,
            studyKey,
            "v1.0-a11y",
            SampleUsdmV4,
            [],
            [],
            "Accessibility validation check",
            PayloadFormat: "usdm_json");

        Func<Task> act = () => compiler.CompileProtocolAsync(caller, request, ct);
        (await act.Should().ThrowAsync<BlueprintCompilationException>())
            .Which.Message.Should().ContainEquivalentOf("accessibility");
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    public async Task AnalyzeAmendmentImpact_RemovingBaselineVisitOrForm_ComputesPreservesPriorEvidenceFalseAndPersistsListableReport()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var (compiler, _, _, db) = CreateSut();
        await using var _ = db;
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        GxPCallerContext caller = DesignerCaller(tenantKey);

        var destructiveRequest = new AmendmentImpactRequest(
            tenantKey,
            studyKey,
            BaselineVersion: "v1.0",
            TargetVersion: "v2.0",
            BaselineVisits: ["VISIT-SCREEN", "VISIT-DAY1"],
            TargetVisits: ["VISIT-SCREEN"],
            BaselineForms: ["DM", "VS"],
            TargetForms: ["DM"],
            BaselineEditChecks: ["EC-001"],
            TargetEditChecks: ["EC-001"],
            RegressionCases: [],
            ReasonForChange: "Removed baseline visit and form");

        AmendmentBlastRadiusReport report = await compiler.AnalyzeAmendmentImpactAsync(caller, destructiveRequest, ct);

        report.PreservesPriorEvidence.Should().BeFalse();
        report.AffectedVisits.Should().Contain("VISIT-DAY1");
        report.AffectedForms.Should().Contain("VS");

        IReadOnlyList<AmendmentBlastRadiusReport> listed = await compiler.ListAmendmentImpactsAsync(tenantKey, studyKey, ct);
        listed.Should().ContainSingle(r => r.AssessmentId == report.AssessmentId && !r.PreservesPriorEvidence);
    }

    private sealed class ThrowingAccessibilityFormCompiler : IProtocolFormCompiler
    {
        public CompiledProtocolForm? Compile(
            ProtocolDesign design,
            string studyIdentifier,
            string versionTag,
            IReadOnlyList<ProtocolFormCodelist>? codelists = null) =>
            throw new AccessibilityValidationException(new AccessibilityReport(
                Status: AccessibilityStatus.Fail,
                LayoutErrors: ["Missing accessible label on item.hr"]));
    }
}
