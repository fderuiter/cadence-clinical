using System;
using System.Threading.Tasks;

using Cadence.Core.GxP.Execution;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Testing;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.UnitTests.PlatformHost;

/// <summary>
/// Platform.Host DI composition unit tests verifying consistent remote-kernel wiring.
/// </summary>
[Trait("Category", "Unit")]
public sealed class PlatformHostKernelWiringTests
{
    [Fact]
    [GxPRequirement("PLAT-FEAT-701")]
    public async Task PlatformHost_WhenBothKernelServiceUrlAndPostgresConfigured_UsesConsistentRemoteKernelMode()
    {
        using var factory = new WebApplicationFactory<Cadence.Platform.Host.Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development")
                .UseTestPlatformHostSettings()
                .UseTestDemographicsKey()
                .UseTestRandomizationKey()
                .UseTestCgtBarcodeKey()
                .UseSetting("PlatformHost:EnableKernelPersistence", "true")
                .UseSetting("ConnectionStrings:cadence", TestHostSettings.PostgresConnectionString)
                .UseSetting("KERNEL_SERVICE_URL", "https://kernel.remote.internal")
                .UseSetting("GATEWAY_SECRET", TestSecurityContext.GatewaySecret)
                .UseSetting("AUDIT_LOG_SECRET_KEY", TestSecurityContext.AuditLogSecretKey);
            builder.ConfigureTestServices(services =>
                TestSupport.TestEfServiceProviders.RemoveBackgroundHostedServices(services));
        });

        using IServiceScope scope = factory.Services.CreateScope();
        IGxPAuthorityMutationPort authorityPort = scope.ServiceProvider.GetRequiredService<IGxPAuthorityMutationPort>();
        IGxPClinicalWriteLock writeLock = scope.ServiceProvider.GetRequiredService<IGxPClinicalWriteLock>();
        IGxPEnrollmentService enrollmentService = scope.ServiceProvider.GetRequiredService<IGxPEnrollmentService>();

        authorityPort.Should().BeOfType<HttpKernelTrustAuthorityBridge>(
            "when KERNEL_SERVICE_URL is configured, authority mutations must target the remote kernel rather than mixing local and remote modes");
        writeLock.GetType().Name.Should().Be(
            "KernelClinicalWriteLock",
            "when KERNEL_SERVICE_URL is configured, the write lock must also target the remote kernel");
        enrollmentService.Should().BeOfType<RemoteKernelEnrollmentUnavailableService>(
            "when KERNEL_SERVICE_URL is configured, enrollment operations must fail closed rather than silently writing to core.enrollments");

        Func<Task> act = () => enrollmentService.ListByStudyAsync(ClinicalTenantId.New(), ClinicalStudyId.New());
        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*kernel.enrollments*");
    }
}
