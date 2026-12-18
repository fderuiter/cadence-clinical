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
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Lineage;
using Cadence.Kernel.Persistence;
using Cadence.Kernel.Persistence.Navigation;
using Cadence.Kernel.Persistence.Simulation;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.References;
using Cadence.Kernel.Simulation;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;
using Cadence.Products.Blueprint.Contracts;
using Cadence.Products.Blueprint.Persistence;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Security;
using Cadence.TestSupport.Database;
using Cadence.TestSupport.Hosting;
using Cadence.TestSupport.Kernel.Protocol;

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
/// Live PostgreSQL integration test proving real Kernel bitemporal amendment simulation,
/// persisted <see cref="ArtifactKind.SimulationReport"/>, and end-to-end <c>ProtocolApprovalSimulationGate</c>
/// clearance for Cadence Blueprint hosted on <see cref="SingleProductTestHost"/>.
/// </summary>
[Trait("Category", "Integration")]
public sealed class BlueprintKernelSimulationPostgresTests(ThrowawayPostgresDatabase database)
    : IClassFixture<ThrowawayPostgresDatabase>
{
    private static readonly JsonSerializerOptions SnakeCaseJson = BlueprintPostgresFixture.SnakeCaseJson;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    [KernelRule("K-PROT-2")]
    [KernelRule("K-SIM-5")]
    [KernelRule("K-TRUTH-1")]
    public async Task BlueprintAmendmentImpact_PersistsKernelSimulationReport_AndClearsProtocolApprovalSimulationGate()
    {
        database.SkipIfUnavailable();
        string connection = database.AdminDatabaseConnectionString!;
        await MigrateKernelAndBlueprintSchemasAsync(connection, Ct);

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
                    services.AddScoped<ICurrentActor, TestCurrentActorResolver>();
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

        var clinicalTenant = new ClinicalTenantId(tenantId.Value);
        var clinicalStudy = new ClinicalStudyId(studyId.Value);
        GatewayIdentity lead = TestSecurityContext.Identity(actorSubject, "sysadmin") with
        {
            TenantId = clinicalTenant.ToString(),
        };
        BlueprintPostgresFixture.GrantBlueprintAuthorities(host.Services, clinicalTenant, lead.UserId, clinicalStudy);
        using HttpClient client = host.CreateSignedClient(lead);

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
        report.PreservesPriorEvidence.Should().BeFalse();

        HttpResponseMessage listImpactsResponse = await client.GetAsync(
            $"/api/v1/blueprint/amendments/impact?tenantKey={clinicalTenant}&studyKey={clinicalStudy}",
            Ct);
        listImpactsResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        List<AmendmentBlastRadiusReport>? listedImpacts = await listImpactsResponse.Content.ReadFromJsonAsync<List<AmendmentBlastRadiusReport>>(SnakeCaseJson, Ct);
        listedImpacts.Should().NotBeNull();
        listedImpacts!.Should().ContainSingle(r => r.AssessmentId == report.AssessmentId && r.SimulationReportArtifactVersionId == report.SimulationReportArtifactVersionId);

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

    private static async Task MigrateKernelAndBlueprintSchemasAsync(string connectionString, CancellationToken ct)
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

        await using (var postgres = new NpgsqlConnection(connectionString))
        {
            await postgres.OpenAsync(ct).ConfigureAwait(false);
            await using var cmd = new NpgsqlCommand("CREATE SCHEMA IF NOT EXISTS blueprint;", postgres);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        DbContextOptions<BlueprintDbContext> blueprintOptions = new DbContextOptionsBuilder<BlueprintDbContext>()
            .UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", BlueprintDbContext.BlueprintSchemaName))
            .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
            .Options;
        await using var blueprintContext = new BlueprintDbContext(blueprintOptions);
        await blueprintContext.Database.MigrateAsync(ct).ConfigureAwait(false);
    }

    private sealed class TestCurrentActorResolver(IHttpContextAccessor accessor, ServiceActorScope serviceScope) : ICurrentActor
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
