using System;

using Cadence.Core.GxP.Commands;
using Cadence.Core.GxP.Execution;
using Cadence.Core.GxP.Security;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Cadence.Core.GxP.Capabilities;

/// <summary>
/// Registers Core GxP authority store/evaluator/mutation defaults and subject enrollment command handlers.
/// </summary>
internal sealed class AuthorityAndEnrollmentCapabilityRegistrar : ICoreGxPCapabilityRegistrar
{
    public int Order => 200;

    public void RegisterServices(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton<IGxPAuthorityStore, InMemoryGxPAuthorityStore>();
        services.TryAddSingleton<IGxPAuthorityEvaluator, DefaultGxPAuthorityEvaluator>();
        services.TryAddScoped<IGxPAuthorityMutationPort, AuthorityStoreGxPAuthorityMutationPort>();
        services.TryAddSingleton<IGxPEnrollmentService, InMemoryGxPEnrollmentService>();
        services.TryAddScoped<IGxPCommandHandler<ScreenEnrollmentCommand, GxPEnrollmentRecord>, ScreenEnrollmentCommandHandler>();
        services.TryAddScoped<IGxPCommandHandler<ChangeEnrollmentStatusCommand, GxPEnrollmentRecord>, ChangeEnrollmentStatusCommandHandler>();
    }
}
