using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Modules;

using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Kernel.Application.Tenancy;

/// <summary>Self-registering command slice for tenant, organization, person, membership, and commercial commands.</summary>
internal sealed class TenancyCommandSlice : IKernelCommandSlice
{
    public void Register(IServiceCollection services)
    {
        services.AddTransient<ICommandHandler<ProvisionTenant, TenantId>, ProvisionTenantHandler>();
        services.AddTransient<ICommandHandler<RegisterOrganization, OrganizationId>, RegisterOrganizationHandler>();
        services.AddTransient<ICommandHandler<RegisterPerson, PersonId>, RegisterPersonHandler>();
        services.AddTransient<ICommandHandler<RegisterTenantMembership, TenantMembershipId>, RegisterTenantMembershipHandler>();
        services.AddKernelCommercialHandlers();
    }
}
