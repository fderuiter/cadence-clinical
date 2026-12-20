using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Api;
using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Explanations;
using Cadence.Kernel.Modules;
using Cadence.Kernel.References;
using Cadence.Kernel.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;
using Cadence.Testing.Time;

using FluentAssertions;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.UnitTests.Kernel.Api;

/// <summary>
/// Unit tests for <c>CORE-FEAT-728</c> Kernel trust HTTP contract normalization:
/// optional <c>include_inactive</c> query parameter, versioned and unversioned <see cref="NodeRef"/> compatibility on
/// <c>/delegate</c>, <c>/revoke</c>, and <c>/retire</c>, version conflict enforcement, and fail-closed zero disclosure.
/// </summary>
[Trait("Category", "Unit")]
public sealed class KernelTrustEndpointsTests
{
    private static readonly TenantId Tenant = TenantId.FromGuid(Guid.Parse("11111111-1111-1111-1111-111111111111"));
    private static readonly GrantId ActiveGrantId = GrantId.FromGuid(Guid.Parse("22222222-2222-2222-2222-222222222222"));
    private static readonly GrantId InactiveGrantId = GrantId.FromGuid(Guid.Parse("33333333-3333-3333-3333-333333333333"));
    private static readonly QualificationId ActiveQualId = QualificationId.FromGuid(Guid.Parse("44444444-4444-4444-4444-444444444444"));
    private static readonly QualificationId InactiveQualId = QualificationId.FromGuid(Guid.Parse("55555555-5555-5555-5555-555555555555"));
    private static readonly QualificationRequirementId ActiveReqId = QualificationRequirementId.FromGuid(Guid.Parse("66666666-6666-6666-6666-666666666666"));
    private static readonly QualificationRequirementId InactiveReqId = QualificationRequirementId.FromGuid(Guid.Parse("77777777-7777-7777-7777-777777777777"));
    private static readonly ArtifactVersionId EvidenceId = ArtifactVersionId.FromGuid(Guid.Parse("88888888-8888-8888-8888-888888888888"));
    private static readonly Actor Pi = Actor.Person("pi@site.test");
    private static readonly Actor Stranger = Actor.Person("stranger@other.test");

    [Fact(DisplayName = "TryParseTrustIds_AcceptsUnversionedVersionedAndRawGuid_AndRejectsInvalidRefs")]
    public void TryParseTrustIdsAcceptsUnversionedVersionedAndRawGuidAndRejectsInvalidRefs()
    {
        var grantUnversioned = NodeRef.For(ActiveGrantId).ToString();
        var grantVersioned = NodeRef.For(ActiveGrantId, 3).ToString();
        KernelTrustEndpoints.TryParseGrantId(grantUnversioned, out var parsedGrant1, out var v1).Should().BeTrue();
        parsedGrant1.Should().Be(ActiveGrantId);
        v1.Should().BeNull();

        KernelTrustEndpoints.TryParseGrantId(grantVersioned, out var parsedGrant2, out var v2).Should().BeTrue();
        parsedGrant2.Should().Be(ActiveGrantId);
        v2.Should().Be(3);

        KernelTrustEndpoints.TryParseGrantId(ActiveGrantId.Value.ToString("D"), out var parsedGrant3, out var v3).Should().BeTrue();
        parsedGrant3.Should().Be(ActiveGrantId);
        v3.Should().BeNull();

        KernelTrustEndpoints.TryParseGrantId($"{grantUnversioned}@0", out _, out _).Should().BeFalse();
        KernelTrustEndpoints.TryParseGrantId(NodeRef.For(ActiveQualId, 1).ToString(), out _, out _).Should().BeFalse();

        var qualVersioned = NodeRef.For(ActiveQualId, 2).ToString();
        KernelTrustEndpoints.TryParseQualificationId(qualVersioned, out var parsedQual, out var qv).Should().BeTrue();
        parsedQual.Should().Be(ActiveQualId);
        qv.Should().Be(2);

        var reqVersioned = NodeRef.For(ActiveReqId, 4).ToString();
        KernelTrustEndpoints.TryParseRequirementId(reqVersioned, out var parsedReq, out var rv).Should().BeTrue();
        parsedReq.Should().Be(ActiveReqId);
        rv.Should().Be(4);
    }

