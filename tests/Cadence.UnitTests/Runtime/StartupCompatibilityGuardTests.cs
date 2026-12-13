using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Persistence.Runtime;
using Cadence.Kernel.Runtime;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Xunit;

namespace Cadence.UnitTests.Runtime;

/// <summary>
/// Verifies that both <c>Cadence.Kernel.Host</c> (including when <c>Database:MigrateOnStartup=false</c>) and
/// <c>Cadence.Platform.Host</c> read the recorded state format, last writer version, and compatibility envelope
/// from durable storage at startup and stop the host when incompatible (<c>CORE-FEAT-757</c>, <c>CORE-NFR-707</c>).
/// </summary>
public sealed class StartupCompatibilityGuardTests
{
    [Fact]
    public async Task KernelHost_WithMigrateOnStartupFalse_StopsStartupWhenStoredStateFormatIsOutsideEnvelope()
    {
        var storedState = new RuntimeReleaseState(
            LastWriterVersion: "2.5.0",
            StateFormat: "kernel-v99",
            RecordedEnvelope: new VersionCompatibilityEnvelope("2.4.0", "2.6.0", "kernel-v99"));

        await using WebApplicationFactory<Cadence.Kernel.Host.Program> factory =
            CreateKernelHostFactory(storedState, currentVersion: "2.5.1", minReader: "2.4.0", maxWriter: "2.6.0", acceptedFormat: "kernel-v2");

        Action startHost = () => _ = factory.CreateClient();
        startHost.Should().Throw<InvalidOperationException>()
            .WithMessage("*K.Release.StateFormatMismatch*");
    }

    [Fact]
    public async Task PlatformHost_StopsStartupWhenStoredStateFormatIsOutsideEnvelope()
    {
        var storedState = new RuntimeReleaseState(
            LastWriterVersion: "2.5.0",
            StateFormat: "kernel-v99",
            RecordedEnvelope: new VersionCompatibilityEnvelope("2.4.0", "2.6.0", "kernel-v99"));

        await using WebApplicationFactory<Cadence.Platform.Host.Program> factory =
            CreatePlatformHostFactory(storedState, currentVersion: "2.5.1", minReader: "2.4.0", maxWriter: "2.6.0", acceptedFormat: "kernel-v2");

        Action startHost = () => _ = factory.CreateClient();
        startHost.Should().Throw<InvalidOperationException>()
            .WithMessage("*K.Release.StateFormatMismatch*");
    }

    [Fact]
    public async Task BothHosts_StopStartupWhenRollbackVersionIsBelowStoredMinCompatibleReader()
    {
        // Database was promoted to 2.5.0 requiring readers >= 2.4.0; booting older host 2.3.0
        // (even though 2.3.0's own envelope says [2.2.0, 2.5.0]) must be blocked by stored rollback readability.
        var storedState = new RuntimeReleaseState(
            LastWriterVersion: "2.5.0",
            StateFormat: "kernel-v2",
            RecordedEnvelope: new VersionCompatibilityEnvelope("2.4.0", "2.6.0", "kernel-v2"));

        await using WebApplicationFactory<Cadence.Kernel.Host.Program> kernelFactory =
            CreateKernelHostFactory(storedState, currentVersion: "2.3.0", minReader: "2.2.0", maxWriter: "2.5.0", acceptedFormat: "kernel-v2");

        Action startKernel = () => _ = kernelFactory.CreateClient();
        startKernel.Should().Throw<InvalidOperationException>()
            .WithMessage("*K.Release.RollbackReaderIncompatible*");

        await using WebApplicationFactory<Cadence.Platform.Host.Program> platformFactory =
            CreatePlatformHostFactory(storedState, currentVersion: "2.3.0", minReader: "2.2.0", maxWriter: "2.5.0", acceptedFormat: "kernel-v2");

        Action startPlatform = () => _ = platformFactory.CreateClient();
        startPlatform.Should().Throw<InvalidOperationException>()
            .WithMessage("*K.Release.RollbackReaderIncompatible*");
    }

