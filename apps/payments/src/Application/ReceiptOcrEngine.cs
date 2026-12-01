using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Cadence.Apps.Payments.Application;

/// <summary>
/// Extracted receipt fields and legibility metrics produced by <see cref="ReceiptOcrEngine"/>.
/// Never fabricates fallback merchant names, amounts, dates, or confidence scores when an image is unreadable.
/// </summary>
public sealed record ReceiptOcrExtractionResult(
    bool OcrReadable,
    string MerchantName,
    string ExpenseDate,
    decimal GrossAmount,
    decimal TaxDeduction,
    decimal NetAmount,
    string Category,
    double ConfidenceScore,
    string RawText,
    string? Warning = null
);

/// <summary>
/// Deterministic receipt Optical Character Recognition (OCR) and structured metadata parser (ADR-2810, PRD-PAT-002).
/// Supports raster PNG/BMP/PNM glyph recognition, PNG/JPEG/PDF/SVG embedded text layers, and raw text inputs,
/// with strict zero-fabrication guardrails when an uploaded image is blank, blurry, or unreadable.
/// </summary>
public static partial class ReceiptOcrEngine
{
    private const int GlyphWidth = 5;
    private const int GlyphHeight = 7;

    public const int MaxReceiptPayloadBytes = 10 * 1024 * 1024; // 10 MiB
    public const int MaxBase64NonWhitespaceChars = ((MaxReceiptPayloadBytes + 2) / 3) * 4;
    public const int MaxEncodedReceiptPayloadChars = 15 * 1024 * 1024; // Covers 10 MiB base64 + data: header + line wraps
    public const int MaxPngDimension = 4_096;
    public const int MaxPngChunkCount = 2_048;
    public const int MaxPngMetadataChunkBytes = 64 * 1024; // 64 KiB
    public const int MaxPngTotalMetadataBytes = 256 * 1024; // 256 KiB
    public const int MaxPngCompressionRatio = 100;
    public const int PngMetadataRatioFloorBytes = 16 * 1024; // 16 KiB
    public const int PngIdatRatioFloorBytes = 4 * 1024 * 1024; // 4 MiB
    public const int MaxExtractedRawTextChars = 256 * 1024; // 262,144 chars

    private static readonly Dictionary<char, string[]> CanonicalFont5x7 = BuildCanonicalFont5x7();
    private static readonly List<(char Ch, double[] Grid, double Aspect)> GlyphTemplates = BuildNormalizedTemplates();

    private static readonly Regex IsoDateRegex = new(
        @"\b(20\d{2})[-/](0[1-9]|1[0-2])[-/](0[1-9]|[12]\d|3[01])\b",
        RegexOptions.Compiled);

    private static readonly Regex UsDateRegex = new(
        @"\b(0?[1-9]|1[0-2])[/-](0?[1-9]|[12]\d|3[01])[/-](20\d{2})\b",
        RegexOptions.Compiled);

    private static readonly Regex NamedMonthDateRegex = new(
        @"\b(Jan(?:uary)?|Feb(?:ruary)?|Mar(?:ch)?|Apr(?:il)?|May|Jun(?:e)?|Jul(?:y)?|Aug(?:ust)?|Sep(?:t(?:ember)?)?|Oct(?:ober)?|Nov(?:ember)?|Dec(?:ember)?)\s+(\d{1,2}),?\s+(20\d{2})\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex LabeledTotalRegex = new(
        @"(?<!Sub[-\s]?)(?:Grand\s+Total|Total\s+Paid|Total\s+Due|Total\s+Amount|Total\s+Charge|Amount\s+Paid|Amount\s+Due|Balance\s+Due|Fare\s+Paid|Meal\s+Charge|Room\s+Charge|Fuel\s+Total|Net\s+Total|Total|Fare|Paid|Charge)\s*[:#-]?\s*(?:USD\s*)?\$?\s*(\d{1,6}\.\d{2})\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex CurrencyAmountRegex = new(
        @"(?:\$|USD\s*)\s*(\d{1,6}\.\d{2})\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex StandaloneAmountRegex = new(
        @"(?<!\d[/-])\b(\d{1,5}\.\d{2})\b(?![/-]\d)",
        RegexOptions.Compiled);

