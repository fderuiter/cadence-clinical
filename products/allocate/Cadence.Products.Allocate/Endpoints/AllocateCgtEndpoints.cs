using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Security;
using Cadence.Products.Allocate.Contracts;
using Cadence.Products.Allocate.Security;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Cadence.Products.Allocate.Endpoints;

public static partial class AllocateEndpoints
{
    private static void MapCgtEndpoints(RouteGroupBuilder group)
    {
        RouteGroupBuilder cgt = group.MapGroup("/rtsm/cgt");

        cgt.MapPost("/apheresis", InitializeCgtApheresisAsync)
            .WithName("AllocateCgtApheresis")
            .RequireGxPCapability("allocate.cgt.write");

        cgt.MapPost("/milestone", RecordCgtMilestoneAsync)
            .WithName("AllocateCgtMilestone")
            .RequireGxPCapability("allocate.cgt.write");

        cgt.MapPost("/manufacturing-bind", BindCgtManufacturingAsync)
            .WithName("AllocateCgtManufacturingBind")
            .RequireGxPCapability("allocate.cgt.write");

        cgt.MapPost("/bedside-verify", VerifyCgtBedsideAsync)
            .WithName("AllocateCgtBedsideVerify")
            .RequireGxPCapability("allocate.cgt.write");

        cgt.MapPost("/infuse", ExecuteCgtInfusionAsync)
            .WithName("AllocateCgtInfuse")
            .RequireGxPCapability("allocate.cgt.write");

        cgt.MapPost("/returns", LogCgtVialReturnAsync)
            .WithName("AllocateCgtReturns")
            .RequireGxPCapability("allocate.cgt.write");

        cgt.MapPost("/destruction-certificate", GenerateCgtDestructionCertificateAsync)
            .WithName("AllocateCgtDestructionCertificate")
            .RequireGxPCapability("allocate.cgt.write");

        cgt.MapPost("/verify-barcode", VerifyCgtBarcodeAsync)
            .WithName("AllocateCgtVerifyBarcode")
            .RequireGxPCapability("allocate.cgt.read");

        cgt.MapGet("/chain-of-custody/{studyId}/{subjectId}", GetCgtChainOfCustodyAsync)
            .WithName("AllocateCgtGetChainOfCustody")
            .RequireGxPCapability("allocate.cgt.read");

        cgt.MapGet("/certificates/{studyId}", ListCgtCertificatesAsync)
            .WithName("AllocateCgtListCertificates")
            .RequireGxPCapability("allocate.cgt.read");

        cgt.MapGet("/reconciliations/{studyId}", ListCgtReconciliationsAsync)
            .WithName("AllocateCgtListReconciliations")
            .RequireGxPCapability("allocate.cgt.read");
    }

    private static async Task<IResult> InitializeCgtApheresisAsync(
        [FromBody] CgtApheresisCreateRequest request,
        IAllocateCgtService service,
        IGxPScopeGuard scope,
        HttpContext context,
        CancellationToken ct)
        => await ExecuteCgtAsync(() => service.InitializeApheresisAsync(scope.ResolveCaller(context), request, ct)).ConfigureAwait(false);

    private static async Task<IResult> RecordCgtMilestoneAsync(
        [FromBody] CgtMilestoneCreateRequest request,
        IAllocateCgtService service,
        IGxPScopeGuard scope,
        HttpContext context,
        CancellationToken ct)
        => await ExecuteCgtAsync(() => service.RecordMilestoneAsync(scope.ResolveCaller(context), request, ct)).ConfigureAwait(false);

    private static async Task<IResult> BindCgtManufacturingAsync(
        [FromBody] CgtManufacturingBindRequest request,
        IAllocateCgtService service,
        IGxPScopeGuard scope,
        HttpContext context,
        CancellationToken ct)
        => await ExecuteCgtAsync(() => service.BindManufacturingBatchAsync(scope.ResolveCaller(context), request, ct)).ConfigureAwait(false);

