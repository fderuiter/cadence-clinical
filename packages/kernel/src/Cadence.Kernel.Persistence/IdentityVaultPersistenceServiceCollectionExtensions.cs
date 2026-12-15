using System;
using System.Security.Cryptography;

using Cadence.Kernel.Application.Identity;
using Cadence.Kernel.Persistence.IdentityVault;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Cadence.Kernel.Persistence;

/// <summary>Registers IdentityVault persistence.</summary>
public static class IdentityVaultPersistenceServiceCollectionExtensions
{
    /// <summary>
    /// Registers the vault store and the local key hierarchy (ADR-2458). Call after <c>AddKernelPersistence</c>, together
    /// with <c>AddKernelIdentityVault</c>. There is no default key: a host without one does not register the vault.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="masterKeyBase64">The 256-bit master key, base64-encoded, from the host's secret store.</param>
    /// <param name="region">The residency region this deployment serves, such as <c>EU</c>, or null for none.</param>
    public static IServiceCollection AddKernelIdentityVaultPersistence(this IServiceCollection services, string masterKeyBase64, string? region)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(masterKeyBase64);
        byte[] master;
        try
        {
            master = Convert.FromBase64String(masterKeyBase64);
        }
        catch (FormatException ex)
        {
            throw new ArgumentException("The IdentityVault master key is not base64.", nameof(masterKeyBase64), ex);
        }

        var provider = new LocalVaultKeyProvider(master, region);
        CryptographicOperations.ZeroMemory(master);
        services.TryAddSingleton<IVaultKeyProvider>(provider);
        services.TryAddSingleton<IIdentityVaultStore, KernelIdentityVaultStore>();
        services.TryAddSingleton<Cadence.Kernel.Identity.IPrivacyGovernanceStore, KernelPrivacyGovernanceStore>();
        return services;
    }

    /// <summary>
    /// Registers the PostgreSQL-backed patient identity stewardship store, read store, and application service
    /// (<c>WORK-FEAT-739..745</c>). Call after <c>AddKernelIdentityVault</c> and <c>AddKernelIdentityVaultPersistence</c>.
    /// </summary>
    public static IServiceCollection AddKernelPatientIdentityStewardship(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<KernelPatientIdentityStewardshipStore>();
        services.TryAddSingleton<IPatientIdentityReadStore>(sp => sp.GetRequiredService<KernelPatientIdentityStewardshipStore>());
        services.TryAddSingleton<IPatientIdentityStewardshipStore>(sp => sp.GetRequiredService<KernelPatientIdentityStewardshipStore>());
        services.TryAddScoped<PatientIdentityStewardshipService>();
        return services;
    }
}
