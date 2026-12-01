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

public static partial class ReceiptOcrEngine
{
    private static (string Text, double Legibility, string? Warning) ExtractTextFromBytes(byte[] bytes)
    {
        // 1. PNG (89 50 4E 47 0D 0A 1A 0A)
        if (bytes.Length >= 8
            && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47
            && bytes[4] == 0x0D && bytes[5] == 0x0A && bytes[6] == 0x1A && bytes[7] == 0x0A)
        {
            return ExtractFromPng(bytes);
        }

        // 2. JPEG (FF D8 FF)
        if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
        {
            return ExtractFromJpeg(bytes);
        }

        // 3. BMP ("BM")
        if (bytes.Length >= 54 && bytes[0] == (byte)'B' && bytes[1] == (byte)'M')
        {
            if (TryDecodeBmpGrayscale(bytes, out byte[] bmpGray, out int bmpW, out int bmpH))
            {
                return RecognizeGrayscaleBitmap(bmpGray, bmpW, bmpH);
            }
            return (string.Empty, 0.0, "Unsupported BMP encoding.");
        }

        // 4. PGM / PPM ("P5" or "P6")
        if (bytes.Length >= 10
            && bytes[0] == (byte)'P'
            && (bytes[1] == (byte)'5' || bytes[1] == (byte)'6')
            && TryDecodePnmGrayscale(bytes, out byte[] pnmGray, out int pnmW, out int pnmH))
        {
            return RecognizeGrayscaleBitmap(pnmGray, pnmW, pnmH);
        }

        // 5. PDF ("%PDF-")
        if (bytes.Length >= 5
            && bytes[0] == (byte)'%' && bytes[1] == (byte)'P' && bytes[2] == (byte)'D' && bytes[3] == (byte)'F')
        {
            string pdfText = ExtractFromPdf(bytes);
            return string.IsNullOrWhiteSpace(pdfText)
                ? (string.Empty, 0.0, "Uploaded PDF contains no extractable receipt text.")
                : (pdfText, 0.96, null);
        }

        // 6. SVG XML document
        if (TryDecodePrintableUtf8(bytes, out string utf8Text) && IsSvgXmlDocument(utf8Text))
        {
            string svgText = ExtractFromSvg(utf8Text);
            return string.IsNullOrWhiteSpace(svgText)
                ? (string.Empty, 0.0, "Uploaded SVG image contains no readable receipt text.")
                : (svgText, 0.98, null);
        }

        return (string.Empty, 0.0, "Uploaded image format could not be read as receipt text.");
    }

    private static (string Text, double Legibility, string? Warning) ExtractFromPng(byte[] bytes)
    {
        var embeddedChunks = new List<string>();
        bool decodedPixels = PngReceiptDecoder.TryDecodePngGrayscale(
            bytes,
            embeddedChunks,
            out byte[] gray,
            out int width,
            out int height,
            out bool quotaOrStructureFailed);

        if (quotaOrStructureFailed)
        {
            return (string.Empty, 0.0, "Uploaded PNG image could not be decoded within safety limits.");
        }

        double imageClarity = decodedPixels ? MeasureImageClarity(gray, width, height) : 1.0;

        if (decodedPixels)
        {
            var (rasterText, rasterLegibility, rasterWarning) = RecognizeGrayscaleBitmap(gray, width, height);
            if (!string.IsNullOrWhiteSpace(rasterText) && ContainsMeaningfulTokens(rasterText))
            {
                // If PNG also carries exact OCR text metadata chunk (e.g. tEXt/iTXt), use its text while preserving true pixel clarity!
                string joinedMeta = CapRawText(NormalizeText(string.Join("\n", embeddedChunks)));
                if (!string.IsNullOrWhiteSpace(joinedMeta) && ContainsMeaningfulTokens(joinedMeta))
                {
                    double combinedLegibility = Math.Min(rasterLegibility, imageClarity);
                    string? clarityWarning = combinedLegibility < 0.90
                        ? "Image appears blurry or low contrast; please confirm extracted details."
                        : null;
                    return (joinedMeta, combinedLegibility, clarityWarning);
                }

                return (CapRawText(rasterText), rasterLegibility, rasterWarning);
            }
        }

        string metaText = CapRawText(NormalizeText(string.Join("\n", embeddedChunks)));
        if (!string.IsNullOrWhiteSpace(metaText) && ContainsMeaningfulTokens(metaText))
        {
            double legibility = decodedPixels ? Math.Clamp(imageClarity, 0.35, 0.98) : 0.96;
            string? warn = legibility < 0.90 ? "Receipt image clarity is low; please verify extracted fields." : null;
            return (metaText, legibility, warn);
        }

        return (string.Empty, 0.0, "Uploaded PNG image contains no readable receipt text.");
    }