    [Fact]
    public async Task BothHosts_StartNormallyWhenStoredDatabaseStateIsWithinEnvelope()
    {
        var ct = TestContext.Current.CancellationToken;
        var storedState = new RuntimeReleaseState(
            LastWriterVersion: "2.5.0",
            StateFormat: "kernel-v2",
            RecordedEnvelope: new VersionCompatibilityEnvelope("2.4.0", "2.6.0", "kernel-v2"));

        await using WebApplicationFactory<Cadence.Kernel.Host.Program> kernelFactory =
            CreateKernelHostFactory(storedState, currentVersion: "2.5.1", minReader: "2.4.0", maxWriter: "2.6.0", acceptedFormat: "kernel-v2");
        using HttpClient kernelClient = kernelFactory.CreateClient();
        (await kernelClient.GetAsync("/healthz/live", ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        await using WebApplicationFactory<Cadence.Platform.Host.Program> platformFactory =
            CreatePlatformHostFactory(storedState, currentVersion: "2.5.1", minReader: "2.4.0", maxWriter: "2.6.0", acceptedFormat: "kernel-v2");
        using HttpClient platformClient = platformFactory.CreateClient();
        (await platformClient.GetAsync("/healthz/live", ct)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task EnsureReleaseCompatibilityEnvelopeAsync_DoesNotFallbackPredecessorToCandidate_WhenNoDbPromotionExists()
    {
        var ct = TestContext.Current.CancellationToken;
        IConfiguration config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["RELEASE_CURRENT_VERSION"] = "2.5.1",
                ["RELEASE_MIN_COMPATIBLE_READER_VERSION"] = "2.4.0",
                ["RELEASE_MAX_WRITER_VERSION"] = "2.6.0",
                ["RELEASE_ACCEPTED_STATE_FORMAT"] = "kernel-v2",
            })
            .Build();

        Func<Task> act = () => KernelRuntimeStartupGuard.EnsureReleaseCompatibilityEnvelopeAsync(
            config,
            VersionOverlapEnvelopeValidator.Instance,
            new StubReleaseStateReader(null),
            ct);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*K.Release.InvalidSemVer*");
    }

    private static WebApplicationFactory<Cadence.Kernel.Host.Program> CreateKernelHostFactory(
        RuntimeReleaseState? storedState,
        string currentVersion,
        string minReader,
        string maxWriter,
        string acceptedFormat) =>
        new WebApplicationFactory<Cadence.Kernel.Host.Program>().WithWebHostBuilder(builder => builder
            .UseTestGatewaySecret()
            .UseTestBiometricLivenessKey()
            .UseTestPostgresConnectionString()
            .UseSetting("Database:MigrateOnStartup", "false")
            .UseSetting("RELEASE_CURRENT_VERSION", currentVersion)
            .UseSetting("RELEASE_MIN_COMPATIBLE_READER_VERSION", minReader)
            .UseSetting("RELEASE_MAX_WRITER_VERSION", maxWriter)
            .UseSetting("RELEASE_ACCEPTED_STATE_FORMAT", acceptedFormat)
            .ConfigureServices(services =>
            {
                services.RemoveAll<IRuntimeReleaseStateReader>();
                services.AddSingleton<IRuntimeReleaseStateReader>(new StubReleaseStateReader(storedState));
            }));

    private static WebApplicationFactory<Cadence.Platform.Host.Program> CreatePlatformHostFactory(
        RuntimeReleaseState? storedState,
        string currentVersion,
        string minReader,
        string maxWriter,
        string acceptedFormat) =>
        new WebApplicationFactory<Cadence.Platform.Host.Program>().WithWebHostBuilder(builder => builder
            .UseEnvironment("Development")
            .UseTestPlatformHostSettings()
            .UseSetting("GATEWAY_SECRET", TestSecurityContext.GatewaySecret)
            .UseSetting("AUDIT_LOG_SECRET_KEY", TestSecurityContext.AuditLogSecretKey)
            .UseSetting("Security:GatewaySecret", TestSecurityContext.GatewaySecret)
            .UseSetting("Security:AuditLogSecretKey", TestSecurityContext.AuditLogSecretKey)
            .UseSetting("RELEASE_CURRENT_VERSION", currentVersion)
            .UseSetting("RELEASE_MIN_COMPATIBLE_READER_VERSION", minReader)
            .UseSetting("RELEASE_MAX_WRITER_VERSION", maxWriter)
            .UseSetting("RELEASE_ACCEPTED_STATE_FORMAT", acceptedFormat)
            .ConfigureServices(services =>
            {
                services.RemoveAll<IRuntimeReleaseStateReader>();
                services.AddSingleton<IRuntimeReleaseStateReader>(new StubReleaseStateReader(storedState));
            }));

    private sealed class StubReleaseStateReader(RuntimeReleaseState? state) : IRuntimeReleaseStateReader
    {
        public Task<RuntimeReleaseState?> ReadLatestPromotedStateAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(state);
    }
}
