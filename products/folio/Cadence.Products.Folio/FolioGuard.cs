using System;
using System.Security.Cryptography;
using System.Text;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;

namespace Cadence.Products.Folio;

internal static class FolioGuard
{
    public static void ValidateCallerAndTenant(GxPCallerContext caller, ClinicalTenantId tenantKey, string reasonForChange)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (string.IsNullOrWhiteSpace(caller.ActorId)
            || string.Equals(caller.ActorId.Trim(), "system", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Caller must carry a non-empty authenticated ActorId and never 'system'.", nameof(caller));
        }

        if (tenantKey.IsEmpty)
        {
            throw new ArgumentException("TenantKey must be non-empty.", nameof(tenantKey));
        }

        if (caller.TenantId != tenantKey)
        {
            throw new UnauthorizedAccessException("Caller tenant scope does not match the requested Folio tenant.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(reasonForChange);
    }

    public static string ComputeSha256(string input)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexStringLower(hash);
    }
}
