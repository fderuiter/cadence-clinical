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
using Cadence.IntegrationTests.Database;
using Cadence.Products.Folio.Contracts;
using Cadence.Products.Folio.Persistence;
using Cadence.Products.Vigil.Contracts;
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

using Npgsql;

using Xunit;

namespace Cadence.IntegrationTests.Vigil;

[Trait("Category", "Integration")]
public sealed class VigilHostTests(ThrowawayPostgresDatabase database) : IClassFixture<ThrowawayPostgresDatabase>
{
    private const string NonLiveConnection = "Host=localhost;Port=5432;Database=cadence_test;Username=cadence_test";
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task VigilRoutes_DenyAnonymousAndUnassignedStudyAndSite()
    {
        await using var host = CreateFactory(NonLiveConnection);
        using HttpClient anonymous = host.CreateClient();
        string path = $"{ScopedPath(ClinicalStudyId.New(), ClinicalSiteId.New())}/safety-cases/{Guid.CreateVersion7():D}";
        using HttpResponseMessage unauthenticated = await anonymous.GetAsync(path, Ct);
        unauthenticated.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        GatewayIdentity outsideSite = TestSecurityContext.Identity("vigil-outside", "sysadmin") with
        {
            TenantId = ClinicalTenantId.New().ToString(),
            StudyIds = ["*"],
            SiteIds = ["different-site"],
        };
        using HttpClient outside = host.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(outsideSite));
        using HttpResponseMessage response = await outside.GetAsync(path, Ct);
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task VigilE2b_UsesExistingIchTemplateAndReturnsValidatedEscapedXml()
    {
        await using var host = CreateFactory(NonLiveConnection);
        ClinicalTenantId tenant = ClinicalTenantId.New();
        GatewayIdentity identity = TestSecurityContext.Identity("vigil-export-reviewer", "sysadmin") with
        {
            TenantId = tenant.ToString(),
            StudyIds = ["STUDY-FIX"],
            SiteIds = ["*"],
        };
        host.Services.GetRequiredService<IGxPAuthorityStore>().Grant(tenant, identity.UserId, "vigil.e2b.export");
        using HttpClient client = host.CreateSignedClient(identity);
        using var report = new StringContent(
            """
            {
              "header": {
                "batch_number": "BATCH-FIX-0001",
                "batch_sender_identifier": "CADENCE-FIX-SENDER",
                "batch_receiver_identifier": "FIX-RECEIVER",
                "batch_transmission_date": "20251020091500+0000",
                "message_identifier": "MSG-FIX-0001",
                "message_sender_identifier": "CADENCE-FIX-SENDER",
                "message_receiver_identifier": "FIX-RECEIVER"
              },
              "safety_report": {
                "sender_safety_report_id": "XX-CADENCE-FIX-0001",
                "creation_date": "20251020090000+0000",
                "report_type": "2",
                "first_received_date": "20251015",
                "most_recent_information_date": "20251018",
                "fulfils_local_criteria_for_expedited_report": true,
                "worldwide_unique_case_id": "XX-CADENCE-FIX-0001",
                "first_sender": "2"
              },
              "primary_sources": [{"qualification":"1","country_code":"NL","primary_for_regulatory_purposes":true}],
              "sender": {"sender_type":"1","organisation":"Fixture Sponsor"},
              "study": {"study_type":"1","sponsor_study_number":"STUDY-FIX","study_name":"Synthetic study"},
              "patient": {"patient_id":"PT-FIX-0001","sex":"2","age":54,"age_unit":"a"},
              "reactions": [
                {
                  "meddra_coding": {"version":"27.1","llt_code":"10019663"},
                  "reaction_term":"Hepatic failure",
                  "reaction_term_language":"eng",
                  "start_date":"20250619",
                  "outcome":"5",
                  "results_in_death":true
                }
              ],
              "drugs": [{"drug_role":"1","drug_name":"Fixture-Compound","action_taken_with_drug":"1"}],
              "narrative": "Synthetic review A & B"
            }
            """, Encoding.UTF8, "application/json");
        using HttpResponseMessage response = await client.PostAsync("/api/v1/vigil/icsr/render", report, Ct);
        string rendered = await response.Content.ReadAsStringAsync(Ct);
        response.StatusCode.Should().Be(HttpStatusCode.OK, rendered);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/xml");
        rendered.Should().Contain("MCCI_IN200100UV01").And.Contain("Synthetic review A &amp; B");
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    [KernelRule("K-AUTH-4")]
    [KernelRule("K-PROV-2")]
    public async Task Postgres_CecStepUpBlindedDeterminationAndFolioSaeProjection()
    {
        database.SkipIfUnavailable();
        await MigrateAsync(database.ConnectionString!, Ct);
        ClinicalTenantId tenant = ClinicalTenantId.New();
        await RegisterCanonicalTenantAsync(database.AdminDatabaseConnectionString!, tenant);
        var lockGuard = new TestClinicalWriteLock();
        await using var host = CreateFactory(database.ConnectionString!, lockGuard);
        ClinicalStudyId study = ClinicalStudyId.New();
        ClinicalSiteId site = ClinicalSiteId.New();
        ClinicalParticipantId participant = ClinicalParticipantId.New();
        string path = ScopedPath(study, site);
        const string actor = "verified-cec-chair";
        GatewayIdentity identity = TestSecurityContext.Identity(actor, "sysadmin") with
        {
            TenantId = tenant.ToString(),
            StudyIds = [study.ToString()],
            SiteIds = [site.ToString()],
        };
        IGxPAuthorityStore authorityStore = host.Services.GetRequiredService<IGxPAuthorityStore>();
        foreach (string capability in new[]
        {
            "vigil.safety.manage",
            "vigil.reconciliation.run",
            "vigil.cec.manage",
            "vigil.cec.adjudicate",
            "folio.forms.write",
            "folio.forms.sign",
        })
        {
            authorityStore.Grant(tenant, actor, capability);
        }

        using HttpClient client = host.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(identity));
        var onset = new DateOnly(2026, 11, 30);

        using HttpResponseMessage create = await client.PostAsJsonAsync($"{path}/safety-cases",
            new RegisterSafetyCase("EVT-001", participant, "Observed reaction", onset, true, "Record scoped case"), JsonOptions, Ct);
        create.StatusCode.Should().Be(HttpStatusCode.Created, await create.Content.ReadAsStringAsync(Ct));
        var safety = (await create.Content.ReadFromJsonAsync<SafetyCaseSummary>(JsonOptions, Ct))!;

        Guid formId = Guid.CreateVersion7();
        const long formVersionIndex = 2;
        using (IServiceScope seedScope = host.Services.CreateScope())
        {
            FolioDbContext folioDb = seedScope.ServiceProvider.GetRequiredService<FolioDbContext>();
            await folioDb.Database.MigrateAsync(Ct);
            await using var seedConn = new NpgsqlConnection(database.ConnectionString!);
            await seedConn.OpenAsync(Ct);
            await using var seedCmd = new NpgsqlCommand(
                """
                SELECT set_config('cadence.tenant_id', @tenantText, false);
                INSERT INTO folio.folio_form_records
                    ("Id", tenant_id, study_key, site_key, participant_key, "VisitCode", "FormCode", "Status", "ObservationsJson", "SignatureReceiptId", "AuditBlockHash", "UpdatedAtUtc", "CreatedAt", "CreatedBy", "ReasonForChange", "VersionIndex")
                VALUES
                    (@formId, @tenantId, @studyId, @siteId, @participantId, 'VISIT-1', 'SAE', 'Signed', '{}', 'sig-receipt-01', 'hash-sae-01', NOW(), NOW(), @actor, 'Sign source eCRF', @versionIndex);
                """,
                seedConn);
            seedCmd.Parameters.AddWithValue("tenantText", tenant.ToString());
            seedCmd.Parameters.AddWithValue("formId", formId);
            seedCmd.Parameters.AddWithValue("tenantId", tenant.Value);
            seedCmd.Parameters.AddWithValue("studyId", study.Value);
            seedCmd.Parameters.AddWithValue("siteId", site.Value);
            seedCmd.Parameters.AddWithValue("participantId", participant.Value);
            seedCmd.Parameters.AddWithValue("actor", actor);
            seedCmd.Parameters.AddWithValue("versionIndex", formVersionIndex);
            await seedCmd.ExecuteNonQueryAsync(Ct);
        }

        using HttpResponseMessage reconcile = await client.PostAsJsonAsync($"{path}/safety-cases/{safety.Id:D}/reconciliation",
            new ReconcileSae(formId, formVersionIndex, "Compare signed sources"), JsonOptions, Ct);
        reconcile.StatusCode.Should().Be(HttpStatusCode.Created, await reconcile.Content.ReadAsStringAsync(Ct));
        var result = (await reconcile.Content.ReadFromJsonAsync<SaeReconciliationSummary>(JsonOptions, Ct))!;
        result.FolioRevision.Should().Be(formVersionIndex);
        result.ComparisonVersion.Should().Be("sae-field-compare/v1");
        result.Discrepancies.Select(row => row.Field).Should().BeEquivalentTo("AE_TERM", "AE_ONSET_DATE", "AE_SERIOUS");

        using HttpResponseMessage dossier = await client.PostAsJsonAsync($"{path}/cec/dossiers",
            new RegisterCecDossier("CEC-1", safety.Id, "MASK-1", "Confirmed", "Unconfirmed", "Escalate discordance"),
            JsonOptions, Ct);
        dossier.StatusCode.Should().Be(HttpStatusCode.Created, await dossier.Content.ReadAsStringAsync(Ct));

        string chairRoute = $"{path}/cec/dossiers/CEC-1/chair-adjudicate";
        var decision = new ChairAdjudication("Confirmed", null, onset, "Chair reviewed source", "I finalize the adjudication", 1);
        using HttpResponseMessage unsigned = await client.PostAsJsonAsync(chairRoute, decision, JsonOptions, Ct);
        unsigned.StatusCode.Should().BeOneOf(HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden);

        lockGuard.IsWritable = false;
        using var locked = new HttpRequestMessage(HttpMethod.Post, chairRoute) { Content = JsonContent.Create(decision, options: JsonOptions) };
        locked.Headers.Add(GatewayHeaders.SigToken, TestSecurityContext.CreateSigToken(actor, chairRoute, "vigil.cec.chair_adjudicate"));
        using HttpResponseMessage blocked = await client.SendAsync(locked, Ct);
        blocked.StatusCode.Should().Be(HttpStatusCode.Locked);
        lockGuard.IsWritable = true;

        using var signed = new HttpRequestMessage(HttpMethod.Post, chairRoute) { Content = JsonContent.Create(decision, options: JsonOptions) };
        signed.Headers.Add(GatewayHeaders.SigToken, TestSecurityContext.CreateSigToken(actor, chairRoute, "vigil.cec.chair_adjudicate"));
        using HttpResponseMessage adjudicated = await client.SendAsync(signed, Ct);
        adjudicated.StatusCode.Should().Be(HttpStatusCode.OK, await adjudicated.Content.ReadAsStringAsync(Ct));
        string json = await adjudicated.Content.ReadAsStringAsync(Ct);
        json.Should().NotContain("participant_key").And.NotContain("treatment_arm").And.NotContain("site_key");
        var finalized = (await adjudicated.Content.ReadFromJsonAsync<CecDossierSummary>(JsonOptions, Ct))!;
        finalized.VersionIndex.Should().Be(2);
        finalized.Determination!.SignerId.Should().Be(actor);
        finalized.Determination.SigningIntent.Should().Be(decision.SigningIntent);
        lockGuard.LastTarget.Should().Be((study.ToString(), site.ToString(), participant.ToString()));

        await using var connection = new NpgsqlConnection(database.ConnectionString!);
        await connection.OpenAsync(Ct);
        await using (var bind = new NpgsqlCommand("SELECT set_config('cadence.tenant_id', @tenant, false)", connection))
        {
            bind.Parameters.AddWithValue("tenant", tenant.ToString());
            await bind.ExecuteNonQueryAsync(Ct);
        }

        await using var entries = new NpgsqlCommand(
            """
            SELECT "UserId", "ReasonForChange", "PredecessorHash", "BlockHash"
            FROM "vigil"."audit_log_entries"
            WHERE "EntityName" = 'CecDossier'
            ORDER BY "VersionIndex"
            """, connection);
        await using NpgsqlDataReader audit = await entries.ExecuteReaderAsync(Ct);
        (await audit.ReadAsync(Ct)).Should().BeTrue();
        string initialBlock = audit.GetString(3);
        (await audit.ReadAsync(Ct)).Should().BeTrue();
        audit.GetString(0).Should().Be(actor);
        audit.GetString(1).Should().Be(decision.SigningIntent);
        audit.GetString(2).Should().Be(initialBlock);
        audit.GetString(3).Should().NotBe(initialBlock);
        (await audit.ReadAsync(Ct)).Should().BeFalse();
    }

