using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.IntegrationTests.Intelligence;
using Cadence.Kernel;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.References;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;
using Cadence.Modules.Intelligence.Grounding;
using Cadence.Modules.Intelligence.Grounding.PlanStore;
using Cadence.Modules.Intelligence.Tasks.Starter;
using Cadence.Modules.Intelligence.Tools;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Security;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Xunit;

namespace Cadence.IntegrationTests.Kernel;

/// <summary>
/// The plan a Proposal points at, stored and served by the real kernel host on PostgreSQL (ADR-2633 §4.7, ADR-2632):
/// the host's plan operator checks the bytes against their hash, stores them under tenant Row-Level Security and
/// registers the kernel artifact version that names them; a retry replays, and other bytes for the same run are refused.
/// A reviewer reads the plan with its hash verified as read, every cited object titled or masked in place for them, and
/// no run, agent or requester identity. A caller who may not see the study is refused, and another tenant finds nothing.
/// Skipped unless <c>CADENCE_TEST_POSTGRES</c> or <c>CADENCE_TEST_DOCKER=1</c> is set.
/// </summary>
[Trait("Category", "Integration")]
public sealed class KernelAgentPlanHostPostgresTests(IntelligenceModulePostgresFixture fixture) : IClassFixture<IntelligenceModulePostgresFixture>, IDisposable
{
    private const string Reviewer = "reviewer@plan-host.test";
    private const string Stranger = "stranger@plan-host.test";
    private const string Requester = "data-manager@plan-host.test";
    private const string Model = "claude-opus-5";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    private readonly KernelProtocolScenario _scenario = new(fixture);
    private WebApplicationFactory<Cadence.Kernel.Host.Program>? _host;

    public void Dispose() => _host?.Dispose();

    /// <summary>
    /// The plan operator stores an agent's plan and registers its artifact version; the reviewer reads it titled and
    /// masked for them, with no identity of the run, and a stranger or another tenant cannot read it.
    /// </summary>
    [Fact(DisplayName = "HostPlan_IsStoredByThePlanOperator_AndReadMaskedForTheReviewer")]
    [GxPRequirement("PRD-SYS-051")]
    public async Task HostPlanIsStoredByThePlanOperatorAndReadMaskedForTheReviewer()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (code, tenant, study, hidden) = await SeedAsync(ct);
        var (otherCode, _, _, _) = await SeedAsync(ct);
        using var reviewer = Client(code, Reviewer);
        using var stranger = Client(code, Stranger);
        using var outsider = Client(otherCode, Reviewer);

        var runId = Guid.NewGuid();
        var principal = new AgentPrincipal(tenant, Actor.AutomationAgent("data-reviewer"), Actor.Person(Requester), runId);
        var plan = Plan(runId, study, hidden, "Raise a query on the potassium value");
        var store = _host!.Services.GetRequiredService<IPlanArtifactStore>();
        var stored = await store.StoreAsync(principal, study, plan, ct);
        stored.IsSuccess.Should().BeTrue(stored.Error?.Message);
        var version = stored.Value!;
        (await store.StoreAsync(principal, study, plan, ct)).Value.Should().Be(version, "a retry for the same run replays");
        (await store.StoreAsync(principal, study, Plan(runId, study, hidden, "Close every query"), ct)).Error!.Code
            .Should().Be(KernelErrors.IdempotencyConflict.Code, "only the same bytes may stand for one run's plan");

