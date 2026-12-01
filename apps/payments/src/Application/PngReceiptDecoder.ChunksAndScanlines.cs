using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace Cadence.Apps.Payments.Application;

internal static partial class PngReceiptDecoder
{
    private static bool TryInflateAndConvertPngScanlines(
        Stream idatSource,
        long compressedIdatBytes,
        int width,
        int height,
        int colorType,
        int channels,
        byte[]? palette,
        out byte[] gray)
    {
        gray = [];
        int stride = width * channels;
        long expectedRawBytes = (long)(stride + 1) * height;
        long effectiveCompressed = Math.Max(1L, compressedIdatBytes);

        if (expectedRawBytes <= 0
            || (expectedRawBytes > ReceiptOcrEngine.PngIdatRatioFloorBytes
                && (Int128)expectedRawBytes > (Int128)effectiveCompressed * ReceiptOcrEngine.MaxPngCompressionRatio))
        {
            return false;
        }

        byte[] currScanline = ArrayPool<byte>.Shared.Rent(stride + 1);
        byte[] prevRow = ArrayPool<byte>.Shared.Rent(stride);
        byte[] currRow = ArrayPool<byte>.Shared.Rent(stride);
        prevRow.AsSpan(0, stride).Clear();

        try
        {
            using var zlib = new ZLibStream(idatSource, CompressionMode.Decompress, leaveOpen: true);
            byte[]? grayOut = null;
            int bpp = channels;

            for (int y = 0; y < height; y++)
            {
                int read = zlib.ReadAtLeast(currScanline.AsSpan(0, stride + 1), stride + 1, throwOnEndOfStream: false);
                if (read < stride + 1)
                {
                    return false;
                }

                byte filterType = currScanline[0];
                if (filterType > 4)
                {
                    return false;
                }

                grayOut ??= new byte[width * height];

                for (int x = 0; x < stride; x++)
                {
                    byte raw = currScanline[1 + x];
                    byte left = x >= bpp ? currRow[x - bpp] : (byte)0;
                    byte up = y > 0 ? prevRow[x] : (byte)0;
                    byte upLeft = (y > 0 && x >= bpp) ? prevRow[x - bpp] : (byte)0;

                    currRow[x] = filterType switch
                    {
                        0 => raw,
                        1 => (byte)(raw + left),
                        2 => (byte)(raw + up),
                        3 => (byte)(raw + ((left + up) >> 1)),
                        4 => (byte)(raw + PaethPredictor(left, up, upLeft)),
                        _ => raw
                    };
                }

                int grayRowOffset = y * width;
                for (int x = 0; x < width; x++)
                {
                    int px = x * channels;
                    grayOut[grayRowOffset + x] = colorType switch
                    {
                        0 => currRow[px],
                        2 => ReceiptOcrEngine.RgbToLum(currRow[px], currRow[px + 1], currRow[px + 2]),
                        3 => PaletteToLum(palette, currRow[px]),
                        4 => BlendAlphaOnWhite(currRow[px], currRow[px + 1]),
                        6 => BlendAlphaOnWhite(
                            ReceiptOcrEngine.RgbToLum(currRow[px], currRow[px + 1], currRow[px + 2]),
                            currRow[px + 3]),
                        _ => (byte)255
                    };
                }

                (prevRow, currRow) = (currRow, prevRow);
            }

            Span<byte> trailingProbe = stackalloc byte[1];
            if (zlib.Read(trailingProbe) > 0 || grayOut is null)
            {
                return false;
            }

            gray = grayOut;
            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(currRow);
            ArrayPool<byte>.Shared.Return(prevRow);
            ArrayPool<byte>.Shared.Return(currScanline);
        }
    }

    private static int PaethPredictor(int a, int b, int c)
    {
        int p = a + b - c;
        int pa = Math.Abs(p - a);
        int pb = Math.Abs(p - b);
        int pc = Math.Abs(p - c);
        if (pa <= pb && pa <= pc)
        {
            return a;
        }

        return pb <= pc ? b : c;
    }

    private static byte BlendAlphaOnWhite(byte lum, byte alpha) =>
        (byte)Math.Clamp(((lum * alpha) + (255 * (255 - alpha))) / 255, 0, 255);

