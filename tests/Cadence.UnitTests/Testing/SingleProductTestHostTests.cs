using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Time;
using Cadence.Kernel.Time;
using Cadence.Security.Authentication;
using Cadence.Testing.Security;
using Cadence.Testing.Time;
using Cadence.TestSupport.Database;
using Cadence.TestSupport.Hosting;

using FluentAssertions;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.UnitTests.Testing;

/// <summary>
/// Focused tests proving the Phase A lightweight single-product host harness (<see cref="SingleProductTestHost"/>),
/// <see cref="ProductSchemaPostgresFixture{TDbContext}"/> helpers, and <see cref="ModuleSchemaMigrator"/> work
/// cleanly without referencing <c>Cadence.Platform.Host</c>.
/// </summary>
public sealed class SingleProductTestHostTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task StartAsync_WiresSingleProductModule_GatewayAuth_SnakeCaseJson_AndDeterministicClock()
    {
        var fixedTime = new DateTimeOffset(2026, 12, 15, 9, 30, 0, TimeSpan.Zero);

        await using SingleProductTestHost host = await SingleProductTestHost.StartAsync<ProbeProductModule>(
            builder =>
            {
                builder.Clock = new FakeClock(fixedTime);
                builder.GxPClock = new FakeGxPClock(fixedTime);
                builder.UseSetting("Probe:Banner", "phase-a-isolated");
            },
            Ct);

        // Unsigned requests to protected module endpoints are rejected by Cadence security middleware.
        using HttpClient anonymousClient = host.CreateClient();
        HttpResponseMessage unauthenticated = await anonymousClient.GetAsync("/api/v1/probe/whoami", Ct);
        unauthenticated.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Gateway-signed requests succeed, run module middleware, and serialize snake_case JSON.
        var identity = new GatewayIdentity(
            UserId: "probe-user-01",
            TenantId: TestSecurityContext.TenantCode,
            Roles: ["CLINICAL_LEAD"],
            SiteIds: ["SITE-01"]);

        using HttpClient signedClient = host.CreateSignedClient(identity);
        HttpResponseMessage response = await signedClient.GetAsync("/api/v1/probe/whoami", Ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Headers.TryGetValues("X-Probe-Middleware", out IEnumerable<string>? middlewareValues).Should().BeTrue();
        middlewareValues.Should().ContainSingle().Which.Should().Be("applied");

        string rawJson = await response.Content.ReadAsStringAsync(Ct);
        rawJson.Should().Contain("\"user_id\":\"probe-user-01\"");
        rawJson.Should().Contain("\"clock_utc\":\"2026-12-15T09:30:00+00:00\"");

        ProbeWhoAmIResponse? payload = await response.Content.ReadFromJsonAsync<ProbeWhoAmIResponse>(
            SingleProductTestHost.PlatformJsonOptions,
            Ct);
        payload.Should().NotBeNull();
        payload!.UserId.Should().Be("probe-user-01");
        payload.Banner.Should().Be("phase-a-isolated");
        payload.ClockUtc.Should().Be(fixedTime);
        payload.GxpClockUtc.Should().Be(fixedTime);

        // Only the single product module is registered in GxPModuleRegistry.
        GxPModuleRegistry registry = host.Services.GetRequiredService<GxPModuleRegistry>();
        registry.Descriptors.Should().ContainSingle()
            .Which.ModuleName.Should().Be("probe");
    }

    [Fact]
    public void ProductSchemaPostgresFixture_BuildRoleName_BoundsLengthAndValidatesPrefix()
    {
        var id = Guid.Parse("0192f3c4-1111-7000-8000-0000000000ab");
        string role = ProductSchemaPostgresFixture<DummyDbContext>.BuildRoleName("beacon_epro_rls_", id);

        role.Should().HaveLength(30);
        role.Should().StartWith("beacon_epro_rls_0192f3c4111170");

        Action invalidPrefix = () => ProductSchemaPostgresFixture<DummyDbContext>.BuildRoleName("Bad-Prefix!", id);
        invalidPrefix.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData("beacon")]
    [InlineData("atlas")]
    [InlineData("folio_ecrf")]
    public void ModuleSchemaMigrator_AcceptsValidSchemaNames(string schemaName)
    {
        var migrator = new ModuleSchemaMigrator(schemaName, static (_, _) => Task.CompletedTask);
        migrator.SchemaName.Should().Be(schemaName);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("Beacon")]
    [InlineData("beacon; DROP TABLE users;")]
    [InlineData("123schema")]
    public void ModuleSchemaMigrator_RejectsInvalidSchemaNames(string invalidSchema)
    {
        Action act = () => _ = new ModuleSchemaMigrator(invalidSchema, static (_, _) => Task.CompletedTask);
        act.Should().Throw<ArgumentException>();
    }

    private sealed class DummyDbContext(DbContextOptions<DummyDbContext> options) : DbContext(options);

    private sealed record ProbeWhoAmIResponse(
        string UserId,
        string Banner,
        DateTimeOffset ClockUtc,
        DateTimeOffset GxpClockUtc);

    public sealed class ProbeProductModule : ICadenceProductModule, ICadenceProductMiddlewareModule
    {
        public string ModuleName => "probe";

        public string SchemaName => "probe";

        public string RoutePrefix => "/api/v1/probe";

        public void RegisterServices(IServiceCollection services, IConfiguration configuration)
        {
            services.AddSingleton(new ProbeOptions(configuration["Probe:Banner"] ?? "default"));
        }

        public void ConfigureMiddleware(IApplicationBuilder app)
        {
            app.Use(async (context, next) =>
            {
                context.Response.Headers["X-Probe-Middleware"] = "applied";
                await next();
            });
        }

        public void MapEndpoints(IEndpointRouteBuilder endpoints)
        {
            endpoints.MapGet(
                "/api/v1/probe/whoami",
                (ClaimsPrincipal user, ProbeOptions options, IClock clock, IGxPClock gxpClock) =>
                {
                    string userId = user.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;
                    return Results.Ok(new ProbeWhoAmIResponse(userId, options.Banner, clock.UtcNow, gxpClock.UtcNow));
                }).RequireAuthorization();
        }
    }

    private sealed record ProbeOptions(string Banner);
}
