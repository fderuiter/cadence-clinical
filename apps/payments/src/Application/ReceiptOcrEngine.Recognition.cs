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
    private static (string Text, double Legibility, string? Warning) RecognizeGrayscaleBitmap(byte[] gray, int width, int height)
    {
        if (width < 12 || height < 8)
        {
            return (string.Empty, 0.0, "Uploaded receipt image is too small to contain readable text.");
        }

        double clarity = MeasureImageClarity(gray, width, height);
        if (clarity <= 0.05)
        {
            return (string.Empty, 0.0, "Uploaded receipt image is blank or lacks readable contrast.");
        }

        byte minV = 255;
        byte maxV = 0;
        long totalLum = 0;
        for (int i = 0; i < gray.Length; i++)
        {
            if (gray[i] < minV) minV = gray[i];
            if (gray[i] > maxV) maxV = gray[i];
            totalLum += gray[i];
        }

        double meanLum = (double)totalLum / gray.Length;
        bool darkBackground = meanLum < 110;
        int threshold = (minV + maxV) / 2;

        bool[] ink = new bool[gray.Length];
        int inkCount = 0;
        for (int i = 0; i < gray.Length; i++)
        {
            bool isInk = darkBackground ? gray[i] > threshold : gray[i] < threshold;
            ink[i] = isInk;
            if (isInk)
            {
                inkCount++;
            }
        }

        double inkRatio = (double)inkCount / gray.Length;
        if (inkRatio < 0.001 || inkRatio > 0.70)
        {
            return (string.Empty, 0.0, "Uploaded receipt image contains no recognizable text regions.");
        }

        // 1. Segment horizontal text lines
        var lineSpans = FindActiveSpans(height, y =>
        {
            int row = y * width;
            int count = 0;
            for (int x = 0; x < width; x++)
            {
                if (ink[row + x]) count++;
            }
            return count >= 2;
        }, mergeGap: 1);

        if (lineSpans.Count == 0 || lineSpans.Count > 120)
        {
            return (string.Empty, 0.0, "No text lines detected in receipt image.");
        }

        var recognizedLines = new List<string>();
        double totalCharScore = 0.0;
        int totalChars = 0;

        foreach (var (lineY0, lineY1) in lineSpans)
        {
            int lineH = lineY1 - lineY0 + 1;
            if (lineH < 5)
            {
                continue;
            }

            var charSpans = FindActiveSpans(width, x =>
            {
                for (int y = lineY0; y <= lineY1; y++)
                {
                    if (ink[y * width + x]) return true;
                }
                return false;
            }, mergeGap: 0);

            if (charSpans.Count == 0)
            {
                continue;
            }

            // Estimate typical character width + inter-character gap so spaces are inserted cleanly
            var widths = charSpans.Select(s => s.End - s.Start + 1).OrderBy(w => w).ToList();
            double medianCharWidth = widths[widths.Count / 2];
            double spaceGapThreshold = Math.Max(medianCharWidth * 1.35, lineH * 0.85);

            var lineBuilder = new StringBuilder();
            int prevEnd = -1;

            foreach (var (charX0, charX1) in charSpans)
            {
                if (prevEnd >= 0 && (charX0 - prevEnd - 1) >= spaceGapThreshold)
                {
                    lineBuilder.Append(' ');
                }

                // Trim vertical bounds tightly for punctuation vs full-height glyphs while keeping line context
                int tightY0 = lineY1;
                int tightY1 = lineY0;
                for (int y = lineY0; y <= lineY1; y++)
                {
                    for (int x = charX0; x <= charX1; x++)
                    {
                        if (ink[y * width + x])
                        {
                            if (y < tightY0) tightY0 = y;
                            if (y > tightY1) tightY1 = y;
                        }
                    }
                }

                if (tightY0 > tightY1)
                {
                    continue;
                }

                var (ch, score) = MatchGlyph(ink, width, charX0, charX1, tightY0, tightY1, lineY0, lineY1);
                lineBuilder.Append(ch);
                totalCharScore += score;
                totalChars++;
                prevEnd = charX1;
            }

            string built = Regex.Replace(lineBuilder.ToString().Trim(), @"(\d)\s*\.\s*(\d)", "$1.$2");
            if (!string.IsNullOrWhiteSpace(built))
            {
                recognizedLines.Add(built);
            }
        }

        if (recognizedLines.Count == 0 || totalChars < 3)
        {
            return (string.Empty, 0.0, "No readable characters detected in receipt image.");
        }

        double avgGlyphScore = totalCharScore / totalChars;
        if (avgGlyphScore < 0.42)
        {
            return (string.Empty, 0.0, "Uploaded image does not contain legible receipt text.");
        }

        double glyphFactor = Math.Clamp((avgGlyphScore - 0.35) / 0.55, 0.35, 1.0);
        double legibility = Math.Round(Math.Clamp(clarity * glyphFactor, 0.30, 1.0), 3);
        string? warning = legibility < 0.90
            ? "Receipt image appears blurry or low-clarity; claim may require coordinator review."
            : null;

        return (string.Join("\n", recognizedLines), legibility, warning);
    }

    private static List<(int Start, int End)> FindActiveSpans(int length, Func<int, bool> isActive, int mergeGap)
    {
        var raw = new List<(int Start, int End)>();
        int start = -1;
        for (int i = 0; i < length; i++)
        {
            if (isActive(i))
            {
                if (start < 0) start = i;
            }
            else if (start >= 0)
            {
                raw.Add((start, i - 1));
                start = -1;
            }
        }
        if (start >= 0)
        {
            raw.Add((start, length - 1));
        }

        if (mergeGap <= 0 || raw.Count <= 1)
        {
            return raw;
        }

        var merged = new List<(int Start, int End)> { raw[0] };
        for (int i = 1; i < raw.Count; i++)
        {
            var prev = merged[^1];
            if (raw[i].Start - prev.End - 1 <= mergeGap)
            {
                merged[^1] = (prev.Start, raw[i].End);
            }
            else
            {
                merged.Add(raw[i]);
            }
        }
        return merged;
    }

    private static (char Ch, double Score) MatchGlyph(
        bool[] ink,
        int imageWidth,
        int x0,
        int x1,
        int tightY0,
        int tightY1,
        int lineY0,
        int lineY1)
    {
        int boxW = x1 - x0 + 1;
        int boxH = tightY1 - tightY0 + 1;
        int lineH = Math.Max(1, lineY1 - lineY0 + 1);
        double heightRatio = (double)boxH / lineH;
        double centerRelY = ((tightY0 + tightY1) * 0.5 - lineY0) / lineH;

        // Disambiguate small punctuation marks by vertical position and height relative to text line
        if (heightRatio < 0.34)
        {
            if (centerRelY > 0.62 && boxW <= Math.Max(4, lineH * 0.40))
            {
                return ('.', 0.96);
            }
            if (centerRelY >= 0.34 && centerRelY <= 0.66 && boxW > boxH)
            {
                return ('-', 0.96);
            }
        }

        // Check colon (two vertically separated blobs within a narrow column)
        if (boxW <= Math.Max(4, lineH * 0.36) && HasVerticalGap(ink, imageWidth, x0, x1, tightY0, tightY1))
        {
            return (':', 0.96);
        }

        double[] sample = SampleNormalizedGrid(ink, imageWidth, x0, tightY0, boxW, boxH, 10, 14);
        double sampleAspect = (double)boxW / Math.Max(1, boxH);

        char bestChar = '?';
        double bestScore = -1.0;

        foreach (var (ch, templateGrid, templateAspect) in GlyphTemplates)
        {
            if (ch is '.' or '-' or ':')
            {
                continue;
            }

            double dot = 0.0;
            double normA = 0.0;
            double normB = 0.0;
            for (int i = 0; i < sample.Length; i++)
            {
                double a = sample[i];
                double b = templateGrid[i];
                dot += a * b;
                normA += a * a;
                normB += b * b;
            }

            double cosine = (normA > 0 && normB > 0) ? dot / Math.Sqrt(normA * normB) : 0.0;
            double aspectDiff = Math.Abs(sampleAspect - templateAspect);
            double aspectPenalty = Math.Min(0.18, aspectDiff * 0.14);
            double score = cosine - aspectPenalty;

            if (score > bestScore)
            {
                bestScore = score;
                bestChar = ch;
            }
        }

        return (bestChar, Math.Clamp(bestScore, 0.0, 1.0));
    }

    private static bool HasVerticalGap(bool[] ink, int imageWidth, int x0, int x1, int y0, int y1)
    {
        bool seenTopInk = false;
        bool seenGap = false;
        for (int y = y0; y <= y1; y++)
        {
            bool rowHasInk = false;
            for (int x = x0; x <= x1; x++)
            {
                if (ink[y * imageWidth + x])
                {
                    rowHasInk = true;
                    break;
                }
            }

            if (rowHasInk && !seenTopInk)
            {
                seenTopInk = true;
            }
            else if (!rowHasInk && seenTopInk)
            {
                seenGap = true;
            }
            else if (rowHasInk && seenGap)
            {
                return true;
            }
        }
        return false;
    }

    private static double[] SampleNormalizedGrid(
        bool[] ink,
        int stride,
        int x0,
        int y0,
        int boxW,
        int boxH,
        int gridW,
        int gridH)
    {
        double[] grid = new double[gridW * gridH];
        for (int gy = 0; gy < gridH; gy++)
        {
            double py0 = y0 + (gy * (double)boxH) / gridH;
            double py1 = y0 + ((gy + 1) * (double)boxH) / gridH;
            int iy0 = Math.Max(y0, (int)Math.Floor(py0));
            int iy1 = Math.Max(iy0, (int)Math.Ceiling(py1) - 1);

            for (int gx = 0; gx < gridW; gx++)
            {
                double px0 = x0 + (gx * (double)boxW) / gridW;
                double px1 = x0 + ((gx + 1) * (double)boxW) / gridW;
                int ix0 = Math.Max(x0, (int)Math.Floor(px0));
                int ix1 = Math.Max(ix0, (int)Math.Ceiling(px1) - 1);

                int count = 0;
                int total = 0;
                for (int y = iy0; y <= iy1; y++)
                {
                    for (int x = ix0; x <= ix1; x++)
                    {
                        total++;
                        if (ink[y * stride + x]) count++;
                    }
                }
                grid[gy * gridW + gx] = total > 0 ? (double)count / total : 0.0;
            }
        }
        return grid;
    }

    private static string NormalizeText(string input) =>
        input.Replace("\r\n", "\n", StringComparison.Ordinal)
             .Replace('\r', '\n')
             .Trim();

    private static bool ContainsMeaningfulTokens(string text) =>
        text.Count(char.IsLetterOrDigit) >= 3;
}
