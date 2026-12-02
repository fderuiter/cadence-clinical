using System;
using System.Collections.Frozen;
using System.IO;
using System.Text;

using Microsoft.AspNetCore.Http;

namespace Cadence.Apps.Etmf.Application;

public static partial class EtmfClassificationEngine
{
    public const string PdfMimeType = "application/pdf";
    public const string PlainTextMimeType = "text/plain";
    public const string MsWordMimeType = "application/msword";
    public const string DocxMimeType = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";
    public const string OctetStreamMimeType = "application/octet-stream";

    private static readonly FrozenSet<string> AllowedUploadMimeTypes = new[]
    {
        PdfMimeType,
        PlainTextMimeType,
        MsWordMimeType,
        DocxMimeType,
    }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> AllowedUploadExtensions = new[]
    {
        ".pdf",
        ".txt",
        ".doc",
        ".docx",
    }.ToFrozenSet(StringComparer.Ordinal);

    public static bool HasPdfMagicBytes(ReadOnlySpan<byte> bytes) =>
        bytes.StartsWith("%PDF-"u8);

    internal static string NormalizeMimeType(string? rawMimeType)
    {
        if (string.IsNullOrWhiteSpace(rawMimeType))
        {
            return string.Empty;
        }

        int parameterSeparator = rawMimeType.IndexOf(';', StringComparison.Ordinal);
        ReadOnlySpan<char> mediaType = parameterSeparator >= 0
            ? rawMimeType.AsSpan(0, parameterSeparator)
            : rawMimeType.AsSpan();
        return mediaType.Trim().ToString().ToLowerInvariant();
    }

    internal static IResult? TryPrepareRegulatedUploadPayload(
        string filename,
        string? rawMimeType,
        string? contentBase64,
        string? rawContent,
        out byte[] payloadBytes,
        out string textExcerpt,
        out string canonicalMimeType)
    {
        canonicalMimeType = string.Empty;
        if (!TryDecodeDocumentPayload(
            contentBase64,
            rawContent,
            out payloadBytes,
            out textExcerpt,
            out var payloadError))
        {
            return TypedResults.BadRequest(new { error = payloadError });
        }

        if (!TryValidateAndCanonicalizeUploadMimeType(
            filename: filename,
            rawMimeType: rawMimeType,
            payloadBytes: payloadBytes,
            rawContentText: rawContent,
            out canonicalMimeType,
            out var mimeStatusCode,
            out var mimeError))
        {
            return TypedResults.Json(new { error = mimeError }, statusCode: mimeStatusCode);
        }

        return null;
    }

    internal static bool TryValidateAndCanonicalizeUploadMimeType(
        string filename,
        string? rawMimeType,
        ReadOnlySpan<byte> payloadBytes,
        string? rawContentText,
        out string canonicalMimeType,
        out int errorStatusCode,
        out string? errorMessage)
    {
        canonicalMimeType = string.Empty;
        errorStatusCode = StatusCodes.Status400BadRequest;
        errorMessage = null;

        string extension = Path.GetExtension(filename).Trim().ToLowerInvariant();
        if (extension.Length > 0 && !AllowedUploadExtensions.Contains(extension))
        {
            errorStatusCode = StatusCodes.Status415UnsupportedMediaType;
            errorMessage = $"Unsupported document file extension '{extension}'. Allowed extensions are .pdf, .txt, .doc, and .docx.";
            return false;
        }

        string normalizedMime = NormalizeMimeType(rawMimeType);
        if (string.IsNullOrEmpty(normalizedMime))
        {
            normalizedMime = extension switch
            {
                ".txt" => PlainTextMimeType,
                ".doc" => MsWordMimeType,
                ".docx" => DocxMimeType,
                _ => PdfMimeType,
            };
        }

        if (!AllowedUploadMimeTypes.Contains(normalizedMime))
        {
            errorStatusCode = StatusCodes.Status415UnsupportedMediaType;
            errorMessage = $"Unsupported document MIME type '{rawMimeType?.Trim()}'. Allowed MIME types are application/pdf, text/plain, application/msword, and application/vnd.openxmlformats-officedocument.wordprocessingml.document.";
            return false;
        }

        if (ContainsActiveWebMarkup(payloadBytes, rawContentText))
        {
            errorStatusCode = StatusCodes.Status400BadRequest;
            errorMessage = "Active HTML, SVG, or script payloads are not permitted in regulated eTMF uploads.";
            return false;
        }

        bool declaresPdf = string.Equals(normalizedMime, PdfMimeType, StringComparison.Ordinal)
            || string.Equals(extension, ".pdf", StringComparison.Ordinal);

        if (declaresPdf)
        {
            if (string.Equals(extension, ".pdf", StringComparison.Ordinal)
                && !string.Equals(normalizedMime, PdfMimeType, StringComparison.Ordinal))
            {
                errorStatusCode = StatusCodes.Status400BadRequest;
                errorMessage = $"Filename '{filename}' has a .pdf extension that conflicts with declared MIME type '{normalizedMime}'.";
                return false;
            }

            if (extension.Length > 0
                && !string.Equals(extension, ".pdf", StringComparison.Ordinal)
                && string.Equals(normalizedMime, PdfMimeType, StringComparison.Ordinal))
            {
                errorStatusCode = StatusCodes.Status400BadRequest;
                errorMessage = $"Filename '{filename}' has a '{extension}' extension that conflicts with declared MIME type '{PdfMimeType}'.";
                return false;
            }

            if (!HasPdfMagicBytes(payloadBytes))
            {
                errorStatusCode = StatusCodes.Status400BadRequest;
                errorMessage = "Documents declared as application/pdf or using a .pdf filename must begin with a valid '%PDF-' magic header.";
                return false;
            }

            canonicalMimeType = PdfMimeType;
            return true;
        }

        canonicalMimeType = normalizedMime;
        return true;
    }

