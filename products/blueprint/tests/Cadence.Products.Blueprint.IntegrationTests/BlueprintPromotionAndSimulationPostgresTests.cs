using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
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
using Cadence.Kernel.Lineage;
using Cadence.Kernel.Persistence;
using Cadence.Kernel.Persistence.Navigation;
using Cadence.Kernel.Persistence.Simulation;
using Cadence.Kernel.Protocol;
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
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Npgsql;

using Xunit;

namespace Cadence.Products.Blueprint.IntegrationTests;

/// <summary>
/// Live PostgreSQL 18 integration tests verifying 21 CFR Part 11-signed Blueprint promotion
/// (<c>POST /api/v1/blueprint/compilations/{buildId}/promote</c>), single-use <c>X-Sig-Token</c> replay rejection,
/// idempotent retry, forked amendment promotion, and automatic Kernel version resolution during
/// <c>POST /api/v1/blueprint/amendments/impact</c>.
/// </summary>
[Trait("Category", "Integration")]
public sealed class BlueprintPromotionAndSimulationPostgresTests(ThrowawayPostgresDatabase database)
    : IClassFixture<ThrowawayPostgresDatabase>
{
    private static readonly JsonSerializerOptions SnakeCaseJson = BlueprintPostgresFixture.SnakeCaseJson;

    private const string UsdmV1 = """
        {
          "usdmVersion": "4.0.0",
          "study": {
            "id": "Study_PROMO_1",
            "name": "CADENCE-PROMO",
            "versions": [
              {
                "id": "SV_1",
                "titles": [
                  { "id": "T_1", "text": "Blueprint Kernel Promotion Trial", "type": { "code": "C207616", "decode": "Official Study Title" } }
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

    private const string UsdmV2Amended = """
        {
          "usdmVersion": "4.0.0",
          "study": {
            "id": "Study_PROMO_1",
            "name": "CADENCE-PROMO",
            "versions": [
              {
                "id": "SV_2",
                "titles": [
                  { "id": "T_1", "text": "Blueprint Kernel Promotion Trial Amended", "type": { "code": "C207616", "decode": "Official Study Title" } }
                ],
                "biomedicalConcepts": [
                  {
                    "id": "BC_HR",
                    "name": "Heart Rate",
                    "label": "Pulse Rate (beats/min)",
                    "code": { "id": "AC_1", "standardCode": { "code": "C49677", "decode": "Heart Rate" } }
                  },
                  {
                    "id": "BC_TEMP",
                    "name": "Body Temperature",
                    "label": "Oral Temperature (C)",
                    "code": { "id": "AC_2", "standardCode": { "code": "C25206", "decode": "Body Temperature" } }
                  }
                ],
                "studyDesigns": [
                  {
                    "id": "SD_1",
                    "epochs": [ { "id": "EP_1", "name": "Screening" } ],
                    "encounters": [ { "id": "ENC_1", "name": "Screening Visit" } ],
                    "activities": [
                      { "id": "ACT_VITALS", "name": "Vital Signs Assessment", "biomedicalConceptIds": [ "BC_HR", "BC_TEMP" ] }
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

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-PROV-1")]
    [KernelRule("K-PROT-2")]
    public async Task PromoteEndpoint_EnforcesPart11SignatureAndIdempotency_AndAutoResolvesAmendmentSimulation()
    {
        database.SkipIfUnavailable();
        string connection = database.AdminDatabaseConnectionString!;
        await MigrateSchemasAsync(connection, Ct);

        await using SingleProductTestHost host = await BlueprintPostgresFixture.StartLiveHostAsync(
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
                    services.AddSingleton<IAuthorizer>(new AllowAllAuthorizer());
                    services.AddScoped<IAuthorizationProbe>(sp => new AllowAllAuthorizationProbe(sp.GetRequiredService<ICurrentActor>()));
                    services.AddSingleton<INodeVisibility>(new AllowAllNodeVisibility());
                });
            },
            Ct);

        TenantId tenantId = TenantId.New();
        OrganizationId sponsorId = OrganizationId.New();
        StudyId studyId = StudyId.New();
        string suffix = Guid.NewGuid().ToString("N")[..8];
        const string actorSubject = "blueprint-promo-lead";

        using (IServiceScope seedScope = host.Services.CreateScope())
        {
            seedScope.ServiceProvider.GetRequiredService<ServiceActorScope>().Actor = Actor.Person(actorSubject);
            IKernelCommandSender sender = seedScope.ServiceProvider.GetRequiredService<IKernelCommandSender>();
            (await sender.SendAsync(new ProvisionTenant(tenantId, tenantId.Value.ToString("D"), $"Promo Tenant {suffix}", $"pt-{suffix}", "Blueprint promo test"), cancellationToken: Ct))
                .IsSuccess.Should().BeTrue();
            (await sender.SendAsync(new RegisterOrganization(tenantId, sponsorId, $"PORG-{suffix}", $"Promo Sponsor {suffix}", OrganizationKind.Sponsor, $"porg-{suffix}", "Blueprint promo test"), cancellationToken: Ct))
                .IsSuccess.Should().BeTrue();
            (await sender.SendAsync(new RegisterStudy(tenantId, studyId, sponsorId, $"PSTUDY-{suffix}", "Blueprint Promo Study", "Phase 2", $"pstudy-{suffix}", "Blueprint promo test"), cancellationToken: Ct))
                .IsSuccess.Should().BeTrue();
        }

        var clinicalTenant = new ClinicalTenantId(tenantId.Value);
        var clinicalStudy = new ClinicalStudyId(studyId.Value);
        GatewayIdentity lead = TestSecurityContext.Identity(actorSubject, "sysadmin") with { TenantId = clinicalTenant.ToString() };
        BlueprintPostgresFixture.GrantBlueprintAuthorities(host.Services, clinicalTenant, lead.UserId, clinicalStudy);
        using HttpClient client = host.CreateSignedClient(lead);

        // 1. Compile v1.0 USDM.
        HttpResponseMessage compileV1Resp = await client.PostAsJsonAsync(
            "/api/v1/blueprint/compilations",
            new BlueprintCompilationRequest(clinicalTenant, clinicalStudy, "v1.0", UsdmV1, [], [], "Compile v1.0", "usdm_json", "v1.usdm.json"),
            SnakeCaseJson,
            Ct);
        compileV1Resp.StatusCode.Should().Be(HttpStatusCode.OK, await compileV1Resp.Content.ReadAsStringAsync(Ct));
        BlueprintCompilationArtifact v1Build = (await compileV1Resp.Content.ReadFromJsonAsync<BlueprintCompilationArtifact>(SnakeCaseJson, Ct))!;

        string promoteV1Path = $"/api/v1/blueprint/compilations/{v1Build.BuildId:D}/promote";
        var promoteV1Req = new BlueprintPromotionRequest(clinicalTenant, BlueprintPromotionMode.CreateDraft, "Promote v1.0 to Kernel");

        // 2. Unsigned promotion fails closed with 401.
        HttpResponseMessage unsignedResp = await client.PostAsJsonAsync(promoteV1Path, promoteV1Req, SnakeCaseJson, Ct);
        unsignedResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 3. Signed promotion succeeds with X-Sig-Token.
        DateTimeOffset hostNow = host.Services.GetRequiredService<IClock>().UtcNow;
        string v1SigToken = TestSecurityContext.CreateSigToken(lead.UserId, promoteV1Path, "blueprint.compilations.promote", issuedAt: hostNow);
        BlueprintPromotionResult v1Promoted;
        using (var req = new HttpRequestMessage(HttpMethod.Post, promoteV1Path) { Content = JsonContent.Create(promoteV1Req, options: SnakeCaseJson) })
        {
            req.Headers.Add("X-Sig-Token", v1SigToken);
            HttpResponseMessage resp = await client.SendAsync(req, Ct);
            string body = await resp.Content.ReadAsStringAsync(Ct);
            resp.StatusCode.Should().Be(HttpStatusCode.OK, body);
            v1Promoted = JsonSerializer.Deserialize<BlueprintPromotionResult>(body, SnakeCaseJson)!;
        }

        v1Promoted.AlreadyPromoted.Should().BeFalse();
        v1Promoted.KernelProtocolVersionNumber.Should().Be(1);
        v1Promoted.PromotedBy.Should().NotBeNullOrWhiteSpace();
        v1Promoted.PromotionSignatureTokenId.Should().NotBeNullOrWhiteSpace();
        v1Promoted.PromotionAuditBlockHash.Should().NotBeNullOrWhiteSpace();

        // 4. Replaying the exact same X-Sig-Token is rejected (401).
        using (var replayReq = new HttpRequestMessage(HttpMethod.Post, promoteV1Path) { Content = JsonContent.Create(promoteV1Req, options: SnakeCaseJson) })
        {
            replayReq.Headers.Add("X-Sig-Token", v1SigToken);
            HttpResponseMessage replayResp = await client.SendAsync(replayReq, Ct);
            replayResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        // 5. Idempotent retry with a fresh X-Sig-Token returns AlreadyPromoted=true and same KernelProtocolVersionId.
        string retrySigToken = TestSecurityContext.CreateSigToken(lead.UserId, promoteV1Path, "blueprint.compilations.promote", issuedAt: hostNow);
        using (var retryReq = new HttpRequestMessage(HttpMethod.Post, promoteV1Path) { Content = JsonContent.Create(promoteV1Req, options: SnakeCaseJson) })
        {
            retryReq.Headers.Add("X-Sig-Token", retrySigToken);
            HttpResponseMessage retryResp = await client.SendAsync(retryReq, Ct);
            retryResp.StatusCode.Should().Be(HttpStatusCode.OK, await retryResp.Content.ReadAsStringAsync(Ct));
            BlueprintPromotionResult retryResult = (await retryResp.Content.ReadFromJsonAsync<BlueprintPromotionResult>(SnakeCaseJson, Ct))!;
            retryResult.AlreadyPromoted.Should().BeTrue();
            retryResult.KernelProtocolVersionId.Should().Be(v1Promoted.KernelProtocolVersionId);
            retryResult.KernelStatus.Should().Be("Draft");
        }

        // 6. Submit and approve v1 in Core Kernel so v2.0 can be forked from it.
        using (IServiceScope approveScope = host.Services.CreateScope())
        {
            approveScope.ServiceProvider.GetRequiredService<ServiceActorScope>().Actor = Actor.Person(actorSubject);
            IKernelCommandSender sender = approveScope.ServiceProvider.GetRequiredService<IKernelCommandSender>();
            IClock clock = approveScope.ServiceProvider.GetRequiredService<IClock>();
            ProtocolVersionId v1Id = ProtocolVersionId.FromGuid(v1Promoted.KernelProtocolVersionId);

            var sub = await sender.SendAsync(new SubmitProtocolVersionForReview(tenantId, v1Id, $"sub-v1-{suffix}", "Submit protocol v1 for review"), cancellationToken: Ct);
            sub.IsSuccess.Should().BeTrue(sub.Error?.Message);
            var att = await sender.SendAsync(
                new Attest(tenantId, AttestationId.New(), AttestationMeaning.Approved, new AttestationTarget(AttestationTarget.ProtocolVersionKind, v1Id.Value, sub.Value!.ContentHash!), clock.UtcNow.AddMinutes(-1), "pwd+otp", $"att-v1-{suffix}", "Approve protocol v1 attestation"),
                cancellationToken: Ct);
            att.IsSuccess.Should().BeTrue(att.Error?.Message);
            var app = await sender.SendAsync(new ApproveProtocolVersion(tenantId, v1Id, att.Value, $"app-v1-{suffix}", "Approve protocol version v1"), cancellationToken: Ct);
            app.IsSuccess.Should().BeTrue(app.Error?.Message);
        }

        // 6b. Replaying promote after Kernel approval reports the live Approved status via IProtocolVersionReader.
        string postApproveSigToken = TestSecurityContext.CreateSigToken(lead.UserId, promoteV1Path, "blueprint.compilations.promote", issuedAt: hostNow);
        using (var replayAfterApproveReq = new HttpRequestMessage(HttpMethod.Post, promoteV1Path) { Content = JsonContent.Create(promoteV1Req, options: SnakeCaseJson) })
        {
            replayAfterApproveReq.Headers.Add("X-Sig-Token", postApproveSigToken);
            HttpResponseMessage replayResp = await client.SendAsync(replayAfterApproveReq, Ct);
            replayResp.StatusCode.Should().Be(HttpStatusCode.OK, await replayResp.Content.ReadAsStringAsync(Ct));
            BlueprintPromotionResult approvedReplay = (await replayResp.Content.ReadFromJsonAsync<BlueprintPromotionResult>(SnakeCaseJson, Ct))!;
            approvedReplay.AlreadyPromoted.Should().BeTrue();
            approvedReplay.KernelProtocolVersionId.Should().Be(v1Promoted.KernelProtocolVersionId);
            approvedReplay.KernelStatus.Should().Be("Approved");
        }

        // 7. Compile v2.0 amended USDM and promote via ForkApproved.
        HttpResponseMessage compileV2Resp = await client.PostAsJsonAsync(
            "/api/v1/blueprint/compilations",
            new BlueprintCompilationRequest(clinicalTenant, clinicalStudy, "v2.0", UsdmV2Amended, [], [], "Compile v2.0", "usdm_json", "v2.usdm.json"),
            SnakeCaseJson,
            Ct);
        compileV2Resp.StatusCode.Should().Be(HttpStatusCode.OK, await compileV2Resp.Content.ReadAsStringAsync(Ct));
        BlueprintCompilationArtifact v2Build = (await compileV2Resp.Content.ReadFromJsonAsync<BlueprintCompilationArtifact>(SnakeCaseJson, Ct))!;

        string promoteV2Path = $"/api/v1/blueprint/compilations/{v2Build.BuildId:D}/promote";
        string v2SigToken = TestSecurityContext.CreateSigToken(lead.UserId, promoteV2Path, "blueprint.compilations.promote", issuedAt: hostNow);
        var promoteV2Req = new BlueprintPromotionRequest(
            clinicalTenant,
            BlueprintPromotionMode.ForkApproved,
            "Fork v2.0 amendment with oral temperature",
            ParentKernelProtocolVersionId: v1Promoted.KernelProtocolVersionId,
            Amendment: new BlueprintPromotionAmendment(
                Intent: "Add oral temperature to vital signs",
                Rationale: "Protocol safety monitoring expansion",
                Classification: BlueprintAmendmentClassification.Substantial,
                SummaryOfChanges: "Adds Body Temperature item to Vital Signs Assessment",
                ImpactedElements: ["ACT_VITALS"],
                TransitionPolicy: BlueprintTransitionPolicy.RequiresReconsent));

        using (var req = new HttpRequestMessage(HttpMethod.Post, promoteV2Path) { Content = JsonContent.Create(promoteV2Req, options: SnakeCaseJson) })
        {
            req.Headers.Add("X-Sig-Token", v2SigToken);
            HttpResponseMessage resp = await client.SendAsync(req, Ct);
            string body = await resp.Content.ReadAsStringAsync(Ct);
            resp.StatusCode.Should().Be(HttpStatusCode.OK, body);
            BlueprintPromotionResult v2Promoted = JsonSerializer.Deserialize<BlueprintPromotionResult>(body, SnakeCaseJson)!;
            v2Promoted.KernelProtocolVersionNumber.Should().Be(2);
        }

        // 8. Run amendment impact WITHOUT supplying KernelProtocolVersionId -> auto-resolves v2.0 promoted build!
        HttpResponseMessage impactResp = await client.PostAsJsonAsync(
            "/api/v1/blueprint/amendments/impact",
            new AmendmentImpactRequest(
                clinicalTenant,
                clinicalStudy,
                BaselineVersion: "v1.0",
                TargetVersion: "v2.0",
                BaselineVisits: ["ENC_1"],
                TargetVisits: ["ENC_1"],
                BaselineForms: ["ACT_VITALS"],
                TargetForms: ["ACT_VITALS"],
                BaselineEditChecks: [],
                TargetEditChecks: [],
                RegressionCases: [],
                ReasonForChange: "Automatic Kernel simulation resolution",
                KernelProtocolVersionId: null),
            SnakeCaseJson,
            Ct);
        string impactBody = await impactResp.Content.ReadAsStringAsync(Ct);
        impactResp.StatusCode.Should().Be(HttpStatusCode.OK, impactBody);
        AmendmentBlastRadiusReport report = JsonSerializer.Deserialize<AmendmentBlastRadiusReport>(impactBody, SnakeCaseJson)!;
        report.SimulationResultHash.Should().NotBeNullOrWhiteSpace("Kernel ISimulationEngine must run automatically");
        report.StructuralDiffCount.Should().BeGreaterThan(0);
    }

    private static async Task MigrateSchemasAsync(string connectionString, CancellationToken ct)
    {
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
        await BlueprintPostgresFixture.MigrateCoreSchemasAsync(connectionString, ct).ConfigureAwait(false);

        await using (var conn = new NpgsqlConnection(connectionString))
        {
            await conn.OpenAsync(ct).ConfigureAwait(false);
            await using var cmd = new NpgsqlCommand("CREATE SCHEMA IF NOT EXISTS blueprint;", conn);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        DbContextOptions<BlueprintDbContext> bpOptions = new DbContextOptionsBuilder<BlueprintDbContext>()
            .UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", BlueprintDbContext.BlueprintSchemaName))
            .Options;
        await using var bpDb = new BlueprintDbContext(bpOptions);
        await bpDb.Database.MigrateAsync(ct).ConfigureAwait(false);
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