    private static async Task<IResult> VerifyCgtBedsideAsync(
        [FromBody] CgtBedsideVerificationRequest request,
        IAllocateCgtService service,
        IGxPScopeGuard scope,
        HttpContext context,
        CancellationToken ct)
        => await ExecuteCgtAsync(() => service.VerifyBedsideAsync(scope.ResolveCaller(context), request, ct)).ConfigureAwait(false);

    private static async Task<IResult> ExecuteCgtInfusionAsync(
        [FromBody] CgtInfusionExecuteRequest request,
        IAllocateCgtService service,
        IGxPScopeGuard scope,
        HttpContext context,
        CancellationToken ct)
        => await ExecuteCgtAsync(() => service.ExecuteInfusionAsync(scope.ResolveCaller(context), request, ct)).ConfigureAwait(false);

    private static async Task<IResult> LogCgtVialReturnAsync(
        [FromBody] CgtVialReturnReconciliationRequest request,
        IAllocateCgtService service,
        IGxPScopeGuard scope,
        HttpContext context,
        CancellationToken ct)
        => await ExecuteCgtAsync(() => service.LogVialReturnAsync(scope.ResolveCaller(context), request, ct)).ConfigureAwait(false);

    private static async Task<IResult> GenerateCgtDestructionCertificateAsync(
        [FromBody] CgtDestructionCertificateCreateRequest request,
        IAllocateCgtService service,
        IGxPScopeGuard scope,
        HttpContext context,
        CancellationToken ct)
        => await ExecuteCgtAsync(() => service.GenerateDestructionCertificateAsync(scope.ResolveCaller(context), request, ct)).ConfigureAwait(false);

    private static IResult VerifyCgtBarcodeAsync(
        [FromBody] CgtBarcodeVerifyRequest request,
        IAllocateCgtService service)
    {
        try
        {
            return TypedResults.Ok(service.VerifyBarcode(request));
        }
        catch (InvalidOperationException ex)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status500InternalServerError, detail: ex.Message);
        }
    }

    private static async Task<IResult> GetCgtChainOfCustodyAsync(
        [FromRoute] string studyId,
        [FromRoute] string subjectId,
        IAllocateCgtService service,
        IGxPScopeGuard scope,
        HttpContext context,
        CancellationToken ct)
        => await ExecuteCgtAsync(() => service.GetFullTraceabilityAsync(scope.ResolveCaller(context), studyId, subjectId, ct)).ConfigureAwait(false);

    private static async Task<IResult> ListCgtCertificatesAsync(
        [FromRoute] string studyId,
        IAllocateCgtService service,
        IGxPScopeGuard scope,
        HttpContext context,
        CancellationToken ct)
        => await ExecuteCgtAsync(() => service.ListDestructionCertificatesAsync(scope.ResolveCaller(context), studyId, ct)).ConfigureAwait(false);

    private static async Task<IResult> ListCgtReconciliationsAsync(
        [FromRoute] string studyId,
        IAllocateCgtService service,
        IGxPScopeGuard scope,
        HttpContext context,
        CancellationToken ct)
        => await ExecuteCgtAsync(() => service.ListVialReconciliationsAsync(scope.ResolveCaller(context), studyId, ct)).ConfigureAwait(false);

    private static async Task<IResult> ExecuteCgtAsync<T>(Func<Task<T>> action)
    {
        try
        {
            return TypedResults.Ok(await action().ConfigureAwait(false));
        }
        catch (UnauthorizedAccessException ex) when (ex.Message.Contains(AllocateDualSignatureVerifier.ReauthenticationRequired, StringComparison.Ordinal))
        {
            return TypedResults.Json(
                new { error = AllocateDualSignatureVerifier.ReauthenticationRequired, detail = AllocateDualSignatureVerifier.ReauthenticationRequired },
                statusCode: StatusCodes.Status401Unauthorized);
        }
        catch (UnauthorizedAccessException ex)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, title: "SIGNER_MISMATCH", detail: ex.Message);
        }
        catch (ArgumentException ex)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, detail: ex.Message);
        }
        catch (KeyNotFoundException ex)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, detail: ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, detail: ex.Message);
        }
    }
}
