using System;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Execution;
using Cadence.Core.GxP.Security;
using Cadence.Database;
using Cadence.Ddf;
using Cadence.Kernel;
using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Application.Events;
using Cadence.Kernel.Application.Identity;
using Cadence.Kernel.Application.Simulation;
using Cadence.Kernel.Application.Standards;
using Cadence.Kernel.Application.Validation;
using Cadence.Kernel.Application.WorkQueues;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Persistence;
using Cadence.Kernel.Persistence.Navigation;
using Cadence.Kernel.Persistence.Simulation;
using Cadence.Kernel.Persistence.Standards;
using Cadence.Kernel.Persistence.Validation;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Import;
using Cadence.Kernel.References;
using Cadence.Kernel.Simulation;
using Cadence.Platform.Host.Audit;
using Cadence.Products.Folio.Ecrf.Infrastructure;
using Cadence.Security.Authentication;
using Cadence.Security.DependencyInjection;
using Cadence.Storage;

using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace Cadence.Platform.Host;

/// <summary>
/// Composition-root registrations wiring concrete <see cref="Cadence.Ddf"/> compilers and
/// Kernel simulation/command runtime services behind <c>Cadence.Kernel.Abstractions</c> ports
/// without violating <c>K-XS-2</c> product module boundaries.
/// </summary>
internal static class PlatformHostKernelExtensions
{
    public static IServiceCollection AddPlatformHostDdfServices(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<IProtocolDesignImporter, ProtocolDesignImporterService>();
        services.TryAddSingleton<IProtocolFormCompiler, ProtocolFormCompiler>();
        return services;
    }

    public static IServiceCollection AddPlatformHostKernelRuntime(
        this IServiceCollection services,
        string connectionString,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);
        services.AddHttpContextAccessor();
        services.AddAuditCheckpointSigning(configuration);
        services.AddProtectedExportSigning(configuration);
        string masterKeyBase64 = ResolveVaultMasterKey(configuration, environment);
        string? region = configuration["IDENTITY_VAULT_REGION"];
        services
            .AddKernelPersistence(connectionString)
            .AddKernelScopeGraph()
            .AddKernelAuthorization()
            .AddKernelAuthorityEvaluator()
            .AddKernelIdentityVault()
            .AddKernelIdentityVaultPersistence(masterKeyBase64, region)
            .AddKernelPatientIdentityStewardship()
            .AddKernelSimulationInputs()
            .AddKernelSimulation()
            .AddKernelStandardsPersistence()
            .AddKernelStandards()
            .AddKernelValidationPersistence()
            .AddKernelValidation()
            .AddKernelWorkQueues()
            .AddKernelCommandPipeline()
            .AddKernelInProcessEvents();
        services.AddAuditCheckpointCustody(configuration, environment);
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IAuditCheckpointChainSource, PlatformProductAuditCheckpointSource>());
        services.AddKernelAuditSealingBackgroundJob(options => configuration.GetSection("Kernel:Background").Bind(options));
        services.TryAddScoped<ServiceActorScope>();
        services.TryAddScoped<ICurrentActor, PlatformHostCurrentActor>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IExceptionHandler, WriteAuthorityFencedExceptionHandler>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IExceptionHandler, GxPClinicalScopeLockedExceptionHandler>());
        services.AddModuleTenantContext<ExecutionModuleDbContext>(
            connectionString,
            options => new ExecutionModuleDbContext(options));
        services.Replace(ServiceDescriptor.Singleton<IClinicalFormScopeResolver, PlatformClinicalFormScopeResolver>());
        services.AddKernelGrantVisibility();
        services.Replace(ServiceDescriptor.Singleton<IGxPIdentityResidencyPort, KernelIdentityResidencyPort>());
        bool hasRemoteKernel = Uri.TryCreate(configuration["KERNEL_SERVICE_URL"], UriKind.Absolute, out Uri? kernelAddress)
            && kernelAddress.Scheme is "http" or "https"
            && kernelAddress.UserInfo.Length == 0;
        if (!hasRemoteKernel)
        {
            services.Replace(ServiceDescriptor.Scoped<IGxPAuthorityMutationPort, KernelTrustAuthorityBridge>());
            services.TryAddScoped<IKernelParticipantRegistrationDelegator, LocalKernelParticipantRegistrationDelegator>();
            services.Replace(ServiceDescriptor.Scoped<IGxPEnrollmentService, KernelGxPEnrollmentService>());
            services.AddHostedService<CoreToKernelEnrollmentBackfillHostedService>();
            services.Replace(ServiceDescriptor.Singleton<IGxPClinicalWriteLock, LocalKernelClinicalWriteLock>());
            services.Replace(ServiceDescriptor.Scoped<IGxPKernelLockClient, LocalKernelLockClient>());
            services.Replace(ServiceDescriptor.Scoped<IGxPKernelExportManifestPort, LocalKernelExportManifestPort>());
        }

        return services;
    }

    private static string ResolveVaultMasterKey(IConfiguration configuration, IHostEnvironment environment)
    {
        string? configured = configuration["IDENTITY_VAULT_MASTER_KEY_BASE64"];
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured.Trim();
        }

        if (environment.IsDevelopment() || environment.IsEnvironment("Testing"))
        {
            return Convert.ToBase64String(SHA256.HashData("cadence-dev-identity-vault-master-key-v1"u8));
        }

        throw new InvalidOperationException(
            "IDENTITY_VAULT_MASTER_KEY_BASE64 must be configured in non-Development environments to enable the IdentityVault.");
    }

    private sealed class LocalKernelParticipantRegistrationDelegator(
        IAuthorizationProbe probe,
        KernelCommandCatalog catalog,
        IServiceScopeFactory scopes) : IKernelParticipantRegistrationDelegator
    {
        private static readonly Actor FormsServiceActor = Actor.ServiceAccount("execution-forms");

        public async Task<CommandResult<ParticipantId>> RegisterForSiteScreenAsync(
            RegisterParticipant command,
            StudySiteId studySiteId,
            CancellationToken cancellationToken = default)
        {
            var screenEntry = catalog.Find(typeof(ScreenParticipant))!;
            var screenDecision = await probe
                .CanIAsync(command.TenantId, screenEntry.Capability, NodeRef.For(studySiteId), cancellationToken)
                .ConfigureAwait(false);
            if (!screenDecision.Permitted)
            {
                return CommandResult<ParticipantId>.Failure(KernelErrors.AuthorizationDenied);
            }

            await using AsyncServiceScope serviceScope = scopes.CreateAsyncScope();
            serviceScope.ServiceProvider.GetRequiredService<ServiceActorScope>().Actor = FormsServiceActor;
            return await serviceScope.ServiceProvider.GetRequiredService<IKernelCommandSender>()
                .SendAsync(command, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private sealed class PlatformHostCurrentActor(
        IHttpContextAccessor accessor,
        ServiceActorScope service,
        ModuleServiceActor? moduleService = null) : ICurrentActor
    {
        public Actor? Actor => service.Actor ?? moduleService?.Actor ?? ResolveRequestActor();

        private Actor? ResolveRequestActor()
        {
            if (accessor.HttpContext?.User is not { Identity.IsAuthenticated: true } user
                || user.FindFirst(CadenceClaimTypes.Subject)?.Value is not { Length: > 0 } subject)
            {
                return null;
            }

            try
            {
                return Cadence.Kernel.Commands.Actor.Person(subject);
            }
            catch (ArgumentException)
            {
                return null;
            }
        }
    }
}
