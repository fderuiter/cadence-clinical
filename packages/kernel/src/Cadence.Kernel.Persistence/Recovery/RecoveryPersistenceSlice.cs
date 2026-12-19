using Cadence.Kernel.Background;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Persistence.Background;
using Cadence.Kernel.Recovery;
using Cadence.Kernel.Time;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Cadence.Kernel.Persistence.Recovery;

/// <summary>Persistence slice for recovery, backup, write-authority fencing, product write receipts, and leader locking.</summary>
internal sealed class RecoveryPersistenceSlice : IKernelPersistenceSlice
{
    public int Order => 10;

    public void Register(IServiceCollection services, string connectionString)
    {
        services.TryAddSingleton<RecoverySigningOptions>();
        services.TryAddSingleton<RecoveryManifestSigner>();
        services.TryAddSingleton<IRecoveryScopeAuthorizer, RecoveryScopeAuthorizer>();
        services.TryAddSingleton<KernelWriteAuthorityGuard>();
        services.TryAddSingleton<IKernelWriteAuthorityGuard>(sp => sp.GetRequiredService<KernelWriteAuthorityGuard>());
        services.TryAddSingleton<PostgresProductWriteReceiptStore>(sp =>
            new PostgresProductWriteReceiptStore(
                sp.GetRequiredService<KernelConnectionString>(),
                sp.GetService<IClock>()));
        services.TryAddSingleton<IProductWriteReceiptWriter>(sp => sp.GetRequiredService<PostgresProductWriteReceiptStore>());
        services.TryAddSingleton<IProductWriteReceiptReader>(sp => sp.GetRequiredService<PostgresProductWriteReceiptStore>());
        services.TryAddSingleton<IKernelBackupCaptureService, KernelBackupCaptureService>();
        services.TryAddSingleton<IKernelRecoveryReconciler, KernelRecoveryReconciler>();
        services.TryAddSingleton<IKernelRecoveryActivationService, KernelRecoveryActivationService>();
        services.TryAddSingleton<KernelLeaderLock>();
        services.TryAddSingleton<IKernelLeaderLock>(sp => sp.GetRequiredService<KernelLeaderLock>());
    }
}
