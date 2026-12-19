using Cadence.Kernel.Governance;
using Cadence.Kernel.Persistence.Commands;
using Cadence.Kernel.Persistence.Governance;
using Cadence.Kernel.Persistence.IdentityVault;
using Cadence.Kernel.Persistence.Runtime;
using Cadence.Kernel.Runtime;
using Cadence.Kernel.Tenancy;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Cadence.Kernel.Persistence.Tenancy;

/// <summary>Persistence slice for tenancy, entitlements, legal holds, governance guards, and IdentityVault staging.</summary>
internal sealed class TenancyAndGovernancePersistenceSlice : IKernelPersistenceSlice
{
    public int Order => 50;

    public void Register(IServiceCollection services, string connectionString)
    {
        services.TryAddSingleton<ITenantDirectory, KernelTenantDirectory>();
        services.TryAddSingleton<ISubjectTenantBindingProbe, KernelSubjectTenantBindingProbe>();
        services.TryAddSingleton<ITenantMembershipReader, KernelTenantMembershipReader>();
        services.TryAddSingleton<ITenantResidencyReader, KernelTenantResidencyReader>();
        services.TryAddSingleton<ITenantEntitlementReader, KernelTenantEntitlementReader>();
        services.TryAddSingleton<ISubscriptionScopingUsageReader, KernelSubscriptionScopingUsageReader>();
        services.TryAddSingleton<KernelLegalHoldGuard>();
        services.TryAddSingleton<ILegalHoldGuard>(sp => sp.GetRequiredService<KernelLegalHoldGuard>());
        services.TryAddSingleton<ILegalHoldRegistry>(sp => sp.GetRequiredService<KernelLegalHoldGuard>());
        services.TryAddSingleton<ISecretBindingReachabilityChecker, ConfigurationSecretBindingReachabilityChecker>();
        services.TryAddSingleton<IConfigurationActivationGuard, KernelConfigurationActivationGuard>();
        services.TryAddSingleton<IDestructiveDispositionGuard, KernelDestructiveDispositionGuard>();
        services.TryAddSingleton<IVersionOverlapEnvelopeValidator>(VersionOverlapEnvelopeValidator.Instance);
        services.TryAddSingleton<IReleasePromotionLedger, KernelReleasePromotionLedger>();
        services.TryAddSingleton<IOperationalIncidentLog, KernelOperationalIncidentLog>();

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IKernelTransactionCommitParticipant, IdentityVaultCommitParticipant>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IKernelTransactionCommitParticipant, LegalHoldCommitParticipant>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IKernelSqlErrorClassifier, IdentityVaultSqlErrorClassifier>());
    }
}
