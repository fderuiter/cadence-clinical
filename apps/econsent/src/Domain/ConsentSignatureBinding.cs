using System;
using System.Security.Cryptography;
using System.Text;

namespace Cadence.Apps.Econsent.Domain;

/// <summary>
/// Binds a captured e-signature to the content it signed (21 CFR 11.70 signature/record linking) without keeping the
/// raw capture. The binding is SHA-256 over the UTF-8 bytes of
/// <c>"cadence.econsent.signature-binding.v1\n" + documentDigestSha256 + "\n" + signatureData[\n + livenessTokenHash]</c>, lowercase hex.
/// Migration <c>ProtectSignerEmailAndBindSignatureData</c> computes the same value in SQL for existing rows.
/// </summary>
public static class ConsentSignatureBinding
{
    /// <summary>Domain-separation label; change it (and the version suffix) if the input layout ever changes.</summary>
    public const string Label = "cadence.econsent.signature-binding.v1";

    /// <summary>Returns the lowercase hex SHA-256 binding of <paramref name="signatureData"/> to the document digest and optional liveness token hash.</summary>
    public static string Compute(string? documentDigestSha256, string signatureData, string? livenessTokenHash = null)
    {
        ArgumentNullException.ThrowIfNull(signatureData);
        string input = string.IsNullOrWhiteSpace(livenessTokenHash)
            ? $"{Label}\n{documentDigestSha256 ?? string.Empty}\n{signatureData}"
            : $"{Label}\n{documentDigestSha256 ?? string.Empty}\n{signatureData}\n{livenessTokenHash}";
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(input)));
    }

    /// <summary>
    /// True when <paramref name="signatureData"/> and <paramref name="documentDigestSha256"/> reproduce the stored
    /// <paramref name="bindingSha256"/>. Compares in constant time.
    /// </summary>
    public static bool Matches(string? bindingSha256, string? documentDigestSha256, string signatureData, string? livenessTokenHash = null)
    {
        if (bindingSha256 is null)
        {
            return false;
        }

        byte[] expected = Encoding.ASCII.GetBytes(Compute(documentDigestSha256, signatureData, livenessTokenHash));
        byte[] actual = Encoding.ASCII.GetBytes(bindingSha256.ToLowerInvariant());
        return CryptographicOperations.FixedTimeEquals(expected, actual);
    }
}
