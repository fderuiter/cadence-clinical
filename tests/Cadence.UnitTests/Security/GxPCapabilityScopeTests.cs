using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Kernel;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Trust;
using Cadence.Security.Authentication;
using Cadence.Security.DependencyInjection;
using Cadence.Testing;
using Cadence.Testing.Security;

using FluentAssertions;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

using NSubstitute;

using Xunit;

namespace Cadence.UnitTests.Security;

/// <summary>
/// The shared capability check decides on every study and site a request names, together, and lets each level of authority
/// reach only what it is for. The routes here are small stand-ins, one for each way a handler can name a scope;
/// <see cref="GxPGuardedRouteSweepTests"/> asks the same of the products' real routes.
/// </summary>
public sealed class GxPCapabilityScopeTests : IAsyncLifetime
{
    private const string Capability = "probe.read";
    private const string StudyACode = "STUDY-A";
    private const string SiteXCode = "SITE-X";

    private static readonly Guid StudyA = Guid.CreateVersion7();
    private static readonly Guid StudyB = Guid.CreateVersion7();
    private static readonly Guid SiteX = Guid.CreateVersion7();
    private static readonly Guid SiteY = Guid.CreateVersion7();
    private static readonly Guid SiteOutsideA = Guid.CreateVersion7();
    private static readonly Guid StudySiteAX = Guid.CreateVersion7();
    private static readonly Guid StudySiteBX = Guid.CreateVersion7();

    private const string Actor = "monitor-1";

    private static readonly ClinicalTenantId Tenant = ClinicalTenantId.New();

    private readonly List<KernelGrantReadModel> _grants = [];
    private WebApplication? _app;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private IGxPAuthorityStore Store => _app!.Services.GetRequiredService<IGxPAuthorityStore>();

    public async ValueTask InitializeAsync()
    {
        IKernelTrustReader trust = Substitute.For<IKernelTrustReader>();
        trust.ListGrantsAsync(default!, default!, Ct).ReturnsForAnyArgs(_ => Task.FromResult<IReadOnlyList<KernelGrantReadModel>>(_grants));
        IStudyDirectory directory = Substitute.For<IStudyDirectory>();
        directory.ListStudySitesAsync(default!, default!, Ct).ReturnsForAnyArgs(call =>
            Task.FromResult<IReadOnlyList<StudySiteDirectoryEntry>>(
                call.Arg<StudyId>().Value == StudyA ? [SiteEntry(SiteX, SiteXCode, "US"), SiteEntry(SiteY, "SITE-Y", "CA")] : []));

        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer().UseTestGatewaySecret().UseSetting("GXP_ESIGN_HMAC_KEY", new string('k', 32));
        builder.Services.AddCadenceCoreGxP().AddSingleton(trust).AddSingleton(directory);
        builder.Services.AddCadenceSecurity();
        _app = builder.Build();
        _app.UseCadenceSecurity();
        _app.MapGet("/studies/{studyId}", (string studyId) => studyId).RequireGxPCapability(Capability);
        _app.MapGet("/sites/{siteId}", (string siteId) => siteId).RequireGxPCapability(Capability);
        _app.MapGet("/records/{id}", (string id) => id).RequireGxPCapability(Capability);
        _app.MapGet("/checked-records/{id}", (string id) => id).RequireGxPCapability(Capability).RequireGxPRecordScope(new OwnRecordFilter());
        _app.MapGet("/list", (string? studyId, [FromQuery(Name = "study_code")] string? code, string? siteId, string? studySiteId) =>
            $"{studyId}{code}{siteId}{studySiteId}").RequireGxPCapability(Capability);
        _app.MapPost("/studies/{studyId}/entries", (string studyId, Body body) => studyId + body.Note).RequireGxPCapability(Capability);
        _app.MapPost("/entries", (Body body) => body.Note).RequireGxPCapability(Capability);
        await _app.StartAsync(Ct);
    }