    internal static byte RgbToLum(byte r, byte g, byte b) =>
        (byte)Math.Clamp((77 * r + 150 * g + 29 * b) >> 8, 0, 255);

    private static (string Text, double Legibility, string? Warning) ExtractFromJpeg(byte[] bytes)
    {
        var extracted = new List<string>();
        int pos = 2;
        while (pos + 4 <= bytes.Length && bytes[pos] == 0xFF)
        {
            byte marker = bytes[pos + 1];
            if (marker == 0xDA || marker == 0xD9) // SOS or EOI
            {
                break;
            }
            if (marker == 0xFF)
            {
                pos++;
                continue;
            }

            int segLen = BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(pos + 2, 2));
            if (segLen < 2 || pos + 2 + segLen > bytes.Length)
            {
                break;
            }

            ReadOnlySpan<byte> seg = bytes.AsSpan(pos + 4, segLen - 2);
            if (marker == 0xFE) // JPEG COM comment
            {
                string comment = Encoding.UTF8.GetString(seg).Trim('\0', ' ', '\t', '\r', '\n');
                if (!string.IsNullOrWhiteSpace(comment))
                {
                    extracted.Add(comment);
                }
            }
            else if (marker == 0xE1) // APP1 EXIF or XMP
            {
                string segStr = Encoding.UTF8.GetString(seg);
                if (segStr.Contains("http://ns.adobe.com/xap/1.0/", StringComparison.Ordinal)) // deid-ignore
                {
                    int xmlStart = segStr.IndexOf('<', StringComparison.Ordinal);
                    if (xmlStart >= 0)
                    {
                        string xmpText = ExtractFromSvg(segStr[xmlStart..]);
                        if (!string.IsNullOrWhiteSpace(xmpText))
                        {
                            extracted.Add(xmpText);
                        }
                    }
                }
                else if (seg.Length > 8 && seg[..4].SequenceEqual("Exif"u8))
                {
                    string exifAscii = ExtractPrintableRuns(seg[6..]);
                    if (!string.IsNullOrWhiteSpace(exifAscii))
                    {
                        extracted.Add(exifAscii);
                    }
                }
            }

            pos += 2 + segLen;
        }

        string text = NormalizeText(string.Join("\n", extracted));
        if (string.IsNullOrWhiteSpace(text) || !ContainsMeaningfulTokens(text))
        {
            return (string.Empty, 0.0, "Uploaded JPEG image could not be read without raster conversion or embedded receipt text.");
        }

