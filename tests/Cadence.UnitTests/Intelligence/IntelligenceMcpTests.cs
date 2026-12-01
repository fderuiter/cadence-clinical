using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.References;
using Cadence.Kernel.Simulation;
using Cadence.Modules.Intelligence.Application;
using Cadence.Modules.Intelligence.Domain;
using Cadence.Modules.Intelligence.Endpoints;
using Cadence.Modules.Intelligence.Mcp;
using Cadence.Modules.Intelligence.Tools;
using Cadence.Security.Authentication;
using Cadence.Security.DependencyInjection;
using Cadence.Security.Rbac;
using Cadence.Testing.Security;

using FluentAssertions;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Xunit;

namespace Cadence.UnitTests.Intelligence;

/// <summary>
/// The MCP server for outside agents (ADR-2633 §4.8): signed-in callers only, the read profile only, and the same
/// visibility and envelope as in-app agents.
/// </summary>
public sealed class IntelligenceMcpTests
{
    private readonly IntelligenceWorld world = new();

    [Fact]
    public async Task ListsTheReadProfile_MarkedReadOnly()
    {
        await using var app = await StartAsync();

        var result = await RpcAsync(app.GetTestClient(), "tools/list", new { });

        var tools = result.GetProperty("tools").EnumerateArray().ToList();
        tools.Select(t => t.GetProperty("name").GetString()).Should().BeEquivalentTo(KernelToolNames.McpProfile);
        tools.Should().NotContain(t => t.GetProperty("name").GetString() == KernelToolNames.Simulate);
        tools.Should().OnlyContain(t => t.GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean());
    }

    [Fact]
    public async Task CallsAToolAsTheSignedInPerson_ThroughTheEnvelope()
    {
        world.Visibility.Hide(IntelligenceWorld.Requester, IntelligenceWorld.HiddenSite);
        await using var app = await StartAsync();

        var result = await RpcAsync(app.GetTestClient(), "tools/call", new { name = KernelToolNames.SearchKernel, arguments = new { text = "site" } });

        result.GetProperty("isError").GetBoolean().Should().BeFalse();
        var envelope = JsonDocument.Parse(result.GetProperty("content")[0].GetProperty("text").GetString()!).RootElement;
        envelope.GetProperty("trust").GetString().Should().Be(ToolDataPolicy.UntrustedData);
        envelope.GetProperty("data").GetProperty("hits").EnumerateArray().Select(h => h.GetProperty("ref").GetString())
            .Should().Equal(IntelligenceWorld.Site.ToString());
    }

    [Fact]
    public async Task AToolOutsideTheProfile_IsRefused()
    {
        await using var app = await StartAsync();

        var result = await RpcAsync(app.GetTestClient(), "tools/call", new { name = KernelToolNames.Simulate, arguments = new { candidate = "protocol_version:01920000-0000-7000-8000-000000000401" } });

        result.GetProperty("isError").GetBoolean().Should().BeTrue();
        result.GetProperty("structuredContent").GetProperty("error").GetProperty("code").GetString().Should().Be(ToolErrors.NotAllowed);
    }

