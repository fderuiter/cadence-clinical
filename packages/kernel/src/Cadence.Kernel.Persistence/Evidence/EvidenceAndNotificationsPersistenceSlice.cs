using Cadence.Kernel.Application.Notifications;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Exports;
using Cadence.Kernel.Notifications;
using Cadence.Kernel.Persistence.Commands;
using Cadence.Kernel.Persistence.Notifications;
using Cadence.Kernel.Persistence.Outbox;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Cadence.Kernel.Persistence.Evidence;

/// <summary>Persistence slice for observations, collection instances, locks, biostat exports, and clinical notifications.</summary>
internal sealed class EvidenceAndNotificationsPersistenceSlice : IKernelPersistenceSlice
{
    public int Order => 40;

    public void Register(IServiceCollection services, string connectionString)
    {
        services.TryAddScoped<IObservationRecords, KernelObservationRecords>();
        services.TryAddScoped<ICollectionInstanceRecords, KernelCollectionInstanceRecords>();
        services.TryAddSingleton<ILockRecords, KernelLockRecords>();
        services.TryAddSingleton<IKernelExportReader, KernelExportReader>();
        services.TryAddSingleton<IExportSignatureSidecarStore, PostgresExportSignatureSidecarStore>();
        services.TryAddSingleton<INotificationChannelProfileProvider, DefaultNotificationChannelProfileProvider>();
        services.TryAddSingleton<IClinicalNotificationSubscriptionStore, KernelClinicalNotificationSubscriptionStore>();
        services.TryAddSingleton<IEligibleNotificationStore, KernelEligibleNotificationStore>();
        services.TryAddSingleton<INotificationChannelDispatcher, DefaultNotificationChannelDispatcher>();
        services.TryAddSingleton<KernelNotificationDispatcher>();
        services.TryAddSingleton<IOutboxQuarantineService, KernelOutboxQuarantineService>();
        services.TryAddScoped<IClinicalNotificationMatcher, ClinicalNotificationMatcher>();

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IKernelTransactionCommitParticipant, BiostatExportAuditParticipant>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IKernelTransactionCommitParticipant, LockCertificateParticipant>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IKernelMultiAggregateRule, FormSaveMultiAggregateRule>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IKernelMultiAggregateRule, ObservationGroupMultiAggregateRule>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IKernelMultiAggregateRule, ModuleQueryAssertionMultiAggregateRule>());
    }
}