    private static byte PaletteToLum(byte[]? palette, byte index)
    {
        int offset = index * 3;
        if (palette == null || offset + 2 >= palette.Length)
        {
            return index;
        }

        return ReceiptOcrEngine.RgbToLum(palette[offset], palette[offset + 1], palette[offset + 2]);
    }

    private static bool TryExtractPngLatin1Chunk(
        ReadOnlySpan<byte> data,
        ref PngQuotaTracker quotaTracker,
        List<string> chunks)
    {
        int nul = data.IndexOf((byte)0);
        if (nul <= 0 || nul > 79 || nul + 1 >= data.Length)
        {
            return true;
        }

        string keyword = Encoding.Latin1.GetString(data[..nul]);
        if (IsIgnoredMetadataKeyword(keyword))
        {
            return true;
        }

        ReadOnlySpan<byte> rawTextBytes = data[(nul + 1)..];
        if (!quotaTracker.TryRecordUncompressedMetadataBytes(rawTextBytes.Length))
        {
            return false;
        }

        string val = Encoding.UTF8.GetString(rawTextBytes).Trim();
        if (!string.IsNullOrWhiteSpace(val))
        {
            chunks.Add(val);
        }

        return true;
    }

    private static bool TryExtractPngCompressedChunk(
        ArraySegment<byte> segment,
        ref PngQuotaTracker quotaTracker,
        List<string> chunks)
    {
        ReadOnlySpan<byte> data = segment;
        int nul = data.IndexOf((byte)0);
        if (nul <= 0 || nul > 79 || nul + 2 >= data.Length || data[nul + 1] != 0)
        {
            return true;
        }

        string keyword = Encoding.Latin1.GetString(data[..nul]);
        if (IsIgnoredMetadataKeyword(keyword))
        {
            return true;
        }

        int compressedOffset = nul + 2;
        var compressedPayload = new ArraySegment<byte>(
            segment.Array!,
            segment.Offset + compressedOffset,
            segment.Count - compressedOffset);

        if (!TryInflatePngMetadataText(compressedPayload, ref quotaTracker, out string val))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(val))
        {
            chunks.Add(val);
        }

