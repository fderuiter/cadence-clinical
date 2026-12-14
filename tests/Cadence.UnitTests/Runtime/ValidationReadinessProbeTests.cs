using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Kernel;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Persistence.Runtime;
using Cadence.Kernel.Runtime;
using Cadence.Kernel.Standards;
using Cadence.Kernel.Time;
using Cadence.Kernel.Validation;
using Cadence.Security.Authentication;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using NSubstitute;

using Xunit;

namespace Cadence.UnitTests.Runtime;

/// <summary>
/// Verifies <see cref="KernelValidationReadinessDependency"/> executes real terminology
/// (<see cref="IConceptRegistry"/>), standards (<see cref="IStandardsRegistry"/>), validation
/// (<see cref="IValidationFindings"/>), and distributed remote-kernel (<c>KERNEL_SERVICE_URL</c>) readiness probes
/// across both <c>Cadence.Platform.Host</c> and <c>Cadence.Kernel.Host</c>, and fails closed when no real source is
/// configured (<c>CORE-FEAT-749</c>, <c>CORE-FEAT-750</c>).
/// </summary>
public sealed class ValidationReadinessProbeTests
{
    [Fact]
    public async Task CreateLiveRegistryProbe_ProbesConceptStandardsAndValidationStores_AndFailsClosedOnAnyFailure()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ControllableClock(new DateTimeOffset(2026, 12, 12, 21, 0, 0, TimeSpan.Zero));
        IConceptRegistry concepts = Substitute.For<IConceptRegistry>();
        IStandardsRegistry standards = Substitute.For<IStandardsRegistry>();
        IValidationFindings findings = Substitute.For<IValidationFindings>();

        int conceptCalls = 0;
        int standardsCalls = 0;
        int findingsCalls = 0;
        bool failConcepts = false;
        bool failStandards = false;
        bool failFindings = false;

