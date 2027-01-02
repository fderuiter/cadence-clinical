using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Execution;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Security.DependencyInjection;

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
                if (string.IsNullOrWhiteSpace(caller.ActorId))
                {
                    return Results.StatusCode(StatusCodes.Status401Unauthorized);
                }

                if (caller.TenantId.IsEmpty)
                {
                    return Results.Problem(
                        statusCode: StatusCodes.Status403Forbidden,
                        title: "Forbidden",
                        detail: "Caller does not carry an active tenant scope.");
                }

                List<GxPScopeReference> scopes = BuildEvaluationScopes(request);
                string? effectiveScopeKey = ResolveEffectiveScopeKey(request);
                var results = new Dictionary<string, bool>(System.StringComparer.Ordinal);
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
                            .IsAuthorizedForAllAsync(caller, capability, scopes, cancellationToken)
                            .ConfigureAwait(false);
                        results[capability] = permitted;
                    }
                }

                return Results.Ok(new CoreAuthorityBatchEvaluateResponse(
                    caller.ActorId,
                    caller.TenantId.ToString(),
                    effectiveScopeKey,
                    results));
            })
            .WithName("EvaluateCoreAuthorityBatch")
            .WithSummary("Evaluates a bounded batch of GxP capabilities for the authenticated caller within an optional study, site, or scope key.")
            .Produces<CoreAuthorityBatchEvaluateResponse>(StatusCodes.Status200OK)
            .RequireSignedInCaller("Evaluates only the authenticated caller's own GxP capabilities within their active tenant scope without reading or mutating clinical records.")
            .RequireTenantScope();

        endpoints.MapCoreEnrollmentEndpoints();
        endpoints.MapCoreOperationsEndpoints();
        endpoints.MapCoreSignatureReceiptEndpoints();
        endpoints.MapCoreTelemetryEndpoints();

        return endpoints;
    }

    private static List<GxPScopeReference> BuildEvaluationScopes(CoreAuthorityBatchEvaluateRequest request)
    {
        var scopes = new List<GxPScopeReference>(capacity: 3);
        if (GxPScopeReference.Create(GxPScopeKind.Study, request.StudyCode) is { } studyScope)
        {
            scopes.Add(studyScope);
        }

        if (GxPScopeReference.Create(GxPScopeKind.Site, request.SiteCode) is { } siteScope)
        {
            scopes.Add(siteScope);
        }

        if (GxPScopeReference.Create(GxPScopeKind.Any, request.ScopeKey) is { } genericScope)
        {
            scopes.Add(genericScope);
        }

        return scopes;
    }

    private static string? ResolveEffectiveScopeKey(CoreAuthorityBatchEvaluateRequest request)
    {
        if (!string.IsNullOrWhiteSpace(request.ScopeKey))
        {
            return request.ScopeKey.Trim();
        }

        string? study = string.IsNullOrWhiteSpace(request.StudyCode) ? null : request.StudyCode.Trim();
        string? site = string.IsNullOrWhiteSpace(request.SiteCode) ? null : request.SiteCode.Trim();
        return (study, site) switch
        {
            ({ } s, { } st) => $"study:{s}/site:{st}",
            ({ } s, null) => s,
            (null, { } st) => st,
            _ => null,
        };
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
        string? ScopeKey = null,
        string? StudyCode = null,
        string? SiteCode = null);

    private sealed record CoreAuthorityBatchEvaluateResponse(
        string ActorId,
        string TenantCode,
        string? ScopeKey,
        System.Collections.Generic.IReadOnlyDictionary<string, bool> Capabilities);
}