        var planRef = NodeRef.For(version).ToString();
        using var response = await reviewer.GetAsync(new Uri($"/api/v1/ai/plans/{planRef}", UriKind.Relative), ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        response.StatusCode.Should().Be(HttpStatusCode.OK, text);
        var read = JsonSerializer.Deserialize<AgentPlanResponse>(text, Json)!;
        read.PlanRef.Should().Be(planRef);
        read.ContentHash.Should().Be(plan.ContentHash);
        read.HashVerified.Should().BeTrue();
        read.Header!.TaskKey.Should().Be(StarterTasks.QueryDraft);
        read.Header.ModelId.Should().Be(Model);
        read.Header.RiskClass.Should().NotBeNull();
        var claim = read.Claims.Should().ContainSingle().Subject;
        claim.Citations.Select(c => (c.Ref, c.Mask)).Should().Equal(
            (NodeRef.For(study).ToString(), (string?)null),
            (NodeRef.For(hidden).ToString(), "not_permitted"));
        claim.Citations[0].Title.Should().NotBeNullOrWhiteSpace();
        claim.Citations[1].Title.Should().BeNull();
        claim.Values.Should().ContainSingle().Which.Display.Should().Be("5.9 mmol/L");
        read.Dropped.Should().ContainSingle().Which.Should().Be(new AgentPlanDroppedResponse("claim", 1, "citation_not_read"));
        text.Should().NotContain(runId.ToString("D")).And.NotContain(runId.ToString("N")).And.NotContain(Requester).And.NotContain("data-reviewer");

        (await stranger.GetAsync(new Uri($"/api/v1/ai/plans/{planRef}", UriKind.Relative), ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await outsider.GetAsync(new Uri($"/api/v1/ai/plans/{planRef}", UriKind.Relative), ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await reviewer.GetAsync(new Uri($"/api/v1/ai/plans/{NodeRef.For(study)}", UriKind.Relative), ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        await using var db = fixture.CreateContext(tenant);
        var artifact = await db.ArtifactVersions.AsNoTracking().SingleAsync(v => v.Id == version, ct);
        artifact.ContentHash.Should().Be(plan.ContentHash);
        artifact.StorageRef.Should().Be(AgentPlan.StorageRefFor(version));
        var row = await _host.Services.GetRequiredService<IAgentPlans>().FindAsync(tenant, version, ct);
        row!.HashVerifies().Should().BeTrue();
        row.RunId.Should().Be(runId);
    }

    private PlanContent Plan(Guid runId, StudyId study, StudyId hidden, string intent)
    {
        var configuration = StarterTasks.All.Single(t => t.Key == StarterTasks.QueryDraft);
        var at = fixture.Clock.UtcNow;
        var document = new PlanDocument(
            PlanDocument.CurrentSchema,
            runId,
            "agent:data-reviewer",
            Requester,
            NodeRef.For(study).ToString(),
            intent,
            new PlanModel(Model),
            new PlanConfiguration(configuration.Key, configuration.Version, configuration.ContentHash),
            [
                new PlanClaim(
                    "The potassium value is above the reference range",
                    [NodeRef.For(study).ToString(), NodeRef.For(hidden).ToString()],
                    [new PlanValue(NodeRef.For(study).ToString(), JsonSerializer.SerializeToElement(new { value = 5.9, unit = "mmol/L" }))]),
            ],
            [NodeRef.For(study).ToString()],
            ["observation.query"],
            [new PlanDroppedItem(DroppedItemKind.Claim, 1, DropReason.CitationNotRead)],
            [new PlanToolCall("kernel.read", null, at, at)],
            at);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(document, IntelligenceToolsJsonContext.Default.PlanDocument);
        return new PlanContent(bytes, ContentHash.OfBytes(bytes), PlanDocument.MediaType);
    }

    /// <summary>A tenant with a study the reviewer is granted in and a second study the reviewer may not see.</summary>
    private async Task<(string Code, TenantId Tenant, StudyId Study, StudyId Hidden)> SeedAsync(CancellationToken ct)
    {
        var code = $"T-PLN-{Guid.NewGuid():N}"[..16];
        var tenant = TenantId.New();
        await _scenario.OkAsync(new ProvisionTenant(tenant, code, "Plan host tenant", KernelProtocolScenario.Key(), KernelProtocolScenario.Reason), ct);
        var (_, study) = await _scenario.NewStudyAsync(tenant, ct);
        var (_, hidden) = await _scenario.NewStudyAsync(tenant, ct);
        await _scenario.OkAsync(
            new IssueGrant(tenant, GrantId.New(), Actor.Person(Reviewer), "proposal.approve", null, AuthorityScope.Study(study),
                fixture.Clock.Advance(TimeSpan.FromSeconds(1)), null, false, KernelProtocolScenario.Key(), "Appointed to role"),
            ct);
        fixture.Clock.Advance(TimeSpan.FromSeconds(1));
        return (code, tenant, study, hidden);
    }

    private HttpClient Client(string tenantCode, string userId)
    {
        _host ??= new WebApplicationFactory<Cadence.Kernel.Host.Program>().WithWebHostBuilder(builder => builder
            .UseTestGatewaySecret()
            .UseTestBiometricLivenessKey()
            .UseSetting("ConnectionStrings:cadence", fixture.ConnectionString)
            .ConfigureTestServices(services =>
            {
                services.RemoveAll<IClock>();
                services.AddSingleton<IClock>(fixture.Clock);
            }));
        return _host.CreateSignedClient(new GatewayIdentity(userId, [], [], TenantId: tenantCode));
    }
}