    [Fact(DisplayName = "ListTrustEndpoints_OmittedIncludeInactive_Returns200ActiveOnly_AndHonorsExplicitTrue")]
    public async Task ListTrustEndpointsOmittedIncludeInactiveReturns200ActiveOnlyAndHonorsExplicitTrue()
    {
        var ct = TestContext.Current.CancellationToken;
        var harness = new TrustEndpointHarness(Pi);
        await using var app = await harness.BuildAsync(ct);
        using var client = app.GetTestClient();

        // 1. GET /grants without include_inactive -> 200 OK, active only.
        using (var res = await client.GetAsync("/api/v1/kernel/grants", ct))
        {
            res.StatusCode.Should().Be(HttpStatusCode.OK);
            var body = await res.Content.ReadFromJsonAsync<List<JsonElement>>(ct);
            body.Should().ContainSingle();
            body![0].GetProperty("ref").GetString().Should().Be(NodeRef.For(ActiveGrantId, 1).ToString());
        }

        // 2. GET /grants?include_inactive=true -> 200 OK, both active and inactive.
        using (var res = await client.GetAsync("/api/v1/kernel/grants?include_inactive=true", ct))
        {
            res.StatusCode.Should().Be(HttpStatusCode.OK);
            var body = await res.Content.ReadFromJsonAsync<List<JsonElement>>(ct);
            body.Should().HaveCount(2);
        }

        // 3. GET /qualifications without include_inactive -> 200 OK, active only.
        using (var res = await client.GetAsync("/api/v1/kernel/qualifications", ct))
        {
            res.StatusCode.Should().Be(HttpStatusCode.OK);
            var body = await res.Content.ReadFromJsonAsync<List<JsonElement>>(ct);
            body.Should().ContainSingle();
            body![0].GetProperty("ref").GetString().Should().Be(NodeRef.For(ActiveQualId, 2).ToString());
        }

        // 4. GET /qualification-requirements without include_inactive -> 200 OK, active only.
        using (var res = await client.GetAsync("/api/v1/kernel/qualification-requirements", ct))
        {
            res.StatusCode.Should().Be(HttpStatusCode.OK);
            var body = await res.Content.ReadFromJsonAsync<List<JsonElement>>(ct);
            body.Should().ContainSingle();
            body![0].GetProperty("ref").GetString().Should().Be(NodeRef.For(ActiveReqId, 3).ToString());
        }
    }

