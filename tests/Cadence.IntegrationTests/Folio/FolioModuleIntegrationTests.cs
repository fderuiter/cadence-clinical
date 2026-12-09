using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Execution;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Products.Assure.Contracts;
using Cadence.Products.Assure.Endpoints;
using Cadence.Products.Folio;
using Cadence.Products.Folio.Contracts;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Xunit;

namespace Cadence.IntegrationTests.Folio;

/// <summary>
/// Integration tests for <see cref="FolioModule"/> hosted in <c>Cadence.Platform.Host</c>,
/// verifying fail-closed 401/403 authorization, retirement (404) of in-memory <c>/api/v1/folio/*</c> core EDC stubs
/// per <c>ADR-PLATFORM-20261209-folio-ecrf-canonical-edc-surface</c>, <c>/api/v1/core/enrollments/{id}/status</c>,
/// and Folio -> Core -> Assure lock readiness clearing <c>ASSURE.SCREENING_ENROLLMENTS</c> (1f920117).
/// </summary>
[Trait("Category", "Integration")]
public sealed class FolioModuleIntegrationTests
{
    private static readonly JsonSerializerOptions SnakeCaseJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task FolioEndpoints_FailClosedForAnonymousAndUnauthorizedCallers()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var factory = CreateFactory();
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalSiteId siteKey = ClinicalSiteId.New();
        ClinicalParticipantId participantKey = ClinicalParticipantId.New();

        var screenRequest = new FolioScreenSubjectRequest(
            tenantKey, studyKey, siteKey, participantKey, "SUBJ-UNAUTH", "Unauthorized attempt");

