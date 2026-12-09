using System;
using System.Security.Cryptography;
using System.Text;

using Cadence.Kernel;

namespace Cadence.Modules.Intelligence.Evaluation.Runs;

/// <summary>
/// Proves to <c>RecordEvaluationRun</c> that a record marked server-executed was written by this process's own
/// evaluation runner (ADR-2634 §4.4). The runner seals the record's content hash and tenant with an HMAC under a key
/// drawn at start-up and held only in memory; the command handler admits origin <c>server</c> only with a seal that
/// verifies. A command built elsewhere (a client, a deserialized proposal, another process) cannot produce one, so a
/// forged record can never be stored as server-executed. The seal is checked once, when the run is stored; afterwards
/// the stored origin, the server execution statement inside the hashed record and the kernel audit chain carry it.
/// </summary>
public sealed class ServerEvaluationSeal
{
    private readonly byte[] _key = RandomNumberGenerator.GetBytes(32);

    /// <summary>The seal over <paramref name="recordHash"/> in <paramref name="tenant"/>.</summary>
    public string Seal(TenantId tenant, string recordHash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(recordHash);
        return Convert.ToHexStringLower(HMACSHA256.HashData(_key, Payload(tenant, recordHash)));
    }

    /// <summary>True when <paramref name="seal"/> is this process's seal over <paramref name="recordHash"/> in <paramref name="tenant"/>.</summary>
    public bool Verify(TenantId tenant, string recordHash, string? seal)
    {
        if (string.IsNullOrWhiteSpace(seal) || string.IsNullOrWhiteSpace(recordHash))
        {
            return false;
        }

        byte[] given;
        try
        {
            given = Convert.FromHexString(seal);
        }
        catch (FormatException)
        {
            return false;
        }

        var expected = HMACSHA256.HashData(_key, Payload(tenant, recordHash));
        return CryptographicOperations.FixedTimeEquals(expected, given);
    }

    private static byte[] Payload(TenantId tenant, string recordHash) =>
        Encoding.UTF8.GetBytes($"intelligence.EvaluationRun.server:{tenant.Value:D}:{recordHash}");
}
