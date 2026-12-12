using System;

using Cadence.Database;
using Cadence.Ddf;
using Cadence.Kernel;
using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Application.Events;
using Cadence.Kernel.Application.Simulation;
using Cadence.Kernel.Application.Standards;
using Cadence.Kernel.Application.Validation;
using Cadence.Kernel.Application.WorkQueues;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Persistence;
using Cadence.Kernel.Persistence.Navigation;
using Cadence.Kernel.Persistence.Simulation;
using Cadence.Kernel.Persistence.Standards;
using Cadence.Kernel.Persistence.Validation;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Import;
using Cadence.Kernel.Simulation;
using Cadence.Security.Authentication;
using Cadence.Security.DependencyInjection;

using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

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
        string connectionString)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddHttpContextAccessor();
        services.AddAuditCheckpointSigning();
        services
            .AddKernelPersistence(connectionString)
            .AddKernelScopeGraph()
            .AddKernelAuthorization()
            .AddKernelAuthorityEvaluator()
            .AddKernelSimulationInputs()
            .AddKernelSimulation()
            .AddKernelStandardsPersistence()
            .AddKernelStandards()
            .AddKernelValidationPersistence()
            .AddKernelValidation()
            .AddKernelWorkQueues()
            .AddKernelCommandPipeline()
            .AddKernelInProcessEvents();
        services.TryAddScoped<ServiceActorScope>();
        services.TryAddScoped<ICurrentActor, PlatformHostCurrentActor>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IExceptionHandler, WriteAuthorityFencedExceptionHandler>());
        services.AddKernelGrantVisibility();
        return services;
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
