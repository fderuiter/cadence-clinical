using System;
using System.Collections.Generic;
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
    private static void MapDeviceEndpoints(RouteGroupBuilder group)
    {
        RouteGroupBuilder devices = group.MapGroup("/devices");

        devices.MapPost("/parse-udi", ParseDeviceUdiAsync)
            .WithName("AllocateParseDeviceUdi")
            .RequireGxPCapability("allocate.devices.read");

        devices.MapPost("/inventory", RegisterDeviceInventoryAsync)
            .WithName("AllocateRegisterDeviceInventory")
            .RequireGxPCapability("allocate.devices.write");

        devices.MapGet("/inventory", ListDeviceInventoryAsync)
            .WithName("AllocateListDeviceInventory")
            .RequireGxPCapability("allocate.devices.read");

        devices.MapPost("/dispense", DispenseDeviceAsync)
            .WithName("AllocateDispenseDevice")
            .RequireGxPCapability("allocate.devices.write");

        devices.MapPost("/deficiencies", LogDeviceDeficiencyAsync)
            .WithName("AllocateLogDeviceDeficiency")
            .RequireGxPCapability("allocate.devices.write");

        devices.MapGet("/deficiencies", ListDeviceDeficienciesAsync)
            .WithName("AllocateListDeviceDeficiencies")
            .RequireGxPCapability("allocate.devices.read");

        devices.MapGet("/deficiencies/{deficiency_id}", GetDeviceDeficiencyAsync)
            .WithName("AllocateGetDeviceDeficiency")
            .RequireGxPCapability("allocate.devices.read");

        devices.MapPost("/quarantine", InitiateDeviceQuarantineAsync)
            .WithName("AllocateInitiateDeviceQuarantine")
            .RequireGxPCapability("allocate.devices.write");

        devices.MapGet("/quarantine", ListDeviceQuarantinesAsync)
            .WithName("AllocateListDeviceQuarantines")
            .RequireGxPCapability("allocate.devices.read");

        devices.MapPost("/quarantine/release", ReleaseDeviceQuarantineAsync)
            .WithName("AllocateReleaseDeviceQuarantine")
            .RequireGxPCapability("allocate.devices.write")
            .RequireGxPProductSignature("allocate.devices.quarantine_release", _ => "/api/v1/allocate/devices/quarantine/release");

        devices.MapGet("/investigation-summary", GetDeviceInvestigationSummaryAsync)
            .WithName("AllocateGetDeviceInvestigationSummary")
            .RequireGxPCapability("allocate.devices.read");
    }

    private static IResult ParseDeviceUdiAsync(
        [FromBody] UdiParseRequest request,
        IAllocateDeviceService service) =>
        TypedResults.Ok(service.ParseUdi(request));

    private static async Task<IResult> RegisterDeviceInventoryAsync(
        [FromBody] DeviceInventoryCreateRequest request,
        IAllocateDeviceService service,
        IGxPScopeGuard scope,
        HttpContext context,
        CancellationToken ct)
        => await ExecuteDeviceAsync(() => service.RegisterInventoryAsync(scope.ResolveCaller(context), request, ct)).ConfigureAwait(false);

    private static async Task<IResult> ListDeviceInventoryAsync(
        [FromQuery(Name = "study_code")] string? studyCode,
        [FromQuery(Name = "study_id")] string? studyId,
        [FromQuery(Name = "site_code")] string? siteCode,
        [FromQuery(Name = "site_id")] string? siteId,
        [FromQuery(Name = "status")] string? status,
        [FromQuery(Name = "udi_di")] string? udiDi,
        [FromQuery(Name = "lot_number")] string? lotNumber,
        [FromQuery(Name = "serial_number")] string? serialNumber,
        IAllocateDeviceService service,
        IGxPScopeGuard scope,
        HttpContext context,
        CancellationToken ct)
    {
        string effectiveStudy = studyCode ?? studyId ?? string.Empty;
        string? effectiveSite = siteCode ?? siteId;
        return await ExecuteDeviceAsync(() => service.ListInventoryAsync(
            scope.ResolveCaller(context), effectiveStudy, effectiveSite, status, udiDi, lotNumber, serialNumber, ct)).ConfigureAwait(false);
    }

    private static async Task<IResult> DispenseDeviceAsync(
        [FromBody] DeviceDispensationRequest request,
        IAllocateDeviceService service,
        IGxPScopeGuard scope,
        HttpContext context,
        CancellationToken ct)
    {
        try
        {
            return TypedResults.Ok(await service.DispenseDeviceAsync(scope.ResolveCaller(context), request, ct).ConfigureAwait(false));
        }
        catch (UnauthorizedAccessException ex)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, detail: ex.Message);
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
            return TypedResults.UnprocessableEntity(new { code = "DISPENSATION_BLOCKED", detail = ex.Message });
        }
    }

    private static async Task<IResult> LogDeviceDeficiencyAsync(
        [FromBody] DeviceDeficiencyCreateRequest request,
        IAllocateDeviceService service,
        IGxPScopeGuard scope,
        HttpContext context,
        CancellationToken ct)
        => await ExecuteDeviceAsync(() => service.LogDeficiencyAsync(scope.ResolveCaller(context), request, ct)).ConfigureAwait(false);

    private static async Task<IResult> ListDeviceDeficienciesAsync(
        [FromQuery(Name = "study_code")] string? studyCode,
        [FromQuery(Name = "study_id")] string? studyId,
        [FromQuery(Name = "site_code")] string? siteCode,
        [FromQuery(Name = "site_id")] string? siteId,
        [FromQuery(Name = "status")] string? status,
        IAllocateDeviceService service,
        IGxPScopeGuard scope,
        HttpContext context,
        CancellationToken ct)
    {
        string effectiveStudy = studyCode ?? studyId ?? string.Empty;
        string? effectiveSite = siteCode ?? siteId;
        return await ExecuteDeviceAsync(() => service.ListDeficienciesAsync(
            scope.ResolveCaller(context), effectiveStudy, effectiveSite, status, ct)).ConfigureAwait(false);
    }

    private static async Task<IResult> GetDeviceDeficiencyAsync(
        [FromRoute(Name = "deficiency_id")] string deficiencyId,
        IAllocateDeviceService service,
        IGxPScopeGuard scope,
        HttpContext context,
        CancellationToken ct)
    {
        if (!Guid.TryParse(deficiencyId, out Guid id))
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, detail: "Provide a valid deficiency UUID.");
        }

        DeviceDeficiencyResponse? row = await service.GetDeficiencyByIdAsync(scope.ResolveCaller(context), id, ct).ConfigureAwait(false);
        return row is null
            ? TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, detail: $"Device deficiency '{deficiencyId}' was not found.")
            : TypedResults.Ok(row);
    }

    private static async Task<IResult> InitiateDeviceQuarantineAsync(
        [FromBody] DeviceQuarantineCreateRequest request,
        IAllocateDeviceService service,
        IGxPScopeGuard scope,
        HttpContext context,
        CancellationToken ct)
        => await ExecuteDeviceAsync(() => service.InitiateQuarantineAsync(scope.ResolveCaller(context), request, ct)).ConfigureAwait(false);

    private static async Task<IResult> ListDeviceQuarantinesAsync(
        [FromQuery(Name = "study_code")] string? studyCode,
        [FromQuery(Name = "study_id")] string? studyId,
        [FromQuery(Name = "site_code")] string? siteCode,
        [FromQuery(Name = "site_id")] string? siteId,
        [FromQuery(Name = "status")] string? status,
        IAllocateDeviceService service,
        IGxPScopeGuard scope,
        HttpContext context,
        CancellationToken ct)
    {
        string effectiveStudy = studyCode ?? studyId ?? string.Empty;
        string? effectiveSite = siteCode ?? siteId;
        return await ExecuteDeviceAsync(() => service.ListQuarantinesAsync(
            scope.ResolveCaller(context), effectiveStudy, effectiveSite, status, ct)).ConfigureAwait(false);
    }

    private static async Task<IResult> ReleaseDeviceQuarantineAsync(
        [FromBody] DeviceQuarantineReleaseRequest request,
        IAllocateDeviceService service,
        IGxPScopeGuard scope,
        HttpContext context,
        CancellationToken ct)
    {
        try
        {
            return TypedResults.Ok(await service.ReleaseQuarantineAsync(scope.ResolveCaller(context), request, ct).ConfigureAwait(false));
        }
        catch (UnauthorizedAccessException ex)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, detail: ex.Message);
        }
        catch (ArgumentException ex)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, detail: ex.Message);
        }
        catch (KeyNotFoundException ex)
        {
            return TypedResults.NotFound(new { code = "QUARANTINE_NOT_FOUND", detail = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, detail: ex.Message);
        }
    }

    private static async Task<IResult> GetDeviceInvestigationSummaryAsync(
        [FromQuery(Name = "study_code")] string? studyCode,
        [FromQuery(Name = "study_id")] string? studyId,
        IAllocateDeviceService service,
        IGxPScopeGuard scope,
        HttpContext context,
        CancellationToken ct)
    {
        string effectiveStudy = studyCode ?? studyId ?? string.Empty;
        return await ExecuteDeviceAsync(() => service.GetInvestigationSummaryAsync(scope.ResolveCaller(context), effectiveStudy, null, ct)).ConfigureAwait(false);
    }

    private static async Task<IResult> ExecuteDeviceAsync<T>(Func<Task<T>> action)
    {
        try
        {
            return TypedResults.Ok(await action().ConfigureAwait(false));
        }
        catch (UnauthorizedAccessException ex)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, detail: ex.Message);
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
