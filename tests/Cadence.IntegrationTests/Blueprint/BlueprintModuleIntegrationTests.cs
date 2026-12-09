using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Products.Blueprint;
using Cadence.Products.Blueprint.Contracts;
using Cadence.Products.Blueprint.Persistence;
using Cadence.Testing;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Xunit;

namespace Cadence.IntegrationTests.Blueprint;

/// <summary>
/// Integration tests for <see cref="BlueprintModule"/> hosted in <c>Cadence.Platform.Host</c>,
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
        await using var factory = CreateFactory();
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

        using HttpClient anonymousClient = factory.CreateClient();
        HttpResponseMessage anonymousResponse = await anonymousClient.PostAsJsonAsync("/api/v1/blueprint/compilations", request, SnakeCaseJson, ct);
        anonymousResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var nonPrivileged = TestSecurityContext.Identity("cra-no-blueprint", "CRA") with { TenantId = tenantKey.ToString() };
        using HttpClient craClient = factory.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(nonPrivileged));
        HttpResponseMessage forbiddenResponse = await craClient.PostAsJsonAsync("/api/v1/blueprint/compilations", request, SnakeCaseJson, ct);
        forbiddenResponse.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    [KernelRule("K-TRUTH-1")]
    [KernelRule("K-PROV-1")]
    public async Task BlueprintEndpoints_CompileAndAnalyzeAmendmentImpact_EndToEnd()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var factory = CreateFactory();
        ClinicalTenantId tenantKey = ClinicalTenantId.New();
        ClinicalStudyId studyKey = ClinicalStudyId.New();

        var admin = TestSecurityContext.Identity("blueprint-admin-01", "sysadmin") with { TenantId = tenantKey.ToString() };
        using HttpClient adminClient = factory.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(admin));

        IGxPAuthorityStore authorityStore = factory.Services.GetRequiredService<IGxPAuthorityStore>();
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
        report.PreservesPriorEvidence.Should().BeTrue();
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
            builder.ConfigureServices((context, services) =>
            {
                services.AddCadenceProductModule<BlueprintModule>(context.Configuration);
                services.RemoveAll<IDbContextOptionsConfiguration<BlueprintDbContext>>();
                services.RemoveAll<DbContextOptions<BlueprintDbContext>>();
                services.RemoveAll<BlueprintDbContext>();
                string dbName = $"blueprint-module-it-{Guid.NewGuid():N}";
                services.AddDbContext<BlueprintDbContext>(options =>
                    options.UseInMemoryDatabase(dbName)
                        .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)));
            });
        });
}