    internal static string ResolveSafeDownloadMimeType(string? storedMimeType, ReadOnlySpan<byte> payloadBytes)
    {
        if (ContainsActiveWebMarkup(payloadBytes, null))
        {
            return OctetStreamMimeType;
        }

        string normalized = NormalizeMimeType(storedMimeType);
        if (!AllowedUploadMimeTypes.Contains(normalized))
        {
            return OctetStreamMimeType;
        }

        if (string.Equals(normalized, PdfMimeType, StringComparison.Ordinal) && !HasPdfMagicBytes(payloadBytes))
        {
            return OctetStreamMimeType;
        }

        return normalized;
    }

    internal static bool ContainsActiveWebMarkup(ReadOnlySpan<byte> bytes, string? rawText)
    {
        int byteSampleLength = Math.Min(bytes.Length, MaxStoredExcerptChars);
        if (byteSampleLength > 0)
        {
            string byteSample = Encoding.Latin1.GetString(bytes[..byteSampleLength]);
            if (ContainsActiveWebMarkupInSample(byteSample))
            {
                return true;
            }
        }

        if (!string.IsNullOrEmpty(rawText))
        {
            int textSampleLength = Math.Min(rawText.Length, MaxStoredExcerptChars);
            if (ContainsActiveWebMarkupInSample(rawText.AsSpan(0, textSampleLength)))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsActiveWebMarkupInSample(ReadOnlySpan<char> sample)
    {
        ReadOnlySpan<char> trimmed = sample.TrimStart();
        if (trimmed.StartsWith("\uFEFF", StringComparison.Ordinal))
        {
            trimmed = trimmed[1..].TrimStart();
        }
        else if (trimmed.StartsWith("\u00EF\u00BB\u00BF", StringComparison.Ordinal))
        {
            trimmed = trimmed[3..].TrimStart();
        }

        if (trimmed.StartsWith("<!doctype html", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("<!doctype svg", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("<html", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("<head", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("<body", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("<svg", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("<script", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("<iframe", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("<object", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("<embed", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (trimmed.StartsWith("<?xml", StringComparison.OrdinalIgnoreCase)
            && (trimmed.Contains("<svg", StringComparison.OrdinalIgnoreCase)
                || trimmed.Contains("<html", StringComparison.OrdinalIgnoreCase)
                || trimmed.Contains("xhtml", StringComparison.OrdinalIgnoreCase)
                || trimmed.Contains("<script", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        return sample.Contains("<!doctype html", StringComparison.OrdinalIgnoreCase)
            || sample.Contains("<html", StringComparison.OrdinalIgnoreCase)
            || sample.Contains("<svg", StringComparison.OrdinalIgnoreCase)
            || sample.Contains("<script", StringComparison.OrdinalIgnoreCase)
            || sample.Contains("<iframe", StringComparison.OrdinalIgnoreCase);
    }
}
