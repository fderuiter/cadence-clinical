using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml.Linq;

using Cadence.Products.Folio.Contracts;

namespace Cadence.Products.Folio.Coding;

/// <summary>Result of parsing and validating an uploaded CSV/XLSX synonym dictionary file.</summary>
public sealed record ParsedSynonymFileResult(
    int TotalRows,
    IReadOnlyList<SynonymRowDto> ValidRows,
    IReadOnlyList<InvalidRowDetailResponse> InvalidRows,
    int DuplicateCount);

/// <summary>
/// Bounded CSV and OpenXML (.xlsx) parser for coding synonym rule uploads.
/// @req:PRD-SYS-001
/// </summary>
public static class SynonymFileParser
{
    private static readonly HashSet<string> AllowedDictionaries = new(StringComparer.OrdinalIgnoreCase)
    {
        "MEDDRA",
        "WHODRUG",
    };

    public static ParsedSynonymFileResult Parse(byte[] fileBytes, string fileName)
    {
        ArgumentNullException.ThrowIfNull(fileBytes);
        if (fileBytes.Length == 0)
        {
            throw new InvalidOperationException("Uploaded synonym file is empty.");
        }

        List<(int RowNumber, List<string> Cells)> rows = IsExcelFile(fileName)
            ? ReadXlsxRows(fileBytes)
            : ReadCsvRows(fileBytes);

        if (rows.Count == 0)
        {
            throw new InvalidOperationException("Uploaded synonym file does not contain a header row.");
        }

        Dictionary<string, int> headerMap = BuildHeaderMap(rows[0].Cells);
        if (!headerMap.TryGetValue("verbatim_text", out int verbatimCol)
            || !headerMap.TryGetValue("dictionary_type", out int dictTypeCol)
            || !headerMap.TryGetValue("target_code", out int targetCodeCol))
        {
            throw new InvalidOperationException(
                "Synonym file must contain required headers: verbatim_text, dictionary_type, target_code.");
        }

        headerMap.TryGetValue("dictionary_version", out int dictVerCol);
        bool hasDictVer = headerMap.ContainsKey("dictionary_version");
        headerMap.TryGetValue("target_term", out int targetTermCol);
        bool hasTargetTerm = headerMap.ContainsKey("target_term");
        headerMap.TryGetValue("target_level", out int targetLevelCol);
        bool hasTargetLevel = headerMap.ContainsKey("target_level");

        var validRows = new List<SynonymRowDto>();
        var invalidRows = new List<InvalidRowDetailResponse>();
        var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int duplicateCount = 0;
        int totalRows = 0;

        for (int i = 1; i < rows.Count; i++)
        {
            (int rowNumber, List<string> cells) = rows[i];
            if (cells.All(string.IsNullOrWhiteSpace))
            {
                continue;
            }

            totalRows++;
            string verbatim = TabularParsingHelpers.GetValue(cells, verbatimCol);
            string dictType = TabularParsingHelpers.GetValue(cells, dictTypeCol).ToUpperInvariant();
            string dictVersion = hasDictVer ? TabularParsingHelpers.GetValue(cells, dictVerCol) : string.Empty;
            string targetCode = TabularParsingHelpers.GetValue(cells, targetCodeCol);
            string targetTerm = hasTargetTerm ? TabularParsingHelpers.GetValue(cells, targetTermCol) : string.Empty;
            string? targetLevel = hasTargetLevel ? TabularParsingHelpers.GetValue(cells, targetLevelCol) : null;
            targetLevel = string.IsNullOrWhiteSpace(targetLevel) ? null : targetLevel.ToUpperInvariant();

            if (string.IsNullOrWhiteSpace(verbatim))
            {
                invalidRows.Add(new InvalidRowDetailResponse(rowNumber, verbatim, dictType, targetCode, "Missing verbatim_text."));
                continue;
            }

            if (!AllowedDictionaries.Contains(dictType))
            {
                invalidRows.Add(new InvalidRowDetailResponse(rowNumber, verbatim, dictType, targetCode, $"Unsupported dictionary_type '{dictType}'. Allowed: MEDDRA, WHODRUG."));
                continue;
            }

            if (string.IsNullOrWhiteSpace(targetCode))
            {
                invalidRows.Add(new InvalidRowDetailResponse(rowNumber, verbatim, dictType, targetCode, "Missing target_code."));
                continue;
            }

            if (string.IsNullOrWhiteSpace(targetTerm))
            {
                invalidRows.Add(new InvalidRowDetailResponse(rowNumber, verbatim, dictType, targetCode, "Missing target_term."));
                continue;
            }

            string dedupKey = $"{verbatim}|{dictType}|{dictVersion}|{targetCode}";
            if (!seenKeys.Add(dedupKey))
            {
                duplicateCount++;
                invalidRows.Add(new InvalidRowDetailResponse(rowNumber, verbatim, dictType, targetCode, "Duplicate synonym mapping row in file."));
                continue;
            }

            validRows.Add(new SynonymRowDto(rowNumber, verbatim, dictType, dictVersion, targetCode, targetTerm, targetLevel));
        }

        return new ParsedSynonymFileResult(totalRows, validRows, invalidRows, duplicateCount);
    }

