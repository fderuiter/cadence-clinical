using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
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
using Cadence.Kernel.Evidence;
using Cadence.Kernel.References;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;
using Cadence.Products.Atlas.Contracts;
using Cadence.Products.Atlas.Endpoints;
using Cadence.Products.Atlas.Persistence;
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

using static Cadence.IntegrationTests.Kernel.KernelCollectionScenario;

namespace Cadence.IntegrationTests.Atlas;

/// <summary>
/// Live PostgreSQL 18 cross-host integration tests proving Atlas DoA mutations flow durably through
/// <see cref="IGxPAuthorityMutationPort"/> (<see cref="KernelTrustAuthorityBridge"/>) into PostgreSQL
/// <c>kernel.grants</c> and <c>atlas.atlas_doa_assignment_records</c>, survive <c>Platform.Host</c> restarts,
/// enforce <c>&lt; 1s</c> grant and revocation propagation in <c>Cadence.Products.Folio.Ecrf</c>
/// (<c>RecordCollectedValues</c>) and <see cref="IGxPAuthorityEvaluator"/>, and fail closed (<c>423 Locked</c>)
/// when a study is Frozen or Locked via <c>ApplyLock</c>.
/// </summary>
[Trait("Category", "Integration")]
public sealed class AtlasKernelTrustDoaPostgresTests(ExecutionFormModulePostgresFixture fixture)
    : IClassFixture<ExecutionFormModulePostgresFixture>
{
    private const string PiActor = "pi@atlas-kernel-doa.test";
    private const string CrcActor = "crc@atlas-kernel-doa.test";

    private static readonly JsonSerializerOptions WireJson = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        AllowOutOfOrderMetadataProperties = true,
    };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("Category", "GxP_OQ")]
    [GxPRequirement("ATLA-FEAT-751")]
    [GxPRequirement("ATLA-FEAT-752")]
    [GxPRequirement("ATLA-FEAT-753")]
    [GxPRequirement("FOLI-FEAT-702")]
    [GxPRequirement("PLAT-FEAT-701")]
    public async Task AtlasDoaGrantAndRevoke_PersistInKernelGrants_SurviveRestart_AndEnforceFolioEcrfInUnderOneSecond()
    {
        fixture.SkipIfUnavailable();
        string conn = fixture.ConnectionString!;
        string adminConn = fixture.AdminConnectionString!;
        await MigrateAtlasAndCoreSchemasAsync(adminConn, conn, Ct);

        var scenario = new KernelCollectionScenario(fixture);
        SeedContext seeded = await SeedStudyAndActorsAsync(scenario, Ct);

        await using WebApplicationFactory<Cadence.Kernel.Host.Program> kernelHost = CreateKernelHostFactory(conn);
        using HttpClient crcKernelClient = kernelHost.CreateSignedClient(
            new GatewayIdentity(CrcActor, [], [], TenantId: seeded.TenantCode));

        // 1. CRC can open a form (holds collection.open) but cannot save values yet (lacks collection.record).
        FormStateResponse opened = await OpenFormAsync(crcKernelClient, seeded.Enrollment, seeded.CollectedAt, Ct);
        using (HttpResponseMessage deniedBeforeGrant = await SendFormSaveAsync(crcKernelClient, opened.FormId, (Systolic, 124m, 0), Ct))
        {
            deniedBeforeGrant.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        Guid persistedKernelGrantId;
        string grantAction = AtlasDelegationEndpoints.BuildDoaSignatureAction(
            "grant",
            seeded.StudyKey,
            seeded.SiteKey,
            CrcActor,
            "collection.record",
            seeded.SiteKey.Value.ToString("D"));

        // 2. Host A (Platform.Host): PI grants collection.record to CRC via Atlas DoA endpoint.
        await using (WebApplicationFactory<Cadence.Platform.Host.Program> hostA = CreatePlatformHostFactory(conn))
        {
            using (IServiceScope verifyScope = hostA.Services.CreateScope())
            {
                verifyScope.ServiceProvider.GetRequiredService<IGxPAuthorityMutationPort>()
                    .Should().BeOfType<KernelTrustAuthorityBridge>();
            }

            using HttpClient piClientA = CreatePiPlatformClient(hostA, seeded);
            using var grantReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/atlas/delegation/grant")
            {
                Content = JsonContent.Create(new DoaAssignmentRequest(
                    seeded.TenantKey,
                    seeded.StudyKey,
                    seeded.SiteKey,
                    CrcActor,
                    "collection.record",
                    seeded.SiteKey.Value.ToString("D"),
                    "Dr. PI",
                    "DELEGATE_DOA",
                    "Delegate eCRF data entry to site coordinator"), options: WireJson),
            };
            grantReq.Headers.Add(
                "X-Sig-Token",
                TestSecurityContext.CreateSigToken(PiActor, grantAction, "atlas.delegation.grant"));

            using HttpResponseMessage grantResp = await piClientA.SendAsync(grantReq, Ct);
            string grantBody = await grantResp.Content.ReadAsStringAsync(Ct);
            grantResp.StatusCode.Should().Be(HttpStatusCode.OK, grantBody);

            DoaPropagationReceipt? grantReceipt = JsonSerializer.Deserialize<DoaPropagationReceipt>(grantBody, WireJson);
            grantReceipt.Should().NotBeNull();
            grantReceipt!.Status.Should().Be("Active");
            grantReceipt.EffectiveImmediately.Should().BeTrue();
            grantReceipt.PropagationLatencyMs.Should().BeLessThan(1_000d);

            persistedKernelGrantId = await QueryAtlasKernelGrantIdAsync(adminConn, grantReceipt.AssignmentRecordId, Ct);
            persistedKernelGrantId.Should().NotBeEmpty();
        }

        // 3. Host B (fresh Platform.Host simulating restart) + Kernel.Host (Folio.Ecrf):
        //    grant survives restart in PostgreSQL kernel.grants and enables Folio eCRF save (< 1s).
        await using (WebApplicationFactory<Cadence.Platform.Host.Program> hostB = CreatePlatformHostFactory(conn))
        {
            using (IServiceScope scopeB = hostB.Services.CreateScope())
            {
                IGxPAuthorityEvaluator evaluatorB = scopeB.ServiceProvider.GetRequiredService<IGxPAuthorityEvaluator>();
                bool authorizedAfterRestart = await evaluatorB.IsAuthorizedAsync(
                    CreateCrcCaller(seeded),
                    "collection.record",
                    seeded.SiteKey.Value.ToString("D"),
                    Ct);
                authorizedAfterRestart.Should().BeTrue("Atlas DoA grant must survive Platform.Host restart via kernel.grants");

                // The site-level grant covers its site only together with the study it was issued for.
                GxPScopeReference ownStudy = new(GxPScopeKind.Study, seeded.StudyKey.Value.ToString("D"));
                GxPScopeReference ownSite = new(GxPScopeKind.Site, seeded.SiteKey.Value.ToString("D"));
                GxPScopeReference otherStudy = new(GxPScopeKind.Study, Guid.CreateVersion7().ToString("D"));
                GxPScopeReference otherSite = new(GxPScopeKind.Site, Guid.CreateVersion7().ToString("D"));
                Task<bool> Covers(params GxPScopeReference[] scopes) =>
                    evaluatorB.IsAuthorizedForAllAsync(CreateCrcCaller(seeded), "collection.record", scopes, Ct);
                (await Covers(ownStudy, ownSite)).Should().BeTrue();
                (await Covers(otherStudy, ownSite)).Should().BeFalse("a site can serve several studies, and this grant is for one");
                (await Covers(ownStudy, otherSite)).Should().BeFalse();
                (await Covers()).Should().BeFalse("a site-level grant is not tenant-wide authority");

                IKernelTrustReader trustReader = scopeB.ServiceProvider.GetRequiredService<IKernelTrustReader>();
                IReadOnlyList<KernelGrantReadModel> grants = await trustReader.ListGrantsAsync(
                    seeded.Tenant,
                    new KernelGrantQuery(SystemClock.Instance.UtcNow, SystemClock.Instance.UtcNow, GranteeId: CrcActor, IncludeInactive: false),
                    Ct);
                grants.Should().Contain(g => g.GrantId.Value == persistedKernelGrantId && g.InEffect && !g.Revoked);
            }

            using (HttpResponseMessage allowedSave = await SendFormSaveAsync(crcKernelClient, opened.FormId, (Systolic, 126m, 0), Ct))
            {
                string saveBody = await allowedSave.Content.ReadAsStringAsync(Ct);
                allowedSave.StatusCode.Should().Be(HttpStatusCode.OK, saveBody);
            }

            // 4. Host B: PI revokes collection.record from CRC; measure end-to-end revocation propagation (< 1,000 ms).
            string revokeAction = AtlasDelegationEndpoints.BuildDoaSignatureAction(
                "revoke",
                seeded.StudyKey,
                seeded.SiteKey,
                CrcActor,
                "collection.record",
                seeded.SiteKey.Value.ToString("D"));

            using HttpClient piClientB = CreatePiPlatformClient(hostB, seeded);
            using var revokeReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/atlas/delegation/revoke")
            {
                Content = JsonContent.Create(new DoaRevocationRequest(
                    seeded.TenantKey,
                    seeded.StudyKey,
                    seeded.SiteKey,
                    CrcActor,
                    "collection.record",
                    seeded.SiteKey.Value.ToString("D"),
                    "Dr. PI",
                    "REVOKE_DOA",
                    "Coordinator departed site"), options: WireJson),
            };
            revokeReq.Headers.Add(
                "X-Sig-Token",
                TestSecurityContext.CreateSigToken(PiActor, revokeAction, "atlas.delegation.revoke"));

            using HttpResponseMessage revokeResp = await piClientB.SendAsync(revokeReq, Ct);
            string revokeBody = await revokeResp.Content.ReadAsStringAsync(Ct);
            revokeResp.StatusCode.Should().Be(HttpStatusCode.OK, revokeBody);

            DoaPropagationReceipt? revokeReceipt = JsonSerializer.Deserialize<DoaPropagationReceipt>(revokeBody, WireJson);
            revokeReceipt.Should().NotBeNull();
            revokeReceipt!.Status.Should().Be("Revoked");
            revokeReceipt.EffectiveImmediately.Should().BeTrue();
            revokeReceipt.PropagationLatencyMs.Should().BeLessThan(
                1_000d,
                "RevokeGrant propagation in KernelTrustAuthorityBridge must complete in under 1 second");

            // Immediate cross-host Folio eCRF enforcement must reject the revoked actor within < 1,000 ms.
            Stopwatch crossHostStopwatch = Stopwatch.StartNew();
            using HttpResponseMessage deniedAfterRevoke = await SendFormSaveAsync(crcKernelClient, opened.FormId, (Diastolic, 80m, 0), Ct);
            crossHostStopwatch.Stop();

            deniedAfterRevoke.StatusCode.Should().Be(HttpStatusCode.Forbidden);
            crossHostStopwatch.ElapsedMilliseconds.Should().BeLessThan(
                1_000,
                "Revoking DoA in Atlas must block Folio.Ecrf writes across hosts in under 1 second");
        }

        // 5. Host C (second simulated restart): revocation remains durable in kernel.grants.
        await using WebApplicationFactory<Cadence.Platform.Host.Program> hostC = CreatePlatformHostFactory(conn);
        using IServiceScope scopeC = hostC.Services.CreateScope();
        IGxPAuthorityEvaluator evaluatorC = scopeC.ServiceProvider.GetRequiredService<IGxPAuthorityEvaluator>();
        bool authorizedAfterRevokeRestart = await evaluatorC.IsAuthorizedAsync(
            CreateCrcCaller(seeded),
            "collection.record",
            seeded.SiteKey.Value.ToString("D"),
            Ct);
        authorizedAfterRevokeRestart.Should().BeFalse("Revoked DoA grant must remain denied after Platform.Host restart");
    }

    [Fact]
    [Trait("Category", "GxP_OQ")]
    [GxPRequirement("ATLA-FEAT-751")]
    [GxPRequirement("ATLA-FEAT-752")]
    public async Task AtlasDoaGrant_FailsClosedWith423_WhenStudyIsFrozenInKernelLocks()
    {
        fixture.SkipIfUnavailable();
        string conn = fixture.ConnectionString!;
        string adminConn = fixture.AdminConnectionString!;
        await MigrateAtlasAndCoreSchemasAsync(adminConn, conn, Ct);

        var scenario = new KernelCollectionScenario(fixture);
        SeedContext seeded = await SeedStudyAndActorsAsync(scenario, Ct);

        // Apply a Frozen lock on the study in PostgreSQL kernel.assertions.
        ApplyLock freeze = await scenario.Observations.LockAsync(
            seeded.Tenant,
            seeded.Study,
            NodeRef.For(seeded.Study),
            Ct,
            LockKind.Frozen);
        await scenario.Protocol.OkAsync(freeze, Ct);

        string grantAction = AtlasDelegationEndpoints.BuildDoaSignatureAction(
            "grant",
            seeded.StudyKey,
            seeded.SiteKey,
            CrcActor,
            "collection.record",
            seeded.SiteKey.Value.ToString("D"));

        await using WebApplicationFactory<Cadence.Platform.Host.Program> host = CreatePlatformHostFactory(conn);
        using HttpClient piClient = CreatePiPlatformClient(host, seeded);

        using var grantReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/atlas/delegation/grant")
        {
            Content = JsonContent.Create(new DoaAssignmentRequest(
                seeded.TenantKey,
                seeded.StudyKey,
                seeded.SiteKey,
                CrcActor,
                "collection.record",
                seeded.SiteKey.Value.ToString("D"),
                "Dr. PI",
                "DELEGATE_DOA",
                "Attempt grant while study is frozen"), options: WireJson),
        };
        grantReq.Headers.Add(
            "X-Sig-Token",
            TestSecurityContext.CreateSigToken(PiActor, grantAction, "atlas.delegation.grant"));

        using HttpResponseMessage response = await piClient.SendAsync(grantReq, Ct);
        string body = await response.Content.ReadAsStringAsync(Ct);
        response.StatusCode.Should().Be(HttpStatusCode.Locked, body);

        using IServiceScope scope = host.Services.CreateScope();
        IGxPAuthorityEvaluator evaluator = scope.ServiceProvider.GetRequiredService<IGxPAuthorityEvaluator>();
        (await evaluator.IsAuthorizedAsync(CreateCrcCaller(seeded), "collection.record", seeded.SiteKey.Value.ToString("D"), Ct))
            .Should().BeFalse("Frozen study must not mutate kernel.grants");
    }

    [Fact]
    [Trait("Category", "GxP_OQ")]
    [GxPRequirement("ATLA-FEAT-751")]
    [GxPRequirement("ATLA-FEAT-753")]
    public async Task AtlasDoaGrant_WithKernelSiteId_ResolvesToStudySiteAndNeverWidensToStudyScope()
    {
        fixture.SkipIfUnavailable();
        string conn = fixture.ConnectionString!;
        string adminConn = fixture.AdminConnectionString!;
        await MigrateAtlasAndCoreSchemasAsync(adminConn, conn, Ct);

        var scenario = new KernelCollectionScenario(fixture);
        string tenantCode = $"T-SITE-{Guid.NewGuid():N}"[..16];
        TenantId tenant = TenantId.New();
        await scenario.Protocol.OkAsync(
            new ProvisionTenant(tenant, tenantCode, "Atlas SiteId resolution tenant", KernelProtocolScenario.Key(), KernelProtocolScenario.Reason), Ct);

        (_, StudyId study) = await scenario.Protocol.NewStudyAsync(tenant, ct: Ct);
        await scenario.EffectiveVersionAsync(tenant, study, Ct);
        StudySiteId studySiteA = await scenario.Observations.AddStudySiteAsync(tenant, study, Ct);
        StudySiteId studySiteB = await scenario.Observations.AddStudySiteAsync(tenant, study, Ct);

        // Look up the kernel.sites.id (distinct from kernel.study_sites.id) for studySiteA.
        Guid kernelSiteAId;
        await using (var npg = new NpgsqlConnection(adminConn))
        {
            await npg.OpenAsync(Ct);
            await using var cmd = npg.CreateCommand();
            cmd.CommandText = "SELECT site_id FROM kernel.study_sites WHERE id = @id";
            cmd.Parameters.AddWithValue("id", studySiteA.Value);
            kernelSiteAId = (Guid)(await cmd.ExecuteScalarAsync(Ct))!;
        }

        kernelSiteAId.Should().NotBe(studySiteA.Value, "kernel.sites.id must differ from kernel.study_sites.id");

        // Grant PI Study-scoped delegable collection.record + atlas.delegation.manage so a Study-scope widening
        // WOULD have succeeded if the bridge still fell back on ScopeUnknown.
        await scenario.Protocol.OkAsync(
            new IssueGrant(
                tenant, GrantId.New(), Actor.Person(PiActor), "collection.record", null,
                AuthorityScope.Study(study), scenario.Tick(), null, WithGrantOption: true,
                KernelProtocolScenario.Key(), "PI study-wide delegation authority"),
            Ct);
        await scenario.Protocol.OkAsync(
            new IssueGrant(
                tenant, GrantId.New(), Actor.Person(PiActor), "atlas.delegation.manage", null,
                AuthorityScope.Study(study), scenario.Tick(), null, WithGrantOption: false,
                KernelProtocolScenario.Key(), "PI DoA management authority"),
            Ct);

        var tenantKey = new ClinicalTenantId(tenant.Value);
        var studyKey = new ClinicalStudyId(study.Value);
        var siteAKey = new ClinicalSiteId(kernelSiteAId);
        var unlinkedSiteKey = ClinicalSiteId.New();

        await using WebApplicationFactory<Cadence.Platform.Host.Program> host = CreatePlatformHostFactory(conn);
        using HttpClient piClient = host.CreateSignedClient(new GatewayIdentity(
            PiActor,
            ["principal_investigator"],
            [kernelSiteAId.ToString("D"), unlinkedSiteKey.Value.ToString("D")],
            TenantId: tenantCode,
            StudyIds: [study.Value.ToString("D")]));

        // A study-level grant covers only the sites the real directory links to the study.
        using (IServiceScope scope = host.Services.CreateScope())
        {
            IGxPAuthorityEvaluator evaluator = scope.ServiceProvider.GetRequiredService<IGxPAuthorityEvaluator>();
            var pi = new GxPCallerContext(
                PiActor, tenantKey, new HashSet<string>(["principal_investigator"]), new HashSet<string>(["*"]), new HashSet<string>(["*"]), false, null);
            Task<bool> Covers(Guid site) => evaluator.IsAuthorizedForAllAsync(
                pi,
                "atlas.delegation.manage",
                [new(GxPScopeKind.Study, study.Value.ToString("D")), new(GxPScopeKind.Site, site.ToString("D"))],
                Ct);
            (await Covers(kernelSiteAId)).Should().BeTrue();
            (await Covers(studySiteB.Value)).Should().BeTrue();
            (await Covers(unlinkedSiteKey.Value)).Should().BeFalse();
        }

        // 1. Grant using kernel SiteId: must resolve to StudySite(studySiteA) and NEVER create a Study-scope grant.
        string grantAction = AtlasDelegationEndpoints.BuildDoaSignatureAction(
            "grant", studyKey, siteAKey, CrcActor, "collection.record", kernelSiteAId.ToString("D"));
        using (var grantReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/atlas/delegation/grant")
        {
            Content = JsonContent.Create(new DoaAssignmentRequest(
                tenantKey,
                studyKey,
                siteAKey,
                CrcActor,
                "collection.record",
                kernelSiteAId.ToString("D"),
                "Dr. PI",
                "DELEGATE_DOA",
                "Delegate site-scoped data entry using kernel SiteId"), options: WireJson),
        })
        {
            grantReq.Headers.Add("X-Sig-Token", TestSecurityContext.CreateSigToken(PiActor, grantAction, "atlas.delegation.grant"));
            using HttpResponseMessage resp = await piClient.SendAsync(grantReq, Ct);
            string body = await resp.Content.ReadAsStringAsync(Ct);
            resp.StatusCode.Should().Be(HttpStatusCode.OK, body);
        }

        using (IServiceScope scope = host.Services.CreateScope())
        {
            IKernelTrustReader trustReader = scope.ServiceProvider.GetRequiredService<IKernelTrustReader>();
            IReadOnlyList<KernelGrantReadModel> crcGrants = await trustReader.ListGrantsAsync(
                tenant,
                new KernelGrantQuery(SystemClock.Instance.UtcNow, SystemClock.Instance.UtcNow, GranteeId: CrcActor, IncludeInactive: false),
                Ct);

            crcGrants.Should().NotContain(
                g => g.ScopeLevel == ScopeLevel.Study || g.ScopeLevel == ScopeLevel.Tenant,
                "site-scoped DoA delegation must never widen to Study or Tenant scope");
            crcGrants.Should().ContainSingle(
                g => g.ScopeLevel == ScopeLevel.StudySite && g.StudySiteId == studySiteA && g.Capability == "collection.record");
            crcGrants.Should().NotContain(g => g.StudySiteId == studySiteB);
        }

        // 2. Grant using an unlinked/unknown SiteId: must fail closed and create zero Study-scope grants.
        string unknownAction = AtlasDelegationEndpoints.BuildDoaSignatureAction(
            "grant", studyKey, unlinkedSiteKey, "crc-unlinked@atlas-kernel-doa.test", "collection.record", unlinkedSiteKey.Value.ToString("D"));
        using (var badReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/atlas/delegation/grant")
        {
            Content = JsonContent.Create(new DoaAssignmentRequest(
                tenantKey,
                studyKey,
                unlinkedSiteKey,
                "crc-unlinked@atlas-kernel-doa.test",
                "collection.record",
                unlinkedSiteKey.Value.ToString("D"),
                "Dr. PI",
                "DELEGATE_DOA",
                "Attempt grant with unlinked site"), options: WireJson),
        })
        {
            badReq.Headers.Add("X-Sig-Token", TestSecurityContext.CreateSigToken(PiActor, unknownAction, "atlas.delegation.grant"));
            using HttpResponseMessage badResp = await piClient.SendAsync(badReq, Ct);
            badResp.IsSuccessStatusCode.Should().BeFalse("unlinked site key must fail closed");
        }

        using (IServiceScope scope = host.Services.CreateScope())
        {
            IKernelTrustReader trustReader = scope.ServiceProvider.GetRequiredService<IKernelTrustReader>();
            IReadOnlyList<KernelGrantReadModel> unlinkedGrants = await trustReader.ListGrantsAsync(
                tenant,
                new KernelGrantQuery(SystemClock.Instance.UtcNow, SystemClock.Instance.UtcNow, GranteeId: "crc-unlinked@atlas-kernel-doa.test", IncludeInactive: false),
                Ct);
            unlinkedGrants.Should().BeEmpty("unlinked site key must never create a Study or Tenant grant");
        }
    }

    private static async Task<SeedContext> SeedStudyAndActorsAsync(KernelCollectionScenario scenario, CancellationToken ct)
    {
        string tenantCode = $"T-DOA-{Guid.NewGuid():N}"[..16];
        TenantId tenant = TenantId.New();
        await scenario.Protocol.OkAsync(
            new ProvisionTenant(tenant, tenantCode, "Atlas Kernel DoA tenant", KernelProtocolScenario.Key(), KernelProtocolScenario.Reason), ct);

        (_, StudyId study) = await scenario.Protocol.NewStudyAsync(tenant, ct);
        await scenario.EffectiveVersionAsync(tenant, study, ct);
        StudySiteId studySite = await scenario.Observations.AddStudySiteAsync(tenant, study, ct);
        EnrollmentId enrollment = await scenario.Observations.ScreenAsync(tenant, studySite, ct);

        // Grant PI delegable collection.record + atlas.delegation.manage at StudySite scope.
        await scenario.Protocol.OkAsync(
            new IssueGrant(
                tenant, GrantId.New(), Actor.Person(PiActor), "collection.record", null,
                AuthorityScope.StudySite(studySite), scenario.Tick(), null, WithGrantOption: true,
                KernelProtocolScenario.Key(), "PI appointed with delegation authority"),
            ct);
        await scenario.Protocol.OkAsync(
            new IssueGrant(
                tenant, GrantId.New(), Actor.Person(PiActor), "atlas.delegation.manage", null,
                AuthorityScope.StudySite(studySite), scenario.Tick(), null, WithGrantOption: false,
                KernelProtocolScenario.Key(), "PI DoA management authority"),
            ct);

        // Grant CRC collection.open only (no collection.record yet) + module service account for form opening.
        await scenario.Protocol.OkAsync(
            new IssueGrant(
                tenant, GrantId.New(), Actor.Person(CrcActor), "collection.open", null,
                AuthorityScope.StudySite(studySite), scenario.Tick(), null, WithGrantOption: false,
                KernelProtocolScenario.Key(), "CRC form-open authority"),
            ct);
        await scenario.Protocol.OkAsync(
            new IssueGrant(
                tenant, GrantId.New(), Actor.ServiceAccount("execution-forms"), "execution.form.open", null,
                AuthorityScope.Tenant(), scenario.Tick(), null, WithGrantOption: false,
                KernelProtocolScenario.Key(), "Module consumer grant"),
            ct);

        return new SeedContext(
            tenant,
            tenantCode,
            study,
            studySite,
            enrollment,
            scenario.Tick(),
            new ClinicalTenantId(tenant.Value),
            new ClinicalStudyId(study.Value),
            new ClinicalSiteId(studySite.Value));
    }

    private static async Task<FormStateResponse> OpenFormAsync(
        HttpClient crcClient, EnrollmentId enrollment, DateTimeOffset collectedAt, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, new Uri(FormEndpoints.RoutePrefix, UriKind.Relative))
        {
            Content = JsonContent.Create(new
            {
                enrollment_id = enrollment.Value,
                collection_spec_id = SpecId,
                planned_activity_id = VisitId,
                collected_at = collectedAt,
            }),
        };
        req.Headers.Add(FormEndpoints.IdempotencyKeyHeader, KernelProtocolScenario.Key());
        req.Headers.Add(GatewayHeaders.ChangeReason, ChangeReasonHeader.Encode("Week 12 visit performed"));

        using HttpResponseMessage resp = await crcClient.SendAsync(req, ct);
        string body = await resp.Content.ReadAsStringAsync(ct);
        resp.StatusCode.Should().Be(HttpStatusCode.Created, body);
        return JsonSerializer.Deserialize<FormStateResponse>(body, WireJson)!;
    }

    private static async Task<HttpResponseMessage> SendFormSaveAsync(
        HttpClient crcClient,
        Guid formId,
        (string Item, decimal Value, int ExpectedRevision) entry,
        CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Put, new Uri($"{FormEndpoints.RoutePrefix}/{formId:D}/values", UriKind.Relative))
        {
            Content = JsonContent.Create(new
            {
                values = new[]
                {
                    new
                    {
                        item_id = entry.Item,
                        value = new { type = "quantity", value = entry.Value, unit = "mm[Hg]" },
                        expected_revision = entry.ExpectedRevision,
                    },
                },
            }),
        };
        req.Headers.Add(FormEndpoints.IdempotencyKeyHeader, KernelProtocolScenario.Key());
        req.Headers.Add(GatewayHeaders.ChangeReason, ChangeReasonHeader.Encode(SaveReason));
        return await crcClient.SendAsync(req, ct);
    }

    private static async Task<Guid> QueryAtlasKernelGrantIdAsync(string connectionString, Guid assignmentRecordId, CancellationToken ct)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """SELECT kernel_grant_id FROM atlas.atlas_doa_assignment_records WHERE "Id" = @id""";
        cmd.Parameters.AddWithValue("id", assignmentRecordId);
        object? result = await cmd.ExecuteScalarAsync(ct);
        result.Should().BeOfType<Guid>("Atlas DoA record must persist canonical kernel_grant_id");
        return (Guid)result!;
    }

    private static HttpClient CreatePiPlatformClient(WebApplicationFactory<Cadence.Platform.Host.Program> host, SeedContext seeded)
    {
        string studyStr = seeded.Study.Value.ToString("D");
        string siteStr = seeded.StudySite.Value.ToString("D");
        return host.CreateSignedClient(new GatewayIdentity(
            PiActor,
            ["principal_investigator"],
            [siteStr],
            TenantId: seeded.TenantCode,
            StudyIds: [studyStr]));
    }

    private static GxPCallerContext CreateCrcCaller(SeedContext seeded) =>
        new(
            CrcActor,
            seeded.TenantKey,
            new HashSet<string>(["site_coordinator"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>([seeded.SiteKey.Value.ToString("D")], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>([seeded.StudyKey.Value.ToString("D")], StringComparer.OrdinalIgnoreCase),
            IsParticipant: false,
            ParticipantSubject: null);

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

    private static async Task MigrateAtlasAndCoreSchemasAsync(
        string adminConnectionString,
        string runtimeConnectionString,
        CancellationToken ct)
    {
        string atlasConn = CadenceDatabaseExtensions.WithModuleSchema(adminConnectionString, AtlasDbContext.AtlasSchemaName);
        var atlasOptions = new DbContextOptionsBuilder<AtlasDbContext>()
            .UseNpgsql(atlasConn, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", AtlasDbContext.AtlasSchemaName))
            .Options;
        await using (var atlasDb = new AtlasDbContext(atlasOptions))
        {
            await atlasDb.Database.MigrateAsync(ct);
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
                GRANT USAGE ON SCHEMA atlas, core TO {quotedRole};
                GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA atlas, core TO {quotedRole};
                GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA atlas, core TO {quotedRole};
                """;
            await cmd.ExecuteNonQueryAsync(ct);
        }
    }

    private sealed record SeedContext(
        TenantId Tenant,
        string TenantCode,
        StudyId Study,
        StudySiteId StudySite,
        EnrollmentId Enrollment,
        DateTimeOffset CollectedAt,
        ClinicalTenantId TenantKey,
        ClinicalStudyId StudyKey,
        ClinicalSiteId SiteKey);
}