        return true;
    }

    private static bool TryExtractPngInternationalChunk(
        ArraySegment<byte> segment,
        ref PngQuotaTracker quotaTracker,
        List<string> chunks)
    {
        ReadOnlySpan<byte> data = segment;
        int nul = data.IndexOf((byte)0);
        if (nul <= 0 || nul > 79 || nul + 5 >= data.Length)
        {
            return true;
        }

        string keyword = Encoding.Latin1.GetString(data[..nul]);
        if (IsIgnoredMetadataKeyword(keyword))
        {
            return true;
        }

        byte compressionFlag = data[nul + 1];
        byte compressionMethod = data[nul + 2];
        if (compressionFlag > 1 || (compressionFlag == 1 && compressionMethod != 0))
        {
            return true;
        }

        int cursor = nul + 3; // skip compressionFlag + compressionMethod
        for (int i = 0; i < 2; i++)
        {
            int nextNull = data[cursor..].IndexOf((byte)0);
            if (nextNull < 0)
            {
                return true;
            }

            cursor += nextNull + 1;
        }

        if (cursor >= data.Length)
        {
            return true;
        }

        string val;
        if (compressionFlag == 1)
        {
            var compressedPayload = new ArraySegment<byte>(
                segment.Array!,
                segment.Offset + cursor,
                segment.Count - cursor);
            if (!TryInflatePngMetadataText(compressedPayload, ref quotaTracker, out val))
            {
                return false;
            }
        }
        else
        {
            ReadOnlySpan<byte> textBytes = data[cursor..];
            if (!quotaTracker.TryRecordUncompressedMetadataBytes(textBytes.Length))
            {
                return false;
            }

            val = Encoding.UTF8.GetString(textBytes).Trim();
        }

        if (!string.IsNullOrWhiteSpace(val))
        {
            chunks.Add(val);
        }

        return true;
    }

    private static bool TryInflatePngMetadataText(
        ArraySegment<byte> compressedPayload,
        ref PngQuotaTracker quotaTracker,
        out string text)
    {
        text = string.Empty;
        if (compressedPayload.Count <= 0)
        {
            return true;
        }

        long effectiveCompressedBytes = Math.Max(1L, compressedPayload.Count);
        byte[] scratch = ArrayPool<byte>.Shared.Rent(PngDecompressBufferSize);
        byte[] output = ArrayPool<byte>.Shared.Rent(ReceiptOcrEngine.MaxPngMetadataChunkBytes);
        try
        {
            using var ms = new MemoryStream(
                compressedPayload.Array!,
                compressedPayload.Offset,
                compressedPayload.Count,
                writable: false);
            using var zlib = new ZLibStream(ms, CompressionMode.Decompress);

            int chunkBytesRead = 0;
            while (true)
            {
                int readLimit = Math.Min(scratch.Length, PngDecompressBufferSize);
                int bytesRead = zlib.Read(scratch, 0, readLimit);
                if (bytesRead <= 0)
                {
                    break;
                }

                if (!quotaTracker.TryValidateInflatedMetadataStep(
                        chunkBytesBeforeStep: chunkBytesRead,
                        stepBytes: bytesRead,
                        effectiveCompressedBytes: effectiveCompressedBytes,
                        out int updatedChunkBytes))
                {
                    return false;
                }

                Buffer.BlockCopy(scratch, 0, output, chunkBytesRead, bytesRead);
                chunkBytesRead = updatedChunkBytes;
            }

            quotaTracker.CommitInflatedMetadataChunk(chunkBytesRead);
            text = Encoding.UTF8.GetString(output, 0, chunkBytesRead).Trim();
            return true;
        }
        catch
        {
            return !quotaTracker.QuotaExceeded;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(output);
            ArrayPool<byte>.Shared.Return(scratch);
        }
    }

    private static bool IsIgnoredMetadataKeyword(string keyword) =>
        keyword.Equals("Software", StringComparison.OrdinalIgnoreCase)
        || keyword.Equals("Creation Time", StringComparison.OrdinalIgnoreCase)
        || keyword.Equals("Source", StringComparison.OrdinalIgnoreCase)
        || keyword.Equals("sRGB", StringComparison.OrdinalIgnoreCase);

    private struct PngQuotaTracker
    {
        private int _chunkCount;
        private long _totalMetadataBytes;

        public bool QuotaExceeded { get; private set; }

        public bool TryRecordChunk()
        {
            _chunkCount++;
            if (_chunkCount > ReceiptOcrEngine.MaxPngChunkCount)
            {
                QuotaExceeded = true;
                return false;
            }

            return true;
        }

        public bool TryRecordUncompressedMetadataBytes(int byteCount)
        {
            if (byteCount < 0
                || byteCount > ReceiptOcrEngine.MaxPngMetadataChunkBytes
                || _totalMetadataBytes + byteCount > ReceiptOcrEngine.MaxPngTotalMetadataBytes)
            {
                QuotaExceeded = true;
                return false;
            }

            _totalMetadataBytes += byteCount;
            return true;
        }

        public bool TryValidateInflatedMetadataStep(
            int chunkBytesBeforeStep,
            int stepBytes,
            long effectiveCompressedBytes,
            out int updatedChunkBytes)
        {
            long nextChunkBytes = (long)chunkBytesBeforeStep + stepBytes;
            if (nextChunkBytes > ReceiptOcrEngine.MaxPngMetadataChunkBytes
                || _totalMetadataBytes + nextChunkBytes > ReceiptOcrEngine.MaxPngTotalMetadataBytes
                || (nextChunkBytes > ReceiptOcrEngine.PngMetadataRatioFloorBytes
                    && (Int128)nextChunkBytes > (Int128)effectiveCompressedBytes * ReceiptOcrEngine.MaxPngCompressionRatio))
            {
                updatedChunkBytes = chunkBytesBeforeStep;
                QuotaExceeded = true;
                return false;
            }

            updatedChunkBytes = (int)nextChunkBytes;
            return true;
        }

        public void CommitInflatedMetadataChunk(int chunkBytes)
        {
            _totalMetadataBytes += chunkBytes;
        }
    }
}