    private static string ScopedPath(ClinicalStudyId study, ClinicalSiteId site) =>
        $"/api/v1/vigil/studies/{study}/sites/{site}";

    internal static async Task MigrateAsync(string connection, CancellationToken ct)
    {
        await using (var postgres = new NpgsqlConnection(connection))
        {
            await postgres.OpenAsync(ct).ConfigureAwait(false);
            await using var configureSchema = new NpgsqlCommand("CREATE SCHEMA IF NOT EXISTS vigil; CREATE SCHEMA IF NOT EXISTS core;", postgres);
            await configureSchema.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        var coreTokenOptions = new DbContextOptionsBuilder<CoreSignatureTokenDbContext>()
            .UseNpgsql(connection, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", CoreSignatureTokenDbContext.CoreSchemaName))
            .ConfigureWarnings(warnings => warnings.Ignore(RelationalEventId.PendingModelChangesWarning))
            .Options;
        await using (var coreTokenContext = new CoreSignatureTokenDbContext(coreTokenOptions))
        {
            await coreTokenContext.Database.MigrateAsync(ct).ConfigureAwait(false);
        }

        var coreAuditOptions = new DbContextOptionsBuilder<CoreAuditDbContext>()
            .UseNpgsql(connection, npgsql => npgsql.MigrationsHistoryTable(CoreAuditDbContext.MigrationsHistoryTableName, CoreAuditDbContext.CoreSchemaName))
            .Options;
        await using (var coreAuditContext = new CoreAuditDbContext(coreAuditOptions))
        {
            await coreAuditContext.Database.MigrateAsync(ct).ConfigureAwait(false);
        }

        var coreAuthorityOptions = new DbContextOptionsBuilder<CoreAuthorityDbContext>()
            .UseNpgsql(connection, npgsql => npgsql.MigrationsHistoryTable(CoreAuthorityDbContext.MigrationsHistoryTableName, CoreAuthorityDbContext.CoreSchemaName))
            .Options;
        await using (var coreAuthorityContext = new CoreAuthorityDbContext(coreAuthorityOptions))
        {
            await coreAuthorityContext.Database.MigrateAsync(ct).ConfigureAwait(false);
        }

        var options = new DbContextOptionsBuilder<VigilDbContext>()
            .UseNpgsql(connection, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", VigilDbContext.VigilSchemaName))
            .ConfigureWarnings(warnings => warnings.Ignore(RelationalEventId.PendingModelChangesWarning))
            .Options;
        await using var context = new VigilDbContext(options);
        await context.Database.MigrateAsync(ct).ConfigureAwait(false);
    }

    private static async Task RegisterCanonicalTenantAsync(string connection, ClinicalTenantId tenant)
    {
        await using var postgres = new NpgsqlConnection(connection);
        await postgres.OpenAsync(Ct).ConfigureAwait(false);
        await using var insert = new NpgsqlCommand(
            """
            INSERT INTO kernel.tenants (id, code, name, is_active) VALUES (@id, @code, 'Vigil host test tenant', true)
            """, postgres);
        insert.Parameters.AddWithValue("id", tenant.Value);
        insert.Parameters.AddWithValue("code", tenant.ToString());
        await insert.ExecuteNonQueryAsync(Ct).ConfigureAwait(false);
    }

    private static WebApplicationFactory<Cadence.Platform.Host.Program> CreateFactory(
        string connection, TestClinicalWriteLock? lockGuard = null) =>
        new WebApplicationFactory<Cadence.Platform.Host.Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development").UseTestGatewaySecret().UseTestBiometricLivenessKey()
                .UseTestPlatformHostSettings(connection);
            builder.ConfigureAppConfiguration((_, config) =>
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["PlatformHost:EnableKernelPersistence"] = "false",
                    ["ConnectionStrings:cadence"] = connection,
                    ["AUDIT_LOG_SECRET_KEY"] = TestSecurityContext.AuditLogSecretKey,
                    ["Security:AuditLogSecretKey"] = TestSecurityContext.AuditLogSecretKey,
                }));
            builder.ConfigureServices(services => services.AddSingleton<IGxPClinicalWriteLock>(lockGuard ?? new TestClinicalWriteLock()));
        });

    private sealed class TestClinicalWriteLock : IGxPClinicalWriteLock
    {
        public bool IsWritable { get; set; } = true;

        public (string Study, string? Site, string? Participant) LastTarget { get; private set; }

        public Task<bool> IsWritableAsync(string studyCode, string? siteCode, string? subjectCode, CancellationToken cancellationToken)
        {
            LastTarget = (studyCode, siteCode, subjectCode);
            return Task.FromResult(IsWritable);
        }
    }
}