    [Fact(DisplayName = "TrustMutations_AcceptVersionedAndUnversionedNodeRefs_AndRejectVersionMismatchWith409")]
    public async Task TrustMutationsAcceptVersionedAndUnversionedNodeRefsAndRejectVersionMismatchWith409()
    {
        var ct = TestContext.Current.CancellationToken;
        var harness = new TrustEndpointHarness(Pi);
        await using var app = await harness.BuildAsync(ct);
        using var client = app.GetTestClient();

        // Versioned grant ref @1 -> 201 Created on /delegate; ExpectedVersion=1 forwarded without scanning ListGrantsAsync.
        var versionedGrantRef = Uri.EscapeDataString(NodeRef.For(ActiveGrantId, 1).ToString());
        using (var res = await client.SendAsync(PostJson($"/api/v1/kernel/grants/{versionedGrantRef}/delegate", "idem-del-1", new
        {
            grantee_id = "crc@site.test",
            capability = "collection.record",
            scope_level = "Tenant",
        }), ct))
        {
            res.StatusCode.Should().Be(HttpStatusCode.Created);
        }

        harness.LastCommand.Should().BeOfType<DelegateGrant>()
            .Which.ExpectedVersion.Should().Be(1);

        // Unversioned grant ref -> 200 OK on /revoke with ExpectedVersion=null.
        var unversionedGrantRef = Uri.EscapeDataString(NodeRef.For(ActiveGrantId).ToString());
        using (var res = await client.SendAsync(PostJson($"/api/v1/kernel/grants/{unversionedGrantRef}/revoke", "idem-rev-1", new { }), ct))
        {
            res.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        harness.LastCommand.Should().BeOfType<RevokeGrant>()
            .Which.ExpectedVersion.Should().BeNull();

        // Stale grant version @99 -> 409 ConcurrencyConflict (not 400 Bad Request) with zero List*Async scan.
        int listCallsBeforeStale = harness.ListCallCount;
        var staleGrantRef = Uri.EscapeDataString(NodeRef.For(ActiveGrantId, 99).ToString());
        using (var res = await client.SendAsync(PostJson($"/api/v1/kernel/grants/{staleGrantRef}/delegate", "idem-del-stale", new
        {
            grantee_id = "crc@site.test",
            capability = "collection.record",
            scope_level = "Tenant",
        }), ct))
        {
            res.StatusCode.Should().Be(HttpStatusCode.Conflict);
            (await res.Content.ReadAsStringAsync(ct)).Should().Contain(KernelErrors.ConcurrencyConflict.Code);
        }

        harness.LastCommand.Should().BeOfType<DelegateGrant>()
            .Which.ExpectedVersion.Should().Be(99);

        // Versioned qualification ref @2 -> 200 OK; stale @9 -> 409.
        var qualRef = Uri.EscapeDataString(NodeRef.For(ActiveQualId, 2).ToString());
        using (var res = await client.SendAsync(PostJson($"/api/v1/kernel/qualifications/{qualRef}/revoke", "idem-q-1", new { }), ct))
        {
            res.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        harness.LastCommand.Should().BeOfType<RevokeQualification>()
            .Which.ExpectedVersion.Should().Be(2);

        var staleQualRef = Uri.EscapeDataString(NodeRef.For(ActiveQualId, 9).ToString());
        using (var res = await client.SendAsync(PostJson($"/api/v1/kernel/qualifications/{staleQualRef}/revoke", "idem-q-stale", new { }), ct))
        {
            res.StatusCode.Should().Be(HttpStatusCode.Conflict);
        }

        harness.LastCommand.Should().BeOfType<RevokeQualification>()
            .Which.ExpectedVersion.Should().Be(9);

        // Versioned requirement ref @3 -> 200 OK; stale @7 -> 409.
        var reqRef = Uri.EscapeDataString(NodeRef.For(ActiveReqId, 3).ToString());
        using (var res = await client.SendAsync(PostJson($"/api/v1/kernel/qualification-requirements/{reqRef}/retire", "idem-r-1", new { }), ct))
        {
            res.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        harness.LastCommand.Should().BeOfType<RetireQualificationRequirement>()
            .Which.ExpectedVersion.Should().Be(3);

        var staleReqRef = Uri.EscapeDataString(NodeRef.For(ActiveReqId, 7).ToString());
        using (var res = await client.SendAsync(PostJson($"/api/v1/kernel/qualification-requirements/{staleReqRef}/retire", "idem-r-stale", new { }), ct))
        {
            res.StatusCode.Should().Be(HttpStatusCode.Conflict);
        }

        harness.LastCommand.Should().BeOfType<RetireQualificationRequirement>()
            .Which.ExpectedVersion.Should().Be(7);

        // Version validation happens atomically in the command handler, never via full-tenant List*Async scans.
        harness.ListCallCount.Should().Be(listCallsBeforeStale);
    }

    [Fact(DisplayName = "TrustMutations_UnauthorizedOrUnknownGrantWithVersion_FailsClosedWith403ZeroDisclosure")]
    public async Task TrustMutationsUnauthorizedOrUnknownGrantWithVersionFailsClosedWith403ZeroDisclosure()
    {
        var ct = TestContext.Current.CancellationToken;
        var harness = new TrustEndpointHarness(Stranger, allowOperations: false);
        await using var app = await harness.BuildAsync(ct);
        using var client = app.GetTestClient();

        // Unauthorized caller passing a wrong version (@999) on an existing grant MUST get 403 (NOT 409) so version/existence is never leaked.
        var existingWithWrongVersion = Uri.EscapeDataString(NodeRef.For(ActiveGrantId, 999).ToString());
        using var existingRes = await client.SendAsync(PostJson($"/api/v1/kernel/grants/{existingWithWrongVersion}/delegate", "idem-unauth-1", new
        {
            grantee_id = "crc@site.test",
            capability = "collection.record",
            scope_level = "Tenant",
        }), ct);
        existingRes.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var existingBody = await existingRes.Content.ReadAsStringAsync(ct);
        existingBody.Should().Contain(KernelErrors.AuthorizationDenied.Code);
        existingBody.Should().NotContain(ActiveGrantId.Value.ToString());

        // Unknown grant with version @1 MUST produce the same 403 zero-disclosure outcome.
        var unknownGrantId = GrantId.New();
        var unknownWithVersion = Uri.EscapeDataString(NodeRef.For(unknownGrantId, 1).ToString());
        using var unknownRes = await client.SendAsync(PostJson($"/api/v1/kernel/grants/{unknownWithVersion}/delegate", "idem-unauth-2", new
        {
            grantee_id = "crc@site.test",
            capability = "collection.record",
            scope_level = "Tenant",
        }), ct);
        unknownRes.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var unknownBody = await unknownRes.Content.ReadAsStringAsync(ct);
        unknownBody.Should().Contain(KernelErrors.AuthorizationDenied.Code);
        unknownBody.Should().NotContain(unknownGrantId.Value.ToString());
    }

    [Fact(DisplayName = "TrustMutations_StudySiteScope_ResolvesStudySiteIdAndSiteId_AndFailsClosedOnUnlinkedOrMismatch")]
    public async Task TrustMutationsStudySiteScopeResolvesStudySiteIdAndSiteIdAndFailsClosedOnUnlinkedOrMismatch()
    {
        var ct = TestContext.Current.CancellationToken;
        var studyId = StudyId.New();
        var otherStudyId = StudyId.New();
        var siteId = SiteId.New();
        var studySiteId = StudySiteId.New();
        var unlinkedSiteId = SiteId.New();

        var directory = new StubStudyDirectory(studyId, siteId, studySiteId);
        var harness = new TrustEndpointHarness(Pi, allowOperations: true, studyDirectory: directory);
        await using var app = await harness.BuildAsync(ct);
        using var client = app.GetTestClient();

        // 1. IssueGrant with canonical StudySite + direct StudySiteId -> resolves to StudySite(studySiteId).
        using (var res = await client.SendAsync(PostJson("/api/v1/kernel/grants", "idem-ss-1", new
        {
            grantee_id = "crc@site.test",
            capability = "collection.record",
            scope_level = "StudySite",
            scope_target_id = studySiteId.Value,
            study_id = studyId.Value,
        }), ct))
        {
            res.StatusCode.Should().Be(HttpStatusCode.Created);
        }

        harness.LastCommand.Should().BeOfType<IssueGrant>()
            .Which.Scope.Should().Be(AuthorityScope.StudySite(studySiteId));

        // 2. DelegateGrant with canonical StudySite + (study_id, site_id) where site_id != study_site_id -> resolves SiteId -> StudySiteId.
        var grantRef = Uri.EscapeDataString(NodeRef.For(ActiveGrantId).ToString());
        using (var res = await client.SendAsync(PostJson($"/api/v1/kernel/grants/{grantRef}/delegate", "idem-ss-2", new
        {
            grantee_id = "crc@site.test",
            capability = "collection.record",
            scope_level = "StudySite",
            scope_target_id = siteId.Value,
            study_id = studyId.Value,
            site_id = siteId.Value,
        }), ct))
        {
            res.StatusCode.Should().Be(HttpStatusCode.Created);
        }

        harness.LastCommand.Should().BeOfType<DelegateGrant>()
            .Which.Scope.Should().Be(AuthorityScope.StudySite(studySiteId));

        // 3. Mismatched study_id -> fails closed with AuthorityErrors.ScopeUnknown and dispatches zero commands.
        int commandsBeforeFailure = harness.CommandCount;
        using (var res = await client.SendAsync(PostJson($"/api/v1/kernel/grants/{grantRef}/delegate", "idem-ss-3", new
        {
            grantee_id = "crc@site.test",
            capability = "collection.record",
            scope_level = "StudySite",
            scope_target_id = studySiteId.Value,
            study_id = otherStudyId.Value,
        }), ct))
        {
            res.IsSuccessStatusCode.Should().BeFalse();
            (await res.Content.ReadAsStringAsync(ct)).Should().Contain(AuthorityErrors.ScopeUnknown.Code);
        }

        harness.CommandCount.Should().Be(commandsBeforeFailure, "mismatched study_id must fail closed without dispatching any command");

        // 4. Unlinked site_id -> fails closed with AuthorityErrors.ScopeUnknown and never widens to Study or Tenant.
        using (var res = await client.SendAsync(PostJson("/api/v1/kernel/grants", "idem-ss-4", new
        {
            grantee_id = "crc@site.test",
            capability = "collection.record",
            scope_level = "StudySite",
            scope_target_id = unlinkedSiteId.Value,
            study_id = studyId.Value,
            site_id = unlinkedSiteId.Value,
        }), ct))
        {
            res.IsSuccessStatusCode.Should().BeFalse();
            (await res.Content.ReadAsStringAsync(ct)).Should().Contain(AuthorityErrors.ScopeUnknown.Code);
        }

        harness.CommandCount.Should().Be(commandsBeforeFailure, "unlinked site_id must fail closed without widening to Study or Tenant");
    }

    private static HttpRequestMessage PostJson(string path, string idempotencyKey, object body)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = JsonContent.Create(body),
        };
        req.Headers.Add("Idempotency-Key", idempotencyKey);
        return req;
    }

    private sealed class TrustEndpointHarness(Actor actor, bool allowOperations = true, IStudyDirectory? studyDirectory = null)
    {
        private readonly FakeClock _clock = new(new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeSpan.Zero));
        private StubTrustReader? _reader;
        private StubSender? _sender;

        public int ListCallCount => _reader?.ListCallCount ?? 0;

        public int CommandCount => _sender?.CommandCount ?? 0;

        public object? LastCommand => _sender?.LastCommand;

        public async Task<WebApplication> BuildAsync(CancellationToken ct)
        {
            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseTestServer();
            builder.Services.ConfigureHttpJsonOptions(o =>
            {
                o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower;
            });
            builder.Services.AddSingleton<IClock>(_clock);
            builder.Services.AddSingleton<ICurrentActor>(new FixedActor(actor));
            builder.Services.AddSingleton<IKernelTenantResolver>(new FixedTenantResolver(Tenant));
            builder.Services.AddSingleton<IKernelChangeReason>(new FixedChangeReason());
            builder.Services.AddSingleton<INodeVisibility>(new StubVisibility(allowOperations));
            builder.Services.AddSingleton<IAuthorizationProbe>(new StubProbe(allowOperations));
            builder.Services.AddSingleton<IKernelExplanationMasker>(new StubExplanationMasker(allowOperations));
            if (studyDirectory is not null)
            {
                builder.Services.AddSingleton(studyDirectory);
            }

            _reader = new StubTrustReader(_clock.UtcNow);
            _sender = new StubSender(_clock.UtcNow, allowOperations);
            builder.Services.AddSingleton<IKernelTrustReader>(_reader);
            builder.Services.AddSingleton<IKernelCommandSender>(_sender);

            var app = builder.Build();
            app.MapGroup("/api/v1/kernel").MapKernelTrust();
            await app.StartAsync(ct);
            return app;
        }
    }

