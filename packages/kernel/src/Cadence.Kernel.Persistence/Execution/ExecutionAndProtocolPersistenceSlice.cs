using Cadence.Kernel.Application.Execution;
using Cadence.Kernel.Application.Notifications;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Indicators;
using Cadence.Kernel.Intelligence;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Notifications;
using Cadence.Kernel.Persistence.Authorization;
using Cadence.Kernel.Persistence.Commands;
using Cadence.Kernel.Persistence.Indicators;
using Cadence.Kernel.Persistence.Intelligence;
using Cadence.Kernel.Persistence.Knowledge;
using Cadence.Kernel.Persistence.Protocol;
using Cadence.Kernel.Protocol;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Cadence.Kernel.Persistence.Execution;

/// <summary>Persistence slice for studies, enrollments, protocol versions, concepts, proposals, and effectivity.</summary>
internal sealed class ExecutionAndProtocolPersistenceSlice : IKernelPersistenceSlice
{
    public int Order => 30;

    public void Register(IServiceCollection services, string connectionString)
    {
        services.TryAddSingleton<IEnrollmentDirectory, KernelEnrollmentDirectory>();
        services.TryAddSingleton<IKernelEnrollmentReader, KernelEnrollmentReader>();
        services.TryAddSingleton<IKernelLegacyEnrollmentMigrator, KernelLegacyEnrollmentMigrator>();
        services.TryAddSingleton<IStudyDirectory, KernelStudyDirectory>();
        services.TryAddSingleton<IBlindedTreatmentClassifier>(BlindedTreatmentClassifier.Instance);
        services.TryAddSingleton<ILeadAlertRecipientDirectory, KernelLeadAlertRecipientDirectory>();
        services.TryAddSingleton<ProtocolDesignCache>(_ => ProtocolDesignCache.Shared);
        services.TryAddSingleton<IProtocolVersionReader, KernelProtocolVersionReader>();
        services.TryAddSingleton<IProposalReader, KernelProposalReader>();
        services.TryAddSingleton<IEffectivityReader, KernelEffectivityReader>();
        services.TryAddSingleton<IStudyGovernanceReader, KernelStudyGovernanceReader>();
        services.TryAddSingleton<IConceptRegistry, KernelConceptRegistry>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IIndicatorPopulationSource, EnrollmentPopulationSource>());

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IKernelTransactionCommitParticipant, ProtocolReopenCommitParticipant>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IKernelMultiAggregateRule, AtomicStudyRegistrationMultiAggregateRule>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IKernelMultiAggregateRule, CodeSystemVersionImportMultiAggregateRule>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IKernelMultiAggregateRule, StudyLockedProtocolImportMultiAggregateRule>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IKernelMultiAggregateRule, ProtocolApprovalSnapshotsMultiAggregateRule>());
    }
}
