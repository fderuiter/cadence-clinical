using Cadence.Kernel.Application.WorkQueues;
using Cadence.Kernel.Lineage;
using Cadence.Kernel.Persistence.Lineage;
using Cadence.Kernel.Persistence.WorkQueues;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Recovery;
using Cadence.Kernel.Runtime;
using Cadence.Kernel.Time;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Cadence.Kernel.Persistence.Runtime;

/// <summary>Persistence slice for runtime readiness, work-queue item sources, and lineage read/orphan services.</summary>
internal sealed class RuntimeAndReadModelsPersistenceSlice : IKernelPersistenceSlice
{
    public int Order => 60;

    public void Register(IServiceCollection services, string connectionString)
    {
        services.TryAddSingleton(sp =>
            new KernelDatabaseReadinessDependency(
                connectionString,
                sp.GetService<IClock>() ?? SystemClock.Instance,
                sp.GetService<IKernelWriteAuthorityGuard>()));
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IOperationFamilyReadinessDependency, KernelDatabaseReadinessDependency>(
                sp => sp.GetRequiredService<KernelDatabaseReadinessDependency>()));
        services.TryAddSingleton<IOperationFamilyRequalificationLatchStore>(sp =>
            new PostgresOperationFamilyRequalificationLatchStore(
                connectionString,
                sp.GetService<IClock>() ?? SystemClock.Instance));
        services.TryAddSingleton<IOperationFamilyReadinessEvaluator>(sp =>
            new KernelOperationFamilyReadinessEvaluator(
                sp.GetServices<IOperationFamilyReadinessDependency>(),
                sp.GetService<IClock>() ?? SystemClock.Instance,
                sp.GetService<RuntimeHostIdentity>(),
                sp.GetService<IOperationFamilyRequalificationLatchStore>()));

        services.TryAddSingleton<IWorkQueueDefinitions, KernelWorkQueueDefinitions>();
        services.TryAddSingleton<IWorkItemBlindingMask, KernelWorkItemBlindingMask>();
        services.TryAddSingleton<IWorkItemTargetResolver, KernelWorkItemTargetResolver>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IWorkItemSource, ProtocolVersionsInReviewSource>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IWorkItemSource, QueriesOpenSource>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IWorkItemSource, QueriesAnsweredSource>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IWorkItemSource, ValidationFindingsOpenSource>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IWorkItemSource, FormsAwaitingSignatureSource>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IWorkItemSource, ObservationsAwaitingVerificationSource>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IWorkItemSource, ObservationsAwaitingReviewSource>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IWorkItemSource, ProposalsPendingSource>());

        // Lineage reads need the host's INodeVisibility (ADR-2471); none is registered here, so resolving
        // IKernelLineage in a host that has not decided visibility fails instead of showing every object.
        services.TryAddSingleton<KernelLineageStore>();
        services.TryAddSingleton<IKernelLineage>(sp => sp.GetRequiredService<KernelLineageStore>());
        services.TryAddSingleton<IAmendmentImpact, KernelAmendmentImpact>();
        services.TryAddSingleton<ILineageOrphanSink, LoggingLineageOrphanSink>();
        services.TryAddSingleton<KernelLineageOrphanCheck>();
    }
}