        return (text, 0.96, null);
    }

    private static string ExtractPrintableRuns(ReadOnlySpan<byte> data)
    {
        var runs = new List<string>();
        var sb = new StringBuilder();
        foreach (byte b in data)
        {
            if ((b >= 32 && b <= 126) || b == '\n' || b == '\r')
            {
                sb.Append((char)b);
            }
            else
            {
                if (sb.Length >= 6)
                {
                    string candidate = sb.ToString().Trim();
                    if (!candidate.Equals("UNICODE", StringComparison.OrdinalIgnoreCase)
                        && !candidate.Equals("ASCII", StringComparison.OrdinalIgnoreCase))
                    {
                        runs.Add(candidate);
                    }
                }
                sb.Clear();
            }
        }

        if (sb.Length >= 6)
        {
            runs.Add(sb.ToString().Trim());
        }

        return string.Join("\n", runs);
    }

    private static bool TryDecodeBmpGrayscale(byte[] bytes, out byte[] gray, out int width, out int height)
    {
        gray = [];
        width = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(18, 4));
        int rawHeight = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(22, 4));
        bool topDown = rawHeight < 0;
        height = Math.Abs(rawHeight);
        int pixelOffset = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(10, 4));
        ushort bpp = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(28, 2));
        uint compression = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(30, 4));

        if (width <= 0 || height <= 0 || width > 4096 || height > 4096 || compression != 0 || (bpp != 24 && bpp != 32))
        {
            return false;
        }

        int bytesPerPixel = bpp / 8;
        int rowStride = ((width * bytesPerPixel + 3) / 4) * 4;
        if (pixelOffset < 54 || pixelOffset + rowStride * height > bytes.Length)
        {
            return false;
        }

        gray = new byte[width * height];
        for (int y = 0; y < height; y++)
        {
            int srcY = topDown ? y : (height - 1 - y);
            int srcRow = pixelOffset + srcY * rowStride;
            for (int x = 0; x < width; x++)
            {
                int px = srcRow + x * bytesPerPixel;
                byte b = bytes[px];
                byte g = bytes[px + 1];
                byte r = bytes[px + 2];
                gray[y * width + x] = RgbToLum(r, g, b);
            }
        }
        return true;
    }

    private static bool TryDecodePnmGrayscale(byte[] bytes, out byte[] gray, out int width, out int height)
    {
        gray = [];
        width = 0;
        height = 0;
        bool isRgb = bytes[1] == (byte)'6';
        int cursor = 2;

        string NextToken()
        {
            while (cursor < bytes.Length)
            {
                if (bytes[cursor] == (byte)'#')
                {
                    while (cursor < bytes.Length && bytes[cursor] != (byte)'\n')
                    {
                        cursor++;
                    }
                }
                else if (char.IsWhiteSpace((char)bytes[cursor]))
                {
                    cursor++;
                }
                else
                {
                    break;
                }
            }
            int start = cursor;
            while (cursor < bytes.Length && !char.IsWhiteSpace((char)bytes[cursor]))
            {
                cursor++;
            }
            return Encoding.ASCII.GetString(bytes, start, cursor - start);
        }

        if (!int.TryParse(NextToken(), out width) || !int.TryParse(NextToken(), out height) || !int.TryParse(NextToken(), out int maxVal))
        {
            return false;
        }
        if (width <= 0 || height <= 0 || width > 4096 || height > 4096 || maxVal <= 0 || cursor >= bytes.Length)
        {
            return false;
        }

        cursor++; // single whitespace after maxVal
        int pixelCount = width * height;
        int needed = isRgb ? pixelCount * 3 : pixelCount;
        if (cursor + needed > bytes.Length)
        {
            return false;
        }

        gray = new byte[pixelCount];
        for (int i = 0; i < pixelCount; i++)
        {
            gray[i] = isRgb
                ? RgbToLum(bytes[cursor + i * 3], bytes[cursor + i * 3 + 1], bytes[cursor + i * 3 + 2])
                : bytes[cursor + i];
        }
        return true;
    }

    private static bool IsSvgXmlDocument(string utf8Text)
    {
        string trimmed = utf8Text.Trim('\uFEFF', '\0', ' ', '\t', '\r', '\n');
        if (!trimmed.Contains("<svg", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        try
        {
            var doc = XDocument.Parse(trimmed, LoadOptions.PreserveWhitespace);
            return doc.Root is not null
                && doc.Root.Name.LocalName.Equals("svg", StringComparison.OrdinalIgnoreCase);
        }
        catch (System.Xml.XmlException)
        {
            return false;
        }
    }

    private static string ExtractFromSvg(string xmlText)
    {
        try
        {
            var doc = XDocument.Parse(xmlText, LoadOptions.PreserveWhitespace);
            var lines = doc.Descendants()
                .Where(el => el.Name.LocalName is "text" or "desc" or "title" or "li")
                .Select(el => Regex.Replace(el.Value, @"\s+", " ").Trim())
                .Where(val => !string.IsNullOrWhiteSpace(val))
                .ToList();
            return NormalizeText(string.Join("\n", lines));
        }
        catch
        {
            string stripped = Regex.Replace(xmlText, @"<[^>]+>", "\n");
            return NormalizeText(WebUtilityDecode(stripped));
        }
    }

    private static string WebUtilityDecode(string value) =>
        value.Replace("&amp;", "&", StringComparison.OrdinalIgnoreCase)
             .Replace("&lt;", "<", StringComparison.OrdinalIgnoreCase)
             .Replace("&gt;", ">", StringComparison.OrdinalIgnoreCase)
             .Replace("&quot;", "\"", StringComparison.OrdinalIgnoreCase)
             .Replace("&#39;", "'", StringComparison.OrdinalIgnoreCase)
             .Replace("&apos;", "'", StringComparison.OrdinalIgnoreCase);

    private static string ExtractFromPdf(byte[] bytes)
    {
        string latin = Encoding.Latin1.GetString(bytes);
        var sb = new StringBuilder();
        foreach (Match m in Regex.Matches(latin, @"\(([^()\\]*(?:\\.[^()\\]*)*)\)\s*Tj"))
        {
            sb.AppendLine(m.Groups[1].Value);
        }
        return NormalizeText(sb.ToString());
    }

    private static bool TryDecodePrintableUtf8(byte[] bytes, out string text)
    {
        text = string.Empty;
        try
        {
            var utf8Strict = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
            string candidate = utf8Strict.GetString(bytes);
            if (candidate.Length == 0)
            {
                return false;
            }

            int printable = 0;
            foreach (char ch in candidate)
            {
                if (ch is '\r' or '\n' or '\t' || (ch >= 32 && ch != 127))
                {
                    printable++;
                }
            }

            if ((double)printable / candidate.Length < 0.92)
            {
                return false;
            }

            text = candidate;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static double MeasureImageClarity(byte[] gray, int width, int height)
    {
        if (gray.Length == 0 || width < 8 || height < 8)
        {
            return 0.0;
        }

        byte minVal = 255;
        byte maxVal = 0;
        long sum = 0;
        for (int i = 0; i < gray.Length; i++)
        {
            byte v = gray[i];
            if (v < minVal) minVal = v;
            if (v > maxVal) maxVal = v;
            sum += v;
        }

        int dynamicRange = maxVal - minVal;
        if (dynamicRange < 25)
        {
            return 0.0;
        }

        // Measure edge sharpness across foreground transitions: crisp print has steep transitions (>=120),
        // blurred images have shallow gradients across multiple pixels.
        long strongEdges = 0;
        long weakEdges = 0;
        for (int y = 1; y < height - 1; y++)
        {
            int row = y * width;
            for (int x = 1; x < width - 1; x++)
            {
                int gx = Math.Abs(gray[row + x + 1] - gray[row + x - 1]);
                int gy = Math.Abs(gray[row + width + x] - gray[row - width + x]);
                int grad = Math.Max(gx, gy);
                if (grad >= 95)
                {
                    strongEdges++;
                }
                else if (grad >= 20)
                {
                    weakEdges++;
                }
            }
        }

        if (strongEdges + weakEdges == 0)
        {
            return 0.0;
        }

        double sharpnessRatio = (double)strongEdges / (strongEdges + weakEdges);
        double rangeScore = Math.Clamp((dynamicRange - 25) / 150.0, 0.25, 1.0);
        double sharpnessScore = Math.Clamp(0.35 + sharpnessRatio * 0.95, 0.35, 1.0);
        return Math.Round(Math.Clamp(rangeScore * sharpnessScore, 0.0, 1.0), 3);
    }
}
