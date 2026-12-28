using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Database;
using Cadence.Database.Audit;
using Cadence.Database.Tenancy;
using Cadence.Kernel;
using Cadence.Products.Blueprint.Compiler;
using Cadence.Products.Blueprint.Contracts;
using Cadence.Products.Blueprint.Persistence;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.TestSupport.Database;
using Cadence.TestSupport.Hosting;

using FluentAssertions;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

using static Cadence.Products.Blueprint.IntegrationTests.BlueprintAmendmentScenario;

namespace Cadence.Products.Blueprint.IntegrationTests;

/// <summary>
/// PostgreSQL proof that Blueprint amendment impact never reports collected evidence as preserved unless it examined it,
/// that the Merkle audit entry commits or rolls back with the record it describes, and that amendment reads and writes
/// stay inside the caller's authorized study and out of a locked one (CAD-3289).
/// </summary>
[Trait("Category", "Integration")]
public sealed class BlueprintAmendmentImpactPostgresTests(ThrowawayPostgresDatabase database)
    : IClassFixture<ThrowawayPostgresDatabase>
{
    private const string ServiceActor = "svc:blueprint-amendment-tests";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    [KernelRule("K-PROT-2")]
    public async Task Impact_WithoutAKernelComparison_NeverReportsEvidencePreserved()
    {
        (SingleProductTestHost host, HttpClient client, _, TenantId tenant, StudyId study) = await StartAsync();
        await using SingleProductTestHost ownedHost = host;
        using HttpClient ownedClient = client;

        // Nothing was compiled or promoted: the request holds only lists somebody typed.
        AmendmentBlastRadiusReport report = await AnalyzeAsync(client, ImpactRequest(tenant, study));

        report.SimulationResultHash.Should().BeNull();
        report.PreservesPriorEvidence.Should().BeFalse("no collected evidence was examined");
        (await ReadRiskReasonsAsync(database.AdminDatabaseConnectionString!, tenant)).Should().Contain("not_assessed");
        (await ListAsync(client, study)).Should().ContainSingle(r => r.AssessmentId == report.AssessmentId && !r.PreservesPriorEvidence);
    }

    [Fact]
    [KernelRule("K-PROT-2")]
    public async Task Impact_WhenACollectedItemChangesMeaning_ReportsEvidenceNotPreserved()
    {
        (SingleProductTestHost host, HttpClient client, GatewayIdentity lead, TenantId tenant, StudyId study) = await StartAsync();
        await using SingleProductTestHost ownedHost = host;
        using HttpClient ownedClient = client;
        ProtocolVersionId baseline = await PromoteBaselineAsync(host, client, lead, tenant, study);
        await CollectHeartRateAsync(host, tenant, study, baseline);

        // The item keeps its id but now asks for a different measurement, so nothing is "removed".
        BlueprintCompilationArtifact amended = await CompileAsync(client, tenant, study, "v2.0", Usdm("C25208", "Weight"));
        await PromoteAsync(host, client, lead.UserId, tenant, amended.BuildId, baseline);

        AmendmentBlastRadiusReport report = await AnalyzeAsync(client, ImpactRequest(tenant, study));

        report.SimulationResultHash.Should().NotBeNullOrWhiteSpace();
        report.PreservesPriorEvidence.Should().BeFalse("a saved heart rate depends on the item the amendment changes");
        (await ReadRiskReasonsAsync(database.AdminDatabaseConnectionString!, tenant)).Should().Equal("collected_evidence_affected");
        report.EvidenceRiskReasons.Should().Equal("collected_evidence_affected");
        (await ListAsync(client, study)).Should().ContainSingle().Which.EvidenceRiskReasons.Should().Equal("collected_evidence_affected");
        report.AffectedForms.Should().Contain("ACT_VITALS.BC_HR");
        report.AffectedVisits.Should().NotContain("ACT_VITALS.BC_HR", "a form item is not a visit");
    }

    [Fact]
    [KernelRule("K-PROT-2")]
    public async Task Impact_WhenTheValueWasCollectedUnderAnEarlierVersion_ReportsEvidenceNotPreserved()
    {
        (SingleProductTestHost host, HttpClient client, GatewayIdentity lead, TenantId tenant, StudyId study) = await StartAsync();
        await using SingleProductTestHost ownedHost = host;
        using HttpClient ownedClient = client;
        ProtocolVersionId first = await PromoteBaselineAsync(host, client, lead, tenant, study);
        await CollectHeartRateAsync(host, tenant, study, first);
        BlueprintCompilationArtifact added = await CompileAsync(client, tenant, study, "v2.0", Usdm(addLabVisit: true));
        ProtocolVersionId second = await PromoteAsync(host, client, lead.UserId, tenant, added.BuildId, first);
        await ApproveAmendmentAsync(host, tenant, study, second);

        // The heart rate was saved under v1.0; v3.0 amends v2.0, which never touched the item.
        BlueprintCompilationArtifact changed = await CompileAsync(client, tenant, study, "v3.0", Usdm("C25208", "Weight", addLabVisit: true));
        await PromoteAsync(host, client, lead.UserId, tenant, changed.BuildId, second);

        AmendmentBlastRadiusReport report = await AnalyzeAsync(client, ImpactRequest(tenant, study, "v2.0", "v3.0"));

        report.PreservesPriorEvidence.Should().BeFalse("the value saved under v1.0 depends on the item v3.0 changes");
        (await ReadRiskReasonsAsync(database.AdminDatabaseConnectionString!, tenant)).Should().Equal("collected_evidence_affected");
    }

    [Fact]
    [KernelRule("K-PROT-2")]
    public async Task Impact_WhenTheAmendmentLeavesCollectedItemsAlone_ReportsEvidencePreserved()
    {
        (SingleProductTestHost host, HttpClient client, GatewayIdentity lead, TenantId tenant, StudyId study) = await StartAsync();
        await using SingleProductTestHost ownedHost = host;
        using HttpClient ownedClient = client;
        ProtocolVersionId baseline = await PromoteBaselineAsync(host, client, lead, tenant, study);
        await CollectHeartRateAsync(host, tenant, study, baseline);
        BlueprintCompilationArtifact amended = await CompileAsync(client, tenant, study, "v2.0", Usdm(addLabVisit: true));
        await PromoteAsync(host, client, lead.UserId, tenant, amended.BuildId, baseline);

        AmendmentBlastRadiusReport report = await AnalyzeAsync(client, ImpactRequest(tenant, study));

        report.StructuralDiffCount.Should().BeGreaterThan(0);
        report.AffectedForms.Should().Contain("ACT_TEMP");
        report.AffectedVisits.Should().Contain("SAI_2").And.NotContain("ACT_TEMP");
        report.PreservesPriorEvidence.Should().BeTrue("the amendment only adds a visit and its form");
        (await ReadRiskReasonsAsync(database.AdminDatabaseConnectionString!, tenant)).Should().BeEmpty();
        (await ListAsync(client, study)).Should().ContainSingle(r => r.PreservesPriorEvidence && r.EvidenceRiskReasons!.Count == 0);
    }

    [Fact]
    [KernelRule("K-PROT-2")]
    public async Task Impact_WhenTheNamedBaselineIsNotTheVersionCompared_IsRefused()
    {
        (SingleProductTestHost host, HttpClient client, GatewayIdentity lead, TenantId tenant, StudyId study) = await StartAsync();
        await using SingleProductTestHost ownedHost = host;
        using HttpClient ownedClient = client;
        ProtocolVersionId first = await PromoteBaselineAsync(host, client, lead, tenant, study);
        BlueprintCompilationArtifact second = await CompileAsync(client, tenant, study, "v2.0", Usdm(addLabVisit: true));
        await PromoteAsync(host, client, lead.UserId, tenant, second.BuildId, first);
        BlueprintCompilationArtifact other = await CompileAsync(client, tenant, study, "v1.5", Usdm("C25208", "Weight"));
        await PromoteAsync(host, client, lead.UserId, tenant, other.BuildId, first);

        // v2.0 was forked from v1.0, so a v1.5 -> v2.0 report would describe a comparison nobody made.
        HttpResponseMessage refused = await SendAnalyzeAsync(client, ImpactRequest(tenant, study, baseline: "v1.5"));

        refused.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity, await refused.Content.ReadAsStringAsync(Ct));
        (await CountRowsAsync(database.AdminDatabaseConnectionString!, tenant)).Impacts.Should().Be(0);
    }

    [Fact]
    [KernelRule("K-TX-1")]
    public async Task Impact_WhenTheWriteFails_LeavesNoAuditEntry_AndARetryWritesExactlyOne()
    {
        (SingleProductTestHost host, HttpClient client, _, TenantId tenant, StudyId study) = await StartAsync();
        await using SingleProductTestHost ownedHost = host;
        using HttpClient ownedClient = client;
        string admin = database.AdminDatabaseConnectionString!;

        await FailThenRetryAsync(host, tenant, (service, caller) => service.AnalyzeAmendmentImpactAsync(caller, ImpactRequest(tenant, study), Ct), async () =>
            (await CountRowsAsync(admin, tenant)).Should().Be((0, 0, 0), "the audit entry belongs to the assessment that rolled back"));

        (await CountRowsAsync(admin, tenant)).Should().Be((1, 0, 1));
        await VerifyChainAsync(host, tenant);
    }

    [Fact]
    [KernelRule("K-TX-1")]
    public async Task Compile_WhenTheWriteFails_LeavesNoAuditEntry_AndARetryWritesExactlyOne()
    {
        (SingleProductTestHost host, HttpClient client, _, TenantId tenant, StudyId study) = await StartAsync();
        await using SingleProductTestHost ownedHost = host;
        using HttpClient ownedClient = client;
        string admin = database.AdminDatabaseConnectionString!;
        var request = new BlueprintCompilationRequest(Tenant(tenant), Study(study), "v1.0", Usdm(), [], [], "Compile baseline", "usdm_json", "v1.usdm.json");

        await FailThenRetryAsync(host, tenant, (service, caller) => service.CompileProtocolAsync(caller, request, Ct), async () =>
            (await CountRowsAsync(admin, tenant)).Should().Be((0, 0, 0), "the audit entry belongs to the build that rolled back"));

        (await CountRowsAsync(admin, tenant)).Should().Be((0, 1, 1));
        await VerifyChainAsync(host, tenant);
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task Impact_NamingAnotherStudysProtocolVersion_IsNotFoundAndRecordsNothing()
    {
        (SingleProductTestHost host, HttpClient client, GatewayIdentity lead, TenantId tenant, StudyId study) = await StartAsync();
        await using SingleProductTestHost ownedHost = host;
        using HttpClient ownedClient = client;
        ProtocolVersionId baseline = await PromoteBaselineAsync(host, client, lead, tenant, study);
        BlueprintCompilationArtifact amended = await CompileAsync(client, tenant, study, "v2.0", Usdm("C25208", "Weight"));
        ProtocolVersionId foreign = await PromoteAsync(host, client, lead.UserId, tenant, amended.BuildId, baseline);

        StudyId ownStudy = await NewStudyAsync(host, tenant);
        GatewayIdentity outsider = NewUser(tenant, "bp-outsider");
        BlueprintPostgresFixture.GrantBlueprintAuthorities(host.Services, Tenant(tenant), outsider.UserId, Study(ownStudy));
        using HttpClient outsiderClient = host.CreateSignedClient(outsider);

        HttpResponseMessage refused = await SendAnalyzeAsync(
            outsiderClient, ImpactRequest(tenant, ownStudy) with { KernelProtocolVersionId = foreign.Value });

        string body = await refused.Content.ReadAsStringAsync(Ct);
        refused.StatusCode.Should().Be(HttpStatusCode.NotFound, body);
        body.Should().NotContain("ACT_VITALS").And.NotContain("BC_HR").And.NotContain(study.Value.ToString("D"));
        (await CountRowsAsync(database.AdminDatabaseConnectionString!, tenant)).Impacts.Should().Be(0);
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task StudyScopedCaller_CannotReachAnotherStudy_ByNamingTheirOwnInTheQuery()
    {
        (SingleProductTestHost host, HttpClient client, _, TenantId tenant, StudyId study) = await StartAsync();
        await using SingleProductTestHost ownedHost = host;
        using HttpClient ownedClient = client;
        BlueprintCompilationArtifact build = await CompileAsync(client, tenant, study, "v1.0", Usdm());
        await AnalyzeAsync(client, ImpactRequest(tenant, study));
        (int impacts, int builds, int auditEntries) = await CountRowsAsync(database.AdminDatabaseConnectionString!, tenant);

        StudyId ownStudy = await NewStudyAsync(host, tenant);
        GatewayIdentity outsider = NewUser(tenant, "bp-study-scoped");
        GrantStudyOnly(host, tenant, outsider, ownStudy);
        using HttpClient outsiderClient = host.CreateSignedClient(outsider);
        string own = $"?studyKey={ownStudy.Value:D}";
        string ownScope = $"&scopeKey={ownStudy.Value:D}";
        string buildPath = $"/api/v1/blueprint/compilations/{build.BuildId:D}";

        // The caller's own study in the query used to unlock whatever study the body or the build belonged to.
        (await SendAnalyzeAsync(outsiderClient, ImpactRequest(tenant, study), own)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await outsiderClient.GetAsync($"/api/v1/blueprint/amendments/impact?studyKey={study.Value:D}{ownScope}", Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await outsiderClient.GetAsync($"/api/v1/blueprint/compilations?studyKey={study.Value:D}{ownScope}", Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await outsiderClient.PostAsJsonAsync(
            "/api/v1/blueprint/compilations" + own,
            new BlueprintCompilationRequest(Tenant(tenant), Study(study), "v9.0", Usdm(), [], [], "Cross-study compile", "usdm_json", "x.json"),
            BlueprintPostgresFixture.SnakeCaseJson,
            Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        HttpResponseMessage hidden = await outsiderClient.GetAsync(buildPath + own, Ct);
        HttpResponseMessage unknown = await outsiderClient.GetAsync($"/api/v1/blueprint/compilations/{Guid.NewGuid():D}{own}", Ct);
        hidden.StatusCode.Should().Be(HttpStatusCode.NotFound);
        unknown.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await outsiderClient.GetAsync(buildPath + "/artifacts/usdm" + own, Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await SendPromoteAsync(host, outsiderClient, outsider.UserId, tenant, build.BuildId, query: own)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        (await CountRowsAsync(database.AdminDatabaseConnectionString!, tenant)).Should().Be((impacts, builds, auditEntries));

        // The same grants still work inside the caller's own study.
        BlueprintCompilationArtifact ownBuild = await CompileAsync(outsiderClient, tenant, ownStudy, "v1.0", Usdm());
        (await outsiderClient.GetAsync($"/api/v1/blueprint/compilations/{ownBuild.BuildId:D}{own}", Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        await AnalyzeAsync(outsiderClient, ImpactRequest(tenant, ownStudy));

        // A build route names no study, so the build's own study decides without the caller repeating it.
        (await outsiderClient.GetAsync($"/api/v1/blueprint/compilations/{ownBuild.BuildId:D}", Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await outsiderClient.GetAsync(buildPath, Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await outsiderClient.GetAsync(buildPath + "/artifacts/usdm", Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await SendPromoteAsync(host, outsiderClient, outsider.UserId, tenant, build.BuildId)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task LockedStudy_RefusesAmendmentAssessmentAndPromotion_WithNothingRecorded()
    {
        var writeLock = new ControllableWriteLock();
        (SingleProductTestHost host, HttpClient client, GatewayIdentity lead, TenantId tenant, StudyId study) = await StartAsync(writeLock);
        await using SingleProductTestHost ownedHost = host;
        using HttpClient ownedClient = client;
        BlueprintCompilationArtifact build = await CompileAsync(client, tenant, study, "v1.0", Usdm());
        (int impacts, int builds, int auditEntries) = await CountRowsAsync(database.AdminDatabaseConnectionString!, tenant);

        writeLock.IsWritable = false;
        HttpResponseMessage assessment = await SendAnalyzeAsync(client, ImpactRequest(tenant, study));
        assessment.StatusCode.Should().Be(HttpStatusCode.Locked, await assessment.Content.ReadAsStringAsync(Ct));
        HttpResponseMessage promotion = await SendPromoteAsync(host, client, lead.UserId, tenant, build.BuildId);
        promotion.StatusCode.Should().Be(HttpStatusCode.Locked, await promotion.Content.ReadAsStringAsync(Ct));
        (await CountRowsAsync(database.AdminDatabaseConnectionString!, tenant)).Should().Be((impacts, builds, auditEntries));

        writeLock.IsWritable = true;
        await PromoteAsync(host, client, lead.UserId, tenant, build.BuildId);
        await AnalyzeAsync(client, ImpactRequest(tenant, study));
    }

    private async Task<(SingleProductTestHost Host, HttpClient Client, GatewayIdentity Lead, TenantId Tenant, StudyId Study)> StartAsync(
        IGxPClinicalWriteLock? writeLock = null)
    {
        database.SkipIfUnavailable();
        await MigrateSchemasAsync(database.AdminDatabaseConnectionString!, database.ConnectionString!, Ct);
        SingleProductTestHost host = await StartHostAsync(database.ConnectionString!, writeLock);
        TenantId tenant = await NewTenantAsync(host);
        StudyId study = await NewStudyAsync(host, tenant);
        GatewayIdentity lead = NewUser(tenant, "bp-amend-lead");
        BlueprintPostgresFixture.GrantBlueprintAuthorities(host.Services, Tenant(tenant), lead.UserId, Study(study));
        return (host, host.CreateSignedClient(lead), lead, tenant, study);
    }

    private static async Task<ProtocolVersionId> PromoteBaselineAsync(
        SingleProductTestHost host, HttpClient client, GatewayIdentity lead, TenantId tenant, StudyId study)
    {
        BlueprintCompilationArtifact build = await CompileAsync(client, tenant, study, "v1.0", Usdm());
        ProtocolVersionId version = await PromoteAsync(host, client, lead.UserId, tenant, build.BuildId);
        await ApproveAsync(host, tenant, version);
        return version;
    }

    private static void GrantStudyOnly(SingleProductTestHost host, TenantId tenant, GatewayIdentity user, StudyId study)
    {
        IGxPAuthorityStore store = host.Services.GetRequiredService<IGxPAuthorityStore>();
        foreach (string capability in new[]
        {
            "blueprint.compilations.write",
            "blueprint.compilations.read",
            "blueprint.compilations.promote",
            "blueprint.amendments.analyze",
            "blueprint.amendments.read",
        })
        {
            store.Grant(Tenant(tenant), user.UserId, capability, Study(study).ToString());
        }
    }

    private static async Task<List<AmendmentBlastRadiusReport>> ListAsync(HttpClient client, StudyId study) =>
        (await client.GetFromJsonAsync<List<AmendmentBlastRadiusReport>>(
            $"/api/v1/blueprint/amendments/impact?studyKey={study.Value:D}", BlueprintPostgresFixture.SnakeCaseJson, Ct))!;

    /// <summary>Runs one write that fails just before it saves, checks what is left, then runs it again on the same service.</summary>
    private static async Task FailThenRetryAsync(
        SingleProductTestHost host,
        TenantId tenant,
        Func<IBlueprintCompilerService, GxPCallerContext, Task> write,
        Func<Task> assertNothingPersisted)
    {
        var caller = new GxPCallerContext(
            ServiceActor, Tenant(tenant), new HashSet<string>(), new HashSet<string>(), new HashSet<string> { "*" }, IsParticipant: false, ParticipantSubject: null);
        using IServiceScope scope = host.Services.CreateScope();
        using IDisposable auditActor = scope.ServiceProvider.GetRequiredService<IAuditActorScope>().Begin(ServiceActor, "Drive the write without a request");
        using IDisposable tenantBinding = scope.ServiceProvider.GetRequiredService<ITenantScope>().Bind(tenant.Value);
        IBlueprintCompilerService service = scope.ServiceProvider.GetRequiredService<IBlueprintCompilerService>();
        var injector = new FailBeforeSaveOfBusinessRow(scope.ServiceProvider.GetRequiredService<BlueprintDbContext>());
        using (GxPProductTransactionFaultInjectorAmbient.Push(injector))
        {
            Func<Task> failing = () => write(service, caller);
            await failing.Should().ThrowAsync<InvalidOperationException>().WithMessage("Injected*");
        }

        await assertNothingPersisted();
        await write(service, caller);
    }

    private static async Task VerifyChainAsync(SingleProductTestHost host, TenantId tenant)
    {
        using IDisposable tenantBinding = host.Services.GetRequiredService<ITenantScope>().Bind(tenant.Value);
        GxPAuditVerificationResult chain = await host.Services
            .GetRequiredService<IGxPMerkleAuditService<BlueprintDbContext>>()
            .VerifyChainAsync(Tenant(tenant), cancellationToken: Ct);
        chain.IsValid.Should().BeTrue(chain.FailureReason);
        chain.VerifiedCount.Should().BePositive();
    }

    /// <summary>
    /// Fails the transaction that saves the assessment or build, and lets an audit entry written in a transaction of its
    /// own through, which is how a detached entry would survive the failure.
    /// </summary>
    private sealed class FailBeforeSaveOfBusinessRow(BlueprintDbContext db) : IGxPProductTransactionFaultInjector
    {
        public ValueTask OnStageAsync(GxPProductTransactionStage stage, CancellationToken cancellationToken = default)
        {
            bool savesBusinessRow = db.ChangeTracker.HasChanges();
            return stage == GxPProductTransactionStage.BeforeSave && savesBusinessRow
                ? throw new InvalidOperationException("Injected failure before the Blueprint row is saved.")
                : ValueTask.CompletedTask;
        }
    }
}
