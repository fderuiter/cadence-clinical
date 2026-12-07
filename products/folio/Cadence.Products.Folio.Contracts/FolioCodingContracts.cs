using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Security;

namespace Cadence.Products.Folio.Contracts;

/// <summary>Parsed synonym row extracted from CSV or Excel upload.</summary>
/// <param name="RowNumber">1-based spreadsheet row number.</param>
/// <param name="VerbatimText">Verbatim medical term.</param>
/// <param name="DictionaryType">Target dictionary (<c>MEDDRA</c> or <c>WHODRUG</c>).</param>
/// <param name="DictionaryVersion">Dictionary version identifier.</param>
/// <param name="TargetCode">Target dictionary code.</param>
/// <param name="TargetTerm">Target coded term.</param>
/// <param name="TargetLevel">Optional dictionary hierarchy level (<c>LLT</c> or <c>PT</c>).</param>
public sealed record SynonymRowDto(
    int RowNumber,
    string VerbatimText,
    string DictionaryType,
    string DictionaryVersion,
    string TargetCode,
    string TargetTerm,
    string? TargetLevel);

/// <summary>Row-level validation or duplicate failure detail from preflight validation.</summary>
/// <param name="RowNumber">1-based spreadsheet row number.</param>
/// <param name="VerbatimText">Verbatim text in the row.</param>
/// <param name="DictionaryType">Dictionary type in the row.</param>
/// <param name="TargetCode">Target code in the row.</param>
/// <param name="ErrorReason">Human-readable rejection reason.</param>
public sealed record InvalidRowDetailResponse(
    int RowNumber,
    string VerbatimText,
    string DictionaryType,
    string TargetCode,
    string ErrorReason);

/// <summary>Preflight validation summary returned by <c>POST /api/v1/folio/coding/synonyms/validate</c>.</summary>
/// <param name="TotalRows">Total data rows parsed.</param>
/// <param name="ValidCount">Number of valid unique rows.</param>
/// <param name="DuplicateCount">Number of duplicate rows detected.</param>
/// <param name="InvalidCount">Total invalid or duplicate rows.</param>
/// <param name="InvalidRows">Per-row validation errors.</param>
/// <param name="CanImport">True when at least one valid row can be imported.</param>
public sealed record PreflightValidationReportResponse(
    int TotalRows,
    int ValidCount,
    int DuplicateCount,
    int InvalidCount,
    IReadOnlyList<InvalidRowDetailResponse> InvalidRows,
    bool CanImport);

/// <summary>Active or inactive synonym rule response DTO.</summary>
/// <param name="Id">Synonym rule identifier.</param>
/// <param name="Scope">Rule scope (<c>STUDY</c> or <c>ENTERPRISE</c>).</param>
/// <param name="StudyKey">Optional study code for study-scoped rules.</param>
/// <param name="VerbatimText">Verbatim term.</param>
/// <param name="DictionaryType">Dictionary type.</param>
/// <param name="DictionaryVersion">Dictionary version.</param>
/// <param name="TargetCode">Target dictionary code.</param>
/// <param name="TargetTerm">Target dictionary term.</param>
/// <param name="TargetLevel">Optional hierarchy level.</param>
/// <param name="Status">Rule status (<c>ACTIVE</c> or <c>INACTIVE</c>).</param>
/// <param name="ImportJobId">Bulk import job identifier.</param>
/// <param name="CreatedBy">Actor identifier who imported the rule.</param>
/// <param name="CreatedAt">UTC creation timestamp.</param>
/// <param name="ReasonForChange">21 CFR Part 11 audit reason.</param>
[JsonConverter(typeof(SynonymRuleResponseJsonConverter))]
public sealed record SynonymRuleResponse(
    Guid Id,
    string Scope,
    string? StudyKey,
    string VerbatimText,
    string DictionaryType,
    string DictionaryVersion,
    string TargetCode,
    string TargetTerm,
    string? TargetLevel,
    string Status,
    Guid ImportJobId,
    string CreatedBy,
    DateTime CreatedAt,
    string ReasonForChange);

