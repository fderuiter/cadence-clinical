using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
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
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.Protocol.Import;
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
/// Unit tests for Blueprint terminology resolution, deterministic content-addressed staging,
/// fail-closed conflict detection, and authoritative Core Kernel registration during promotion.
/// </summary>
[Trait("Category", "Unit")]
public sealed class BlueprintTerminologyStagingTests
{
    private const string UsdmWithSponsorCodelistV1 = """
        {
          "usdmVersion": "4.0.0",
          "study": {
            "id": "Study_TERM_SPONSOR_1",
            "name": "CADENCE-TERM-SPONSOR",
            "versions": [
              {
                "id": "SV_1",
                "titles": [
                  { "id": "T_1", "text": "Sponsor Codelist Trial", "type": { "code": "C207616", "decode": "Official Study Title" } }
                ],
                "biomedicalConcepts": [
                  {
                    "id": "BC_SEX",
                    "name": "Sex",
                    "label": "Biological Sex",
                    "code": { "id": "AC_1", "standardCode": { "code": "C28421", "decode": "Sex" } },
                    "properties": [
                      {
                        "id": "P_SEX",
                        "name": "SEX",
                        "label": "Sex",
                        "datatype": "string",
                        "isRequired": true,
                        "responseCodes": [
                          { "id": "RC_F", "code": { "code": "F", "decode": "Female", "codeSystem": "https://sponsor.example.org/codelists/study-sex", "codeSystemVersion": "v1" } },
                          { "id": "RC_M", "code": { "code": "M", "decode": "Male", "codeSystem": "https://sponsor.example.org/codelists/study-sex", "codeSystemVersion": "v1" } }
                        ]
                      }
                    ]
                  }
                ],
                "studyDesigns": [
                  {
                    "id": "SD_1",
                    "epochs": [ { "id": "EP_1", "name": "Screening" } ],
                    "encounters": [ { "id": "ENC_1", "name": "Screening Visit" } ],
                    "activities": [
                      { "id": "ACT_DM", "name": "Demographics", "biomedicalConceptIds": [ "BC_SEX" ] }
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
                            "activityIds": [ "ACT_DM" ]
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

    private const string UsdmWithSponsorCodelistV2Revised = """
        {
          "usdmVersion": "4.0.0",
          "study": {
            "id": "Study_TERM_SPONSOR_1",
            "name": "CADENCE-TERM-SPONSOR",
            "versions": [
              {
                "id": "SV_2",
                "titles": [
                  { "id": "T_1", "text": "Sponsor Codelist Trial v2", "type": { "code": "C207616", "decode": "Official Study Title" } }
                ],
                "biomedicalConcepts": [
                  {
                    "id": "BC_SEX",
                    "name": "Sex",
                    "label": "Biological Sex",
                    "code": { "id": "AC_1", "standardCode": { "code": "C28421", "decode": "Sex" } },
                    "properties": [
                      {
                        "id": "P_SEX",
                        "name": "SEX",
                        "label": "Sex",
                        "datatype": "string",
                        "isRequired": true,
                        "responseCodes": [
                          { "id": "RC_F", "code": { "code": "F", "decode": "Female", "codeSystem": "https://sponsor.example.org/codelists/study-sex", "codeSystemVersion": "v2" } },
                          { "id": "RC_M", "code": { "code": "M", "decode": "Male", "codeSystem": "https://sponsor.example.org/codelists/study-sex", "codeSystemVersion": "v2" } },
                          { "id": "RC_U", "code": { "code": "U", "decode": "Unknown", "codeSystem": "https://sponsor.example.org/codelists/study-sex", "codeSystemVersion": "v2" } }
                        ]
                      }
                    ]
                  }
                ],
                "studyDesigns": [
                  {
                    "id": "SD_1",
                    "epochs": [ { "id": "EP_1", "name": "Screening" } ],
                    "encounters": [ { "id": "ENC_1", "name": "Screening Visit" } ],
                    "activities": [
                      { "id": "ACT_DM", "name": "Demographics", "biomedicalConceptIds": [ "BC_SEX" ] }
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
                            "activityIds": [ "ACT_DM" ]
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

    private const string UsdmWithSexCodelistV1 = """
        {
          "usdmVersion": "4.0.0",
          "study": {
            "id": "Study_TERM_1",
            "name": "CADENCE-TERM",
            "versions": [
              {
                "id": "SV_1",
                "titles": [
                  { "id": "T_1", "text": "Terminology Staging Trial", "type": { "code": "C207616", "decode": "Official Study Title" } }
                ],
                "biomedicalConcepts": [
                  {
                    "id": "BC_SEX",
                    "name": "Sex",
                    "label": "Biological Sex",
                    "code": { "id": "AC_1", "standardCode": { "code": "C28421", "decode": "Sex" } },
                    "properties": [
                      {
                        "id": "P_SEX",
                        "name": "SEX",
                        "label": "Sex",
                        "datatype": "string",
                        "isRequired": true,
                        "responseCodes": [
                          { "id": "RC_F", "code": { "code": "F", "decode": "Female", "codeSystem": "sdtmct", "codeSystemVersion": "2024-09-27" } },
                          { "id": "RC_M", "code": { "code": "M", "decode": "Male", "codeSystem": "sdtmct", "codeSystemVersion": "2024-09-27" } }
                        ]
                      }
                    ]
                  }
                ],
                "studyDesigns": [
                  {
                    "id": "SD_1",
                    "epochs": [ { "id": "EP_1", "name": "Screening" } ],
                    "encounters": [ { "id": "ENC_1", "name": "Screening Visit" } ],
                    "activities": [
                      { "id": "ACT_DM", "name": "Demographics", "biomedicalConceptIds": [ "BC_SEX" ] }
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
                            "activityIds": [ "ACT_DM" ]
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

    private const string UsdmWithIntraProtocolConflictingCodelist = """
        {
          "usdmVersion": "4.0.0",
          "study": {
            "id": "Study_TERM_CONFLICT",
            "name": "CADENCE-TERM-CONFLICT",
            "versions": [
              {
                "id": "SV_1",
                "titles": [
                  { "id": "T_1", "text": "Conflicting Codelist Trial", "type": { "code": "C207616", "decode": "Official Study Title" } }
                ],
                "biomedicalConcepts": [
                  {
                    "id": "BC_SEX_1",
                    "name": "Sex Primary",
                    "label": "Biological Sex Primary",
                    "code": { "id": "AC_1", "standardCode": { "code": "C28421", "decode": "Sex" } },
                    "properties": [
                      {
                        "id": "P_SEX_1",
                        "name": "SEX",
                        "label": "Sex",
                        "datatype": "string",
                        "isRequired": true,
                        "responseCodes": [
                          { "id": "RC_F", "code": { "code": "F", "decode": "Female", "codeSystem": "https://sponsor.example.org/codelists/study-sex", "codeSystemVersion": "v1" } },
                          { "id": "RC_M", "code": { "code": "M", "decode": "Male", "codeSystem": "https://sponsor.example.org/codelists/study-sex", "codeSystemVersion": "v1" } }
                        ]
                      }
                    ]
                  },
                  {
                    "id": "BC_SEX_2",
                    "name": "Sex Secondary",
                    "label": "Biological Sex Secondary",
                    "code": { "id": "AC_2", "standardCode": { "code": "C28421", "decode": "Sex" } },
                    "properties": [
                      {
                        "id": "P_SEX_2",
                        "name": "SEX",
                        "label": "Sex",
                        "datatype": "string",
                        "isRequired": true,
                        "responseCodes": [
                          { "id": "RC_F2", "code": { "code": "F", "decode": "Female", "codeSystem": "https://sponsor.example.org/codelists/study-sex", "codeSystemVersion": "v1" } },
                          { "id": "RC_M2", "code": { "code": "M", "decode": "Male", "codeSystem": "https://sponsor.example.org/codelists/study-sex", "codeSystemVersion": "v1" } },
                          { "id": "RC_U2", "code": { "code": "U", "decode": "Unknown", "codeSystem": "https://sponsor.example.org/codelists/study-sex", "codeSystemVersion": "v1" } }
                        ]
                      }
                    ]
                  }
                ],
                "studyDesigns": [
                  {
                    "id": "SD_1",
                    "epochs": [ { "id": "EP_1", "name": "Screening" } ],
                    "encounters": [ { "id": "ENC_1", "name": "Screening Visit" } ],
                    "activities": [
                      { "id": "ACT_DM", "name": "Demographics", "biomedicalConceptIds": [ "BC_SEX_1", "BC_SEX_2" ] }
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
                            "activityIds": [ "ACT_DM" ]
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

    private const string OdmWithCodeList = """
        <?xml version="1.0" encoding="UTF-8"?>
        <ODM xmlns="http://www.cdisc.org/ns/odm/v1.3" ODMVersion="1.3.2" FileType="Snapshot" FileOID="OID-ODM-CL-1" CreationDateTime="2026-12-01T10:00:00Z">
          <Study OID="S.CL1">
            <GlobalVariables>
              <StudyName>ODM CodeList Study</StudyName>
              <StudyDescription>ODM codelist staging test</StudyDescription>
              <ProtocolName>BP-ODM-CL-001</ProtocolName>
            </GlobalVariables>
            <MetaDataVersion OID="MDV.1" Name="v1.0">
              <Protocol>
                <StudyEventRef StudyEventOID="SE.SCR" OrderNumber="1" Mandatory="Yes"/>
              </Protocol>
              <StudyEventDef OID="SE.SCR" Name="Screening" Repeating="No" Type="Scheduled">
                <FormRef FormOID="F.DM" OrderNumber="1" Mandatory="Yes"/>
              </StudyEventDef>
              <FormDef OID="F.DM" Name="Demographics" Repeating="No">
                <ItemGroupRef ItemGroupOID="IG.DM" OrderNumber="1" Mandatory="Yes"/>
              </FormDef>
              <ItemGroupDef OID="IG.DM" Name="Demographics Group" Repeating="No">
                <ItemRef ItemOID="I.SEX" OrderNumber="1" Mandatory="Yes"/>
              </ItemGroupDef>
              <ItemDef OID="I.SEX" Name="Sex" DataType="text">
                <Question><TranslatedText xml:lang="en">Biological Sex</TranslatedText></Question>
                <CodeListRef CodeListOID="CL.SEX"/>
              </ItemDef>
              <CodeList OID="CL.SEX" Name="Sex" DataType="text">
                <CodeListItem CodedValue="F"><Decode><TranslatedText xml:lang="en">Female</TranslatedText></Decode></CodeListItem>
                <CodeListItem CodedValue="M"><Decode><TranslatedText xml:lang="en">Male</TranslatedText></Decode></CodeListItem>
              </CodeList>
            </MetaDataVersion>
          </Study>
        </ODM>
        """;

    private static (BlueprintCompilerService Compiler, BlueprintPromotionService Promotion, RecordingKernelCommandSender Commands, InMemoryConceptRegistry Registry, BlueprintDbContext Db) CreateSut(
        InMemoryConceptRegistry? registry = null,
        RecordingKernelCommandSender? commands = null,
        bool omitPromotionConceptRegistry = false)
    {
        var clock = new FakeGxPClock(new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero));
        var services = new ServiceCollection();
        services.AddSingleton<IGxPClock>(clock);
        services.AddCadenceCoreGxP();
        ServiceProvider sp = services.BuildServiceProvider();

        DbContextOptions<BlueprintDbContext> dbOptions = new DbContextOptionsBuilder<BlueprintDbContext>()
            .UseInMemoryDatabase($"blueprint-term-unit-{Guid.NewGuid():N}")
            .UseInternalServiceProvider(TestEfServiceProviders.InMemoryIgnoringTransactions)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        var db = new BlueprintDbContext(dbOptions);

        IGxPMerkleAuditService<BlueprintDbContext> audit = sp.GetRequiredService<IGxPMerkleAuditService<BlueprintDbContext>>();
        var conceptRegistry = registry ?? new InMemoryConceptRegistry();
        var kernelCommands = commands ?? new RecordingKernelCommandSender();

        var compiler = new BlueprintCompilerService(
            db,
            clock,
            audit,
            AlwaysWritableClinicalLock.Instance,
            new ProtocolDesignImporterService(),
            new ProtocolFormCompiler(),
            conceptRegistry: conceptRegistry,
            simulationEngine: null,
            amendmentImpact: null,
            kernelCommands: kernelCommands);

        var promotion = new BlueprintPromotionService(
            db,
            clock,
            audit,
            AlwaysWritableClinicalLock.Instance,
            kernelCommands,
            protocolVersions: null,
            conceptRegistry: omitPromotionConceptRegistry ? null : conceptRegistry);

        return (compiler, promotion, kernelCommands, conceptRegistry, db);
    }

    private static string BuildUsdmWithCodeSystem(string codeSystem, string? codeSystemVersion)
    {
        string versionProperty = codeSystemVersion is null
            ? string.Empty
            : $", \"codeSystemVersion\": \"{codeSystemVersion}\"";
        return $$"""
        {
          "usdmVersion": "4.0.0",
          "study": {
            "id": "Study_TERM_STD",
            "name": "CADENCE-TERM-STD",
            "versions": [
              {
                "id": "SV_1",
                "titles": [
                  { "id": "T_1", "text": "Standard Terminology Trial", "type": { "code": "C207616", "decode": "Official Study Title" } }
                ],
                "biomedicalConcepts": [
                  {
                    "id": "BC_SEX",
                    "name": "Sex",
                    "label": "Biological Sex",
                    "code": { "id": "AC_1", "standardCode": { "code": "C28421", "decode": "Sex" } },
                    "properties": [
                      {
                        "id": "P_SEX",
                        "name": "SEX",
                        "label": "Sex",
                        "datatype": "string",
                        "isRequired": true,
                        "responseCodes": [
                          { "id": "RC_F", "code": { "code": "F", "decode": "Female", "codeSystem": "{{codeSystem}}"{{versionProperty}} } },
                          { "id": "RC_M", "code": { "code": "M", "decode": "Male", "codeSystem": "{{codeSystem}}"{{versionProperty}} } }
                        ]
                      }
                    ]
                  }
                ],
                "studyDesigns": [
                  {
                    "id": "SD_1",
                    "epochs": [ { "id": "EP_1", "name": "Screening" } ],
                    "encounters": [ { "id": "ENC_1", "name": "Screening Visit" } ],
                    "activities": [
                      { "id": "ACT_DM", "name": "Demographics", "biomedicalConceptIds": [ "BC_SEX" ] }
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
                            "activityIds": [ "ACT_DM" ]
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
    }

    private static GxPCallerContext DesignerCaller(ClinicalTenantId tenantKey) =>
        new(
            "designer-term-1",
            tenantKey,
            new HashSet<string>(["sponsor_designer"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            IsParticipant: false,
            ParticipantSubject: null);

    private static IReadOnlyList<JsonElement> ParseStagedArray(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.EnumerateArray().Select(static e => e.Clone()).ToList();
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-SEM-1")]
    public async Task CompileProtocol_WhenTerminologyNotRegistered_StagesDeterministicVersion_AndDiffersWhenEntriesChange()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var (compiler, _, _, _, db) = CreateSut();
        await using var _ = db;

        ClinicalTenantId tenant = ClinicalTenantId.New();
        ClinicalStudyId studyA = ClinicalStudyId.New();
        ClinicalStudyId studyB = ClinicalStudyId.New();
        GxPCallerContext caller = DesignerCaller(tenant);

        BlueprintCompilationArtifact buildA = await compiler.CompileProtocolAsync(
            caller,
            new BlueprintCompilationRequest(tenant, studyA, "v1.0", UsdmWithSponsorCodelistV1, [], [], "Compile v1 study A", "usdm_json"),
            ct);
        BlueprintCompilationArtifact buildB = await compiler.CompileProtocolAsync(
            caller,
            new BlueprintCompilationRequest(tenant, studyB, "v1.0", UsdmWithSponsorCodelistV1, [], [], "Compile v1 study B", "usdm_json"),
            ct);
        BlueprintCompilationArtifact buildV2 = await compiler.CompileProtocolAsync(
            caller,
            new BlueprintCompilationRequest(tenant, studyA, "v2.0", UsdmWithSponsorCodelistV2Revised, [], [], "Compile v2 revised codelist", "usdm_json"),
            ct);

        BlueprintCompilationArtifactRecord recA = await db.CompilationArtifacts.SingleAsync(x => x.BuildId == buildA.BuildId, ct);
        BlueprintCompilationArtifactRecord recB = await db.CompilationArtifacts.SingleAsync(x => x.BuildId == buildB.BuildId, ct);
        BlueprintCompilationArtifactRecord recV2 = await db.CompilationArtifacts.SingleAsync(x => x.BuildId == buildV2.BuildId, ct);

        IReadOnlyList<JsonElement> stagedA = ParseStagedArray(recA.StagedTerminologyJson);
        IReadOnlyList<JsonElement> stagedB = ParseStagedArray(recB.StagedTerminologyJson);
        IReadOnlyList<JsonElement> stagedV2 = ParseStagedArray(recV2.StagedTerminologyJson);

        stagedA.Should().ContainSingle();
        stagedB.Should().ContainSingle();
        stagedV2.Should().ContainSingle();

        stagedA[0].GetProperty("SystemUri").GetString().Should().Be("urn:cadence:terminology:protocol-codelists",
            "arbitrary sponsor https:// URIs must be staged as sponsor-local codelists rather than misclassified as standard");
        stagedA[0].GetProperty("ReleasedOn").GetString().Should().Be("2026-12-20",
            "missing yyyy-MM-dd release date must default to the compile date from IGxPClock rather than 2026-01-01");

        Guid versionIdA = stagedA[0].GetProperty("CodeSystemVersionId").GetGuid();
        Guid versionIdB = stagedB[0].GetProperty("CodeSystemVersionId").GetGuid();
        Guid versionIdV2 = stagedV2[0].GetProperty("CodeSystemVersionId").GetGuid();

        string shaA = stagedA[0].GetProperty("Package").GetProperty("Sha256").GetString()!;
        string shaB = stagedB[0].GetProperty("Package").GetProperty("Sha256").GetString()!;
        string shaV2 = stagedV2[0].GetProperty("Package").GetProperty("Sha256").GetString()!;

        versionIdA.Should().Be(versionIdB, "identical codelists in the same tenant must share a content-addressed version ID");
        shaA.Should().Be(shaB);
        versionIdV2.Should().NotBe(versionIdA, "revised codelist entries must produce a distinct immutable version ID");
        shaV2.Should().NotBe(shaA);
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-SEM-1")]
    public async Task CompileProtocol_WhenTerminologyAlreadyRegistered_ReusesExistingVersionWithoutStaging()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var registry = new InMemoryConceptRegistry();
        var (compiler, promotion, commands, _, db) = CreateSut(registry: registry);
        await using var _ = db;

        ClinicalTenantId tenant = ClinicalTenantId.New();
        ClinicalStudyId study = ClinicalStudyId.New();
        TenantId kernelTenant = TenantId.FromGuid(tenant.Value);
        CodeSystemId existingSystemId = CodeSystemId.New();
        CodeSystemVersionId existingVersionId = CodeSystemVersionId.New();

        registry.SeedVersion(
            kernelTenant,
            new CodeSystemView(existingSystemId, KnownCodeSystems.SdtmCt, "CDISC SDTM CT", "CDISC", LicenseClass.Open),
            new CodeSystemVersionView(existingVersionId, existingSystemId, KnownCodeSystems.SdtmCt, "2024-09-27", new DateOnly(2024, 9, 27), LicenseClass.Open, "sha256:preexisting", 2),
            [
                new CodeSystemEntryView(existingVersionId, "F", "Female", "C66731", "F", null, []),
                new CodeSystemEntryView(existingVersionId, "M", "Male", "C66731", "M", null, []),
            ]);

        BlueprintCompilationArtifact compiled = await compiler.CompileProtocolAsync(
            DesignerCaller(tenant),
            new BlueprintCompilationRequest(tenant, study, "v1.0", UsdmWithSexCodelistV1, [], [], "Compile reusing CT", "usdm_json"),
            ct);

        compiled.ImportNotes.Should().Contain(n => n.Contains("DM.SEX -> C66731", StringComparison.Ordinal));

        BlueprintCompilationArtifactRecord record = await db.CompilationArtifacts.SingleAsync(x => x.BuildId == compiled.BuildId, ct);
        ParseStagedArray(record.StagedTerminologyJson).Should().BeEmpty();

        BlueprintPromotionResult promoted = await promotion.PromoteBuildAsync(
            DesignerCaller(tenant),
            compiled.BuildId,
            new BlueprintPromotionRequest(tenant, BlueprintPromotionMode.CreateDraft, "Promote reusing existing CT"),
            "designer-term-1",
            "sig-reuse-1",
            ct);

        promoted.AlreadyPromoted.Should().BeFalse();
        commands.SentCommands.OfType<RegisterCodeSystem>().Should().BeEmpty();
        commands.SentCommands.OfType<ImportCodeSystemVersion>().Should().BeEmpty();
        ImportProtocolDraft dispatchedDraft = commands.SentCommands.OfType<ImportProtocolDraft>().Should().ContainSingle().Subject;
        dispatchedDraft.Content.Should().Contain(existingVersionId.Value.ToString("D"));
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-SEM-1")]
    public async Task CompileAndPromote_OdmWithCodeList_RegistersCodeSystemAndVersionBeforeProtocolDraft()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var (compiler, promotion, commands, _, db) = CreateSut();
        await using var _ = db;

        ClinicalTenantId tenant = ClinicalTenantId.New();
        ClinicalStudyId study = ClinicalStudyId.New();
        GxPCallerContext caller = DesignerCaller(tenant);

        BlueprintCompilationArtifact compiled = await compiler.CompileProtocolAsync(
            caller,
            new BlueprintCompilationRequest(tenant, study, "v1.0", OdmWithCodeList, [], [], "Compile ODM with codelist", "odm_xml", "dm.odm.xml"),
            ct);

        BlueprintCompilationArtifactRecord record = await db.CompilationArtifacts.SingleAsync(x => x.BuildId == compiled.BuildId, ct);
        IReadOnlyList<JsonElement> staged = ParseStagedArray(record.StagedTerminologyJson);
        staged.Should().ContainSingle();
        staged[0].GetProperty("Entries").EnumerateArray().Select(e => e.GetProperty("Code").GetString()).Should().BeEquivalentTo("F", "M");

        await promotion.PromoteBuildAsync(
            caller,
            compiled.BuildId,
            new BlueprintPromotionRequest(tenant, BlueprintPromotionMode.CreateDraft, "Promote ODM with codelist"),
            "designer-term-1",
            "sig-odm-1",
            ct);

        commands.SentCommands.Select(c => c.GetType().Name)
            .Should().ContainInOrder(nameof(RegisterCodeSystem), nameof(ImportCodeSystemVersion), nameof(ImportProtocolDraft));
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-SEM-1")]
    public async Task CompileProtocol_WhenInlineCodelistHasConflictingDuplicateCode_FailsClosedWith409()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var (compiler, _, _, _, db) = CreateSut();
        await using var _ = db;

        ClinicalTenantId tenant = ClinicalTenantId.New();
        ClinicalStudyId study = ClinicalStudyId.New();

        Func<Task> act = () => compiler.CompileProtocolAsync(
            DesignerCaller(tenant),
            new BlueprintCompilationRequest(tenant, study, "v1.0", UsdmWithIntraProtocolConflictingCodelist, [], [], "Compile intra-protocol conflict", "usdm_json"),
            ct);

        BlueprintCompilationException ex = (await act.Should().ThrowAsync<BlueprintCompilationException>()).Which;
        ex.StatusCode.Should().Be(StatusCodes.Status409Conflict);
        ex.ErrorCode.Should().Be("BLUEPRINT.TERMINOLOGY_CONFLICT");
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-SEM-1")]
    public async Task CompileProtocol_WhenPreRegisteredTerminologyConflictsWithInlineEntries_FailsClosedWith409()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var registry = new InMemoryConceptRegistry();
        var (compiler, _, _, _, db) = CreateSut(registry: registry);
        await using var _ = db;

        ClinicalTenantId tenant = ClinicalTenantId.New();
        ClinicalStudyId study = ClinicalStudyId.New();
        TenantId kernelTenant = TenantId.FromGuid(tenant.Value);
        CodeSystemId existingSystemId = CodeSystemId.New();
        CodeSystemVersionId existingVersionId = CodeSystemVersionId.New();

        // Pre-register sdtmct 2024-09-27 with a conflicting display for code "F" in C66731.
        registry.SeedVersion(
            kernelTenant,
            new CodeSystemView(existingSystemId, KnownCodeSystems.SdtmCt, "CDISC SDTM CT", "CDISC", LicenseClass.Open),
            new CodeSystemVersionView(existingVersionId, existingSystemId, KnownCodeSystems.SdtmCt, "2024-09-27", new DateOnly(2024, 9, 27), LicenseClass.Open, "sha256:preexisting", 2),
            [
                new CodeSystemEntryView(existingVersionId, "F", "Female (Authoritative)", "C66731", "F", null, []),
                new CodeSystemEntryView(existingVersionId, "M", "Male", "C66731", "M", null, []),
            ]);

        Func<Task> act = () => compiler.CompileProtocolAsync(
            DesignerCaller(tenant),
            new BlueprintCompilationRequest(tenant, study, "v1.0", UsdmWithSexCodelistV1, [], [], "Compile conflicting CT", "usdm_json"),
            ct);

        BlueprintCompilationException ex = (await act.Should().ThrowAsync<BlueprintCompilationException>()).Which;
        ex.StatusCode.Should().Be(StatusCodes.Status409Conflict);
        ex.ErrorCode.Should().Be("BLUEPRINT.TERMINOLOGY_CONFLICT");
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-SEM-1")]
    public async Task PromoteBuild_WhenKernelHasConflictingVersionAtSameSystemAndLabel_FailsClosedWith409()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var registry = new InMemoryConceptRegistry();
        var commands = new RecordingKernelCommandSender { RejectImportWithAlreadyExists = true };
        var (compiler, promotion, _, _, db) = CreateSut(registry: registry, commands: commands);
        await using var _ = db;

        ClinicalTenantId tenant = ClinicalTenantId.New();
        ClinicalStudyId study = ClinicalStudyId.New();
        GxPCallerContext caller = DesignerCaller(tenant);

        BlueprintCompilationArtifact compiled = await compiler.CompileProtocolAsync(
            caller,
            new BlueprintCompilationRequest(tenant, study, "v1.0", UsdmWithSponsorCodelistV1, [], [], "Compile before conflict", "usdm_json"),
            ct);

        BlueprintCompilationArtifactRecord record = await db.CompilationArtifacts.SingleAsync(x => x.BuildId == compiled.BuildId, ct);
        JsonElement staged = ParseStagedArray(record.StagedTerminologyJson).Single();

        Guid codeSystemId = staged.GetProperty("CodeSystemId").GetGuid();
        string systemUri = staged.GetProperty("SystemUri").GetString()!;
        string systemName = staged.GetProperty("SystemName").GetString()!;
        string publisher = staged.GetProperty("Publisher").GetString()!;
        string versionLabel = staged.GetProperty("VersionLabel").GetString()!;
        DateOnly releasedOn = DateOnly.Parse(staged.GetProperty("ReleasedOn").GetString()!, CultureInfo.InvariantCulture);
        int entryCount = staged.GetProperty("Entries").GetArrayLength();

        // Simulate another actor registering a conflicting package at the same (SystemUri, VersionLabel) between compile and promote.
        TenantId kernelTenant = TenantId.FromGuid(tenant.Value);
        registry.SeedVersion(
            kernelTenant,
            new CodeSystemView(CodeSystemId.FromGuid(codeSystemId), systemUri, systemName, publisher, LicenseClass.Licensed),
            new CodeSystemVersionView(
                CodeSystemVersionId.New(),
                CodeSystemId.FromGuid(codeSystemId),
                systemUri,
                versionLabel,
                releasedOn,
                LicenseClass.Licensed,
                "sha256:conflicting-different-package",
                entryCount),
            []);

        Func<Task> act = () => promotion.PromoteBuildAsync(
            caller,
            compiled.BuildId,
            new BlueprintPromotionRequest(tenant, BlueprintPromotionMode.CreateDraft, "Promote hitting conflict"),
            "designer-term-1",
            "sig-conflict-1",
            ct);

        BlueprintPromotionException ex = (await act.Should().ThrowAsync<BlueprintPromotionException>()).Which;
        ex.StatusCode.Should().Be(StatusCodes.Status409Conflict);
        ex.ErrorCode.Should().Be("BLUEPRINT.TERMINOLOGY_CONFLICT");
        commands.SentCommands.OfType<ImportProtocolDraft>().Should().BeEmpty("protocol draft must not be created when terminology registration fails");
    }

    [Theory]
    [InlineData("sdtmct", "2024-09-27")]
    [InlineData("http://www.cdisc.org", "2024-09-27")]
    [InlineData("CDISC", "2024-09-27")]
    [InlineData("NCI", "2024-09-27")]
    [InlineData(KnownCodeSystems.NciThesaurus, "24.09e")]
    [InlineData(KnownCodeSystems.Loinc, "2.77")]
    [InlineData(KnownCodeSystems.Ucum, "2.1")]
    [InlineData(KnownCodeSystems.SnomedCt, "2024-09-01")]
    [InlineData(KnownCodeSystems.RxNorm, "2024-09-03")]
    [InlineData(KnownCodeSystems.Icd10, "2024")]
    [InlineData(KnownCodeSystems.Icd11, "2024-01")]
    [InlineData(KnownCodeSystems.MedDra, "27.0")]
    [InlineData(KnownCodeSystems.WhoDrug, "2024-03")]
    [InlineData("sdtmct", null)]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-SEM-1")]
    public async Task CompileProtocol_WhenStandardTerminologyMissingOrUnregistered_FailsClosedWithoutStaging(
        string codeSystem,
        string? codeSystemVersion)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var (compiler, _, commands, _, db) = CreateSut();
        await using var _ = db;

        ClinicalTenantId tenant = ClinicalTenantId.New();
        ClinicalStudyId study = ClinicalStudyId.New();
        string payload = BuildUsdmWithCodeSystem(codeSystem, codeSystemVersion);

        Func<Task> act = () => compiler.CompileProtocolAsync(
            DesignerCaller(tenant),
            new BlueprintCompilationRequest(tenant, study, "v1.0", payload, [], [], "Compile unregistered standard CT", "usdm_json"),
            ct);

        BlueprintCompilationException ex = (await act.Should().ThrowAsync<BlueprintCompilationException>()).Which;
        ex.StatusCode.Should().Be(StatusCodes.Status422UnprocessableEntity);
        ex.ErrorCode.Should().Be("BLUEPRINT.TERMINOLOGY_UNREGISTERED");
        ex.Message.Should().Contain(codeSystem);
        if (codeSystemVersion is not null)
        {
            ex.Message.Should().Contain(codeSystemVersion);
        }

        (await db.ProtocolBuilds.CountAsync(ct)).Should().Be(0, "no build may be persisted when standard terminology fails closed");
        (await db.CompilationArtifacts.CountAsync(ct)).Should().Be(0, "no staged terminology may be persisted when standard terminology fails closed");
        commands.SentCommands.Should().BeEmpty();
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-SEM-1")]
    public async Task CompileProtocol_WhenCdiscAliasRegisteredInCore_BindsToRealVersionWithoutStaging()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var registry = new InMemoryConceptRegistry();
        var (compiler, promotion, commands, _, db) = CreateSut(registry: registry);
        await using var _ = db;

        ClinicalTenantId tenant = ClinicalTenantId.New();
        ClinicalStudyId study = ClinicalStudyId.New();
        TenantId kernelTenant = TenantId.FromGuid(tenant.Value);
        CodeSystemId existingSystemId = CodeSystemId.New();
        CodeSystemVersionId existingVersionId = CodeSystemVersionId.New();

        registry.SeedVersion(
            kernelTenant,
            new CodeSystemView(existingSystemId, KnownCodeSystems.SdtmCt, "CDISC SDTM CT", "CDISC", LicenseClass.Open),
            new CodeSystemVersionView(existingVersionId, existingSystemId, KnownCodeSystems.SdtmCt, "2024-09-27", new DateOnly(2024, 9, 27), LicenseClass.Open, "sha256:preexisting-cdisc", 2),
            [
                new CodeSystemEntryView(existingVersionId, "F", "Female", "C66731", "F", null, []),
                new CodeSystemEntryView(existingVersionId, "M", "Male", "C66731", "M", null, []),
            ]);

        string payload = BuildUsdmWithCodeSystem("http://www.cdisc.org", "2024-09-27");
        BlueprintCompilationArtifact compiled = await compiler.CompileProtocolAsync(
            DesignerCaller(tenant),
            new BlueprintCompilationRequest(tenant, study, "v1.0", payload, [], [], "Compile reusing CDISC alias", "usdm_json"),
            ct);

        BlueprintCompilationArtifactRecord record = await db.CompilationArtifacts.SingleAsync(x => x.BuildId == compiled.BuildId, ct);
        ParseStagedArray(record.StagedTerminologyJson).Should().BeEmpty();
        record.CanonicalUsdmJson.Should().Contain(existingVersionId.Value.ToString("D"));

        await promotion.PromoteBuildAsync(
            DesignerCaller(tenant),
            compiled.BuildId,
            new BlueprintPromotionRequest(tenant, BlueprintPromotionMode.CreateDraft, "Promote reusing CDISC alias"),
            "designer-term-1",
            "sig-cdisc-alias-1",
            ct);

        commands.SentCommands.OfType<RegisterCodeSystem>().Should().BeEmpty();
        commands.SentCommands.OfType<ImportCodeSystemVersion>().Should().BeEmpty();
    }

    [Theory]
    [InlineData("display")]
    [InlineData("synonym")]
    [InlineData("sha256")]
    [InlineData("version_label")]
    [InlineData("version_id")]
    [InlineData("licence")]
    [InlineData("licence_licensed")]
    [InlineData("released_on")]
    [InlineData("system_uri")]
    [InlineData("system_name")]
    [InlineData("publisher")]
    [InlineData("package_format")]
    [InlineData("package_file_name")]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-SEM-1")]
    public async Task PromoteBuild_WhenStagedTerminologyTampered_RejectsWith422AndDispatchesZeroCommands(string tamperMode)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var (compiler, promotion, commands, _, db) = CreateSut();
        await using var _ = db;

        ClinicalTenantId tenant = ClinicalTenantId.New();
        ClinicalStudyId study = ClinicalStudyId.New();
        GxPCallerContext caller = DesignerCaller(tenant);

        BlueprintCompilationArtifact compiled = await compiler.CompileProtocolAsync(
            caller,
            new BlueprintCompilationRequest(tenant, study, "v1.0", UsdmWithSponsorCodelistV1, [], [], "Compile before tamper", "usdm_json"),
            ct);

        BlueprintCompilationArtifactRecord record = await db.CompilationArtifacts.SingleAsync(x => x.BuildId == compiled.BuildId, ct);
        JsonArray stagedArray = JsonNode.Parse(record.StagedTerminologyJson)!.AsArray();
        JsonObject descriptor = stagedArray[0]!.AsObject();

        ApplyTamper(descriptor, tamperMode);

        db.Entry(record).Property(r => r.StagedTerminologyJson).CurrentValue = stagedArray.ToJsonString();
        await db.SaveChangesAsync(ct);

        Func<Task> act = () => promotion.PromoteBuildAsync(
            caller,
            compiled.BuildId,
            new BlueprintPromotionRequest(tenant, BlueprintPromotionMode.CreateDraft, "Promote tampered staged terminology"),
            "designer-term-1",
            "sig-tamper-1",
            ct);

        BlueprintPromotionException ex = (await act.Should().ThrowAsync<BlueprintPromotionException>()).Which;
        ex.StatusCode.Should().Be(StatusCodes.Status422UnprocessableEntity);
        ex.ErrorCode.Should().Be("BLUEPRINT.ARTIFACT_INTEGRITY_MISMATCH");
        commands.SentCommands.Should().BeEmpty("tampered staged terminology must be rejected before any Core Kernel command is dispatched");
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-SEM-1")]
    public async Task PromoteBuild_WhenStagedTerminologySha256IsNullAndReleasedOnEdited_RejectsWith422AndDispatchesZeroCommands()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var (compiler, promotion, commands, _, db) = CreateSut();
        await using var _ = db;

        ClinicalTenantId tenant = ClinicalTenantId.New();
        ClinicalStudyId study = ClinicalStudyId.New();
        GxPCallerContext caller = DesignerCaller(tenant);

        BlueprintCompilationArtifact compiled = await compiler.CompileProtocolAsync(
            caller,
            new BlueprintCompilationRequest(tenant, study, "v1.0", UsdmWithSponsorCodelistV1, [], [], "Compile before null-checksum tamper", "usdm_json"),
            ct);

        BlueprintProtocolBuild build = await db.ProtocolBuilds.SingleAsync(x => x.Id == compiled.BuildId, ct);
        db.Entry(build).Property(b => b.StagedTerminologySha256).CurrentValue = null;

        BlueprintCompilationArtifactRecord record = await db.CompilationArtifacts.SingleAsync(x => x.BuildId == compiled.BuildId, ct);
        JsonArray stagedArray = JsonNode.Parse(record.StagedTerminologyJson)!.AsArray();
        ApplyTamper(stagedArray[0]!.AsObject(), "released_on");
        db.Entry(record).Property(r => r.StagedTerminologyJson).CurrentValue = stagedArray.ToJsonString();
        await db.SaveChangesAsync(ct);

        Func<Task> act = () => promotion.PromoteBuildAsync(
            caller,
            compiled.BuildId,
            new BlueprintPromotionRequest(tenant, BlueprintPromotionMode.CreateDraft, "Promote build with null checksum and edited ReleasedOn"),
            "designer-term-1",
            "sig-tamper-null-checksum-1",
            ct);

        BlueprintPromotionException ex = (await act.Should().ThrowAsync<BlueprintPromotionException>()).Which;
        ex.StatusCode.Should().Be(StatusCodes.Status422UnprocessableEntity);
        ex.ErrorCode.Should().Be("BLUEPRINT.ARTIFACT_INTEGRITY_MISMATCH");
        commands.SentCommands.Should().BeEmpty();
    }

    [Theory]
    [InlineData("synonym")]
    [InlineData("licence_licensed")]
    [InlineData("released_on_future")]
    [InlineData("system_uri")]
    [InlineData("system_name")]
    [InlineData("publisher")]
    [InlineData("package_format")]
    [InlineData("package_file_name")]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-SEM-1")]
    public async Task VerifyStagedDescriptors_WhenDescriptorTampered_RejectsWith422(string tamperMode)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var (compiler, _, _, _, db) = CreateSut();
        await using var _ = db;

        ClinicalTenantId tenant = ClinicalTenantId.New();
        ClinicalStudyId study = ClinicalStudyId.New();
        GxPCallerContext caller = DesignerCaller(tenant);

        BlueprintCompilationArtifact compiled = await compiler.CompileProtocolAsync(
            caller,
            new BlueprintCompilationRequest(tenant, study, "v1.0", UsdmWithSponsorCodelistV1, [], [], "Compile before descriptor verification", "usdm_json"),
            ct);

        BlueprintProtocolBuild build = await db.ProtocolBuilds.SingleAsync(x => x.Id == compiled.BuildId, ct);
        BlueprintCompilationArtifactRecord record = await db.CompilationArtifacts.SingleAsync(x => x.BuildId == compiled.BuildId, ct);
        JsonArray stagedArray = JsonNode.Parse(record.StagedTerminologyJson)!.AsArray();
        ApplyTamper(stagedArray[0]!.AsObject(), tamperMode);

        IReadOnlyList<BlueprintStagedCodeSystemVersionDescriptor> descriptors =
            BlueprintPromotionTerminologyRegistrar.DeserializeStagedTerminology(stagedArray.ToJsonString());

        Action act = () => BlueprintPromotionTerminologyRegistrar.VerifyStagedDescriptors(
            TenantId.FromGuid(tenant.Value),
            descriptors,
            DateOnly.FromDateTime(build.CompiledAtUtc.UtcDateTime));

        BlueprintPromotionException ex = act.Should().Throw<BlueprintPromotionException>().Which;
        ex.StatusCode.Should().Be(StatusCodes.Status422UnprocessableEntity);
        ex.ErrorCode.Should().Be("BLUEPRINT.ARTIFACT_INTEGRITY_MISMATCH");
    }

    private static void ApplyTamper(JsonObject descriptor, string tamperMode)
    {
        switch (tamperMode)
        {
            case "display":
                descriptor["Entries"]!.AsArray()[0]!.AsObject()["Display"] = "Female (Tampered)";
                break;
            case "synonym":
                descriptor["Entries"]!.AsArray()[0]!.AsObject()["Synonyms"] = new JsonArray("TamperedSynonym");
                break;
            case "sha256":
                descriptor["Package"]!.AsObject()["Sha256"] = new string('a', 64);
                break;
            case "version_label":
                descriptor["VersionLabel"] = "SEX-0000000000000000";
                break;
            case "version_id":
                descriptor["CodeSystemVersionId"] = Guid.NewGuid().ToString("D");
                break;
            case "licence":
                descriptor["License"] = "NotARealLicence";
                break;
            case "licence_licensed":
                descriptor["License"] = "Licensed";
                break;
            case "released_on":
                descriptor["ReleasedOn"] = "2020-01-01";
                break;
            case "released_on_future":
                descriptor["ReleasedOn"] = "2099-01-01";
                break;
            case "system_uri":
                descriptor["SystemUri"] = "urn:cadence:terminology:tampered";
                break;
            case "system_name":
                descriptor["SystemName"] = "Tampered System Name";
                break;
            case "publisher":
                descriptor["Publisher"] = "Tampered Publisher";
                break;
            case "package_format":
                descriptor["Package"]!.AsObject()["Format"] = "application/json";
                break;
            case "package_file_name":
                descriptor["Package"]!.AsObject()["FileName"] = "tampered.json";
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(tamperMode));
        }
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-SEM-1")]
    public async Task CompileProtocol_WhenCodelistAbsentFromRegisteredCdiscVersion_WithAndWithoutEntries_FailsClosedWith422AndStagesNothing()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var registry = new InMemoryConceptRegistry();
        var (compiler, _, commands, _, db) = CreateSut(registry: registry);
        await using var _ = db;

        ClinicalTenantId tenant = ClinicalTenantId.New();
        ClinicalStudyId study = ClinicalStudyId.New();
        TenantId kernelTenant = TenantId.FromGuid(tenant.Value);
        CodeSystemId existingSystemId = CodeSystemId.New();
        CodeSystemVersionId existingVersionId = CodeSystemVersionId.New();

        // Register SDTM CT 2024-09-27 with codes F/M under OTHER and Y/N under NY, but WITHOUT codelist SEX.
        registry.SeedVersion(
            kernelTenant,
            new CodeSystemView(existingSystemId, KnownCodeSystems.SdtmCt, "CDISC SDTM CT", "CDISC", LicenseClass.Open),
            new CodeSystemVersionView(existingVersionId, existingSystemId, KnownCodeSystems.SdtmCt, "2024-09-27", new DateOnly(2024, 9, 27), LicenseClass.Open, "sha256:preexisting-cdisc", 4),
            [
                new CodeSystemEntryView(existingVersionId, "F", "Female", "OTHER", "F", null, []),
                new CodeSystemEntryView(existingVersionId, "M", "Male", "OTHER", "M", null, []),
                new CodeSystemEntryView(existingVersionId, "Y", "Yes", "NY", "Y", null, []),
                new CodeSystemEntryView(existingVersionId, "N", "No", "NY", "N", null, []),
            ]);

        // 1. With entries supplied (even though F/M exist in OTHER): must fail closed with 422, never bind unrestricted.
        Func<Task> act = () => compiler.CompileProtocolAsync(
            DesignerCaller(tenant),
            new BlueprintCompilationRequest(tenant, study, "v1.0", UsdmWithSexCodelistV1, [], [], "Compile missing codelist with entries", "usdm_json"),
            ct);

        BlueprintCompilationException ex = (await act.Should().ThrowAsync<BlueprintCompilationException>()).Which;
        ex.StatusCode.Should().Be(StatusCodes.Status422UnprocessableEntity);
        ex.ErrorCode.Should().Be("BLUEPRINT.TERMINOLOGY_UNREGISTERED");
        ex.Message.Should().Contain("C66731").And.Contain("2024-09-27");
        (await db.ProtocolBuilds.CountAsync(ct)).Should().Be(0);
        (await db.CompilationArtifacts.CountAsync(ct)).Should().Be(0);
        commands.SentCommands.Should().BeEmpty();

        // 2. Without entries supplied: must also fail closed with 422, never bind unrestricted.
        var session = new BlueprintTerminologyResolutionSession(kernelTenant, registry, new DateOnly(2026, 12, 20));
        ProtocolTerminologyResolution noEntriesResolution = await session.ResolveAsync(
            new ProtocolTerminologyCandidate("src-sex", "SEX", "Sex", "sdtmct", "CDISC SDTM CT", "2024-09-27", []),
            ct);
        noEntriesResolution.Binding.Should().BeNull();
        session.HasUnregisteredStandardTerminology.Should().BeTrue();
        session.UnregisteredMessages.Should().ContainSingle(m => m.Contains("SEX", StringComparison.Ordinal) && m.Contains("2024-09-27", StringComparison.Ordinal));
        session.GetOrderedStagedVersions().Should().BeEmpty();
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-SEM-1")]
    public async Task CompileProtocol_WhenCodelistAbsentFromRegisteredNonStandardSystemAndNoEntries_FailsClosedWith422AndStagesNothing()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var registry = new InMemoryConceptRegistry();
        var (compiler, _, commands, _, db) = CreateSut(registry: registry);
        await using var _ = db;

        ClinicalTenantId tenant = ClinicalTenantId.New();
        ClinicalStudyId study = ClinicalStudyId.New();
        TenantId kernelTenant = TenantId.FromGuid(tenant.Value);
        const string sponsorSystemUri = "https://sponsor.example.org/terminology/custom";
        CodeSystemId existingSystemId = CodeSystemId.New();
        CodeSystemVersionId existingVersionId = CodeSystemVersionId.New();

        registry.SeedVersion(
            kernelTenant,
            new CodeSystemView(existingSystemId, sponsorSystemUri, "Sponsor Custom Terminology", "Sponsor", LicenseClass.Open),
            new CodeSystemVersionView(existingVersionId, existingSystemId, sponsorSystemUri, "v1", new DateOnly(2026, 1, 15), LicenseClass.Open, "sha256:sponsor-custom", 2),
            [
                new CodeSystemEntryView(existingVersionId, "A", "Alpha", "OTHER", "A", null, []),
                new CodeSystemEntryView(existingVersionId, "B", "Beta", "OTHER", "B", null, []),
            ]);

        string odmXml = """
            <?xml version="1.0" encoding="UTF-8"?>
            <ODM xmlns="http://www.cdisc.org/ns/odm/v1.3" ODMVersion="1.3.2" FileType="Snapshot" FileOID="OID-SPONSOR-MISSING-CL" CreationDateTime="2026-12-01T10:00:00Z">
              <Study OID="S.SP1">
                <GlobalVariables>
                  <StudyName>Sponsor Missing Codelist Study</StudyName>
                  <StudyDescription>Sponsor external codelist without entries</StudyDescription>
                  <ProtocolName>BP-SP-MISSING-001</ProtocolName>
                </GlobalVariables>
                <MetaDataVersion OID="MDV.1" Name="v1.0">
                  <Protocol>
                    <StudyEventRef StudyEventOID="SE.SCR" OrderNumber="1" Mandatory="Yes"/>
                  </Protocol>
                  <StudyEventDef OID="SE.SCR" Name="Screening" Repeating="No" Type="Scheduled">
                    <FormRef FormOID="F.DM" OrderNumber="1" Mandatory="Yes"/>
                  </StudyEventDef>
                  <FormDef OID="F.DM" Name="Demographics" Repeating="No">
                    <ItemGroupRef ItemGroupOID="IG.DM" OrderNumber="1" Mandatory="Yes"/>
                  </FormDef>
                  <ItemGroupDef OID="IG.DM" Name="Demographics Group" Repeating="No">
                    <ItemRef ItemOID="I.CUSTOM" OrderNumber="1" Mandatory="Yes"/>
                  </ItemGroupDef>
                  <ItemDef OID="I.CUSTOM" Name="Custom" DataType="text">
                    <Question><TranslatedText xml:lang="en">Custom Field</TranslatedText></Question>
                    <CodeListRef CodeListOID="MISSING_CL"/>
                  </ItemDef>
                  <CodeList OID="MISSING_CL" Name="Missing Codelist" DataType="text">
                    <ExternalCodeList Dictionary="https://sponsor.example.org/terminology/custom" Version="v1"/>
                  </CodeList>
                </MetaDataVersion>
              </Study>
            </ODM>
            """;

        Func<Task> act = () => compiler.CompileProtocolAsync(
            DesignerCaller(tenant),
            new BlueprintCompilationRequest(tenant, study, "v1.0", odmXml, [], [], "Compile missing sponsor codelist without entries", "odm_xml"),
            ct);

        BlueprintCompilationException ex = (await act.Should().ThrowAsync<BlueprintCompilationException>()).Which;
        ex.StatusCode.Should().Be(StatusCodes.Status422UnprocessableEntity);
        ex.ErrorCode.Should().Be("BLUEPRINT.TERMINOLOGY_UNREGISTERED");
        ex.Message.Should().Contain("MISSING_CL").And.Contain("v1");
        (await db.ProtocolBuilds.CountAsync(ct)).Should().Be(0);
        (await db.CompilationArtifacts.CountAsync(ct)).Should().Be(0);
        commands.SentCommands.Should().BeEmpty();
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-SEM-1")]
    public async Task ResolveSession_CdiscCtWithoutCodelistOrMapping_RefusesWithoutMembershipMatching_WhileDictionariesAllowWholeRelease()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var registry = new InMemoryConceptRegistry();
        TenantId kernelTenant = TenantId.New();
        CodeSystemId sdtmSystemId = CodeSystemId.New();
        CodeSystemVersionId sdtmVersionId = CodeSystemVersionId.New();
        CodeSystemId meddraSystemId = CodeSystemId.New();
        CodeSystemVersionId meddraVersionId = CodeSystemVersionId.New();
        CodeSystemId whodrugSystemId = CodeSystemId.New();
        CodeSystemVersionId whodrugVersionId = CodeSystemVersionId.New();

        registry.SeedVersion(
            kernelTenant,
            new CodeSystemView(sdtmSystemId, KnownCodeSystems.SdtmCt, "CDISC SDTM CT", "CDISC", LicenseClass.Open),
            new CodeSystemVersionView(sdtmVersionId, sdtmSystemId, KnownCodeSystems.SdtmCt, "2024-09-27", new DateOnly(2024, 9, 27), LicenseClass.Open, "sha256:preexisting-sdtm", 4),
            [
                new CodeSystemEntryView(sdtmVersionId, "C16576", "Female", "C66731", "F", null, []),
                new CodeSystemEntryView(sdtmVersionId, "C20197", "Male", "C66731", "M", null, []),
                new CodeSystemEntryView(sdtmVersionId, "C17998", "Unknown", "C66731", "U", null, []),
                new CodeSystemEntryView(sdtmVersionId, "C45908", "Intersex", "C66731", "INTERSEX", null, []),
            ]);
        registry.SeedVersion(
            kernelTenant,
            new CodeSystemView(meddraSystemId, KnownCodeSystems.MedDra, "MedDRA", "ICH", LicenseClass.Licensed),
            new CodeSystemVersionView(meddraVersionId, meddraSystemId, KnownCodeSystems.MedDra, "27.0", new DateOnly(2024, 3, 1), LicenseClass.Licensed, "sha256:meddra-27", 1),
            [
                new CodeSystemEntryView(meddraVersionId, "10019211", "Headache", null, null, null, []),
            ]);
        registry.SeedVersion(
            kernelTenant,
            new CodeSystemView(whodrugSystemId, KnownCodeSystems.WhoDrug, "WHODrug", "UMC", LicenseClass.Licensed),
            new CodeSystemVersionView(whodrugVersionId, whodrugSystemId, KnownCodeSystems.WhoDrug, "2024-03", new DateOnly(2024, 3, 1), LicenseClass.Licensed, "sha256:whodrug-2403", 1),
            [
                new CodeSystemEntryView(whodrugVersionId, "000200", "Paracetamol", null, null, null, []),
            ]);

        var session = new BlueprintTerminologyResolutionSession(kernelTenant, registry, new DateOnly(2026, 12, 21));

        // 1. CDISC CT without codelist and without BC mapping -> refuses (no membership matching!).
        ProtocolTerminologyResolution unmappedWithEntries = await session.ResolveAsync(
            new ProtocolTerminologyCandidate(
                "src-unmapped",
                CodelistCode: null,
                CodelistName: "Unmapped Property",
                CodeSystemUri: "sdtmct",
                CodeSystemName: "CDISC SDTM CT",
                CodeSystemVersion: "2024-09-27",
                Entries: [new CodeSystemEntryData("C16576", "Female"), new CodeSystemEntryData("C20197", "Male")],
                BiomedicalConceptCode: "C999999",
                PropertyCode: "C999999",
                PropertyName: "CUSTOM_UNMAPPED"),
            ct);
        unmappedWithEntries.Binding.Should().BeNull();
        unmappedWithEntries.ErrorMessage.Should().Contain("no pinned CDISC variable-to-codelist mapping");

        // 2. CDISC CT without codelist and without entries -> refuses (no whole-release CDISC CT binding!).
        ProtocolTerminologyResolution cdiscNoCodelist = await session.ResolveAsync(
            new ProtocolTerminologyCandidate("src-cdisc-empty", null, "Whole SDTM", "sdtmct", "CDISC SDTM CT", "2024-09-27", []),
            ct);
        cdiscNoCodelist.Binding.Should().BeNull();
        cdiscNoCodelist.ErrorMessage.Should().Contain("whole-release CDISC CT bindings without a codelist are not permitted");

        // 3. Dictionary terminologies (MedDRA and WHODrug) still bind to the whole release without a codelist.
        var dictSession = new BlueprintTerminologyResolutionSession(kernelTenant, registry, new DateOnly(2026, 12, 21));
        ProtocolTerminologyResolution meddraRes = await dictSession.ResolveAsync(
            new ProtocolTerminologyCandidate("src-meddra", null, "MedDRA", KnownCodeSystems.MedDra, "MedDRA", "27.0", []),
            ct);
        meddraRes.Binding.Should().Be(new TerminologyBinding(meddraVersionId));

        ProtocolTerminologyResolution whodrugRes = await dictSession.ResolveAsync(
            new ProtocolTerminologyCandidate("src-whodrug", null, "WHODrug", KnownCodeSystems.WhoDrug, "WHODrug", "2024-03", []),
            ct);
        whodrugRes.Binding.Should().Be(new TerminologyBinding(whodrugVersionId));
        dictSession.HasErrors.Should().BeFalse();
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-SEM-1")]
    public async Task CompileProtocol_WhenSponsorCodelistVersionIsFutureDateRelativeToClock_FailsClosedWith422()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var (compiler, _, commands, _, db) = CreateSut();
        await using var _ = db;

        ClinicalTenantId tenant = ClinicalTenantId.New();
        ClinicalStudyId study = ClinicalStudyId.New();
        string futureSponsorUsdm = UsdmWithSponsorCodelistV1.Replace("\"codeSystemVersion\": \"v1\"", "\"codeSystemVersion\": \"2099-01-01\"", StringComparison.Ordinal);

        Func<Task> act = () => compiler.CompileProtocolAsync(
            DesignerCaller(tenant),
            new BlueprintCompilationRequest(tenant, study, "v1.0", futureSponsorUsdm, [], [], "Compile future-dated sponsor codelist", "usdm_json"),
            ct);

        BlueprintCompilationException ex = (await act.Should().ThrowAsync<BlueprintCompilationException>()).Which;
        ex.StatusCode.Should().Be(StatusCodes.Status422UnprocessableEntity);
        ex.ErrorCode.Should().Be("BLUEPRINT.TERMINOLOGY_INVALID");
        ex.Message.Should().Contain("2099-01-01").And.Contain("future date");
        (await db.ProtocolBuilds.CountAsync(ct)).Should().Be(0);
        (await db.CompilationArtifacts.CountAsync(ct)).Should().Be(0);
        commands.SentCommands.Should().BeEmpty();
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-SEM-1")]
    public async Task CompileProtocol_UnmodifiedCdiscUsdm4Full1Fixture_ResolvesDmSexToC66731SubsetAndRecordsImportNote()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var registry = new InMemoryConceptRegistry();
        var (compiler, _, _, _, db) = CreateSut(registry: registry);
        await using var _ = db;

        ClinicalTenantId tenant = ClinicalTenantId.New();
        ClinicalStudyId study = ClinicalStudyId.New();
        TenantId kernelTenant = TenantId.FromGuid(tenant.Value);
        CodeSystemId systemId = CodeSystemId.New();
        CodeSystemVersionId versionId = CodeSystemVersionId.New();

        registry.SeedVersion(
            kernelTenant,
            new CodeSystemView(systemId, KnownCodeSystems.SdtmCt, "CDISC SDTM CT", "CDISC", LicenseClass.Open),
            new CodeSystemVersionView(versionId, systemId, KnownCodeSystems.SdtmCt, "2024-09-27", new DateOnly(2024, 9, 27), LicenseClass.Open, "sha256:sdtm-2024-09-27", 4),
            [
                new CodeSystemEntryView(versionId, "C16576", "Female", "C66731", "F", null, []),
                new CodeSystemEntryView(versionId, "C17998", "Unknown", "C66731", "U", null, []),
                new CodeSystemEntryView(versionId, "C20197", "Male", "C66731", "M", null, []),
                new CodeSystemEntryView(versionId, "C45908", "Intersex", "C66731", "INTERSEX", null, []),
            ]);

        string fixturePath = System.IO.Path.GetFullPath(
            System.IO.Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "..", "tests", "fixtures", "usdm", "cdisc_usdm4_full_1.json"));
        string rawFixtureJson = await System.IO.File.ReadAllTextAsync(fixturePath, ct);

        BlueprintCompilationArtifact compiled = await compiler.CompileProtocolAsync(
            DesignerCaller(tenant),
            new BlueprintCompilationRequest(tenant, study, "v1.0", rawFixtureJson, [], [], "Compile unmodified CDISC USDM4 fixture", "usdm_json", "cdisc_usdm4_full_1.json"),
            ct);

        compiled.ImportNotes.Should().Contain(n =>
            n.Contains("Activity_1.BiomedicalConcept_2", StringComparison.Ordinal)
            && n.Contains("DM.SEX -> C66731", StringComparison.Ordinal)
            && n.Contains("CDISC SDTMIG v3.4 / CDASHIG v2.3", StringComparison.Ordinal));

        BlueprintCompilationArtifactRecord record = await db.CompilationArtifacts.SingleAsync(x => x.BuildId == compiled.BuildId, ct);
        ParseStagedArray(record.StagedTerminologyJson).Should().BeEmpty();
        ProtocolDesign design = ProtocolDesignDocument.Read(record.CanonicalUsdmJson).Design!;
        CollectionItem sexItem = design.CollectionSpecs.SelectMany(s => s.Items).Single(i => i.Id == "Activity_1.BiomedicalConcept_2");
        sexItem.Terminology.Should().Be(new TerminologyBinding(versionId, "C66731", ["C16576", "C20197"]));
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-SEM-1")]
    public async Task CompileProtocol_WhenSponsorExtendsRegisteredCdiscCodelist_FailsClosedWith409AndGuidance()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var registry = new InMemoryConceptRegistry();
        var (compiler, _, _, _, db) = CreateSut(registry: registry);
        await using var _ = db;

        ClinicalTenantId tenant = ClinicalTenantId.New();
        ClinicalStudyId study = ClinicalStudyId.New();
        TenantId kernelTenant = TenantId.FromGuid(tenant.Value);
        CodeSystemId systemId = CodeSystemId.New();
        CodeSystemVersionId versionId = CodeSystemVersionId.New();

        // Register SDTM CT C66731 with only F; protocol supplies F and M (simulating sponsor extension).
        registry.SeedVersion(
            kernelTenant,
            new CodeSystemView(systemId, KnownCodeSystems.SdtmCt, "CDISC SDTM CT", "CDISC", LicenseClass.Open),
            new CodeSystemVersionView(versionId, systemId, KnownCodeSystems.SdtmCt, "2024-09-27", new DateOnly(2024, 9, 27), LicenseClass.Open, "sha256:preexisting-ext", 1),
            [
                new CodeSystemEntryView(versionId, "F", "Female", "C66731", "F", null, []),
            ]);

        Func<Task> act = () => compiler.CompileProtocolAsync(
            DesignerCaller(tenant),
            new BlueprintCompilationRequest(tenant, study, "v1.0", UsdmWithSexCodelistV1, [], [], "Compile sponsor-extended CT", "usdm_json"),
            ct);

        BlueprintCompilationException ex = (await act.Should().ThrowAsync<BlueprintCompilationException>()).Which;
        ex.StatusCode.Should().Be(StatusCodes.Status409Conflict);
        ex.ErrorCode.Should().Be("BLUEPRINT.TERMINOLOGY_CONFLICT");
        ex.Message.Should().Contain("sponsor-extended").And.Contain("sponsor-local");
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-SEM-1")]
    public async Task ResolveSession_WhenSponsorCodelistsDifferOnlyInSynonyms_ProducesDistinctVersionIds_AndIgnoresSynonymOrder()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        TenantId kernelTenant = TenantId.New();

        var sessionA = new BlueprintTerminologyResolutionSession(kernelTenant, conceptRegistry: null, new DateOnly(2026, 12, 20));
        var sessionB = new BlueprintTerminologyResolutionSession(kernelTenant, conceptRegistry: null, new DateOnly(2026, 12, 20));
        var sessionReordered = new BlueprintTerminologyResolutionSession(kernelTenant, conceptRegistry: null, new DateOnly(2026, 12, 20));

        ProtocolTerminologyResolution resA = await sessionA.ResolveAsync(
            new ProtocolTerminologyCandidate("src-1", "SEX", "Sex", "https://sponsor.example.org/cl", "Sponsor", "v1",
                [new CodeSystemEntryData("F", "Female", Synonyms: ["Woman", "F"])]),
            ct);
        ProtocolTerminologyResolution resB = await sessionB.ResolveAsync(
            new ProtocolTerminologyCandidate("src-1", "SEX", "Sex", "https://sponsor.example.org/cl", "Sponsor", "v1",
                [new CodeSystemEntryData("F", "Female", Synonyms: ["Female Person", "F"])]),
            ct);
        ProtocolTerminologyResolution resReordered = await sessionReordered.ResolveAsync(
            new ProtocolTerminologyCandidate("src-1", "SEX", "Sex", "https://sponsor.example.org/cl", "Sponsor", "v1",
                [new CodeSystemEntryData("F", "Female", Synonyms: ["F", "Woman"])]),
            ct);

        resA.Binding!.CodeSystemVersionId.Should().NotBe(resB.Binding!.CodeSystemVersionId, "synonym differences must produce distinct content-addressed version IDs");
        resA.Binding.CodeSystemVersionId.Should().Be(resReordered.Binding!.CodeSystemVersionId, "sorted synonym serialization must be order-independent");
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-SEM-1")]
    public async Task PromoteBuild_WhenConceptRegistryUnavailableAndTerminologyStaged_FailsFastWith503()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var (compiler, promotion, commands, _, db) = CreateSut(omitPromotionConceptRegistry: true);
        await using var _ = db;

        ClinicalTenantId tenant = ClinicalTenantId.New();
        ClinicalStudyId study = ClinicalStudyId.New();
        GxPCallerContext caller = DesignerCaller(tenant);

        BlueprintCompilationArtifact compiled = await compiler.CompileProtocolAsync(
            caller,
            new BlueprintCompilationRequest(tenant, study, "v1.0", UsdmWithSponsorCodelistV1, [], [], "Compile before 503 promote", "usdm_json"),
            ct);

        Func<Task> act = () => promotion.PromoteBuildAsync(
            caller,
            compiled.BuildId,
            new BlueprintPromotionRequest(tenant, BlueprintPromotionMode.CreateDraft, "Promote without IConceptRegistry"),
            "designer-term-1",
            "sig-503-1",
            ct);

        BlueprintPromotionException ex = (await act.Should().ThrowAsync<BlueprintPromotionException>()).Which;
        ex.StatusCode.Should().Be(StatusCodes.Status503ServiceUnavailable);
        ex.ErrorCode.Should().Be("BLUEPRINT.TERMINOLOGY_UNAVAILABLE");
        commands.SentCommands.Should().BeEmpty();
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-SEM-1")]
    public async Task ResolveSession_SponsorLocalUsdmCodelist_PrefersPropertyConceptCodeThenNameThenSourceKey_PreservingPreMergeCompatibility()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        TenantId kernelTenant = TenantId.New();
        DateOnly compileDate = new(2026, 12, 21);
        CodeSystemEntryData[] entries =
        [
            new("F", "Female"),
            new("M", "Male"),
        ];

        // 1. Pre-#6728 style candidate (explicit CodelistCode = property concept code "C28421")
        //    vs post-#6728 USDM candidate (CodelistCode = null, PropertyCode = "C28421", PropertyName = "SEX").
        var preMergeSession = new BlueprintTerminologyResolutionSession(kernelTenant, conceptRegistry: null, compileDate);
        ProtocolTerminologyResolution preMerge = await preMergeSession.ResolveAsync(
            new ProtocolTerminologyCandidate(
                "usdm:BC_SEX:P_SEX",
                CodelistCode: "C28421",
                CodelistName: "Sex",
                CodeSystemUri: "https://sponsor.example.org/codelists/study-sex",
                CodeSystemName: "Sponsor",
                CodeSystemVersion: "v1",
                Entries: entries),
            ct);

        var conceptCodeFirstSession = new BlueprintTerminologyResolutionSession(kernelTenant, conceptRegistry: null, compileDate);
        ProtocolTerminologyResolution withPropertyCode = await conceptCodeFirstSession.ResolveAsync(
            new ProtocolTerminologyCandidate(
                "usdm:BC_SEX:P_SEX",
                CodelistCode: null,
                CodelistName: "Sex",
                CodeSystemUri: "https://sponsor.example.org/codelists/study-sex",
                CodeSystemName: "Sponsor",
                CodeSystemVersion: "v1",
                Entries: entries,
                BiomedicalConceptCode: "C28421",
                PropertyCode: "C28421",
                PropertyName: "SEX"),
            ct);

        withPropertyCode.Binding.Should().Be(preMerge.Binding,
            "sponsor-local USDM codelist must prefer PropertyCode before PropertyName to stay compatible with pre-#6728 promoted protocols");
        withPropertyCode.Binding!.Codelist.Should().Be("C28421");
        conceptCodeFirstSession.GetOrderedStagedVersions().Should().ContainSingle()
            .Which.VersionLabel.Should().StartWith("C28421-");

        // 2. Fallback to PropertyName when PropertyCode is absent.
        var nameFallbackSession = new BlueprintTerminologyResolutionSession(kernelTenant, conceptRegistry: null, compileDate);
        ProtocolTerminologyResolution withPropertyNameOnly = await nameFallbackSession.ResolveAsync(
            new ProtocolTerminologyCandidate(
                "usdm:BC_SEX:P_SEX",
                CodelistCode: null,
                CodelistName: "Sex",
                CodeSystemUri: "https://sponsor.example.org/codelists/study-sex",
                CodeSystemName: "Sponsor",
                CodeSystemVersion: "v1",
                Entries: entries,
                BiomedicalConceptCode: "C28421",
                PropertyCode: null,
                PropertyName: "SEX"),
            ct);

        withPropertyNameOnly.Binding!.Codelist.Should().Be("SEX");
        nameFallbackSession.GetOrderedStagedVersions().Should().ContainSingle()
            .Which.VersionLabel.Should().StartWith("SEX-");

        // 3. Fallback to SourceKey when both PropertyCode and PropertyName are absent.
        var sourceKeyFallbackSession = new BlueprintTerminologyResolutionSession(kernelTenant, conceptRegistry: null, compileDate);
        ProtocolTerminologyResolution withSourceKeyOnly = await sourceKeyFallbackSession.ResolveAsync(
            new ProtocolTerminologyCandidate(
                "usdm:BC_SEX:P_SEX",
                CodelistCode: null,
                CodelistName: "Sex",
                CodeSystemUri: "https://sponsor.example.org/codelists/study-sex",
                CodeSystemName: "Sponsor",
                CodeSystemVersion: "v1",
                Entries: entries,
                BiomedicalConceptCode: null,
                PropertyCode: null,
                PropertyName: null),
            ct);

        withSourceKeyOnly.Binding!.Codelist.Should().Be("usdm:BC_SEX:P_SEX");
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-SEM-1")]
    public async Task CdiscBiomedicalConceptCodelistMap_AllMappedCodelistsMatchSdtmigV34_AndFallbackResolvesUnmappedPropertyCodeByName()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;

        // 1. Verify every mapped SdtmVariable -> CodelistCode against the repo's SDTMIG_v3.4.json.
        string sdtmigPath = System.IO.Path.GetFullPath(
            System.IO.Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "..", "docs", "CDISC", "Library", "Data_Tabulation", "SDTMIG_v3.4.json"));
        string sdtmigJson = (await System.IO.File.ReadAllTextAsync(sdtmigPath, ct)).Replace(": NaN", ": null", StringComparison.Ordinal);
        using var doc = JsonDocument.Parse(sdtmigJson);

        var sdtmigCodelistsByVariable = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (JsonElement variable in doc.RootElement.GetProperty("Variables").EnumerateArray())
        {
            string? dataset = variable.GetProperty("Dataset Name").GetString();
            string? name = variable.GetProperty("Variable Name").GetString();
            string? codelistCodes = variable.GetProperty("CDISC CT Codelist Code(s)").GetString();
            if (!string.IsNullOrWhiteSpace(dataset) && !string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(codelistCodes))
            {
                sdtmigCodelistsByVariable[$"{dataset}.{name}"] = codelistCodes;
            }
        }

        IReadOnlyList<PinnedCdiscCodelistMapping> allMappings = [.. CdiscBiomedicalConceptCodelistMap.ConceptCodeMappings.Values
            .Concat(CdiscBiomedicalConceptCodelistMap.SdtmVariableMappings.Values)
            .Distinct()];
        allMappings.Should().NotBeEmpty();

        foreach (PinnedCdiscCodelistMapping mapping in allMappings)
        {
            sdtmigCodelistsByVariable.Should().ContainKey(mapping.SdtmVariable,
                $"mapped SDTM variable '{mapping.SdtmVariable}' must exist in SDTMIG_v3.4.json");
            string[] codesInSdtmig = sdtmigCodelistsByVariable[mapping.SdtmVariable]
                .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            codesInSdtmig.Should().Contain(mapping.CodelistCode,
                $"mapped codelist '{mapping.CodelistCode}' for '{mapping.SdtmVariable}' must match SDTMIG_v3.4.json");
        }

        // 2. Verify SDTM v2.1 concept-code keys for AESER, AEOUT, AEACN, and VSPOS.
        CdiscBiomedicalConceptCodelistMap.TryResolve(null, "C82578", null, out PinnedCdiscCodelistMapping? aeSer).Should().BeTrue();
        aeSer!.SdtmVariable.Should().Be("AE.AESER");
        aeSer.CodelistCode.Should().Be("C66742");

        CdiscBiomedicalConceptCodelistMap.TryResolve(null, "C171001", null, out PinnedCdiscCodelistMapping? aeOut).Should().BeTrue();
        aeOut!.SdtmVariable.Should().Be("AE.AEOUT");
        aeOut.CodelistCode.Should().Be("C66768");

        CdiscBiomedicalConceptCodelistMap.TryResolve(null, "C49499", null, out PinnedCdiscCodelistMapping? aeAcn).Should().BeTrue();
        aeAcn!.SdtmVariable.Should().Be("AE.AEACN");
        aeAcn.CodelistCode.Should().Be("C66767");

        CdiscBiomedicalConceptCodelistMap.TryResolve(null, "C171002", null, out PinnedCdiscCodelistMapping? vsPos).Should().BeTrue();
        vsPos!.SdtmVariable.Should().Be("VS.VSPOS");
        vsPos.CodelistCode.Should().Be("C71148");

        // 3. Unmapped property concept code falls back to SDTM variable/property name lookup.
        CdiscBiomedicalConceptCodelistMap.TryResolve("C25298", "C999999", "VSPOS", out PinnedCdiscCodelistMapping? fallbackVsPos).Should().BeTrue();
        fallbackVsPos!.CodelistCode.Should().Be("C71148");

        CdiscBiomedicalConceptCodelistMap.TryResolve(null, "C999999", "AESER", out PinnedCdiscCodelistMapping? fallbackAeSer).Should().BeTrue();
        fallbackAeSer!.CodelistCode.Should().Be("C66742");

        // 4. Fail closed when neither property concept code nor property name resolves (even when parent BC is mapped).
        CdiscBiomedicalConceptCodelistMap.TryResolve("C28421", "C999999", "CUSTOM_UNMAPPED", out _).Should().BeFalse();

        // 5. Reject contradictory parent BC vs property name fallback.
        CdiscBiomedicalConceptCodelistMap.TryResolve("C17049", "C999999", "SEX", out _).Should().BeFalse();
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-SEM-1")]
    public async Task PromoteBuild_WhenConcurrentPromotionRegistersSameVersionBetweenIdAndKeyLookups_ReusesIdempotently()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var registry = new InMemoryConceptRegistry();
        var commands = new RecordingKernelCommandSender();
        var (compiler, promotion, _, _, db) = CreateSut(registry: registry, commands: commands);
        await using var _ = db;

        ClinicalTenantId tenant = ClinicalTenantId.New();
        ClinicalStudyId study = ClinicalStudyId.New();
        GxPCallerContext caller = DesignerCaller(tenant);

        BlueprintCompilationArtifact compiled = await compiler.CompileProtocolAsync(
            caller,
            new BlueprintCompilationRequest(tenant, study, "v1.0", UsdmWithSponsorCodelistV1, [], [], "Compile before concurrent promote", "usdm_json"),
            ct);

        BlueprintCompilationArtifactRecord record = await db.CompilationArtifacts.SingleAsync(x => x.BuildId == compiled.BuildId, ct);
        JsonElement staged = ParseStagedArray(record.StagedTerminologyJson).Single();

        Guid codeSystemId = staged.GetProperty("CodeSystemId").GetGuid();
        Guid versionId = staged.GetProperty("CodeSystemVersionId").GetGuid();
        string systemUri = staged.GetProperty("SystemUri").GetString()!;
        string systemName = staged.GetProperty("SystemName").GetString()!;
        string publisher = staged.GetProperty("Publisher").GetString()!;
        string versionLabel = staged.GetProperty("VersionLabel").GetString()!;
        DateOnly releasedOn = DateOnly.Parse(staged.GetProperty("ReleasedOn").GetString()!, CultureInfo.InvariantCulture);
        string sha256 = staged.GetProperty("Package").GetProperty("Sha256").GetString()!;
        int entryCount = staged.GetProperty("Entries").GetArrayLength();

        // Simulate a concurrent promotion committing the exact same deterministic CodeSystemVersionId
        // between GetCodeSystemVersionAsync (returns null) and FindCodeSystemVersionAsync (returns the row).
        TenantId kernelTenant = TenantId.FromGuid(tenant.Value);
        registry.SeedVersion(
            kernelTenant,
            new CodeSystemView(CodeSystemId.FromGuid(codeSystemId), systemUri, systemName, publisher, LicenseClass.Open),
            new CodeSystemVersionView(
                CodeSystemVersionId.FromGuid(versionId),
                CodeSystemId.FromGuid(codeSystemId),
                systemUri,
                versionLabel,
                releasedOn,
                LicenseClass.Open,
                sha256,
                entryCount),
            []);
        registry.ReturnNullOnGetCodeSystemVersion = true;

        BlueprintPromotionResult result = await promotion.PromoteBuildAsync(
            caller,
            compiled.BuildId,
            new BlueprintPromotionRequest(tenant, BlueprintPromotionMode.CreateDraft, "Promote racing with concurrent peer"),
            "designer-term-1",
            "sig-race-1",
            ct);

        result.AlreadyPromoted.Should().BeFalse();
        commands.SentCommands.OfType<ImportCodeSystemVersion>().Should().BeEmpty(
            "the concurrently registered matching version should be reused without issuing a duplicate import");
        commands.SentCommands.OfType<ImportProtocolDraft>().Should().ContainSingle();
    }

    private sealed class RecordingKernelCommandSender : IKernelCommandSender
    {
        public List<object> SentCommands { get; } = [];

        public bool RejectImportWithAlreadyExists { get; init; }

        public Task<CommandResult<TResult>> SendAsync<TResult>(
            ICommand<TResult> command,
            CommandMetadata? metadata = null,
            CancellationToken cancellationToken = default)
        {
            SentCommands.Add(command);
            if (command is RegisterCodeSystem reg)
            {
                return Task.FromResult(CommandResult<TResult>.Success((TResult)(object)reg.CodeSystemId));
            }

            if (command is ImportCodeSystemVersion importVersion)
            {
                if (RejectImportWithAlreadyExists)
                {
                    return Task.FromResult(CommandResult<TResult>.Failure(
                        new KernelError("K.AlreadyExists", StatusCodes.Status409Conflict, "CodeSystemVersion already exists.")));
                }

                return Task.FromResult(CommandResult<TResult>.Success((TResult)(object)importVersion.CodeSystemVersionId));
            }

            if (command is ImportProtocolDraft importDraft)
            {
                var state = new ProtocolVersionState(importDraft.TargetVersionId, importDraft.StudyId, 1, ProtocolVersionStatus.Draft, null);
                return Task.FromResult(CommandResult<TResult>.Success((TResult)(object)state));
            }

            if (command is CreateProtocolDraft createDraft)
            {
                var state = new ProtocolVersionState(createDraft.ProtocolVersionId, createDraft.StudyId, 1, ProtocolVersionStatus.Draft, null);
                return Task.FromResult(CommandResult<TResult>.Success((TResult)(object)state));
            }

            throw new NotSupportedException($"Unexpected command: {command.GetType().Name}");
        }
    }

    private sealed class InMemoryConceptRegistry : IConceptRegistry
    {
        private readonly List<(TenantId Tenant, CodeSystemView System)> _systems = [];
        private readonly List<(TenantId Tenant, CodeSystemVersionView Version, IReadOnlyList<CodeSystemEntryView> Entries)> _versions = [];

        public bool ReturnNullOnGetCodeSystemVersion { get; set; }

        public void SeedVersion(
            TenantId tenant,
            CodeSystemView system,
            CodeSystemVersionView version,
            IReadOnlyList<CodeSystemEntryView> entries)
        {
            _systems.Add((tenant, system));
            _versions.Add((tenant, version, entries));
        }

        public Task<ConceptVersionView?> ResolveAsync(TenantId tenant, ConceptRef concept, CancellationToken cancellationToken = default) =>
            Task.FromResult<ConceptVersionView?>(null);

        public Task<ConceptVersionView?> GetCurrentAsync(TenantId tenant, ConceptId concept, CancellationToken cancellationToken = default) =>
            Task.FromResult<ConceptVersionView?>(null);

        public Task<ConceptVersionView?> FindBiomedicalConceptAsync(TenantId tenant, string cdiscConceptCode, CancellationToken cancellationToken = default) =>
            Task.FromResult<ConceptVersionView?>(null);

        public Task<CodeSystemView?> FindCodeSystemAsync(TenantId tenant, string codeSystemUri, CancellationToken cancellationToken = default)
        {
            CodeSystemView? match = _systems
                .Where(s => s.Tenant == tenant && string.Equals(s.System.Uri, codeSystemUri, StringComparison.Ordinal))
                .Select(static s => s.System)
                .FirstOrDefault();
            return Task.FromResult(match);
        }

        public Task<CodeSystemVersionView?> GetCodeSystemVersionAsync(TenantId tenant, CodeSystemVersionId versionId, CancellationToken cancellationToken = default)
        {
            if (ReturnNullOnGetCodeSystemVersion)
            {
                return Task.FromResult<CodeSystemVersionView?>(null);
            }

            CodeSystemVersionView? match = _versions
                .Where(v => v.Tenant == tenant && v.Version.Id == versionId)
                .Select(static v => v.Version)
                .FirstOrDefault();
            return Task.FromResult(match);
        }

        public Task<CodeSystemVersionView?> FindCodeSystemVersionAsync(TenantId tenant, string codeSystemUri, string version, CancellationToken cancellationToken = default)
        {
            CodeSystemVersionView? match = _versions
                .Where(v => v.Tenant == tenant
                    && string.Equals(v.Version.CodeSystemUri, codeSystemUri, StringComparison.Ordinal)
                    && string.Equals(v.Version.Version, version, StringComparison.Ordinal))
                .Select(static v => v.Version)
                .FirstOrDefault();
            return Task.FromResult(match);
        }

        public Task<IReadOnlyList<CodeSystemEntryView>> LookupAsync(TenantId tenant, Coding coding, CancellationToken cancellationToken = default)
        {
            var match = _versions.FirstOrDefault(v => v.Tenant == tenant && v.Version.Id == coding.CodeSystemVersionId);
            if (match.Entries is null)
            {
                return Task.FromResult<IReadOnlyList<CodeSystemEntryView>>([]);
            }

            return Task.FromResult<IReadOnlyList<CodeSystemEntryView>>(
                match.Entries.Where(e => string.Equals(e.Code, coding.Code, StringComparison.Ordinal)).ToList());
        }

        public Task<IReadOnlyList<CodeSystemEntryView>> GetGroupAsync(TenantId tenant, CodeSystemVersionId version, string groupCode, CancellationToken cancellationToken = default)
        {
            var match = _versions.FirstOrDefault(v => v.Tenant == tenant && v.Version.Id == version);
            if (match.Entries is null)
            {
                return Task.FromResult<IReadOnlyList<CodeSystemEntryView>>([]);
            }

            return Task.FromResult<IReadOnlyList<CodeSystemEntryView>>(
                match.Entries.Where(e => string.Equals(e.GroupCode, groupCode, StringComparison.Ordinal)).ToList());
        }

        public Task<IReadOnlyList<ConceptMappingView>> ResolveCodingAsync(TenantId tenant, Coding coding, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ConceptMappingView>>([]);

        public Task<IReadOnlyList<ConceptMappingView>> GetMappingsAsync(TenantId tenant, ConceptId concept, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ConceptMappingView>>([]);
    }
}
