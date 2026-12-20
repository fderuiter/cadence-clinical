using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Persistence;
using Cadence.Core.GxP.Security;
using Cadence.Database;
using Cadence.IntegrationTests.Folio.Ecrf;
using Cadence.IntegrationTests.Kernel;
using Cadence.Kernel;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;
using Cadence.Products.Blueprint.Contracts;
using Cadence.Products.Blueprint.Persistence;
using Cadence.Products.Folio.Ecrf.Endpoints;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

using Npgsql;

using Xunit;

namespace Cadence.IntegrationTests.PlatformHost;

/// <summary>
/// Live PostgreSQL 18 cross-product integration test proving the complete authoring-to-EDC handoff:
/// Cadence Blueprint compiles USDM v4 -> persists immutable artifacts -> Part 11 signed promotion into
/// Core Kernel (<c>kernel.protocol_versions</c>) -> Core Kernel approval -> Cadence Folio eCRF
/// (<c>OpenFormInstanceHandler</c> / <see cref="IProtocolVersionReader"/>) opens a collection instance
/// bound directly to the promoted <see cref="BlueprintPromotionResult.KernelProtocolVersionId"/>.
/// </summary>
[Trait("Category", "Integration")]
public sealed class PlatformHostBlueprintFolioPromotionPostgresTests(ExecutionFormModulePostgresFixture fixture)
    : IClassFixture<ExecutionFormModulePostgresFixture>
{
    private const string BlueprintLeadActor = "lead@blueprint-folio-handoff.test";
    private const string CrcActor = "crc@blueprint-folio-handoff.test";

    private static readonly JsonSerializerOptions WireJson = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        AllowOutOfOrderMetadataProperties = true,
    };

    private const string UsdmV1 = """
        {
          "usdmVersion": "4.0.0",
          "study": {
            "id": "STUDY-BP-FOLIO",
            "name": "Blueprint to Folio Promotion Study",
            "versions": [
              {
                "id": "VER-1",
                "versionIdentifier": "1.0",
                "studyDesigns": [
                  {
                    "id": "DESIGN-1",
                    "name": "Parallel Design",
                    "arms": [
                      { "id": "ARM_A", "name": "Active", "type": { "code": "C174266", "decode": "Experimental Arm" } }
                    ],
                    "epochs": [
                      { "id": "EP_1", "name": "Screening", "type": { "code": "C48262", "decode": "Screening" } }
                    ],
                    "encounters": [
                      { "id": "ENC_1", "name": "Baseline Visit", "type": { "code": "C159705", "decode": "Clinic Visit" } }
                    ],
                    "activities": [
                      {
                        "id": "ACT_VITALS",
                        "name": "Vital Signs Assessment",
                        "biomedicalConceptIds": [ "BC_SYSTOLIC" ]
                      }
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
                ],
                "biomedicalConcepts": [
                  {
                    "id": "BC_SYSTOLIC",
                    "name": "Systolic Blood Pressure",
                    "code": { "code": "C25298", "decode": "Systolic Blood Pressure" },
                    "properties": [
                      {
                        "id": "BCP_SYS",
                        "name": "Systolic BP",
                        "datatype": "decimal",
                        "isRequired": true,
                        "isEnabled": true
                      }
                    ]
                  }
                ]
              }
            ]
          }
        }
        """;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-PROV-1")]
    [KernelRule("K-PROT-2")]
    [GxPRequirement("BLUE-FEAT-766")]
    [GxPRequirement("BLUE-FEAT-772")]
    [GxPRequirement("BLUE-FEAT-773")]
    public async Task BlueprintCompileAndPart11Promote_ApprovesInKernel_AndOpensFolioEcrfFormBoundToPromotedVersion()
    {
        fixture.SkipIfUnavailable();
        string conn = fixture.ConnectionString!;
        string adminConn = fixture.AdminConnectionString!;
        await MigrateBlueprintAndCoreSchemasAsync(adminConn, conn, Ct);

        var scenario = new KernelCollectionScenario(fixture);
        string tenantCode = $"T-BPF-{Guid.NewGuid():N}"[..16];
        TenantId tenant = TenantId.New();
        await scenario.Protocol.OkAsync(
            new ProvisionTenant(tenant, tenantCode, "Blueprint Folio Handoff Tenant", KernelProtocolScenario.Key(), KernelProtocolScenario.Reason),
            Ct);

        (_, StudyId study) = await scenario.Protocol.NewStudyAsync(tenant, Ct);

        // Grant Blueprint lead Kernel protocol draft & import authority at Study scope.
        await scenario.Protocol.OkAsync(
            new IssueGrant(
                tenant, GrantId.New(), Actor.Person(BlueprintLeadActor), "protocol.draft", null,
                AuthorityScope.Study(study), scenario.Tick(), null, WithGrantOption: false,
                KernelProtocolScenario.Key(), "Grant Blueprint lead protocol draft creation authority"),
            Ct);
        await scenario.Protocol.OkAsync(
            new IssueGrant(
                tenant, GrantId.New(), Actor.Person(BlueprintLeadActor), "protocol.import", null,
                AuthorityScope.Study(study), scenario.Tick(), null, WithGrantOption: false,
                KernelProtocolScenario.Key(), "Grant Blueprint lead protocol import authority"),
            Ct);
        await scenario.Protocol.OkAsync(
            new IssueGrant(
                tenant, GrantId.New(), Actor.Person(BlueprintLeadActor), "concept.define", null,
                AuthorityScope.Tenant(), scenario.Tick(), null, WithGrantOption: false,
                KernelProtocolScenario.Key(), "Grant Blueprint lead concept staging authority"),
            Ct);

        var clinicalTenant = new ClinicalTenantId(tenant.Value);
        var clinicalStudy = new ClinicalStudyId(study.Value);

        BlueprintPromotionResult promoted;
        string collectionSpecId;
        string? plannedActivityId;

        // 1. Platform.Host: compile USDM in Blueprint and promote via Part 11 signed endpoint.
        await using (WebApplicationFactory<Cadence.Platform.Host.Program> platformHost = CreatePlatformHostFactory(conn))
        {
            IGxPAuthorityStore authorityStore = platformHost.Services.GetRequiredService<IGxPAuthorityStore>();
            authorityStore.Grant(clinicalTenant, BlueprintLeadActor, "blueprint.compilations.write", clinicalStudy.ToString());
            authorityStore.Grant(clinicalTenant, BlueprintLeadActor, "blueprint.compilations.read");
            authorityStore.Grant(clinicalTenant, BlueprintLeadActor, "blueprint.compilations.read", clinicalStudy.ToString());
            authorityStore.Grant(clinicalTenant, BlueprintLeadActor, "blueprint.compilations.promote");
            authorityStore.Grant(clinicalTenant, BlueprintLeadActor, "blueprint.compilations.promote", clinicalStudy.ToString());

            using HttpClient leadClient = platformHost.CreateSignedClient(new GatewayIdentity(
                BlueprintLeadActor,
                ["study_builder"],
                [],
                TenantId: tenantCode,
                StudyIds: [study.Value.ToString("D")]));

            HttpResponseMessage compileResp = await leadClient.PostAsJsonAsync(
                "/api/v1/blueprint/compilations",
                new BlueprintCompilationRequest(clinicalTenant, clinicalStudy, "v1.0", UsdmV1, [], [], "Compile v1.0 for Folio handoff", "usdm_json", "handoff.usdm.json"),
                WireJson,
                Ct);
            string compileBody = await compileResp.Content.ReadAsStringAsync(Ct);
            compileResp.StatusCode.Should().Be(HttpStatusCode.OK, compileBody);
            BlueprintCompilationArtifact build = JsonSerializer.Deserialize<BlueprintCompilationArtifact>(compileBody, WireJson)!;

            string promotePath = $"/api/v1/blueprint/compilations/{build.BuildId:D}/promote";
            var promoteReq = new BlueprintPromotionRequest(
                clinicalTenant,
                BlueprintPromotionMode.CreateDraft,
                "Promote compiled USDM v1.0 to Core Kernel for Folio EDC");

            using var signedPromote = new HttpRequestMessage(HttpMethod.Post, promotePath)
            {
                Content = JsonContent.Create(promoteReq, options: WireJson),
            };
            signedPromote.Headers.Add(
                GatewayHeaders.SigToken,
                TestSecurityContext.CreateSigToken(BlueprintLeadActor, promotePath, "blueprint.compilations.promote"));

            using HttpResponseMessage promoteResp = await leadClient.SendAsync(signedPromote, Ct);
            string promoteBody = await promoteResp.Content.ReadAsStringAsync(Ct);
            promoteResp.StatusCode.Should().Be(HttpStatusCode.OK, promoteBody);
            promoted = JsonSerializer.Deserialize<BlueprintPromotionResult>(promoteBody, WireJson)!;

            promoted.KernelProtocolVersionId.Should().NotBeEmpty();
            promoted.KernelProtocolVersionNumber.Should().Be(1);
            promoted.AlreadyPromoted.Should().BeFalse();

            // Read back the promoted protocol design from Kernel IProtocolVersionReader to discover its CollectionSpecId.
            using IServiceScope readerScope = platformHost.Services.CreateScope();
            IProtocolVersionReader protocolReader = readerScope.ServiceProvider.GetRequiredService<IProtocolVersionReader>();
            ProtocolDesign? design = await protocolReader.GetDesignAsync(
                tenant,
                ProtocolVersionId.FromGuid(promoted.KernelProtocolVersionId),
                cancellationToken: Ct);
            design.Should().NotBeNull("promoted protocol version must be readable via IProtocolVersionReader");
            design!.CollectionSpecs.Should().NotBeEmpty("USDM compilation must produce at least one CollectionSpec");
            collectionSpecId = design.CollectionSpecs[0].Id;
            plannedActivityId = design.PlannedActivities.FirstOrDefault()?.Id;
        }

        // 2. Approve the promoted protocol version in Core Kernel so it becomes the active/effective study protocol.
        ProtocolVersionId promotedVersionId = ProtocolVersionId.FromGuid(promoted.KernelProtocolVersionId);
        ProtocolVersionState inReview = await scenario.Protocol.OkAsync(
            new SubmitProtocolVersionForReview(tenant, promotedVersionId, KernelProtocolScenario.Key(), "Submit promoted protocol v1 for review"),
            Ct);
        AttestationId approvalAttestation = await scenario.Protocol.OkAsync(
            new Attest(
                tenant,
                AttestationId.New(),
                AttestationMeaning.Approved,
                new AttestationTarget(AttestationTarget.ProtocolVersionKind, promotedVersionId.Value, inReview.ContentHash!),
                scenario.Tick(),
                "pwd+otp",
                KernelProtocolScenario.Key(),
                "Approve promoted protocol v1"),
            Ct);
        await scenario.Protocol.OkAsync(
            new ApproveProtocolVersion(tenant, promotedVersionId, approvalAttestation, KernelProtocolScenario.Key(), "Approve promoted protocol v1"),
            Ct);

        EffectivityId effectivity = EffectivityId.New();
        await scenario.Protocol.OkAsync(
            new DeclareEffectivity(tenant, effectivity, promotedVersionId, EffectivityScope.Study(), scenario.Tick(), KernelProtocolScenario.Key(), "Study-wide effectivity"),
            Ct);
        string ethicsBytes = $"ethics-{Guid.NewGuid():N}";
        ArtifactVersionId ethicsVersion = ArtifactVersionId.New();
        var ethicsContent = new ArtifactContent(ContentHash.OfBytes(Encoding.UTF8.GetBytes(ethicsBytes)), ethicsBytes.Length, "application/pdf", $"blob://evidence/{ethicsBytes}");
        await scenario.Protocol.OkAsync(
            new RegisterArtifact(tenant, ArtifactId.New(), ethicsVersion, ArtifactKind.EthicsApproval, study, "Ethics approval letter", ethicsContent, KernelProtocolScenario.Key(), "Filed ethics approval"),
            Ct);
        await scenario.Protocol.OkAsync(
            new ChangeEffectivityStatus(tenant, effectivity, EffectivityStatus.Effective, scenario.Tick(), [ethicsVersion], KernelProtocolScenario.Key(), "Ethics approval received"),
            Ct);

        // 3. Add a study site, enroll a participant, and grant CRC collection.open at StudySite scope.
        StudySiteId studySite = await scenario.Observations.AddStudySiteAsync(tenant, study, Ct);
        EnrollmentId enrollment = await scenario.Observations.ScreenAsync(tenant, studySite, Ct);

        await scenario.Protocol.OkAsync(
            new IssueGrant(
                tenant, GrantId.New(), Actor.Person(CrcActor), "collection.open", null,
                AuthorityScope.StudySite(studySite), scenario.Tick(), null, WithGrantOption: false,
                KernelProtocolScenario.Key(), "Grant CRC form-open authority"),
            Ct);
        await scenario.Protocol.OkAsync(
            new IssueGrant(
                tenant, GrantId.New(), Actor.ServiceAccount("execution-forms"), "execution.form.open", null,
                AuthorityScope.Tenant(), scenario.Tick(), null, WithGrantOption: false,
                KernelProtocolScenario.Key(), "Grant Folio execution-forms module consumer authority"),
            Ct);

        // 4. Kernel.Host (Folio.Ecrf): open a form instance and verify it binds to the promoted KernelProtocolVersionId.
        await using WebApplicationFactory<Cadence.Kernel.Host.Program> kernelHost = CreateKernelHostFactory(conn);
        using HttpClient crcClient = kernelHost.CreateSignedClient(
            new GatewayIdentity(CrcActor, [], [], TenantId: tenantCode));

        using var openReq = new HttpRequestMessage(HttpMethod.Post, new Uri(FormEndpoints.RoutePrefix, UriKind.Relative))
        {
            Content = JsonContent.Create(new
            {
                enrollment_id = enrollment.Value,
                collection_spec_id = collectionSpecId,
                planned_activity_id = plannedActivityId,
                collected_at = scenario.Tick(),
            }),
        };
        openReq.Headers.Add(FormEndpoints.IdempotencyKeyHeader, KernelProtocolScenario.Key());
        openReq.Headers.Add(GatewayHeaders.ChangeReason, ChangeReasonHeader.Encode("Open eCRF from Blueprint-promoted protocol"));

        using HttpResponseMessage openResp = await crcClient.SendAsync(openReq, Ct);
        string openBody = await openResp.Content.ReadAsStringAsync(Ct);
        openResp.StatusCode.Should().Be(HttpStatusCode.Created, openBody);

        FormStateResponse opened = JsonSerializer.Deserialize<FormStateResponse>(openBody, WireJson)!;
        opened.ProtocolVersionId.Should().Be(
            promoted.KernelProtocolVersionId,
            "Folio OpenFormInstanceHandler must bind opened collection instances to the Blueprint-promoted Kernel protocol version");
        opened.CollectionSpecId.Should().Be(collectionSpecId);
        opened.EnrollmentId.Should().Be(enrollment.Value);
    }

    private static WebApplicationFactory<Cadence.Platform.Host.Program> CreatePlatformHostFactory(string connectionString) =>
        new WebApplicationFactory<Cadence.Platform.Host.Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development")
                .UseTestPlatformHostSettings()
                .UseTestDemographicsKey()
                .UseTestRandomizationKey()
                .UseTestCgtBarcodeKey()
                .UseTestBiometricLivenessKey()
                .UseTestBeaconComprehensionKey()
                .UseSetting("PlatformHost:EnableKernelPersistence", "true")
                .UseSetting("ConnectionStrings:cadence", connectionString)
                .UseSetting("GATEWAY_SECRET", TestSecurityContext.GatewaySecret)
                .UseSetting("AUDIT_LOG_SECRET_KEY", TestSecurityContext.AuditLogSecretKey);
            builder.ConfigureTestServices(services => services.RemoveAll<IHostedService>());
        });

    private static WebApplicationFactory<Cadence.Kernel.Host.Program> CreateKernelHostFactory(string connectionString) =>
        new WebApplicationFactory<Cadence.Kernel.Host.Program>().WithWebHostBuilder(builder =>
        {
            builder.UseTestGatewaySecret()
                .UseTestBiometricLivenessKey()
                .UseSetting("ConnectionStrings:cadence", connectionString)
                .ConfigureTestServices(services => services.RemoveAll<IHostedService>());
        });

    private static async Task MigrateBlueprintAndCoreSchemasAsync(
        string adminConnectionString,
        string runtimeConnectionString,
        CancellationToken ct)
    {
        await using (var schemaConn = new NpgsqlConnection(adminConnectionString))
        {
            await schemaConn.OpenAsync(ct);
            await using var createSchema = schemaConn.CreateCommand();
            createSchema.CommandText = "CREATE SCHEMA IF NOT EXISTS blueprint; CREATE SCHEMA IF NOT EXISTS core;";
            await createSchema.ExecuteNonQueryAsync(ct);
        }

        string blueprintConn = CadenceDatabaseExtensions.WithModuleSchema(adminConnectionString, BlueprintDbContext.BlueprintSchemaName);
        var blueprintOptions = new DbContextOptionsBuilder<BlueprintDbContext>()
            .UseNpgsql(blueprintConn, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", BlueprintDbContext.BlueprintSchemaName))
            .Options;
        await using (var blueprintDb = new BlueprintDbContext(blueprintOptions))
        {
            await blueprintDb.Database.MigrateAsync(ct);
        }

        string coreConn = CadenceDatabaseExtensions.WithModuleSchema(adminConnectionString, CoreAuditDbContext.CoreSchemaName);
        var auditOptions = new DbContextOptionsBuilder<CoreAuditDbContext>()
            .UseNpgsql(coreConn, npgsql => npgsql.MigrationsHistoryTable(
                CoreAuditDbContext.MigrationsHistoryTableName,
                CoreAuditDbContext.CoreSchemaName))
            .Options;
        await using (var auditDb = new CoreAuditDbContext(auditOptions))
        {
            await auditDb.Database.MigrateAsync(ct);
        }

        var authorityOptions = new DbContextOptionsBuilder<CoreAuthorityDbContext>()
            .UseNpgsql(coreConn, npgsql => npgsql.MigrationsHistoryTable(
                CoreAuthorityDbContext.MigrationsHistoryTableName,
                CoreAuthorityDbContext.CoreSchemaName))
            .Options;
        await using (var authorityDb = new CoreAuthorityDbContext(authorityOptions))
        {
            await authorityDb.Database.MigrateAsync(ct);
        }

        var sigTokenOptions = new DbContextOptionsBuilder<CoreSignatureTokenDbContext>()
            .UseNpgsql(coreConn, npgsql => npgsql.MigrationsHistoryTable(
                "__EFMigrationsHistory",
                CoreSignatureTokenDbContext.CoreSchemaName))
            .Options;
        await using (var sigTokenDb = new CoreSignatureTokenDbContext(sigTokenOptions))
        {
            await sigTokenDb.Database.MigrateAsync(ct);
        }

        string? appRole = new NpgsqlConnectionStringBuilder(runtimeConnectionString).Username;
        if (!string.IsNullOrWhiteSpace(appRole))
        {
            string quotedRole = $"\"{appRole.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
            await using var grantConn = new NpgsqlConnection(adminConnectionString);
            await grantConn.OpenAsync(ct);
            await using var cmd = grantConn.CreateCommand();
            cmd.CommandText = $"""
                GRANT USAGE ON SCHEMA blueprint, core TO {quotedRole};
                GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA blueprint, core TO {quotedRole};
                GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA blueprint, core TO {quotedRole};
                """;
            await cmd.ExecuteNonQueryAsync(ct);
        }
    }
}
