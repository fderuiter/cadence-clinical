using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Products.Blueprint.Contracts;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Security;
using Cadence.TestSupport.Hosting;

using FluentAssertions;

using Npgsql;

using Xunit;

namespace Cadence.Products.Blueprint.IntegrationTests;

/// <summary>
/// Live PostgreSQL integration tests for Cadence Blueprint hosted on <see cref="SingleProductTestHost"/>,
/// verifying durable persistence across host restarts, deterministic USDM v4 / ODM v1.3.2 compilation,
/// audit attribution, and forced PostgreSQL Row-Level Security under a <c>NOSUPERUSER NOBYPASSRLS</c> role.
/// </summary>
[Trait("Category", "Integration")]
public sealed class BlueprintPostgresIntegrationTests(BlueprintPostgresFixture fixture)
    : IClassFixture<BlueprintPostgresFixture>
{
    private static readonly JsonSerializerOptions SnakeCaseJson = BlueprintPostgresFixture.SnakeCaseJson;

    private static readonly string[] BlueprintTenantTables =
    [
        "audit_log_entries",
        "blueprint_protocol_builds",
        "blueprint_compilation_artifacts",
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
        fixture.SkipIfUnavailable();
        string connection = fixture.AdminDatabaseConnectionString!;

        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        await BlueprintPostgresFixture.RegisterCanonicalTenantAsync(connection, tenantKey, Ct);

        GatewayIdentity designer = TestSecurityContext.Identity("blueprint-pg-designer", "sysadmin") with
        {
            TenantId = tenantKey.ToString(),
        };

        BlueprintCompilationArtifact usdmFirst;
        BlueprintCompilationArtifact odmFirst;

        // Host instance 1: compile USDM v4 JSON and ODM v1.3.2 XML, plus verify 400 on malformed ODM.
        await using (SingleProductTestHost host1 = await BlueprintPostgresFixture.StartLiveHostAsync(connection, cancellationToken: Ct))
        {
            BlueprintPostgresFixture.GrantBlueprintAuthorities(host1.Services, tenantKey, designer.UserId, studyKey);
            using HttpClient client1 = host1.CreateSignedClient(designer);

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
        await using (SingleProductTestHost host2 = await BlueprintPostgresFixture.StartLiveHostAsync(connection, cancellationToken: Ct))
        {
            BlueprintPostgresFixture.GrantBlueprintAuthorities(host2.Services, tenantKey, designer.UserId, studyKey);
            using HttpClient client2 = host2.CreateSignedClient(designer);

            HttpResponseMessage listResponse = await client2.GetAsync(
                $"/api/v1/blueprint/compilations?tenantKey={tenantKey}&studyKey={studyKey}",
                Ct);
            listResponse.StatusCode.Should().Be(HttpStatusCode.OK, await listResponse.Content.ReadAsStringAsync(Ct));
            List<BlueprintCompilationArtifact>? persisted = await listResponse.Content.ReadFromJsonAsync<List<BlueprintCompilationArtifact>>(SnakeCaseJson, Ct);

            persisted.Should().NotBeNull();
            persisted!.Should().HaveCount(2);
            persisted.Should().Contain(b => b.BuildId == usdmFirst.BuildId && b.BuildFingerprint == usdmFirst.BuildFingerprint && b.OpenRosaXml == null && b.CanonicalUsdmSha256 != null);
            persisted.Should().Contain(b => b.BuildId == odmFirst.BuildId && b.BuildFingerprint == odmFirst.BuildFingerprint && b.OpenRosaXml == null && b.CanonicalUsdmSha256 != null);

            // Version-bound detail retrieval returns all persisted payloads and checksums across restart.
            HttpResponseMessage detailResponse = await client2.GetAsync($"/api/v1/blueprint/compilations/{usdmFirst.BuildId:D}", Ct);
            detailResponse.StatusCode.Should().Be(HttpStatusCode.OK, await detailResponse.Content.ReadAsStringAsync(Ct));
            BlueprintCompilationDetail? detail = await detailResponse.Content.ReadFromJsonAsync<BlueprintCompilationDetail>(SnakeCaseJson, Ct);
            detail.Should().NotBeNull();
            detail!.CanonicalUsdmJson.Should().NotBeNullOrWhiteSpace();
            detail.OpenRosaXml.Should().Be(usdmFirst.OpenRosaXml);
            detail.DdfIrJson.Should().Be(usdmFirst.DdfIrJson);
            detail.OdmXml.Should().Be(usdmFirst.OdmXml);
            detail.ImportNotes.Should().Contain(n => n.Contains("C49677", StringComparison.Ordinal));
            detail.ArtifactChecksums.CanonicalUsdmSha256.Should().HaveLength(64);
            detail.ArtifactChecksums.OpenRosaSha256.Should().HaveLength(64);
            detail.ArtifactChecksums.DdfIrSha256.Should().HaveLength(64);
            detail.ArtifactChecksums.OdmXmlSha256.Should().HaveLength(64);

            // Artifact download streams raw UTF-8 with ETag, X-Content-SHA256, and deterministic Content-Type.
            foreach ((string artifactType, string expectedContentType, string expectedSha) in new[]
            {
                ("usdm", "application/json", detail.ArtifactChecksums.CanonicalUsdmSha256!),
                ("openrosa", "application/xml", detail.ArtifactChecksums.OpenRosaSha256!),
                ("ddf-ir", "application/json", detail.ArtifactChecksums.DdfIrSha256!),
                ("odm", "application/xml", detail.ArtifactChecksums.OdmXmlSha256!),
            })
            {
                HttpResponseMessage dlResp = await client2.GetAsync($"/api/v1/blueprint/compilations/{usdmFirst.BuildId:D}/artifacts/{artifactType}", Ct);
                dlResp.StatusCode.Should().Be(HttpStatusCode.OK);
                dlResp.Content.Headers.ContentType!.MediaType.Should().Be(expectedContentType);
                dlResp.Headers.ETag!.Tag.Should().Be($"\"{expectedSha}\"");
                dlResp.Headers.GetValues("X-Content-SHA256").Should().ContainSingle().Which.Should().Be(expectedSha);
                (await dlResp.Content.ReadAsStringAsync(Ct)).Should().NotBeNullOrWhiteSpace();
            }

            HttpResponseMessage unknownTypeResp = await client2.GetAsync($"/api/v1/blueprint/compilations/{usdmFirst.BuildId:D}/artifacts/unknown", Ct);
            unknownTypeResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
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
        fixture.SkipIfUnavailable();
        string admin = fixture.AdminDatabaseConnectionString!;
        string rlsConn = fixture.RlsConnectionString!;

        await using var adminConn = new NpgsqlConnection(admin);
        await adminConn.OpenAsync(Ct);

        foreach (string table in BlueprintTenantTables)
        {
            await using var metadata = new NpgsqlCommand(
                """
                SELECT c.relrowsecurity AND c.relforcerowsecurity
                FROM pg_class c
                JOIN pg_namespace n ON n.oid = c.relnamespace
                WHERE n.nspname = 'blueprint' AND c.relname = @table
                """,
                adminConn);
            metadata.Parameters.AddWithValue("table", table);
            (await metadata.ExecuteScalarAsync(Ct)).Should().Be(true, "forced tenant RLS is mandatory for blueprint.{0}", table);
        }

        Guid tenantA = Guid.CreateVersion7();
        Guid tenantB = Guid.CreateVersion7();

        const string insertBuildSql = """
            INSERT INTO blueprint.blueprint_protocol_builds
                ("Id", tenant_id, study_key, "ProtocolVersion", "BuildFingerprint", "ScheduleOfActivitiesCount", "EditCheckCount", "AuditBlockHash", "CompiledAtUtc", "CreatedAt", "CreatedBy", "ReasonForChange", "VersionIndex")
            VALUES (@id, @tenant, @study, 'v1.0', repeat('a', 64), 2, 1, repeat('b', 64), CURRENT_TIMESTAMP, CURRENT_TIMESTAMP, 'bp-rls-proof', 'Seed RLS build', 1)
            """;

        const string insertArtifactSql = """
            INSERT INTO blueprint.blueprint_compilation_artifacts
                ("BuildId", tenant_id, study_key, "CanonicalUsdmJson", "ImportNotesJson", "StagedConceptsJson", "CreatedAt", "CreatedBy", "ReasonForChange", "VersionIndex")
            VALUES (@id, @tenant, @study, '{"study":"rls-proof"}', '[]', '[]', CURRENT_TIMESTAMP, 'bp-rls-proof', 'Seed RLS artifact', 1)
            """;

        const string insertImpactSql = """
            INSERT INTO blueprint.blueprint_amendment_impacts
                ("Id", tenant_id, study_key, "BaselineVersion", "TargetVersion", "AffectedVisitsJson", "AffectedFormsJson", "AffectedEditChecksJson", "RegressedRuleIdsJson", "PreservesPriorEvidence", "AuditBlockHash", "EvaluatedAtUtc", "CreatedAt", "CreatedBy", "ReasonForChange", "VersionIndex")
            VALUES (gen_random_uuid(), @tenant, gen_random_uuid(), 'v1.0', 'v2.0', '["V1"]', '["DM"]', '["EC1"]', '[]', true, repeat('c', 64), CURRENT_TIMESTAMP, CURRENT_TIMESTAMP, 'bp-rls-proof', 'Seed RLS impact', 1)
            """;

        Guid buildIdTenantA = Guid.Empty;
        foreach (Guid t in new[] { tenantA, tenantB })
        {
            Guid buildId = Guid.CreateVersion7();
            Guid studyId = Guid.CreateVersion7();
            if (t == tenantA)
            {
                buildIdTenantA = buildId;
            }

            await using (var cmd = new NpgsqlCommand(insertBuildSql, adminConn))
            {
                cmd.Parameters.AddWithValue("id", buildId);
                cmd.Parameters.AddWithValue("tenant", t);
                cmd.Parameters.AddWithValue("study", studyId);
                await cmd.ExecuteNonQueryAsync(Ct);
            }

            await using (var cmd = new NpgsqlCommand(insertArtifactSql, adminConn))
            {
                cmd.Parameters.AddWithValue("id", buildId);
                cmd.Parameters.AddWithValue("tenant", t);
                cmd.Parameters.AddWithValue("study", studyId);
                await cmd.ExecuteNonQueryAsync(Ct);
            }

            await using (var cmd = new NpgsqlCommand(insertImpactSql, adminConn))
            {
                cmd.Parameters.AddWithValue("tenant", t);
                await cmd.ExecuteNonQueryAsync(Ct);
            }
        }

        // Direct SQL UPDATE and DELETE on blueprint_compilation_artifacts must be rejected with SQLSTATE 23000.
        await using (var updateCmd = new NpgsqlCommand(
            """UPDATE blueprint.blueprint_compilation_artifacts SET "CanonicalUsdmJson" = '{}' WHERE "BuildId" = @id""",
            adminConn))
        {
            updateCmd.Parameters.AddWithValue("id", buildIdTenantA);
            Func<Task> attempt = async () => { await updateCmd.ExecuteNonQueryAsync(Ct); };
            (await attempt.Should().ThrowAsync<PostgresException>())
                .Which.SqlState.Should().Be("23000", "BEFORE UPDATE trigger must enforce artifact immutability");
        }

        await using (var deleteCmd = new NpgsqlCommand(
            """DELETE FROM blueprint.blueprint_compilation_artifacts WHERE "BuildId" = @id""",
            adminConn))
        {
            deleteCmd.Parameters.AddWithValue("id", buildIdTenantA);
            Func<Task> attempt = async () => { await deleteCmd.ExecuteNonQueryAsync(Ct); };
            (await attempt.Should().ThrowAsync<PostgresException>())
                .Which.SqlState.Should().Be("23000", "BEFORE DELETE trigger must enforce artifact immutability");
        }

        await using var rls = new NpgsqlConnection(rlsConn);
        await rls.OpenAsync(Ct);

        // No tenant context set -> 0 rows visible.
        (await CountRowsAsync(rls, "blueprint.blueprint_protocol_builds", Ct)).Should().Be(0L);
        (await CountRowsAsync(rls, "blueprint.blueprint_compilation_artifacts", Ct)).Should().Be(0L);
        (await CountRowsAsync(rls, "blueprint.blueprint_amendment_impacts", Ct)).Should().Be(0L);

        // Tenant B context -> sees only Tenant B (1 row each), and inserting Tenant A is rejected by RLS.
        await SetTenantAsync(rls, tenantB, Ct);
        (await CountRowsAsync(rls, "blueprint.blueprint_protocol_builds", Ct)).Should().Be(1L);
        (await CountRowsAsync(rls, "blueprint.blueprint_compilation_artifacts", Ct)).Should().Be(1L);
        (await CountRowsAsync(rls, "blueprint.blueprint_amendment_impacts", Ct)).Should().Be(1L);

        await using (var crossTenantInsert = new NpgsqlCommand(insertBuildSql, rls))
        {
            crossTenantInsert.Parameters.AddWithValue("id", Guid.CreateVersion7());
            crossTenantInsert.Parameters.AddWithValue("tenant", tenantA);
            crossTenantInsert.Parameters.AddWithValue("study", Guid.CreateVersion7());
            Func<Task> attempt = async () => { await crossTenantInsert.ExecuteNonQueryAsync(Ct); };
            (await attempt.Should().ThrowAsync<PostgresException>())
                .Which.SqlState.Should().Be(PostgresErrorCodes.InsufficientPrivilege);
        }

        // Tenant A context -> sees only Tenant A (1 row each).
        await SetTenantAsync(rls, tenantA, Ct);
        (await CountRowsAsync(rls, "blueprint.blueprint_protocol_builds", Ct)).Should().Be(1L);
        (await CountRowsAsync(rls, "blueprint.blueprint_compilation_artifacts", Ct)).Should().Be(1L);
        (await CountRowsAsync(rls, "blueprint.blueprint_amendment_impacts", Ct)).Should().Be(1L);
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
}
