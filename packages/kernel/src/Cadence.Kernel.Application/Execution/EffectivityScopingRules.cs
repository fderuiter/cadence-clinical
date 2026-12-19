using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Tenancy;

namespace Cadence.Kernel.Application.Execution;

/// <summary>Enforces contracted country and study-duration horizon limits on <see cref="DeclareEffectivity"/>.</summary>
internal sealed class DeclareEffectivityScopingRule : CommandScopingRuleBase<DeclareEffectivity>
{
    public override Task<string?> CheckAsync(
        DeclareEffectivity command,
        DateTimeOffset recordedAt,
        SubscriptionScoping scoping,
        CancellationToken cancellationToken)
    {
        string trimmedCountry = command.Scope?.Country?.Trim() ?? string.Empty;
        if (scoping.Countries.Count > 0
            && !string.IsNullOrWhiteSpace(trimmedCountry)
            && !scoping.Countries.Any(c => string.Equals(c, trimmedCountry, StringComparison.OrdinalIgnoreCase)))
        {
            return Task.FromResult<string?>(
                $"Country '{trimmedCountry}' is outside the workspace subscription's contracted countries ({string.Join(", ", scoping.Countries)}).");
        }

        if ((command.DeclaredAt - recordedAt).TotalDays > scoping.StudyDurationMonths * 31.0)
        {
            return Task.FromResult<string?>(
                $"Effectivity horizon exceeds the workspace subscription's contracted study duration ({scoping.StudyDurationMonths} months).");
        }

        return Task.FromResult<string?>(null);
    }
}

/// <summary>Enforces contracted study-duration horizon limits on <see cref="ChangeEffectivityStatus"/>.</summary>
internal sealed class ChangeEffectivityStatusScopingRule : CommandScopingRuleBase<ChangeEffectivityStatus>
{
    public override Task<string?> CheckAsync(
        ChangeEffectivityStatus command,
        DateTimeOffset recordedAt,
        SubscriptionScoping scoping,
        CancellationToken cancellationToken)
    {
        if ((command.EffectiveAt - recordedAt).TotalDays > scoping.StudyDurationMonths * 31.0)
        {
            return Task.FromResult<string?>(
                $"Effectivity horizon exceeds the workspace subscription's contracted study duration ({scoping.StudyDurationMonths} months).");
        }

        return Task.FromResult<string?>(null);
    }
}