    private static readonly Regex ExplicitMerchantRegex = new(
        @"^\s*(?:Merchant|Vendor|Store|Station|Establishment|Payee)\s*:\s*(.+)$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Multiline);

    private static readonly string[] IgnoredHeaderPhrases =
    [
        "RECEIPT",
        "TAX INVOICE",
        "INVOICE",
        "CUSTOMER COPY",
        "MERCHANT COPY",
        "TRANSACTION RECEIPT",
        "PAYMENT RECEIPT",
        "THANK YOU"
    ];

    /// <summary>
    /// Extracts receipt metadata from raw text or a base64-encoded image/document payload.
    /// </summary>
    public static ReceiptOcrExtractionResult Extract(
        string? rawText,
        string? imageBase64,
        string? categoryHint = null)
    {
        if (!string.IsNullOrWhiteSpace(rawText))
        {
            string extractedText = CapRawText(NormalizeText(rawText));
            double legibilityFactor = string.IsNullOrWhiteSpace(extractedText) ? 0.0 : 1.0;
            return BuildExtractionResult(extractedText, legibilityFactor, warning: null, categoryHint);
        }

        if (!string.IsNullOrWhiteSpace(imageBase64))
        {
            if (!TryDecodeReceiptPayload(imageBase64, out byte[] bytes) || bytes.Length == 0)
            {
                return UnreadableImagePayloadResult();
            }

            return ExtractFromBytes(bytes, categoryHint);
        }

        return UnreadableResult("No receipt image or text content was provided for OCR extraction.");
    }

    public static ReceiptOcrExtractionResult ExtractFromBytes(byte[] bytes, string? categoryHint = null)
    {
        if (bytes is null || bytes.Length == 0 || bytes.Length > MaxReceiptPayloadBytes)
        {
            return UnreadableImagePayloadResult();
        }

        var (extractedText, legibilityFactor, warning) = ExtractTextFromBytes(bytes);
        return BuildExtractionResult(CapRawText(extractedText), legibilityFactor, warning, categoryHint);
    }

    internal static ReceiptOcrExtractionResult ExtractDecodedOrFallback(
        byte[] decodedImageBytes,
        string? rawImagePayload,
        string? rawText,
        string? categoryHint = null)
    {
        if (decodedImageBytes.Length > 0)
        {
            return ExtractFromBytes(decodedImageBytes, categoryHint);
        }

        if (!string.IsNullOrWhiteSpace(rawImagePayload))
        {
            return UnreadableImagePayloadResult();
        }

        return Extract(rawText: rawText, imageBase64: null, categoryHint: categoryHint);
    }

    private static ReceiptOcrExtractionResult BuildExtractionResult(
        string extractedText,
        double legibilityFactor,
        string? warning,
        string? categoryHint)
    {
        if (string.IsNullOrWhiteSpace(extractedText) || !ContainsMeaningfulTokens(extractedText))
        {
            return UnreadableResult(warning ?? "Unable to extract readable receipt text from the uploaded image. Please verify the image clarity or enter details manually.");
        }

        string expenseDate = ParseExpenseDate(extractedText);
        decimal grossAmount = ParseGrossAmount(extractedText);
        string merchantName = ParseMerchantName(extractedText);
        string category = InferCategory(extractedText, merchantName, categoryHint);

        bool hasMerchant = !string.IsNullOrWhiteSpace(merchantName);
        bool hasAmount = grossAmount > 0m;
        bool hasDate = !string.IsNullOrWhiteSpace(expenseDate);

        if (!hasMerchant && !hasAmount)
        {
            return new ReceiptOcrExtractionResult(
                OcrReadable: false,
                MerchantName: string.Empty,
                ExpenseDate: expenseDate,
                GrossAmount: 0m,
                TaxDeduction: 0m,
                NetAmount: 0m,
                Category: category,
                ConfidenceScore: 0.0,
                RawText: extractedText,
                Warning: warning ?? "No recognizable merchant or payment amount was found on the uploaded receipt."
            );
        }

        double completeness = 0.0;
        if (hasMerchant)
        {
            completeness += 0.36;
        }
        if (hasAmount)
        {
            completeness += 0.46;
        }
        if (hasDate)
        {
            completeness += 0.16;
        }

        // Clean complete receipt -> 0.98; missing date -> ~0.82; missing merchant -> ~0.62; blurry image scales down proportionally.
        double rawConfidence = Math.Clamp(completeness * legibilityFactor, 0.0, 0.98);
        if (!hasAmount)
        {
            rawConfidence = Math.Min(rawConfidence, 0.45);
        }
        else if (!hasMerchant)
        {
            rawConfidence = Math.Min(rawConfidence, 0.65);
        }

        double confidenceScore = Math.Round(rawConfidence, 2, MidpointRounding.AwayFromZero);

        decimal taxDeduction = 0m;
        if (string.Equals(category, "MEAL", StringComparison.OrdinalIgnoreCase) && grossAmount > 75.00m)
        {
            taxDeduction = Math.Round((grossAmount - 75.00m) * 0.15m, 2);
        }

        decimal netAmount = Math.Round(Math.Max(0m, grossAmount - taxDeduction), 2);
        string? lowClarityNote = confidenceScore < 0.90
            ? (warning ?? "Receipt scan confidence is below 90%; please review extracted fields before submitting.")
            : warning;

        return new ReceiptOcrExtractionResult(
            OcrReadable: hasAmount && hasMerchant,
            MerchantName: merchantName,
            ExpenseDate: expenseDate,
            GrossAmount: grossAmount,
            TaxDeduction: taxDeduction,
            NetAmount: netAmount,
            Category: category,
            ConfidenceScore: confidenceScore,
            RawText: extractedText,
            Warning: lowClarityNote
        );
    }

    /// <summary>
    /// Renders a genuine raster PNG image containing printed receipt lines (with zero embedded text metadata chunks),
    /// optionally applying box-blur and low-contrast degradation to simulate blurry mobile camera captures.
    /// </summary>
    public static byte[] RenderReceiptPng(IReadOnlyList<string> lines, int scale = 3, int blurRadius = 0, byte inkLevel = 20, byte paperLevel = 250)
    {
        ArgumentNullException.ThrowIfNull(lines);
        int effectiveScale = Math.Clamp(scale, 2, 6);
        int charStepX = (GlyphWidth + 2) * effectiveScale;
        int lineStepY = (GlyphHeight + 5) * effectiveScale;
        int marginX = 12 * effectiveScale;
        int marginY = 10 * effectiveScale;

        int maxChars = lines.Count == 0 ? 10 : Math.Max(10, lines.Max(l => l?.Length ?? 0));
        int width = marginX * 2 + maxChars * charStepX;
        int height = marginY * 2 + Math.Max(1, lines.Count) * lineStepY;

        byte[] gray = new byte[width * height];
        Array.Fill(gray, paperLevel);

        for (int lineIdx = 0; lineIdx < lines.Count; lineIdx++)
        {
            string line = (lines[lineIdx] ?? string.Empty).ToUpperInvariant();
            int baseY = marginY + lineIdx * lineStepY;
            for (int charIdx = 0; charIdx < line.Length; charIdx++)
            {
                char ch = line[charIdx];
                if (ch == ' ' || !CanonicalFont5x7.TryGetValue(ch, out string[]? rows))
                {
                    continue;
                }

                int baseX = marginX + charIdx * charStepX;
                for (int gy = 0; gy < GlyphHeight; gy++)
                {
                    string row = rows[gy];
                    for (int gx = 0; gx < GlyphWidth; gx++)
                    {
                        if (row[gx] != '#')
                        {
                            continue;
                        }

                        for (int sy = 0; sy < effectiveScale; sy++)
                        {
                            int py = baseY + gy * effectiveScale + sy;
                            if ((uint)py >= (uint)height)
                            {
                                continue;
                            }

                            for (int sx = 0; sx < effectiveScale; sx++)
                            {
                                int px = baseX + gx * effectiveScale + sx;
                                if ((uint)px < (uint)width)
                                {
                                    gray[py * width + px] = inkLevel;
                                }
                            }
                        }
                    }
                }
            }
        }

        if (blurRadius > 0)
        {
            gray = ApplyBoxBlur(gray, width, height, blurRadius);
        }

        return EncodeGrayscalePng(gray, width, height);
    }

    private static ReceiptOcrExtractionResult UnreadableImagePayloadResult() =>
        UnreadableResult("The uploaded receipt file could not be decoded as valid image data.");

    private static ReceiptOcrExtractionResult UnreadableResult(string warning) =>
        new(
            OcrReadable: false,
            MerchantName: string.Empty,
            ExpenseDate: string.Empty,
            GrossAmount: 0m,
            TaxDeduction: 0m,
            NetAmount: 0m,
            Category: string.Empty,
            ConfidenceScore: 0.0,
            RawText: string.Empty,
            Warning: warning
        );

    public static bool TryDecodeReceiptPayload(string? payload, out byte[] bytes) =>
        PngReceiptDecoder.TryDecodeReceiptPayload(payload, out bytes);

    private static string CapRawText(string text) =>
        text.Length <= MaxExtractedRawTextChars ? text : text[..MaxExtractedRawTextChars];

    private static byte[] ApplyBoxBlur(byte[] src, int width, int height, int radius)
    {
        byte[] dst = new byte[src.Length];
        for (int y = 0; y < height; y++)
        {
            int y0 = Math.Max(0, y - radius);
            int y1 = Math.Min(height - 1, y + radius);
            for (int x = 0; x < width; x++)
            {
                int x0 = Math.Max(0, x - radius);
                int x1 = Math.Min(width - 1, x + radius);
                int sum = 0;
                int count = 0;
                for (int yy = y0; yy <= y1; yy++)
                {
                    int row = yy * width;
                    for (int xx = x0; xx <= x1; xx++)
                    {
                        sum += src[row + xx];
                        count++;
                    }
                }
                // Compress contrast toward mid-gray as blur increases to model out-of-focus camera capture
                int avg = sum / Math.Max(1, count);
                int washed = (avg * 2 + 195) / 3;
                dst[y * width + x] = (byte)Math.Clamp(washed, 0, 255);
            }
        }
        return dst;
    }

    private static byte[] EncodeGrayscalePng(byte[] gray, int width, int height)
    {
        using var ms = new MemoryStream();
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(ihdr[..4], (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(ihdr.Slice(4, 4), (uint)height);
        ihdr[8] = 8; // bit depth 8
        ihdr[9] = 0; // grayscale
        ihdr[10] = 0;
        ihdr[11] = 0;
        ihdr[12] = 0;
        WritePngChunk(ms, "IHDR"u8, ihdr);

        byte[] scanlines = new byte[(width + 1) * height];
        for (int y = 0; y < height; y++)
        {
            scanlines[y * (width + 1)] = 0; // filter None
            Buffer.BlockCopy(gray, y * width, scanlines, y * (width + 1) + 1, width);
        }

        using var idatCompressed = new MemoryStream();
        using (var zlib = new ZLibStream(idatCompressed, CompressionLevel.Fastest, leaveOpen: true))
        {
            zlib.Write(scanlines);
        }
        WritePngChunk(ms, "IDAT"u8, idatCompressed.ToArray());
        WritePngChunk(ms, "IEND"u8, []);

        return ms.ToArray();
    }

    private static void WritePngChunk(Stream stream, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> lenBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(lenBytes, (uint)data.Length);
        stream.Write(lenBytes);
        stream.Write(type);
        if (!data.IsEmpty)
        {
            stream.Write(data);
        }

        uint crc = ComputePngCrc32(type, data);
        Span<byte> crcBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBytes, crc);
        stream.Write(crcBytes);
    }

    private static uint ComputePngCrc32(ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        uint crc = 0xFFFFFFFFu;
        crc = UpdateCrc32(crc, type);
        crc = UpdateCrc32(crc, data);
        return crc ^ 0xFFFFFFFFu;
    }

    private static uint UpdateCrc32(uint crc, ReadOnlySpan<byte> bytes)
    {
        foreach (byte b in bytes)
        {
            crc ^= b;
            for (int k = 0; k < 8; k++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            }
        }
        return crc;
    }

    private static List<(char Ch, double[] Grid, double Aspect)> BuildNormalizedTemplates()
    {
        var list = new List<(char, double[], double)>();
        const int scale = 4;
        foreach (var (ch, rows) in CanonicalFont5x7)
        {
            int w = GlyphWidth * scale;
            int h = GlyphHeight * scale;
            bool[] bmp = new bool[w * h];
            int minX = w, maxX = -1, minY = h, maxY = -1;

            for (int gy = 0; gy < GlyphHeight; gy++)
            {
                for (int gx = 0; gx < GlyphWidth; gx++)
                {
                    if (rows[gy][gx] != '#') continue;
                    for (int sy = 0; sy < scale; sy++)
                    {
                        for (int sx = 0; sx < scale; sx++)
                        {
                            int px = gx * scale + sx;
                            int py = gy * scale + sy;
                            bmp[py * w + px] = true;
                            if (px < minX) minX = px;
                            if (px > maxX) maxX = px;
                            if (py < minY) minY = py;
                            if (py > maxY) maxY = py;
                        }
                    }
                }
            }

            if (maxX < minX || maxY < minY)
            {
                continue;
            }

            int bw = maxX - minX + 1;
            int bh = maxY - minY + 1;
            double[] grid = SampleNormalizedGrid(bmp, w, minX, minY, bw, bh, 10, 14);
            list.Add((ch, grid, (double)bw / Math.Max(1, bh)));
        }
        return list;
    }

    private static Dictionary<char, string[]> BuildCanonicalFont5x7() => new()
    {
        ['A'] = [" ### ", "#   #", "#   #", "#####", "#   #", "#   #", "#   #"],
        ['B'] = ["#### ", "#   #", "#   #", "#### ", "#   #", "#   #", "#### "],
        ['C'] = [" ####", "#    ", "#    ", "#    ", "#    ", "#    ", " ####"],
        ['D'] = ["#### ", "#   #", "#   #", "#   #", "#   #", "#   #", "#### "],
        ['E'] = ["#####", "#    ", "#    ", "#### ", "#    ", "#    ", "#####"],
        ['F'] = ["#####", "#    ", "#    ", "#### ", "#    ", "#    ", "#    "],
        ['G'] = [" ####", "#    ", "#    ", "# ###", "#   #", "#   #", " ####"],
        ['H'] = ["#   #", "#   #", "#   #", "#####", "#   #", "#   #", "#   #"],
        ['I'] = [" ### ", "  #  ", "  #  ", "  #  ", "  #  ", "  #  ", " ### "],
        ['J'] = ["  ###", "   # ", "   # ", "   # ", "#  # ", "#  # ", " ##  "],
        ['K'] = ["#   #", "#  # ", "# #  ", "##   ", "# #  ", "#  # ", "#   #"],
        ['L'] = ["#    ", "#    ", "#    ", "#    ", "#    ", "#    ", "#####"],
        ['M'] = ["#   #", "## ##", "# # #", "#   #", "#   #", "#   #", "#   #"],
        ['N'] = ["#   #", "##  #", "# # #", "#  ##", "#   #", "#   #", "#   #"],
        ['O'] = [" ### ", "#   #", "#   #", "#   #", "#   #", "#   #", " ### "],
        ['P'] = ["#### ", "#   #", "#   #", "#### ", "#    ", "#    ", "#    "],
        ['Q'] = [" ### ", "#   #", "#   #", "#   #", "# # #", "#  # ", " ## #"],
        ['R'] = ["#### ", "#   #", "#   #", "#### ", "# #  ", "#  # ", "#   #"],
        ['S'] = [" ####", "#    ", "#    ", " ### ", "    #", "    #", "#### "],
        ['T'] = ["#####", "  #  ", "  #  ", "  #  ", "  #  ", "  #  ", "  #  "],
        ['U'] = ["#   #", "#   #", "#   #", "#   #", "#   #", "#   #", " ### "],
        ['V'] = ["#   #", "#   #", "#   #", "#   #", "#   #", " # # ", "  #  "],
        ['W'] = ["#   #", "#   #", "#   #", "#   #", "# # #", "## ##", "#   #"],
        ['X'] = ["#   #", "#   #", " # # ", "  #  ", " # # ", "#   #", "#   #"],
        ['Y'] = ["#   #", "#   #", " # # ", "  #  ", "  #  ", "  #  ", "  #  "],
        ['Z'] = ["#####", "    #", "   # ", "  #  ", " #   ", "#    ", "#####"],
        ['0'] = [" ### ", "#  ##", "# # #", "# # #", "##  #", "#   #", " ### "],
        ['1'] = ["  #  ", " ##  ", "  #  ", "  #  ", "  #  ", "  #  ", " ### "],
        ['2'] = [" ### ", "#   #", "    #", "  ## ", " #   ", "#    ", "#####"],
        ['3'] = ["#### ", "    #", "    #", " ### ", "    #", "    #", "#### "],
        ['4'] = ["#   #", "#   #", "#   #", "#####", "    #", "    #", "    #"],
        ['5'] = ["#####", "#    ", "#    ", "#### ", "    #", "    #", "#### "],
        ['6'] = [" ### ", "#    ", "#    ", "#### ", "#   #", "#   #", " ### "],
        ['7'] = ["#####", "    #", "   # ", "  #  ", " #   ", " #   ", " #   "],
        ['8'] = [" ### ", "#   #", "#   #", " ### ", "#   #", "#   #", " ### "],
        ['9'] = [" ### ", "#   #", "#   #", " ####", "    #", "    #", " ### "],
        ['$'] = ["  #  ", " ####", "# #  ", " ### ", "  # #", "#### ", "  #  "],
        ['.'] = ["     ", "     ", "     ", "     ", "     ", " ##  ", " ##  "],
        ['-'] = ["     ", "     ", "     ", "#####", "     ", "     ", "     "],
        ['/'] = ["    #", "    #", "   # ", "  #  ", " #   ", "#    ", "#    "],
        [':'] = ["     ", " ##  ", " ##  ", "     ", " ##  ", " ##  ", "     "],
        ['&'] = [" ##  ", "#  # ", " ##  ", "### #", "#  # ", "#  # ", " ### "]
    };
}
