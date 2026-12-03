using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Products.Lens.Contracts;
using Cadence.Testing;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

using Xunit;

namespace Cadence.IntegrationTests.Lens;

[Trait("Category", "Integration")]
public sealed class LensModuleIntegrationTests
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    [Fact]
    [KernelRule("K-SCOPE-1")]
    [KernelRule("K-AUTH-1")]
    public async Task ReferenceRangeEndpointFailsClosedForAnonymousUnprivilegedAndOutOfScopeCallers()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using var factory = new WebApplicationFactory<Cadence.Platform.Host.Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development").UseTestPlatformHostSettings();
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["PlatformHost:EnableKernelPersistence"] = "false",
                    ["ConnectionStrings:cadence"] = "Host=localhost;Port=5432;Database=cadence_test;Username=cadence_test",
                    ["GATEWAY_SECRET"] = TestSecurityContext.GatewaySecret,
                    ["AUDIT_LOG_SECRET_KEY"] = TestSecurityContext.AuditLogSecretKey,
                });
            });
        });
        const string route = "/api/v1/lens/reference-ranges";
        var request = new LensReferenceRangeRequest(ClinicalStudyId.New(), null, "GLU", "mg/dL", 80m, 120m, 70m, 150m, "Approve bounds");
        Guid tenant = Guid.NewGuid();

        using HttpClient anonymousClient = factory.CreateClient();
        using HttpResponseMessage anonymous = await anonymousClient.PostAsJsonAsync(route, request, Json, ct);
        anonymous.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var monitor = TestSecurityContext.Identity("lens-monitor", "CRA") with { TenantId = tenant.ToString("D") };
        using HttpClient monitorClient = factory.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(monitor));
        using HttpResponseMessage forbidden = await monitorClient.PostAsJsonAsync(route, request, Json, ct);
        forbidden.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var admin = TestSecurityContext.Identity("scoped-lens-admin", "sysadmin") with
        {
            TenantId = tenant.ToString("D"),
            StudyIds = ["unassigned-study"],
        };
        using HttpClient adminClient = factory.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(admin));
        using HttpResponseMessage outOfScope = await adminClient.PostAsJsonAsync(route, request, Json, ct);
        outOfScope.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
