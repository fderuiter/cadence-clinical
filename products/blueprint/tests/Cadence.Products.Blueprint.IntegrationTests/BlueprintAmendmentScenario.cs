using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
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
using Cadence.Kernel.Lineage;
using Cadence.Kernel.Persistence;
using Cadence.Kernel.Persistence.Navigation;
using Cadence.Kernel.Persistence.Simulation;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.References;
using Cadence.Kernel.Simulation;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;
using Cadence.Products.Blueprint.Contracts;
using Cadence.Products.Blueprint.Persistence;
using Cadence.Security.Authentication;
using Cadence.Testing.Security;
using Cadence.TestSupport.Hosting;

using FluentAssertions;

using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Npgsql;

using Xunit;

namespace Cadence.Products.Blueprint.IntegrationTests;

/// <summary>
/// Drives a protocol amendment through the production Blueprint and Kernel pipelines on PostgreSQL: a study whose
/// approved baseline was compiled and promoted by Blueprint, optionally with a collected value, and an amended build
/// forked from it.
/// </summary>
internal static class BlueprintAmendmentScenario
{
    private const string KernelActor = "bp-amend-kernel";

    private static readonly JsonSerializerOptions SnakeCaseJson = BlueprintPostgresFixture.SnakeCaseJson;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A clinical write lock whose state a test controls.</summary>
    public sealed class ControllableWriteLock : IGxPClinicalWriteLock
    {
        public bool IsWritable { get; set; } = true;

        public Task<bool> IsWritableAsync(string studyCode, string? siteCode, string? subjectCode, CancellationToken cancellationToken) =>
            Task.FromResult(IsWritable);
    }

