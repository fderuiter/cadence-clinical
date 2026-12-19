using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Cadence.Kernel.Commands;

namespace Cadence.Kernel.Application.Commands;

/// <summary>
/// Supplies custom legacy (<see cref="IdempotencyDigestVersions.LegacyV0"/>) payload serialization for a specific
/// command type carried across the scoped idempotency migration.
/// </summary>
public interface ILegacyRequestHashProvider
{
    /// <summary>Returns <see langword="true"/> when this provider handles <paramref name="command"/>.</summary>
    bool CanHandle(ICommand command);

    /// <summary>Serializes <paramref name="command"/> into its legacy request-hash payload JSON.</summary>
    string SerializeLegacyPayload(ICommand command, JsonSerializerOptions jsonOptions);
}

/// <summary>
/// Computes pre-migration <see cref="IdempotencyDigestVersions.LegacyV0"/> SHA-256 request hashes using registered
/// <see cref="ILegacyRequestHashProvider"/> instances without hardcoding domain command types in the pipeline.
/// </summary>
internal static class LegacyRequestHashCalculator
{
    private static readonly Lazy<IReadOnlyList<ILegacyRequestHashProvider>> DiscoveredProviders = new(DiscoverProviders);

    /// <summary>Default providers discovered from <c>Cadence.Kernel.Application</c>.</summary>
    public static IReadOnlyList<ILegacyRequestHashProvider> DefaultProviders => DiscoveredProviders.Value;

    public static string Compute(
        ICommand command,
        Type commandType,
        ProposalId? proposal,
        JsonSerializerOptions jsonOptions,
        IEnumerable<ILegacyRequestHashProvider>? providers = null)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(commandType);
        ArgumentNullException.ThrowIfNull(jsonOptions);

        string? serializedPayload = null;
        foreach (var provider in providers ?? DefaultProviders)
        {
            if (provider.CanHandle(command))
            {
                serializedPayload = provider.SerializeLegacyPayload(command, jsonOptions);
                break;
            }
        }

        serializedPayload ??= JsonSerializer.Serialize(command, commandType, jsonOptions);

        var payload = commandType.FullName + "\n" + serializedPayload;
        if (proposal is { } executed)
        {
            payload += "\nproposal:" + executed;
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));
    }

    private static IReadOnlyList<ILegacyRequestHashProvider> DiscoverProviders() =>
        typeof(LegacyRequestHashCalculator).Assembly
            .GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false }
                && typeof(ILegacyRequestHashProvider).IsAssignableFrom(t)
                && t.GetConstructor(Type.EmptyTypes) is not null)
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .Select(t => (ILegacyRequestHashProvider)Activator.CreateInstance(t)!)
            .ToArray();
}