        concepts.FindCodeSystemVersionAsync(Arg.Any<TenantId>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                Interlocked.Increment(ref conceptCalls);
                if (failConcepts)
                {
                    throw new InvalidOperationException("Terminology store unavailable.");
                }

                return Task.FromResult<CodeSystemVersionView?>(null);
            });
        standards.FindStandardVersionAsync(Arg.Any<TenantId>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                Interlocked.Increment(ref standardsCalls);
                if (failStandards)
                {
                    throw new InvalidOperationException("Standards store unavailable.");
                }

                return Task.FromResult<StandardVersionSummary?>(null);
            });
        findings.FindRunAsync(Arg.Any<TenantId>(), Arg.Any<ValidationRunId>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                Interlocked.Increment(ref findingsCalls);
                if (failFindings)
                {
                    throw new InvalidOperationException("Validation ledger unavailable.");
                }

                return Task.FromResult<ValidationRunSummary?>(null);
            });

        var dependency = new KernelValidationReadinessDependency(
            KernelValidationReadinessDependency.CreateLiveRegistryProbe(concepts, standards, findings),
            clock,
            cacheTtl: TimeSpan.FromSeconds(5));

        // Healthy baseline invokes all three stores once, then caches within TTL.
        DependencyProbeResult healthy = await dependency.ProbeAsync(ct);
        healthy.IsHealthy.Should().BeTrue();
        conceptCalls.Should().Be(1);
        standardsCalls.Should().Be(1);
        findingsCalls.Should().Be(1);

        DependencyProbeResult cached = await dependency.ProbeAsync(ct);
        cached.IsHealthy.Should().BeTrue();
        conceptCalls.Should().Be(1);

        // Advancing past TTL triggers a fresh probe.
        clock.Advance(TimeSpan.FromSeconds(6));
        DependencyProbeResult refreshed = await dependency.ProbeAsync(ct);
        refreshed.IsHealthy.Should().BeTrue();
        conceptCalls.Should().Be(2);

        // Terminology failure fails closed after cache invalidation.
        failConcepts = true;
        dependency.InvalidateCache();
        DependencyProbeResult conceptFailed = await dependency.ProbeAsync(ct);
        conceptFailed.IsHealthy.Should().BeFalse();
        conceptFailed.Reason.Should().Contain("Terminology concept registry probe failed");

        // Standards failure fails closed.
        failConcepts = false;
        failStandards = true;
        dependency.InvalidateCache();
        DependencyProbeResult standardsFailed = await dependency.ProbeAsync(ct);
        standardsFailed.IsHealthy.Should().BeFalse();
        standardsFailed.Reason.Should().Contain("Standards registry probe failed");

        // Validation ledger failure fails closed.
        failStandards = false;
        failFindings = true;
        dependency.InvalidateCache();
        DependencyProbeResult findingsFailed = await dependency.ProbeAsync(ct);
        findingsFailed.IsHealthy.Should().BeFalse();
        findingsFailed.Reason.Should().Contain("Validation findings ledger probe failed");
    }

    [Fact]
    public async Task PlatformHost_WithoutKernelPersistenceOrRemoteKernelUrl_FailsClosedOnValidationProbe()
    {
        var ct = TestContext.Current.CancellationToken;
        await using WebApplicationFactory<Cadence.Platform.Host.Program> factory =
            new WebApplicationFactory<Cadence.Platform.Host.Program>()
                .WithWebHostBuilder(builder => builder
                    .UseEnvironment("Development")
                    .UseSetting("PlatformHost:EnableKernelPersistence", "false")
                    .UseSetting("ConnectionStrings:cadence", TestHostSettings.PostgresConnectionString)
                    .UseTestInMemoryCoreAuthority()
                    .UseTestGatewaySecret()
                    .UseTestBiometricLivenessKey()
                    .UseTestAuditCheckpointKey()
                    .UseTestExportSigningKey()
                    .UseTestBeaconComprehensionKey());

        ClinicalTenantId tenantId = ClinicalTenantId.New();
        var identity = TestSecurityContext.Identity("ops-admin@platform.test", "sysadmin") with
        {
            TenantId = tenantId.ToString(),
        };
        IGxPAuthorityStore authorityStore = factory.Services.GetRequiredService<IGxPAuthorityStore>();
        authorityStore.Grant(tenantId, identity.UserId, "core.operations.read");
        authorityStore.Grant(tenantId, identity.UserId, "core.modules.read");

        using HttpClient client = factory.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(identity));

        // Readiness reports ValidationAndTerminology and ClinicalWrite as Unready while ClinicalRead stays Ready.
        HttpResponseMessage readiness = await client.GetAsync("/api/v1/core/operations/readiness", ct);
        readiness.StatusCode.Should().Be(HttpStatusCode.OK);
        string readinessBody = await readiness.Content.ReadAsStringAsync(ct);
        readinessBody.Should().Contain("No validation or terminology readiness source is configured");
        using (JsonDocument doc = JsonDocument.Parse(readinessBody))
        {
            doc.RootElement.GetProperty("overall_ready").GetBoolean().Should().BeFalse();
        }

        // Healthy read remains admitted; unready write is blocked with 503.
        (await client.GetAsync("/api/v1/core/modules", ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        HttpResponseMessage blockedWrite = await client.PostAsJsonAsync(
            "/api/v1/atlas/sites/SITE-001/activate",
            new { probe = true },
            ct);
        blockedWrite.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
    }

    [Fact]
    public async Task PlatformHost_WithRemoteKernelUrl_ProbesRemoteKernelHealth_LatchesWrites_AndRequiresRequalification()
    {
        var ct = TestContext.Current.CancellationToken;
        var remoteHandler = new ControllableKernelHealthHandler();
        await using WebApplicationFactory<Cadence.Platform.Host.Program> factory =
            new WebApplicationFactory<Cadence.Platform.Host.Program>()
                .WithWebHostBuilder(builder => builder
                    .UseEnvironment("Development")
                    .UseTestGatewaySecret()
                    .UseTestPlatformHostSettings()
                    .UseSetting("KERNEL_SERVICE_URL", "http://kernel.internal")
                    .ConfigureServices(services =>
                    {
                        services.AddHttpClient("KernelValidationReadiness", client =>
                            client.BaseAddress = new Uri("http://kernel.internal"))
                            .ConfigurePrimaryHttpMessageHandler(() => remoteHandler);
                    }));

        ClinicalTenantId tenantId = ClinicalTenantId.New();
        var identity = TestSecurityContext.Identity("ops-admin@platform.test", "sysadmin") with
        {
            TenantId = tenantId.ToString(),
        };
        IGxPAuthorityStore authorityStore = factory.Services.GetRequiredService<IGxPAuthorityStore>();
        authorityStore.Grant(tenantId, identity.UserId, "core.operations.read");
        authorityStore.Grant(tenantId, identity.UserId, "core.operations.manage");
        authorityStore.Grant(tenantId, identity.UserId, "core.modules.read");

        using HttpClient client = factory.CreateDefaultClient(new TestSecurityContext.GatewaySigningHandler(identity));

        // 1. Remote kernel healthy -> Platform.Host overall_ready=true.
        HttpResponseMessage healthyReadiness = await client.GetAsync("/api/v1/core/operations/readiness", ct);
        healthyReadiness.StatusCode.Should().Be(HttpStatusCode.OK);
        using (JsonDocument doc = JsonDocument.Parse(await healthyReadiness.Content.ReadAsStringAsync(ct)))
        {
            doc.RootElement.GetProperty("overall_ready").GetBoolean().Should().BeTrue();
        }

        remoteHandler.CallCount.Should().BeGreaterThanOrEqualTo(1);

        // 2. Remote kernel becomes unready (503) -> invalidate probe cache -> ClinicalWrite blocked with 503, ClinicalRead remains 200.
        remoteHandler.StatusCode = HttpStatusCode.ServiceUnavailable;
        factory.Services.GetRequiredService<KernelValidationReadinessDependency>().InvalidateCache();

        (await client.GetAsync("/api/v1/core/modules", ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        HttpResponseMessage blockedWrite = await client.PostAsJsonAsync(
            "/api/v1/atlas/sites/SITE-001/activate",
            new { probe = true },
            ct);
        blockedWrite.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);

        // 3. Remote kernel recovers without explicit requalification -> write remains latched at 503.
        remoteHandler.StatusCode = HttpStatusCode.OK;
        factory.Services.GetRequiredService<KernelValidationReadinessDependency>().InvalidateCache();
        HttpResponseMessage latchedWrite = await client.PostAsJsonAsync(
            "/api/v1/atlas/sites/SITE-001/activate",
            new { probe = true },
            ct);
        latchedWrite.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);

        // 4. Explicit requalification clears latch and restores readiness.
        HttpResponseMessage requalify = await client.PostAsJsonAsync(
            "/api/v1/core/operations/requalify",
            new { family = "ClinicalWrite", reason = "Remote kernel validation recovered" },
            ct);
        requalify.StatusCode.Should().Be(HttpStatusCode.OK);
        using (JsonDocument doc = JsonDocument.Parse(await (await client.GetAsync("/api/v1/core/operations/readiness", ct)).Content.ReadAsStringAsync(ct)))
        {
            doc.RootElement.GetProperty("overall_ready").GetBoolean().Should().BeTrue();
        }
    }

    [Fact]
    public async Task KernelHost_LiveValidationReadinessProbe_BlocksWritesWhenConceptRegistryFails_WhilePreservingReads()
    {
        var ct = TestContext.Current.CancellationToken;
        bool failConcepts = false;
        int conceptCalls = 0;

        IConceptRegistry concepts = Substitute.For<IConceptRegistry>();
        concepts.FindCodeSystemVersionAsync(Arg.Any<TenantId>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                Interlocked.Increment(ref conceptCalls);
                if (failConcepts)
                {
                    throw new InvalidOperationException("Terminology database table unreachable.");
                }

                return Task.FromResult<CodeSystemVersionView?>(null);
            });

        IStandardsRegistry standards = Substitute.For<IStandardsRegistry>();
        standards.FindStandardVersionAsync(Arg.Any<TenantId>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<StandardVersionSummary?>(null));

        IValidationFindings findings = Substitute.For<IValidationFindings>();
        findings.FindRunAsync(Arg.Any<TenantId>(), Arg.Any<ValidationRunId>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ValidationRunSummary?>(null));

        await using WebApplicationFactory<Cadence.Kernel.Host.Program> factory =
            new WebApplicationFactory<Cadence.Kernel.Host.Program>()
                .WithWebHostBuilder(builder => builder
                    .UseTestGatewaySecret()
                    .UseTestBiometricLivenessKey()
                    .UseTestPostgresConnectionString()
                    .ConfigureServices(services =>
                    {
                        services.RemoveAll<IConceptRegistry>();
                        services.RemoveAll<IStandardsRegistry>();
                        services.RemoveAll<IValidationFindings>();
                        services.AddSingleton(concepts);
                        services.AddSingleton(standards);
                        services.AddSingleton(findings);
                        // Re-attach the real KernelValidationReadinessDependency (removed by UseTestPostgresConnectionString
                        // for dummy-connection hosts) so the host exercises its real CreateLiveRegistryProbe wiring.
                        services.TryAddEnumerable(
                            ServiceDescriptor.Singleton<IOperationFamilyReadinessDependency, KernelValidationReadinessDependency>(
                                sp => sp.GetRequiredService<KernelValidationReadinessDependency>()));
                    }));

        using HttpClient client = factory.CreateSignedClient(
            new GatewayIdentity("ops-admin@kernel.test", ["sysadmin"], [], TenantId: "TENANT-VAL"));

        // 1. Healthy baseline: write passes admission gate (reaches auth/tenant layer, not 503).
        HttpResponseMessage healthyWrite = await client.PostAsJsonAsync(
            "/api/v1/kernel/studies",
            new { code = "STUDY-VAL-OK", title = "Validation Healthy" },
            ct);
        healthyWrite.StatusCode.Should().NotBe(HttpStatusCode.ServiceUnavailable);
        conceptCalls.Should().BeGreaterThanOrEqualTo(1);

        // 2. Terminology registry fails -> ClinicalWrite returns 503 K.Runtime.OperationFamilyUnready while ClinicalRead stays non-503.
        failConcepts = true;
        factory.Services.GetRequiredService<KernelValidationReadinessDependency>().InvalidateCache();

        HttpResponseMessage unaffectedRead = await client.GetAsync("/api/v1/kernel/studies", ct);
        unaffectedRead.StatusCode.Should().NotBe(HttpStatusCode.ServiceUnavailable);

        HttpResponseMessage blockedWrite = await client.PostAsJsonAsync(
            "/api/v1/kernel/studies",
            new { code = "STUDY-VAL-BLOCKED", title = "Validation Unready" },
            ct);
        blockedWrite.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        JsonElement blockedBody = await blockedWrite.Content.ReadFromJsonAsync<JsonElement>(ct);
        blockedBody.GetProperty("code").GetString().Should().Be("K.Runtime.OperationFamilyUnready");

        // 3. Terminology recovers without explicit requalification -> write stays latched at 503.
        failConcepts = false;
        factory.Services.GetRequiredService<KernelValidationReadinessDependency>().InvalidateCache();

        HttpResponseMessage latchedWrite = await client.PostAsJsonAsync(
            "/api/v1/kernel/studies",
            new { code = "STUDY-VAL-LATCHED", title = "Still Latched" },
            ct);
        latchedWrite.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);

        // 4. Explicit requalification re-probes and restores write admission.
        IOperationFamilyReadinessEvaluator evaluator = factory.Services.GetRequiredService<IOperationFamilyReadinessEvaluator>();
        OperationFamilyReadiness requalified = await evaluator.RequalifyAsync(
            OperationFamily.ClinicalWrite,
            "ops-admin@kernel.test",
            "Terminology store restored",
            ct);
        requalified.IsAdmissible.Should().BeTrue();

        HttpResponseMessage readmittedWrite = await client.PostAsJsonAsync(
            "/api/v1/kernel/studies",
            new { code = "STUDY-VAL-RECOVERED", title = "Recovered" },
            ct);
        readmittedWrite.StatusCode.Should().NotBe(HttpStatusCode.ServiceUnavailable);
    }

    private sealed class ControllableKernelHealthHandler : HttpMessageHandler
    {
        private int _calls;

        public HttpStatusCode StatusCode { get; set; } = HttpStatusCode.OK;

        public int CallCount => Volatile.Read(ref _calls);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _calls);
            return Task.FromResult(new HttpResponseMessage(StatusCode));
        }
    }

    private sealed class ControllableClock(DateTimeOffset initialUtc) : IClock
    {
        public DateTimeOffset UtcNow { get; private set; } = initialUtc;

        public void Advance(TimeSpan delta) => UtcNow += delta;
    }
}