/// <summary>Bulk synonym import execution ledger DTO.</summary>
/// <param name="Id">Import job identifier.</param>
/// <param name="Scope">Import scope (<c>STUDY</c> or <c>ENTERPRISE</c>).</param>
/// <param name="StudyKey">Optional study code.</param>
/// <param name="FileName">Uploaded file name.</param>
/// <param name="FileHash">SHA-256 hex digest of the uploaded file.</param>
/// <param name="TotalRows">Total data rows parsed.</param>
/// <param name="ValidRows">Imported valid row count.</param>
/// <param name="DuplicateRows">Duplicate row count.</param>
/// <param name="InvalidRows">Invalid row count.</param>
/// <param name="Status">Execution status.</param>
/// <param name="CreatedBy">Actor identifier who ran the import.</param>
/// <param name="CreatedAt">UTC creation timestamp.</param>
/// <param name="ReasonForChange">21 CFR Part 11 audit reason.</param>
[JsonConverter(typeof(BulkSynonymImportJobResponseJsonConverter))]
public sealed record BulkSynonymImportJobResponse(
    Guid Id,
    string Scope,
    string? StudyKey,
    string FileName,
    string FileHash,
    int TotalRows,
    int ValidRows,
    int DuplicateRows,
    int InvalidRows,
    string Status,
    string CreatedBy,
    DateTime CreatedAt,
    string ReasonForChange);

/// <summary>Response returned by <c>POST /api/v1/folio/coding/synonyms/import</c>.</summary>
/// <param name="Job">Recorded import job summary.</param>
/// <param name="ImportedRules">Synonym rules persisted in the transaction.</param>
public sealed record BulkImportExecutionResponse(
    BulkSynonymImportJobResponse Job,
    IReadOnlyList<SynonymRuleResponse> ImportedRules);

/// <summary>Application service contract for Folio coding synonym validation, import, query, and deactivation.</summary>
public interface IFolioSynonymImportService
{
    /// <summary>Parses and validates a CSV or XLSX synonym file without mutating database state.</summary>
    Task<PreflightValidationReportResponse> ValidatePreflightAsync(
        GxPCallerContext caller,
        byte[] fileBytes,
        string fileName,
        string scope,
        string? studyKey,
        CancellationToken cancellationToken = default);

    /// <summary>Parses, validates, and atomically imports synonym rules and job ledger rows in schema <c>folio</c>.</summary>
    Task<BulkImportExecutionResponse> ImportSynonymRulesAsync(
        GxPCallerContext caller,
        byte[] fileBytes,
        string fileName,
        string scope,
        string? studyKey,
        string changeReason,
        CancellationToken cancellationToken = default);

    /// <summary>Lists active synonym rules for the caller's tenant and optional study (plus enterprise rules).</summary>
    Task<IReadOnlyList<SynonymRuleResponse>> GetActiveSynonymRulesAsync(
        GxPCallerContext caller,
        string? studyKey = null,
        CancellationToken cancellationToken = default);

    /// <summary>Lists bulk synonym import jobs for the caller's tenant and optional study.</summary>
    Task<IReadOnlyList<BulkSynonymImportJobResponse>> GetImportJobsAsync(
        GxPCallerContext caller,
        string? studyKey = null,
        CancellationToken cancellationToken = default);

    /// <summary>Deactivates an active synonym rule with an audited reason for change.</summary>
    Task<bool> DeactivateRuleAsync(
        GxPCallerContext caller,
        Guid id,
        string changeReason,
        CancellationToken cancellationToken = default);

    /// <summary>Fetches a single synonym rule by ID scoped to the caller's tenant.</summary>
    Task<SynonymRuleResponse?> GetRuleByIdAsync(
        GxPCallerContext caller,
        Guid id,
        CancellationToken cancellationToken = default);
}
