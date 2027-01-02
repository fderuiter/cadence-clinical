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

        group.MapGet("/audit/verify", async (
                HttpContext httpContext,
                IGxPScopeGuard scopeGuard,
                IGxPDurableAuditVerifier auditVerifier,
                string? entityName,
                CancellationToken cancellationToken) =>
            {
                GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
                GxPDurableAuditVerificationResult result = await auditVerifier
                    .VerifyAsync(caller.TenantId, entityName, cancellationToken)
                    .ConfigureAwait(false);
                return TypedResults.Ok(result);
            })
            .WithName("VerifyCoreAuditChain")
            .WithSummary("Verifies cryptographic integrity of the caller's durable PostgreSQL Merkle audit chain.")
            .RequireGxPCapability("core.audit.verify");

        group.MapGet("/audit/integrity", async (
                HttpContext httpContext,
                IGxPScopeGuard scopeGuard,
                IGxPDurableAuditVerifier auditVerifier,
                string? entityName,
                CancellationToken cancellationToken) =>
            {
                GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
                GxPDurableAuditVerificationResult result = await auditVerifier
                    .VerifyAsync(caller.TenantId, entityName, cancellationToken)
                    .ConfigureAwait(false);
                return TypedResults.Ok(new CoreAuditIntegrityResponse(
                    result.Verified,
                    result.Status,
                    result.Message,
                    result.VerifiedCount,
                    result.LatestSealSequence,
                    result.MerkleRootSha256,
                    result.VerifiedAtUtc,
                    result.BrokenAtSequence,
                    result.FailureReason,
                    result.KernelEntriesVerified,
                    result.AssureEntriesVerified,
                    result.SchemaResults));
            })
            .WithName("GetCoreAuditIntegrity")
            .WithSummary("Verifies cryptographic integrity of the caller's durable PostgreSQL audit ledger and Kernel seals.")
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

        group.MapPost("/authority/evaluate", async (
                HttpContext httpContext,
                IGxPScopeGuard scopeGuard,
                IGxPAuthorityEvaluator evaluator,
                CoreAuthorityBatchEvaluateRequest request,
                CancellationToken cancellationToken) =>
            {
                GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
                var results = new System.Collections.Generic.Dictionary<string, bool>(System.StringComparer.Ordinal);
                if (request.Capabilities is not null)
                {
                    int evaluatedCount = 0;
                    foreach (string rawCapability in request.Capabilities)
                    {
                        if (string.IsNullOrWhiteSpace(rawCapability))
                        {
                            continue;
                        }

                        string capability = rawCapability.Trim();
                        if (results.ContainsKey(capability))
                        {
                            continue;
                        }

                        if (++evaluatedCount > 64)
                        {
                            break;
                        }

                        bool permitted = await evaluator
                            .IsAuthorizedAsync(caller, capability, request.ScopeKey, cancellationToken)
                            .ConfigureAwait(false);
                        results[capability] = permitted;
                    }
                }

                return TypedResults.Ok(new CoreAuthorityBatchEvaluateResponse(
                    caller.ActorId,
                    caller.TenantId.ToString(),
                    request.ScopeKey,
                    results));
            })
            .WithName("EvaluateCoreAuthorityBatch")
            .WithSummary("Evaluates a bounded batch of GxP capabilities for the authenticated caller within an optional scope.")
            .RequireGxPCapability("core.authority.read");

        endpoints.MapCoreEnrollmentEndpoints();
        endpoints.MapCoreOperationsEndpoints();
        endpoints.MapCoreSignatureReceiptEndpoints();
        endpoints.MapCoreTelemetryEndpoints();

        return endpoints;
    }

    private sealed record CoreModulesResponse(System.Collections.Generic.IReadOnlyList<GxPModuleDescriptor> Modules);

    private sealed record CoreAuditIntegrityResponse(
        bool Verified,
        string Status,
        string Message,
        long VerifiedCount,
        long LatestSealSequence,
        string MerkleRootSha256,
        System.DateTimeOffset VerifiedAtUtc,
        long? BrokenAtSequence,
        string? FailureReason,
        long KernelEntriesVerified,
        long AssureEntriesVerified,
        System.Collections.Generic.IReadOnlyList<GxPSchemaAuditVerificationResult>? SchemaResults = null);

    private sealed record CoreAuthorityCheckResponse(
        string ActorId,
        string TenantCode,
        string Capability,
        string? ScopeKey,
        bool Permitted);

    private sealed record CoreAuthorityBatchEvaluateRequest(
        System.Collections.Generic.IReadOnlyList<string> Capabilities,
        string? ScopeKey = null);

    private sealed record CoreAuthorityBatchEvaluateResponse(
        string ActorId,
        string TenantCode,
        string? ScopeKey,
        System.Collections.Generic.IReadOnlyDictionary<string, bool> Capabilities);
}
