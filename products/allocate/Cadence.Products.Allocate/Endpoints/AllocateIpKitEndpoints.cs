using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Security;
using Cadence.Products.Allocate.Contracts;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Cadence.Products.Allocate.Endpoints;

public static partial class AllocateEndpoints
{
    private static void MapIpKitEndpoints(RouteGroupBuilder group)
    {
        RouteGroupBuilder kits = group.MapGroup("/rtsm/kits");

        kits.MapPost("/validate-scan", ValidateIpKitScanAsync)
            .WithName("AllocateValidateIpKitScan")
            .RequireGxPCapability("allocate.supply.read")
            .Produces<IpKitScanValidateResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        kits.MapPost("/reconcile-batch", ReconcileIpKitBatchAsync)
            .WithName("AllocateReconcileIpKitBatch")
            .RequireGxPCapability("allocate.supply.write")
            .RequireGxPProductSignature("allocate.rtsm.reconcile_batch", _ => "/api/v1/allocate/rtsm/kits/reconcile-batch")
            .Produces<IpKitReconciliationBatchResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        kits.MapPost("/seed-inventory", SeedIpKitInventoryAsync)
            .WithName("AllocateSeedIpKitInventory")
            .RequireGxPCapability("allocate.supply.write")
            .RequireGxPProductSignature("allocate.rtsm.seed_inventory", _ => "/api/v1/allocate/rtsm/kits/seed-inventory")
            .Produces<IReadOnlyList<IpKitInventoryResponse>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        kits.MapGet("/certificates/{certificateId}", GetIpKitCertificateAsync)
            .WithName("AllocateGetIpKitCertificate")
            .RequireGxPCapability("allocate.supply.read")
            .Produces<IpKitCertificateResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        kits.MapGet("/inventory/{studyId}/{siteId}", GetIpKitSiteInventoryAsync)
            .WithName("AllocateGetIpKitSiteInventory")
            .RequireGxPCapability("allocate.supply.read")
            .Produces<IReadOnlyList<IpKitInventoryResponse>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);
    }

    private static async Task<IResult> ValidateIpKitScanAsync(
        [FromBody] IpKitScanValidateRequest request,
        IAllocateIpKitService service,
        IGxPScopeGuard scope,
        HttpContext context,
        CancellationToken ct)
    {
        try
        {
            GxPCallerContext caller = scope.ResolveCaller(context);
            return TypedResults.Ok(await service.ValidateScannedBarcodeAsync(caller, request, ct).ConfigureAwait(false));
        }
        catch (UnauthorizedAccessException ex)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, detail: ex.Message);
        }
    }

    private static async Task<IResult> ReconcileIpKitBatchAsync(
        [FromBody] IpKitBatchReconciliationRequest request,
        IAllocateIpKitService service,
        IGxPScopeGuard scope,
        HttpContext context,
        CancellationToken ct)
    {
        try
        {
            GxPCallerContext caller = scope.ResolveCaller(context);
            string? headerReason = context.Request.Headers["X-Change-Reason"].FirstOrDefault();
            IpKitBatchReconciliationRequest effective = !string.IsNullOrWhiteSpace(headerReason) && string.IsNullOrWhiteSpace(request.ReasonForChange)
                ? request with { ReasonForChange = headerReason }
                : request;
            return TypedResults.Ok(await service.ProcessBatchReconciliationAsync(caller, effective, ct).ConfigureAwait(false));
        }
        catch (UnauthorizedAccessException ex)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, detail: ex.Message);
        }
        catch (ArgumentException ex)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, detail: ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, detail: ex.Message);
        }
    }

    private static async Task<IResult> SeedIpKitInventoryAsync(
        [FromBody] SeedInventoryRequest request,
        IAllocateIpKitService service,
        IGxPScopeGuard scope,
        HttpContext context,
        CancellationToken ct)
    {
        try
        {
            GxPCallerContext caller = scope.ResolveCaller(context);
            string reason = context.Request.Headers["X-Change-Reason"].FirstOrDefault() ?? "Seed IP kit inventory";
            return TypedResults.Ok(await service.SeedSiteInventoryAsync(caller, request.StudyCode, request.SiteCode, request.Kits, reason, ct).ConfigureAwait(false));
        }
        catch (UnauthorizedAccessException ex)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, detail: ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, detail: ex.Message);
        }
    }

    private static async Task<IResult> GetIpKitCertificateAsync(
        [FromRoute] string certificateId,
        IAllocateIpKitService service,
        IGxPScopeGuard scope,
        HttpContext context,
        CancellationToken ct)
    {
        GxPCallerContext caller = scope.ResolveCaller(context);
        IpKitCertificateResponse? cert = await service.GetCertificateAsync(caller, certificateId, ct).ConfigureAwait(false);
        return cert is null
            ? TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, detail: $"Certificate '{certificateId}' was not found.")
            : TypedResults.Ok(cert);
    }

    private static async Task<IResult> GetIpKitSiteInventoryAsync(
        [FromRoute] string studyId,
        [FromRoute] string siteId,
        IAllocateIpKitService service,
        IGxPScopeGuard scope,
        HttpContext context,
        CancellationToken ct)
    {
        try
        {
            GxPCallerContext caller = scope.ResolveCaller(context);
            return TypedResults.Ok(await service.GetSiteInventoryAsync(caller, studyId, siteId, ct).ConfigureAwait(false));
        }
        catch (UnauthorizedAccessException ex)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, detail: ex.Message);
        }
    }
}
