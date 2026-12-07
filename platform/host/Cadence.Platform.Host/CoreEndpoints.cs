using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Execution;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Cadence.Platform.Host;

internal static class CoreEndpoints
{
    public static IEndpointRouteBuilder MapCorePlatformEndpoints(this IEndpointRouteBuilder endpoints)
    {
        RouteGroupBuilder group = endpoints.MapGroup("/api/v1/core")
            .WithTags("Core Platform");

        group.MapGet("/modules", (GxPModuleRegistry registry) =>
                TypedResults.Ok(new CoreModulesResponse(registry.Descriptors)))
            .WithName("ListPlatformModules")
            .WithSummary("Lists active Cadence product modules registered in the platform host.")
            .RequireGxPCapability("core.modules.read");

        group.MapGet("/audit/verify", (
                HttpContext httpContext,
                IGxPScopeGuard scopeGuard,
                IGxPMerkleAuditService auditService,
                string? entityName) =>
            {
                GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
                GxPAuditVerificationResult result = auditService.VerifyChain(caller.TenantId, entityName);
                return TypedResults.Ok(result);
            })
            .WithName("VerifyCoreAuditChain")
            .WithSummary("Verifies cryptographic integrity of the caller's tenant Merkle audit chain.")
            .RequireGxPCapability("core.audit.verify");

        group.MapGet("/audit/integrity", (
                HttpContext httpContext,
                IGxPScopeGuard scopeGuard,
                IGxPMerkleAuditService auditService,
                string? entityName) =>
            {
                GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
                GxPAuditVerificationResult result = auditService.VerifyChain(caller.TenantId, entityName);
                string message = result.IsValid
                    ? $"Verified {result.VerifiedCount} Merkle audit entries with intact sequential chaining."
                    : result.FailureReason ?? "Audit integrity check failed.";
                return TypedResults.Ok(new CoreAuditIntegrityResponse(
                    result.IsValid,
                    message,
                    result.VerifiedCount));
            })
            .WithName("GetCoreAuditIntegrity")
            .WithSummary("Verifies cryptographic integrity of the caller's tenant Merkle audit ledger.")
            .RequireGxPCapability("core.audit.verify");

        group.MapGet("/authority/check", async (
                HttpContext httpContext,
                IGxPScopeGuard scopeGuard,
                IGxPAuthorityEvaluator evaluator,
                string capability,
                string? scopeKey,
                CancellationToken cancellationToken) =>
            {
                GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
                bool permitted = await evaluator
                    .IsAuthorizedAsync(caller, capability, scopeKey, cancellationToken)
                    .ConfigureAwait(false);
                return TypedResults.Ok(new CoreAuthorityCheckResponse(
                    caller.ActorId,
                    caller.TenantId.ToString(),
                    capability,
                    scopeKey,
                    permitted));
            })
            .WithName("CheckCoreAuthority")
            .WithSummary("Evaluates whether the caller holds the specified GxP capability.")
            .RequireGxPCapability("core.authority.read");

        endpoints.MapCoreEnrollmentEndpoints();

        return endpoints;
    }

    private sealed record CoreModulesResponse(System.Collections.Generic.IReadOnlyList<GxPModuleDescriptor> Modules);

    private sealed record CoreAuditIntegrityResponse(
        bool Verified,
        string Message,
        int VerifiedCount);

    private sealed record CoreAuthorityCheckResponse(
        string ActorId,
        string TenantCode,
        string Capability,
        string? ScopeKey,
        bool Permitted);
}
