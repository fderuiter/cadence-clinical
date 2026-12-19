using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Tenancy;

namespace Cadence.Kernel.Application.Execution;

/// <summary>Enforces contracted study phase and active-study count limits on <see cref="RegisterStudy"/>.</summary>
internal sealed class RegisterStudyScopingRule(ISubscriptionScopingUsageReader? usageReader = null)
    : CommandScopingRuleBase<RegisterStudy>
{
    public override async Task<string?> CheckAsync(
        RegisterStudy command,
        DateTimeOffset recordedAt,
        SubscriptionScoping scoping,
        CancellationToken cancellationToken)
    {
        string trimmedPhase = command.Phase?.Trim() ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(trimmedPhase)
            && !string.Equals(trimmedPhase, scoping.StudyPhase, StringComparison.OrdinalIgnoreCase))
        {
            return $"Study phase '{trimmedPhase}' does not match the workspace subscription's contracted phase ('{scoping.StudyPhase}').";
        }

        if (usageReader is not null)
        {
            int currentStudies = await usageReader
                .CountStudiesAsync(command.TenantId, command.StudyId, cancellationToken)
                .ConfigureAwait(false);
            if (currentStudies >= scoping.ActiveStudyCount)
            {
                return $"The workspace subscription allows at most {scoping.ActiveStudyCount} active study(ies), and {currentStudies} already exist.";
            }
        }

        return null;
    }
}

/// <summary>Enforces contracted study phase and active-study count limits on <see cref="RegisterStudyWithInitialProtocol"/>.</summary>
internal sealed class RegisterStudyWithInitialProtocolScopingRule(ISubscriptionScopingUsageReader? usageReader = null)
    : CommandScopingRuleBase<RegisterStudyWithInitialProtocol>
{
    public override async Task<string?> CheckAsync(
        RegisterStudyWithInitialProtocol command,
        DateTimeOffset recordedAt,
        SubscriptionScoping scoping,
        CancellationToken cancellationToken)
    {
        string trimmedPhase = command.Phase?.Trim() ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(trimmedPhase)
            && !string.Equals(trimmedPhase, scoping.StudyPhase, StringComparison.OrdinalIgnoreCase))
        {
            return $"Study phase '{trimmedPhase}' does not match the workspace subscription's contracted phase ('{scoping.StudyPhase}').";
        }

        if (usageReader is not null)
        {
            int currentStudies = await usageReader
                .CountStudiesAsync(command.TenantId, command.StudyId, cancellationToken)
                .ConfigureAwait(false);
            if (currentStudies >= scoping.ActiveStudyCount)
            {
                return $"The workspace subscription allows at most {scoping.ActiveStudyCount} active study(ies), and {currentStudies} already exist.";
            }
        }

        return null;
    }
}

/// <summary>Enforces contracted country and site count limits on <see cref="RegisterSite"/>.</summary>
internal sealed class RegisterSiteScopingRule(ISubscriptionScopingUsageReader? usageReader = null)
    : CommandScopingRuleBase<RegisterSite>
{
    public override async Task<string?> CheckAsync(
        RegisterSite command,
        DateTimeOffset recordedAt,
        SubscriptionScoping scoping,
        CancellationToken cancellationToken)
    {
        string trimmedCountry = command.Country?.Trim() ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(trimmedCountry)
            && !scoping.Countries.Any(c => string.Equals(c, trimmedCountry, StringComparison.OrdinalIgnoreCase)))
        {
            return $"Country '{trimmedCountry}' is outside the workspace subscription's contracted countries ({string.Join(", ", scoping.Countries)}).";
        }

        if (usageReader is not null)
        {
            int currentSites = await usageReader
                .CountSitesAsync(command.TenantId, command.SiteId, cancellationToken)
                .ConfigureAwait(false);
            if (currentSites >= scoping.SiteCount)
            {
                return $"The workspace subscription allows at most {scoping.SiteCount} site(s), and {currentSites} already exist.";
            }
        }

        return null;
    }
}
