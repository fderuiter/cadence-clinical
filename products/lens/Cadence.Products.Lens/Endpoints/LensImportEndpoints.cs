using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;

using Cadence.Core.GxP.Commands;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Products.Lens.Contracts;
using Cadence.Products.Lens.ReferenceRanges;
using Cadence.Products.Lens.ReferenceRanges.Import;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Cadence.Products.Lens.Endpoints;

internal static partial class LensEndpoints
{
    private static void MapImportEndpoints(RouteGroupBuilder group)
    {
        RouteGroupBuilder labs = group.MapGroup("/labs");
        Describe<BulkLabRangeDryRunResponse>(labs.MapPost("/import/dry-run", PreviewImport), "LensLabImportPreview", "lens.labs.import");
        Describe<BulkLabRangeImportJobResponse>(labs.MapPost("/import/commit", CommitImportAsync), "LensLabImportCommit", "lens.labs.import");
        Describe<IReadOnlyList<BulkLabRangeImportJobResponse>>(
            labs.MapGet("/batch-status", ListJobsAsync), "LensLabImportJobs", "lens.labs.read");
        Describe<BulkLabRangeImportJobResponse>(
            labs.MapGet("/batch-status/{id:guid}", GetJobAsync), "LensLabImportJob", "lens.labs.read");
        Describe<UnitConversionResponse>(labs.MapPost("/convert-unit", ConvertUnit), "LensConvertLabUnit", "lens.labs.read");
        Describe<LoincCatalogResponse>(labs.MapGet("/loinc-catalog", ListLoinc), "LensLoincCatalog", "lens.labs.read");
    }

    private static IResult PreviewImport(
        [FromBody] BulkLabRangeDryRunRequest request,
        LensLabImportService importer,
        IGxPScopeGuard scope,
        HttpContext context)
    {
        try
        {
            return TypedResults.Ok(importer.Preview(scope.ResolveCaller(context), request));
        }
        catch (UnauthorizedAccessException)
        {
            return TypedResults.Forbid();
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or InvalidDataException or XmlException)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, detail: exception.Message);
        }
    }

    private static async Task<IResult> CommitImportAsync(
        [FromBody] BulkLabRangeImportCommitRequest request,
        IGxPScopeGuard scope,
        IGxPCommandDispatcher dispatcher,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        var command = new LensCommitLabImport(scope.ResolveCaller(context), request);
        GxPCommandResult<BulkLabRangeImportJobResponse> result =
            await dispatcher.DispatchAsync<LensCommitLabImport, BulkLabRangeImportJobResponse>(command, cancellationToken).ConfigureAwait(false);
        return result.IsSuccess
            ? TypedResults.Ok(result.Value)
            : TypedResults.Problem(statusCode: ErrorStatus(result.ErrorCode), title: result.ErrorCode, detail: result.ErrorMessage);
    }

    private static Task<IResult> ListJobsAsync(
        [FromQuery(Name = "study_id")] string studyId,
        [FromQuery(Name = "site_id")] string? siteId,
        LensLabImportService importer,
        IGxPScopeGuard scope,
        HttpContext context,
        CancellationToken cancellationToken) =>
        ReadJobsAsync(studyId, siteId, null, importer, scope.ResolveCaller(context), cancellationToken);

    private static Task<IResult> GetJobAsync(
        Guid id,
        [FromQuery(Name = "study_id")] string studyId,
        [FromQuery(Name = "site_id")] string? siteId,
        LensLabImportService importer,
        IGxPScopeGuard scope,
        HttpContext context,
        CancellationToken cancellationToken) =>
        ReadJobsAsync(studyId, siteId, id, importer, scope.ResolveCaller(context), cancellationToken);

    private static async Task<IResult> ReadJobsAsync(
        string studyId,
        string? siteId,
        Guid? id,
        LensLabImportService importer,
        GxPCallerContext caller,
        CancellationToken cancellationToken)
    {
        if (!LensLabImportService.TryScope(studyId, siteId, out ClinicalStudyId study, out ClinicalSiteId? site))
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, detail: "Provide a valid study UUID and optional site UUID.");
        }

        try
        {
            IReadOnlyList<BulkLabRangeImportJobResponse> jobs = await importer.ListJobsAsync(caller, study, site, id, cancellationToken)
                .ConfigureAwait(false);
            if (id is null)
            {
                return TypedResults.Ok(jobs);
            }

            return jobs.SingleOrDefault() is { } job ? TypedResults.Ok(job) : TypedResults.NotFound();
        }
        catch (UnauthorizedAccessException)
        {
            return TypedResults.Forbid();
        }
    }

    private static IResult ConvertUnit(
        [FromBody] UnitConversionRequest request,
        IUcumNormalizationService normalization)
    {
        if (string.IsNullOrWhiteSpace(request.TestCode) || string.IsNullOrWhiteSpace(request.FromUnit)
            || string.IsNullOrWhiteSpace(request.ToUnit) || !double.IsFinite(request.Value))
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, detail: "Provide a finite measurement, test code, source unit, and target unit.");
        }

        (double converted, double factor) = normalization.ConvertLabUnit(request.Value, request.FromUnit, request.ToUnit, request.TestCode);
        if (!double.IsFinite(converted) || !double.IsFinite(factor))
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, detail: "The conversion exceeded the supported measurement range.");
        }

        return TypedResults.Ok(new UnitConversionResponse(
            request.TestCode, request.Value, converted, request.FromUnit, request.ToUnit, factor, normalization.MapLoincCode(request.TestCode)));
    }

    private static IResult ListLoinc(IUcumNormalizationService normalization)
    {
        IReadOnlyList<LoincCatalogItemResponse> catalog = normalization.GetLoincCatalog();
        return TypedResults.Ok(new LoincCatalogResponse(catalog, catalog.Count));
    }
}