    public async ValueTask DisposeAsync()
    {
        if (_app is not null)
        {
            await _app.DisposeAsync();
        }
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    [KernelRule("K-AUTH-1")]
    public async Task StudyGrant_ReachesItsOwnStudy_ByIdCodeAndSite()
    {
        _grants.Add(Grant(ScopeLevel.Study));

        await ShouldPass($"/studies/{StudyA}");
        await ShouldPass($"/list?studyId={StudyA}&study_code={StudyACode}");
        await ShouldPass($"/list?studyId={StudyA}&siteId={SiteX}");
        await ShouldPass($"/list?studyId={StudyA}&siteId={SiteXCode}");
        await ShouldPass("/entries", new Body(StudyA, SiteX));
        await ShouldPass($"/studies/{StudyA}/entries", new Body(StudyA, null, Entries: [new Entry(StudyA)]));
    }

    [Theory]
    [InlineData(ScopeLevel.Study)]
    [InlineData(ScopeLevel.StudySite)]
    [KernelRule("K-SCOPE-1")]
    [KernelRule("K-AUTH-1")]
    public async Task GenericScopeKey_MayRepeatANamedStudyOrSite_AndNothingElse(ScopeLevel level)
    {
        _grants.Add(Grant(level));

        await ShouldPass("/entries", new Body(StudyA, SiteX, ScopeKey: SiteX.ToString("D")));
        await ShouldPass("/entries", new Body(StudyA, SiteX, ScopeKey: StudyA.ToString("D")));
        await ShouldPass("/entries", new Body(StudyA, SiteX, ScopeKey: StudyACode));
        await ShouldRefuse("/entries", new Body(StudyA, SiteX, ScopeKey: StudyB.ToString("D")));
        await ShouldRefuse("/entries", new Body(StudyA, SiteX, ScopeKey: SiteY.ToString("D")));
        await ShouldRefuse("/entries", new Body(StudyB, SiteX, ScopeKey: SiteX.ToString("D")));
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task AnIdentifier_IsTheSameStudy_InAnyFormTheHandlerAccepts()
    {
        _grants.Add(Grant(ScopeLevel.Tenant));
        Store.Revoke(Tenant, Actor, Capability, StudyA.ToString("D"));

        await ShouldRefuse($"/studies/{StudyA}");
        await ShouldRefuse($"/studies/{StudyA.ToString("N").ToUpperInvariant()}");
        await ShouldRefuse($"/studies/{StudyA:B}");
        await ShouldPass($"/studies/{StudyB}");
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    [KernelRule("K-AUTH-1")]
    public async Task StudyGrant_DoesNotReachAnotherStudy_WhereverTheRequestNamesIt()
    {
        _grants.Add(Grant(ScopeLevel.Study));

        await ShouldRefuse($"/studies/{StudyB}");
        await ShouldRefuse($"/studies/{StudyB}?studyId={StudyA}");
        await ShouldRefuse($"/studies/{StudyA}?study_key={StudyB}");
        await ShouldRefuse($"/list?studyId={StudyA}&study_code=STUDY-B");
        await ShouldRefuse($"/list?studyId={StudyB}&studyId={StudyA}");
        await ShouldRefuse($"/list?studyId={StudyA}&studyId={StudyB}");
        await ShouldRefuse($"/studies/{StudyA}/entries", new Body(StudyB, null));
        await ShouldRefuse($"/studies/{StudyB}/entries", new Body(StudyA, null));
        await ShouldRefuse($"/entries?scopeKey={StudyA}", new Body(StudyB, null));
        await ShouldRefuse("/entries", new Body(StudyA, null, Entries: [new Entry(StudyA), new Entry(StudyB)]));
        await ShouldRefuse("/entries", new Body(StudyA, null, Detail: new Entry(StudyB)));
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    [KernelRule("K-AUTH-1")]
    public async Task StudyGrant_DoesNotReachASiteTheDirectoryDoesNotPlaceInThatStudy()
    {
        _grants.Add(Grant(ScopeLevel.Study));

        await ShouldRefuse($"/list?studyId={StudyA}&siteId={SiteOutsideA}");
        await ShouldRefuse($"/list?studyId={StudyA}&siteId=SITE-B");
        await ShouldRefuse($"/studies/{StudyA}?siteId={SiteOutsideA}");
        await ShouldRefuse("/entries", new Body(StudyA, SiteOutsideA));
        await ShouldRefuse("/entries", new Body(StudyA, SiteOutsideA, ScopeKey: SiteOutsideA.ToString("D")));
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    [KernelRule("K-AUTH-1")]
    public async Task RecordRoute_LeavesTheDecisionToItsRecordFilter_WhenTheRequestNamesNothing()
    {
        _grants.Add(Grant(ScopeLevel.Study));

        await ShouldPass("/checked-records/own");
        await ShouldPass($"/checked-records/own?studyId={StudyA}");
        (await Send("/checked-records/other", null)).Should().Be(HttpStatusCode.NotFound);
        (await Send($"/checked-records/other?studyId={StudyA}", null)).Should().Be(HttpStatusCode.NotFound);
        await ShouldRefuse($"/checked-records/own?studyId={StudyB}");
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    [KernelRule("K-AUTH-1")]
    public async Task StudyGrant_DoesNotReachWhatTheHandlerReadsWithoutAStudy()
    {
        _grants.Add(Grant(ScopeLevel.Study));

        await ShouldRefuse("/list");
        await ShouldRefuse($"/records/{Guid.NewGuid()}");
        await ShouldRefuse($"/records/{Guid.NewGuid()}?studyId={StudyA}");
        await ShouldRefuse($"/sites/{SiteX}");
        await ShouldRefuse($"/sites/{SiteX}?studyId={StudyA}");
        await ShouldRefuse("/entries", new Body(null, null, Entries: [new Entry(StudyA)]));
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    [KernelRule("K-AUTH-1")]
    public async Task SiteGrant_ReachesItsSite_OnlyForItsOwnStudy()
    {
        _grants.Add(Grant(ScopeLevel.StudySite));

        await ShouldPass($"/sites/{SiteX}");
        await ShouldPass($"/list?siteId={SiteXCode}");
        await ShouldPass($"/list?studySiteId={StudySiteAX}");
        await ShouldPass($"/list?studyId={StudyA}&siteId={SiteX}");
        await ShouldPass($"/list?studyId={StudyA}&study_code={StudyACode}&siteId={SiteXCode}&studySiteId={StudySiteAX}");
        await ShouldRefuse($"/list?studyId={StudyB}&siteId={SiteX}");
        await ShouldRefuse($"/list?studyId={StudyA}&siteId={SiteY}");
        await ShouldRefuse($"/list?siteId={SiteX}&studySiteId={StudySiteBX}");
        await ShouldRefuse($"/sites/{SiteX}?studyId={StudyB}");
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    [KernelRule("K-AUTH-1")]
    public async Task TwoSiteGrants_DoNotCombineIntoASiteNeitherIsFor()
    {
        _grants.Add(Grant(ScopeLevel.StudySite));
        _grants.Add(Grant(ScopeLevel.StudySite) with
        {
            ScopeTargetId = Guid.CreateVersion7(),
            StudyId = new StudyId(StudyB),
            StudyCode = "STUDY-B",
            SiteId = new SiteId(SiteY),
            SiteCode = "SITE-Y",
            StudySiteId = StudySiteId.FromGuid(Guid.CreateVersion7()),
        });

        await ShouldPass($"/list?studyId={StudyB}&siteId={SiteY}");
        await ShouldRefuse($"/list?studyId={StudyA}&siteId={SiteY}");
        await ShouldRefuse($"/list?studyId={StudyB}&siteId={SiteX}");
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    [KernelRule("K-AUTH-1")]
    public async Task CountryGrant_ReachesOnlySitesTheDirectoryPlacesInThatCountry()
    {
        _grants.Add(Grant(ScopeLevel.StudyCountry) with { ScopeCountry = "US" });

        await ShouldPass($"/list?studyId={StudyA}&siteId={SiteX}");
        await ShouldPass($"/list?studyId={StudyA}&siteId={SiteXCode}");
        await ShouldRefuse($"/list?studyId={StudyA}&siteId={SiteY}");
        await ShouldRefuse($"/list?studyId={StudyA}&siteId={Guid.NewGuid()}");
        await ShouldRefuse($"/list?studyId={StudyB}&siteId={SiteX}");
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    [KernelRule("K-AUTH-1")]
    public async Task TenantGrant_ReachesEveryStudyAndUnscopedRoutes()
    {
        _grants.Add(Grant(ScopeLevel.Tenant));

        await ShouldPass("/list");
        await ShouldPass($"/records/{Guid.NewGuid()}");
        await ShouldPass($"/studies/{StudyB}?studyId={StudyA}");
        await ShouldPass($"/list?studyId={StudyB}&siteId={SiteX}");
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    [KernelRule("K-AUTH-1")]
    public async Task StoredAuthority_FollowsTheSameRule_AndARevokedStudyRefusesTheRequest()
    {
        Store.Grant(Tenant, Actor, Capability, StudyA.ToString("D"));

        await ShouldPass($"/studies/{StudyA}");
        await ShouldPass($"/list?studyId={StudyA}&siteId={SiteX}");
        await ShouldRefuse($"/studies/{StudyB}?studyId={StudyA}");
        await ShouldRefuse($"/list?studyId={StudyA}&study_code=STUDY-B");
        await ShouldRefuse($"/sites/{SiteX}?studyId={StudyA}");

        Store.Grant(Tenant, Actor, Capability, SiteY.ToString("D"));
        await ShouldPass($"/sites/{SiteY}");
        await ShouldRefuse($"/list?studyId={StudyB}&siteId={SiteY}");

        Store.Grant(Tenant, Actor, Capability, StudyB.ToString("D"));
        await ShouldPass($"/studies/{StudyB}");
        Store.Revoke(Tenant, Actor, Capability, StudyB.ToString("D"));
        await ShouldRefuse($"/studies/{StudyA}?studyId={StudyB}");
    }

    private static StudySiteDirectoryEntry SiteEntry(Guid site, string code, string country) => new(
        StudySiteId.FromGuid(site == SiteX ? StudySiteAX : Guid.CreateVersion7()), 1, new StudyId(StudyA), new SiteId(site), 1,
        code, code, country, OrganizationId.New(), 1, "INST", "Institution", "Active", StudyACode);

    /// <summary>A grant for study A, or for its site X when <paramref name="level"/> is site-level.</summary>
    private static KernelGrantReadModel Grant(ScopeLevel level)
    {
        bool isSite = level == ScopeLevel.StudySite;
        bool isTenant = level == ScopeLevel.Tenant;
        Guid? studyTarget = isTenant ? null : StudyA;
        return new KernelGrantReadModel(
            new GrantId(Guid.CreateVersion7()), 1, null, ActorKind.Person, Actor, Capability, null, null, null, [Capability],
            level, isSite ? StudySiteAX : studyTarget, null,
            isTenant ? null : new StudyId(StudyA), isTenant ? null : StudyACode,
            isSite ? new SiteId(SiteX) : null, isSite ? SiteXCode : null, isSite ? StudySiteId.FromGuid(StudySiteAX) : null,
            WithGrantOption: false, "lead", InEffect: true, null, null, Revoked: false, []);
    }

    private async Task ShouldPass(string path, Body? body = null) =>
        (await Send(path, body)).Should().Be(HttpStatusCode.OK, "{0} {1} is inside the caller's authority", path, body);

    private async Task ShouldRefuse(string path, Body? body = null) =>
        (await Send(path, body)).Should().Be(HttpStatusCode.Forbidden, "{0} {1} reaches past the caller's authority", path, body);

    private async Task<HttpStatusCode> Send(string path, Body? body)
    {
        GatewayIdentity identity = TestSecurityContext.Identity(Actor, "sysadmin") with
        {
            TenantId = Tenant.Value.ToString("D"),
            StudyIds = ["*"],
            SiteIds = ["*"],
            ChangeReason = "Scope check",
        };
        using var client = new HttpClient(
            new TestSecurityContext.GatewaySigningHandler(identity) { InnerHandler = _app!.GetTestServer().CreateHandler() })
        { BaseAddress = new Uri("http://localhost") };
        using HttpResponseMessage response = body is null
            ? await client.GetAsync(new Uri(path, UriKind.Relative), Ct)
            : await client.PostAsJsonAsync(path, body, Ct);
        return response.StatusCode;
    }

    /// <summary>Stands in for a product's record filter: only the record named "own" is in the caller's study.</summary>
    private sealed class OwnRecordFilter : IEndpointFilter
    {
        public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next) =>
            context.GetArgument<string>(0) == "own" ? await next(context) : Results.NotFound();
    }

    private sealed record Body(Guid? StudyId, Guid? SiteId, IReadOnlyList<Entry>? Entries = null, Entry? Detail = null, string? ScopeKey = null, string Note = "ok");

    private sealed record Entry(Guid StudyId);
}