    public static Task<SingleProductTestHost> StartHostAsync(string connection, IGxPClinicalWriteLock? writeLock = null) =>
        BlueprintPostgresFixture.StartLiveHostAsync(
            connection,
            builder => builder.ConfigureServices(services =>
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
                services.AddSingleton<IAuthorizer>(new AllowAllAuthorizer());
                services.AddScoped<IAuthorizationProbe>(sp => new AllowAllAuthorizationProbe(sp.GetRequiredService<ICurrentActor>()));
                services.AddSingleton<INodeVisibility>(new AllowAllNodeVisibility());
                if (writeLock is not null)
                {
                    services.Replace(ServiceDescriptor.Singleton(writeLock));
                }
            }),
            Ct);

    public static async Task<TenantId> NewTenantAsync(SingleProductTestHost host)
    {
        TenantId tenant = TenantId.New();
        await OkAsync(host, new ProvisionTenant(tenant, tenant.Value.ToString("D"), $"Amend Tenant {tenant.Value:N}", Key(), "Amendment test"));
        return tenant;
    }

    public static async Task<StudyId> NewStudyAsync(SingleProductTestHost host, TenantId tenant)
    {
        StudyId study = StudyId.New();
        string suffix = study.Value.ToString("N")[^12..];
        OrganizationId sponsor = OrganizationId.New();
        await OkAsync(host, new RegisterOrganization(tenant, sponsor, $"ORG-{suffix}", $"Sponsor {suffix}", OrganizationKind.Sponsor, Key(), "Amendment test"));
        await OkAsync(host, new RegisterStudy(tenant, study, sponsor, $"STUDY-{suffix}", $"Amendment Study {suffix}", "Phase 2", Key(), "Amendment test"));
        return study;
    }

    public static async Task<BlueprintCompilationArtifact> CompileAsync(HttpClient client, TenantId tenant, StudyId study, string version, string usdm)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/v1/blueprint/compilations",
            new BlueprintCompilationRequest(Tenant(tenant), Study(study), version, usdm, [], [], $"Compile {version}", "usdm_json", $"{version}.usdm.json"),
            SnakeCaseJson,
            Ct);
        string body = await response.Content.ReadAsStringAsync(Ct);
        response.StatusCode.Should().Be(HttpStatusCode.OK, body);
        return JsonSerializer.Deserialize<BlueprintCompilationArtifact>(body, SnakeCaseJson)!;
    }

    public static async Task<HttpResponseMessage> SendPromoteAsync(
        SingleProductTestHost host, HttpClient client, string userId, TenantId tenant, Guid buildId, ProtocolVersionId? forkFrom = null, string query = "")
    {
        string path = $"/api/v1/blueprint/compilations/{buildId:D}/promote";
        DateTimeOffset now = host.Services.GetRequiredService<IClock>().UtcNow;
        string sigToken = TestSecurityContext.CreateSigToken(userId, path, "blueprint.compilations.promote", issuedAt: now);
        BlueprintPromotionRequest promotion = forkFrom is { } parent
            ? new BlueprintPromotionRequest(
                Tenant(tenant),
                BlueprintPromotionMode.ForkApproved,
                "Promote the amended build",
                ParentKernelProtocolVersionId: parent.Value,
                Amendment: new BlueprintPromotionAmendment(
                    "Amend vital signs",
                    "Amendment impact test",
                    BlueprintAmendmentClassification.Substantial,
                    "Amends the vital signs assessment",
                    ["ACT_VITALS", "ACT_VITALS.BC_HR", "ACT_TEMP", "ACT_TEMP.BC_TEMP", "SAI_2"],
                    BlueprintTransitionPolicy.NewParticipantsOnly))
            : new BlueprintPromotionRequest(Tenant(tenant), BlueprintPromotionMode.CreateDraft, "Promote the baseline build");
        using var request = new HttpRequestMessage(HttpMethod.Post, path + query)
        {
            Content = JsonContent.Create(promotion, options: SnakeCaseJson),
        };
        request.Headers.Add("X-Sig-Token", sigToken);
        return await client.SendAsync(request, Ct);
    }

    public static async Task<ProtocolVersionId> PromoteAsync(
        SingleProductTestHost host, HttpClient client, string userId, TenantId tenant, Guid buildId, ProtocolVersionId? forkFrom = null)
    {
        HttpResponseMessage response = await SendPromoteAsync(host, client, userId, tenant, buildId, forkFrom);
        string body = await response.Content.ReadAsStringAsync(Ct);
        response.StatusCode.Should().Be(HttpStatusCode.OK, body);
        return ProtocolVersionId.FromGuid(JsonSerializer.Deserialize<BlueprintPromotionResult>(body, SnakeCaseJson)!.KernelProtocolVersionId);
    }

    public static async Task ApproveAsync(SingleProductTestHost host, TenantId tenant, ProtocolVersionId version)
    {
        ProtocolVersionState review = await OkAsync(host, new SubmitProtocolVersionForReview(tenant, version, Key(), "Submit for review"));
        await ApproveReviewedAsync(host, tenant, version, review, reviewed: null);
    }

    /// <summary>Approves an amendment, which Kernel allows only over a saved and reviewed simulation report.</summary>
    public static async Task ApproveAmendmentAsync(SingleProductTestHost host, TenantId tenant, StudyId study, ProtocolVersionId version)
    {
        ProtocolVersionState review = await OkAsync(host, new SubmitProtocolVersionForReview(tenant, version, Key(), "Submit for review"));
        using IServiceScope scope = host.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ServiceActorScope>().Actor = Actor.Person(KernelActor);
        CommandResult<SimulationResult> simulation = await scope.ServiceProvider.GetRequiredService<ISimulationEngine>()
            .SimulateAsync(tenant, new SimulationRequest(SimulationCandidate.StoredProtocolVersion(version)), Ct);
        simulation.IsSuccess.Should().BeTrue(simulation.Error?.Message);
        ArtifactState report = await OkAsync(host, new SaveSimulationReport(
            tenant, study, ArtifactId.New(), ArtifactVersionId.New(), "Amendment simulation", simulation.Value!, Key(), "Save the simulation report"));
        AttestationId reviewed = await SignAsync(
            host, tenant, AttestationMeaning.Reviewed, new AttestationTarget(NodeKinds.ArtifactVersion, report.LatestVersionId.Value, report.LatestContentHash));
        await ApproveReviewedAsync(host, tenant, version, review, reviewed);
    }

    private static async Task ApproveReviewedAsync(
        SingleProductTestHost host, TenantId tenant, ProtocolVersionId version, ProtocolVersionState review, AttestationId? reviewed)
    {
        AttestationId approved = await SignAsync(
            host, tenant, AttestationMeaning.Approved, new AttestationTarget(AttestationTarget.ProtocolVersionKind, version.Value, review.ContentHash!));
        await OkAsync(host, new ApproveProtocolVersion(tenant, version, approved, Key(), "Approve protocol version", reviewed));
    }

    private static Task<AttestationId> SignAsync(SingleProductTestHost host, TenantId tenant, AttestationMeaning meaning, AttestationTarget target) =>
        OkAsync(host, new Attest(
            tenant,
            AttestationId.New(),
            meaning,
            target,
            host.Services.GetRequiredService<IClock>().UtcNow.AddMinutes(-1),
            "pwd+otp",
            Key(),
            $"Signing as {meaning}"));

    /// <summary>Makes <paramref name="version"/> effective, enrolls one participant and saves one heart rate value.</summary>
    public static async Task CollectHeartRateAsync(SingleProductTestHost host, TenantId tenant, StudyId study, ProtocolVersionId version)
    {
        IClock clock = host.Services.GetRequiredService<IClock>();
        ArtifactState ethics = await OkAsync(host, new RegisterArtifact(
            tenant,
            ArtifactId.New(),
            ArtifactVersionId.New(),
            ArtifactKind.EthicsApproval,
            study,
            "IRB Approval",
            new ArtifactContent(ContentHash.OfBytes("irb-amend"u8), 64, "application/pdf", "s3://etmf/irb-amend.pdf"),
            Key(),
            "Seed ethics approval"));
        DateTimeOffset effectiveAt = clock.UtcNow.AddMinutes(-10);
        EffectivityId effectivity = EffectivityId.New();
        await OkAsync(host, new DeclareEffectivity(tenant, effectivity, version, EffectivityScope.Study(), effectiveAt, Key(), "Declare effectivity"));
        await OkAsync(host, new ChangeEffectivityStatus(tenant, effectivity, EffectivityStatus.Effective, effectiveAt.AddMinutes(1), [ethics.LatestVersionId], Key(), "Activate effectivity"));

        OrganizationId institution = OrganizationId.New();
        SiteId site = SiteId.New();
        StudySiteId studySite = StudySiteId.New();
        string suffix = site.Value.ToString("N")[^8..];
        await OkAsync(host, new RegisterOrganization(tenant, institution, $"INST-{suffix}", "Amendment Medical Center", OrganizationKind.SiteInstitution, Key(), "Register institution"));
        await OkAsync(host, new RegisterSite(tenant, site, institution, $"SITE-{suffix}", "Amendment Site", "US", Key(), "Register site"));
        await OkAsync(host, new LinkSiteToStudy(tenant, studySite, study, site, Key(), "Link site to study"));
        await OkAsync(host, new ActivateStudySite(tenant, studySite, Key(), "Activate study site"));

        ParticipantId participant = ParticipantId.New();
        EnrollmentId enrollment = EnrollmentId.New();
        DateTimeOffset collectedAt = clock.UtcNow.AddMinutes(-1);
        await OkAsync(host, new RegisterParticipant(tenant, participant, Key(), "Register participant"));
        await OkAsync(host, new ScreenParticipant(tenant, enrollment, participant, studySite, SubjectCode.From("AMD-001"), collectedAt.AddMinutes(-1), Key(), "Screen participant"));
        await OkAsync(host, new ChangeEnrollmentStatus(tenant, enrollment, EnrollmentStatus.Enrolled, collectedAt, Key(), "Enroll participant"));

        ProtocolDesign design = (await host.Services.GetRequiredService<IProtocolVersionReader>().GetDesignAsync(tenant, version, Ct))!;
        CollectionSpec spec = design.CollectionSpecs.Single(s => s.Items.Any(i => i.Id.Contains("BC_HR", StringComparison.Ordinal)));
        CollectionItem heartRate = spec.Items.Single(i => i.Id.Contains("BC_HR", StringComparison.Ordinal));
        CollectionInstanceId form = CollectionInstanceId.New();
        await OkAsync(host, new OpenCollectionInstance(tenant, form, enrollment, spec.Id, PlannedActivityId: null, collectedAt, Key(), "Open vital signs"));
        ObservationValue value = heartRate.ValueKind is ObservationValueKind.Text ? new TextValue("72") : new QuantityValue(72m, heartRate.Unit ?? "1");
        await OkAsync(host, new RecordCollectedValues(
            tenant, form, enrollment, [new CollectedValue(heartRate.Id, value, 0, ObservationId.New(), collectedAt)], Key(), "Record heart rate"));
    }

    public static async Task<HttpResponseMessage> SendAnalyzeAsync(HttpClient client, AmendmentImpactRequest request, string query = "") =>
        await client.PostAsJsonAsync("/api/v1/blueprint/amendments/impact" + query, request, SnakeCaseJson, Ct);

    public static async Task<AmendmentBlastRadiusReport> AnalyzeAsync(HttpClient client, AmendmentImpactRequest request)
    {
        HttpResponseMessage response = await SendAnalyzeAsync(client, request);
        string body = await response.Content.ReadAsStringAsync(Ct);
        response.StatusCode.Should().Be(HttpStatusCode.OK, body);
        return JsonSerializer.Deserialize<AmendmentBlastRadiusReport>(body, SnakeCaseJson)!;
    }

    /// <summary>A request whose typed visit and form lists are identical, so only the Kernel analysis can tell what changed.</summary>
    public static AmendmentImpactRequest ImpactRequest(TenantId tenant, StudyId study, string baseline = "v1.0", string target = "v2.0") =>
        new(
            Tenant(tenant),
            Study(study),
            baseline,
            target,
            BaselineVisits: ["Screening Visit"],
            TargetVisits: ["Screening Visit"],
            BaselineForms: ["Vital Signs"],
            TargetForms: ["Vital Signs"],
            BaselineEditChecks: [],
            TargetEditChecks: [],
            RegressionCases: [],
            ReasonForChange: "Assess amendment impact");

    public static GatewayIdentity NewUser(TenantId tenant, string subject) =>
        TestSecurityContext.Identity(subject, "sysadmin") with { TenantId = Tenant(tenant).ToString() };

    /// <summary>Why the newest assessment says evidence is not preserved, as its audit entry records it.</summary>
    public static async Task<string[]> ReadRiskReasonsAsync(string adminConnection, TenantId tenant)
    {
        await using var connection = new NpgsqlConnection(adminConnection);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(
            """
            SELECT "ChangesJson" FROM blueprint.audit_log_entries
            WHERE tenant_id = @tenant AND "Action" = 'ANALYZE_AMENDMENT'
            ORDER BY "VersionIndex" DESC LIMIT 1
            """,
            connection);
        command.Parameters.AddWithValue("tenant", tenant.Value);
        using JsonDocument payload = JsonDocument.Parse((string)(await command.ExecuteScalarAsync(Ct))!);
        return payload.RootElement.GetProperty("evidence_risk_reasons").Deserialize<string[]>()!;
    }

    public static async Task<(int Impacts, int Builds, int AuditEntries)> CountRowsAsync(string adminConnection, TenantId tenant)
    {
        await using var connection = new NpgsqlConnection(adminConnection);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(
            """
            SELECT (SELECT count(*) FROM blueprint.blueprint_amendment_impacts WHERE tenant_id = @tenant)::int,
                   (SELECT count(*) FROM blueprint.blueprint_protocol_builds WHERE tenant_id = @tenant)::int,
                   (SELECT count(*) FROM blueprint.audit_log_entries
                    WHERE tenant_id = @tenant AND "Action" IN ('COMPILE', 'ANALYZE_AMENDMENT', 'PROMOTE_TO_KERNEL'))::int
            """,
            connection);
        command.Parameters.AddWithValue("tenant", tenant.Value);
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(Ct);
        await reader.ReadAsync(Ct);
        return (reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2));
    }

    public static ClinicalTenantId Tenant(TenantId tenant) => new(tenant.Value);

    public static ClinicalStudyId Study(StudyId study) => new(study.Value);

    /// <summary>
    /// A one-visit USDM design that collects a heart rate. <paramref name="heartRateCode"/> changes what the same item
    /// means; <paramref name="addLabVisit"/> adds a second activity and leaves everything already there as it was.
    /// </summary>
    public static string Usdm(string heartRateCode = "C49677", string heartRateName = "Heart Rate", bool addLabVisit = false)
    {
        string extraConcept = addLabVisit
            ? """, { "id": "BC_TEMP", "name": "Body Temperature", "label": "Oral temperature", "code": { "id": "AC_2", "standardCode": { "code": "C25206", "decode": "Body Temperature" } } }"""
            : string.Empty;
        string extraActivity = addLabVisit
            ? """, { "id": "ACT_TEMP", "name": "Temperature Assessment", "biomedicalConceptIds": [ "BC_TEMP" ] }"""
            : string.Empty;
        string extraEncounter = addLabVisit ? """, { "id": "ENC_2", "name": "Follow-up Visit" }""" : string.Empty;
        string extraInstance = addLabVisit
            ? """, { "id": "SAI_2", "instanceType": "ScheduledActivityInstance", "epochId": "EP_1", "encounterId": "ENC_2", "activityIds": [ "ACT_TEMP" ] }"""
            : string.Empty;
        return $$"""
            {
              "usdmVersion": "4.0.0",
              "study": {
                "id": "Study_AMEND_1",
                "name": "CADENCE-AMEND",
                "versions": [
                  {
                    "id": "SV_1",
                    "titles": [
                      { "id": "T_1", "text": "Blueprint Amendment Impact Trial", "type": { "code": "C207616", "decode": "Official Study Title" } }
                    ],
                    "biomedicalConcepts": [
                      { "id": "BC_HR", "name": "{{heartRateName}}", "label": "{{heartRateName}}", "code": { "id": "AC_1", "standardCode": { "code": "{{heartRateCode}}", "decode": "{{heartRateName}}" } } }{{extraConcept}}
                    ],
                    "eligibilityCriterionItems": [
                      { "id": "ECI_1", "name": "Consent", "text": "Consent is documented" },
                      { "id": "ECI_2", "name": "Allergy", "text": "Known allergy to the device" }
                    ],
                    "studyDesigns": [
                      {
                        "id": "SD_1",
                        "arms": [ { "id": "ARM_1", "name": "Single arm", "type": { "code": "EXPERIMENTAL", "decode": "Experimental" } } ],
                        "population": { "id": "POP_1", "name": "Adults", "criterionIds": [ "EC_1", "EC_2" ] },
                        "eligibilityCriteria": [
                          { "id": "EC_1", "name": "Consent", "category": { "code": "INCLUSION", "decode": "Inclusion" }, "identifier": "I1", "criterionItemId": "ECI_1" },
                          { "id": "EC_2", "name": "Allergy", "category": { "code": "EXCLUSION", "decode": "Exclusion" }, "identifier": "E1", "criterionItemId": "ECI_2" }
                        ],
                        "objectives": [
                          {
                            "id": "OBJ_1", "name": "Primary objective", "text": "Describe resting heart rate.", "level": { "code": "PRIMARY", "decode": "Primary" },
                            "endpoints": [ { "id": "END_1", "name": "Heart rate", "text": "Resting heart rate.", "level": { "code": "PRIMARY", "decode": "Primary" } } ]
                          }
                        ],
                        "epochs": [ { "id": "EP_1", "name": "Screening" } ],
                        "encounters": [ { "id": "ENC_1", "name": "Screening Visit" }{{extraEncounter}} ],
                        "activities": [ { "id": "ACT_VITALS", "name": "Vital Signs", "biomedicalConceptIds": [ "BC_HR" ] }{{extraActivity}} ],
                        "scheduleTimelines": [
                          {
                            "id": "TL_1",
                            "mainTimeline": true,
                            "entryId": "SAI_1",
                            "instances": [
                              { "id": "SAI_1", "instanceType": "ScheduledActivityInstance", "epochId": "EP_1", "encounterId": "ENC_1", "activityIds": [ "ACT_VITALS" ] }{{extraInstance}}
                            ],
                            "timings": [
                              { "id": "TIM_1", "type": { "code": "C71148", "decode": "Fixed Reference" }, "value": "P1D", "relativeFromScheduledInstanceId": "SAI_1", "relativeToScheduledInstanceId": "SAI_1" }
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

    private static string Key() => $"bp-amend-{Guid.NewGuid():N}";

    private static async Task<TResult> OkAsync<TResult>(SingleProductTestHost host, ICommand<TResult> command)
    {
        if (host.Services.GetRequiredService<IClock>() is Cadence.Testing.Time.FakeClock fakeClock)
        {
            fakeClock.Advance(TimeSpan.FromSeconds(1));
        }

        using IServiceScope scope = host.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ServiceActorScope>().Actor = Actor.Person(KernelActor);
        CommandResult<TResult> outcome = await scope.ServiceProvider.GetRequiredService<IKernelCommandSender>().SendAsync(command, cancellationToken: Ct);
        outcome.IsSuccess.Should().BeTrue($"{command.GetType().Name}: {outcome.Error?.Code} {outcome.Error?.Message}");
        return outcome.Value!;
    }

    private static readonly SemaphoreSlim MigrationLock = new(1, 1);
    private static readonly HashSet<string> MigratedConnections = new(StringComparer.Ordinal);

    public static async Task MigrateSchemasAsync(string adminConnectionString, string appConnectionString, CancellationToken ct)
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