    private sealed class FixedActor(Actor actor) : ICurrentActor
    {
        public Actor? Actor => actor;
    }

    private sealed class FixedTenantResolver(TenantId tenant) : IKernelTenantResolver
    {
        public ValueTask<KernelTenantResolution> ResolveAsync(ClaimsPrincipal caller, CancellationToken cancellationToken) =>
            ValueTask.FromResult(KernelTenantResolution.Resolved(tenant));
    }

    private sealed class FixedChangeReason : IKernelChangeReason
    {
        public string? Read(HttpContext context) => "Unit test change reason";
    }

    private sealed class StubVisibility(bool allow) : INodeVisibility
    {
        public ValueTask<IReadOnlyDictionary<NodeRef, MaskReason>> MaskAsync(
            TenantId tenant,
            Actor reader,
            IReadOnlyCollection<NodeRef> nodes,
            CancellationToken cancellationToken)
        {
            IReadOnlyDictionary<NodeRef, MaskReason> result = allow
                ? new Dictionary<NodeRef, MaskReason>()
                : nodes.ToDictionary(n => n, _ => MaskReason.NotPermitted);
            return ValueTask.FromResult(result);
        }
    }

    private sealed class StubExplanationMasker(bool allow) : IKernelExplanationMasker
    {
        public ValueTask<IReadOnlyDictionary<NodeRef, MaskReason>> MaskAsync(
            TenantId tenant,
            IReadOnlyCollection<NodeRef> nodes,
            CancellationToken cancellationToken)
        {
            IReadOnlyDictionary<NodeRef, MaskReason> result = allow
                ? new Dictionary<NodeRef, MaskReason>()
                : nodes.ToDictionary(n => n, _ => MaskReason.NotPermitted);
            return ValueTask.FromResult(result);
        }
    }

