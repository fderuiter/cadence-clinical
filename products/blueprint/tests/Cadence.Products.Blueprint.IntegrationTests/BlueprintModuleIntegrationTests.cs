using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Products.Blueprint.Contracts;
using Cadence.Products.Blueprint.Persistence;
using Cadence.Testing;
using Cadence.Testing.Security;
using Cadence.TestSupport.Hosting;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Xunit;

namespace Cadence.Products.Blueprint.IntegrationTests;

/// <summary>
/// Single-product host integration tests for <see cref="BlueprintModule"/>,
/// verifying fail-closed authorization, deterministic compilation replay, and amendment blast-radius routes.
/// </summary>
[Trait("Category", "Integration")]
public sealed class BlueprintModuleIntegrationTests
{
    private static readonly JsonSerializerOptions SnakeCaseJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public async Task BlueprintEndpoints_FailClosedForAnonymousAndUnauthorizedCallers()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using SingleProductTestHost host = await StartInMemoryHostAsync(ct);
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();

        var request = new BlueprintCompilationRequest(
            tenantKey,
            studyKey,
            "v1.0",
            """{"study":"unauth"}""",
            ["VISIT-1"],
            ["EC-1"],
            "Unauthorized attempt");

        using HttpClient anonymousClient = host.CreateClient();
        HttpResponseMessage anonymousResponse = await anonymousClient.PostAsJsonAsync("/api/v1/blueprint/compilations", request, SnakeCaseJson, ct);
        anonymousResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var nonPrivileged = TestSecurityContext.Identity("cra-no-blueprint", "CRA") with { TenantId = tenantKey.ToString() };
        using HttpClient craClient = host.CreateSignedClient(nonPrivileged);
        HttpResponseMessage forbiddenResponse = await craClient.PostAsJsonAsync("/api/v1/blueprint/compilations", request, SnakeCaseJson, ct);
        forbiddenResponse.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-PROV-1")]
    public async Task BlueprintEndpoints_CompileAndAnalyzeAmendmentImpact_EndToEnd()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using SingleProductTestHost host = await StartInMemoryHostAsync(ct);
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();

        var admin = TestSecurityContext.Identity("blueprint-admin-01", "sysadmin") with { TenantId = tenantKey.ToString() };
        using HttpClient adminClient = host.CreateSignedClient(admin);

        IGxPAuthorityStore authorityStore = host.Services.GetRequiredService<IGxPAuthorityStore>();
        authorityStore.Grant(tenantKey, admin.UserId, "blueprint.compilations.write", studyKey.ToString());
        authorityStore.Grant(tenantKey, admin.UserId, "blueprint.amendments.analyze", studyKey.ToString());

        var compileRequest = new BlueprintCompilationRequest(
            tenantKey,
            studyKey,
            "v1.0",
            """{"study":{"title":"Phase 3 Blueprint","version":"1.0"}}""",
            ["VISIT-SCREEN", "VISIT-DAY1"],
            ["EC-100", "EC-101"],
            "Initial Blueprint protocol compile");

        HttpResponseMessage firstResponse = await adminClient.PostAsJsonAsync("/api/v1/blueprint/compilations", compileRequest, SnakeCaseJson, ct);
        firstResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        BlueprintCompilationArtifact? firstArtifact = await firstResponse.Content.ReadFromJsonAsync<BlueprintCompilationArtifact>(SnakeCaseJson, ct);

        HttpResponseMessage replayResponse = await adminClient.PostAsJsonAsync("/api/v1/blueprint/compilations", compileRequest, SnakeCaseJson, ct);
        replayResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        BlueprintCompilationArtifact? replayArtifact = await replayResponse.Content.ReadFromJsonAsync<BlueprintCompilationArtifact>(SnakeCaseJson, ct);

        firstArtifact.Should().NotBeNull();
        replayArtifact.Should().NotBeNull();
        replayArtifact!.BuildFingerprint.Should().Be(firstArtifact!.BuildFingerprint);
        replayArtifact.ScheduleOfActivitiesCount.Should().Be(2);
        replayArtifact.EditCheckCount.Should().Be(2);

        var impactRequest = new AmendmentImpactRequest(
            tenantKey,
            studyKey,
            "v1.0",
            "v2.0",
            ["VISIT-SCREEN", "VISIT-DAY1"],
            ["VISIT-SCREEN", "VISIT-DAY1", "VISIT-WEEK4"],
            ["DM", "VS"],
            ["DM", "VS", "AE"],
            ["EC-100", "EC-101"],
            ["EC-100", "EC-101", "EC-102"],
            [new EditCheckRegressionCase("EC-101", "VS", true, false)],
            "Amendment 1 impact review");

        HttpResponseMessage impactResponse = await adminClient.PostAsJsonAsync("/api/v1/blueprint/amendments/impact", impactRequest, SnakeCaseJson, ct);
        impactResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        AmendmentBlastRadiusReport? report = await impactResponse.Content.ReadFromJsonAsync<AmendmentBlastRadiusReport>(SnakeCaseJson, ct);

        report.Should().NotBeNull();
        report!.AffectedVisits.Should().Contain("VISIT-WEEK4");
        report.RegressedRuleIds.Should().Equal("EC-101");
        report.PreservesPriorEvidence.Should().BeFalse("no Kernel comparison ran and rule EC-101 regressed");
    }

    private static Task<SingleProductTestHost> StartInMemoryHostAsync(CancellationToken ct) =>
        SingleProductTestHost.StartAsync<BlueprintModule>(
            builder =>
            {
                builder.ConfigureServices(services =>
                {
                    services.Replace(ServiceDescriptor.Singleton<IGxPClinicalWriteLock, BlueprintPostgresFixture.WritableStudies>());
                    services.RemoveAll<IDbContextOptionsConfiguration<BlueprintDbContext>>();
                    services.RemoveAll<DbContextOptions<BlueprintDbContext>>();
                    services.RemoveAll<BlueprintDbContext>();
                    string dbName = $"blueprint-module-it-{Guid.NewGuid():N}";
                    services.AddDbContext<BlueprintDbContext>(options =>
                        options.UseInMemoryDatabase(dbName)
                            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)));
                });
            },
            ct);
}
