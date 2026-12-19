using System;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Tenancy;

namespace Cadence.Kernel.Application.Execution;

/// <summary>Enforces contracted participant count limits on <see cref="RegisterParticipant"/>.</summary>
internal sealed class RegisterParticipantScopingRule(ISubscriptionScopingUsageReader? usageReader = null)
    : CommandScopingRuleBase<RegisterParticipant>
{
    public override async Task<string?> CheckAsync(
        RegisterParticipant command,
        DateTimeOffset recordedAt,
        SubscriptionScoping scoping,
        CancellationToken cancellationToken)
    {
        if (usageReader is null)
        {
            return null;
        }

        int currentParticipants = await usageReader
            .CountParticipantsAsync(command.TenantId, command.ParticipantId, cancellationToken)
            .ConfigureAwait(false);
        if (currentParticipants >= scoping.ParticipantCount)
        {
            return $"The workspace subscription allows at most {scoping.ParticipantCount} participant(s), and {currentParticipants} already exist.";
        }

        return null;
    }
}
