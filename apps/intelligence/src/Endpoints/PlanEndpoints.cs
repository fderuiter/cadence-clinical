using System;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Navigation;
using Cadence.Kernel.References;
using Cadence.Modules.Intelligence.Application;
using Cadence.Modules.Intelligence.Grounding.PlanStore;
using Cadence.Modules.Intelligence.Tools.Kernel;
using Cadence.Security.DependencyInjection;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Cadence.Modules.Intelligence.Endpoints;

/// <summary>
/// The stored agent plan a Proposal points at, as a reviewer reads it (ADR-2633 §4.7, K-AI-4): <c>GET
/// /api/v1/ai/plans/{planRef}</c>. The plan is read through the tenant's Row-Level Security, its bytes are hashed again,
/// and every object it cites is masked and titled for the caller. A plan in another tenant answers as missing; a plan
/// whose study or artifact version the caller may not see is refused.
/// </summary>
public static class PlanEndpoints
{
    /// <summary>The plan route under the module's prefix.</summary>
    public const string Route = IntelligenceEndpoints.RoutePrefix + "/plans/{planRef}";

    /// <summary>Maps the plan read route.</summary>
    public static IEndpointRouteBuilder MapIntelligencePlans(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapGet(Route, GetPlanAsync)
            .RequireSignedInCaller("Reads one stored plan through tenant Row-Level Security, refuses a plan whose study or artifact version the caller may not see, and masks every cited object for the caller.")
            .AddEndpointFilter<KernelTenantFilter>()
            .WithTags("AI agents")
            .WithName("AiGetPlan")
            .WithSummary("A stored agent plan with its hash verified as read, its claims, citations and affected objects masked and titled for the caller, and dropped items by reason only.")
            .Produces<AgentPlanResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);
        return app;
    }

    internal static async Task<Results<Ok<AgentPlanResponse>, ProblemHttpResult>> GetPlanAsync(
        string planRef,
        HttpContext context,
        IAgentPlans plans,
        INodeVisibility visibility,
        IKernelNavigator navigator,
        ITaskConfigurationCatalog catalog,
        CancellationToken cancellationToken)
    {
        if (!NodeRef.TryParse(planRef, out var node) || node.Kind != NodeKinds.ArtifactVersion || node.Version is not null)
        {
            return TypedResults.Problem(
                title: "Invalid NodeRef",
                detail: $"'{planRef}' is not a plan NodeRef (artifact_version:<uuid>).",
                statusCode: StatusCodes.Status400BadRequest);
        }

        if (IntelligenceEndpoints.Caller(context.User) is not { } subject)
        {
            return TypedResults.Problem(title: "Sign in", detail: "Sign in to read a plan.", statusCode: StatusCodes.Status401Unauthorized);
        }

        var tenant = KernelRequestTenant.Get(context);
        var version = ArtifactVersionId.FromGuid(node.Id);
        if (await plans.FindAsync(tenant, version, cancellationToken).ConfigureAwait(false) is not { } plan)
        {
            return NotFound(node);
        }

        var reader = Actor.Person(subject);
        var study = NodeRef.For(plan.StudyId);
        var masks = await visibility.MaskAsync(tenant, reader, [study, node], cancellationToken).ConfigureAwait(false);
        if (masks.TryGetValue(study, out var studyMask) || masks.TryGetValue(node, out studyMask))
        {
            return TypedResults.Problem(
                title: "Not visible",
                detail: $"You may not see this plan ({ToolNodes.MaskName(studyMask)}).",
                statusCode: StatusCodes.Status403Forbidden);
        }

        var response = await AgentPlanView.BuildAsync(plan, reader, visibility, navigator, catalog, cancellationToken).ConfigureAwait(false);
        return TypedResults.Ok(response);
    }

    private static ProblemHttpResult NotFound(NodeRef node) =>
        TypedResults.Problem(title: "Not found", detail: $"{node} is not a stored plan in your tenant.", statusCode: StatusCodes.Status404NotFound);
}
