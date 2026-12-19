using Cadence.Ddf;
using Cadence.Kernel.Api;
using Cadence.Kernel.Api.Runtime;
using Cadence.Kernel.Application.Activity;
using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Application.Events;
using Cadence.Kernel.Application.Simulation;
using Cadence.Kernel.Application.Standards;
using Cadence.Kernel.Application.Validation;
using Cadence.Kernel.Application.WorkQueues;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Persistence;
using Cadence.Kernel.Persistence.Activity;
using Cadence.Kernel.Persistence.Simulation;
using Cadence.Kernel.Persistence.Standards;
using Cadence.Kernel.Persistence.Validation;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Import;
using Cadence.Kernel.Simulation;
using Cadence.Rules;
using Cadence.Standards;

using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Kernel.Host.Composition;

/// <summary>Host slice registering the kernel command pipeline, projections, validation/standards, events, background jobs, and kernel API slices.</summary>
internal sealed class ClinicalPipelineHostSlice : IKernelHostSlice
{
    public int Order => 30;

    public void ConfigureServices(KernelHostContext context)
    {
        var services = context.Services;
        services
            .AddKernelActivityProjection()
            .AddKernelActivityStream()
            .AddKernelSimulationInputs()
            .AddKernelSimulation()
            .AddKernelStandardsPersistence()
            .AddKernelStandards()
            .AddKernelValidationPersistence()
            .AddKernelValidation()
            .AddKernelWorkQueues()
            .AddCadenceRules()
            .AddCadenceCollectionValidation()
            .AddCadenceStandards()
            .AddKernelCommandPipeline()
            .AddKernelInProcessEvents()
            .AddKernelEventConsumer<PublishScopeLockEventsConsumer>(PublishScopeLockEventsConsumer.Name)
            .AddKernelBackgroundJobs()
            .AddKernelApiEndpointSlices();

        services.AddScoped<ServiceActorScope>();
        services.AddScoped<ICurrentActor, ClaimsCurrentActor>();
        services.AddSingleton<IKernelChangeReason, SignedChangeReason>();
        services.AddScoped<IKernelReadAccess, KernelReadAccess>();
        services.AddSingleton<IProtocolDesignImporter, ProtocolDesignImporterService>();
        services.AddSingleton<IProtocolFormCompiler, ProtocolFormCompiler>();
        services.AddKernelGrantVisibility();
    }

    public void MapEndpoints(WebApplication app)
    {
        app.MapKernelRuntimeOperations();
        app.MapKernelApiSlices();
    }
}
