using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Kernel;
using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Application.Events;
using Cadence.Kernel.Application.Simulation;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Lineage;
using Cadence.Kernel.Persistence;
using Cadence.Kernel.Persistence.Navigation;
using Cadence.Kernel.Persistence.Simulation;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.References;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;
using Cadence.Products.Blueprint.Contracts;
using Cadence.Products.Blueprint.Persistence;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Security;
using Cadence.TestSupport.Database;
using Cadence.TestSupport.Hosting;

using FluentAssertions;

using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Npgsql;

using Xunit;

namespace Cadence.Products.Blueprint.IntegrationTests;

/// <summary>
/// Live PostgreSQL integration tests for CAD-3347 covering the end-to-end Blueprint -> Core Kernel
/// terminology registration lifecycle: failure reproduction, USDM/ODM compile-promote-submit,
/// existing terminology reuse, provenance and audit evidence, idempotency/concurrency/revision history,
/// fail-closed conflict detection, authorization enforcement, and cross-tenant RLS isolation.
/// </summary>
[Trait("Category", "Integration")]
public sealed class BlueprintTerminologyLifecyclePostgresTests(ThrowawayPostgresDatabase database)
    : IClassFixture<ThrowawayPostgresDatabase>
{
    private static readonly JsonSerializerOptions SnakeCaseJson = BlueprintPostgresFixture.SnakeCaseJson;

    private const string UsdmWithSponsorCodelistV1 = """
        {
          "usdmVersion": "4.0.0",
          "study": {
            "id": "Study_TERM_SPONSOR_PG_1",
            "name": "CADENCE-TERM-SPONSOR-PG",
            "versions": [
              {
                "id": "SV_1",
                "titles": [
                  { "id": "T_1", "text": "Sponsor Codelist Lifecycle Trial", "type": { "code": "C207616", "decode": "Official Study Title" } }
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
            "id": "Study_TERM_SPONSOR_PG_1",
            "name": "CADENCE-TERM-SPONSOR-PG",
            "versions": [
              {
                "id": "SV_2",
                "titles": [
                  { "id": "T_1", "text": "Sponsor Codelist Lifecycle Trial v2", "type": { "code": "C207616", "decode": "Official Study Title" } }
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
            "id": "Study_TERM_PG_1",
            "name": "CADENCE-TERM-PG",
            "versions": [
              {
                "id": "SV_1",
                "titles": [
                  { "id": "T_1", "text": "Terminology Lifecycle Trial", "type": { "code": "C207616", "decode": "Official Study Title" } }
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

    private const string OdmWithCodeList = """
        <?xml version="1.0" encoding="UTF-8"?>
        <ODM xmlns="http://www.cdisc.org/ns/odm/v1.3" ODMVersion="1.3.2" FileType="Snapshot" FileOID="OID-ODM-PG-CL-1" CreationDateTime="2026-12-01T10:00:00Z">
          <Study OID="S.PGCL1">
            <GlobalVariables>
              <StudyName>ODM Postgres CodeList Study</StudyName>
              <StudyDescription>ODM codelist lifecycle test</StudyDescription>
              <ProtocolName>BP-ODM-PG-001</ProtocolName>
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
                <ItemRef ItemOID="I.RACE" OrderNumber="1" Mandatory="Yes"/>
              </ItemGroupDef>
              <ItemDef OID="I.RACE" Name="Race" DataType="text">
                <Question><TranslatedText xml:lang="en">Participant Race</TranslatedText></Question>
                <CodeListRef CodeListOID="CL.RACE"/>
              </ItemDef>
              <CodeList OID="CL.RACE" Name="Race" DataType="text">
                <CodeListItem CodedValue="ASIAN"><Decode><TranslatedText xml:lang="en">Asian</TranslatedText></Decode></CodeListItem>
                <CodeListItem CodedValue="WHITE"><Decode><TranslatedText xml:lang="en">White</TranslatedText></Decode></CodeListItem>
              </CodeList>
            </MetaDataVersion>
          </Study>
        </ODM>
        """;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-SEM-1")]
    [KernelRule("K-PROT-2")]
    public async Task Scenario1_UnregisteredCodeSystemVersionReference_IsRejectedByKernelSubmitWithReferenceUnknown()
    {
        database.SkipIfUnavailable();
        string connection = database.AdminDatabaseConnectionString!;
        string appConnection = database.ConnectionString!;
        await MigrateSchemasAsync(connection, appConnection, Ct);

        await using SingleProductTestHost host = await StartHostAsync(appConnection);
        var (tenantId, studyId) = await SeedTenantAndStudyAsync(host, "s1");

        using IServiceScope scope = host.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ServiceActorScope>().Actor = Actor.Person("term-s1-actor");
        IKernelCommandSender sender = scope.ServiceProvider.GetRequiredService<IKernelCommandSender>();

        ConceptRef sexConcept = await SeedConceptAsync(sender, tenantId, "C28421", "Sex");
        CodeSystemVersionId unregisteredCsv = CodeSystemVersionId.New();
        ProtocolVersionId pvId = ProtocolVersionId.New();
        string contentJson = BuildMinimalProtocolContentJson(sexConcept, unregisteredCsv, "SEX");

        CommandResult<ProtocolVersionState> created = await sender.SendAsync(
            new CreateProtocolDraft(tenantId, studyId, pvId, contentJson, $"create-unreg-{pvId.Value:N}", "Create draft referencing unregistered terminology"),
            cancellationToken: Ct);
        created.IsSuccess.Should().BeTrue(created.Error?.Message);

        CommandResult<ProtocolVersionState> submitted = await sender.SendAsync(
            new SubmitProtocolVersionForReview(tenantId, pvId, $"submit-unreg-{pvId.Value:N}", "Attempt submit with unregistered terminology"),
            cancellationToken: Ct);

        submitted.IsSuccess.Should().BeFalse("Core Kernel must reject protocol submission referencing an unregistered CodeSystemVersionId");
        submitted.Error.Should().NotBeNull();
        submitted.Error!.Code.Should().Be("K.Protocol.ReferenceUnknown");
        submitted.Error.HttpStatus.Should().Be(StatusCodes.Status422UnprocessableEntity);
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-PROV-1")]
    [KernelRule("K-SEM-1")]
    [KernelRule("K-PROT-2")]
    public async Task Scenario2And4_CompilePromoteSubmit_UsdmAndOdm_RegistersTerminologyWithFullProvenanceAndAudit()
    {
        database.SkipIfUnavailable();
        string connection = database.AdminDatabaseConnectionString!;
        string appConnection = database.ConnectionString!;
        await MigrateSchemasAsync(connection, appConnection, Ct);

        await using SingleProductTestHost host = await StartHostAsync(appConnection);
        var (tenantId, usdmStudyId) = await SeedTenantAndStudyAsync(host, "s2usdm");
        StudyId odmStudyId = await SeedAdditionalStudyAsync(host, tenantId, "s2odm");

        var clinicalTenant = new ClinicalTenantId(tenantId.Value);
        var clinicalUsdmStudy = new ClinicalStudyId(usdmStudyId.Value);
        var clinicalOdmStudy = new ClinicalStudyId(odmStudyId.Value);
        GatewayIdentity lead = CreateLeadIdentity(host, clinicalTenant, "term-s2-lead", clinicalUsdmStudy, clinicalOdmStudy);
        using HttpClient client = host.CreateSignedClient(lead);

        // 1. USDM v4 with sponsor-local inline responseCodes (including non-standard https:// URI): compile -> signed promote -> Kernel SubmitProtocolVersionForReview.
        BlueprintCompilationArtifact usdmBuild = await CompileAsync(
            client, clinicalTenant, clinicalUsdmStudy, "v1.0", UsdmWithSponsorCodelistV1, "usdm_json", "sex.usdm.json");
        BlueprintPromotionResult usdmPromoted = await PromoteAsync(
            host, client, lead, clinicalTenant, usdmBuild.BuildId, "Promote USDM v1 with inline codelist");

        await SubmitProtocolForReviewAsync(host, tenantId, ProtocolVersionId.FromGuid(usdmPromoted.KernelProtocolVersionId), "term-s2-lead");

        // 2. ODM v1.3.2 XML with <CodeList>: compile -> signed promote -> Kernel SubmitProtocolVersionForReview.
        BlueprintCompilationArtifact odmBuild = await CompileAsync(
            client, clinicalTenant, clinicalOdmStudy, "v1.0", OdmWithCodeList, "odm_xml", "race.odm.xml");
        BlueprintPromotionResult odmPromoted = await PromoteAsync(
            host, client, lead, clinicalTenant, odmBuild.BuildId, "Promote ODM v1 with inline codelist");

        await SubmitProtocolForReviewAsync(host, tenantId, ProtocolVersionId.FromGuid(odmPromoted.KernelProtocolVersionId), "term-s2-lead");

        // 3. Verify Core Kernel terminology persistence, provenance (PackageSha256, entries), and audit evidence.
        IReadOnlyList<Guid> usdmStagedIds = await ReadStagedVersionIdsFromBlueprintDbAsync(connection, usdmBuild.BuildId);
        IReadOnlyList<Guid> odmStagedIds = await ReadStagedVersionIdsFromBlueprintDbAsync(connection, odmBuild.BuildId);
        usdmStagedIds.Should().ContainSingle();
        odmStagedIds.Should().ContainSingle();

        using (IServiceScope verifyScope = host.Services.CreateScope())
        {
            IConceptRegistry registry = verifyScope.ServiceProvider.GetRequiredService<IConceptRegistry>();
            CodeSystemVersionView? usdmCsv = await registry.GetCodeSystemVersionAsync(tenantId, CodeSystemVersionId.FromGuid(usdmStagedIds[0]), Ct);
            usdmCsv.Should().NotBeNull();
            usdmCsv!.EntryCount.Should().Be(2);
            usdmCsv.PackageSha256.Should().HaveLength(64);
            (await registry.GetGroupAsync(tenantId, usdmCsv.Id, "SEX", Ct)).Select(static e => e.Code).Should().BeEquivalentTo("F", "M");

            CodeSystemVersionView? odmCsv = await registry.GetCodeSystemVersionAsync(tenantId, CodeSystemVersionId.FromGuid(odmStagedIds[0]), Ct);
            odmCsv.Should().NotBeNull();
            odmCsv!.EntryCount.Should().Be(2);
            odmCsv.PackageSha256.Should().HaveLength(64);
            (await registry.GetGroupAsync(tenantId, odmCsv.Id, "CL.RACE", Ct)).Select(static e => e.Code).Should().BeEquivalentTo("ASIAN", "WHITE");
        }

        // Verify Blueprint PROMOTE_TO_KERNEL audit record carries staged terminology provenance.
        string auditPayload = await ReadLatestBlueprintPromotionAuditPayloadAsync(connection, tenantId.Value, usdmBuild.BuildId);
        auditPayload.Should().Contain("staged_terminology_count");
        auditPayload.Should().Contain(usdmStagedIds[0].ToString("D"));

        // Verify Core Kernel recorded command provenance for code_system.register and code_system.import_version.
        int kernelTerminologyAuditCount = await CountKernelTerminologyAuditRowsAsync(connection, tenantId.Value);
        kernelTerminologyAuditCount.Should().BeGreaterThanOrEqualTo(3, "1 CodeSystem + 2 CodeSystemVersions must be audited in Core Kernel");
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-SEM-1")]
    [KernelRule("K-PROT-2")]
    public async Task Scenario3_ExistingPreRegisteredTerminology_IsReusedWithoutMutationOrDuplicateRows()
    {
        database.SkipIfUnavailable();
        string connection = database.AdminDatabaseConnectionString!;
        string appConnection = database.ConnectionString!;
        await MigrateSchemasAsync(connection, appConnection, Ct);

        await using SingleProductTestHost host = await StartHostAsync(appConnection);
        var (tenantId, studyId) = await SeedTenantAndStudyAsync(host, "s3");

        // Pre-register authoritative CDISC SDTM CT 2024-09-27 with codelist group SEX.
        CodeSystemId preSystemId = CodeSystemId.New();
        CodeSystemVersionId preVersionId = CodeSystemVersionId.New();
        const string originalPackageSha = "1111111111111111111111111111111111111111111111111111111111111111";

        using (IServiceScope seedScope = host.Services.CreateScope())
        {
            seedScope.ServiceProvider.GetRequiredService<ServiceActorScope>().Actor = Actor.Person("term-s3-admin");
            IKernelCommandSender sender = seedScope.ServiceProvider.GetRequiredService<IKernelCommandSender>();
            (await sender.SendAsync(
                new RegisterCodeSystem(tenantId, preSystemId, KnownCodeSystems.SdtmCt, "CDISC SDTM CT", "CDISC", LicenseClass.Open, $"reg-sdtm-{preSystemId.Value:N}", "Seed authoritative SDTM CT"),
                cancellationToken: Ct)).IsSuccess.Should().BeTrue();
            (await sender.SendAsync(
                new ImportCodeSystemVersion(
                    tenantId,
                    preVersionId,
                    preSystemId,
                    "2024-09-27",
                    new DateOnly(2024, 9, 27),
                    new TerminologyPackage(originalPackageSha, "sdtmct-2024-09-27.json", KnownCodeSystems.SdtmCt, 128, "application/json"),
                    [
                        new CodeSystemEntryData("F", "Female", GroupCode: "C66731", SubmissionValue: "F"),
                        new CodeSystemEntryData("M", "Male", GroupCode: "C66731", SubmissionValue: "M"),
                    ],
                    $"imp-sdtm-{preVersionId.Value:N}",
                    "Seed SDTM CT 2024-09-27"),
                cancellationToken: Ct)).IsSuccess.Should().BeTrue();
        }

        int versionCountBefore = await CountCodeSystemVersionsAsync(connection, tenantId.Value);
        versionCountBefore.Should().Be(1);

        var clinicalTenant = new ClinicalTenantId(tenantId.Value);
        var clinicalStudy = new ClinicalStudyId(studyId.Value);
        GatewayIdentity lead = CreateLeadIdentity(host, clinicalTenant, "term-s3-lead", clinicalStudy);
        using HttpClient client = host.CreateSignedClient(lead);

        BlueprintCompilationArtifact compiled = await CompileAsync(
            client, clinicalTenant, clinicalStudy, "v1.0", UsdmWithSexCodelistV1, "usdm_json", "reuse.usdm.json");
        (await ReadStagedVersionIdsFromBlueprintDbAsync(connection, compiled.BuildId)).Should().BeEmpty();

        BlueprintPromotionResult promoted = await PromoteAsync(
            host, client, lead, clinicalTenant, compiled.BuildId, "Promote reusing pre-registered SDTM CT");
        await SubmitProtocolForReviewAsync(host, tenantId, ProtocolVersionId.FromGuid(promoted.KernelProtocolVersionId), "term-s3-lead");

        // Zero new CodeSystemVersion rows created, and the pre-existing version's PackageSha256 is untouched.
        (await CountCodeSystemVersionsAsync(connection, tenantId.Value)).Should().Be(1);
        using IServiceScope checkScope = host.Services.CreateScope();
        CodeSystemVersionView? existing = await checkScope.ServiceProvider
            .GetRequiredService<IConceptRegistry>()
            .GetCodeSystemVersionAsync(tenantId, preVersionId, Ct);
        existing.Should().NotBeNull();
        existing!.PackageSha256.Should().Be(originalPackageSha);
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-SEM-1")]
    [KernelRule("K-PROT-2")]
    public async Task Scenario5_IdempotencyCrossStudyConcurrencyAndRevisionHistory_BehaveDeterministically()
    {
        database.SkipIfUnavailable();
        string connection = database.AdminDatabaseConnectionString!;
        string appConnection = database.ConnectionString!;
        await MigrateSchemasAsync(connection, appConnection, Ct);

        await using SingleProductTestHost host = await StartHostAsync(appConnection);
        var (tenantId, study1Id) = await SeedTenantAndStudyAsync(host, "s5a");
        StudyId study2Id = await SeedAdditionalStudyAsync(host, tenantId, "s5b");
        StudyId study3Id = await SeedAdditionalStudyAsync(host, tenantId, "s5c");

        // Pre-seed the Sex biomedical concept so concurrent promotions of study1 and study2 exercise concurrent terminology registration cleanly.
        using (IServiceScope conceptScope = host.Services.CreateScope())
        {
            conceptScope.ServiceProvider.GetRequiredService<ServiceActorScope>().Actor = Actor.Person("term-s5-seed");
            await SeedConceptAsync(conceptScope.ServiceProvider.GetRequiredService<IKernelCommandSender>(), tenantId, "C28421", "Sex");
        }

        var clinicalTenant = new ClinicalTenantId(tenantId.Value);
        var clinicalStudy1 = new ClinicalStudyId(study1Id.Value);
        var clinicalStudy2 = new ClinicalStudyId(study2Id.Value);
        var clinicalStudy3 = new ClinicalStudyId(study3Id.Value);
        GatewayIdentity lead = CreateLeadIdentity(host, clinicalTenant, "term-s5-lead", clinicalStudy1, clinicalStudy2, clinicalStudy3);
        using HttpClient client = host.CreateSignedClient(lead);

        // Compile study 1 and study 2 BEFORE either is promoted (both stage the exact same content-addressed CodeSystemVersionId).
        BlueprintCompilationArtifact build1 = await CompileAsync(
            client, clinicalTenant, clinicalStudy1, "v1.0", UsdmWithSponsorCodelistV1, "usdm_json", "s1.usdm.json");
        BlueprintCompilationArtifact build2 = await CompileAsync(
            client, clinicalTenant, clinicalStudy2, "v1.0", UsdmWithSponsorCodelistV1, "usdm_json", "s2.usdm.json");

        IReadOnlyList<Guid> staged1 = await ReadStagedVersionIdsFromBlueprintDbAsync(connection, build1.BuildId);
        IReadOnlyList<Guid> staged2 = await ReadStagedVersionIdsFromBlueprintDbAsync(connection, build2.BuildId);
        staged1.Should().ContainSingle();
        staged2.Should().Equal(staged1);

        // 1. Concurrent promotions of study 1 and study 2 sharing the same codelist both succeed without duplicate terminology rows.
        Task<BlueprintPromotionResult> promote1Task = PromoteAsync(host, client, lead, clinicalTenant, build1.BuildId, "Concurrent promote 1");
        Task<BlueprintPromotionResult> promote2Task = PromoteAsync(host, client, lead, clinicalTenant, build2.BuildId, "Concurrent promote 2");
        BlueprintPromotionResult[] concurrentResults = await Task.WhenAll(promote1Task, promote2Task);

        concurrentResults[0].AlreadyPromoted.Should().BeFalse();
        concurrentResults[1].AlreadyPromoted.Should().BeFalse();
        (await CountCodeSystemVersionsAsync(connection, tenantId.Value)).Should().Be(1);

        // 2. Idempotent retry of build 1 returns AlreadyPromoted=true and creates no duplicates.
        BlueprintPromotionResult retry1 = await PromoteAsync(host, client, lead, clinicalTenant, build1.BuildId, "Retry promote 1");
        retry1.AlreadyPromoted.Should().BeTrue();
        retry1.KernelProtocolVersionId.Should().Be(concurrentResults[0].KernelProtocolVersionId);
        (await CountCodeSystemVersionsAsync(connection, tenantId.Value)).Should().Be(1);

        // 3. Revised codelist in study 3 (v2 with code "U") registers a distinct immutable version, preserving v1 history.
        BlueprintCompilationArtifact buildV2 = await CompileAsync(
            client, clinicalTenant, clinicalStudy3, "v2.0", UsdmWithSponsorCodelistV2Revised, "usdm_json", "s3v2.usdm.json");
        IReadOnlyList<Guid> stagedV2 = await ReadStagedVersionIdsFromBlueprintDbAsync(connection, buildV2.BuildId);
        stagedV2.Should().ContainSingle();
        stagedV2[0].Should().NotBe(staged1[0]);

        BlueprintPromotionResult promotedV2 = await PromoteAsync(host, client, lead, clinicalTenant, buildV2.BuildId, "Promote revised codelist v2");
        await SubmitProtocolForReviewAsync(host, tenantId, ProtocolVersionId.FromGuid(promotedV2.KernelProtocolVersionId), "term-s5-lead");

        (await CountCodeSystemVersionsAsync(connection, tenantId.Value)).Should().Be(2);
        using IServiceScope checkScope = host.Services.CreateScope();
        IConceptRegistry registry = checkScope.ServiceProvider.GetRequiredService<IConceptRegistry>();
        (await registry.GetCodeSystemVersionAsync(tenantId, CodeSystemVersionId.FromGuid(staged1[0]), Ct))!.EntryCount.Should().Be(2);
        (await registry.GetCodeSystemVersionAsync(tenantId, CodeSystemVersionId.FromGuid(stagedV2[0]), Ct))!.EntryCount.Should().Be(3);
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-SEM-1")]
    public async Task Scenario6_ConflictingTerminology_FailsClosedAtCompileTimeAndPromotionTime()
    {
        database.SkipIfUnavailable();
        string connection = database.AdminDatabaseConnectionString!;
        string appConnection = database.ConnectionString!;
        await MigrateSchemasAsync(connection, appConnection, Ct);

        await using SingleProductTestHost host = await StartHostAsync(appConnection);

        // Part A: Compile-time conflict against pre-registered authoritative CDISC CT.
        var (tenantA, studyA) = await SeedTenantAndStudyAsync(host, "s6a");
        using (IServiceScope seedScope = host.Services.CreateScope())
        {
            seedScope.ServiceProvider.GetRequiredService<ServiceActorScope>().Actor = Actor.Person("term-s6-admin");
            IKernelCommandSender sender = seedScope.ServiceProvider.GetRequiredService<IKernelCommandSender>();
            CodeSystemId csId = CodeSystemId.New();
            CodeSystemVersionId csvId = CodeSystemVersionId.New();
            CommandResult<CodeSystemId> regSeed = await sender.SendAsync(
                new RegisterCodeSystem(tenantA, csId, KnownCodeSystems.SdtmCt, "CDISC SDTM CT", "CDISC", LicenseClass.Open, $"reg-s6a-{csId.Value:N}", "Seed authoritative SDTM CT"),
                cancellationToken: Ct);
            regSeed.IsSuccess.Should().BeTrue(regSeed.Error?.Message);
            CommandResult<CodeSystemVersionId> impSeed = await sender.SendAsync(
                new ImportCodeSystemVersion(
                    tenantA,
                    csvId,
                    csId,
                    "2024-09-27",
                    new DateOnly(2024, 9, 27),
                    new TerminologyPackage("2222222222222222222222222222222222222222222222222222222222222222", "sdtm.json", KnownCodeSystems.SdtmCt, 64, "application/json"),
                    [
                        new CodeSystemEntryData("F", "Female (Authoritative)", GroupCode: "C66731"),
                        new CodeSystemEntryData("M", "Male", GroupCode: "C66731"),
                    ],
                    $"imp-s6a-{csvId.Value:N}",
                    "Seed authoritative CT"),
                cancellationToken: Ct);
            impSeed.IsSuccess.Should().BeTrue(impSeed.Error?.Message);
        }

        var clinicalTenantA = new ClinicalTenantId(tenantA.Value);
        var clinicalStudyA = new ClinicalStudyId(studyA.Value);
        GatewayIdentity leadA = CreateLeadIdentity(host, clinicalTenantA, "term-s6a-lead", clinicalStudyA);
        using HttpClient clientA = host.CreateSignedClient(leadA);

        HttpResponseMessage compileConflictResp = await clientA.PostAsJsonAsync(
            "/api/v1/blueprint/compilations",
            new BlueprintCompilationRequest(clinicalTenantA, clinicalStudyA, "v1.0", UsdmWithSexCodelistV1, [], [], "Compile conflicting CT", "usdm_json", "conflict.usdm.json"),
            SnakeCaseJson,
            Ct);
        string compileConflictBody = await compileConflictResp.Content.ReadAsStringAsync(Ct);
        compileConflictResp.StatusCode.Should().Be(HttpStatusCode.Conflict, compileConflictBody);
        compileConflictBody.Should().Contain("BLUEPRINT.TERMINOLOGY_CONFLICT");

        // Part B: Promotion-time conflict where another actor registers a different package at the same (SystemUri, VersionLabel) between compile and promote.
        var (tenantB, studyB) = await SeedTenantAndStudyAsync(host, "s6b");
        var clinicalTenantB = new ClinicalTenantId(tenantB.Value);
        var clinicalStudyB = new ClinicalStudyId(studyB.Value);
        GatewayIdentity leadB = CreateLeadIdentity(host, clinicalTenantB, "term-s6b-lead", clinicalStudyB);
        using HttpClient clientB = host.CreateSignedClient(leadB);

        BlueprintCompilationArtifact buildB = await CompileAsync(
            clientB, clinicalTenantB, clinicalStudyB, "v1.0", UsdmWithSponsorCodelistV1, "usdm_json", "race-conflict.usdm.json");
        JsonElement stagedB = await ReadSingleStagedDescriptorAsync(connection, buildB.BuildId);

        string stagedSystemUri = stagedB.GetProperty("SystemUri").GetString()!;
        string stagedVersionLabel = stagedB.GetProperty("VersionLabel").GetString()!;
        using (IServiceScope tamperScope = host.Services.CreateScope())
        {
            tamperScope.ServiceProvider.GetRequiredService<ServiceActorScope>().Actor = Actor.Person("term-s6-other");
            IKernelCommandSender sender = tamperScope.ServiceProvider.GetRequiredService<IKernelCommandSender>();
            CodeSystemId otherCsId = CodeSystemId.New();
            CodeSystemVersionId otherCsvId = CodeSystemVersionId.New();
            (await sender.SendAsync(
                new RegisterCodeSystem(tenantB, otherCsId, stagedSystemUri, "Conflicting System", "Other", LicenseClass.Open, $"reg-s6b-{otherCsId.Value:N}", "Register conflicting system"),
                cancellationToken: Ct)).IsSuccess.Should().BeTrue();
            (await sender.SendAsync(
                new ImportCodeSystemVersion(
                    tenantB,
                    otherCsvId,
                    otherCsId,
                    stagedVersionLabel,
                    new DateOnly(2026, 1, 1),
                    new TerminologyPackage("3333333333333333333333333333333333333333333333333333333333333333", "conflict.json", stagedSystemUri, 32, "application/json"),
                    [new CodeSystemEntryData("X", "Conflicting Entry", GroupCode: "SEX")],
                    $"imp-s6b-{otherCsvId.Value:N}",
                    "Register conflicting version at same label"),
                cancellationToken: Ct)).IsSuccess.Should().BeTrue();
        }

        HttpResponseMessage promoteConflictResp = await SendPromoteRequestAsync(
            host, clientB, leadB, clinicalTenantB, buildB.BuildId, "Attempt promote hitting conflicting terminology");
        string promoteConflictBody = await promoteConflictResp.Content.ReadAsStringAsync(Ct);
        promoteConflictResp.StatusCode.Should().Be(HttpStatusCode.Conflict, promoteConflictBody);
        promoteConflictBody.Should().Contain("BLUEPRINT.TERMINOLOGY_CONFLICT");
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-SCOPE-1")]
    [KernelRule("K-SEM-1")]
    public async Task Scenario7_UnauthorizedRegistrationAndCrossTenantReference_BothFailClosed()
    {
        database.SkipIfUnavailable();
        string connection = database.AdminDatabaseConnectionString!;
        string appConnection = database.ConnectionString!;
        await MigrateSchemasAsync(connection, appConnection, Ct);

        // Part A: Authorization failure when caller lacks code_system.import_version authority.
        var denyTerminologyImport = new SelectiveDenyAuthorizer(denyCommandType: typeof(ImportCodeSystemVersion));
        await using (SingleProductTestHost authHost = await StartHostAsync(appConnection, denyTerminologyImport))
        {
            var (tenantAuth, studyAuth) = await SeedTenantAndStudyAsync(authHost, "s7auth");
            var clinicalTenantAuth = new ClinicalTenantId(tenantAuth.Value);
            var clinicalStudyAuth = new ClinicalStudyId(studyAuth.Value);
            GatewayIdentity leadAuth = CreateLeadIdentity(authHost, clinicalTenantAuth, "term-s7-noauth", clinicalStudyAuth);
            using HttpClient clientAuth = authHost.CreateSignedClient(leadAuth);

            BlueprintCompilationArtifact buildAuth = await CompileAsync(
                clientAuth, clinicalTenantAuth, clinicalStudyAuth, "v1.0", UsdmWithSponsorCodelistV1, "usdm_json", "unauth.usdm.json");
            HttpResponseMessage promoteResp = await SendPromoteRequestAsync(
                authHost, clientAuth, leadAuth, clinicalTenantAuth, buildAuth.BuildId, "Promote without terminology import authority");

            promoteResp.StatusCode.Should().Be(HttpStatusCode.Forbidden, await promoteResp.Content.ReadAsStringAsync(Ct));
            (await CountProtocolVersionsAsync(connection, tenantAuth.Value)).Should().Be(0, "protocol draft must not be created when terminology authorization fails");
        }

        // Part B: Cross-tenant isolation — Tenant B cannot reference Tenant A's registered CodeSystemVersionId.
        await using SingleProductTestHost host = await StartHostAsync(appConnection);
        var (tenantA, studyA) = await SeedTenantAndStudyAsync(host, "s7a");
        var (tenantB, studyB) = await SeedTenantAndStudyAsync(host, "s7b");

        var clinicalTenantA = new ClinicalTenantId(tenantA.Value);
        var clinicalStudyA = new ClinicalStudyId(studyA.Value);
        GatewayIdentity leadA = CreateLeadIdentity(host, clinicalTenantA, "term-s7a-lead", clinicalStudyA);
        using HttpClient clientA = host.CreateSignedClient(leadA);

        BlueprintCompilationArtifact buildA = await CompileAsync(
            clientA, clinicalTenantA, clinicalStudyA, "v1.0", UsdmWithSponsorCodelistV1, "usdm_json", "tenantA.usdm.json");
        await PromoteAsync(host, clientA, leadA, clinicalTenantA, buildA.BuildId, "Promote Tenant A terminology");
        Guid tenantACsvId = (await ReadStagedVersionIdsFromBlueprintDbAsync(connection, buildA.BuildId)).Single();

        using IServiceScope crossTenantScope = host.Services.CreateScope();
        IConceptRegistry registry = crossTenantScope.ServiceProvider.GetRequiredService<IConceptRegistry>();
        (await registry.GetCodeSystemVersionAsync(tenantB, CodeSystemVersionId.FromGuid(tenantACsvId), Ct))
            .Should().BeNull("PostgreSQL RLS must hide Tenant A's CodeSystemVersion from Tenant B");

        crossTenantScope.ServiceProvider.GetRequiredService<ServiceActorScope>().Actor = Actor.Person("term-s7b-actor");
        IKernelCommandSender sender = crossTenantScope.ServiceProvider.GetRequiredService<IKernelCommandSender>();
        ConceptRef tenantBConcept = await SeedConceptAsync(sender, tenantB, "C28421", "Sex");
        ProtocolVersionId tenantBPvId = ProtocolVersionId.New();
        string crossTenantContent = BuildMinimalProtocolContentJson(tenantBConcept, CodeSystemVersionId.FromGuid(tenantACsvId), "SEX");

        (await sender.SendAsync(
            new CreateProtocolDraft(tenantB, studyB, tenantBPvId, crossTenantContent, $"create-xtenant-{tenantBPvId.Value:N}", "Tenant B draft referencing Tenant A terminology"),
            cancellationToken: Ct)).IsSuccess.Should().BeTrue();

        CommandResult<ProtocolVersionState> crossTenantSubmit = await sender.SendAsync(
            new SubmitProtocolVersionForReview(tenantB, tenantBPvId, $"submit-xtenant-{tenantBPvId.Value:N}", "Submit cross-tenant reference"),
            cancellationToken: Ct);

        crossTenantSubmit.IsSuccess.Should().BeFalse("Tenant B must not be able to submit a protocol referencing Tenant A's terminology");
        crossTenantSubmit.Error!.Code.Should().Be("K.Protocol.ReferenceUnknown");
        crossTenantSubmit.Error.HttpStatus.Should().Be(StatusCodes.Status422UnprocessableEntity);
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-SEM-1")]
    public async Task Scenario8_StandardTerminologyMissingOrUnregistered_FailsClosedAtCompileWithNothingStagedOrRegistered()
    {
        database.SkipIfUnavailable();
        string connection = database.AdminDatabaseConnectionString!;
        string appConnection = database.ConnectionString!;
        await MigrateSchemasAsync(connection, appConnection, Ct);

        await using SingleProductTestHost host = await StartHostAsync(appConnection);
        var (tenantId, studyId) = await SeedTenantAndStudyAsync(host, "s8");

        var clinicalTenant = new ClinicalTenantId(tenantId.Value);
        var clinicalStudy = new ClinicalStudyId(studyId.Value);
        GatewayIdentity lead = CreateLeadIdentity(host, clinicalTenant, "term-s8-lead", clinicalStudy);
        using HttpClient client = host.CreateSignedClient(lead);

        foreach ((string codeSystem, string? version) in new (string, string?)[]
        {
            ("sdtmct", "2024-09-27"),
            ("http://www.cdisc.org", null),
            (KnownCodeSystems.MedDra, "27.0"),
            (KnownCodeSystems.Loinc, "2.77"),
        })
        {
            string payload = BuildUsdmWithCodeSystem(codeSystem, version);
            HttpResponseMessage resp = await client.PostAsJsonAsync(
                "/api/v1/blueprint/compilations",
                new BlueprintCompilationRequest(clinicalTenant, clinicalStudy, "v1.0", payload, [], [], $"Compile unregistered {codeSystem}", "usdm_json", "std.usdm.json"),
                SnakeCaseJson,
                Ct);
            string body = await resp.Content.ReadAsStringAsync(Ct);
            resp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity, body);
            body.Should().Contain("BLUEPRINT.TERMINOLOGY_UNREGISTERED");
            body.Should().Contain(codeSystem);
            if (version is not null)
            {
                body.Should().Contain(version);
            }
        }

        (await CountBlueprintArtifactsAsync(connection, tenantId.Value)).Should().Be(0, "failed standard terminology compiles must stage nothing");
        (await CountCodeSystemVersionsAsync(connection, tenantId.Value)).Should().Be(0, "failed standard terminology compiles must register nothing");
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-SEM-1")]
    [KernelRule("K-PROV-1")]
    public async Task Scenario9_ModifiedStagedTerminologyJson_RejectedAtPromotionWith422AndZeroSideEffects()
    {
        database.SkipIfUnavailable();
        string connection = database.AdminDatabaseConnectionString!;
        string appConnection = database.ConnectionString!;
        await MigrateSchemasAsync(connection, appConnection, Ct);

        await using SingleProductTestHost host = await StartHostAsync(appConnection);
        var (tenantId, studyId) = await SeedTenantAndStudyAsync(host, "s9");

        var clinicalTenant = new ClinicalTenantId(tenantId.Value);
        var clinicalStudy = new ClinicalStudyId(studyId.Value);
        GatewayIdentity lead = CreateLeadIdentity(host, clinicalTenant, "term-s9-lead", clinicalStudy);
        using HttpClient client = host.CreateSignedClient(lead);

        BlueprintCompilationArtifact build = await CompileAsync(
            client, clinicalTenant, clinicalStudy, "v1.0", UsdmWithSponsorCodelistV1, "usdm_json", "tamper.usdm.json");

        // Simulate out-of-band corruption/tampering of one staged entry's display text in StagedTerminologyJson directly in PostgreSQL.
        await using (var conn = new NpgsqlConnection(connection))
        {
            await conn.OpenAsync(Ct);
            await using NpgsqlTransaction tx = await conn.BeginTransactionAsync(Ct);
            await using (var bypassCmd = new NpgsqlCommand("SET LOCAL session_replication_role = 'replica';", conn, tx))
            {
                await bypassCmd.ExecuteNonQueryAsync(Ct);
            }

            await using (var updateCmd = new NpgsqlCommand(
                """
                UPDATE blueprint.blueprint_compilation_artifacts
                SET "StagedTerminologyJson" = replace("StagedTerminologyJson", '"Display":"Female"', '"Display":"Female (Tampered)"')
                WHERE "BuildId" = @id
                """,
                conn,
                tx))
            {
                updateCmd.Parameters.AddWithValue("id", build.BuildId);
                int rows = await updateCmd.ExecuteNonQueryAsync(Ct);
                rows.Should().Be(1);
            }

            await tx.CommitAsync(Ct);
        }

        HttpResponseMessage promoteResp = await SendPromoteRequestAsync(
            host, client, lead, clinicalTenant, build.BuildId, "Attempt promote after SQL tamper on StagedTerminologyJson");
        string promoteBody = await promoteResp.Content.ReadAsStringAsync(Ct);

        promoteResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity, promoteBody);
        promoteBody.Should().Contain("BLUEPRINT.ARTIFACT_INTEGRITY_MISMATCH");

        (await CountCodeSystemVersionsAsync(connection, tenantId.Value)).Should().Be(0, "tampered staged terminology must register nothing in Core Kernel");
        (await CountProtocolVersionsAsync(connection, tenantId.Value)).Should().Be(0, "tampered staged terminology must write no promoted draft");
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-SEM-1")]
    public async Task Scenario9b_NullStagedTerminologySha256AndEditedReleasedOn_RejectedAtPromotionWith422AndZeroSideEffects()
    {
        database.SkipIfUnavailable();
        string connection = database.AdminDatabaseConnectionString!;
        string appConnection = database.ConnectionString!;
        await MigrateSchemasAsync(connection, appConnection, Ct);

        await using SingleProductTestHost host = await StartHostAsync(appConnection);
        var (tenantId, studyId) = await SeedTenantAndStudyAsync(host, "s9b");

        var clinicalTenant = new ClinicalTenantId(tenantId.Value);
        var clinicalStudy = new ClinicalStudyId(studyId.Value);
        GatewayIdentity lead = CreateLeadIdentity(host, clinicalTenant, "term-s9b-lead", clinicalStudy);
        using HttpClient client = host.CreateSignedClient(lead);

        BlueprintCompilationArtifact build = await CompileAsync(
            client, clinicalTenant, clinicalStudy, "v1.0", UsdmWithSponsorCodelistV1, "usdm_json", "tamper-null-sha.usdm.json");

        // Simulate a direct DB edit that NULLs StagedTerminologySha256 on a post-migration build and changes ReleasedOn in StagedTerminologyJson.
        await using (var conn = new NpgsqlConnection(connection))
        {
            await conn.OpenAsync(Ct);
            await using NpgsqlTransaction tx = await conn.BeginTransactionAsync(Ct);
            await using (var bypassCmd = new NpgsqlCommand("SET LOCAL session_replication_role = 'replica';", conn, tx))
            {
                await bypassCmd.ExecuteNonQueryAsync(Ct);
            }

            await using (var nullShaCmd = new NpgsqlCommand(
                """
                UPDATE blueprint.blueprint_protocol_builds
                SET "StagedTerminologySha256" = NULL
                WHERE "Id" = @id
                """,
                conn,
                tx))
            {
                nullShaCmd.Parameters.AddWithValue("id", build.BuildId);
                (await nullShaCmd.ExecuteNonQueryAsync(Ct)).Should().Be(1);
            }

            await using (var editReleaseCmd = new NpgsqlCommand(
                """
                UPDATE blueprint.blueprint_compilation_artifacts
                SET "StagedTerminologyJson" = regexp_replace("StagedTerminologyJson", '"ReleasedOn":"[0-9]{4}-[0-9]{2}-[0-9]{2}"', '"ReleasedOn":"2020-01-01"')
                WHERE "BuildId" = @id
                """,
                conn,
                tx))
            {
                editReleaseCmd.Parameters.AddWithValue("id", build.BuildId);
                (await editReleaseCmd.ExecuteNonQueryAsync(Ct)).Should().Be(1);
            }

            await tx.CommitAsync(Ct);
        }

        HttpResponseMessage promoteResp = await SendPromoteRequestAsync(
            host, client, lead, clinicalTenant, build.BuildId, "Attempt promote after nulling StagedTerminologySha256 and editing ReleasedOn");
        string promoteBody = await promoteResp.Content.ReadAsStringAsync(Ct);

        promoteResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity, promoteBody);
        promoteBody.Should().Contain("BLUEPRINT.ARTIFACT_INTEGRITY_MISMATCH");

        (await CountCodeSystemVersionsAsync(connection, tenantId.Value)).Should().Be(0, "null checksum + edited ReleasedOn must register nothing in Core Kernel");
        (await CountProtocolVersionsAsync(connection, tenantId.Value)).Should().Be(0, "null checksum + edited ReleasedOn must write no promoted draft");
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-SEM-1")]
    [KernelRule("K-PROT-2")]
    public async Task Scenario10_RetryAfterPartialFailure_ReusesRegisteredVersionWithoutDuplicateWritesOrAuditEvents()
    {
        database.SkipIfUnavailable();
        string connection = database.AdminDatabaseConnectionString!;
        string appConnection = database.ConnectionString!;
        await MigrateSchemasAsync(connection, appConnection, Ct);

        var toggleAuthorizer = new ToggleDenyAuthorizer(typeof(ImportProtocolDraft), typeof(CreateProtocolDraft))
        {
            DenyActive = true,
        };
        await using SingleProductTestHost host = await StartHostAsync(appConnection, toggleAuthorizer);
        var (tenantId, studyId) = await SeedTenantAndStudyAsync(host, "s10");

        var clinicalTenant = new ClinicalTenantId(tenantId.Value);
        var clinicalStudy = new ClinicalStudyId(studyId.Value);
        GatewayIdentity lead = CreateLeadIdentity(host, clinicalTenant, "term-s10-lead", clinicalStudy);
        using HttpClient client = host.CreateSignedClient(lead);

        BlueprintCompilationArtifact build = await CompileAsync(
            client, clinicalTenant, clinicalStudy, "v1.0", UsdmWithSponsorCodelistV1, "usdm_json", "retry.usdm.json");

        // Attempt 1: terminology registers in Core Kernel, then protocol draft write fails closed.
        HttpResponseMessage firstAttempt = await SendPromoteRequestAsync(
            host, client, lead, clinicalTenant, build.BuildId, "First promotion attempt failing at draft write");
        firstAttempt.StatusCode.Should().Be(HttpStatusCode.Forbidden, await firstAttempt.Content.ReadAsStringAsync(Ct));

        (await CountCodeSystemVersionsAsync(connection, tenantId.Value)).Should().Be(1,
            "correctly registered terminology remains in Core Kernel after a later protocol draft write failure");
        (await CountProtocolVersionsAsync(connection, tenantId.Value)).Should().Be(0);
        int terminologyAuditAfterFirstAttempt = await CountKernelTerminologyAuditRowsAsync(connection, tenantId.Value);
        terminologyAuditAfterFirstAttempt.Should().Be(2, "1 CodeSystem + 1 CodeSystemVersion audit event recorded on first attempt");

        // Attempt 2: retry succeeds and reuses the registered terminology without duplicate writes or duplicate audit events.
        toggleAuthorizer.DenyActive = false;
        BlueprintPromotionResult secondAttempt = await PromoteAsync(
            host, client, lead, clinicalTenant, build.BuildId, "Retry promotion after transient draft failure");
        secondAttempt.AlreadyPromoted.Should().BeFalse();

        await SubmitProtocolForReviewAsync(host, tenantId, ProtocolVersionId.FromGuid(secondAttempt.KernelProtocolVersionId), "term-s10-lead");

        (await CountCodeSystemVersionsAsync(connection, tenantId.Value)).Should().Be(1, "retry must reuse the registered version without creating duplicates");
        (await CountProtocolVersionsAsync(connection, tenantId.Value)).Should().Be(1);
        (await CountKernelTerminologyAuditRowsAsync(connection, tenantId.Value)).Should().Be(
            terminologyAuditAfterFirstAttempt,
            "retry must reuse the registered terminology without emitting duplicate Core Kernel audit events");
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-SEM-1")]
    public async Task Scenario11_MissingCodelistInRegisteredCdiscVersion_FailsClosedWith422AndStagesNothing()
    {
        database.SkipIfUnavailable();
        string connection = database.AdminDatabaseConnectionString!;
        string appConnection = database.ConnectionString!;
        await MigrateSchemasAsync(connection, appConnection, Ct);

        await using SingleProductTestHost host = await StartHostAsync(appConnection);
        var (tenantId, studyId) = await SeedTenantAndStudyAsync(host, "s11");

        // Pre-register CDISC SDTM CT 2024-09-27 with codes F/M under OTHER and Y/N under NY, but WITHOUT codelist SEX.
        CodeSystemId csId = CodeSystemId.New();
        CodeSystemVersionId csvId = CodeSystemVersionId.New();
        using (IServiceScope seedScope = host.Services.CreateScope())
        {
            seedScope.ServiceProvider.GetRequiredService<ServiceActorScope>().Actor = Actor.Person("term-s11-admin");
            IKernelCommandSender sender = seedScope.ServiceProvider.GetRequiredService<IKernelCommandSender>();
            (await sender.SendAsync(
                new RegisterCodeSystem(tenantId, csId, KnownCodeSystems.SdtmCt, "CDISC SDTM CT", "CDISC", LicenseClass.Open, $"reg-s11-{csId.Value:N}", "Seed SDTM CT"),
                cancellationToken: Ct)).IsSuccess.Should().BeTrue();
            (await sender.SendAsync(
                new ImportCodeSystemVersion(
                    tenantId,
                    csvId,
                    csId,
                    "2024-09-27",
                    new DateOnly(2024, 9, 27),
                    new TerminologyPackage("4444444444444444444444444444444444444444444444444444444444444444", "sdtmct-2024-09-27.json", KnownCodeSystems.SdtmCt, 256, "application/json"),
                    [
                        new CodeSystemEntryData("F", "Female", GroupCode: "OTHER", SubmissionValue: "F"),
                        new CodeSystemEntryData("M", "Male", GroupCode: "OTHER", SubmissionValue: "M"),
                        new CodeSystemEntryData("Y", "Yes", GroupCode: "NY", SubmissionValue: "Y"),
                        new CodeSystemEntryData("N", "No", GroupCode: "NY", SubmissionValue: "N"),
                    ],
                    $"imp-s11-{csvId.Value:N}",
                    "Seed SDTM CT without SEX codelist"),
                cancellationToken: Ct)).IsSuccess.Should().BeTrue();
        }

        var clinicalTenant = new ClinicalTenantId(tenantId.Value);
        var clinicalStudy = new ClinicalStudyId(studyId.Value);
        GatewayIdentity lead = CreateLeadIdentity(host, clinicalTenant, "term-s11-lead", clinicalStudy);
        using HttpClient client = host.CreateSignedClient(lead);

        // 1. Compile requesting SEX codelist with entries (even though F/M exist in OTHER): must fail with 422, never bind unrestricted.
        HttpResponseMessage resp = await client.PostAsJsonAsync(
            "/api/v1/blueprint/compilations",
            new BlueprintCompilationRequest(clinicalTenant, clinicalStudy, "v1.0", UsdmWithSexCodelistV1, [], [], "Compile missing SEX codelist with entries", "usdm_json", "missing-cl.usdm.json"),
            SnakeCaseJson,
            Ct);
        string body = await resp.Content.ReadAsStringAsync(Ct);
        resp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity, body);
        body.Should().Contain("BLUEPRINT.TERMINOLOGY_UNREGISTERED");
        body.Should().Contain("C66731");
        body.Should().Contain("2024-09-27");

        // 2. Compile ODM ExternalCodeList requesting SEX codelist WITHOUT inline entries: must also fail with 422, never bind unrestricted.
        string odmMissingCodelistNoEntries = BuildOdmWithExternalSexCodelist();
        HttpResponseMessage noEntriesResp = await client.PostAsJsonAsync(
            "/api/v1/blueprint/compilations",
            new BlueprintCompilationRequest(clinicalTenant, clinicalStudy, "v1.0", odmMissingCodelistNoEntries, [], [], "Compile missing SEX codelist without entries", "odm_xml", "missing-cl-no-entries.odm.xml"),
            SnakeCaseJson,
            Ct);
        string noEntriesBody = await noEntriesResp.Content.ReadAsStringAsync(Ct);
        noEntriesResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity, noEntriesBody);
        noEntriesBody.Should().Contain("BLUEPRINT.TERMINOLOGY_UNREGISTERED");
        noEntriesBody.Should().Contain("SEX");
        noEntriesBody.Should().Contain("2024-09-27");

        (await CountBlueprintArtifactsAsync(connection, tenantId.Value)).Should().Be(0, "missing codelist compile must stage nothing");
        (await CountCodeSystemVersionsAsync(connection, tenantId.Value)).Should().Be(1, "missing codelist compile must register nothing new");
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-SEM-1")]
    [KernelRule("K-PROT-2")]
    public async Task Scenario12_PromotedItemBoundWithCodelist_RejectsValidCodeFromAnotherCodelistInRecordCollectedValues()
    {
        database.SkipIfUnavailable();
        string connection = database.AdminDatabaseConnectionString!;
        string appConnection = database.ConnectionString!;
        await MigrateSchemasAsync(connection, appConnection, Ct);

        await using SingleProductTestHost host = await StartHostAsync(appConnection);
        var (tenantId, studyId) = await SeedTenantAndStudyAsync(host, "s12");

        // Pre-register CDISC SDTM CT 2024-09-27 with BOTH SEX (F, M) and NY (Y, N) codelists.
        CodeSystemId csId = CodeSystemId.New();
        CodeSystemVersionId csvId = CodeSystemVersionId.New();
        using (IServiceScope seedScope = host.Services.CreateScope())
        {
            seedScope.ServiceProvider.GetRequiredService<ServiceActorScope>().Actor = Actor.Person("term-s12-admin");
            IKernelCommandSender sender = seedScope.ServiceProvider.GetRequiredService<IKernelCommandSender>();
            (await sender.SendAsync(
                new RegisterCodeSystem(tenantId, csId, KnownCodeSystems.SdtmCt, "CDISC SDTM CT", "CDISC", LicenseClass.Open, $"reg-s12-{csId.Value:N}", "Seed SDTM CT"),
                cancellationToken: Ct)).IsSuccess.Should().BeTrue();
            (await sender.SendAsync(
                new ImportCodeSystemVersion(
                    tenantId,
                    csvId,
                    csId,
                    "2024-09-27",
                    new DateOnly(2024, 9, 27),
                    new TerminologyPackage("5555555555555555555555555555555555555555555555555555555555555555", "sdtmct-2024-09-27.json", KnownCodeSystems.SdtmCt, 256, "application/json"),
                    [
                        new CodeSystemEntryData("F", "Female", GroupCode: "C66731", SubmissionValue: "F"),
                        new CodeSystemEntryData("M", "Male", GroupCode: "C66731", SubmissionValue: "M"),
                        new CodeSystemEntryData("Y", "Yes", GroupCode: "NY", SubmissionValue: "Y"),
                        new CodeSystemEntryData("N", "No", GroupCode: "NY", SubmissionValue: "N"),
                    ],
                    $"imp-s12-{csvId.Value:N}",
                    "Seed SDTM CT with SEX and NY"),
                cancellationToken: Ct)).IsSuccess.Should().BeTrue();
        }

        var clinicalTenant = new ClinicalTenantId(tenantId.Value);
        var clinicalStudy = new ClinicalStudyId(studyId.Value);
        GatewayIdentity lead = CreateLeadIdentity(host, clinicalTenant, "term-s12-lead", clinicalStudy);
        using HttpClient client = host.CreateSignedClient(lead);

        BlueprintCompilationArtifact compiled = await CompileAsync(
            client, clinicalTenant, clinicalStudy, "v1.0", UsdmWithSexCodelistV1, "usdm_json", "sex-enforced.usdm.json");
        BlueprintPromotionResult promoted = await PromoteAsync(
            host, client, lead, clinicalTenant, compiled.BuildId, "Promote protocol bound to SEX codelist");
        ProtocolVersionId pvId = ProtocolVersionId.FromGuid(promoted.KernelProtocolVersionId);

        IClock clock = host.Services.GetRequiredService<IClock>();

        // Submit, attest, approve, and make protocol version effective.
        CommandResult<ProtocolVersionState> submitted = await SendKernelAsync(
            host,
            "term-s12-exec",
            new SubmitProtocolVersionForReview(tenantId, pvId, $"sub-s12-{pvId.Value:N}", "Submit promoted protocol for review"));
        submitted.IsSuccess.Should().BeTrue(submitted.Error?.Message);

        AttestationId approvalAttestationId = AttestationId.New();
        CommandResult<AttestationId> attested = await SendKernelAsync(
            host,
            "term-s12-exec",
            new Attest(
                tenantId,
                approvalAttestationId,
                AttestationMeaning.Approved,
                new AttestationTarget(AttestationTarget.ProtocolVersionKind, submitted.Value!.ProtocolVersionId.Value, submitted.Value.ContentHash!),
                clock.UtcNow.AddMinutes(-1),
                "pwd+otp",
                $"att-s12-{pvId.Value:N}",
                "Attest protocol version approval"));
        attested.IsSuccess.Should().BeTrue(attested.Error?.Message);

        CommandResult<ProtocolVersionState> approved = await SendKernelAsync(
            host,
            "term-s12-exec",
            new ApproveProtocolVersion(tenantId, pvId, approvalAttestationId, $"app-s12-{pvId.Value:N}", "Approve promoted protocol version"));
        approved.IsSuccess.Should().BeTrue(approved.Error?.Message);

        ArtifactId irbArtifactId = ArtifactId.New();
        ArtifactVersionId irbVersionId = ArtifactVersionId.New();
        CommandResult<ArtifactState> irb = await SendKernelAsync(
            host,
            "term-s12-exec",
            new RegisterArtifact(
                tenantId,
                irbArtifactId,
                irbVersionId,
                ArtifactKind.EthicsApproval,
                studyId,
                "IRB Approval",
                new ArtifactContent(ContentHash.OfBytes("irb-s12"u8), 64, "application/pdf", "s3://etmf/irb-s12.pdf"),
                $"irb-s12-{irbArtifactId.Value:N}",
                "Seed IRB approval artifact for effectivity"));
        irb.IsSuccess.Should().BeTrue(irb.Error?.Message);

        DateTimeOffset tEffective = clock.UtcNow.AddMinutes(-10);
        EffectivityId effId = EffectivityId.New();
        CommandResult<EffectivityState> declared = await SendKernelAsync(
            host,
            "term-s12-exec",
            new DeclareEffectivity(tenantId, effId, pvId, EffectivityScope.Study(), tEffective, $"deff-s12-{effId.Value:N}", "Declare study-wide protocol effectivity"));
        declared.IsSuccess.Should().BeTrue(declared.Error?.Message);
        CommandResult<EffectivityState> activated = await SendKernelAsync(
            host,
            "term-s12-exec",
            new ChangeEffectivityStatus(tenantId, effId, EffectivityStatus.Effective, tEffective.AddMinutes(1), [irb.Value!.LatestVersionId], $"ceff-s12-{effId.Value:N}", "Activate protocol effectivity"));
        activated.IsSuccess.Should().BeTrue(activated.Error?.Message);

        // Register site, enroll participant, and open collection instance for the promoted Demographics spec.
        OrganizationId instId = OrganizationId.New();
        SiteId siteId = SiteId.New();
        StudySiteId studySiteId = StudySiteId.New();
        (await SendKernelAsync(host, "term-s12-exec", new RegisterOrganization(tenantId, instId, "INST-S12", "S12 Medical Center", OrganizationKind.SiteInstitution, $"inst-s12-{instId.Value:N}", "Register site institution"))).IsSuccess.Should().BeTrue();
        (await SendKernelAsync(host, "term-s12-exec", new RegisterSite(tenantId, siteId, instId, "SITE-S12", "Site S12", "US", $"site-s12-{siteId.Value:N}", "Register clinical site"))).IsSuccess.Should().BeTrue();
        (await SendKernelAsync(host, "term-s12-exec", new LinkSiteToStudy(tenantId, studySiteId, studyId, siteId, $"link-s12-{studySiteId.Value:N}", "Link clinical site to study"))).IsSuccess.Should().BeTrue();
        (await SendKernelAsync(host, "term-s12-exec", new ActivateStudySite(tenantId, studySiteId, $"act-s12-{studySiteId.Value:N}", "Activate study site for enrollment"))).IsSuccess.Should().BeTrue();

        ParticipantId participantId = ParticipantId.New();
        EnrollmentId enrollmentId = EnrollmentId.New();
        DateTimeOffset tCollect = clock.UtcNow.AddMinutes(-1);
        (await SendKernelAsync(host, "term-s12-exec", new RegisterParticipant(tenantId, participantId, $"part-s12-{participantId.Value:N}", "Register study participant"))).IsSuccess.Should().BeTrue();
        (await SendKernelAsync(host, "term-s12-exec", new ScreenParticipant(tenantId, enrollmentId, participantId, studySiteId, SubjectCode.From("S12-001"), tCollect.AddMinutes(-1), $"scr-s12-{enrollmentId.Value:N}", "Screen participant at site"))).IsSuccess.Should().BeTrue();
        (await SendKernelAsync(host, "term-s12-exec", new ChangeEnrollmentStatus(tenantId, enrollmentId, EnrollmentStatus.Enrolled, tCollect, $"enr-s12-{enrollmentId.Value:N}", "Enroll screened participant"))).IsSuccess.Should().BeTrue();

        // Read the promoted protocol design to get the exact CollectionSpecId and Sex CollectionItem Id.
        string promotedContent = await ReadProtocolVersionContentAsync(connection, pvId.Value);
        ProtocolDesign design = ProtocolDesignDocument.Read(promotedContent).Design!;
        CollectionSpec spec = design.CollectionSpecs.Single();
        CollectionItem sexItem = spec.Items.Single();
        sexItem.Terminology.Should().Be(new TerminologyBinding(csvId, "C66731"));

        CollectionInstanceId colId = CollectionInstanceId.New();
        CommandResult<CollectionInstanceState> opened = await SendKernelAsync(
            host,
            "term-s12-exec",
            new OpenCollectionInstance(tenantId, colId, enrollmentId, spec.Id, PlannedActivityId: null, tCollect, $"open-s12-{colId.Value:N}", "Open Demographics form"));
        opened.IsSuccess.Should().BeTrue(opened.Error?.Message);

        // 1. A valid code ("Y") from ANOTHER codelist ("NY") in the SAME CodeSystemVersionId MUST be rejected.
        CommandResult<CollectedValuesState> rejected = await SendKernelAsync(
            host,
            "term-s12-exec",
            new RecordCollectedValues(
                tenantId,
                colId,
                enrollmentId,
                [new CollectedValue(sexItem.Id, new CodedValue(csvId, "Y"), 0, ObservationId.New(), tCollect)],
                $"rec-bad-s12-{colId.Value:N}",
                "Attempt to store NY code Y into SEX item"));
        rejected.IsSuccess.Should().BeFalse("item bound to SEX codelist must reject valid code 'Y' from codelist NY");
        rejected.Error.Should().NotBeNull();
        rejected.Error!.Code.Should().Be(CollectionErrors.ValuesInvalid.Code);
        rejected.Error.HttpStatus.Should().Be(StatusCodes.Status422UnprocessableEntity);
        rejected.Error.Errors.Should().ContainKey(sexItem.Id);
        rejected.Error.Errors![sexItem.Id].Should().ContainSingle(msg => msg.Contains("C66731", StringComparison.Ordinal));

        // 2. A valid code ("F") from the bound codelist ("C66731") MUST succeed.
        CommandResult<CollectedValuesState> accepted = await SendKernelAsync(
            host,
            "term-s12-exec",
            new RecordCollectedValues(
                tenantId,
                colId,
                enrollmentId,
                [new CollectedValue(sexItem.Id, new CodedValue(csvId, "F"), 0, ObservationId.New(), tCollect)],
                $"rec-ok-s12-{colId.Value:N}",
                "Store valid SEX code F"));
        accepted.IsSuccess.Should().BeTrue(accepted.Error?.Message);
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-SEM-1")]
    public async Task Scenario13_MissingCodelistInRegisteredNonStandardSystemWithNoEntries_FailsClosedWith422AndStagesNothing()
    {
        database.SkipIfUnavailable();
        string connection = database.AdminDatabaseConnectionString!;
        string appConnection = database.ConnectionString!;
        await MigrateSchemasAsync(connection, appConnection, Ct);

        await using SingleProductTestHost host = await StartHostAsync(appConnection);
        var (tenantId, studyId) = await SeedTenantAndStudyAsync(host, "s13");

        const string sponsorSystemUri = "https://sponsor.example.org/terminology/custom";
        CodeSystemId csId = CodeSystemId.New();
        CodeSystemVersionId csvId = CodeSystemVersionId.New();
        using (IServiceScope seedScope = host.Services.CreateScope())
        {
            seedScope.ServiceProvider.GetRequiredService<ServiceActorScope>().Actor = Actor.Person("term-s13-admin");
            IKernelCommandSender sender = seedScope.ServiceProvider.GetRequiredService<IKernelCommandSender>();
            (await sender.SendAsync(
                new RegisterCodeSystem(tenantId, csId, sponsorSystemUri, "Sponsor Custom Terminology", "Sponsor", LicenseClass.Open, $"reg-s13-{csId.Value:N}", "Seed sponsor custom terminology"),
                cancellationToken: Ct)).IsSuccess.Should().BeTrue();
            (await sender.SendAsync(
                new ImportCodeSystemVersion(
                    tenantId,
                    csvId,
                    csId,
                    "v1",
                    new DateOnly(2026, 1, 15),
                    new TerminologyPackage("6666666666666666666666666666666666666666666666666666666666666666", "sponsor-custom-v1.json", sponsorSystemUri, 128, "application/json"),
                    [
                        new CodeSystemEntryData("A", "Alpha", GroupCode: "OTHER", SubmissionValue: "A"),
                        new CodeSystemEntryData("B", "Beta", GroupCode: "OTHER", SubmissionValue: "B"),
                    ],
                    $"imp-s13-{csvId.Value:N}",
                    "Seed sponsor custom terminology without MISSING_CL"),
                cancellationToken: Ct)).IsSuccess.Should().BeTrue();
        }

        var clinicalTenant = new ClinicalTenantId(tenantId.Value);
        var clinicalStudy = new ClinicalStudyId(studyId.Value);
        GatewayIdentity lead = CreateLeadIdentity(host, clinicalTenant, "term-s13-lead", clinicalStudy);
        using HttpClient client = host.CreateSignedClient(lead);

        string odmMissingSponsorCodelist = BuildOdmWithExternalCodelist("MISSING_CL", sponsorSystemUri, "v1");
        HttpResponseMessage resp = await client.PostAsJsonAsync(
            "/api/v1/blueprint/compilations",
            new BlueprintCompilationRequest(clinicalTenant, clinicalStudy, "v1.0", odmMissingSponsorCodelist, [], [], "Compile missing sponsor codelist without entries", "odm_xml", "missing-sponsor-cl.odm.xml"),
            SnakeCaseJson,
            Ct);
        string body = await resp.Content.ReadAsStringAsync(Ct);

        resp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity, body);
        body.Should().Contain("BLUEPRINT.TERMINOLOGY_UNREGISTERED");
        body.Should().Contain("MISSING_CL");
        body.Should().Contain("v1");

        (await CountBlueprintArtifactsAsync(connection, tenantId.Value)).Should().Be(0, "missing codelist in registered non-standard system must stage nothing");
        (await CountCodeSystemVersionsAsync(connection, tenantId.Value)).Should().Be(1, "missing codelist compile must register nothing new");
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-SEM-1")]
    [KernelRule("K-SCOPE-1")]
    public async Task Scenario14_AddBlueprintStagedTerminologySha256Migration_BackfillsExistingBuildUnderNoBypassRlsSchemaOwnerAndPromotes()
    {
        database.SkipIfUnavailable();
        var adminBaseBuilder = new NpgsqlConnectionStringBuilder(database.AdminDatabaseConnectionString!);
        string suffix = Guid.NewGuid().ToString("N")[..12];
        string isolatedDbName = $"bp_mig_{suffix}";
        string ownerRole = $"bp_owner_{suffix}";
        string appRole = $"bp_app_{suffix}";
        string rolePassword = $"Pw_{suffix}_1!";

        var serverAdminBuilder = new NpgsqlConnectionStringBuilder(adminBaseBuilder.ConnectionString)
        {
            Database = "postgres",
        };
        var isolatedAdminBuilder = new NpgsqlConnectionStringBuilder(adminBaseBuilder.ConnectionString)
        {
            Database = isolatedDbName,
        };
        var ownerBuilder = new NpgsqlConnectionStringBuilder(isolatedAdminBuilder.ConnectionString)
        {
            Username = ownerRole,
            Password = rolePassword,
        };
        var appBuilder = new NpgsqlConnectionStringBuilder(isolatedAdminBuilder.ConnectionString)
        {
            Username = appRole,
            Password = rolePassword,
        };

        await using (var serverConn = new NpgsqlConnection(serverAdminBuilder.ConnectionString))
        {
            await serverConn.OpenAsync(Ct);
            await using (var createRolesCmd = new NpgsqlCommand(
                $"""
                CREATE ROLE "{ownerRole}" LOGIN PASSWORD '{rolePassword}' NOSUPERUSER NOCREATEDB NOCREATEROLE NOBYPASSRLS;
                CREATE ROLE "{appRole}" LOGIN PASSWORD '{rolePassword}' NOSUPERUSER NOCREATEDB NOCREATEROLE NOBYPASSRLS;
                """,
                serverConn))
            {
                await createRolesCmd.ExecuteNonQueryAsync(Ct);
            }

            await using var createDbCmd = new NpgsqlCommand($"""CREATE DATABASE "{isolatedDbName}";""", serverConn);
            await createDbCmd.ExecuteNonQueryAsync(Ct);
        }

        try
        {
            await KernelDatabase.MigrateAsync(isolatedAdminBuilder.ConnectionString, Ct);
            await BlueprintPostgresFixture.MigrateCoreSchemasAsync(isolatedAdminBuilder.ConnectionString, Ct);

            await using (var initConn = new NpgsqlConnection(isolatedAdminBuilder.ConnectionString))
            {
                await initConn.OpenAsync(Ct);
                await using var schemaCmd = new NpgsqlCommand(
                    $"""
                    GRANT CONNECT ON DATABASE "{isolatedDbName}" TO "{ownerRole}", "{appRole}";
                    CREATE SCHEMA blueprint AUTHORIZATION "{ownerRole}";
                    GRANT USAGE ON SCHEMA "kernel" TO "{ownerRole}";
                    GRANT EXECUTE ON ALL FUNCTIONS IN SCHEMA "kernel" TO "{ownerRole}";
                    """,
                    initConn);
                await schemaCmd.ExecuteNonQueryAsync(Ct);
            }

            DbContextOptions<BlueprintDbContext> ownerBpOptions = new DbContextOptionsBuilder<BlueprintDbContext>()
                .UseNpgsql(ownerBuilder.ConnectionString, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", BlueprintDbContext.BlueprintSchemaName))
                .Options;

            // Migrate Blueprint schema as the NOSUPERUSER NOBYPASSRLS schema owner so it owns all tables.
            await using (var initialOwnerDb = new BlueprintDbContext(ownerBpOptions))
            {
                await initialOwnerDb.Database.MigrateAsync(Ct);
            }

            await using (var grantConn = new NpgsqlConnection(isolatedAdminBuilder.ConnectionString))
            {
                await grantConn.OpenAsync(Ct);
                await using var grantCmd = new NpgsqlCommand(
                    $"""
                    GRANT USAGE ON SCHEMA "kernel", "core", "blueprint", "identity_vault" TO "{appRole}";
                    GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA "kernel" TO "{appRole}";
                    GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA "core" TO "{appRole}";
                    GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA "blueprint" TO "{appRole}";
                    GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA "identity_vault" TO "{appRole}";
                    GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA "kernel" TO "{appRole}";
                    GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA "core" TO "{appRole}";
                    GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA "blueprint" TO "{appRole}";
                    GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA "identity_vault" TO "{appRole}";
                    GRANT EXECUTE ON ALL FUNCTIONS IN SCHEMA "kernel" TO "{appRole}";
                    GRANT EXECUTE ON ALL FUNCTIONS IN SCHEMA "core" TO "{appRole}";
                    GRANT EXECUTE ON ALL FUNCTIONS IN SCHEMA "blueprint" TO "{appRole}";
                    GRANT EXECUTE ON ALL FUNCTIONS IN SCHEMA "identity_vault" TO "{appRole}";
                    """,
                    grantConn);
                await grantCmd.ExecuteNonQueryAsync(Ct);
            }

            // Compile a genuine build in this isolated DB so we have an authentic build + staged terminology artifact.
            TenantId tenantId;
            StudyId studyId;
            BlueprintCompilationArtifact build;
            await using (SingleProductTestHost compileHost = await StartHostAsync(appBuilder.ConnectionString))
            {
                (tenantId, studyId) = await SeedTenantAndStudyAsync(compileHost, "s14");
                var clinicalTenant = new ClinicalTenantId(tenantId.Value);
                var clinicalStudy = new ClinicalStudyId(studyId.Value);
                GatewayIdentity lead = CreateLeadIdentity(compileHost, clinicalTenant, "term-s14-lead", clinicalStudy);
                using HttpClient client = compileHost.CreateSignedClient(lead);

                build = await CompileAsync(
                    client, clinicalTenant, clinicalStudy, "v1.0", UsdmWithSponsorCodelistV1, "usdm_json", "pre-migration.usdm.json");
            }

            // Roll back the checksum migration as the NOSUPERUSER NOBYPASSRLS schema owner so the DB is in
            // the exact pre-migration state (build + artifact exist, StagedTerminologySha256 column absent).
            await using (var rollbackOwnerDb = new BlueprintDbContext(ownerBpOptions))
            {
                await rollbackOwnerDb.GetService<IMigrator>()
                    .MigrateAsync("20261220232357_AddBlueprintStagedTerminologyJson", Ct); // pragma: allowlist secret
            }

            // Verify preconditions as the migration role with no tenant GUC set:
            // non-superuser, NOBYPASSRLS, table owner, FORCE RLS enabled, and 0 visible rows without tenant context.
            await using (var preCheckConn = new NpgsqlConnection(ownerBuilder.ConnectionString))
            {
                await preCheckConn.OpenAsync(Ct);

                await using (var roleCmd = new NpgsqlCommand(
                    "SELECT rolsuper, rolbypassrls FROM pg_roles WHERE rolname = current_user",
                    preCheckConn))
                await using (NpgsqlDataReader reader = await roleCmd.ExecuteReaderAsync(Ct))
                {
                    (await reader.ReadAsync(Ct)).Should().BeTrue();
                    reader.GetBoolean(0).Should().BeFalse("migration role must be NOSUPERUSER");
                    reader.GetBoolean(1).Should().BeFalse("migration role must be NOBYPASSRLS");
                }

                await using var hiddenCmd = new NpgsqlCommand(
                    "SELECT COUNT(*) FROM blueprint.blueprint_protocol_builds",
                    preCheckConn);
                Convert.ToInt32(await hiddenCmd.ExecuteScalarAsync(Ct)).Should().Be(
                    0,
                    "FORCE ROW LEVEL SECURITY must hide tenant rows from the NOBYPASSRLS table owner when no tenant GUC is set");
            }

            // Apply AddBlueprintStagedTerminologySha256 as the NOSUPERUSER NOBYPASSRLS schema owner with NO tenant GUC set.
            await using (var migrateOwnerDb = new BlueprintDbContext(ownerBpOptions))
            {
                await migrateOwnerDb.Database.MigrateAsync(Ct);
            }

            // Verify FORCE ROW LEVEL SECURITY was restored on both tables and the checksum was backfilled accurately.
            await using (var postCheckConn = new NpgsqlConnection(ownerBuilder.ConnectionString))
            {
                await postCheckConn.OpenAsync(Ct);

                await using (var rlsCmd = new NpgsqlCommand(
                    """
                    SELECT c.relname, c.relrowsecurity, c.relforcerowsecurity, pg_get_userbyid(c.relowner)
                    FROM pg_class c
                    JOIN pg_namespace n ON n.oid = c.relnamespace
                    WHERE n.nspname = 'blueprint'
                      AND c.relname IN ('blueprint_protocol_builds', 'blueprint_compilation_artifacts')
                    ORDER BY c.relname
                    """,
                    postCheckConn))
                await using (NpgsqlDataReader reader = await rlsCmd.ExecuteReaderAsync(Ct))
                {
                    var checkedTables = new List<string>();
                    while (await reader.ReadAsync(Ct))
                    {
                        string tableName = reader.GetString(0);
                        checkedTables.Add(tableName);
                        reader.GetBoolean(1).Should().BeTrue($"{tableName} must keep ENABLE ROW LEVEL SECURITY");
                        reader.GetBoolean(2).Should().BeTrue($"{tableName} must restore FORCE ROW LEVEL SECURITY after backfill");
                        reader.GetString(3).Should().Be(ownerRole);
                    }

                    checkedTables.Should().BeEquivalentTo("blueprint_compilation_artifacts", "blueprint_protocol_builds");
                }

                await using (var stillHiddenCmd = new NpgsqlCommand(
                    "SELECT COUNT(*) FROM blueprint.blueprint_protocol_builds",
                    postCheckConn))
                {
                    Convert.ToInt32(await stillHiddenCmd.ExecuteScalarAsync(Ct)).Should().Be(
                        0,
                        "FORCE ROW LEVEL SECURITY must still hide rows from the table owner after migration commits");
                }

                await using NpgsqlTransaction tenantTx = await postCheckConn.BeginTransactionAsync(Ct);
                await using (var setTenantCmd = new NpgsqlCommand(
                    "SELECT set_config('cadence.tenant_id', @t, true)",
                    postCheckConn,
                    tenantTx))
                {
                    setTenantCmd.Parameters.AddWithValue("t", tenantId.Value.ToString("D"));
                    await setTenantCmd.ExecuteNonQueryAsync(Ct);
                }

                await using (var verifyShaCmd = new NpgsqlCommand(
                    """
                    SELECT b."StagedTerminologySha256", a."StagedTerminologyJson"
                    FROM blueprint.blueprint_protocol_builds AS b
                    JOIN blueprint.blueprint_compilation_artifacts AS a
                      ON a."BuildId" = b."Id" AND a.tenant_id = b.tenant_id
                    WHERE b."Id" = @id
                    """,
                    postCheckConn,
                    tenantTx))
                {
                    verifyShaCmd.Parameters.AddWithValue("id", build.BuildId);
                    await using NpgsqlDataReader reader = await verifyShaCmd.ExecuteReaderAsync(Ct);
                    (await reader.ReadAsync(Ct)).Should().BeTrue();
                    (await reader.IsDBNullAsync(0, Ct)).Should().BeFalse("migration must backfill StagedTerminologySha256 under NOBYPASSRLS schema owner");
                    string backfilledSha = reader.GetString(0);
                    string stagedJson = reader.GetString(1);
                    string expectedSha = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(stagedJson)));
                    backfilledSha.Should().Be(expectedSha);
                }

                await tenantTx.CommitAsync(Ct);
            }

            // Verify the backfilled build promotes cleanly and passes Core Kernel SubmitProtocolVersionForReview.
            await using SingleProductTestHost promoteHost = await StartHostAsync(appBuilder.ConnectionString);
            var promoteTenant = new ClinicalTenantId(tenantId.Value);
            var promoteStudy = new ClinicalStudyId(studyId.Value);
            GatewayIdentity promoteLead = CreateLeadIdentity(promoteHost, promoteTenant, "term-s14-promote", promoteStudy);
            using HttpClient promoteClient = promoteHost.CreateSignedClient(promoteLead);

            BlueprintPromotionResult promoted = await PromoteAsync(
                promoteHost, promoteClient, promoteLead, promoteTenant, build.BuildId, "Promote pre-migration build after NOBYPASSRLS backfill");
            promoted.AlreadyPromoted.Should().BeFalse();
            promoted.KernelProtocolVersionId.Should().NotBe(Guid.Empty);

            await SubmitProtocolForReviewAsync(
                promoteHost, tenantId, ProtocolVersionId.FromGuid(promoted.KernelProtocolVersionId), "term-s14-promote");
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await using var cleanupConn = new NpgsqlConnection(serverAdminBuilder.ConnectionString);
            await cleanupConn.OpenAsync(Ct);
            await using (var termCmd = new NpgsqlCommand(
                """
                SELECT pg_terminate_backend(pid)
                FROM pg_stat_activity
                WHERE datname = @db AND pid <> pg_backend_pid();
                """,
                cleanupConn))
            {
                termCmd.Parameters.AddWithValue("db", isolatedDbName);
                await termCmd.ExecuteNonQueryAsync(Ct);
            }

            await using (var dropDbCmd = new NpgsqlCommand($"""DROP DATABASE IF EXISTS "{isolatedDbName}";""", cleanupConn))
            {
                await dropDbCmd.ExecuteNonQueryAsync(Ct);
            }

            await using var dropRolesCmd = new NpgsqlCommand(
                $"""
                DROP ROLE IF EXISTS "{appRole}";
                DROP ROLE IF EXISTS "{ownerRole}";
                """,
                cleanupConn);
            await dropRolesCmd.ExecuteNonQueryAsync(Ct);
        }
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-SEM-1")]
    [KernelRule("K-PROT-2")]
    public async Task Scenario15_UnmodifiedCdiscUsdm4Full1Fixture_CompilesPromotesAndEnforcesSubsetOnRecordAndCorrection()
    {
        database.SkipIfUnavailable();
        string connection = database.AdminDatabaseConnectionString!;
        string appConnection = database.ConnectionString!;
        await MigrateSchemasAsync(connection, appConnection, Ct);

        await using SingleProductTestHost host = await StartHostAsync(appConnection);
        var (tenantId, studyId) = await SeedTenantAndStudyAsync(host, "s15");

        // Pre-register authoritative CDISC SDTM CT 2024-09-27 with the full C66731 (Sex) codelist (4 terms).
        CodeSystemId csId = CodeSystemId.New();
        CodeSystemVersionId csvId = CodeSystemVersionId.New();
        using (IServiceScope seedScope = host.Services.CreateScope())
        {
            seedScope.ServiceProvider.GetRequiredService<ServiceActorScope>().Actor = Actor.Person("term-s15-admin");
            IKernelCommandSender sender = seedScope.ServiceProvider.GetRequiredService<IKernelCommandSender>();
            (await sender.SendAsync(
                new RegisterCodeSystem(tenantId, csId, KnownCodeSystems.SdtmCt, "CDISC SDTM CT", "CDISC", LicenseClass.Open, $"reg-s15-{csId.Value:N}", "Seed SDTM CT"),
                cancellationToken: Ct)).IsSuccess.Should().BeTrue();
            (await sender.SendAsync(
                new ImportCodeSystemVersion(
                    tenantId,
                    csvId,
                    csId,
                    "2024-09-27",
                    new DateOnly(2024, 9, 27),
                    new TerminologyPackage("6666666666666666666666666666666666666666666666666666666666666666", "sdtmct-2024-09-27.json", KnownCodeSystems.SdtmCt, 512, "application/json"),
                    [
                        new CodeSystemEntryData("C16576", "Female", GroupCode: "C66731", SubmissionValue: "F"),
                        new CodeSystemEntryData("C17998", "Unknown", GroupCode: "C66731", SubmissionValue: "U"),
                        new CodeSystemEntryData("C20197", "Male", GroupCode: "C66731", SubmissionValue: "M"),
                        new CodeSystemEntryData("C45908", "Intersex", GroupCode: "C66731", SubmissionValue: "INTERSEX"),
                    ],
                    $"imp-s15-{csvId.Value:N}",
                    "Seed SDTM CT 2024-09-27 with full C66731 codelist"),
                cancellationToken: Ct)).IsSuccess.Should().BeTrue();
        }

        string fixturePath = Path.GetFullPath(
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "..", "tests", "fixtures", "usdm", "cdisc_usdm4_full_1.json"));
        string rawFixtureJson = await File.ReadAllTextAsync(fixturePath, Ct);

        var clinicalTenant = new ClinicalTenantId(tenantId.Value);
        var clinicalStudy = new ClinicalStudyId(studyId.Value);
        GatewayIdentity lead = CreateLeadIdentity(host, clinicalTenant, "term-s15-lead", clinicalStudy);
        using HttpClient client = host.CreateSignedClient(lead);

        BlueprintCompilationArtifact compiled = await CompileAsync(
            client, clinicalTenant, clinicalStudy, "v1.0", rawFixtureJson, "usdm_json", "cdisc_usdm4_full_1.json");
        compiled.ImportNotes.Should().Contain(n =>
            n.Contains("Activity_1.BiomedicalConcept_2", StringComparison.Ordinal)
            && n.Contains("DM.SEX -> C66731", StringComparison.Ordinal)
            && n.Contains("CDISC SDTMIG v3.4 / CDASHIG v2.3", StringComparison.Ordinal));
        (await ReadStagedVersionIdsFromBlueprintDbAsync(connection, compiled.BuildId)).Should().BeEmpty();

        BlueprintPromotionResult promoted = await PromoteAsync(
            host, client, lead, clinicalTenant, compiled.BuildId, "Promote unmodified CDISC USDM4 fixture with C66731 subset");
        ProtocolVersionId pvId = ProtocolVersionId.FromGuid(promoted.KernelProtocolVersionId);

        IClock clock = host.Services.GetRequiredService<IClock>();
        CommandResult<ProtocolVersionState> submitted = await SendKernelAsync(
            host, "term-s15-exec", new SubmitProtocolVersionForReview(tenantId, pvId, $"sub-s15-{pvId.Value:N}", "Submit promoted fixture protocol"));
        submitted.IsSuccess.Should().BeTrue(submitted.Error?.Message);

        AttestationId approvalAttestationId = AttestationId.New();
        (await SendKernelAsync(
            host,
            "term-s15-exec",
            new Attest(
                tenantId,
                approvalAttestationId,
                AttestationMeaning.Approved,
                new AttestationTarget(AttestationTarget.ProtocolVersionKind, submitted.Value!.ProtocolVersionId.Value, submitted.Value.ContentHash!),
                clock.UtcNow.AddMinutes(-1),
                "pwd+otp",
                $"att-s15-{pvId.Value:N}",
                "Attest fixture protocol approval"))).IsSuccess.Should().BeTrue();
        (await SendKernelAsync(
            host, "term-s15-exec", new ApproveProtocolVersion(tenantId, pvId, approvalAttestationId, $"app-s15-{pvId.Value:N}", "Approve fixture protocol"))).IsSuccess.Should().BeTrue();

        ArtifactId irbArtifactId = ArtifactId.New();
        ArtifactVersionId irbVersionId = ArtifactVersionId.New();
        CommandResult<ArtifactState> irb = await SendKernelAsync(
            host,
            "term-s15-exec",
            new RegisterArtifact(
                tenantId, irbArtifactId, irbVersionId, ArtifactKind.EthicsApproval, studyId, "IRB Approval",
                new ArtifactContent(ContentHash.OfBytes("irb-s15"u8), 64, "application/pdf", "s3://etmf/irb-s15.pdf"),
                $"irb-s15-{irbArtifactId.Value:N}", "Seed IRB approval"));
        irb.IsSuccess.Should().BeTrue(irb.Error?.Message);

        DateTimeOffset tEffective = clock.UtcNow.AddMinutes(-10);
        EffectivityId effId = EffectivityId.New();
        (await SendKernelAsync(host, "term-s15-exec", new DeclareEffectivity(tenantId, effId, pvId, EffectivityScope.Study(), tEffective, $"deff-s15-{effId.Value:N}", "Declare effectivity"))).IsSuccess.Should().BeTrue();
        (await SendKernelAsync(host, "term-s15-exec", new ChangeEffectivityStatus(tenantId, effId, EffectivityStatus.Effective, tEffective.AddMinutes(1), [irb.Value!.LatestVersionId], $"ceff-s15-{effId.Value:N}", "Activate effectivity"))).IsSuccess.Should().BeTrue();

        OrganizationId instId = OrganizationId.New();
        SiteId siteId = SiteId.New();
        StudySiteId studySiteId = StudySiteId.New();
        (await SendKernelAsync(host, "term-s15-exec", new RegisterOrganization(tenantId, instId, "INST-S15", "S15 Medical Center", OrganizationKind.SiteInstitution, $"inst-s15-{instId.Value:N}", "Register site institution"))).IsSuccess.Should().BeTrue();
        (await SendKernelAsync(host, "term-s15-exec", new RegisterSite(tenantId, siteId, instId, "SITE-S15", "Site S15", "US", $"site-s15-{siteId.Value:N}", "Register clinical site"))).IsSuccess.Should().BeTrue();
        CommandResult<StudySiteId> linked = await SendKernelAsync(host, "term-s15-exec", new LinkSiteToStudy(tenantId, studySiteId, studyId, siteId, $"link-s15-{studySiteId.Value:N}", "Link clinical site to study"));
        linked.IsSuccess.Should().BeTrue(linked.Error?.Message);
        (await SendKernelAsync(host, "term-s15-exec", new ActivateStudySite(tenantId, studySiteId, $"act-s15-{studySiteId.Value:N}", "Activate study site for enrollment"))).IsSuccess.Should().BeTrue();

        ParticipantId participantId = ParticipantId.New();
        EnrollmentId enrollmentId = EnrollmentId.New();
        DateTimeOffset tCollect = clock.UtcNow.AddMinutes(-1);
        (await SendKernelAsync(host, "term-s15-exec", new RegisterParticipant(tenantId, participantId, $"part-s15-{participantId.Value:N}", "Register participant"))).IsSuccess.Should().BeTrue();
        (await SendKernelAsync(host, "term-s15-exec", new ScreenParticipant(tenantId, enrollmentId, participantId, studySiteId, SubjectCode.From("S15-001"), tCollect.AddMinutes(-1), $"scr-s15-{enrollmentId.Value:N}", "Screen participant"))).IsSuccess.Should().BeTrue();
        (await SendKernelAsync(host, "term-s15-exec", new ChangeEnrollmentStatus(tenantId, enrollmentId, EnrollmentStatus.Enrolled, tCollect, $"enr-s15-{enrollmentId.Value:N}", "Enroll participant"))).IsSuccess.Should().BeTrue();

        string promotedContent = await ReadProtocolVersionContentAsync(connection, pvId.Value);
        ProtocolDesign design = ProtocolDesignDocument.Read(promotedContent).Design!;
        CollectionSpec spec = design.CollectionSpecs.Single(s => s.Items.Any(i => i.Id == "Activity_1.BiomedicalConcept_2"));
        CollectionItem sexItem = spec.Items.Single(i => i.Id == "Activity_1.BiomedicalConcept_2");
        sexItem.Terminology.Should().Be(new TerminologyBinding(csvId, "C66731", ["C16576", "C20197"]));

        CollectionInstanceId colId = CollectionInstanceId.New();
        (await SendKernelAsync(
            host, "term-s15-exec", new OpenCollectionInstance(tenantId, colId, enrollmentId, spec.Id, PlannedActivityId: null, tCollect, $"open-s15-{colId.Value:N}", "Open Activity_1"))).IsSuccess.Should().BeTrue();

        // 1. RecordCollectedValues rejects C17998 (Unknown) and C45908 (Intersex) even though both are in registered C66731.
        CommandResult<CollectedValuesState> rejectedUnknown = await SendKernelAsync(
            host,
            "term-s15-exec",
            new RecordCollectedValues(
                tenantId, colId, enrollmentId,
                [new CollectedValue(sexItem.Id, new CodedValue(csvId, "C17998"), 0, ObservationId.New(), tCollect)],
                $"rec-unk-s15-{colId.Value:N}", "Attempt out-of-subset C17998"));
        rejectedUnknown.IsSuccess.Should().BeFalse("C17998 is excluded from protocol AllowedCodes subset");
        rejectedUnknown.Error!.Code.Should().Be(CollectionErrors.ValuesInvalid.Code);
        rejectedUnknown.Error.HttpStatus.Should().Be(StatusCodes.Status422UnprocessableEntity);

        CommandResult<CollectedValuesState> rejectedIntersex = await SendKernelAsync(
            host,
            "term-s15-exec",
            new RecordCollectedValues(
                tenantId, colId, enrollmentId,
                [new CollectedValue(sexItem.Id, new CodedValue(csvId, "C45908"), 0, ObservationId.New(), tCollect)],
                $"rec-int-s15-{colId.Value:N}", "Attempt out-of-subset C45908"));
        rejectedIntersex.IsSuccess.Should().BeFalse("C45908 is excluded from protocol AllowedCodes subset");
        rejectedIntersex.Error!.Code.Should().Be(CollectionErrors.ValuesInvalid.Code);
        rejectedIntersex.Error.HttpStatus.Should().Be(StatusCodes.Status422UnprocessableEntity);

        // 2. RecordCollectedValues accepts C20197 (Male).
        ObservationId sexObsId = ObservationId.New();
        CommandResult<CollectedValuesState> acceptedMale = await SendKernelAsync(
            host,
            "term-s15-exec",
            new RecordCollectedValues(
                tenantId, colId, enrollmentId,
                [new CollectedValue(sexItem.Id, new CodedValue(csvId, "C20197"), 0, sexObsId, tCollect)],
                $"rec-male-s15-{colId.Value:N}", "Record subset member C20197"));
        acceptedMale.IsSuccess.Should().BeTrue(acceptedMale.Error?.Message);

        // 3. CorrectObservation rejects C17998 (out-of-subset) and accepts C16576 (Female, in-subset).
        CommandResult<ObservationState> rejectedCorrection = await SendKernelAsync(
            host,
            "term-s15-exec",
            new CorrectObservation(
                tenantId, sexObsId, enrollmentId, new CodedValue(csvId, "C17998"), 1,
                $"corr-bad-s15-{sexObsId.Value:N}", "Attempt correction to out-of-subset C17998"));
        rejectedCorrection.IsSuccess.Should().BeFalse("CorrectObservation must enforce protocol AllowedCodes subset");
        rejectedCorrection.Error!.Code.Should().Be(CollectionErrors.ValuesInvalid.Code);
        rejectedCorrection.Error.HttpStatus.Should().Be(StatusCodes.Status422UnprocessableEntity);

        CommandResult<ObservationState> acceptedCorrection = await SendKernelAsync(
            host,
            "term-s15-exec",
            new CorrectObservation(
                tenantId, sexObsId, enrollmentId, new CodedValue(csvId, "C16576"), 1,
                $"corr-ok-s15-{sexObsId.Value:N}", "Correct to subset member C16576"));
        acceptedCorrection.IsSuccess.Should().BeTrue(acceptedCorrection.Error?.Message);
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-SEM-1")]
    public async Task Scenario16_TerminologyDecisionGuardrails_RefuseCodelistLessCdiscCtAllowDictionaryWholeReleaseAndRefuseFutureSponsorDate()
    {
        database.SkipIfUnavailable();
        string connection = database.AdminDatabaseConnectionString!;
        string appConnection = database.ConnectionString!;
        await MigrateSchemasAsync(connection, appConnection, Ct);

        await using SingleProductTestHost host = await StartHostAsync(appConnection);
        var (tenantId, studyId) = await SeedTenantAndStudyAsync(host, "s16");

        CodeSystemId sdtmId = CodeSystemId.New();
        CodeSystemVersionId sdtmVersionId = CodeSystemVersionId.New();
        using (IServiceScope seedScope = host.Services.CreateScope())
        {
            seedScope.ServiceProvider.GetRequiredService<ServiceActorScope>().Actor = Actor.Person("term-s16-admin");
            IKernelCommandSender sender = seedScope.ServiceProvider.GetRequiredService<IKernelCommandSender>();
            (await sender.SendAsync(
                new RegisterCodeSystem(tenantId, sdtmId, KnownCodeSystems.SdtmCt, "CDISC SDTM CT", "CDISC", LicenseClass.Open, $"reg-sdtm-s16-{sdtmId.Value:N}", "Seed SDTM CT"),
                cancellationToken: Ct)).IsSuccess.Should().BeTrue();
            (await sender.SendAsync(
                new ImportCodeSystemVersion(
                    tenantId, sdtmVersionId, sdtmId, "2024-09-27", new DateOnly(2024, 9, 27),
                    new TerminologyPackage("7777777777777777777777777777777777777777777777777777777777777777", "sdtmct-2024-09-27.json", KnownCodeSystems.SdtmCt, 256, "application/json"),
                    [
                        new CodeSystemEntryData("C16576", "Female", GroupCode: "C66731", SubmissionValue: "F"),
                        new CodeSystemEntryData("C20197", "Male", GroupCode: "C66731", SubmissionValue: "M"),
                    ],
                    $"imp-sdtm-s16-{sdtmVersionId.Value:N}", "Seed SDTM CT"),
                cancellationToken: Ct)).IsSuccess.Should().BeTrue();
        }

        var clinicalTenant = new ClinicalTenantId(tenantId.Value);
        var clinicalStudy = new ClinicalStudyId(studyId.Value);
        GatewayIdentity lead = CreateLeadIdentity(host, clinicalTenant, "term-s16-lead", clinicalStudy);
        using HttpClient client = host.CreateSignedClient(lead);

        // 1. CDISC CT with unmapped BC property (no codelist) must fail closed with 422 (no membership matching).
        string unmappedCdiscUsdm = BuildUsdmWithCodeSystem(KnownCodeSystems.SdtmCt, "2024-09-27")
            .Replace("\"code\": \"C28421\"", "\"code\": \"C99999\"", StringComparison.Ordinal)
            .Replace("\"name\": \"SEX\"", "\"name\": \"UNMAPPED_PROP\"", StringComparison.Ordinal);
        HttpResponseMessage unmappedResp = await client.PostAsJsonAsync(
            "/api/v1/blueprint/compilations",
            new BlueprintCompilationRequest(clinicalTenant, clinicalStudy, "v1.0", unmappedCdiscUsdm, [], [], "Compile unmapped CDISC CT", "usdm_json", "unmapped.usdm.json"),
            SnakeCaseJson,
            Ct);
        string unmappedBody = await unmappedResp.Content.ReadAsStringAsync(Ct);
        unmappedResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity, unmappedBody);
        unmappedBody.Should().Contain("BLUEPRINT.TERMINOLOGY_UNREGISTERED");

        // 2. Future-dated sponsor codelist (2099-01-01 > IClock compile date) must fail closed with 422 BLUEPRINT.TERMINOLOGY_INVALID.
        string futureSponsorUsdm = BuildUsdmWithCodeSystem("https://sponsor.example.org/terminology/future", "2099-01-01");
        HttpResponseMessage futureResp = await client.PostAsJsonAsync(
            "/api/v1/blueprint/compilations",
            new BlueprintCompilationRequest(clinicalTenant, clinicalStudy, "v1.0", futureSponsorUsdm, [], [], "Compile future sponsor codelist", "usdm_json", "future.usdm.json"),
            SnakeCaseJson,
            Ct);
        string futureBody = await futureResp.Content.ReadAsStringAsync(Ct);
        futureResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity, futureBody);
        futureBody.Should().Contain("BLUEPRINT.TERMINOLOGY_INVALID");
        futureBody.Should().Contain("2099-01-01");

        // 3. Sponsor-extended CDISC CT codelist (extra code not in registered C66731) must fail closed with 409 BLUEPRINT.TERMINOLOGY_CONFLICT.
        string extendedCdiscUsdm = BuildUsdmWithCodeSystem(KnownCodeSystems.SdtmCt, "2024-09-27")
            .Replace("\"code\": \"F\", \"decode\": \"Female\"", "\"code\": \"C16576\", \"decode\": \"Female\"", StringComparison.Ordinal)
            .Replace("\"code\": \"M\", \"decode\": \"Male\"", "\"code\": \"SPONSOR_EXTRA\", \"decode\": \"Sponsor Extra\"", StringComparison.Ordinal);
        HttpResponseMessage extendedResp = await client.PostAsJsonAsync(
            "/api/v1/blueprint/compilations",
            new BlueprintCompilationRequest(clinicalTenant, clinicalStudy, "v1.0", extendedCdiscUsdm, [], [], "Compile extended CDISC CT", "usdm_json", "extended.usdm.json"),
            SnakeCaseJson,
            Ct);
        string extendedBody = await extendedResp.Content.ReadAsStringAsync(Ct);
        extendedResp.StatusCode.Should().Be(HttpStatusCode.Conflict, extendedBody);
        extendedBody.Should().Contain("BLUEPRINT.TERMINOLOGY_CONFLICT");

        (await CountBlueprintArtifactsAsync(connection, tenantId.Value)).Should().Be(0, "all three rejected compilations must stage nothing");
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-SEM-1")]
    [KernelRule("K-PROT-2")]
    public async Task Scenario17_SponsorUsdmCodelistWithPropertyStandardCode_ReimportReusesExactVersionIdAndCodelist()
    {
        database.SkipIfUnavailable();
        string connection = database.AdminDatabaseConnectionString!;
        string appConnection = database.ConnectionString!;
        await MigrateSchemasAsync(connection, appConnection, Ct);

        await using SingleProductTestHost host = await StartHostAsync(appConnection);
        var (tenantId, studyId) = await SeedTenantAndStudyAsync(host, "s17");

        var clinicalTenant = new ClinicalTenantId(tenantId.Value);
        var clinicalStudy = new ClinicalStudyId(studyId.Value);
        GatewayIdentity lead = CreateLeadIdentity(host, clinicalTenant, "term-s17-lead", clinicalStudy);
        using HttpClient client = host.CreateSignedClient(lead);

        // USDM fixture with a sponsor-local codelist whose BC property carries an explicit standardCode ("SPONSOR_CL_01")
        // in addition to its variable stem ("CUSTOM_SEX").
        const string sponsorUsdmWithPropertyStdCode = """
            {
              "usdmVersion": "4.0.0",
              "study": {
                "id": "Study_TERM_SPONSOR_S17",
                "name": "CADENCE-TERM-SPONSOR-S17",
                "versions": [
                  {
                    "id": "SV_1",
                    "titles": [
                      { "id": "T_1", "text": "Sponsor Codelist Precedence Trial", "type": { "code": "C207616", "decode": "Official Study Title" } }
                    ],
                    "biomedicalConcepts": [
                      {
                        "id": "BC_CUSTOM",
                        "name": "Custom Flag",
                        "label": "Custom Sponsor Flag",
                        "code": { "id": "AC_1", "standardCode": { "code": "C990001", "decode": "Custom Flag" } },
                        "properties": [
                          {
                            "id": "P_CUSTOM",
                            "name": "CUSTOM_SEX",
                            "label": "Custom Sex",
                            "datatype": "string",
                            "isRequired": true,
                            "code": { "id": "AC_PROP_1", "standardCode": { "code": "SPONSOR_CL_01", "decode": "Sponsor Codelist 01" } },
                            "responseCodes": [
                              { "id": "RC_F", "code": { "code": "F", "decode": "Female", "codeSystem": "https://sponsor.example.org/codelists/custom-sex", "codeSystemVersion": "v1" } },
                              { "id": "RC_M", "code": { "code": "M", "decode": "Male", "codeSystem": "https://sponsor.example.org/codelists/custom-sex", "codeSystemVersion": "v1" } }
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
                          { "id": "ACT_DM", "name": "Demographics", "biomedicalConceptIds": [ "BC_CUSTOM" ] }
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

        // 1. First import and compile: binds using property standard code ("SPONSOR_CL_01") and stages one version.
        BlueprintCompilationArtifact firstBuild = await CompileAsync(
            client, clinicalTenant, clinicalStudy, "v1.0", sponsorUsdmWithPropertyStdCode, "usdm_json", "sponsor-s17.usdm.json");
        (await ReadStagedVersionIdsFromBlueprintDbAsync(connection, firstBuild.BuildId)).Should().HaveCount(1);

        BlueprintPromotionResult promotion = await PromoteAsync(
            host, client, lead, clinicalTenant, firstBuild.BuildId, "Promote sponsor codelist with property standard code");

        string firstContent = await ReadProtocolVersionContentAsync(connection, promotion.KernelProtocolVersionId);
        ProtocolDesign firstDesign = ProtocolDesignDocument.Read(firstContent).Design!;
        TerminologyBinding firstBinding = firstDesign.CollectionSpecs.SelectMany(static s => s.Items).Single().Terminology!;
        firstBinding.Codelist.Should().Be("SPONSOR_CL_01", "sponsor USDM codelists must preserve PropertyStandardCode precedence over PropertyName");

        // 2. Re-import the exact same USDM document: must reuse the promoted CodeSystemVersionId and Codelist without staging a new version.
        BlueprintCompilationArtifact secondBuild = await CompileAsync(
            client, clinicalTenant, clinicalStudy, "v1.1", sponsorUsdmWithPropertyStdCode, "usdm_json", "sponsor-s17-reimport.usdm.json");
        (await ReadStagedVersionIdsFromBlueprintDbAsync(connection, secondBuild.BuildId)).Should().BeEmpty(
            "re-importing the same sponsor USDM document must reuse the existing CodeSystemVersion");

        string secondContent = await ReadCompiledDesignFromBlueprintDbAsync(connection, secondBuild.BuildId);
        ProtocolDesign secondDesign = ProtocolDesignDocument.Read(secondContent).Design!;
        TerminologyBinding secondBinding = secondDesign.CollectionSpecs.SelectMany(static s => s.Items).Single().Terminology!;
        secondBinding.CodeSystemVersionId.Should().Be(firstBinding.CodeSystemVersionId);
        secondBinding.Codelist.Should().Be(firstBinding.Codelist);
    }

    [Fact]
    [KernelRule("K-SEM-1")]
    [KernelRule("K-TRUTH-1")]
    public async Task Scenario18_ProtocolSubmission_WithNonMemberAllowedCode_RefusedWithReferenceUnknown()
    {
        database.SkipIfUnavailable();
        string connection = database.AdminDatabaseConnectionString!;
        string appConnection = database.ConnectionString!;
        await MigrateSchemasAsync(connection, appConnection, Ct);

        await using SingleProductTestHost host = await StartHostAsync(appConnection);
        var (tenantId, studyId) = await SeedTenantAndStudyAsync(host, "s18");

        CodeSystemId sdtmId = CodeSystemId.New();
        CodeSystemVersionId csvId = CodeSystemVersionId.New();
        ConceptRef sexConcept;
        using (IServiceScope seedScope = host.Services.CreateScope())
        {
            seedScope.ServiceProvider.GetRequiredService<ServiceActorScope>().Actor = Actor.Person("term-s18-admin");
            IKernelCommandSender sender = seedScope.ServiceProvider.GetRequiredService<IKernelCommandSender>();
            sexConcept = await SeedConceptAsync(sender, tenantId, "C28421", "Sex");
            (await sender.SendAsync(
                new RegisterCodeSystem(tenantId, sdtmId, KnownCodeSystems.SdtmCt, "CDISC SDTM CT", "CDISC", LicenseClass.Open, $"reg-sdtm-s18-{sdtmId.Value:N}", "Seed SDTM CT"),
                cancellationToken: Ct)).IsSuccess.Should().BeTrue();
            (await sender.SendAsync(
                new ImportCodeSystemVersion(
                    tenantId, csvId, sdtmId, "2024-09-27", new DateOnly(2024, 9, 27),
                    new TerminologyPackage("8888888888888888888888888888888888888888888888888888888888888888", "sdtmct-2024-09-27.json", KnownCodeSystems.SdtmCt, 256, "application/json"),
                    [
                        new CodeSystemEntryData("C16576", "Female", GroupCode: "C66731", SubmissionValue: "F"),
                        new CodeSystemEntryData("C20197", "Male", GroupCode: "C66731", SubmissionValue: "M"),
                    ],
                    $"imp-sdtm-s18-{csvId.Value:N}", "Seed SDTM CT C66731"),
                cancellationToken: Ct)).IsSuccess.Should().BeTrue();
        }

        // Hand-authored protocol with sorted AllowedCodes containing a non-member code ("C999999").
        var badDesign = new ProtocolDesign
        {
            Title = "Non-Member AllowedCode Protocol",
            CollectionSpecs =
            [
                new CollectionSpec(
                    "SPEC1",
                    "Demographics Form",
                    [
                        new CollectionItem(
                            "ITEM_SEX",
                            sexConcept,
                            Terminology: new TerminologyBinding(csvId, "C66731", ["C16576", "C999999"]),
                            Required: true,
                            ValueKind: ObservationValueKind.Coded,
                            Prompt: "Sex"),
                    ]),
            ],
        };
        string badContent = ProtocolDesignDocument.Write(badDesign);

        ProtocolVersionId pvId = ProtocolVersionId.New();
        CommandResult<ProtocolVersionState> draftRes = await SendKernelAsync(
            host,
            "term-s18-author",
            new CreateProtocolDraft(tenantId, studyId, pvId, badContent, $"draft-s18-{pvId.Value:N}", "Create draft with non-member allowed code"));
        draftRes.IsSuccess.Should().BeTrue(draftRes.Error?.Message);

        CommandResult<ProtocolVersionState> submitRes = await SendKernelAsync(
            host,
            "term-s18-author",
            new SubmitProtocolVersionForReview(tenantId, pvId, $"submit-s18-{pvId.Value:N}", "Submit draft with non-member allowed code"));
        submitRes.IsSuccess.Should().BeFalse("protocol submission must refuse allowedCodes not present in the registered codelist");
        submitRes.Error!.Code.Should().Be(ProtocolErrors.ReferenceUnknown.Code);
        submitRes.Error.HttpStatus.Should().Be(StatusCodes.Status422UnprocessableEntity);
        submitRes.Error.Message.Should().Contain("C999999").And.Contain("C66731");
    }

    private static async Task<string> ReadCompiledDesignFromBlueprintDbAsync(string connection, Guid buildId)
    {
        await using var conn = new NpgsqlConnection(connection);
        await conn.OpenAsync(Ct);
        await using var cmd = new NpgsqlCommand(
            "SELECT \"CanonicalUsdmJson\" FROM blueprint.blueprint_compilation_artifacts WHERE \"BuildId\" = @id",
            conn);
        cmd.Parameters.AddWithValue("id", buildId);
        return (string)(await cmd.ExecuteScalarAsync(Ct))!;
    }

    private static async Task<CommandResult<TResult>> SendKernelAsync<TResult>(
        SingleProductTestHost host,
        string actorSubject,
        ICommand<TResult> command)
    {
        if (host.Services.GetRequiredService<IClock>() is Cadence.Testing.Time.FakeClock fakeClock)
        {
            fakeClock.Advance(TimeSpan.FromSeconds(1));
        }

        using IServiceScope scope = host.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ServiceActorScope>().Actor = Actor.Person(actorSubject);
        IKernelCommandSender sender = scope.ServiceProvider.GetRequiredService<IKernelCommandSender>();
        return await sender.SendAsync(command, cancellationToken: Ct);
    }

    private static string BuildOdmWithExternalSexCodelist() =>
        BuildOdmWithExternalCodelist("SEX", "sdtmct", "2024-09-27");

    private static string BuildOdmWithExternalCodelist(string codelistOid, string dictionary, string version) =>
        $$"""
        <?xml version="1.0" encoding="UTF-8"?>
        <ODM xmlns="http://www.cdisc.org/ns/odm/v1.3" ODMVersion="1.3.2" FileType="Snapshot" FileOID="OID-ODM-PG-EXT-CL" CreationDateTime="2026-12-01T10:00:00Z">
          <Study OID="S.PGEXT1">
            <GlobalVariables>
              <StudyName>ODM External CodeList Missing Study</StudyName>
              <StudyDescription>ODM external codelist without entries test</StudyDescription>
              <ProtocolName>BP-ODM-EXT-001</ProtocolName>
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
                <CodeListRef CodeListOID="{{codelistOid}}"/>
              </ItemDef>
              <CodeList OID="{{codelistOid}}" Name="{{codelistOid}}" DataType="text">
                <ExternalCodeList Dictionary="{{dictionary}}" Version="{{version}}"/>
              </CodeList>
            </MetaDataVersion>
          </Study>
        </ODM>
        """;

    private static async Task<string> ReadProtocolVersionContentAsync(string connection, Guid protocolVersionId)
    {
        await using var conn = new NpgsqlConnection(connection);
        await conn.OpenAsync(Ct);
        await using var cmd = new NpgsqlCommand(
            "SELECT content FROM kernel.protocol_versions WHERE id = @id",
            conn);
        cmd.Parameters.AddWithValue("id", protocolVersionId);
        return (string)(await cmd.ExecuteScalarAsync(Ct))!;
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
            "id": "Study_TERM_STD_PG",
            "name": "CADENCE-TERM-STD-PG",
            "versions": [
              {
                "id": "SV_1",
                "titles": [
                  { "id": "T_1", "text": "Standard Terminology PG Trial", "type": { "code": "C207616", "decode": "Official Study Title" } }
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

    private static async Task<SingleProductTestHost> StartHostAsync(string connection, IAuthorizer? authorizer = null) =>
        await BlueprintPostgresFixture.StartLiveHostAsync(
            connection,
            builder =>
            {
                builder.ConfigureServices(services =>
                {
                    services.AddHttpContextAccessor();
                    services
                        .AddKernelPersistence(connection)
                        .AddKernelScopeGraph()
                        .AddKernelAuthorization()
                        .AddKernelAuthorityEvaluator()
                        .AddKernelSimulationInputs()
                        .AddKernelSimulation()
                        .AddKernelCommandPipeline()
                        .AddKernelInProcessEvents();
                    services.TryAddScoped<ServiceActorScope>();
                    services.RemoveAll<ICurrentActor>();
                    services.AddScoped<ICurrentActor, HttpOrServiceActorResolver>();
                    services.RemoveAll<IAuthorizer>();
                    services.RemoveAll<IAuthorizationProbe>();
                    services.RemoveAll<INodeVisibility>();
                    services.AddSingleton<IAuthorizer>(authorizer ?? new AllowAllAuthorizer());
                    services.AddScoped<IAuthorizationProbe>(sp => new AllowAllAuthorizationProbe(sp.GetRequiredService<ICurrentActor>()));
                    services.AddSingleton<INodeVisibility>(new AllowAllNodeVisibility());
                });
            },
            Ct);

    private static async Task<(TenantId TenantId, StudyId StudyId)> SeedTenantAndStudyAsync(SingleProductTestHost host, string tag)
    {
        TenantId tenantId = TenantId.New();
        OrganizationId sponsorId = OrganizationId.New();
        StudyId studyId = StudyId.New();
        string suffix = $"{tag}-{Guid.NewGuid():N}"[..12];

        using IServiceScope scope = host.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ServiceActorScope>().Actor = Actor.Person($"seed-{suffix}");
        IKernelCommandSender sender = scope.ServiceProvider.GetRequiredService<IKernelCommandSender>();
        (await sender.SendAsync(new ProvisionTenant(tenantId, tenantId.Value.ToString("D"), $"Term Tenant {suffix}", $"tt-{suffix}", "Terminology test"), cancellationToken: Ct)).IsSuccess.Should().BeTrue();
        (await sender.SendAsync(new RegisterOrganization(tenantId, sponsorId, $"TORG-{suffix}", $"Term Sponsor {suffix}", OrganizationKind.Sponsor, $"torg-{suffix}", "Terminology test"), cancellationToken: Ct)).IsSuccess.Should().BeTrue();
        (await sender.SendAsync(new RegisterStudy(tenantId, studyId, sponsorId, $"TSTUDY-{suffix}", $"Term Study {suffix}", "Phase 2", $"tstudy-{suffix}", "Terminology test"), cancellationToken: Ct)).IsSuccess.Should().BeTrue();
        return (tenantId, studyId);
    }

    private static async Task<StudyId> SeedAdditionalStudyAsync(SingleProductTestHost host, TenantId tenantId, string tag)
    {
        OrganizationId sponsorId = OrganizationId.New();
        StudyId studyId = StudyId.New();
        string suffix = $"{tag}-{Guid.NewGuid():N}"[..12];

        using IServiceScope scope = host.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ServiceActorScope>().Actor = Actor.Person($"seed-{suffix}");
        IKernelCommandSender sender = scope.ServiceProvider.GetRequiredService<IKernelCommandSender>();
        (await sender.SendAsync(new RegisterOrganization(tenantId, sponsorId, $"TORG-{suffix}", $"Term Sponsor {suffix}", OrganizationKind.Sponsor, $"torg-{suffix}", "Terminology test"), cancellationToken: Ct)).IsSuccess.Should().BeTrue();
        (await sender.SendAsync(new RegisterStudy(tenantId, studyId, sponsorId, $"TSTUDY-{suffix}", $"Term Study {suffix}", "Phase 2", $"tstudy-{suffix}", "Terminology test"), cancellationToken: Ct)).IsSuccess.Should().BeTrue();
        return studyId;
    }

    private static GatewayIdentity CreateLeadIdentity(
        SingleProductTestHost host,
        ClinicalTenantId tenant,
        string subject,
        params ClinicalStudyId[] studies)
    {
        GatewayIdentity lead = TestSecurityContext.Identity(subject, "sysadmin") with { TenantId = tenant.ToString() };
        foreach (ClinicalStudyId study in studies)
        {
            BlueprintPostgresFixture.GrantBlueprintAuthorities(host.Services, tenant, lead.UserId, study);
        }

        return lead;
    }

    private static async Task<BlueprintCompilationArtifact> CompileAsync(
        HttpClient client,
        ClinicalTenantId tenant,
        ClinicalStudyId study,
        string version,
        string payload,
        string format,
        string fileName)
    {
        HttpResponseMessage resp = await client.PostAsJsonAsync(
            "/api/v1/blueprint/compilations",
            new BlueprintCompilationRequest(tenant, study, version, payload, [], [], $"Compile {version}", format, fileName),
            SnakeCaseJson,
            Ct);
        string body = await resp.Content.ReadAsStringAsync(Ct);
        resp.StatusCode.Should().Be(HttpStatusCode.OK, body);
        return JsonSerializer.Deserialize<BlueprintCompilationArtifact>(body, SnakeCaseJson)!;
    }

    private static async Task<HttpResponseMessage> SendPromoteRequestAsync(
        SingleProductTestHost host,
        HttpClient client,
        GatewayIdentity lead,
        ClinicalTenantId tenant,
        Guid buildId,
        string reason)
    {
        string path = $"/api/v1/blueprint/compilations/{buildId:D}/promote";
        DateTimeOffset now = host.Services.GetRequiredService<IClock>().UtcNow;
        string sigToken = TestSecurityContext.CreateSigToken(lead.UserId, path, "blueprint.compilations.promote", issuedAt: now);
        using var req = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = JsonContent.Create(new BlueprintPromotionRequest(tenant, BlueprintPromotionMode.CreateDraft, reason), options: SnakeCaseJson),
        };
        req.Headers.Add("X-Sig-Token", sigToken);
        return await client.SendAsync(req, Ct);
    }

    private static async Task<BlueprintPromotionResult> PromoteAsync(
        SingleProductTestHost host,
        HttpClient client,
        GatewayIdentity lead,
        ClinicalTenantId tenant,
        Guid buildId,
        string reason)
    {
        HttpResponseMessage resp = await SendPromoteRequestAsync(host, client, lead, tenant, buildId, reason);
        string body = await resp.Content.ReadAsStringAsync(Ct);
        resp.StatusCode.Should().Be(HttpStatusCode.OK, body);
        return JsonSerializer.Deserialize<BlueprintPromotionResult>(body, SnakeCaseJson)!;
    }

    private static async Task SubmitProtocolForReviewAsync(
        SingleProductTestHost host,
        TenantId tenantId,
        ProtocolVersionId pvId,
        string actorSubject)
    {
        using IServiceScope scope = host.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ServiceActorScope>().Actor = Actor.Person(actorSubject);
        IKernelCommandSender sender = scope.ServiceProvider.GetRequiredService<IKernelCommandSender>();
        CommandResult<ProtocolVersionState> sub = await sender.SendAsync(
            new SubmitProtocolVersionForReview(tenantId, pvId, $"submit-{pvId.Value:N}", "Submit promoted protocol for review"),
            cancellationToken: Ct);
        sub.IsSuccess.Should().BeTrue(sub.Error?.Message);
        sub.Value!.Status.Should().Be(ProtocolVersionStatus.InReview);
    }

    private static async Task<ConceptRef> SeedConceptAsync(IKernelCommandSender sender, TenantId tenantId, string externalCode, string label)
    {
        ConceptId conceptId = ConceptId.New();
        CommandResult<ConceptRef> res = await sender.SendAsync(
            new DefineConcept(
                tenantId,
                conceptId,
                ConceptOrigin.CdiscBiomedicalConcept,
                externalCode,
                ConceptKind.BiomedicalConcept,
                label,
                $"Definition for {label}",
                $"def-concept-{conceptId.Value:N}",
                "Seed concept for reference validation test"),
            cancellationToken: Ct);
        res.IsSuccess.Should().BeTrue(res.Error?.Message);
        return res.Value;
    }

    private static string BuildMinimalProtocolContentJson(ConceptRef concept, CodeSystemVersionId csvId, string codelist)
    {
        var design = new ProtocolDesign
        {
            Title = "Reference Validation Test Protocol",
            CollectionSpecs =
            [
                new CollectionSpec(
                    "SPEC1",
                    "Demographics Form",
                    [
                        new CollectionItem(
                            "ITEM1",
                            concept,
                            Terminology: new TerminologyBinding(csvId, codelist),
                            Required: true,
                            ValueKind: ObservationValueKind.Coded,
                            Prompt: "Sex"),
                    ]),
            ],
        };
        return ProtocolDesignDocument.Write(design);
    }

    private static async Task<IReadOnlyList<Guid>> ReadStagedVersionIdsFromBlueprintDbAsync(string connection, Guid buildId)
    {
        await using var conn = new NpgsqlConnection(connection);
        await conn.OpenAsync(Ct);
        await using var cmd = new NpgsqlCommand(
            "SELECT \"StagedTerminologyJson\" FROM blueprint.blueprint_compilation_artifacts WHERE \"BuildId\" = @id",
            conn);
        cmd.Parameters.AddWithValue("id", buildId);
        string? json = (string?)await cmd.ExecuteScalarAsync(Ct);
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.EnumerateArray().Select(static e => e.GetProperty("CodeSystemVersionId").GetGuid()).ToList();
    }

    private static async Task<JsonElement> ReadSingleStagedDescriptorAsync(string connection, Guid buildId)
    {
        await using var conn = new NpgsqlConnection(connection);
        await conn.OpenAsync(Ct);
        await using var cmd = new NpgsqlCommand(
            "SELECT \"StagedTerminologyJson\" FROM blueprint.blueprint_compilation_artifacts WHERE \"BuildId\" = @id",
            conn);
        cmd.Parameters.AddWithValue("id", buildId);
        string json = (string)(await cmd.ExecuteScalarAsync(Ct))!;
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.EnumerateArray().Single().Clone();
    }

    private static async Task<int> CountBlueprintArtifactsAsync(string connection, Guid tenantId)
    {
        await using var conn = new NpgsqlConnection(connection);
        await conn.OpenAsync(Ct);
        await using var cmd = new NpgsqlCommand(
            "SELECT COUNT(*) FROM blueprint.blueprint_compilation_artifacts WHERE tenant_id = @t",
            conn);
        cmd.Parameters.AddWithValue("t", tenantId);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(Ct));
    }

    private static async Task<int> CountCodeSystemVersionsAsync(string connection, Guid tenantId)
    {
        await using var conn = new NpgsqlConnection(connection);
        await conn.OpenAsync(Ct);
        await using var cmd = new NpgsqlCommand(
            "SELECT COUNT(*) FROM kernel.code_system_versions WHERE tenant_id = @t",
            conn);
        cmd.Parameters.AddWithValue("t", tenantId);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(Ct));
    }

    private static async Task<int> CountProtocolVersionsAsync(string connection, Guid tenantId)
    {
        await using var conn = new NpgsqlConnection(connection);
        await conn.OpenAsync(Ct);
        await using var cmd = new NpgsqlCommand(
            "SELECT COUNT(*) FROM kernel.protocol_versions WHERE tenant_id = @t",
            conn);
        cmd.Parameters.AddWithValue("t", tenantId);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(Ct));
    }

    private static async Task<int> CountKernelTerminologyAuditRowsAsync(string connection, Guid tenantId)
    {
        await using var conn = new NpgsqlConnection(connection);
        await conn.OpenAsync(Ct);
        await using var cmd = new NpgsqlCommand(
            "SELECT COUNT(*) FROM kernel.audit_entries WHERE tenant_id = @t AND aggregate_type IN ('CodeSystem', 'CodeSystemVersion')",
            conn);
        cmd.Parameters.AddWithValue("t", tenantId);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(Ct));
    }

    private static async Task<string> ReadLatestBlueprintPromotionAuditPayloadAsync(string connection, Guid tenantId, Guid buildId)
    {
        await using var conn = new NpgsqlConnection(connection);
        await conn.OpenAsync(Ct);
        await using var cmd = new NpgsqlCommand(
            "SELECT \"ChangesJson\" FROM blueprint.audit_log_entries WHERE tenant_id = @t AND \"Action\" = 'PROMOTE_TO_KERNEL' AND \"EntityId\" LIKE @e ORDER BY \"Timestamp\" DESC LIMIT 1",
            conn);
        cmd.Parameters.AddWithValue("t", tenantId);
        cmd.Parameters.AddWithValue("e", $"%:{buildId:D}");
        return (string)(await cmd.ExecuteScalarAsync(Ct))!;
    }

    private static readonly SemaphoreSlim MigrationLock = new(1, 1);
    private static readonly HashSet<string> MigratedConnections = new(StringComparer.Ordinal);

    private static async Task MigrateSchemasAsync(string adminConnectionString, string appConnectionString, CancellationToken ct)
    {
        await MigrationLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (MigratedConnections.Contains(adminConnectionString))
            {
                return;
            }

            await using (var bootstrap = new NpgsqlConnection(adminConnectionString))
            {
                await bootstrap.OpenAsync(ct).ConfigureAwait(false);
                await using var dropStub = new NpgsqlCommand(
                    """
                    DO $$
                    BEGIN
                        IF NOT EXISTS (
                            SELECT 1
                            FROM information_schema.tables
                            WHERE table_schema = 'kernel' AND table_name = '__EFMigrationsHistory'
                        ) THEN
                            DROP SCHEMA IF EXISTS kernel CASCADE;
                        END IF;
                    END
                    $$;
                    """,
                    bootstrap);
                await dropStub.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await KernelDatabase.MigrateAsync(adminConnectionString, ct).ConfigureAwait(false);
            await BlueprintPostgresFixture.MigrateCoreSchemasAsync(adminConnectionString, ct).ConfigureAwait(false);

            await using (var conn = new NpgsqlConnection(adminConnectionString))
            {
                await conn.OpenAsync(ct).ConfigureAwait(false);
                await using var cmd = new NpgsqlCommand("CREATE SCHEMA IF NOT EXISTS blueprint;", conn);
                await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            DbContextOptions<BlueprintDbContext> bpOptions = new DbContextOptionsBuilder<BlueprintDbContext>()
                .UseNpgsql(adminConnectionString, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", BlueprintDbContext.BlueprintSchemaName))
                .Options;
            await using var bpDb = new BlueprintDbContext(bpOptions);
            await bpDb.Database.MigrateAsync(ct).ConfigureAwait(false);

            string? appRole = new NpgsqlConnectionStringBuilder(appConnectionString).Username;
            if (!string.IsNullOrWhiteSpace(appRole))
            {
                await using var grantConn = new NpgsqlConnection(adminConnectionString);
                await grantConn.OpenAsync(ct).ConfigureAwait(false);
                await using var grantCmd = new NpgsqlCommand(
                    $"""
                    GRANT USAGE ON SCHEMA "kernel", "core", "blueprint", "identity_vault" TO "{appRole}";
                    GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA "kernel" TO "{appRole}";
                    GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA "core" TO "{appRole}";
                    GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA "blueprint" TO "{appRole}";
                    GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA "identity_vault" TO "{appRole}";
                    GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA "kernel" TO "{appRole}";
                    GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA "core" TO "{appRole}";
                    GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA "blueprint" TO "{appRole}";
                    GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA "identity_vault" TO "{appRole}";
                    GRANT EXECUTE ON ALL FUNCTIONS IN SCHEMA "kernel" TO "{appRole}";
                    GRANT EXECUTE ON ALL FUNCTIONS IN SCHEMA "core" TO "{appRole}";
                    GRANT EXECUTE ON ALL FUNCTIONS IN SCHEMA "blueprint" TO "{appRole}";
                    GRANT EXECUTE ON ALL FUNCTIONS IN SCHEMA "identity_vault" TO "{appRole}";
                    """,
                    grantConn);
                await grantCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            MigratedConnections.Add(adminConnectionString);
        }
        finally
        {
            MigrationLock.Release();
        }
    }

    private sealed class HttpOrServiceActorResolver(IHttpContextAccessor accessor, ServiceActorScope serviceScope) : ICurrentActor
    {
        public Actor? Actor
        {
            get
            {
                if (serviceScope.Actor is { } scoped)
                {
                    return scoped;
                }

                string? userId = accessor.HttpContext?.User.FindFirst("sub")?.Value
                    ?? accessor.HttpContext?.User.Identity?.Name;
                return string.IsNullOrWhiteSpace(userId) ? null : Cadence.Kernel.Commands.Actor.Person(userId);
            }
        }
    }

    private sealed class AllowAllAuthorizer : IAuthorizer
    {
        public ValueTask<AuthorizationDecision> AuthorizeAsync(Actor actor, ICommand command, CancellationToken cancellationToken) =>
            ValueTask.FromResult(AuthorizationDecision.Permit());
    }

    private sealed class SelectiveDenyAuthorizer(Type denyCommandType) : IAuthorizer
    {
        public ValueTask<AuthorizationDecision> AuthorizeAsync(Actor actor, ICommand command, CancellationToken cancellationToken) =>
            ValueTask.FromResult(command.GetType() == denyCommandType
                ? new AuthorizationDecision(false, $"Denied {denyCommandType.Name} for authorization test.")
                : AuthorizationDecision.Permit());
    }

    private sealed class ToggleDenyAuthorizer(params Type[] denyCommandTypes) : IAuthorizer
    {
        private readonly HashSet<Type> _denyTypes = [.. denyCommandTypes];

        public bool DenyActive { get; set; }

        public ValueTask<AuthorizationDecision> AuthorizeAsync(Actor actor, ICommand command, CancellationToken cancellationToken) =>
            ValueTask.FromResult(DenyActive && _denyTypes.Contains(command.GetType())
                ? new AuthorizationDecision(false, $"Temporarily denied {command.GetType().Name} for partial-failure retry test.")
                : AuthorizationDecision.Permit());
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

    private sealed class AllowAllAuthorizationProbe(ICurrentActor currentActor) : IAuthorizationProbe
    {
        public ValueTask<AuthorizationDecision> CanIAsync(
            TenantId tenant,
            Capability capability,
            NodeRef resource,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult(currentActor.Actor is null
                ? new AuthorizationDecision(false, "Unauthenticated")
                : new AuthorizationDecision(true));

        public ValueTask<IReadOnlyList<CommandAvailability>> GetCommandsAsync(
            TenantId tenant,
            NodeRef resource,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<CommandAvailability>>([]);
    }
}