        using HttpClient anonymousClient = factory.CreateClient();
        HttpResponseMessage anonResponse = await anonymousClient.PostAsJsonAsync(
            "/api/v1/folio/subjects/screen", screenRequest, SnakeCaseJson, ct);
        anonResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var nonPrivileged = TestSecurityContext.Identity("cra-no-folio", "CRA") with { TenantId = tenantKey.ToString() };
        using HttpClient craClient = factory.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(nonPrivileged));
        HttpResponseMessage forbiddenResponse = await craClient.PostAsJsonAsync(
            "/api/v1/folio/subjects/screen", screenRequest, SnakeCaseJson, ct);
        forbiddenResponse.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var eSourceRequest = new FolioESourceAttestationRequest(
            tenantKey, studyKey, Guid.CreateVersion7(), "EHR-R4", "EXT-UNAUTH", "{\"bp\":120}", "Dr. PI", "Unauthorized eSource");
        HttpResponseMessage anonESource = await anonymousClient.PostAsJsonAsync(
            "/api/v1/folio/esource", eSourceRequest, SnakeCaseJson, ct);
        anonESource.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    public async Task RetiredInMemoryCoreEdcStubRoutes_Return404NotFound()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var factory = CreateFactory();
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        var admin = TestSecurityContext.Identity("folio-admin-01", "sysadmin") with { TenantId = tenantKey.ToString() };
        using HttpClient client = factory.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(admin));

        string[] retiredRoutes =
        [
            "/api/v1/folio/forms",
            "/api/v1/folio/forms/observations",
            "/api/v1/folio/forms/sign",
            "/api/v1/folio/edit-checks",
            "/api/v1/folio/queries",
            "/api/v1/folio/queries/answer",
            "/api/v1/folio/queries/close",
            "/api/v1/folio/sdv",
        ];

        foreach (string route in retiredRoutes)
        {
            HttpResponseMessage response = await client.PostAsJsonAsync(route, new { }, SnakeCaseJson, ct);
            response.StatusCode.Should().Be(HttpStatusCode.NotFound, $"retired stub route '{route}' must not be mapped");
        }
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-PROV-1")]
    public async Task FolioSubjectsAndCoreAssureLockReadiness_EndToEnd()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var factory = CreateFactory();
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();
        ClinicalSiteId siteKey = ClinicalSiteId.New();
        ClinicalParticipantId participantKey = ClinicalParticipantId.New();

        var admin = TestSecurityContext.Identity("folio-admin-01", "sysadmin") with { TenantId = tenantKey.ToString() };
        IGxPAuthorityStore authorityStore = factory.Services.GetRequiredService<IGxPAuthorityStore>();
        string[] capabilities =
        [
            "folio.subjects.write",
            "core.enrollments.write",
            "assure.lock.readiness",
            "assure.lock.enforce",
        ];
        foreach (string capability in capabilities)
        {
            authorityStore.Grant(tenantKey, admin.UserId, capability);
        }

        using HttpClient client = factory.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(admin));

        // 1. Screen participant via Folio -> Core has Screening enrollment -> Assure reports ASSURE.SCREENING_ENROLLMENTS.
        HttpResponseMessage screenRes = await client.PostAsJsonAsync(
            "/api/v1/folio/subjects/screen",
            new FolioScreenSubjectRequest(tenantKey, studyKey, siteKey, participantKey, "SUBJ-INT-01", "Screen participant"),
            SnakeCaseJson,
            ct);
        screenRes.StatusCode.Should().Be(HttpStatusCode.OK);
        GxPEnrollmentRecord? screened = await screenRes.Content.ReadFromJsonAsync<GxPEnrollmentRecord>(SnakeCaseJson, ct);
        screened.Should().NotBeNull();

        HttpResponseMessage blockedReadinessRes = await client.PostAsJsonAsync(
            "/api/v1/assure/lock-readiness",
            new LockReadinessRequest(tenantKey, studyKey, 0, 0, 0, "Pre-sync readiness"),
            SnakeCaseJson,
            ct);
        blockedReadinessRes.StatusCode.Should().Be(HttpStatusCode.OK);
        LockReadinessSnapshot? blocked = await blockedReadinessRes.Content.ReadFromJsonAsync<LockReadinessSnapshot>(SnakeCaseJson, ct);
        blocked!.IsLockReady.Should().BeFalse();
        blocked.Blockers.Should().Contain(b => b.BlockerCode == "ASSURE.SCREENING_ENROLLMENTS");

        // 2. Transition enrollment via /api/v1/core/enrollments/{id}/status -> clears ASSURE.SCREENING_ENROLLMENTS -> Assure lock succeeds.
        HttpResponseMessage coreStatusRes = await client.PostAsJsonAsync(
            $"/api/v1/core/enrollments/{screened!.EnrollmentId:D}/status",
            new CoreChangeEnrollmentStatusHttpRequest(GxPEnrollmentStatus.Enrolled, "Confirm eligibility in Core"),
            SnakeCaseJson,
            ct);
        coreStatusRes.StatusCode.Should().Be(HttpStatusCode.OK);
        GxPEnrollmentRecord? enrolled = await coreStatusRes.Content.ReadFromJsonAsync<GxPEnrollmentRecord>(SnakeCaseJson, ct);
        enrolled!.Status.Should().Be(GxPEnrollmentStatus.Enrolled);
        enrolled.EnrollmentNumber.Should().Be(1);

        HttpResponseMessage readyRes = await client.PostAsJsonAsync(
            "/api/v1/assure/lock-readiness",
            new LockReadinessRequest(tenantKey, studyKey, 0, 0, 0, "Post-sync readiness"),
            SnakeCaseJson,
            ct);
        readyRes.StatusCode.Should().Be(HttpStatusCode.OK);
        LockReadinessSnapshot? ready = await readyRes.Content.ReadFromJsonAsync<LockReadinessSnapshot>(SnakeCaseJson, ct);
        ready!.IsLockReady.Should().BeTrue();
        ready.ReadinessScorePercent.Should().Be(100);

        using var lockHttpRequest = new HttpRequestMessage(HttpMethod.Post, "/api/v1/assure/lock")
        {
            Content = JsonContent.Create(
                new AssureEndpoints.StudyLockRequest(tenantKey, studyKey, "QA Director", "Final study database lock"),
                options: SnakeCaseJson),
        };
        lockHttpRequest.Headers.Add(
            GatewayHeaders.SigToken,
            TestSecurityContext.CreateSigToken(admin.UserId, "/api/v1/assure/lock", "LOCK_STUDY_DATABASE"));

        HttpResponseMessage lockRes = await client.SendAsync(lockHttpRequest, ct);
        lockRes.StatusCode.Should().Be(HttpStatusCode.OK);
        StudyLockEnforcementResult? lockResult = await lockRes.Content.ReadFromJsonAsync<StudyLockEnforcementResult>(SnakeCaseJson, ct);
        lockResult!.IsLocked.Should().BeTrue();
    }

    private static WebApplicationFactory<Cadence.Platform.Host.Program> CreateFactory() =>
        new WebApplicationFactory<Cadence.Platform.Host.Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development").UseTestPlatformHostSettings();
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["PlatformHost:EnableKernelPersistence"] = "false",
                    ["ConnectionStrings:cadence"] = TestHostSettings.PostgresConnectionString,
                    ["GATEWAY_SECRET"] = TestSecurityContext.GatewaySecret,
                    ["AUDIT_LOG_SECRET_KEY"] = TestSecurityContext.AuditLogSecretKey,
                    ["Security:GatewaySecret"] = TestSecurityContext.GatewaySecret,
                    ["Security:AuditLogSecretKey"] = TestSecurityContext.AuditLogSecretKey,
                });
            });
            builder.ConfigureServices(services =>
            {
                services.Replace(ServiceDescriptor.Singleton<ISigTokenUseStore, ReplayCache>());
            });
        });
}
