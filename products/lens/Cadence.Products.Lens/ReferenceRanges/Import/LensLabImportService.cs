using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Commands;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Products.Lens.Contracts;
using Cadence.Products.Lens.Persistence;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Lens.ReferenceRanges.Import;

internal sealed record LensCommitLabImport(
    GxPCallerContext Caller, BulkLabRangeImportCommitRequest Request) : IGxPCommand<BulkLabRangeImportJobResponse>
{
    public ClinicalTenantId TenantId => Caller.TenantId;

    public string ActorId => Caller.ActorId;

    public string ReasonForChange => Request.ReasonForChange;

    public string? IdempotencyKey => null;
}

internal sealed class LensLabImportService(
    LensDbContext db,
    IUcumNormalizationService normalization,
    IGxPScopeGuard scope,
    IGxPClock clock,
    IGxPClinicalWriteLock writeLock) : IGxPCommandHandler<LensCommitLabImport, BulkLabRangeImportJobResponse>
{
    public static bool TryScope(string studyValue, string? siteValue, out ClinicalStudyId study, out ClinicalSiteId? site)
    {
        study = Guid.TryParse(studyValue, out Guid studyId) ? new ClinicalStudyId(studyId) : default;
        site = Guid.TryParse(siteValue, out Guid siteId) ? new ClinicalSiteId(siteId) : null;
        return !study.IsEmpty && (string.IsNullOrWhiteSpace(siteValue) || site is { IsEmpty: false });
    }

    public BulkLabRangeDryRunResponse Preview(
        GxPCallerContext caller, BulkLabRangeDryRunRequest request)
    {
        ClinicalStudyId study = request.StudyKey;
        ClinicalSiteId? site = request.SiteKey;
        if (study.IsEmpty || site is { IsEmpty: true })
        {
            throw new ArgumentException("Provide the clinical study UUID and any applicable site UUID.");
        }

        if (!LensScope.CanAccess(scope, caller, study, site))
        {
            throw new UnauthorizedAccessException();
        }

        byte[] bytes = ReadFile(request);
        List<ParsedLabRangeRow> rows = BulkLabRangeFileParser.Parse(bytes, request.FileName);

        BulkLabRangeRowPreview[] previews = rows.Select(row => PreviewRow(row, request, study, site, caller)).ToArray();
        if (previews.Length == 0)
        {
            throw new ArgumentException("The reference-range file has no data rows.");
        }

        int valid = previews.Count(row => row.IsValid);
        int mapped = previews.Count(row => !string.IsNullOrWhiteSpace(row.LoincCode));
        int converted = previews.Count(row => row.ConversionFactor is { } factor && Math.Abs(factor - 1) > 0.0001);
        return new BulkLabRangeDryRunResponse(valid == previews.Length, previews.Length, valid, previews.Length - valid,
            mapped, converted, previews, $"{valid} valid reference ranges out of {previews.Length}.", Guid.CreateVersion7().ToString("D"));
    }

    public async Task<GxPCommandResult<BulkLabRangeImportJobResponse>> HandleAsync(
        LensCommitLabImport command, CancellationToken cancellationToken)
    {
        BulkLabRangeImportCommitRequest request = command.Request;
        var previewRequest = new BulkLabRangeDryRunRequest(
            request.StudyKey, request.SiteKey, request.LabSource, request.FileName, request.FileContentBase64, request.RawFileContent);

        BulkLabRangeDryRunResponse preview;
        try
        {
            preview = Preview(command.Caller, previewRequest);
        }
        catch (UnauthorizedAccessException)
        {
            return GxPCommandResult<BulkLabRangeImportJobResponse>.Failure("LENS.OUTSIDE_SCOPE", "The lab import is outside the caller's study or site scope.");
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or InvalidDataException or System.Xml.XmlException)
        {
            return GxPCommandResult<BulkLabRangeImportJobResponse>.Failure("LENS.INVALID_REQUEST", exception.Message);
        }

        ClinicalStudyId study = request.StudyKey;
        ClinicalSiteId? site = request.SiteKey;
        IEnumerable<ClinicalSiteId?> affectedSites = preview.Rows.Where(row => row.IsValid).Select(row => row.SiteKey)
            .Append(site).Distinct();
        foreach (ClinicalSiteId? affectedSite in affectedSites)
        {
            if (!await writeLock.IsWritableAsync(study.ToString(), affectedSite?.ToString(), null, cancellationToken).ConfigureAwait(false))
            {
                return GxPCommandResult<BulkLabRangeImportJobResponse>.Failure(
                    "LENS.SCOPE_NOT_WRITABLE", "The kernel did not confirm write access to the clinical scope.");
            }
        }

        Guid jobId = Guid.CreateVersion7();
        DateTimeOffset now = clock.UtcNow;
        string status = (preview.InvalidRows, preview.ValidRows) switch
        {
            (0, _) => "COMPLETED",
            (_, 0) => "FAILED",
            _ => "COMPLETED_WITH_ERRORS",
        };
        string? errors = preview.InvalidRows > 0 ? JsonSerializer.Serialize(
            preview.Rows.Where(row => !row.IsValid).Select(row => new { row.RowNumber, row.Errors })) : null;
        var outcome = new BulkLabRangeImportJobResponse(
            jobId.ToString("D"), study, site, Path.GetFileName(request.FileName),
            Path.GetExtension(request.FileName).TrimStart('.').ToUpperInvariant(), status, preview.TotalRows, preview.ValidRows,
            preview.InvalidRows, errors, JsonSerializer.Serialize(preview), request.ReasonForChange, command.ActorId, now, now);

        return await db.ExecuteGxPProductWriteAsync(
            _ =>
            {
                foreach (BulkLabRangeRowPreview row in preview.Rows.Where(row => row.IsValid))
                {
                    var range = CreateRange(row, study, request.ReasonForChange);
                    db.ReferenceRanges.Add(new LensReferenceRange
                    {
                        Id = Guid.CreateVersion7(),
                        TenantId = command.TenantId,
                        StudyKey = study,
                        SiteKey = range.SiteKey,
                        PayloadJson = JsonSerializer.Serialize(range),
                        CreatedAt = now.UtcDateTime,
                        CreatedBy = command.ActorId,
                        ReasonForChange = command.ReasonForChange,
                        VersionIndex = 1,
                    });
                }

                db.Set<LensLabImportJob>().Add(new LensLabImportJob
                {
                    Id = jobId,
                    TenantId = command.TenantId,
                    StudyKey = study,
                    SiteKey = site,
                    CreatedAt = now.UtcDateTime,
                    CreatedBy = command.ActorId,
                    ReasonForChange = command.ReasonForChange,
                    VersionIndex = 1,
                    PayloadJson = JsonSerializer.Serialize(outcome),
                });

                return Task.FromResult(GxPCommandResult<BulkLabRangeImportJobResponse>.Success(outcome));
            },
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<BulkLabRangeImportJobResponse>> ListJobsAsync(
        GxPCallerContext caller, ClinicalStudyId study, ClinicalSiteId? site, Guid? id, CancellationToken cancellationToken)
    {
        if (!LensScope.CanAccess(scope, caller, study, site))
        {
            throw new UnauthorizedAccessException();
        }

        IQueryable<LensLabImportJob> query = db.Set<LensLabImportJob>().AsNoTracking()
            .Where(job => job.TenantId == caller.TenantId && job.StudyKey == study);
        if (site.HasValue)
        {
            query = query.Where(job => job.SiteKey == site);
        }

        if (id.HasValue)
        {
            query = query.Where(job => job.Id == id);
        }

        List<string> payloads = await query.OrderByDescending(job => job.CreatedAt)
            .Select(job => job.PayloadJson).ToListAsync(cancellationToken).ConfigureAwait(false);
        return payloads.Select(payload => JsonSerializer.Deserialize<BulkLabRangeImportJobResponse>(payload)!).ToArray();
    }

    private static LensReferenceRangeRequest CreateRange(BulkLabRangeRowPreview row, ClinicalStudyId study, string reason)
    {
        return new LensReferenceRangeRequest(study, row.SiteKey, row.TestCode, row.Unit,
            (decimal?)row.LowBound, (decimal?)row.HighBound, (decimal?)row.CriticalLow, (decimal?)row.CriticalHigh,
            reason, row.LoincCode, row.SexApplicability, (decimal?)row.AgeLow, (decimal?)row.AgeHigh,
            row.TestName, row.Source, row.NormalizedUnit);
    }

    private BulkLabRangeRowPreview PreviewRow(
        ParsedLabRangeRow row, BulkLabRangeDryRunRequest request, ClinicalStudyId study, ClinicalSiteId? defaultSite, GxPCallerContext caller)
    {
        bool defaultLocal = string.Equals(request.LabSource, "LOCAL", StringComparison.OrdinalIgnoreCase);
        string source = defaultLocal || string.Equals(row.Source, "LOCAL", StringComparison.OrdinalIgnoreCase) ? "LOCAL" : "CENTRAL";
        string? siteValue = source == "LOCAL" ? row.SiteCell ?? defaultSite?.ToString() : null;
        string? loinc = row.LoincCode ?? normalization.MapLoincCode(row.TestCode);
        string normalized = string.IsNullOrWhiteSpace(row.NormalizedUnit)
            ? normalization.GetTargetSiUnit(row.TestCode, row.Unit)
            : row.NormalizedUnit;
        double? convertedLow = Normalize(row.LowBound, row.Unit, normalized, row.TestCode, out double? lowFactor);
        double? convertedHigh = Normalize(row.HighBound, row.Unit, normalized, row.TestCode, out double? highFactor);
        var errors = new List<string>();
        if (!string.IsNullOrWhiteSpace(row.StudyCell)
            && (!Guid.TryParse(row.StudyCell, out Guid scopeStudy) || scopeStudy != study.Value))
        {
            errors.Add("The row study does not match the requested study.");
        }

        bool siteParsed = TryScope(study.ToString(), siteValue, out _, out ClinicalSiteId? site);
        if ((source == "LOCAL" && site is null)
            || !siteParsed
            || !LensScope.CanAccess(scope, caller, study, site))
        {
            errors.Add("The row site is invalid or outside the caller's scope.");
        }

        var preview = new BulkLabRangeRowPreview(row.RowNumber, false, row.TestCode, row.TestName, source, site,
            row.SexApplicability, row.AgeLow, row.AgeHigh, row.Unit, normalized, row.LowBound, row.HighBound,
            convertedLow, convertedHigh, row.CriticalLow, row.CriticalHigh, loinc, lowFactor ?? highFactor, errors, []);
        try
        {
            if (!LensReferenceRange.IsValid(CreateRange(preview, study, "Validate import")))
            {
                errors.Add("Provide a test, unit, valid bounds, and valid demographic constraints.");
            }
        }
        catch (OverflowException)
        {
            errors.Add("A numeric value exceeds the supported range.");
        }

        return preview with { IsValid = errors.Count == 0 };
    }

    private double? Normalize(double? value, string unit, string target, string analyte, out double? factor)
    {
        factor = null;
        if (value is not double input || string.Equals(unit, target, StringComparison.OrdinalIgnoreCase))
        {
            return value;
        }

        (double converted, double applied) = normalization.ConvertLabUnit(input, unit, target, analyte);
        if (!double.IsFinite(converted) || !double.IsFinite(applied))
        {
            return null;
        }

        factor = applied;
        return converted;
    }

    private static byte[] ReadFile(BulkLabRangeDryRunRequest request)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(request.FileContentBase64))
            {
                if (request.FileContentBase64.Length > (BulkLabRangeFileParser.MaxFileSizeBytes * 4 / 3) + 4)
                {
                    throw new ArgumentException("The uploaded lab range file exceeds the import size limit.");
                }

                return Convert.FromBase64String(request.FileContentBase64);
            }
        }
        catch (FormatException exception)
        {
            throw new ArgumentException("The uploaded lab range file is not valid Base64.", exception);
        }

        if (string.IsNullOrWhiteSpace(request.RawFileContent))
        {
            throw new ArgumentException("Upload a CSV or XLSX reference-range file.");
        }

        return Encoding.UTF8.GetBytes(request.RawFileContent);
    }
}
