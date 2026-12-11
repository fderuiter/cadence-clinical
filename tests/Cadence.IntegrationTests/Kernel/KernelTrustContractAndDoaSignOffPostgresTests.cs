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

using Cadence.Apps.Ctms.Application;
using Cadence.Apps.Ctms.Application.Services;
using Cadence.Apps.Ctms.Domain;
using Cadence.Apps.Ctms.Endpoints;
using Cadence.Apps.Ctms.Infrastructure.Kernel;
using Cadence.Apps.Ctms.Infrastructure.Persistence;
using Cadence.Database;
using Cadence.Database.Concurrency;
using Cadence.Database.Tenancy;
using Cadence.IntegrationTests.Database;
using Cadence.Kernel;
using Cadence.Kernel.Api;
using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Explanations;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Persistence.Execution;
using Cadence.Kernel.Persistence.Trust;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.References;
using Cadence.Kernel.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;
using Cadence.Security.Authentication;
using Cadence.Security.Rbac;
using Cadence.Testing;
using Cadence.Testing.Security;

using FluentAssertions;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Npgsql;

using Xunit;

namespace Cadence.IntegrationTests.Kernel;

/// <summary>
/// Live PostgreSQL 18 integration tests for <c>CORE-FEAT-728</c> (Kernel Trust Contract Normalization &amp; Atlas DoA
/// Sign-Off Resilience):
/// <list type="bullet">
/// <item>Optional <c>include_inactive</c> query parameter defaulting to <c>false</c> on <c>/grants</c>,
/// <c>/qualifications</c>, and <c>/qualification-requirements</c>.</item>
/// <item>Versioned (<c>kind:&lt;uuid&gt;@&lt;version&gt;</c>) and unversioned <see cref="NodeRef"/> round-tripping into
/// <c>/delegate</c>, <c>/revoke</c>, and <c>/retire</c>, plus <c>409 K.Aggregate.ConcurrencyConflict</c> on version mismatch.</item>
/// <item>End-to-end Principal Investigator DoA sign-off (<see cref="DoaMutationService.SignOffDelegationAsync"/> -&gt;
/// <see cref="HttpCtmsKernelTrustClient"/> -&gt; live <c>MapKernelTrust()</c> on PostgreSQL 18) succeeding (<c>200 OK</c>)
/// when the PI holds only <c>grant.delegate</c> (no <c>grant.issue</c>).</item>
/// <item>Structured <c>403</c> ProblemDetails (never <c>500</c>) on genuine denial with zero unauthorized state change.</item>
/// <item>Fail-closed zero disclosure for unknown grants and out-of-scope operations.</item>
/// </list>
/// </summary>
[Trait("Category", "Integration")]
public sealed class KernelTrustContractAndDoaSignOffPostgresTests(KernelPostgresFixture fixture)
    : IClassFixture<KernelPostgresFixture>, IDisposable
{
    private static readonly Actor Platform = Actor.ServiceAccount("platform");
    private static readonly Actor Pi = Actor.Person("pi@doa728.test");
    private static readonly Actor Crc = Actor.Person("crc@doa728.test");
    private static readonly Actor Stranger = Actor.Person("stranger@doa728.test");

    private readonly KernelProtocolScenario _scenario = new(fixture);

    public void Dispose()
    {
        if (fixture.ConnectionString is not null)
        {
            fixture.Authorizer.Inner = null;
            fixture.CurrentActor.Actor = Actor.Person(KernelPostgresFixture.ActorId);
        }
    }

    [Fact(DisplayName = "CoreFeat728_KernelTrustEndpoints_OptionalIncludeInactive_VersionedNodeRefRoundTrip_AndZeroDisclosure")]
    [KernelRule("K-AUTH-3")]
    [KernelRule("K-AUTH-5")]
    public async Task KernelTrustEndpointsOptionalIncludeInactiveVersionedNodeRefRoundTripAndZeroDisclosure()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (tenant, study, studySite, studyCode, siteCode) = await SeedStudyAndSiteAsync(ct);

        var trainingArtifact = await RegisterTrainingArtifactAsync(tenant, study, ct);

        var evaluator = new AuthorityEvaluator(fixture.AuthorityStore, new KernelAuthorityOptions(new HashSet<string>([Platform.Id])));
        var kernelAuth = new KernelAuthorization(
            evaluator,
            fixture.CurrentActor,
            KernelCommandCatalog.Kernel,
            fixture.Clock,
            NullLogger<KernelAuthorization>.Instance,
            fixture.AuthorityStore);
        fixture.Authorizer.Inner = kernelAuth;

        // Seed roles, Platform qualification capabilities, PI grant (grant.delegate + collection.record with grant option, NO grant.issue), qualification, and qualification requirement.
        var qualAdminRole = await AsAsync(
            Platform,
            new DefineRole(
                tenant,
                RoleId.New(),
                "QUAL_ADMIN",
                "Qualification Administrator",
                ["qualification.record", "qualification.revoke", "qualification_requirement.define", "qualification_requirement.retire"],
                Key(),
                "Seed qualification admin role"),
            ct);
        await AsAsync(
            Platform,
            new IssueGrant(tenant, GrantId.New(), Platform, null, qualAdminRole.RoleId, AuthorityScope.Tenant(), fixture.Clock.UtcNow, null, true, Key(), "Grant platform qualification admin"),
            ct);
        _ = await AsAsync(Platform, new DefineRole(tenant, RoleId.New(), "SITE_CRC", "Site Coordinator", ["collection.record"], Key(), "Seed CRC role"), ct);
        var piRole = await AsAsync(Platform, new DefineRole(tenant, RoleId.New(), "SITE_PI", "Principal Investigator", ["collection.record", "grant.delegate"], Key(), "Seed PI role"), ct);
        Tick();
        var piGrant = await AsAsync(
            Platform,
            new IssueGrant(tenant, GrantId.New(), Pi, null, piRole.RoleId, AuthorityScope.StudySite(studySite), fixture.Clock.UtcNow, null, true, Key(), "Appoint PI"),
            ct);
        Tick();

        var qual = await AsAsync(
            Platform,
            new RecordQualification(tenant, QualificationId.New(), Crc, QualificationKind.Training, "gcp", null, trainingArtifact, fixture.Clock.UtcNow, null, Key(), "Record GCP training"),
            ct);
        var req = await AsAsync(
            Platform,
            new DefineQualificationRequirement(tenant, QualificationRequirementId.New(), "collection.record", "gcp", null, AuthorityScope.Study(study), fixture.Clock.UtcNow, null, Key(), "Require GCP"),
            ct);
        Tick();

        await using var kernelApp = await BuildKernelTrustHostAsync(tenant, kernelAuth, ct);
        using var kernelClient = kernelApp.GetTestClient();

        // 1. Omitted include_inactive returns 200 OK on all 3 list endpoints with versioned NodeRefs.
        fixture.CurrentActor.Actor = Pi;
        string piGrantVersionedRef;
        using (var grantsRes = await kernelClient.GetAsync($"/api/v1/kernel/grants?study_code={studyCode}&site_code={siteCode}", ct))
        {
            grantsRes.StatusCode.Should().Be(HttpStatusCode.OK);
            var rows = await grantsRes.Content.ReadFromJsonAsync<List<JsonElement>>(ct);
            rows.Should().ContainSingle(r => r.GetProperty("grant_id").GetGuid() == piGrant.GrantId.Value);
            piGrantVersionedRef = rows![0].GetProperty("ref").GetString()!;
            piGrantVersionedRef.Should().MatchRegex(@"^grant:[0-9a-f-]{36}@\d+$");
        }

        fixture.CurrentActor.Actor = TrustOperators.KnowledgeTrainingOperator;
        string qualVersionedRef;
        using (var qualsRes = await kernelClient.GetAsync("/api/v1/kernel/qualifications", ct))
        {
            qualsRes.StatusCode.Should().Be(HttpStatusCode.OK);
            var rows = await qualsRes.Content.ReadFromJsonAsync<List<JsonElement>>(ct);
            rows.Should().ContainSingle(r => r.GetProperty("qualification_id").GetGuid() == qual.QualificationId.Value);
            qualVersionedRef = rows![0].GetProperty("ref").GetString()!;
            qualVersionedRef.Should().MatchRegex(@"^qualification:[0-9a-f-]{36}@\d+$");
        }

        string reqVersionedRef;
        using (var reqsRes = await kernelClient.GetAsync("/api/v1/kernel/qualification-requirements", ct))
        {
            reqsRes.StatusCode.Should().Be(HttpStatusCode.OK);
            var rows = await reqsRes.Content.ReadFromJsonAsync<List<JsonElement>>(ct);
            rows.Should().ContainSingle(r => r.GetProperty("requirement_id").GetGuid() == req.RequirementId.Value);
            reqVersionedRef = rows![0].GetProperty("ref").GetString()!;
            reqVersionedRef.Should().MatchRegex(@"^qualification_requirement:[0-9a-f-]{36}@\d+$");
        }

        // 2. Stale @version on /delegate returns 409 ConcurrencyConflict for authorized PI.
        fixture.CurrentActor.Actor = Pi;
        var stalePiRef = Uri.EscapeDataString($"{NodeRef.For(piGrant.GrantId)}@99");
        using (var staleRes = await kernelClient.SendAsync(PostJson($"/api/v1/kernel/grants/{stalePiRef}/delegate", Key(), new
        {
            grantee_id = Crc.Id,
            role_code = "SITE_CRC",
            scope_level = "StudySite",
            study_code = studyCode,
            site_code = siteCode,
        }), ct))
        {
            staleRes.StatusCode.Should().Be(HttpStatusCode.Conflict);
            (await staleRes.Content.ReadAsStringAsync(ct)).Should().Contain(KernelErrors.ConcurrencyConflict.Code);
        }

        // 3. Round-trip versioned grant NodeRef into /delegate -> 201 Created, then versioned ref into /revoke -> 200 OK.
        string delegatedVersionedRef;
        using (var delRes = await kernelClient.SendAsync(PostJson($"/api/v1/kernel/grants/{Uri.EscapeDataString(piGrantVersionedRef)}/delegate", Key(), new
        {
            grantee_id = Crc.Id,
            role_code = "SITE_CRC",
            scope_level = "StudySite",
            study_code = studyCode,
            site_code = siteCode,
        }), ct))
        {
            delRes.StatusCode.Should().Be(HttpStatusCode.Created);
            var delegated = await delRes.Content.ReadFromJsonAsync<JsonElement>(ct);
            delegatedVersionedRef = delegated.GetProperty("ref").GetString()!;
            delegatedVersionedRef.Should().MatchRegex(@"^grant:[0-9a-f-]{36}@\d+$");
        }

        Tick();
        using (var revRes = await kernelClient.SendAsync(PostJson($"/api/v1/kernel/grants/{Uri.EscapeDataString(delegatedVersionedRef)}/revoke", Key(), new { }), ct))
        {
            revRes.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        // Round-trip versioned qualification ref into /revoke and versioned requirement ref into /retire.
        fixture.CurrentActor.Actor = Platform;
        Tick();
        using (var revQualRes = await kernelClient.SendAsync(PostJson($"/api/v1/kernel/qualifications/{Uri.EscapeDataString(qualVersionedRef)}/revoke", Key(), new { }), ct))
        {
            revQualRes.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        Tick();
        using (var retireReqRes = await kernelClient.SendAsync(PostJson($"/api/v1/kernel/qualification-requirements/{Uri.EscapeDataString(reqVersionedRef)}/retire", Key(), new { }), ct))
        {
            retireReqRes.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        // 4. Unknown grant and out-of-scope caller fail closed with 403 and zero disclosure.
        fixture.CurrentActor.Actor = Stranger;
        using (var strangerList = await kernelClient.GetAsync($"/api/v1/kernel/grants?study_code={studyCode}&site_code={siteCode}", ct))
        {
            strangerList.StatusCode.Should().Be(HttpStatusCode.OK);
            var visible = await strangerList.Content.ReadFromJsonAsync<List<JsonElement>>(ct);
            visible.Should().BeEmpty("out-of-scope caller must see zero restricted grants or counts");
        }

        var unknownGrantRef = Uri.EscapeDataString($"{NodeRef.For(GrantId.New())}@1");
        using (var unknownDel = await kernelClient.SendAsync(PostJson($"/api/v1/kernel/grants/{unknownGrantRef}/delegate", Key(), new
        {
            grantee_id = Crc.Id,
            capability = "collection.record",
            scope_level = "StudySite",
            study_code = studyCode,
            site_code = siteCode,
        }), ct))
        {
            unknownDel.StatusCode.Should().Be(HttpStatusCode.Forbidden);
            var body = await unknownDel.Content.ReadAsStringAsync(ct);
            body.Should().Contain(KernelErrors.AuthorizationDenied.Code);
            body.Should().NotContain(piGrant.GrantId.Value.ToString());
        }

        // Out-of-scope caller attempting to delegate the PI's grant with wrong version @999 still gets 403 (never 409).
        using (var outOfScopeDel = await kernelClient.SendAsync(PostJson($"/api/v1/kernel/grants/{stalePiRef}/delegate", Key(), new
        {
            grantee_id = Crc.Id,
            capability = "collection.record",
            scope_level = "StudySite",
            study_code = studyCode,
            site_code = siteCode,
        }), ct))
        {
            outOfScopeDel.StatusCode.Should().Be(HttpStatusCode.Forbidden);
            var body = await outOfScopeDel.Content.ReadAsStringAsync(ct);
            body.Should().Contain(KernelErrors.AuthorizationDenied.Code);
            body.Should().NotContain(piGrant.GrantId.Value.ToString());
        }
    }

    [Fact(DisplayName = "CoreFeat728_EndToEndAtlasDoaSignOff_SucceedsForGrantDelegateOnlyPi_AndReturns403ForUnauthorized")]
    [KernelRule("K-AUTH-3")]
    public async Task EndToEndAtlasDoaSignOffSucceedsForGrantDelegateOnlyPiAndReturns403ForUnauthorized()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (tenant, _, studySite, studyCode, siteCode) = await SeedStudyAndSiteAsync(ct);

        var evaluator = new AuthorityEvaluator(fixture.AuthorityStore, new KernelAuthorityOptions(new HashSet<string>([Platform.Id])));
        var kernelAuth = new KernelAuthorization(
            evaluator,
            fixture.CurrentActor,
            KernelCommandCatalog.Kernel,
            fixture.Clock,
            NullLogger<KernelAuthorization>.Instance,
            fixture.AuthorityStore);
        fixture.Authorizer.Inner = kernelAuth;

        _ = await AsAsync(Platform, new DefineRole(tenant, RoleId.New(), "SITE_CRC", "Site Coordinator", ["collection.record"], Key(), "Seed CRC role"), ct);
        var piRole = await AsAsync(Platform, new DefineRole(tenant, RoleId.New(), "SITE_PI", "Principal Investigator", ["collection.record", "grant.delegate"], Key(), "Seed PI role"), ct);
        Tick();
        // PI holds ONLY grant.delegate + collection.record with withGrantOption: true (NO grant.issue capability).
        await AsAsync(
            Platform,
            new IssueGrant(tenant, GrantId.New(), Pi, null, piRole.RoleId, AuthorityScope.StudySite(studySite), fixture.Clock.UtcNow.AddDays(-1), null, true, Key(), "Appoint PI"),
            ct);
        Tick();

        await using var kernelApp = await BuildKernelTrustHostAsync(tenant, kernelAuth, ct);
        using var kernelHttpClient = kernelApp.GetTestClient();
        var trustClient = new HttpCtmsKernelTrustClient(
            kernelHttpClient,
            new FixedOptionsMonitor<GatewayAuthenticationOptions>(new GatewayAuthenticationOptions
            {
                GatewaySecret = TestSecurityContext.GatewaySecret,
            }),
            fixture.Clock);

        var ctmsOptions = new DbContextOptionsBuilder<CtmsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var ctmsDb = new CtmsDbContext(ctmsOptions);

        var piEndorsement = new CtmsDoaTaskEndorsement
        {
            StudyId = studyCode,
            SiteId = siteCode,
            StaffUserId = Crc.Id,
            TaskCodes = JsonSerializer.Serialize(new[] { "CRF_DATA_ENTRY" }),
            StartDate = fixture.Clock.UtcNow.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            IsActive = true,
            SignedOff = false,
            CreatedAt = fixture.Clock.UtcNow.UtcDateTime,
            CreatedBy = Crc.Id,
            ReasonForChange = "Assign CRC data entry",
            VersionIndex = 1,
        };
        var unauthEndorsement = new CtmsDoaTaskEndorsement
        {
            StudyId = studyCode,
            SiteId = siteCode,
            StaffUserId = "crc-2@doa728.test",
            TaskCodes = JsonSerializer.Serialize(new[] { "CRF_DATA_ENTRY" }),
            StartDate = fixture.Clock.UtcNow.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            IsActive = true,
            SignedOff = false,
            CreatedAt = fixture.Clock.UtcNow.UtcDateTime,
            CreatedBy = Crc.Id,
            ReasonForChange = "Assign second CRC",
            VersionIndex = 1,
        };
        ctmsDb.CtmsDoaTaskEndorsements.AddRange(piEndorsement, unauthEndorsement);
        await ctmsDb.SaveChangesAsync(ct);

        var doaService = new DoaMutationService(
            ctmsDb,
            new CtmsUnitOfWork(ctmsDb),
            new CtmsSiteScopeService(ctmsDb),
            fixture.Clock,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<DoaMutationService>.Instance,
            trustClient);

        // 1. Authorized PI (grant.delegate only, no grant.issue) -> 200 OK!
        var okResult = await doaService.SignOffDelegationAsync(
            new DoaSignOffRequest(piEndorsement.Id, "PI endorses CRC delegation"),
            BuildCtmsCaller(Pi.Id, tenant.ToString(), studyCode, siteCode),
            ct);
        string diag = okResult.GetType().Name;
        if (okResult is ProblemHttpResult p)
        {
            p.ProblemDetails.Extensions.TryGetValue("code", out var code);
            diag = $"status={p.StatusCode} title={p.ProblemDetails.Title} detail={p.ProblemDetails.Detail} code={code}";
        }
        var ok = okResult.Should().BeOfType<Ok<DelegationResponseDto>>(diag).Subject;
        ok.Value!.SignedOff.Should().BeTrue();
        ok.Value.KernelGrantId.Should().NotBeNull();

        // 2. Unauthorized actor (no delegable parent grant, no grant.issue) -> structured 403 ProblemDetails (never 500)!
        var deniedResult = await doaService.SignOffDelegationAsync(
            new DoaSignOffRequest(unauthEndorsement.Id, "Unauthorized sign-off attempt"),
            BuildCtmsCaller(Stranger.Id, tenant.ToString(), studyCode, siteCode),
            ct);
        var problem = deniedResult.Should().BeOfType<ProblemHttpResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status403Forbidden);
        problem.ProblemDetails.Extensions["code"].Should().Be(KernelErrors.AuthorizationDenied.Code);

        var untouched = await ctmsDb.CtmsDoaTaskEndorsements.FindAsync([unauthEndorsement.Id], ct);
        untouched!.SignedOff.Should().BeFalse("denied sign-off must not persist endorsement");
        untouched.KernelGrantId.Should().BeNull();
    }

    [Fact(DisplayName = "CoreFeat728_PostgresConcurrentSameVersionSignOff_LoserDoesNotRevokeWinnersActiveGrant")]
    [KernelRule("K-AUTH-3")]
    public async Task PostgresConcurrentSameVersionSignOffLoserDoesNotRevokeWinnersActiveGrant()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (tenant, _, studySite, studyCode, siteCode) = await SeedStudyAndSiteAsync(ct);

        var evaluator = new AuthorityEvaluator(fixture.AuthorityStore, new KernelAuthorityOptions(new HashSet<string>([Platform.Id])));
        var kernelAuth = new KernelAuthorization(
            evaluator,
            fixture.CurrentActor,
            KernelCommandCatalog.Kernel,
            fixture.Clock,
            NullLogger<KernelAuthorization>.Instance,
            fixture.AuthorityStore);
        fixture.Authorizer.Inner = kernelAuth;

        _ = await AsAsync(Platform, new DefineRole(tenant, RoleId.New(), "SITE_CRC", "Site Coordinator", ["collection.record"], Key(), "Seed CRC role"), ct);
        var piRole = await AsAsync(Platform, new DefineRole(tenant, RoleId.New(), "SITE_PI", "Principal Investigator", ["collection.record", "grant.delegate"], Key(), "Seed PI role"), ct);
        Tick();
        await AsAsync(
            Platform,
            new IssueGrant(tenant, GrantId.New(), Pi, null, piRole.RoleId, AuthorityScope.StudySite(studySite), fixture.Clock.UtcNow.AddDays(-1), null, true, Key(), "Appoint PI"),
            ct);
        Tick();

        await using var kernelApp = await BuildKernelTrustHostAsync(tenant, kernelAuth, ct);
        using var kernelHttpClient = kernelApp.GetTestClient();
        var innerTrustClient = new HttpCtmsKernelTrustClient(
            kernelHttpClient,
            new FixedOptionsMonitor<GatewayAuthenticationOptions>(new GatewayAuthenticationOptions
            {
                GatewaySecret = TestSecurityContext.GatewaySecret,
            }),
            fixture.Clock);

        await using var ctmsPg = await CreateMigratedCtmsPostgresAsync(tenant, ct);
        var seeded = await SeedPostgresEndorsementAsync(ctmsPg, studyCode, siteCode, ct);

        // Interleave two PostgreSQL contexts: both read VersionIndex==1 / SignOffAttempt==0, send the same key,
        // and receive the same Kernel grant before either persists locally.
        var bothReceivedGrant = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowLoserSave = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int grantsIssued = 0;

        async Task<IResult> RunWinnerAsync()
        {
            using var binding = ctmsPg.TenantAccessor.Bind(tenant.Value);
            await using var winnerDb = ctmsPg.CreateContext();
            var coordinatingTrust = new BarrierKernelTrustClient(
                innerTrustClient,
                onGrantIssued: async _ =>
                {
                    if (Interlocked.Increment(ref grantsIssued) == 2)
                    {
                        bothReceivedGrant.TrySetResult();
                    }

                    await bothReceivedGrant.Task.WaitAsync(TimeSpan.FromSeconds(15), ct);
                });
            var service = new DoaMutationService(
                winnerDb,
                new CtmsUnitOfWork(winnerDb),
                new CtmsSiteScopeService(winnerDb),
                fixture.Clock,
                NullLogger<DoaMutationService>.Instance,
                coordinatingTrust);
            var res = await service.SignOffDelegationAsync(
                new DoaSignOffRequest(seeded.Id, "Concurrent PI sign-off", ExpectedVersionIndex: seeded.VersionIndex),
                BuildCtmsCaller(Pi.Id, tenant.ToString(), studyCode, siteCode),
                ct);
            allowLoserSave.TrySetResult();
            return res;
        }

        async Task RunLoserAsync()
        {
            using var binding = ctmsPg.TenantAccessor.Bind(tenant.Value);
            await using var loserDb = ctmsPg.CreateContext();
            var coordinatingTrust = new BarrierKernelTrustClient(
                innerTrustClient,
                onGrantIssued: async _ =>
                {
                    if (Interlocked.Increment(ref grantsIssued) == 2)
                    {
                        bothReceivedGrant.TrySetResult();
                    }

                    await bothReceivedGrant.Task.WaitAsync(TimeSpan.FromSeconds(15), ct);
                    await allowLoserSave.Task.WaitAsync(TimeSpan.FromSeconds(15), ct);
                });
            var service = new DoaMutationService(
                loserDb,
                new CtmsUnitOfWork(loserDb),
                new CtmsSiteScopeService(loserDb),
                fixture.Clock,
                NullLogger<DoaMutationService>.Instance,
                coordinatingTrust);
            await service.SignOffDelegationAsync(
                new DoaSignOffRequest(seeded.Id, "Concurrent PI sign-off", ExpectedVersionIndex: seeded.VersionIndex),
                BuildCtmsCaller(Pi.Id, tenant.ToString(), studyCode, siteCode),
                ct);
        }

        var winnerTask = Task.Run(RunWinnerAsync, ct);
        var loserTask = Task.Run(RunLoserAsync, ct);

        var winnerResult = await winnerTask;
        var ok = winnerResult.Should().BeOfType<Ok<DelegationResponseDto>>().Subject;
        ok.Value!.SignedOff.Should().BeTrue();
        ok.Value.VersionIndex.Should().Be(seeded.VersionIndex + 1);
        var winningGrantId = ok.Value.KernelGrantId.Should().NotBeNull().And.Subject!.Value;

        Func<Task> awaitLoser = () => loserTask;
        await awaitLoser.Should().ThrowAsync<DbUpdateConcurrencyException>(
            "the losing same-version sign-off must fail optimistic concurrency on PostgreSQL");

        // Verify in live PostgreSQL Kernel that the winner's grant was NOT revoked by the losing request.
        fixture.CurrentActor.Actor = Pi;
        using (var grantsRes = await kernelHttpClient.GetAsync($"/api/v1/kernel/grants?study_code={studyCode}&site_code={siteCode}&include_inactive=true", ct))
        {
            grantsRes.StatusCode.Should().Be(HttpStatusCode.OK);
            var rows = await grantsRes.Content.ReadFromJsonAsync<List<JsonElement>>(ct);
            var winningGrantRow = rows.Should().ContainSingle(r => r.GetProperty("grant_id").GetGuid() == winningGrantId).Subject;
            winningGrantRow.GetProperty("revoked").GetBoolean().Should().BeFalse("losing concurrent sign-off must never revoke the winning request's grant");
            winningGrantRow.GetProperty("in_effect").GetBoolean().Should().BeTrue("winning request's grant must remain active in Kernel");
        }

        using (var verifyBinding = ctmsPg.TenantAccessor.Bind(tenant.Value))
        await using (var verifyDb = ctmsPg.CreateContext())
        {
            var persisted = await verifyDb.CtmsDoaTaskEndorsements.AsNoTracking().SingleAsync(d => d.Id == seeded.Id, ct);
            persisted.SignedOff.Should().BeTrue();
            persisted.KernelGrantId.Should().Be(winningGrantId);
            persisted.VersionIndex.Should().Be(seeded.VersionIndex + 1);
        }
    }

    [Fact(DisplayName = "CoreFeat728_PostgresUncertainCommitAfterSuccess_ReconcilesAndKeepsGrantActive")]
    [KernelRule("K-AUTH-3")]
    public async Task PostgresUncertainCommitAfterSuccessReconcilesAndKeepsGrantActive()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (tenant, _, studySite, studyCode, siteCode) = await SeedStudyAndSiteAsync(ct);

        var evaluator = new AuthorityEvaluator(fixture.AuthorityStore, new KernelAuthorityOptions(new HashSet<string>([Platform.Id])));
        var kernelAuth = new KernelAuthorization(
            evaluator,
            fixture.CurrentActor,
            KernelCommandCatalog.Kernel,
            fixture.Clock,
            NullLogger<KernelAuthorization>.Instance,
            fixture.AuthorityStore);
        fixture.Authorizer.Inner = kernelAuth;

        _ = await AsAsync(Platform, new DefineRole(tenant, RoleId.New(), "SITE_CRC", "Site Coordinator", ["collection.record"], Key(), "Seed CRC role"), ct);
        var piRole = await AsAsync(Platform, new DefineRole(tenant, RoleId.New(), "SITE_PI", "Principal Investigator", ["collection.record", "grant.delegate"], Key(), "Seed PI role"), ct);
        Tick();
        await AsAsync(
            Platform,
            new IssueGrant(tenant, GrantId.New(), Pi, null, piRole.RoleId, AuthorityScope.StudySite(studySite), fixture.Clock.UtcNow.AddDays(-1), null, true, Key(), "Appoint PI"),
            ct);
        Tick();

        await using var kernelApp = await BuildKernelTrustHostAsync(tenant, kernelAuth, ct);
        using var kernelHttpClient = kernelApp.GetTestClient();
        var trustClient = new HttpCtmsKernelTrustClient(
            kernelHttpClient,
            new FixedOptionsMonitor<GatewayAuthenticationOptions>(new GatewayAuthenticationOptions
            {
                GatewaySecret = TestSecurityContext.GatewaySecret,
            }),
            fixture.Clock);

        await using var ctmsPg = await CreateMigratedCtmsPostgresAsync(tenant, ct);
        var seeded = await SeedPostgresEndorsementAsync(ctmsPg, studyCode, siteCode, ct);

        using (var binding = ctmsPg.TenantAccessor.Bind(tenant.Value))
        await using (var db = ctmsPg.CreateContext())
        {
            var uncertainUow = new CommitThenThrowUnitOfWork(
                new CtmsUnitOfWork(db),
                new InvalidOperationException("Simulated connection reset after PostgreSQL commit"));
            var service = new DoaMutationService(
                db,
                uncertainUow,
                new CtmsSiteScopeService(db),
                fixture.Clock,
                NullLogger<DoaMutationService>.Instance,
                trustClient);

            Func<Task> act = () => service.SignOffDelegationAsync(
                new DoaSignOffRequest(seeded.Id, "PI sign-off with post-commit error", ExpectedVersionIndex: seeded.VersionIndex),
                BuildCtmsCaller(Pi.Id, tenant.ToString(), studyCode, siteCode),
                ct);

            await act.Should().ThrowAsync<InvalidOperationException>()
                .WithMessage("Simulated connection reset after PostgreSQL commit");
        }

        Guid committedGrantId;
        using (var verifyBinding = ctmsPg.TenantAccessor.Bind(tenant.Value))
        await using (var verifyDb = ctmsPg.CreateContext())
        {
            var persisted = await verifyDb.CtmsDoaTaskEndorsements.AsNoTracking().SingleAsync(d => d.Id == seeded.Id, ct);
            persisted.SignedOff.Should().BeTrue("commit succeeded before the caller observed the error");
            persisted.VersionIndex.Should().Be(seeded.VersionIndex + 1);
            committedGrantId = persisted.KernelGrantId.Should().NotBeNull().And.Subject!.Value;
        }

        fixture.CurrentActor.Actor = Pi;
        using (var grantsRes = await kernelHttpClient.GetAsync($"/api/v1/kernel/grants?study_code={studyCode}&site_code={siteCode}&include_inactive=true", ct))
        {
            grantsRes.StatusCode.Should().Be(HttpStatusCode.OK);
            var rows = await grantsRes.Content.ReadFromJsonAsync<List<JsonElement>>(ct);
            var grantRow = rows.Should().ContainSingle(r => r.GetProperty("grant_id").GetGuid() == committedGrantId).Subject;
            grantRow.GetProperty("revoked").GetBoolean().Should().BeFalse("reconciliation must detect the committed sign-off and skip revoking the active grant");
            grantRow.GetProperty("in_effect").GetBoolean().Should().BeTrue();
        }
    }

    private async Task<MigratedCtmsPostgresContext> CreateMigratedCtmsPostgresAsync(TenantId tenant, CancellationToken ct)
    {
        var throwaway = new ThrowawayPostgresDatabase();
        await throwaway.InitializeAsync();
        throwaway.SkipIfUnavailable();

        string adminConn = throwaway.AdminDatabaseConnectionString!;
        await using (var schemaConn = new NpgsqlConnection(adminConn))
        {
            await schemaConn.OpenAsync(ct);
            await using var schemaCmd = new NpgsqlCommand($"CREATE SCHEMA IF NOT EXISTS \"{CtmsDbContextFactory.Schema}\";", schemaConn);
            await schemaCmd.ExecuteNonQueryAsync(ct);
        }

        string schemaScopedConn = new NpgsqlConnectionStringBuilder(adminConn)
        {
            SearchPath = CtmsDbContextFactory.Schema,
        }.ConnectionString;

        var migrateOptions = new DbContextOptionsBuilder<CtmsDbContext>()
            .UseNpgsql(schemaScopedConn, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", CtmsDbContextFactory.Schema))
            .Options;
        await using (var migrateDb = new CtmsDbContext(migrateOptions))
        {
            await migrateDb.Database.MigrateAsync(ct);
        }

        var accessor = new CurrentTenantAccessor(new DeterministicTenantCodeResolver(), httpContextAccessor: null);
        var auditInterceptor = new GxPAuditInterceptor(() => Pi.Id, fixture.Clock);
        return new MigratedCtmsPostgresContext(throwaway, schemaScopedConn, accessor, auditInterceptor, tenant);
    }

    private async Task<CtmsDoaTaskEndorsement> SeedPostgresEndorsementAsync(
        MigratedCtmsPostgresContext ctmsPg,
        string studyCode,
        string siteCode,
        CancellationToken ct)
    {
        using var binding = ctmsPg.TenantAccessor.Bind(ctmsPg.Tenant.Value);
        await using var seedDb = ctmsPg.CreateContext();
        var endorsement = new CtmsDoaTaskEndorsement
        {
            TenantId = ctmsPg.Tenant,
            StudyId = studyCode,
            SiteId = siteCode,
            StaffUserId = Crc.Id,
            TaskCodes = JsonSerializer.Serialize(new[] { "CRF_DATA_ENTRY" }),
            StartDate = fixture.Clock.UtcNow.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            IsActive = true,
            SignedOff = false,
            CreatedAt = fixture.Clock.UtcNow.UtcDateTime,
            CreatedBy = Crc.Id,
            ReasonForChange = "Assign CRC data entry",
        };
        seedDb.CtmsDoaTaskEndorsements.Add(endorsement);
        await seedDb.SaveChangesAsync(ct);
        return await seedDb.CtmsDoaTaskEndorsements.AsNoTracking().SingleAsync(d => d.Id == endorsement.Id, ct);
    }

    private sealed class MigratedCtmsPostgresContext(
        ThrowawayPostgresDatabase throwaway,
        string schemaScopedConnectionString,
        CurrentTenantAccessor tenantAccessor,
        GxPAuditInterceptor auditInterceptor,
        TenantId tenant) : IAsyncDisposable
    {
        public CurrentTenantAccessor TenantAccessor { get; } = tenantAccessor;
        public TenantId Tenant { get; } = tenant;

        public CtmsDbContext CreateContext()
        {
            var builder = new DbContextOptionsBuilder<CtmsDbContext>();
            builder
                .UseNpgsql(schemaScopedConnectionString, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", CtmsDbContextFactory.Schema))
                .UseCadenceStandaloneTenancy(TenantAccessor, isRelational: true)
                .AddInterceptors(
                    StandaloneTenantConnectionInterceptor.Instance,
                    auditInterceptor,
                    StandaloneTenantSaveChangesInterceptor.Instance,
                    StandaloneConcurrencyTokenInterceptor.Instance);
            return new CtmsDbContext(builder.Options);
        }

        public ValueTask DisposeAsync() => throwaway.DisposeAsync();
    }

    private sealed class BarrierKernelTrustClient(
        ICtmsKernelTrustClient inner,
        Func<CtmsKernelGrantRecord, Task> onGrantIssued) : ICtmsKernelTrustClient
    {
        public async Task<CtmsKernelGrantRecord> IssueOrDelegateSiteGrantAsync(
            TenantId tenantId,
            string? tenantCode,
            string studyCode,
            string siteCode,
            string staffUserId,
            IReadOnlyList<string> taskCodes,
            DateTimeOffset validFrom,
            string actorSubject,
            IReadOnlyList<string> actorRoles,
            string reasonForChange,
            string idempotencyKey,
            CancellationToken ct)
        {
            var grant = await inner.IssueOrDelegateSiteGrantAsync(
                tenantId,
                tenantCode,
                studyCode,
                siteCode,
                staffUserId,
                taskCodes,
                validFrom,
                actorSubject,
                actorRoles,
                reasonForChange,
                idempotencyKey,
                ct);
            await onGrantIssued(grant);
            return grant;
        }

        public Task<CtmsKernelGrantRecord?> RevokeSiteGrantAsync(
            TenantId tenantId,
            string? tenantCode,
            Guid grantId,
            string studyCode,
            string siteCode,
            DateTimeOffset effectiveAt,
            string actorSubject,
            IReadOnlyList<string> actorRoles,
            string reasonForChange,
            string idempotencyKey,
            CancellationToken ct) =>
            inner.RevokeSiteGrantAsync(
                tenantId,
                tenantCode,
                grantId,
                studyCode,
                siteCode,
                effectiveAt,
                actorSubject,
                actorRoles,
                reasonForChange,
                idempotencyKey,
                ct);

        public Task<IReadOnlyList<CtmsKernelGrantRecord>> ListSiteGrantsAsync(
            TenantId tenantId,
            string? tenantCode,
            string studyCode,
            string siteCode,
            DateTimeOffset? asOfValid,
            DateTimeOffset? asOfRecorded,
            bool includeInactive,
            CancellationToken ct) =>
            inner.ListSiteGrantsAsync(tenantId, tenantCode, studyCode, siteCode, asOfValid, asOfRecorded, includeInactive, ct);
    }

    private sealed class CommitThenThrowUnitOfWork(ICtmsUnitOfWork inner, Exception postCommitError) : ICtmsUnitOfWork
    {
        public async Task<int> PersistAuditedChangesAsync(CancellationToken cancellationToken = default)
        {
            _ = await inner.PersistAuditedChangesAsync(cancellationToken);
            throw postCommitError;
        }

        public Task CommitExternalContextAsync(object? externalContext, CancellationToken cancellationToken = default) =>
            inner.CommitExternalContextAsync(externalContext, cancellationToken);
    }

    private async Task<WebApplication> BuildKernelTrustHostAsync(
        TenantId tenant,
        KernelAuthorization kernelAuth,
        CancellationToken ct)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.ConfigureHttpJsonOptions(o =>
        {
            o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower;
        });
        builder.Services.AddSingleton<IClock>(fixture.Clock);
        builder.Services.AddSingleton<ICurrentActor>(fixture.CurrentActor);
        builder.Services.AddSingleton<IKernelTenantResolver>(new FixedTenantResolver(tenant));
        builder.Services.AddSingleton<IKernelChangeReason>(new HeaderOrDefaultChangeReason());
        builder.Services.AddSingleton<IStudyDirectory>(new KernelStudyDirectory(fixture.TenantContexts));
        builder.Services.AddSingleton<IKernelTrustReader>(new KernelTrustReader(fixture.TenantContexts));
        builder.Services.AddSingleton<INodeVisibility>(new GrantNodeVisibility(fixture.AuthorityStore, fixture.Clock));
        builder.Services.AddSingleton<IAuthorizationProbe>(kernelAuth);
        builder.Services.AddSingleton<IKernelExplanationMasker>(new VisibilityExplanationMasker(new GrantNodeVisibility(fixture.AuthorityStore, fixture.Clock), fixture.CurrentActor));
        builder.Services.AddSingleton<IKernelCommandSender>(fixture.Sender);

        var app = builder.Build();
        app.Use(async (ctx, next) =>
        {
            if (ctx.Request.Headers.TryGetValue(GatewayHeaders.UserId, out var userHeader)
                && !string.IsNullOrWhiteSpace(userHeader.ToString()))
            {
                string rawUser = userHeader.ToString().Trim();
                fixture.CurrentActor.Actor = string.Equals(rawUser, TrustOperators.CtmsDelegationReader.Id, StringComparison.Ordinal)
                    ? TrustOperators.CtmsDelegationReader
                    : Actor.Person(rawUser);
            }

            await next().ConfigureAwait(false);
        });
        app.MapGroup("/api/v1/kernel").MapKernelTrust();
        await app.StartAsync(ct);
        return app;
    }

    private async Task<(TenantId Tenant, StudyId Study, StudySiteId StudySite, string StudyCode, string SiteCode)> SeedStudyAndSiteAsync(CancellationToken ct)
    {
        var (tenant, study) = await _scenario.NewStudyAsync(ct);
        OrganizationId sponsor;
        string studyCode;
        await using (var db = fixture.CreateContext(tenant))
        {
            var row = await db.Studies.AsNoTracking().SingleAsync(s => s.Id == study, ct);
            sponsor = row.SponsorId;
            studyCode = row.StudyCode;
        }

        string siteCode = $"SITE-{Guid.NewGuid().ToString("N")[..6]}";
        var site = new Site(SiteId.New(), tenant, sponsor, siteCode, "Site 728", "US", KernelPostgresFixture.ActorId, "Seed site");
        var studySite = new StudySite(StudySiteId.New(), tenant, study, site.Id, "Selected", KernelPostgresFixture.ActorId, "Seed study site");
        await fixture.SeedAsync(site, studySite);
        return (tenant, study, studySite.Id, studyCode, siteCode);
    }

    private async Task<ArtifactVersionId> RegisterTrainingArtifactAsync(TenantId tenant, StudyId study, CancellationToken ct)
    {
        var versionId = ArtifactVersionId.New();
        var content = new ArtifactContent(
            "sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
            1024,
            "application/pdf",
            "etmf://05.02.04/gcp-cert.pdf");
        await AsAsync(
            Platform,
            new RegisterArtifact(tenant, ArtifactId.New(), versionId, ArtifactKind.TrainingRecord, study, "GCP Training Certificate", content, Key(), "Register training record"),
            ct);
        return versionId;
    }

    private async Task<T> AsAsync<T>(Actor actor, ICommand<T> command, CancellationToken ct)
    {
        fixture.CurrentActor.Actor = actor;
        var result = await fixture.Sender.SendAsync(command, cancellationToken: ct);
        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        return result.Value!;
    }

    private void Tick() => fixture.Clock.Advance(TimeSpan.FromSeconds(1));

    private static string Key() => $"k728-{Guid.NewGuid():N}";

    private static HttpRequestMessage PostJson(string path, string idempotencyKey, object body)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = JsonContent.Create(body),
        };
        req.Headers.Add("Idempotency-Key", idempotencyKey);
        return req;
    }

    private static DefaultHttpContext BuildCtmsCaller(string userId, string tenantCode, string studyCode, string siteCode)
    {
        var normalized = RoleNormalization.GetNormalizedRoles([RoleNormalization.ROLE_PRINCIPAL_INVESTIGATOR]);
        var ctx = new DefaultHttpContext();
        ctx.Items[GatewayAuthenticationHandler.PrincipalItemKey] = new Principal
        {
            UserId = userId,
            TenantId = tenantCode,
            Roles = normalized,
            RawRoles = [RoleNormalization.ROLE_PRINCIPAL_INVESTIGATOR],
            AssignedStudies = [studyCode],
            AssignedSites = [siteCode],
        };
        return ctx;
    }

    private sealed class FixedTenantResolver(TenantId tenant) : IKernelTenantResolver
    {
        public ValueTask<KernelTenantResolution> ResolveAsync(ClaimsPrincipal caller, CancellationToken cancellationToken) =>
            ValueTask.FromResult(KernelTenantResolution.Resolved(tenant));
    }

    private sealed class HeaderOrDefaultChangeReason : IKernelChangeReason
    {
        public string? Read(HttpContext context) =>
            context.Request.Headers.TryGetValue(GatewayHeaders.ChangeReason, out var raw) && !string.IsNullOrWhiteSpace(raw.ToString())
                ? raw.ToString()
                : "Integration test change reason";
    }

    private sealed class VisibilityExplanationMasker(INodeVisibility visibility, ICurrentActor actor) : IKernelExplanationMasker
    {
        public async ValueTask<IReadOnlyDictionary<NodeRef, MaskReason>> MaskAsync(
            TenantId tenant,
            IReadOnlyCollection<NodeRef> nodes,
            CancellationToken cancellationToken)
        {
            if (actor.Actor is not { } current)
            {
                return nodes.ToDictionary(n => n, _ => MaskReason.NotPermitted);
            }

            return await visibility.MaskAsync(tenant, current, nodes, cancellationToken).ConfigureAwait(false);
        }
    }

    private sealed class FixedOptionsMonitor<T>(T currentValue) : IOptionsMonitor<T>
    {
        public T CurrentValue => currentValue;

        public T Get(string? name) => currentValue;

        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }
}