    [Fact]
    public async Task ASignInWithoutAnActiveTenant_ReadsNothing()
    {
        await using var app = await StartAsync(tenant: "unknown");

        var result = await RpcAsync(app.GetTestClient(), "tools/call", new { name = KernelToolNames.GetNode, arguments = new { node = IntelligenceWorld.Site.ToString() } });

        result.GetProperty("isError").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task AnAnonymousCaller_IsRefused()
    {
        await using var app = await StartAsync(authenticated: false);

        using var response = await PostAsync(app.GetTestClient(), "tools/list", new { });

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task GrantNodeVisibility_FailsClosedWhenUnseeded_RevealsCallerScopeWithDefaultMcpSeed_AndMasksBlindedUntilUnblindGranted()
    {
        var store = new InMemoryMcpAuthorityStore();
        var studyId = StudyId.FromGuid(IntelligenceWorld.Study.Id);
        var visibleSiteId = StudySiteId.FromGuid(IntelligenceWorld.Site.Id);
        var hiddenSiteId = StudySiteId.FromGuid(IntelligenceWorld.HiddenSite.Id);
        var siteScopePath = new ScopePath(Study: studyId, StudySite: visibleSiteId);

        store.Paths[IntelligenceWorld.Study.Unversioned()] = new ScopePath(Study: studyId);
        store.Paths[IntelligenceWorld.Site.Unversioned()] = siteScopePath;
        store.Paths[IntelligenceWorld.HiddenSite.Unversioned()] = new ScopePath(Study: studyId, StudySite: hiddenSiteId);
        store.Paths[IntelligenceWorld.Participant.Unversioned()] = siteScopePath;
        store.Paths[NodeRef.For(new EnrollmentId(Guid.Parse("01920000-0000-7000-8000-000000000201")))] = siteScopePath;
        store.Paths[IntelligenceWorld.Potassium.Unversioned()] = siteScopePath;
        store.BlindedEvidence[IntelligenceWorld.Potassium.Unversioned()] = new EvidenceNodeClassification(siteScopePath, IsBlinded: true);

        var admin = Actor.Person("admin@cadence.test");
        var mcpAgent = Actor.AutomationAgent(IntelligenceMcp.AgentName);

        // Requester holds site-scoped read/capture access AND enrollment.unblind at their site.
        store.Grants.Add(Grant.Issue(
            GrantId.New(), IntelligenceWorld.Tenant, IntelligenceWorld.Requester, SimulationCapabilities.Run.Token, null,
            AuthorityScope.StudySite(visibleSiteId), IntelligenceWorld.Now.AddDays(-1), null, false, null, admin, IntelligenceWorld.Now.AddDays(-1)).Value!);
        var requesterUnblindGrant = Grant.Issue(
            GrantId.New(), IntelligenceWorld.Tenant, IntelligenceWorld.Requester, "enrollment.unblind", null,
            AuthorityScope.StudySite(visibleSiteId), IntelligenceWorld.Now.AddDays(-1), null, false, null, admin, IntelligenceWorld.Now.AddDays(-1)).Value!;
        store.Grants.Add(requesterUnblindGrant);

        await using var app = await StartAsync(configure: services =>
        {
            services.RemoveAll<INodeVisibility>();
            services.AddSingleton<IAuthorityStore>(store);
            services.AddSingleton<INodeVisibility, GrantNodeVisibility>();
        });
        var client = app.GetTestClient();

        // 1. Unseeded tenant (agent:mcp holds no grants): fails closed on all nodes.
        var unseededSite = await RpcAsync(client, "tools/call", new { name = KernelToolNames.GetNode, arguments = new { node = IntelligenceWorld.Site.ToString() } });
        unseededSite.GetProperty("isError").GetBoolean().Should().BeTrue();
        unseededSite.GetProperty("structuredContent").GetProperty("error").GetProperty("code").GetString().Should().Be(ToolErrors.NotFoundOrNotVisible);

        // 2. Default seeded agent:mcp grant (tenant-wide simulation.run WITHOUT enrollment.unblind):
        //    - Caller's visible site is readable.
        //    - Out-of-scope HiddenSite remains masked.
        //    - Blinded Potassium observation remains masked even though requester holds enrollment.unblind!
        store.Grants.Add(Grant.Issue(
            GrantId.New(), IntelligenceWorld.Tenant, mcpAgent, SimulationCapabilities.Run.Token, null,
            AuthorityScope.Tenant(), IntelligenceWorld.Now.AddDays(-1), null, false, null, admin, IntelligenceWorld.Now.AddDays(-1)).Value!);

        var visibleSite = await RpcAsync(client, "tools/call", new { name = KernelToolNames.GetNode, arguments = new { node = IntelligenceWorld.Site.ToString() } });
        visibleSite.GetProperty("isError").GetBoolean().Should().BeFalse();
        visibleSite.GetProperty("structuredContent").GetProperty("data").GetProperty("title").GetString().Should().Be("Site 101");

        var hiddenSite = await RpcAsync(client, "tools/call", new { name = KernelToolNames.GetNode, arguments = new { node = IntelligenceWorld.HiddenSite.ToString() } });
        hiddenSite.GetProperty("isError").GetBoolean().Should().BeTrue();
        hiddenSite.GetProperty("structuredContent").GetProperty("error").GetProperty("code").GetString().Should().Be(ToolErrors.NotFoundOrNotVisible);

        var blindedBeforeAgentGrant = await RpcAsync(client, "tools/call", new { name = KernelToolNames.GetNode, arguments = new { node = IntelligenceWorld.Potassium.ToString() } });
        blindedBeforeAgentGrant.GetProperty("isError").GetBoolean().Should().BeTrue();
        blindedBeforeAgentGrant.GetProperty("structuredContent").GetProperty("error").GetProperty("code").GetString().Should().Be(ToolErrors.NotFoundOrNotVisible);

        // 3. Administrator explicitly grants enrollment.unblind to agent:mcp:
        //    - Unblinded requester can now read Potassium.
        //    - Removing requester's enrollment.unblind still masks Potassium (K-AI-6 intersection).
        store.Grants.Add(Grant.Issue(
            GrantId.New(), IntelligenceWorld.Tenant, mcpAgent, "enrollment.unblind", null,
            AuthorityScope.Tenant(), IntelligenceWorld.Now.AddDays(-1), null, false, null, admin, IntelligenceWorld.Now.AddDays(-1)).Value!);

        var unblindedPotassium = await RpcAsync(client, "tools/call", new { name = KernelToolNames.GetNode, arguments = new { node = IntelligenceWorld.Potassium.ToString() } });
        unblindedPotassium.GetProperty("isError").GetBoolean().Should().BeFalse();

        store.Grants.Remove(requesterUnblindGrant);
        var blindedRequester = await RpcAsync(client, "tools/call", new { name = KernelToolNames.GetNode, arguments = new { node = IntelligenceWorld.Potassium.ToString() } });
        blindedRequester.GetProperty("isError").GetBoolean().Should().BeTrue();
        blindedRequester.GetProperty("structuredContent").GetProperty("error").GetProperty("code").GetString().Should().Be(ToolErrors.NotFoundOrNotVisible);
    }

    [Fact]
    public async Task AuditorAndExpiredTenantPost_SucceedOnMcpAndIntentRoutes_UnderUseCadenceSecurity_WhileMutatingRoutesRejectWith403()
    {
        var ct = TestContext.Current.CancellationToken;
        var builder = WebApplication.CreateSlimBuilder();
        builder.Environment.EnvironmentName = Microsoft.Extensions.Hosting.Environments.Development;
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddCadenceSecurity(opt =>
        {
            opt.GatewaySecret = TestSecurityContext.GatewaySecret;
            opt.AuditLogSecretKey = TestSecurityContext.GatewaySecret; // pragma: allowlist secret
        });
        world.Register(builder.Services);
        builder.Services.AddIntelligenceMcp();

        await using var app = builder.Build();
        app.UseCadenceSecurity();
        app.MapIntentEndpoints();
        app.MapIntelligenceMcp();

        // Probe mutating endpoints (including non-POST methods even if AllowReadOnlyPost were mistakenly attached)
        var probeGroup = app.MapGroup("/api/v1/ai/probe")
            .RequireSignedInCaller("Test probe verifying auditor and expired-tenant write guards continue blocking mutations.");
        probeGroup.MapPost("/mutate", () => Results.NoContent());
        probeGroup.MapPut("/mutate", () => Results.NoContent()).AllowReadOnlyPost();
        probeGroup.MapPatch("/mutate", () => Results.NoContent()).AllowReadOnlyPost();
        probeGroup.MapDelete("/mutate", () => Results.NoContent()).AllowReadOnlyPost();

        await app.StartAsync(ct);

        var tightScoping = new TenantScopingCaps("Phase II", 12, ["US"], 1, 25, 1);

        // 1. Signed-in Auditor persona: read-only POST on /api/v1/ai/mcp and /api/v1/ai/intent/route succeeds (200 OK),
        //    while mutating POST/PUT/PATCH/DELETE routes return 403 FORBIDDEN_AUDITOR_READ_ONLY.
        var auditorIdentity = TestSecurityContext.Identity(IntelligenceWorld.Requester.Id, "Auditor") with
        {
            TenantId = "acme",
        };
        using var auditorClient = CreateSignedTestClient(app, auditorIdentity);

        var auditorList = await RpcAsync(auditorClient, "tools/list", new { });
        auditorList.GetProperty("tools").GetArrayLength().Should().BeGreaterThan(0);

        var auditorCall = await RpcAsync(auditorClient, "tools/call", new { name = KernelToolNames.GetNode, arguments = new { node = IntelligenceWorld.Site.ToString() } });
        auditorCall.GetProperty("isError").GetBoolean().Should().BeFalse();

        using var auditorIntent = await auditorClient.PostAsJsonAsync("/api/v1/ai/intent/route", new { query = "audit trail" }, ct);
        auditorIntent.StatusCode.Should().Be(HttpStatusCode.OK);

        foreach (var method in new[] { HttpMethod.Post, HttpMethod.Put, HttpMethod.Patch, HttpMethod.Delete })
        {
            using var req = new HttpRequestMessage(method, "/api/v1/ai/probe/mutate")
            {
                Content = new StringContent("{}", Encoding.UTF8, "application/json"),
            };
            using var res = await auditorClient.SendAsync(req, ct);
            res.StatusCode.Should().Be(HttpStatusCode.Forbidden, $"auditor {method} must stay blocked");
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
            doc.RootElement.GetProperty("code").GetString().Should().Be("FORBIDDEN_AUDITOR_READ_ONLY");
        }

        // 2. Expired-subscription workspace (TenantReadOnly = true, plus restrictive TenantScoping):
        //    read-only POST on /api/v1/ai/mcp and /api/v1/ai/intent/route succeeds (200 OK),
        //    while mutating POST/PUT/PATCH/DELETE routes return 403 K.Subscription.Expired.
        var expiredIdentity = TestSecurityContext.Identity(IntelligenceWorld.Requester.Id, "Coordinator") with
        {
            TenantId = "acme",
            TenantReadOnly = true,
            TenantScoping = tightScoping,
        };
        using var expiredClient = CreateSignedTestClient(app, expiredIdentity);

        var expiredCall = await RpcAsync(expiredClient, "tools/call", new { name = KernelToolNames.GetNode, arguments = new { node = IntelligenceWorld.Site.ToString(), country = "JP" } });
        expiredCall.GetProperty("isError").GetBoolean().Should().BeFalse();

        using var expiredIntent = await expiredClient.PostAsJsonAsync("/api/v1/ai/intent/route", new { query = "subjects", country = "JP" }, ct);
        expiredIntent.StatusCode.Should().Be(HttpStatusCode.OK);

        foreach (var method in new[] { HttpMethod.Post, HttpMethod.Put, HttpMethod.Patch, HttpMethod.Delete })
        {
            using var req = new HttpRequestMessage(method, "/api/v1/ai/probe/mutate")
            {
                Content = new StringContent("{}", Encoding.UTF8, "application/json"),
            };
            using var res = await expiredClient.SendAsync(req, ct);
            res.StatusCode.Should().Be(HttpStatusCode.Forbidden, $"expired tenant {method} must stay blocked");
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
            doc.RootElement.GetProperty("code").GetString().Should().Be(ExpiredSubscriptionWriteGuardMiddleware.SubscriptionExpiredCode);
        }
    }

    [Fact]
    public async Task KillSwitch_RefusesDisabledAllTasksOrMcpScope_AndAllowsOtherDisabledTaskScope()
    {
        var ledger = new FakeMcpLedger();
        await using var app = await StartAsync(configure: services => services.AddSingleton<IAgentLedger>(ledger));
        var client = app.GetTestClient();

        // 1. Disabling an unrelated task leaves MCP active.
        ledger.SetControl("data_review.query_draft", enabled: false);
        var active = await RpcAsync(client, "tools/call", new { name = KernelToolNames.GetNode, arguments = new { node = IntelligenceWorld.Site.ToString() } });
        active.GetProperty("isError").GetBoolean().Should().BeFalse();

        // 2. Disabling the 'mcp' scope refuses MCP tool calls with M.Intelligence.Agent.Disabled.
        ledger.SetControl(IntelligenceMcp.AgentName, enabled: false);
        var mcpDisabled = await RpcAsync(client, "tools/call", new { name = KernelToolNames.GetNode, arguments = new { node = IntelligenceWorld.Site.ToString() } });
        mcpDisabled.GetProperty("isError").GetBoolean().Should().BeTrue();
        mcpDisabled.GetProperty("structuredContent").GetProperty("error").GetProperty("code").GetString()
            .Should().Be(IntelligenceErrors.AgentDisabled.Code);

        // 3. Re-enabling 'mcp' but disabling global '*' refuses MCP tool calls with M.Intelligence.Agent.Disabled.
        ledger.SetControl(IntelligenceMcp.AgentName, enabled: true);
        ledger.SetControl(AgentControl.AllTasks, enabled: false);
        var globalDisabled = await RpcAsync(client, "tools/call", new { name = KernelToolNames.GetNode, arguments = new { node = IntelligenceWorld.Site.ToString() } });
        globalDisabled.GetProperty("isError").GetBoolean().Should().BeTrue();
        globalDisabled.GetProperty("structuredContent").GetProperty("error").GetProperty("code").GetString()
            .Should().Be(IntelligenceErrors.AgentDisabled.Code);
    }

    [Fact]
    public async Task CallTool_EmitsStructuredSessionLogs_WithoutClinicalPayloadsOrArguments()
    {
        using var logSink = new CapturingLoggerProvider();
        await using var app = await StartAsync(configureLogging: logging => logging.AddProvider(logSink));
        var client = app.GetTestClient();

        const string sensitiveSearchText = "potassium 6.2 mmol/L participant 017-004";
        var okResult = await RpcAsync(client, "tools/call", new { name = KernelToolNames.SearchKernel, arguments = new { text = sensitiveSearchText } });
        okResult.GetProperty("isError").GetBoolean().Should().BeFalse();

        var refusedResult = await RpcAsync(client, "tools/call", new { name = KernelToolNames.Simulate, arguments = new { candidate = "protocol_version:01920000-0000-7000-8000-000000000401" } });
        refusedResult.GetProperty("isError").GetBoolean().Should().BeTrue();

        var sessionLogs = logSink.Entries
            .Where(e => e.Category == typeof(AgentToolSession).FullName)
            .ToList();
        sessionLogs.Should().HaveCount(2);

        var successLog = sessionLogs.Single(e => e.EventId.Id == 6321);
        successLog.Properties.Should().Contain(new KeyValuePair<string, object?>("Tool", KernelToolNames.SearchKernel));
        successLog.Properties.Should().Contain(new KeyValuePair<string, object?>("AgentId", "agent:mcp"));
        successLog.Properties.Should().Contain(new KeyValuePair<string, object?>("RequesterId", IntelligenceWorld.Requester.Id));

        var failedLog = sessionLogs.Single(e => e.EventId.Id == 6322);
        failedLog.Properties.Should().Contain(new KeyValuePair<string, object?>("Tool", KernelToolNames.Simulate));
        failedLog.Properties.Should().Contain(new KeyValuePair<string, object?>("ErrorCode", ToolErrors.NotAllowed));

        foreach (var entry in sessionLogs)
        {
            entry.Message.Should().NotContain("6.2")
                .And.NotContain("017-004")
                .And.NotContain("Site 101")
                .And.NotContain("01920000-0000-7000-8000-000000000401");
        }
    }

    private async Task<WebApplication> StartAsync(
        string tenant = "acme",
        bool authenticated = true,
        Action<IServiceCollection>? configure = null,
        Action<ILoggingBuilder>? configureLogging = null)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        configureLogging?.Invoke(builder.Logging);
        builder.Services.AddSingleton(new TestCaller(authenticated, tenant));
        builder.Services.AddAuthentication(TestCallerHandler.Name).AddScheme<AuthenticationSchemeOptions, TestCallerHandler>(TestCallerHandler.Name, null);
        builder.Services.AddAuthorization(o => o.AddPolicy(CadencePolicies.SignedInCaller, p => p.RequireAuthenticatedUser()));
        world.Register(builder.Services, configure);
        builder.Services.AddIntelligenceMcp();
        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapIntelligenceMcp();
        await app.StartAsync(TestContext.Current.CancellationToken);
        return app;
    }

    private static HttpClient CreateSignedTestClient(WebApplication app, GatewayIdentity identity)
    {
        var testServer = app.GetTestServer();
        var handler = new TestSecurityContext.GatewaySigningHandler(identity)
        {
            InnerHandler = testServer.CreateHandler(),
        };
        return new HttpClient(handler, disposeHandler: true)
        {
            BaseAddress = testServer.BaseAddress,
        };
    }

    private static async Task<JsonElement> RpcAsync(HttpClient client, string method, object parameters)
    {
        using var response = await PostAsync(client, method, parameters);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var json = response.Content.Headers.ContentType?.MediaType == "text/event-stream"
            ? body.Split('\n').Last(l => l.StartsWith("data:", StringComparison.Ordinal))["data:".Length..]
            : body;
        var message = JsonDocument.Parse(json).RootElement;
        message.TryGetProperty("error", out var error).Should().BeFalse(error.ToString());
        return message.GetProperty("result").Clone();
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string method, object parameters)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, IntelligenceMcp.Route)
        {
            Content = new StringContent(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 1, method, @params = parameters }), Encoding.UTF8, "application/json"),
        };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        request.Headers.Add("MCP-Protocol-Version", "2025-06-18");
        return client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private sealed record TestCaller(bool Authenticated, string Tenant);

    private sealed class TestCallerHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder, TestCaller caller)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string Name = "test-caller";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!caller.Authenticated)
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            var identity = new ClaimsIdentity(
                [new Claim(CadenceClaimTypes.Subject, IntelligenceWorld.Requester.Id), new Claim(CadenceClaimTypes.TenantId, caller.Tenant)], Name);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Name)));
        }
    }

    private sealed class InMemoryMcpAuthorityStore : IAuthorityStore
    {
        public List<Grant> Grants { get; } = [];

        public Dictionary<NodeRef, ScopePath> Paths { get; } = [];

        public Dictionary<NodeRef, EvidenceNodeClassification> BlindedEvidence { get; } = [];

        public Task<IReadOnlyList<Grant>> GrantsHeldAsync(TenantId tenant, Actor actor, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Grant>>([.. Grants.Where(g => g.Grantee == actor)]);

        public Task<Grant?> FindGrantAsync(TenantId tenant, GrantId grant, CancellationToken cancellationToken) =>
            Task.FromResult(Grants.SingleOrDefault(g => g.Id == grant));

        public Task<IReadOnlyList<Role>> RolesAsync(TenantId tenant, IReadOnlyCollection<RoleId> roles, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Role>>([]);

        public Task<ScopePath> PathOfAsync(TenantId tenant, NodeRef resource, CancellationToken cancellationToken) =>
            Task.FromResult(Paths.GetValueOrDefault(resource.Unversioned(), ScopePath.TenantWide));

        public Task<IReadOnlyList<ScopePath>> StudySitePathsAsync(TenantId tenant, NodeRef node, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ScopePath>>([]);

        public Task<IReadOnlyList<Qualification>> QualificationsHeldAsync(TenantId tenant, Actor actor, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Qualification>>([]);

        public Task<IReadOnlyList<QualificationRequirement>> QualificationRequirementsAsync(TenantId tenant, string capability, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<QualificationRequirement>>([]);

        public Task<IReadOnlyDictionary<NodeRef, EvidenceNodeClassification>> InspectEvidenceNodesAsync(
            TenantId tenant,
            IReadOnlyCollection<NodeRef> nodes,
            CancellationToken cancellationToken)
        {
            var result = new Dictionary<NodeRef, EvidenceNodeClassification>();
            foreach (var node in nodes)
            {
                if (BlindedEvidence.TryGetValue(node.Unversioned(), out var classification))
                {
                    result[node.Unversioned()] = classification;
                }
            }

            return Task.FromResult<IReadOnlyDictionary<NodeRef, EvidenceNodeClassification>>(result);
        }
    }

    private sealed class FakeMcpLedger : IAgentLedger
    {
        private readonly Dictionary<string, AgentControl> controls = new(StringComparer.Ordinal);

        public void SetControl(string scope, bool enabled, long? monthlyLimit = null)
        {
            var control = AgentControl.For(IntelligenceWorld.Tenant, scope);
            control.Set(enabled, monthlyLimit);
            controls[scope] = control;
        }

        public Task<IReadOnlyList<AgentControl>> ControlsAsync(TenantId tenant, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<AgentControl>>(tenant == IntelligenceWorld.Tenant ? [.. controls.Values] : []);

        public Task<long> TokensUsedAsync(TenantId tenant, string? taskKey, DateTimeOffset since, CancellationToken cancellationToken) =>
            Task.FromResult(0L);

        public Task<IReadOnlyList<AgentRun>> RunsAsync(TenantId tenant, string requestedBy, int limit, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<AgentRun>>([]);

        public Task<AgentRun?> FindRunAsync(TenantId tenant, Guid runId, CancellationToken cancellationToken) =>
            Task.FromResult<AgentRun?>(null);

        public Task<IReadOnlyList<TaskQualification>> QualificationsAsync(TenantId tenant, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<TaskQualification>>([]);
    }

    private sealed record CapturedLogEntry(string Category, EventId EventId, string Message, IReadOnlyDictionary<string, object?> Properties);

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public ConcurrentQueue<CapturedLogEntry> Entries { get; } = new();

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(categoryName, Entries);

        public void Dispose()
        {
        }

        private sealed class CapturingLogger(string category, ConcurrentQueue<CapturedLogEntry> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                var props = state is IEnumerable<KeyValuePair<string, object?>> kvps
                    ? kvps.ToDictionary(k => k.Key, k => k.Value, StringComparer.Ordinal)
                    : new Dictionary<string, object?>();
                entries.Enqueue(new CapturedLogEntry(category, eventId, formatter(state, exception), props));
            }
        }
    }
}