    private static bool IsExcelFile(string fileName) =>
        !string.IsNullOrWhiteSpace(fileName)
        && (fileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase)
            || fileName.EndsWith(".xlsm", StringComparison.OrdinalIgnoreCase));

    private static List<(int RowNumber, List<string> Cells)> ReadCsvRows(byte[] fileBytes)
    {
        var result = new List<(int RowNumber, List<string> Cells)>();
        using var stream = new MemoryStream(fileBytes, writable: false);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);

        int rowNum = 0;
        while (reader.ReadLine() is { } line)
        {
            rowNum++;
            if (rowNum == 1 && string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            result.Add((rowNum, TabularParsingHelpers.SplitCsvLine(line)));
        }

        return result;
    }

    private static List<(int RowNumber, List<string> Cells)> ReadXlsxRows(byte[] fileBytes)
    {
        using var stream = new MemoryStream(fileBytes, writable: false);
        using ZipArchive zip = TabularParsingHelpers.OpenArchive(stream, TabularArchiveQuotas.Default);
        List<string> sharedStrings = TabularParsingHelpers.LoadSharedStrings(zip, null, TabularArchiveQuotas.Default);
        List<XElement> rowElements = TabularParsingHelpers.LoadWorksheetRows(zip, null, TabularArchiveQuotas.Default);

        var result = new List<(int RowNumber, List<string> Cells)>(rowElements.Count);
        int seq = 0;
        foreach (XElement rowEl in rowElements)
        {
            seq++;
            int rowNumber = int.TryParse(rowEl.Attribute("r")?.Value, out int parsed) && parsed > 0 ? parsed : seq;
            List<string> cells = TabularParsingHelpers.ExtractRowValues(rowEl, sharedStrings, TabularParsingHelpers.MaxColumnIndex);
            result.Add((rowNumber, cells));
        }

        return result;
    }

    private static Dictionary<string, int> BuildHeaderMap(IReadOnlyList<string> headers)
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < headers.Count; i++)
        {
            string normalized = NormalizeHeader(headers[i]);
            if (!string.IsNullOrEmpty(normalized) && !map.ContainsKey(normalized))
            {
                map[normalized] = i;
            }
        }

        return map;
    }

    private static string NormalizeHeader(string header)
    {
        string raw = (header ?? string.Empty).Trim().ToLowerInvariant().Replace(' ', '_').Replace('-', '_');
        return raw switch
        {
            "verbatim" or "term" or "verbatim_term" => "verbatim_text",
            "dictionary" => "dictionary_type",
            "version" => "dictionary_version",
            "code" => "target_code",
            "preferred_term" or "pt" or "coded_term" => "target_term",
            "level" => "target_level",
            _ => raw,
        };
    }
}
