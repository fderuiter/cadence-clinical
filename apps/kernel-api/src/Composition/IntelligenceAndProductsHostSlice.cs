using System.Collections.Generic;

using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Host.Intelligence;
using Cadence.Modules.Intelligence;
using Cadence.Modules.Intelligence.Grounding;
using Cadence.Modules.Intelligence.Mcp;
using Cadence.Modules.Intelligence.Tools;
using Cadence.Products.Folio.Ecrf;
using Cadence.Security.Authentication;
using Cadence.Security.DependencyInjection;

using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Cadence.Kernel.Host.Composition;

/// <summary>Host slice registering the Intelligence AI module, Folio eCRF product module, and MCP server.</summary>
internal sealed class IntelligenceAndProductsHostSlice : IKernelHostSlice, IKernelPlatformOperatorContributor
{
    public int Order => 50;

    public IEnumerable<string> GetPlatformOperators(
        IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        yield return KernelAuthorityOptions.AgentPlanOperator.Id;
    }

    public void ConfigureServices(KernelHostContext context)
    {
        var services = context.Services;
        services.AddCadenceBiometricLiveness();
        services.AddCadenceIntelligenceModule(context.Configuration, context.Environment, context.ConnectionString);
        services.AddCadenceFolioEcrfModule(context.ConnectionString);
        services.AddIntelligenceTools().AddIntelligenceMcp();
        services.AddKernelPlanArtifactStore().AddKernelAgentProposalGateway().AddIntelligenceProposalWriter();
    }

    public void MapEndpoints(WebApplication app)
    {
        app.MapIntelligenceModule();
        app.MapFolioEcrfModule();
        app.MapIntelligenceMcp();
    }
}
