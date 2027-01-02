using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Time;
using Cadence.Products.Folio.Contracts;
using Cadence.Products.Folio.Persistence;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Folio.Coding;

/// <summary>
/// Folio coding synonym service managing preflight validation, bulk import ledger writes,
/// rule queries, and audited deactivation in schema <c>folio</c>.
/// @req:PRD-SYS-001
/// </summary>
public sealed class SynonymImportService(
    FolioDbContext db,
    IGxPClock clock,
    IGxPMerkleAuditService<FolioDbContext> auditService,
    IGxPClinicalWriteLock writeLock) : IFolioSynonymImportService
{
    private readonly IGxPClinicalWriteLock _writeLock = writeLock ?? throw new ArgumentNullException(nameof(writeLock));
    public async Task<PreflightValidationReportResponse> ValidatePreflightAsync(
        GxPCallerContext caller,
        byte[] fileBytes,
        string fileName,
        string scope,
        string? studyKey,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ValidateScopeAndStudy(scope, studyKey);

        ParsedSynonymFileResult parsed = SynonymFileParser.Parse(fileBytes, fileName);
        var invalidRows = new List<InvalidRowDetailResponse>(parsed.InvalidRows);
        var validRows = new List<SynonymRowDto>(parsed.ValidRows.Count);
        int dbDuplicateCount = 0;

        string normalizedScope = scope.Trim().ToUpperInvariant();
        string? normalizedStudy = string.IsNullOrWhiteSpace(studyKey) ? null : studyKey.Trim();

        List<SynonymRule> existingActive = await db.SynonymRules
            .AsNoTracking()
            .Where(r => r.TenantId == caller.TenantId
                && r.Status == "ACTIVE"
                && r.Scope == normalizedScope
                && r.StudyKey == normalizedStudy)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var existingKeys = existingActive
            .Select(r => BuildRuleKey(r.VerbatimText, r.DictionaryType, r.DictionaryVersion, r.TargetCode))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (SynonymRowDto row in parsed.ValidRows)
        {
            if (existingKeys.Contains(BuildRuleKey(row.VerbatimText, row.DictionaryType, row.DictionaryVersion, row.TargetCode)))
            {
                dbDuplicateCount++;
                invalidRows.Add(new InvalidRowDetailResponse(
                    row.RowNumber, row.VerbatimText, row.DictionaryType, row.TargetCode, "Duplicate of active synonym rule."));
                continue;
            }

            validRows.Add(row);
        }

        int totalDuplicates = parsed.DuplicateCount + dbDuplicateCount;
        return new PreflightValidationReportResponse(
            parsed.TotalRows,
            validRows.Count,
            totalDuplicates,
            invalidRows.Count,
            invalidRows,
            validRows.Count > 0);
    }

    public async Task<BulkImportExecutionResponse> ImportSynonymRulesAsync(
        GxPCallerContext caller,
        byte[] fileBytes,
        string fileName,
        string scope,
        string? studyKey,
        string changeReason,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentException.ThrowIfNullOrWhiteSpace(changeReason);
        ValidateScopeAndStudy(scope, studyKey);

        string normalizedScope = scope.Trim().ToUpperInvariant();
        string? normalizedStudy = string.IsNullOrWhiteSpace(studyKey) ? null : studyKey.Trim();
        if (normalizedStudy is not null)
        {
            await _writeLock.EnsureWritableOrThrowAsync(
                normalizedStudy,
                siteCode: null,
                subjectCode: null,
                enrollmentId: null,
                cancellationToken).ConfigureAwait(false);
        }

        ParsedSynonymFileResult parsed = SynonymFileParser.Parse(fileBytes, fileName);
        string fileHash = Convert.ToHexStringLower(SHA256.HashData(fileBytes));
        DateTimeOffset now = clock.UtcNow;
        string trimmedReason = changeReason.Trim();

        return await db.ExecuteGxPProductWriteAsync(async ct =>
        {
            List<SynonymRule> existingActive = await db.SynonymRules
                .AsNoTracking()
                .Where(r => r.TenantId == caller.TenantId
                    && r.Status == "ACTIVE"
                    && r.Scope == normalizedScope
                    && r.StudyKey == normalizedStudy)
                .ToListAsync(ct)
                .ConfigureAwait(false);

            var existingKeys = existingActive
                .Select(r => BuildRuleKey(r.VerbatimText, r.DictionaryType, r.DictionaryVersion, r.TargetCode))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var newRows = new List<SynonymRowDto>(parsed.ValidRows.Count);
            int dbDuplicates = 0;
            foreach (SynonymRowDto row in parsed.ValidRows)
            {
                if (existingKeys.Contains(BuildRuleKey(row.VerbatimText, row.DictionaryType, row.DictionaryVersion, row.TargetCode)))
                {
                    dbDuplicates++;
                    continue;
                }

                newRows.Add(row);
            }

            int duplicateCount = parsed.DuplicateCount + dbDuplicates;
            int invalidCount = parsed.InvalidRows.Count + dbDuplicates;
            string jobStatus = newRows.Count > 0 ? "COMPLETED" : "FAILED";

            var job = new BulkSynonymImportJob(
                Guid.CreateVersion7(),
                caller.TenantId,
                normalizedScope,
                normalizedStudy,
                fileName,
                fileHash,
                parsed.TotalRows,
                newRows.Count,
                duplicateCount,
                invalidCount,
                jobStatus,
                caller.ActorId,
                trimmedReason,
                now.UtcDateTime);

            await db.BulkSynonymImportJobs.AddAsync(job, ct).ConfigureAwait(false);

            var createdRules = new List<SynonymRule>(newRows.Count);
            foreach (SynonymRowDto row in newRows)
            {
                var rule = new SynonymRule(
                    Guid.CreateVersion7(),
                    caller.TenantId,
                    normalizedScope,
                    normalizedStudy,
                    row.VerbatimText,
                    row.DictionaryType,
                    row.DictionaryVersion,
                    row.TargetCode,
                    row.TargetTerm,
                    row.TargetLevel,
                    job.Id,
                    caller.ActorId,
                    trimmedReason,
                    now.UtcDateTime);
                createdRules.Add(rule);
            }

            if (createdRules.Count > 0)
            {
                await db.SynonymRules.AddRangeAsync(createdRules, ct).ConfigureAwait(false);
            }

            await auditService.StageAppendAsync(
                db,
                new GxPAuditEntryInput(
                    caller.TenantId,
                    caller.ActorId,
                    "BULK_SYNONYM_IMPORT",
                    nameof(BulkSynonymImportJob),
                    job.Id.ToString("D"),
                    trimmedReason,
                    JsonSerializer.Serialize(new
                    {
                        scope = normalizedScope,
                        study_key = normalizedStudy,
                        file_name = fileName,
                        file_hash = fileHash,
                        valid_rows = newRows.Count,
                    }),
                    now),
                ct).ConfigureAwait(false);

            return new BulkImportExecutionResponse(
                MapJobResponse(job),
                createdRules.Select(MapRuleResponse).ToList());
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<SynonymRuleResponse>> GetActiveSynonymRulesAsync(
        GxPCallerContext caller,
        string? studyKey = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        IQueryable<SynonymRule> query = db.SynonymRules
            .AsNoTracking()
            .Where(r => r.TenantId == caller.TenantId && r.Status == "ACTIVE");

        if (!string.IsNullOrWhiteSpace(studyKey))
        {
            string trimmed = studyKey.Trim();
            query = query.Where(r => r.Scope == "ENTERPRISE" || (r.Scope == "STUDY" && r.StudyKey == trimmed));
        }

        List<SynonymRule> rules = await query
            .OrderByDescending(r => r.CreatedAt)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return rules.Select(MapRuleResponse).ToList();
    }

    public async Task<IReadOnlyList<BulkSynonymImportJobResponse>> GetImportJobsAsync(
        GxPCallerContext caller,
        string? studyKey = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        IQueryable<BulkSynonymImportJob> query = db.BulkSynonymImportJobs
            .AsNoTracking()
            .Where(j => j.TenantId == caller.TenantId);

        if (!string.IsNullOrWhiteSpace(studyKey))
        {
            string trimmed = studyKey.Trim();
            query = query.Where(j => j.StudyKey == trimmed);
        }

        List<BulkSynonymImportJob> jobs = await query
            .OrderByDescending(j => j.CreatedAt)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return jobs.Select(MapJobResponse).ToList();
    }

    public async Task<bool> DeactivateRuleAsync(
        GxPCallerContext caller,
        Guid id,
        string changeReason,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentException.ThrowIfNullOrWhiteSpace(changeReason);

        return await db.ExecuteGxPProductWriteAsync(async ct =>
        {
            SynonymRule? rule = await db.SynonymRules
                .FirstOrDefaultAsync(r => r.TenantId == caller.TenantId && r.Id == id, ct)
                .ConfigureAwait(false);
            if (rule is null)
            {
                return false;
            }

            if (rule.StudyKey is not null)
            {
                await _writeLock.EnsureWritableOrThrowAsync(
                    rule.StudyKey,
                    siteCode: null,
                    subjectCode: null,
                    enrollmentId: null,
                    ct).ConfigureAwait(false);
            }

            string trimmedReason = changeReason.Trim();
            rule.Deactivate(trimmedReason);

            await auditService.StageAppendAsync(
                db,
                new GxPAuditEntryInput(
                    caller.TenantId,
                    caller.ActorId,
                    "SYNONYM_RULE_DEACTIVATED",
                    nameof(SynonymRule),
                    rule.Id.ToString("D"),
                    trimmedReason,
                    JsonSerializer.Serialize(new { rule_id = rule.Id, status = rule.Status }),
                    clock.UtcNow),
                ct).ConfigureAwait(false);

            return true;
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<SynonymRuleResponse?> GetRuleByIdAsync(
        GxPCallerContext caller,
        Guid id,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        SynonymRule? rule = await db.SynonymRules
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.TenantId == caller.TenantId && r.Id == id, cancellationToken)
            .ConfigureAwait(false);
        return rule is null ? null : MapRuleResponse(rule);
    }

    private static void ValidateScopeAndStudy(string scope, string? studyKey)
    {
        string normalized = (scope ?? string.Empty).Trim().ToUpperInvariant();
        if (normalized is not ("STUDY" or "ENTERPRISE"))
        {
            throw new ArgumentException("Scope must be 'STUDY' or 'ENTERPRISE'.", nameof(scope));
        }

        if (normalized == "STUDY" && string.IsNullOrWhiteSpace(studyKey))
        {
            throw new ArgumentException("study_key is required when scope is STUDY.", nameof(studyKey));
        }
    }

    private static string BuildRuleKey(string verbatim, string dictType, string dictVersion, string targetCode) =>
        $"{verbatim.Trim()}|{dictType.Trim()}|{dictVersion.Trim()}|{targetCode.Trim()}";

    private static SynonymRuleResponse MapRuleResponse(SynonymRule r) =>
        new(
            r.Id,
            r.Scope,
            r.StudyKey,
            r.VerbatimText,
            r.DictionaryType,
            r.DictionaryVersion,
            r.TargetCode,
            r.TargetTerm,
            r.TargetLevel,
            r.Status,
            r.ImportJobId,
            r.CreatedBy,
            r.CreatedAt,
            r.ReasonForChange);

    private static BulkSynonymImportJobResponse MapJobResponse(BulkSynonymImportJob j) =>
        new(
            j.Id,
            j.Scope,
            j.StudyKey,
            j.FileName,
            j.FileHash,
            j.TotalRows,
            j.ValidRows,
            j.DuplicateRows,
            j.InvalidRows,
            j.Status,
            j.CreatedBy,
            j.CreatedAt,
            j.ReasonForChange);
}
