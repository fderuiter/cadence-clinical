using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Application.Identity;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Persistence.Authorization;
using Cadence.Kernel.Persistence.Commands;
using Cadence.Kernel.Persistence.Evidence;
using Cadence.Kernel.Persistence.Trust;
using Cadence.Kernel.Trust;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Cadence.Kernel.Persistence.Audit;

/// <summary>Persistence slice for Merkle audit chain verification/sealing, attestations, authority control plane, and signature enlistment.</summary>
internal sealed class AuditAndTrustPersistenceSlice : IKernelPersistenceSlice
{
    public int Order => 20;

    public void Register(IServiceCollection services, string connectionString)
    {
        services.TryAddSingleton<KernelAuditChainVerifier>();
        services.TryAddSingleton<IKernelAuditChainInspectionService, KernelAuditChainInspectionService>();
        services.TryAddSingleton<IAttestationVerifier, KernelAttestationVerifier>();
        services.TryAddSingleton<IKernelTrustReader, KernelTrustReader>();
        services.TryAddSingleton<IKernelAuthorityControlPlane, KernelAuthorityControlPlane>();
        services.TryAddSingleton<IAccountSecurityStore, KernelAccountSecurityStore>();
        services.TryAddSingleton<IAuthorityStore, KernelAuthorityStore>();
        services.TryAddScoped<IAuditEvidenceReader, KernelAuditEvidenceReader>();
        services.TryAddSingleton<KernelAuditChainSealer>();
        services.TryAddSingleton<IAuditCheckpointReader, KernelAuditCheckpointReader>();
        services.TryAddSingleton<IAuditCheckpointCustodySink, LoggingAuditCheckpointCustodySink>();

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IKernelTransactionCommitParticipant, SigTokenCommitParticipant>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IKernelMultiAggregateRule, SignedLockAssertionMultiAggregateRule>());
    }
}
