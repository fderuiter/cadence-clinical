using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Security;
using Cadence.Products.Folio.Contracts;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Cadence.Products.Folio.Endpoints;

/// <summary>
/// Minimal API endpoints for bulk medical coding synonym import and rule governance under <c>/api/v1/folio/coding/synonyms</c>.
/// @req:PRD-SYS-001
/// </summary>
public static class FolioSynonymEndpoints
{
    private const long MaxSynonymFileBytes = 50L * 1024 * 1024;
    private const string ChangeReasonHeaderName = "X-Change-Reason";

    internal static void MapFolioSynonymRoutes(this RouteGroupBuilder folioGroup)
    {
        RouteGroupBuilder coding = folioGroup.MapGroup("/coding/synonyms")
            .WithTags("Folio Coding Synonyms");

        coding.MapPost("/validate", ValidateSynonymFileAsync)
            .WithName("FolioValidateSynonyms")
            .RequireGxPCapability("folio.coding.write")
            .DisableAntiforgery();

        coding.MapPost("/import", ImportSynonymFileAsync)
            .WithName("FolioImportSynonyms")
            .RequireGxPCapability("folio.coding.write")
            .Produces(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status423Locked)
            .DisableAntiforgery();

        coding.MapGet("/", GetActiveSynonymRulesAsync)
            .WithName("FolioGetActiveSynonyms")
            .RequireGxPCapability("folio.coding.read");

        coding.MapGet("/jobs", GetSynonymImportJobsAsync)
            .WithName("FolioGetSynonymImportJobs")
            .RequireGxPCapability("folio.coding.read");

        coding.MapDelete("/{id:guid}", DeactivateSynonymRuleAsync)
            .WithName("FolioDeactivateSynonym")
            .RequireGxPCapability("folio.coding.write")
            .Produces(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status423Locked);
    }

