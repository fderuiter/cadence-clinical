using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Runtime;
using Cadence.Security.Authentication;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;

using FluentAssertions;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.UnitTests.Runtime;

/// <summary>
/// Verifies that <see cref="TestHostSettings.UseTestPostgresConnectionString"/> removes only the dummy-connection
/// live PostgreSQL readiness probe on unit-test hosts while keeping <c>OperationAdmissionGateMiddleware</c> active
/// and fail-closed (<c>CORE-FEAT-750</c>).
/// </summary>
public sealed class KernelHostAdmissionGateFixtureTests
{
    [Fact]
    public async Task KernelHost_WithTestPostgresConnectionString_AdmitsHealthyRequestsToEndpoint_AndFailsClosedWhenUnready()
    {
        var ct = TestContext.Current.CancellationToken;
        var probe = new ToggleableClinicalWriteProbe();

        await using WebApplicationFactory<Cadence.Kernel.Host.Program> factory =
            new WebApplicationFactory<Cadence.Kernel.Host.Program>()
                .WithWebHostBuilder(builder => builder
                    .UseTestGatewaySecret()
                    .UseTestBiometricLivenessKey()
                    .UseTestPostgresConnectionString()
                    .ConfigureServices(services =>
                        services.AddSingleton<IOperationFamilyReadinessDependency>(probe)));

        // 1. Healthy state: request passes OperationAdmissionGateMiddleware and reaches the endpoint's auth boundary (401), not 503.
        using HttpClient anonymousClient = factory.CreateClient();
        HttpResponseMessage admittedResponse = await anonymousClient.PostAsJsonAsync(
            "/api/v1/kernel/studies",
            new { code = "STUDY-TEST", title = "Admitted path" },
            ct);
        admittedResponse.StatusCode.Should().Be(
            HttpStatusCode.Unauthorized,
            "healthy dummy-Postgres unit-test hosts must admit requests past the 503 gate to the endpoint");

        // 2. Unready state: the admission gate remains active and fails closed with RFC 9457 503 + Retry-After before the endpoint runs.
        probe.Healthy = false;
        using HttpClient signedClient = factory.CreateSignedClient(
            new GatewayIdentity("ops-admin@unit.test", ["sysadmin"], [], TenantId: "TENANT-UNIT"));
        HttpResponseMessage deniedResponse = await signedClient.PostAsJsonAsync(
            "/api/v1/kernel/studies",
            new { code = "STUDY-BLOCKED", title = "Denied path" },
            ct);
        deniedResponse.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        deniedResponse.Headers.Contains("Retry-After").Should().BeTrue();
        JsonElement deniedBody = await deniedResponse.Content.ReadFromJsonAsync<JsonElement>(ct);
        deniedBody.GetProperty("code").GetString().Should().Be("K.Runtime.OperationFamilyUnready");
    }

    private sealed class ToggleableClinicalWriteProbe : IOperationFamilyReadinessDependency
    {
        private static readonly IReadOnlySet<OperationFamily> Families = new HashSet<OperationFamily>
        {
            OperationFamily.ClinicalWrite,
        };

        public bool Healthy { get; set; } = true;

        public string Name => "unit-test-clinical-write-probe";

        public IReadOnlySet<OperationFamily> AffectedFamilies => Families;

        public Task<DependencyProbeResult> ProbeAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new DependencyProbeResult(
                Name,
                IsHealthy: Healthy,
                Reason: Healthy ? "Healthy" : "Injected unit-test readiness failure.",
                CheckedAtUtc: DateTimeOffset.UnixEpoch));
    }
}
