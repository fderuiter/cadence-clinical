using System;
using System.Security.Cryptography;

using Cadence.Kernel.Application.Identity;
using Cadence.Kernel.Persistence;

using Microsoft.Extensions.Hosting;

namespace Cadence.Kernel.Host.Composition;

/// <summary>Host slice configuring IdentityVault key material, persistence, and patient identity stewardship.</summary>
internal sealed class IdentityVaultHostSlice : IKernelHostSlice
{
    public int Order => 20;

    public void ConfigureServices(KernelHostContext context)
    {
        string vaultMasterKeyBase64 = context.Configuration["IDENTITY_VAULT_MASTER_KEY_BASE64"]
            ?? string.Empty;
        if (string.IsNullOrWhiteSpace(vaultMasterKeyBase64))
        {
            if (context.Environment.IsDevelopment() || context.Environment.IsEnvironment("Testing"))
            {
                vaultMasterKeyBase64 = Convert.ToBase64String(
                    SHA256.HashData("cadence-dev-identity-vault-master-key-v1"u8));
            }
            else
            {
                throw new InvalidOperationException(
                    "IDENTITY_VAULT_MASTER_KEY_BASE64 must be configured in non-Development environments to enable the IdentityVault.");
            }
        }

        string? vaultRegion = context.Configuration["IDENTITY_VAULT_REGION"];

        context.Services
            .AddKernelIdentityVault()
            .AddKernelIdentityVaultPersistence(vaultMasterKeyBase64.Trim(), vaultRegion)
            .AddKernelPatientIdentityStewardship();
    }
}
