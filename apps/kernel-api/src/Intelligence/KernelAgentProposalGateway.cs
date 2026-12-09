using System;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Commands;
using Cadence.Modules.Intelligence.Grounding;
using Cadence.Modules.Intelligence.Tools;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Cadence.Kernel.Host.Intelligence;

/// <summary>
/// The kernel host's side of <see cref="IAgentProposalGateway"/> (ADR-2633, K-AI-1, K-AI-6): sends an agent's
/// <see cref="Propose"/> through the kernel command pipeline as the run's agent acting for its requester, in a DI scope
/// of its own so the request's caller identity is never the proposer. The pipeline then authorizes the Propose verb
/// against both the agent's and the person's grants, refuses objects either may not see, and records the model id
/// (K-PROV-3). Nothing else is ever sent here: a person approves the proposal before anything executes.
/// </summary>
internal sealed class KernelAgentProposalGateway(IServiceScopeFactory scopes) : IAgentProposalGateway
{
    /// <inheritdoc />
    public async Task<CommandResult<ProposalState>> ProposeAsync(AgentPrincipal principal, Propose command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(command);
        if (command.TenantId != principal.Tenant)
        {
            // A run is bound to one tenant; a proposal for another is never the agent's to make (K-SCOPE-1).
            return KernelErrors.AuthorizationDenied.WithMessage("The proposal names a tenant other than the agent run's.");
        }

        if (principal.Agent.Kind != ActorKind.AutomationAgent || principal.Requester.Kind != ActorKind.Person)
        {
            return KernelErrors.ActorUnresolved.WithMessage("An agent proposal is sent only as an automation agent acting for a person (K-AI-6).");
        }

        if (string.IsNullOrWhiteSpace(command.ModelId))
        {
            return KernelErrors.CommandInvalid.WithMessage("An agent proposal names the model that produced it (K-PROV-3).");
        }

        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ServiceActorScope>().Actor = principal.Acting;
        return await scope.ServiceProvider.GetRequiredService<IKernelCommandSender>()
            .SendAsync(command, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
    }
}

/// <summary>Registers the kernel host's agent proposal gateway.</summary>
public static class KernelAgentProposalGatewayServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="IAgentProposalGateway"/> so a governed agent run's single write, a kernel Proposal, goes
    /// through the host's kernel pipeline as the agent acting for the requester.
    /// </summary>
    /// <param name="services">The host's services.</param>
    public static IServiceCollection AddKernelAgentProposalGateway(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddScoped<IAgentProposalGateway, KernelAgentProposalGateway>();
        return services;
    }
}