    private sealed class StubProbe(bool allow) : IAuthorizationProbe
    {
        public ValueTask<AuthorizationDecision> CanIAsync(TenantId tenant, Capability capability, NodeRef resource, CancellationToken cancellationToken) =>
            ValueTask.FromResult(allow
                ? AuthorizationDecision.Permit()
                : AuthorizationDecision.Deny("Access denied.", EvaluatedCondition.Unsatisfied("grant", "Missing grant", resource)));

        public ValueTask<IReadOnlyDictionary<NodeRef, AuthorizationDecision>> CanIManyAsync(
            TenantId tenant,
            Capability capability,
            IReadOnlyCollection<NodeRef> resources,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyDictionary<NodeRef, AuthorizationDecision>>(
                resources.ToDictionary(r => r, r => allow
                    ? AuthorizationDecision.Permit()
                    : AuthorizationDecision.Deny("Access denied.", EvaluatedCondition.Unsatisfied("grant", "Missing grant", r))));

        public ValueTask<AuthorizationDecision> CanIWorkQueueCandidateAsync(
            TenantId tenant,
            Capability capability,
            NodeRef resource,
            CancellationToken cancellationToken) =>
            CanIAsync(tenant, capability, resource, cancellationToken);

        public ValueTask<IReadOnlyList<CommandAvailability>> GetCommandsAsync(
            TenantId tenant,
            NodeRef resource,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<CommandAvailability>>([]);
    }

    private sealed class StubTrustReader(DateTimeOffset now) : IKernelTrustReader
    {
        public int ListCallCount { get; private set; }

        public Task<IReadOnlyList<KernelRoleReadModel>> ListRolesAsync(TenantId tenant, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<KernelRoleReadModel>>([]);

        public Task<KernelRoleReadModel?> FindRoleByCodeAsync(TenantId tenant, string code, CancellationToken cancellationToken = default) =>
            Task.FromResult<KernelRoleReadModel?>(null);

        public Task<IReadOnlyList<KernelGrantReadModel>> ListGrantsAsync(
            TenantId tenant,
            KernelGrantQuery query,
            CancellationToken cancellationToken = default)
        {
            ListCallCount++;
            List<KernelGrantReadModel> all =
            [
                new(ActiveGrantId, 1, null, ActorKind.Person, Pi.Id, "collection.record", null, null, null, ["collection.record"], ScopeLevel.Tenant, null, null, null, null, null, null, null, true, "platform", true, now.AddDays(-1), null, false, []),
                new(InactiveGrantId, 2, null, ActorKind.Person, Pi.Id, "collection.record", null, null, null, ["collection.record"], ScopeLevel.Tenant, null, null, null, null, null, null, null, false, "platform", false, now.AddDays(-10), now.AddDays(-1), true, []),
            ];
            return Task.FromResult<IReadOnlyList<KernelGrantReadModel>>(
                query.IncludeInactive ? all : [.. all.Where(g => g.InEffect)]);
        }

        public Task<IReadOnlyList<KernelQualificationReadModel>> ListQualificationsAsync(
            TenantId tenant,
            KernelQualificationQuery query,
            CancellationToken cancellationToken = default)
        {
            ListCallCount++;
            List<KernelQualificationReadModel> all =
            [
                new(ActiveQualId, 2, ActorKind.Person, Pi.Id, QualificationKind.Training, "gcp", null, null, null, null, null, EvidenceId, "admin", true, now.AddDays(-1), null, false, []),
                new(InactiveQualId, 1, ActorKind.Person, Pi.Id, QualificationKind.Training, "gcp", null, null, null, null, null, EvidenceId, "admin", false, now.AddDays(-10), now.AddDays(-1), true, []),
            ];
            return Task.FromResult<IReadOnlyList<KernelQualificationReadModel>>(
                query.IncludeInactive ? all : [.. all.Where(q => q.InEffect)]);
        }

        public Task<IReadOnlyList<KernelQualificationRequirementReadModel>> ListQualificationRequirementsAsync(
            TenantId tenant,
            KernelQualificationRequirementQuery query,
            CancellationToken cancellationToken = default)
        {
            ListCallCount++;
            List<KernelQualificationRequirementReadModel> all =
            [
                new(ActiveReqId, 3, "collection.record", "gcp", null, null, ScopeLevel.Tenant, null, null, null, null, "admin", true, now.AddDays(-1), null, false, []),
                new(InactiveReqId, 1, "collection.record", "gcp", null, null, ScopeLevel.Tenant, null, null, null, null, "admin", false, now.AddDays(-10), now.AddDays(-1), true, []),
            ];
            return Task.FromResult<IReadOnlyList<KernelQualificationRequirementReadModel>>(
                query.IncludeInactive ? all : [.. all.Where(r => r.InEffect)]);
        }
    }

    private sealed class StubSender(DateTimeOffset now, bool allow) : IKernelCommandSender
    {
        public int CommandCount { get; private set; }

        public object? LastCommand { get; private set; }

        public Task<CommandResult<TResult>> SendAsync<TResult>(
            ICommand<TResult> command,
            CommandMetadata? metadata = null,
            CancellationToken cancellationToken = default)
        {
            CommandCount++;
            LastCommand = command;
            if (!allow)
            {
                var subject = command switch
                {
                    DelegateGrant d => NodeRef.For(d.ParentGrantId),
                    RevokeGrant r => NodeRef.For(r.GrantId),
                    RevokeQualification q => NodeRef.For(q.QualificationId),
                    RetireQualificationRequirement req => NodeRef.For(req.RequirementId),
                    _ => NodeRef.For(command.TenantId),
                };
                var explanation = new Explanation(
                    subject,
                    $"Denied operation on {subject}.",
                    "kernel.authorization",
                    [],
                    [EvaluatedCondition.Unsatisfied("grant", $"Missing authority on {subject}", subject)],
                    []);
                return Task.FromResult<CommandResult<TResult>>(KernelErrors.AuthorizationDenied with { Explanation = explanation });
            }

            bool versionMismatch = command switch
            {
                DelegateGrant d when d.ParentGrantId == ActiveGrantId && d.ExpectedVersion is { } v => v != 1,
                RevokeGrant r when r.GrantId == ActiveGrantId && r.ExpectedVersion is { } v => v != 1,
                RevokeQualification q when q.QualificationId == ActiveQualId && q.ExpectedVersion is { } v => v != 2,
                RetireQualificationRequirement req when req.RequirementId == ActiveReqId && req.ExpectedVersion is { } v => v != 3,
                _ => false,
            };
            if (versionMismatch)
            {
                return Task.FromResult<CommandResult<TResult>>(KernelErrors.ConcurrencyConflict);
            }

            object result = command switch
            {
                IssueGrant i => new GrantState(i.GrantId, i.Grantee, i.Capability, i.RoleId, i.Scope, null, i.WithGrantOption, i.ValidFrom, i.ValidTo, false),
                DelegateGrant d => new GrantState(d.GrantId, d.Grantee, d.Capability, d.RoleId, d.Scope, d.ParentGrantId, d.WithGrantOption, d.ValidFrom, d.ValidTo, false),
                RevokeGrant r => new GrantState(r.GrantId, Pi, "collection.record", null, AuthorityScope.Tenant(), null, false, now.AddDays(-1), r.EffectiveAt, true),
                RevokeQualification q => new QualificationState(q.QualificationId, Pi, QualificationKind.Training, "gcp", null, EvidenceId, now.AddDays(-1), q.EffectiveAt, true),
                RetireQualificationRequirement req => new QualificationRequirementState(req.RequirementId, "collection.record", "gcp", null, AuthorityScope.Tenant(), now.AddDays(-1), req.EffectiveAt, true),
                _ => throw new NotSupportedException(command.GetType().Name),
            };
            return Task.FromResult(CommandResult<TResult>.Success((TResult)result));
        }
    }

    private sealed class StubStudyDirectory(StudyId expectedStudyId, SiteId expectedSiteId, StudySiteId expectedStudySiteId) : IStudyDirectory
    {
        private readonly StudySiteDirectoryEntry _entry = new(
            expectedStudySiteId,
            VersionIndex: 1,
            expectedStudyId,
            expectedSiteId,
            SiteVersionIndex: 1,
            SiteCode: "SITE-01",
            SiteName: "Site 01",
            Country: "US",
            OrganizationId.New(),
            InstitutionVersionIndex: 1,
            InstitutionCode: "INST-01",
            InstitutionName: "Institution 01",
            Status: "Active",
            StudyCode: "STUDY-01");

        public Task<IReadOnlyList<StudyDirectoryEntry>> ListStudiesAsync(TenantId tenant, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<StudyDirectoryEntry>>([]);

        public Task<StudyDirectoryEntry?> FindStudyAsync(TenantId tenant, StudyId studyId, CancellationToken cancellationToken = default) =>
            Task.FromResult<StudyDirectoryEntry?>(null);

        public Task<StudyDirectoryEntry?> FindStudyByCodeAsync(TenantId tenant, string studyCode, CancellationToken cancellationToken = default) =>
            Task.FromResult<StudyDirectoryEntry?>(null);

        public Task<IReadOnlyList<OrganizationDirectoryEntry>> ListOrganizationsAsync(TenantId tenant, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<OrganizationDirectoryEntry>>([]);

        public Task<OrganizationDirectoryEntry?> FindOrganizationAsync(TenantId tenant, OrganizationId organizationId, CancellationToken cancellationToken = default) =>
            Task.FromResult<OrganizationDirectoryEntry?>(null);

        public Task<OrganizationDirectoryEntry?> FindOrganizationByCodeAsync(TenantId tenant, string code, CancellationToken cancellationToken = default) =>
            Task.FromResult<OrganizationDirectoryEntry?>(null);

        public Task<IReadOnlyList<SiteDirectoryEntry>> ListSitesAsync(TenantId tenant, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<SiteDirectoryEntry>>([]);

        public Task<SiteDirectoryEntry?> FindSiteAsync(TenantId tenant, SiteId siteId, CancellationToken cancellationToken = default) =>
            Task.FromResult<SiteDirectoryEntry?>(null);

        public Task<SiteDirectoryEntry?> FindSiteByCodeAsync(TenantId tenant, string siteCode, OrganizationId? institutionId = null, CancellationToken cancellationToken = default) =>
            Task.FromResult<SiteDirectoryEntry?>(null);

        public Task<IReadOnlyList<StudySiteDirectoryEntry>> ListStudySitesAsync(TenantId tenant, StudyId studyId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<StudySiteDirectoryEntry>>(studyId == expectedStudyId ? [_entry] : []);

        public Task<StudySiteDirectoryEntry?> FindStudySiteAsync(TenantId tenant, StudySiteId studySiteId, CancellationToken cancellationToken = default) =>
            Task.FromResult(studySiteId == expectedStudySiteId ? _entry : null);

        public Task<StudySiteDirectoryEntry?> FindStudySiteBySiteAsync(TenantId tenant, StudyId studyId, SiteId siteId, CancellationToken cancellationToken = default) =>
            Task.FromResult(studyId == expectedStudyId && siteId == expectedSiteId ? _entry : null);
    }
}
