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
using Cadence.IntegrationTests.Database;
using Cadence.IntegrationTests.Kernel;
using Cadence.Kernel;
using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Lineage;
using Cadence.Kernel.Persistence;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.References;
using Cadence.Kernel.Simulation;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;
using Cadence.Products.Blueprint.Contracts;
using Cadence.Products.Blueprint.Persistence;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Commands;
using Cadence.Testing.Hosting;
using Cadence.Testing.Persistence;
using Cadence.Testing.Security;
using Cadence.TestSupport.Kernel.Protocol;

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

namespace Cadence.IntegrationTests.Blueprint;

/// <summary>
/// Live PostgreSQL integration tests for Cadence Blueprint hosted in <c>Cadence.Platform.Host</c>
/// with Kernel persistence enabled, verifying:
/// <list type="bullet">
///   <item>Durable persistence across host restarts and deterministic USDM v4 / ODM v1.3.2 compilation (<c>BLUE-NFR-706</c>, <c>BLUE-FEAT-756..758</c>, <c>766..767</c>, <c>772..774</c>).</item>
///   <item>Forced PostgreSQL Row-Level Security tenant isolation under a <c>NOSUPERUSER NOBYPASSRLS</c> role (<c>BLUE-NFR-706</c>, <c>K-SCOPE-1</c>).</item>
///   <item>Real Kernel bitemporal amendment simulation, persisted <see cref="ArtifactKind.SimulationReport"/>, and end-to-end <c>ProtocolApprovalSimulationGate</c> clearance (<c>BLUE-FEAT-714..718</c>, <c>775</c>, <c>K-PROT-2</c>, <c>K-SIM-5</c>).</item>
/// </list>
/// </summary>
[Trait("Category", "Integration")]
public sealed class BlueprintPostgresIntegrationTests(ThrowawayPostgresDatabase database)
    : IClassFixture<ThrowawayPostgresDatabase>
{
    private static readonly JsonSerializerOptions SnakeCaseJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    private static readonly string[] BlueprintTenantTables =
    [
        "audit_log_entries",
        "blueprint_protocol_builds",
        "blueprint_amendment_impacts",
    ];

    private const string SampleUsdmV4 = """
        {
          "usdmVersion": "4.0.0",
          "study": {
            "id": "Study_USDM_PG_1",
            "name": "CADENCE-USDM-PG",
            "extensionAttributes": [
              { "url": "https://vendor.example/usdm/edc-layout", "valueString": "compact" }
            ],
            "versions": [
              {
                "id": "SV_1",
                "titles": [
                  { "id": "T_1", "text": "USDM Live Postgres Trial", "type": { "code": "C207616", "decode": "Official Study Title" } }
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
        <ODM xmlns="http://www.cdisc.org/ns/odm/v1.3" ODMVersion="1.3.2" FileType="Snapshot" FileOID="OID-ODM-PG-1" CreationDateTime="2026-12-01T10:00:00Z">
          <Study OID="S.PG1">
            <GlobalVariables>
              <StudyName>ODM Postgres Study</StudyName>
              <StudyDescription>ODM v1.3.2 live Postgres compile</StudyDescription>
              <ProtocolName>BP-PG-ODM-001</ProtocolName>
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

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-PROV-1")]
    public async Task BlueprintHost_PersistsUsdmAndOdmCompilationsAcrossRestart_AndRejectsMalformedPayloads()
    {
        database.SkipIfUnavailable();
        string connection = database.AdminDatabaseConnectionString!;
        await MigrateSchemasAsync(connection, Ct);

        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        await RegisterCanonicalTenantAsync(connection, tenantKey, Ct);

        GatewayIdentity designer = TestSecurityContext.Identity("blueprint-pg-designer", "sysadmin") with
        {
            TenantId = tenantKey.ToString(),
        };

        BlueprintCompilationArtifact usdmFirst;
        BlueprintCompilationArtifact odmFirst;

        // Host instance 1: compile USDM v4 JSON and ODM v1.3.2 XML, plus verify 400 on malformed ODM.
        await using (WebApplicationFactory<Cadence.Platform.Host.Program> host1 = CreateLiveHostFactory(connection))
        {
            GrantBlueprintAuthorities(host1.Services, tenantKey, designer.UserId, studyKey);
            using HttpClient client1 = host1.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(designer));

            var usdmRequest = new BlueprintCompilationRequest(
                tenantKey,
                studyKey,
                "v1.0-usdm",
                SampleUsdmV4,
                [],
                [],
                "Live Postgres USDM v4 compilation",
                PayloadFormat: "usdm_json",
                FileName: "protocol.usdm.json");

            HttpResponseMessage usdmResponse = await client1.PostAsJsonAsync("/api/v1/blueprint/compilations", usdmRequest, SnakeCaseJson, Ct);
            usdmResponse.StatusCode.Should().Be(HttpStatusCode.OK, await usdmResponse.Content.ReadAsStringAsync(Ct));
            usdmFirst = (await usdmResponse.Content.ReadFromJsonAsync<BlueprintCompilationArtifact>(SnakeCaseJson, Ct))!;
            usdmFirst.BuildFingerprint.Should().HaveLength(64);
            usdmFirst.CompiledFormHash.Should().NotBeNullOrWhiteSpace().And.StartWith("sha256:").And.HaveLength(71);
            usdmFirst.OpenRosaXml.Should().Contain("Pulse Rate (beats/min)");
            usdmFirst.DdfIrJson.Should().Contain("Vital Signs Assessment");
            usdmFirst.OdmXml.Should().Contain("<ODM");
            usdmFirst.ImportNotes.Should().NotBeNull();
            usdmFirst.ImportNotes!.Should().Contain(n => n.Contains("C49677", StringComparison.Ordinal));

            var odmRequest = new BlueprintCompilationRequest(
                tenantKey,
                studyKey,
                "v1.0-odm",
                SampleOdmV132,
                [],
                [],
                "Live Postgres ODM v1.3.2 compilation",
                PayloadFormat: "odm_xml",
                FileName: "protocol.odm.xml");

            HttpResponseMessage odmResponse = await client1.PostAsJsonAsync("/api/v1/blueprint/compilations", odmRequest, SnakeCaseJson, Ct);
            odmResponse.StatusCode.Should().Be(HttpStatusCode.OK, await odmResponse.Content.ReadAsStringAsync(Ct));
            odmFirst = (await odmResponse.Content.ReadFromJsonAsync<BlueprintCompilationArtifact>(SnakeCaseJson, Ct))!;
            odmFirst.ScheduleOfActivitiesCount.Should().BeGreaterThanOrEqualTo(1);
            odmFirst.EditCheckCount.Should().BeGreaterThanOrEqualTo(1);
            odmFirst.OpenRosaXml.Should().Contain("Heart Rate (bpm)");

            var malformedRequest = new BlueprintCompilationRequest(
                tenantKey,
                studyKey,
                "v1.0-bad",
                "<ODM><Broken",
                [],
                [],
                "Malformed ODM rejection check",
                PayloadFormat: "odm_xml");

            HttpResponseMessage badResponse = await client1.PostAsJsonAsync("/api/v1/blueprint/compilations", malformedRequest, SnakeCaseJson, Ct);
            badResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        // Host instance 2 (fresh DI container & process host): verify compiled builds survived restart.
        await using (WebApplicationFactory<Cadence.Platform.Host.Program> host2 = CreateLiveHostFactory(connection))
        {
            GrantBlueprintAuthorities(host2.Services, tenantKey, designer.UserId, studyKey);
            using HttpClient client2 = host2.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(designer));

            HttpResponseMessage listResponse = await client2.GetAsync(
                $"/api/v1/blueprint/compilations?tenantKey={tenantKey}&studyKey={studyKey}",
                Ct);
            listResponse.StatusCode.Should().Be(HttpStatusCode.OK, await listResponse.Content.ReadAsStringAsync(Ct));
            List<BlueprintCompilationArtifact>? persisted = await listResponse.Content.ReadFromJsonAsync<List<BlueprintCompilationArtifact>>(SnakeCaseJson, Ct);

            persisted.Should().NotBeNull();
            persisted!.Should().HaveCount(2);
            persisted.Should().Contain(b => b.BuildId == usdmFirst.BuildId && b.BuildFingerprint == usdmFirst.BuildFingerprint);
            persisted.Should().Contain(b => b.BuildId == odmFirst.BuildId && b.BuildFingerprint == odmFirst.BuildFingerprint);
        }

        // Verify PostgreSQL audit attribution uses authenticated actor (never "system").
        await using var conn = new NpgsqlConnection(connection);
        await conn.OpenAsync(Ct);
        await using var auditCmd = new NpgsqlCommand(
            """
            SELECT "UserId" FROM blueprint.audit_log_entries WHERE tenant_id = @tenant
            """,
            conn);
        auditCmd.Parameters.AddWithValue("tenant", tenantKey.Value);
        await using var reader = await auditCmd.ExecuteReaderAsync(Ct);
        var actors = new List<string>();
        while (await reader.ReadAsync(Ct))
        {
            actors.Add(reader.GetString(0));
        }

        actors.Should().NotBeEmpty();
        actors.Should().OnlyContain(actor => actor == designer.UserId && !string.Equals(actor, "system", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task BlueprintSchema_ForcesTenantRowLevelSecurityWithNonBypassRole()
    {
        database.SkipIfUnavailable();
        string admin = database.AdminDatabaseConnectionString!;
        await MigrateSchemasAsync(admin, Ct);

        await using var conn = new NpgsqlConnection(admin);
        await conn.OpenAsync(Ct);

        foreach (string table in BlueprintTenantTables)
        {
            await using var metadata = new NpgsqlCommand(
                """
                SELECT c.relrowsecurity AND c.relforcerowsecurity
                FROM pg_class c
                JOIN pg_namespace n ON n.oid = c.relnamespace
                WHERE n.nspname = 'blueprint' AND c.relname = @table
                """,
                conn);
            metadata.Parameters.AddWithValue("table", table);
            (await metadata.ExecuteScalarAsync(Ct)).Should().Be(true, "forced tenant RLS is mandatory for blueprint.{0}", table);
        }

        string role = $"cadence_it_bp_{Guid.NewGuid():N}";
        Guid tenantA = Guid.CreateVersion7();
        Guid tenantB = Guid.CreateVersion7();

        const string insertBuildSql = """
            INSERT INTO blueprint.blueprint_protocol_builds
                ("Id", tenant_id, study_key, "ProtocolVersion", "BuildFingerprint", "ScheduleOfActivitiesCount", "EditCheckCount", "AuditBlockHash", "CompiledAtUtc", "CreatedAt", "CreatedBy", "ReasonForChange", "VersionIndex")
            VALUES (gen_random_uuid(), @tenant, gen_random_uuid(), 'v1.0', repeat('a', 64), 2, 1, repeat('b', 64), CURRENT_TIMESTAMP, CURRENT_TIMESTAMP, 'bp-rls-proof', 'Seed RLS build', 1)
            """;

        const string insertImpactSql = """
            INSERT INTO blueprint.blueprint_amendment_impacts
                ("Id", tenant_id, study_key, "BaselineVersion", "TargetVersion", "AffectedVisitsJson", "AffectedFormsJson", "AffectedEditChecksJson", "RegressedRuleIdsJson", "PreservesPriorEvidence", "AuditBlockHash", "EvaluatedAtUtc", "CreatedAt", "CreatedBy", "ReasonForChange", "VersionIndex")
            VALUES (gen_random_uuid(), @tenant, gen_random_uuid(), 'v1.0', 'v2.0', '["V1"]', '["DM"]', '["EC1"]', '[]', true, repeat('c', 64), CURRENT_TIMESTAMP, CURRENT_TIMESTAMP, 'bp-rls-proof', 'Seed RLS impact', 1)
            """;

        await ExecuteSqlAsync(conn, $"""
            CREATE ROLE "{role}" NOLOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE;
            GRANT USAGE ON SCHEMA blueprint, kernel TO "{role}";
            GRANT EXECUTE ON FUNCTION kernel.current_tenant_id() TO "{role}";
            GRANT SELECT ON ALL TABLES IN SCHEMA blueprint TO "{role}";
            GRANT INSERT ON blueprint.blueprint_protocol_builds, blueprint.blueprint_amendment_impacts TO "{role}";
            """, Ct);

        try
        {
            foreach (Guid t in new[] { tenantA, tenantB })
            {
                await using (var cmd = new NpgsqlCommand(insertBuildSql, conn))
                {
                    cmd.Parameters.AddWithValue("tenant", t);
                    await cmd.ExecuteNonQueryAsync(Ct);
                }

                await using (var cmd = new NpgsqlCommand(insertImpactSql, conn))
                {
                    cmd.Parameters.AddWithValue("tenant", t);
                    await cmd.ExecuteNonQueryAsync(Ct);
                }
            }

            await ExecuteSqlAsync(conn, $"SET ROLE \"{role}\"", Ct);

            // No tenant context set -> 0 rows visible.
            (await CountRowsAsync(conn, "blueprint.blueprint_protocol_builds", Ct)).Should().Be(0L);
            (await CountRowsAsync(conn, "blueprint.blueprint_amendment_impacts", Ct)).Should().Be(0L);

            // Tenant B context -> sees only Tenant B (1 row each), and inserting Tenant A is rejected by RLS.
            await SetTenantAsync(conn, tenantB, Ct);
            (await CountRowsAsync(conn, "blueprint.blueprint_protocol_builds", Ct)).Should().Be(1L);
            (await CountRowsAsync(conn, "blueprint.blueprint_amendment_impacts", Ct)).Should().Be(1L);

            await using (var crossTenantInsert = new NpgsqlCommand(insertBuildSql, conn))
            {
                crossTenantInsert.Parameters.AddWithValue("tenant", tenantA);
                Func<Task> attempt = async () => { await crossTenantInsert.ExecuteNonQueryAsync(Ct); };
                (await attempt.Should().ThrowAsync<PostgresException>())
                    .Which.SqlState.Should().Be(PostgresErrorCodes.InsufficientPrivilege);
            }

            // Tenant A context -> sees only Tenant A (1 row each).
            await SetTenantAsync(conn, tenantA, Ct);
            (await CountRowsAsync(conn, "blueprint.blueprint_protocol_builds", Ct)).Should().Be(1L);
            (await CountRowsAsync(conn, "blueprint.blueprint_amendment_impacts", Ct)).Should().Be(1L);
        }
        finally
        {
            await ExecuteSqlAsync(conn, $"RESET ROLE; DROP OWNED BY \"{role}\"; DROP ROLE \"{role}\";", CancellationToken.None);
        }
    }

    [Fact]
    [KernelRule("K-PROT-2")]
    [KernelRule("K-SIM-5")]
    [KernelRule("K-TRUTH-1")]
    public async Task BlueprintAmendmentImpact_PersistsKernelSimulationReport_AndClearsProtocolApprovalSimulationGate()
    {
        database.SkipIfUnavailable();
        string connection = database.AdminDatabaseConnectionString!;
        await MigrateSchemasAsync(connection, Ct);

        await using WebApplicationFactory<Cadence.Platform.Host.Program> host = CreateLiveHostFactory(
            connection,
            configureKernelTestOverrides: true);

        // Seed approved Protocol v1 and forked in-review Protocol v2 through Kernel's production command pipeline.
        TenantId tenantId = TenantId.New();
        OrganizationId sponsorId = OrganizationId.New();
        StudyId studyId = StudyId.New();
        string suffix = Guid.NewGuid().ToString("N")[..8];
        const string actorSubject = "blueprint-sim-lead";

        ProtocolVersionState v1Approved;
        ProtocolVersionState v2InReview;

        using (IServiceScope seedScope = host.Services.CreateScope())
        {
            var actorScope = seedScope.ServiceProvider.GetRequiredService<ServiceActorScope>();
            actorScope.Actor = Actor.Person(actorSubject);

            IKernelCommandSender sender = seedScope.ServiceProvider.GetRequiredService<IKernelCommandSender>();
            IClock clock = seedScope.ServiceProvider.GetRequiredService<IClock>();

            (await sender.SendAsync(new ProvisionTenant(tenantId, tenantId.Value.ToString("D"), $"Blueprint Tenant {suffix}", $"t-{suffix}", "Blueprint integration test"), cancellationToken: Ct))
                .IsSuccess.Should().BeTrue();
            (await sender.SendAsync(new RegisterOrganization(tenantId, sponsorId, $"ORG-{suffix}", $"Sponsor {suffix}", OrganizationKind.Sponsor, $"org-{suffix}", "Blueprint integration test"), cancellationToken: Ct))
                .IsSuccess.Should().BeTrue();
            (await sender.SendAsync(new RegisterStudy(tenantId, studyId, sponsorId, $"STUDY-{suffix}", "Blueprint Amendment Gate Study", "Phase 3", $"study-{suffix}", "Blueprint integration test"), cancellationToken: Ct))
                .IsSuccess.Should().BeTrue();

            ProtocolVersionId v1Id = ProtocolVersionId.New();
            (await sender.SendAsync(new CreateProtocolDraft(tenantId, studyId, v1Id, ProtocolDesignSamples.Minimal, $"v1-draft-{suffix}", "Create protocol v1 draft"), cancellationToken: Ct))
                .IsSuccess.Should().BeTrue();
            var v1Review = await sender.SendAsync(new SubmitProtocolVersionForReview(tenantId, v1Id, $"v1-sub-{suffix}", "Submit protocol v1 for review"), cancellationToken: Ct);
            v1Review.IsSuccess.Should().BeTrue(v1Review.Error?.Message);

            var v1Target = new AttestationTarget(AttestationTarget.ProtocolVersionKind, v1Id.Value, v1Review.Value!.ContentHash!);
            var v1Attest = await sender.SendAsync(
                new Attest(tenantId, AttestationId.New(), AttestationMeaning.Approved, v1Target, clock.UtcNow.AddMinutes(-1), "pwd+otp", $"v1-att-{suffix}", "Approve protocol v1 attestation"),
                cancellationToken: Ct);
            v1Attest.IsSuccess.Should().BeTrue(v1Attest.Error?.Message);

            var v1Approve = await sender.SendAsync(new ApproveProtocolVersion(tenantId, v1Id, v1Attest.Value, $"v1-app-{suffix}", "Approve protocol version v1"), cancellationToken: Ct);
            v1Approve.IsSuccess.Should().BeTrue(v1Approve.Error?.Message);
            v1Approved = v1Approve.Value!;

            // Fork v2 amendment from approved v1 and revise to replace arm.B with arm.C (triggers structural diff).
            var amendment = new ProtocolAmendment(
                "Add cohort C and retire arm B",
                "Protocol amendment for cohort expansion",
                AmendmentClassification.Substantial,
                "Replaces arm.B with arm.C",
                ["arm:C"],
                TransitionPolicy.RequiresReconsent);

            ProtocolVersionId v2Id = ProtocolVersionId.New();
            (await sender.SendAsync(new ForkProtocolVersion(tenantId, v1Approved.ProtocolVersionId, v2Id, amendment, $"v2-fork-{suffix}", "Fork protocol v2 amendment"), cancellationToken: Ct))
                .IsSuccess.Should().BeTrue();

            string revisedContent = ProtocolDesignSamples.Minimal.Replace("\"arm.B\"", "\"arm.C\"", StringComparison.Ordinal)
                .Replace("Arm B", "Arm C", StringComparison.Ordinal);
            (await sender.SendAsync(new ReviseProtocolDraft(tenantId, v2Id, revisedContent, amendment, $"v2-rev-{suffix}", "Revise protocol v2 draft"), cancellationToken: Ct))
                .IsSuccess.Should().BeTrue();

            var v2Submit = await sender.SendAsync(new SubmitProtocolVersionForReview(tenantId, v2Id, $"v2-sub-{suffix}", "Submit protocol v2 for review"), cancellationToken: Ct);
            v2Submit.IsSuccess.Should().BeTrue(v2Submit.Error?.Message);
            v2InReview = v2Submit.Value!;

            // Confirm ProtocolApprovalSimulationGate blocks approving v2 without a reviewed simulation report.
            var v2ApproveTarget = new AttestationTarget(AttestationTarget.ProtocolVersionKind, v2Id.Value, v2InReview.ContentHash!);
            var blockedAttest = await sender.SendAsync(
                new Attest(tenantId, AttestationId.New(), AttestationMeaning.Approved, v2ApproveTarget, clock.UtcNow.AddMinutes(-1), "pwd+otp", $"v2-att-blk-{suffix}", "Attempt approval without sim"),
                cancellationToken: Ct);
            blockedAttest.IsSuccess.Should().BeTrue(blockedAttest.Error?.Message);

            var blockedApproval = await sender.SendAsync(
                new ApproveProtocolVersion(tenantId, v2Id, blockedAttest.Value, $"v2-app-blk-{suffix}", "Should be blocked by simulation gate"),
                cancellationToken: Ct);
            blockedApproval.IsSuccess.Should().BeFalse("K-PROT-2 requires a reviewed SimulationReport before approving an amended protocol version");
        }

        // Run Blueprint amendment impact analysis over HTTP with KernelProtocolVersionId + SaveSimulationReport = true.
        var clinicalTenant = new ClinicalTenantId(tenantId.Value);
        var clinicalStudy = new ClinicalStudyId(studyId.Value);
        GatewayIdentity lead = TestSecurityContext.Identity(actorSubject, "sysadmin") with
        {
            TenantId = clinicalTenant.ToString(),
        };
        GrantBlueprintAuthorities(host.Services, clinicalTenant, lead.UserId, clinicalStudy);
        using HttpClient client = host.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(lead));

        var impactRequest = new AmendmentImpactRequest(
            clinicalTenant,
            clinicalStudy,
            BaselineVersion: "v1.0",
            TargetVersion: "v2.0",
            BaselineVisits: ["VISIT-SCREEN"],
            TargetVisits: ["VISIT-SCREEN"],
            BaselineForms: ["DM"],
            TargetForms: ["DM"],
            BaselineEditChecks: [],
            TargetEditChecks: [],
            RegressionCases: [],
            ReasonForChange: "Run Kernel bitemporal simulation and persist SimulationReport",
            KernelProtocolVersionId: v2InReview.ProtocolVersionId.Value,
            SaveSimulationReport: true,
            IdempotencyKey: $"bp-sim-{suffix}");

        HttpResponseMessage impactResponse = await client.PostAsJsonAsync("/api/v1/blueprint/amendments/impact", impactRequest, SnakeCaseJson, Ct);
        impactResponse.StatusCode.Should().Be(HttpStatusCode.OK, await impactResponse.Content.ReadAsStringAsync(Ct));
        AmendmentBlastRadiusReport? report = await impactResponse.Content.ReadFromJsonAsync<AmendmentBlastRadiusReport>(SnakeCaseJson, Ct);

        report.Should().NotBeNull();
        report!.SimulationReportArtifactId.Should().NotBeNull();
        report.SimulationReportArtifactVersionId.Should().NotBeNull();
        report.SimulationResultHash.Should().NotBeNullOrWhiteSpace();
        report.StructuralDiffCount.Should().BeGreaterThan(0);
        // Replacing arm.B with arm.C is a destructive removal -> PreservesPriorEvidence must be computed as false.
        report.PreservesPriorEvidence.Should().BeFalse();

        // Verify the impact report is persisted and listable via GET /api/v1/blueprint/amendments/impact.
        HttpResponseMessage listImpactsResponse = await client.GetAsync(
            $"/api/v1/blueprint/amendments/impact?tenantKey={clinicalTenant}&studyKey={clinicalStudy}",
            Ct);
        listImpactsResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        List<AmendmentBlastRadiusReport>? listedImpacts = await listImpactsResponse.Content.ReadFromJsonAsync<List<AmendmentBlastRadiusReport>>(SnakeCaseJson, Ct);
        listedImpacts.Should().NotBeNull();
        listedImpacts!.Should().ContainSingle(r => r.AssessmentId == report.AssessmentId && r.SimulationReportArtifactVersionId == report.SimulationReportArtifactVersionId);

        // Sign Part 11 Reviewed attestation over the saved SimulationReport artifact version, then approve v2.
        using (IServiceScope approveScope = host.Services.CreateScope())
        {
            var actorScope = approveScope.ServiceProvider.GetRequiredService<ServiceActorScope>();
            actorScope.Actor = Actor.Person(actorSubject);

            IKernelCommandSender sender = approveScope.ServiceProvider.GetRequiredService<IKernelCommandSender>();
            IClock clock = approveScope.ServiceProvider.GetRequiredService<IClock>();

            var reviewTarget = new AttestationTarget(
                NodeKinds.ArtifactVersion,
                report.SimulationReportArtifactVersionId!.Value,
                report.SimulationResultHash!);
            var reviewAttestation = await sender.SendAsync(
                new Attest(tenantId, AttestationId.New(), AttestationMeaning.Reviewed, reviewTarget, clock.UtcNow.AddMinutes(-1), "pwd+otp", $"v2-rev-att-{suffix}", "Reviewed Blueprint simulation report"),
                cancellationToken: Ct);
            reviewAttestation.IsSuccess.Should().BeTrue(reviewAttestation.Error?.Message);

            var v2ApproveTarget = new AttestationTarget(AttestationTarget.ProtocolVersionKind, v2InReview.ProtocolVersionId.Value, v2InReview.ContentHash!);
            var approveAttestation = await sender.SendAsync(
                new Attest(tenantId, AttestationId.New(), AttestationMeaning.Approved, v2ApproveTarget, clock.UtcNow.AddMinutes(-1), "pwd+otp", $"v2-app-att-{suffix}", "Approve v2 with reviewed simulation"),
                cancellationToken: Ct);
            approveAttestation.IsSuccess.Should().BeTrue(approveAttestation.Error?.Message);

            var approvedV2 = await sender.SendAsync(
                new ApproveProtocolVersion(tenantId, v2InReview.ProtocolVersionId, approveAttestation.Value, $"v2-app-ok-{suffix}", "Approve v2 after Blueprint simulation gate cleared", reviewAttestation.Value),
                cancellationToken: Ct);
            approvedV2.IsSuccess.Should().BeTrue(approvedV2.Error?.Message);
            approvedV2.Value!.Status.Should().Be(ProtocolVersionStatus.Approved);
        }
    }

    private static void GrantBlueprintAuthorities(IServiceProvider services, ClinicalTenantId tenantKey, string userId, ClinicalStudyId studyKey)
    {
        IGxPAuthorityStore authorityStore = services.GetRequiredService<IGxPAuthorityStore>();
        authorityStore.Grant(tenantKey, userId, "blueprint.compilations.write", studyKey.ToString());
        authorityStore.Grant(tenantKey, userId, "blueprint.compilations.read", studyKey.ToString());
        authorityStore.Grant(tenantKey, userId, "blueprint.amendments.analyze", studyKey.ToString());
        authorityStore.Grant(tenantKey, userId, "blueprint.amendments.read", studyKey.ToString());
    }

    private static WebApplicationFactory<Cadence.Platform.Host.Program> CreateLiveHostFactory(
        string connectionString,
        bool configureKernelTestOverrides = false) =>
        new WebApplicationFactory<Cadence.Platform.Host.Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development")
                .UseTestGatewaySecret()
                .UseTestBiometricLivenessKey()
                .UseTestBeaconComprehensionKey()
                .UseSetting("PlatformHost:EnableKernelPersistence", "true")
                .UseSetting("ConnectionStrings:cadence", connectionString)
                .UseSetting("Logging:LogLevel:Default", "Warning")
                .UseSetting("Logging:LogLevel:Microsoft.AspNetCore.Diagnostics", "Error");
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["PlatformHost:EnableKernelPersistence"] = "true",
                    ["ConnectionStrings:cadence"] = connectionString,
                    ["GATEWAY_SECRET"] = TestSecurityContext.GatewaySecret,
                    ["AUDIT_LOG_SECRET_KEY"] = TestSecurityContext.AuditLogSecretKey,
                    ["Security:GatewaySecret"] = TestSecurityContext.GatewaySecret,
                    ["Security:AuditLogSecretKey"] = TestSecurityContext.AuditLogSecretKey,
                });
            });

            builder.ConfigureServices(services =>
            {
                services.Configure<Microsoft.AspNetCore.Http.ProblemDetailsOptions>(o =>
                    o.CustomizeProblemDetails = ctx =>
                    {
                        if (ctx.Exception is not null)
                        {
                            ctx.ProblemDetails.Detail = ctx.Exception.ToString();
                        }
                    });
            });

            if (configureKernelTestOverrides)
            {
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<IAuthorizer>();
                    services.RemoveAll<IAuthorizationProbe>();
                    services.RemoveAll<INodeVisibility>();
                    services.AddSingleton<IAuthorizer>(new TestAuthorizer());
                    services.AddScoped<IAuthorizationProbe>(sp => new AllowAllAuthorizationProbe(sp.GetRequiredService<ICurrentActor>()));
                    services.AddSingleton<INodeVisibility>(new TestNodeVisibility());
                });
            }
        });

    private static readonly SemaphoreSlim MigrationGate = new(1, 1);
    private static bool _schemasMigrated;

    private static async Task MigrateSchemasAsync(string connectionString, CancellationToken ct)
    {
        if (_schemasMigrated)
        {
            return;
        }

        await MigrationGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_schemasMigrated)
            {
                return;
            }

            // ThrowawayPostgresDatabase bootstraps a minimal kernel.tenants stub for standalone product tests.
            // Replace it with the full Kernel schema migration so SimulationEngine, SaveSimulationReport, and
            // ProtocolApprovalSimulationGate run against the real Kernel PostgreSQL schema.
            await using (var bootstrap = new NpgsqlConnection(connectionString))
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

            await KernelDatabase.MigrateAsync(connectionString, ct).ConfigureAwait(false);

            await using (var postgres = new NpgsqlConnection(connectionString))
            {
                await postgres.OpenAsync(ct).ConfigureAwait(false);
                await using var cmd = new NpgsqlCommand("CREATE SCHEMA IF NOT EXISTS blueprint; CREATE SCHEMA IF NOT EXISTS core;", postgres);
                await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            DbContextOptions<CoreSignatureTokenDbContext> coreOptions = new DbContextOptionsBuilder<CoreSignatureTokenDbContext>()
                .UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", CoreSignatureTokenDbContext.CoreSchemaName))
                .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
                .Options;
            await using (var coreContext = new CoreSignatureTokenDbContext(coreOptions))
            {
                await coreContext.Database.MigrateAsync(ct).ConfigureAwait(false);
            }

            DbContextOptions<CoreAuthorityDbContext> coreAuthorityOptions = new DbContextOptionsBuilder<CoreAuthorityDbContext>()
                .UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable(CoreAuthorityDbContext.MigrationsHistoryTableName, CoreAuthorityDbContext.CoreSchemaName))
                .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
                .Options;
            await using (var coreAuthorityContext = new CoreAuthorityDbContext(coreAuthorityOptions))
            {
                await coreAuthorityContext.Database.MigrateAsync(ct).ConfigureAwait(false);
            }

            DbContextOptions<BlueprintDbContext> blueprintOptions = new DbContextOptionsBuilder<BlueprintDbContext>()
                .UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", BlueprintDbContext.BlueprintSchemaName))
                .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
                .Options;
            await using var blueprintContext = new BlueprintDbContext(blueprintOptions);
            await blueprintContext.Database.MigrateAsync(ct).ConfigureAwait(false);

            _schemasMigrated = true;
        }
        finally
        {
            MigrationGate.Release();
        }
    }

    private static async Task RegisterCanonicalTenantAsync(string connectionString, ClinicalTenantId tenant, CancellationToken ct)
    {
        await using var postgres = new NpgsqlConnection(connectionString);
        await postgres.OpenAsync(ct).ConfigureAwait(false);
        await using var insert = new NpgsqlCommand(
            """
            INSERT INTO kernel.tenants (id, code, name, is_active, created_at, created_by, reason_for_change, version_index)
            VALUES (@id, @code, 'Blueprint Postgres test tenant', true, CURRENT_TIMESTAMP, 'blueprint-pg-test', 'Seed canonical tenant', 1)
            ON CONFLICT (id) DO NOTHING
            """,
            postgres);
        insert.Parameters.AddWithValue("id", tenant.Value);
        insert.Parameters.AddWithValue("code", tenant.ToString());
        await insert.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static async Task<long> CountRowsAsync(NpgsqlConnection conn, string table, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand($"SELECT COUNT(*) FROM {table}", conn);
        return (long)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
    }

    private static async Task SetTenantAsync(NpgsqlConnection conn, Guid tenant, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("SELECT set_config('cadence.tenant_id', @tenant, false)", conn);
        cmd.Parameters.AddWithValue("tenant", tenant.ToString("D"));
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static async Task ExecuteSqlAsync(NpgsqlConnection conn, string sql, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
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