    public static async Task<IResult> ValidateSynonymFileAsync(
        HttpContext httpContext,
        [FromServices] IFolioSynonymImportService service,
        [FromServices] IGxPScopeGuard scopeGuard,
        CancellationToken ct)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (!HasCodingWriteRole(caller))
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, title: "FOLIO.FORBIDDEN", detail: "Caller role lacks coding governance permission.");
        }

        if (!httpContext.Request.HasFormContentType)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, title: "FOLIO.INVALID_MULTIPART", detail: "Request must use multipart/form-data.");
        }

        IFormCollection form = await httpContext.Request.ReadFormAsync(ct).ConfigureAwait(false);
        IFormFile? file = form.Files.GetFile("file") ?? form.Files.FirstOrDefault();
        if (file is null || file.Length == 0 || file.Length > MaxSynonymFileBytes)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, title: "FOLIO.INVALID_FILE", detail: "A non-empty synonym file within size limits is required.");
        }

        string scope = form["scope"].FirstOrDefault() ?? "STUDY";
        string? studyKey = FirstNonEmpty(form["study_key"].FirstOrDefault(), form["study_id"].FirstOrDefault());

        if (!string.IsNullOrWhiteSpace(studyKey) && !scopeGuard.CanAccessStudy(caller, studyKey))
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, title: "FOLIO.SCOPE_DENIED", detail: "Caller lacks access to target study.");
        }

        byte[] fileBytes = await ReadFileBytesAsync(file, ct).ConfigureAwait(false);
        try
        {
            PreflightValidationReportResponse report = await service
                .ValidatePreflightAsync(caller, fileBytes, file.FileName, scope, studyKey, ct)
                .ConfigureAwait(false);
            return TypedResults.Ok(report);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, title: "FOLIO.INVALID_SYNONYM_FILE", detail: ex.Message);
        }
    }

    public static async Task<IResult> ImportSynonymFileAsync(
        HttpContext httpContext,
        [FromServices] IFolioSynonymImportService service,
        [FromServices] IGxPScopeGuard scopeGuard,
        CancellationToken ct)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (!HasCodingWriteRole(caller))
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, title: "FOLIO.FORBIDDEN", detail: "Caller role lacks coding governance permission.");
        }

        if (!httpContext.Request.HasFormContentType)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, title: "FOLIO.INVALID_MULTIPART", detail: "Request must use multipart/form-data.");
        }

        IFormCollection form = await httpContext.Request.ReadFormAsync(ct).ConfigureAwait(false);
        string? reason = FirstNonEmpty(form["reason_for_change"].FirstOrDefault(), httpContext.Request.Headers[ChangeReasonHeaderName].FirstOrDefault());
        if (string.IsNullOrWhiteSpace(reason))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "FOLIO.CHANGE_REASON_REQUIRED",
                detail: "A reason for change is required for 21 CFR Part 11 audit compliance.");
        }

        IFormFile? file = form.Files.GetFile("file") ?? form.Files.FirstOrDefault();
        if (file is null || file.Length == 0 || file.Length > MaxSynonymFileBytes)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, title: "FOLIO.INVALID_FILE", detail: "A non-empty synonym file within size limits is required.");
        }

        string scope = form["scope"].FirstOrDefault() ?? "STUDY";
        string? studyKey = FirstNonEmpty(form["study_key"].FirstOrDefault(), form["study_id"].FirstOrDefault());
        if (!string.IsNullOrWhiteSpace(studyKey) && !scopeGuard.CanAccessStudy(caller, studyKey))
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, title: "FOLIO.SCOPE_DENIED", detail: "Caller lacks access to target study.");
        }

        byte[] fileBytes = await ReadFileBytesAsync(file, ct).ConfigureAwait(false);
        try
        {
            BulkImportExecutionResponse result = await service
                .ImportSynonymRulesAsync(caller, fileBytes, file.FileName, scope, studyKey, reason, ct)
                .ConfigureAwait(false);
            return TypedResults.Ok(result);
        }
        catch (GxPClinicalScopeLockedException ex)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status423Locked,
                title: GxPClinicalScopeLockedException.LockActiveCode,
                detail: ex.Message);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, title: "FOLIO.SYNONYM_IMPORT_FAILED", detail: ex.Message);
        }
    }

    public static async Task<IResult> GetActiveSynonymRulesAsync(
        [FromServices] IFolioSynonymImportService service,
        [FromServices] IGxPScopeGuard scopeGuard,
        [FromQuery(Name = "study_id")] string? studyId,
        [FromQuery(Name = "study_key")] string? studyKey,
        HttpContext httpContext,
        CancellationToken ct)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        string? resolvedStudy = FirstNonEmpty(studyKey, studyId);
        if (!string.IsNullOrWhiteSpace(resolvedStudy) && !scopeGuard.CanAccessStudy(caller, resolvedStudy))
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, title: "FOLIO.SCOPE_DENIED", detail: "Caller lacks access to target study.");
        }

        IReadOnlyList<SynonymRuleResponse> rules = await service.GetActiveSynonymRulesAsync(caller, resolvedStudy, ct).ConfigureAwait(false);
        return TypedResults.Ok(rules);
    }

    public static async Task<IResult> GetSynonymImportJobsAsync(
        [FromServices] IFolioSynonymImportService service,
        [FromServices] IGxPScopeGuard scopeGuard,
        [FromQuery(Name = "study_id")] string? studyId,
        [FromQuery(Name = "study_key")] string? studyKey,
        HttpContext httpContext,
        CancellationToken ct)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        string? resolvedStudy = FirstNonEmpty(studyKey, studyId);
        if (!string.IsNullOrWhiteSpace(resolvedStudy) && !scopeGuard.CanAccessStudy(caller, resolvedStudy))
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, title: "FOLIO.SCOPE_DENIED", detail: "Caller lacks access to target study.");
        }

        IReadOnlyList<BulkSynonymImportJobResponse> jobs = await service.GetImportJobsAsync(caller, resolvedStudy, ct).ConfigureAwait(false);
        return TypedResults.Ok(jobs);
    }

    public static async Task<IResult> DeactivateSynonymRuleAsync(
        Guid id,
        HttpContext httpContext,
        [FromServices] IFolioSynonymImportService service,
        [FromServices] IGxPScopeGuard scopeGuard,
        CancellationToken ct)
    {
        GxPCallerContext caller = scopeGuard.ResolveCaller(httpContext);
        if (!HasCodingWriteRole(caller))
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, title: "FOLIO.FORBIDDEN", detail: "Caller role lacks coding governance permission.");
        }

        string? reason = FirstNonEmpty(
            httpContext.Request.Query["reason_for_change"].FirstOrDefault(),
            httpContext.Request.Headers[ChangeReasonHeaderName].FirstOrDefault());
        if (string.IsNullOrWhiteSpace(reason))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "FOLIO.CHANGE_REASON_REQUIRED",
                detail: "A reason for change is required to deactivate a synonym rule.");
        }

        SynonymRuleResponse? target = await service.GetRuleByIdAsync(caller, id, ct).ConfigureAwait(false);
        if (target?.StudyKey is { } study && !scopeGuard.CanAccessStudy(caller, study))
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, title: "FOLIO.SCOPE_DENIED", detail: "Caller lacks access to target study.");
        }

        try
        {
            bool deactivated = await service.DeactivateRuleAsync(caller, id, reason, ct).ConfigureAwait(false);
            return deactivated
                ? TypedResults.Ok(new { id, status = "INACTIVE" })
                : TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "FOLIO.SYNONYM_NOT_FOUND", detail: $"Synonym rule '{id}' was not found.");
        }
        catch (GxPClinicalScopeLockedException ex)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status423Locked,
                title: GxPClinicalScopeLockedException.LockActiveCode,
                detail: ex.Message);
        }
    }

    private static bool HasCodingWriteRole(GxPCallerContext caller) =>
        caller.Roles.Any(r =>
        {
            string norm = r.Trim().ToUpperInvariant().Replace(' ', '_').Replace('-', '_');
            return norm is "DATA_MANAGER" or "SPONSOR_DESIGNER" or "SYSADMIN" or "SPONSOR_ADMIN" or "MEDICAL_CODER";
        });

    private static string? FirstNonEmpty(params string?[] candidates) =>
        candidates.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c))?.Trim();

    private static async Task<byte[]> ReadFileBytesAsync(IFormFile file, CancellationToken ct)
    {
        await using Stream stream = file.OpenReadStream();
        using var ms = new MemoryStream();
        await stream.CopyToAsync(ms, ct).ConfigureAwait(false);
        return ms.ToArray();
    }
}
