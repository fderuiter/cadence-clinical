using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Execution;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Kernel;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Trust;
using Cadence.Products.Folio.Contracts;
using Cadence.Products.Folio.Endpoints;
using Cadence.Products.Folio.Subjects;
using Cadence.Security.DependencyInjection;
using Cadence.Testing;
using Cadence.Testing.Security;

using FluentAssertions;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using NSubstitute;

using Xunit;

namespace Cadence.Products.Folio.UnitTests;

/// <summary>
/// Unit proofs for site-filtered <c>GET /api/v1/folio/subjects</c> reads and <c>RequireGxPRecordScope</c>
/// enforcement on <c>POST /api/v1/folio/subjects/status</c> (FOLI-FEAT-704, FOLI-NFR-701).
/// </summary>
[Trait("Category", "Unit")]
public sealed class FolioEnrollmentScopeAndFilterTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    [KernelRule("K-SCOPE-1")]
    [KernelRule("K-AUTH-1")]
    public async Task FolioSubjectsEndpoints_FilterReadsBySiteAndEnforceRecordScopeOnStatusTransition()
    {
        ClinicalTenantId tenant = ClinicalTenantId.New();
        ClinicalStudyId study = ClinicalStudyId.New();
        ClinicalSiteId site101 = ClinicalSiteId.New();
        ClinicalSiteId site202 = ClinicalSiteId.New();
        var grants = new List<KernelGrantReadModel>();

        IKernelTrustReader trust = Substitute.For<IKernelTrustReader>();
        trust.ListGrantsAsync(Arg.Any<TenantId>(), Arg.Any<KernelGrantQuery>(), Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                KernelGrantQuery query = ci.ArgAt<KernelGrantQuery>(1);
                IReadOnlyList<KernelGrantReadModel> filtered = grants
                    .Where(g => string.IsNullOrWhiteSpace(query.GranteeId)
                        || string.Equals(g.GranteeId, query.GranteeId, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                return Task.FromResult(filtered);
            });
        IGxPClinicalWriteLock writeLock = Substitute.For<IGxPClinicalWriteLock>();
        writeLock.IsWritableAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(true));

        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
        builder.WebHost.UseTestServer().UseTestGatewaySecret().UseSetting("GXP_ESIGN_HMAC_KEY", new string('k', 32));
        builder.Services.AddSingleton<IGxPClock>(new FakeGxPClock(Now));
        builder.Services.AddCadenceCoreGxP();
        builder.Services.Replace(ServiceDescriptor.Singleton(writeLock));
        builder.Services.AddSingleton(trust);
        builder.Services.AddScoped<IFolioEnrollmentSyncService, FolioEnrollmentSyncService>();
        builder.Services.AddCadenceSecurity();
        await using WebApplication app = builder.Build();
        app.UseCadenceSecurity();
        app.MapFolioEndpoints();
        await app.StartAsync(Ct);

        IGxPEnrollmentService enrollments = app.Services.GetRequiredService<IGxPEnrollmentService>();
        var seedCaller = new GxPCallerContext(
            "seed-crc",
            tenant,
            new HashSet<string>(["site_coordinator"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            IsParticipant: false,
            ParticipantSubject: null);

        GxPEnrollmentRecord subj101 = await enrollments.ScreenAsync(
            seedCaller,
            new GxPScreenEnrollmentRequest(tenant, study, site101, ClinicalParticipantId.New(), "SUBJ-101", "Seed site 101"),
            Ct);
        GxPEnrollmentRecord subj202 = await enrollments.ScreenAsync(
            seedCaller,
            new GxPScreenEnrollmentRequest(tenant, study, site202, ClinicalParticipantId.New(), "SUBJ-202", "Seed site 202"),
            Ct);

        grants.Add(SiteGrant("crc-101", "folio.subjects.read", study, site101, "SITE-101"));
        grants.Add(SiteGrant("crc-101", "folio.subjects.write", study, site101, "SITE-101"));
        grants.Add(StudyGrant("study-mgr", "folio.subjects.read", study));

        using HttpClient crc101Client = CreateSignedClient(app, "crc-101", tenant);
        using HttpClient studyMgrClient = CreateSignedClient(app, "study-mgr", tenant);

        // StudySite-scoped caller sees ONLY Site 101 enrollments and zero Site 202 enrollments.
        HttpResponseMessage crcListRes = await crc101Client.GetAsync($"/api/v1/folio/subjects?studyKey={study.Value:D}", Ct);
        crcListRes.StatusCode.Should().Be(HttpStatusCode.OK);
        List<GxPEnrollmentRecord>? crcList = await crcListRes.Content.ReadFromJsonAsync<List<GxPEnrollmentRecord>>(Ct);
        crcList.Should().ContainSingle(r => r.EnrollmentId == subj101.EnrollmentId && r.SiteId == site101);
        crcList.Should().NotContain(r => r.SiteId == site202);

        // Study-scoped caller sees both Site 101 and Site 202 enrollments.
        HttpResponseMessage mgrListRes = await studyMgrClient.GetAsync($"/api/v1/folio/subjects?studyKey={study.Value:D}", Ct);
        mgrListRes.StatusCode.Should().Be(HttpStatusCode.OK);
        List<GxPEnrollmentRecord>? mgrList = await mgrListRes.Content.ReadFromJsonAsync<List<GxPEnrollmentRecord>>(Ct);
        mgrList.Should().HaveCount(2);

        // Site 101 caller can transition Site 101 enrollment (200 OK) via RequireGxPRecordScope.
        HttpResponseMessage ownTransitionRes = await crc101Client.PostAsJsonAsync(
            "/api/v1/folio/subjects/status",
            new FolioTransitionSubjectStatusRequest(tenant, subj101.EnrollmentId, GxPEnrollmentStatus.Enrolled, "Eligible at Site 101"),
            Ct);
        ownTransitionRes.StatusCode.Should().Be(HttpStatusCode.OK);

        // Site 101 caller attempting to transition Site 202 enrollment receives 404 Not Found.
        HttpResponseMessage otherSiteTransitionRes = await crc101Client.PostAsJsonAsync(
            "/api/v1/folio/subjects/status",
            new FolioTransitionSubjectStatusRequest(tenant, subj202.EnrollmentId, GxPEnrollmentStatus.Enrolled, "Cross-site attempt"),
            Ct);
        otherSiteTransitionRes.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private static HttpClient CreateSignedClient(WebApplication app, string actorId, ClinicalTenantId tenant)
    {
        var identity = TestSecurityContext.Identity(actorId, "site_coordinator") with { TenantId = tenant.ToString() };
        return new HttpClient(new TestSecurityContext.GatewaySigningHandler(identity)
        {
            InnerHandler = app.GetTestServer().CreateHandler(),
        })
        { BaseAddress = app.GetTestServer().BaseAddress };
    }

    private static KernelGrantReadModel SiteGrant(
        string grantee,
        string capability,
        ClinicalStudyId study,
        ClinicalSiteId site,
        string siteCode)
    {
        StudySiteId studySiteId = StudySiteId.New();
        return new(
            GrantId.New(), 1, null, ActorKind.Person, grantee, capability, null, null, null, [capability],
            ScopeLevel.StudySite, studySiteId.Value, null,
            StudyId.FromGuid(study.Value), "STUDY-A",
            SiteId.FromGuid(site.Value), siteCode, studySiteId,
            WithGrantOption: false, "lead", InEffect: true, null, null, Revoked: false, []);
    }

    private static KernelGrantReadModel StudyGrant(
        string grantee,
        string capability,
        ClinicalStudyId study) =>
        new(
            GrantId.New(), 1, null, ActorKind.Person, grantee, capability, null, null, null, [capability],
            ScopeLevel.Study, study.Value, null,
            StudyId.FromGuid(study.Value), "STUDY-A",
            null, null, null,
            WithGrantOption: false, "lead", InEffect: true, null, null, Revoked: false, []);
}
