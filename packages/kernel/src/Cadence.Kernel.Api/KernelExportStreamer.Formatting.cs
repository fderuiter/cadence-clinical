using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;

using Cadence.Kernel.Evidence;
using Cadence.Kernel.Exports;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.References;
using Cadence.Kernel.Time;
using Cadence.Security.Exports;

namespace Cadence.Kernel.Api;

internal static partial class KernelExportStreamer
{
    private static string EscapeCsvField(string value)
    {
        if (value.Contains(',', StringComparison.Ordinal)
            || value.Contains('"', StringComparison.Ordinal)
            || value.Contains('\n', StringComparison.Ordinal)
            || value.Contains('\r', StringComparison.Ordinal))
        {
            return $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
        }

        return value;
    }

    private static string SanitizeOid(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return "item";
        }

        var chars = raw.Select(ch => char.IsLetterOrDigit(ch) || ch is '.' or '_' or '-' ? ch : '_').ToArray();
        return new string(chars);
    }

    private static string FormatInstant(DateTimeOffset instant) =>
        instant.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    private static string FormatInstantWithOffset(DateTimeOffset instant, short? offsetMinutes) =>
        ClinicalInstant.FormatInstantWithOffset(instant, offsetMinutes);

    private static string Html(string text) => WebUtility.HtmlEncode(text);

    private static DateTimeOffset NormalizeZipTimestamp(DateTimeOffset instant)
    {
        var utc = instant.ToUniversalTime();
        var minZip = new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var maxZip = new DateTimeOffset(2107, 12, 31, 23, 59, 58, TimeSpan.Zero);
        if (utc < minZip)
        {
            return minZip;
        }

        return utc > maxZip ? maxZip : utc;
    }

    private static async Task<string> AddZipEntryAsync(
        ZipArchive archive,
        string entryPath,
        string contentType,
        DateTimeOffset entryTimestamp,
        List<BundleManifestFileEntry> manifestFiles,
        Func<Stream, CancellationToken, Task> writer,
        CancellationToken cancellationToken)
    {
        await using var buffer = new MemoryStream();
        await writer(buffer, cancellationToken).ConfigureAwait(false);
        var payload = buffer.ToArray();
        var digest = Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();

        var entry = archive.CreateEntry(entryPath, CompressionLevel.Optimal);
        entry.LastWriteTime = entryTimestamp;
        await using (var entryStream = await entry.OpenAsync(cancellationToken).ConfigureAwait(false))
        {
            await entryStream.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
            await entryStream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        manifestFiles.Add(new BundleManifestFileEntry(
            Path: entryPath,
            ContentType: contentType,
            SizeBytes: payload.LongLength,
            Sha256: digest));
        return digest;
    }

    private static Task<string> AddZipUtf8EntryAsync(
        ZipArchive archive,
        string entryPath,
        string contentType,
        string content,
        DateTimeOffset entryTimestamp,
        List<BundleManifestFileEntry> manifestFiles,
        CancellationToken cancellationToken) =>
        AddZipEntryAsync(
            archive,
            entryPath,
            contentType,
            entryTimestamp,
            manifestFiles,
            async (stream, ct) =>
            {
                var bytes = Encoding.UTF8.GetBytes(content);
                await stream.WriteAsync(bytes, ct).ConfigureAwait(false);
            },
            cancellationToken);


    private static string SanitizeIdentifierToken(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return "records";
        }

        var chars = raw
            .Trim()
            .ToLowerInvariant()
            .Select(ch => char.IsLetterOrDigit(ch) ? ch : '_')
            .ToArray();
        var cleaned = string.Join('_', new string(chars).Split('_', StringSplitOptions.RemoveEmptyEntries));
        if (string.IsNullOrEmpty(cleaned))
        {
            return "records";
        }

        return char.IsDigit(cleaned[0]) ? $"c_{cleaned}" : cleaned;
    }

    private static string SanitizeBundleToken(string raw)
    {
        var chars = raw.Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '_').ToArray();
        return chars.Length == 0 ? "item" : new string(chars);
    }

    private static string TruncateSasMemberName(string raw) =>
        raw.Length <= 32 ? raw : raw[..32].TrimEnd('_');

    private static string EscapeSasSingleQuoted(string raw) =>
        raw.Replace("'", "''", StringComparison.Ordinal).Replace('\r', ' ').Replace('\n', ' ');

    private static string EscapeSasComment(string raw) =>
        raw.Replace("*/", "* /", StringComparison.Ordinal).Replace('\r', ' ').Replace('\n', ' ');

    private static string EscapeRDoubleQuoted(string raw) =>
        raw.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace('\r', ' ')
            .Replace('\n', ' ');

    private static string EscapeRComment(string raw) =>
        raw.Replace('\r', ' ').Replace('\n', ' ');

    private enum PdfFontKind
    {
        Heading,
        Subheading,
        Body,
        Mono,
    }

    private sealed record PdfStyledLine(PdfFontKind Font, int FontSize, string Text);

    private sealed record CasebookOdmFormBucket(
        string EventOid,
        string EventName,
        bool IsScheduled,
        string SpecId,
        string FormOid,
        string ItemGroupOid,
        string FormName,
        string? FormRepeatKey,
        bool FormMasked,
        string? FormMaskReason,
        List<KernelCasebookObservationView> Observations);

    private sealed record CollectionTableSlice(
        string TableName,
        string SpecId,
        string Label,
        IReadOnlyList<ProjectedObservationRow> Rows);

    private sealed record BundleHiddenScopesView(
        bool MoreExist,
        IReadOnlyList<string> Reasons);

    private sealed record StudyExportBundleManifest(
        string Producer,
        string Format,
        string StudyRef,
        string StudyCode,
        string StudyTitle,
        string LockFilter,
        string ValidAt,
        string KnownAt,
        string GeneratedAt,
        string RequestedBy,
        KernelHiddenContentResponse Hidden,
        BundleHiddenScopesView HiddenScopes,
        IReadOnlyList<BundleManifestFileEntry> Files,
        IReadOnlyList<BundleManifestCasebookEntry> Casebooks);

    private sealed record BundleManifestFileEntry(
        string Path,
        string ContentType,
        long SizeBytes,
        string Sha256);

    private sealed record BundleManifestCasebookEntry(
        string EnrollmentRef,
        string SiteCode,
        string SubjectCode,
        bool Masked,
        string? Mask,
        string CasebookDigestSha256,
        string PdfPath,
        string PdfSha256,
        string OdmXmlPath,
        string OdmXmlSha256);

    private sealed record BundleAuditTrailPayload(
        KernelHiddenContentResponse Hidden,
        IReadOnlyList<BundleAuditEntryView> Entries);

    private sealed record BundleAuditEntryView(
        long Sequence,
        string EventKind,
        string? ObservationRef,
        int? Revision,
        DateTimeOffset RecordedAt,
        string? ActorId,
        string Summary,
        bool Masked,
        string? MaskReason);
}
