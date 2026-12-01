using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace Cadence.Apps.Payments.Application;

/// <summary>
/// Bounded base64/<c>data:</c> receipt payload decoder and PNG chunk/ZLib decompression decoder.
/// Enforces pre-allocation byte caps, <c>IHDR</c>-first ordering, chunk count bounds, per-chunk and
/// cumulative text metadata quotas, row-streaming <c>IDAT</c> scanline inflation, and compression-ratio caps.
/// </summary>
internal static partial class PngReceiptDecoder
{
    private const int PngDecompressBufferSize = 4_096;

    internal static bool TryDecodeReceiptPayload(string? payload, out byte[] bytes)
    {
        bytes = [];
        if (string.IsNullOrWhiteSpace(payload) || payload.Length > ReceiptOcrEngine.MaxEncodedReceiptPayloadChars)
        {
            return false;
        }

        ReadOnlySpan<char> span = payload.AsSpan().Trim();
        if (span.IsEmpty)
        {
            return false;
        }

        if (span.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            int commaIdx = span.IndexOf(',');
            if (commaIdx < 0)
            {
                return false;
            }

            ReadOnlySpan<char> header = span[5..commaIdx];
            ReadOnlySpan<char> dataPart = span[(commaIdx + 1)..];
            ParseDataUriHeader(header, out ReadOnlySpan<char> mediaType, out bool isBase64);

            if (!isBase64)
            {
                if (!mediaType.Equals("image/svg+xml", StringComparison.OrdinalIgnoreCase)
                    || dataPart.IsEmpty
                    || dataPart.Length > ReceiptOcrEngine.MaxEncodedReceiptPayloadChars)
                {
                    return false;
                }

                string unescaped;
                try
                {
                    unescaped = Uri.UnescapeDataString(dataPart);
                }
                catch (UriFormatException)
                {
                    return false;
                }

                if (unescaped.Length == 0 || Encoding.UTF8.GetByteCount(unescaped) > ReceiptOcrEngine.MaxReceiptPayloadBytes)
                {
                    return false;
                }

                bytes = Encoding.UTF8.GetBytes(unescaped);
                return bytes.Length > 0 && bytes.Length <= ReceiptOcrEngine.MaxReceiptPayloadBytes;
            }

            span = dataPart;
        }

        int nonWhitespaceCount = 0;
        char last1 = '\0';
        char last2 = '\0';
        foreach (char ch in span)
        {
            if (ch is ' ' or '\t' or '\r' or '\n')
            {
                continue;
            }

            nonWhitespaceCount++;
            if (nonWhitespaceCount > ReceiptOcrEngine.MaxBase64NonWhitespaceChars)
            {
                return false;
            }

            last2 = last1;
            last1 = ch;
        }

        if (nonWhitespaceCount == 0 || (nonWhitespaceCount & 3) != 0)
        {
            return false;
        }

        int padding = 0;
        if (last1 == '=')
        {
            padding++;
            if (last2 == '=')
            {
                padding++;
            }
        }

        long expectedDecodedBytes = ((long)(nonWhitespaceCount / 4) * 3) - padding;
        if (expectedDecodedBytes <= 0 || expectedDecodedBytes > ReceiptOcrEngine.MaxReceiptPayloadBytes)
        {
            return false;
        }

        byte[] decoded = new byte[(int)expectedDecodedBytes];
        if (!Convert.TryFromBase64Chars(span, decoded, out int bytesWritten)
            || bytesWritten <= 0
            || bytesWritten > ReceiptOcrEngine.MaxReceiptPayloadBytes)
        {
            return false;
        }

        bytes = bytesWritten == decoded.Length ? decoded : decoded[..bytesWritten];
        return true;
    }

    internal static bool TryDecodePngGrayscale(
        byte[] bytes,
        List<string> textChunks,
        out byte[] gray,
        out int width,
        out int height,
        out bool quotaOrStructureFailed)
    {
        gray = [];
        width = 0;
        height = 0;
        quotaOrStructureFailed = false;

        if (bytes.Length < 37 || bytes.Length > ReceiptOcrEngine.MaxReceiptPayloadBytes)
        {
            quotaOrStructureFailed = true;
            return false;
        }

        int bitDepth = 0;
        int colorType = 0;
        int interlace = 0;
        int channels = 0;
        bool seenIhdr = false;
        byte[]? palette = null;

        int firstIdatOffset = -1;
        int firstIdatLength = 0;
        MemoryStream? multiIdatStream = null;
        long totalIdatCompressedBytes = 0;

        var quotaTracker = new PngQuotaTracker();
        try
        {
            int pos = 8;
            int chunkIndex = 0;
            while (pos < bytes.Length)
            {
                if (bytes.Length - pos < 12)
                {
                    quotaOrStructureFailed = true;
                    break;
                }

                uint chunkLen = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(pos, 4));
                ReadOnlySpan<byte> chunkType = bytes.AsSpan(pos + 4, 4);
                pos += 8;

                if (chunkLen > (uint)(bytes.Length - pos - 4) || !quotaTracker.TryRecordChunk())
                {
                    quotaOrStructureFailed = true;
                    break;
                }

                var chunkSegment = new ArraySegment<byte>(bytes, pos, (int)chunkLen);
                ReadOnlySpan<byte> data = chunkSegment;

                if (chunkIndex == 0)
                {
                    if (!chunkType.SequenceEqual("IHDR"u8)
                        || !TryParseValidPngIhdr(data, out width, out height, out bitDepth, out colorType, out interlace, out channels))
                    {
                        quotaOrStructureFailed = true;
                        break;
                    }

                    seenIhdr = true;
                }
                else if (chunkType.SequenceEqual("IHDR"u8))
                {
                    quotaOrStructureFailed = true;
                    break;
                }
                else if (chunkType.SequenceEqual("PLTE"u8))
                {
                    if (data.Length > 768 || (data.Length % 3) != 0)
                    {
                        quotaOrStructureFailed = true;
                        break;
                    }

                    palette = data.ToArray();
                }
                else if (chunkType.SequenceEqual("IDAT"u8))
                {
                    totalIdatCompressedBytes += data.Length;
                    if (bitDepth == 8 && interlace == 0 && channels > 0 && data.Length > 0)
                    {
                        if (firstIdatOffset < 0)
                        {
                            firstIdatOffset = pos;
                            firstIdatLength = (int)chunkLen;
                        }
                        else
                        {
                            if (multiIdatStream is null)
                            {
                                multiIdatStream = new MemoryStream();
                                multiIdatStream.Write(bytes, firstIdatOffset, firstIdatLength);
                            }

                            multiIdatStream.Write(data);
                        }
                    }
                }
                else if (chunkType.SequenceEqual("tEXt"u8))
                {
                    if (!TryExtractPngLatin1Chunk(data, ref quotaTracker, textChunks))
                    {
                        quotaOrStructureFailed = true;
                        break;
                    }
                }
                else if (chunkType.SequenceEqual("zTXt"u8))
                {
                    if (!TryExtractPngCompressedChunk(chunkSegment, ref quotaTracker, textChunks))
                    {
                        quotaOrStructureFailed = true;
                        break;
                    }
                }
                else if (chunkType.SequenceEqual("iTXt"u8))
                {
                    if (!TryExtractPngInternationalChunk(chunkSegment, ref quotaTracker, textChunks))
                    {
                        quotaOrStructureFailed = true;
                        break;
                    }
                }
                else if (chunkType.SequenceEqual("IEND"u8))
                {
                    if (chunkLen != 0)
                    {
                        quotaOrStructureFailed = true;
                    }

                    break;
                }

                pos += (int)chunkLen + 4; // skip CRC
                chunkIndex++;
            }

            if (!seenIhdr || quotaOrStructureFailed)
            {
                quotaOrStructureFailed = true;
                textChunks.Clear();
                return false;
            }

            if (bitDepth != 8 || interlace != 0 || channels == 0 || totalIdatCompressedBytes == 0)
            {
                return false;
            }

            Stream idatSource;
            bool disposeIdatSource;
            if (multiIdatStream is not null)
            {
                multiIdatStream.Position = 0;
                idatSource = multiIdatStream;
                disposeIdatSource = false;
            }
            else if (firstIdatOffset >= 0 && firstIdatLength > 0)
            {
                idatSource = new MemoryStream(bytes, firstIdatOffset, firstIdatLength, writable: false);
                disposeIdatSource = true;
            }
            else
            {
                return false;
            }

            try
            {
                if (!TryInflateAndConvertPngScanlines(
                        idatSource,
                        totalIdatCompressedBytes,
                        width,
                        height,
                        colorType,
                        channels,
                        palette,
                        out gray))
                {
                    quotaOrStructureFailed = true;
                    textChunks.Clear();
                    return false;
                }

                return true;
            }
            finally
            {
                if (disposeIdatSource)
                {
                    idatSource.Dispose();
                }
            }
        }
        finally
        {
            multiIdatStream?.Dispose();
        }
    }

    private static void ParseDataUriHeader(
        ReadOnlySpan<char> header,
        out ReadOnlySpan<char> mediaType,
        out bool isBase64)
    {
        isBase64 = false;
        int firstSemicolon = header.IndexOf(';');
        if (firstSemicolon < 0)
        {
            mediaType = header.Trim();
            return;
        }

        mediaType = header[..firstSemicolon].Trim();
        ReadOnlySpan<char> rest = header[(firstSemicolon + 1)..];
        while (!rest.IsEmpty)
        {
            int semi = rest.IndexOf(';');
            ReadOnlySpan<char> segment = semi < 0 ? rest : rest[..semi];
            if (segment.Trim().Equals("base64", StringComparison.OrdinalIgnoreCase))
            {
                isBase64 = true;
                return;
            }

            if (semi < 0)
            {
                break;
            }

            rest = rest[(semi + 1)..];
        }
    }

    private static bool TryParseValidPngIhdr(
        ReadOnlySpan<byte> data,
        out int width,
        out int height,
        out int bitDepth,
        out int colorType,
        out int interlace,
        out int channels)
    {
        width = 0;
        height = 0;
        bitDepth = 0;
        colorType = 0;
        interlace = 0;
        channels = 0;

        if (data.Length != 13)
        {
            return false;
        }

        uint rawWidth = BinaryPrimitives.ReadUInt32BigEndian(data[..4]);
        uint rawHeight = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(4, 4));
        byte rawBitDepth = data[8];
        byte rawColorType = data[9];
        byte compressionMethod = data[10];
        byte filterMethod = data[11];
        byte rawInterlace = data[12];

        if (rawWidth == 0
            || rawWidth > ReceiptOcrEngine.MaxPngDimension
            || rawHeight == 0
            || rawHeight > ReceiptOcrEngine.MaxPngDimension
            || compressionMethod != 0
            || filterMethod != 0
            || rawInterlace > 1)
        {
            return false;
        }

        bool validColorDepth = rawColorType switch
        {
            0 => rawBitDepth is 1 or 2 or 4 or 8 or 16,
            2 => rawBitDepth is 8 or 16,
            3 => rawBitDepth is 1 or 2 or 4 or 8,
            4 => rawBitDepth is 8 or 16,
            6 => rawBitDepth is 8 or 16,
            _ => false
        };

        if (!validColorDepth)
        {
            return false;
        }

        channels = rawColorType switch
        {
            0 => 1, // Grayscale
            2 => 3, // RGB
            3 => 1, // Indexed palette
            4 => 2, // Grayscale + Alpha
            6 => 4, // RGBA
            _ => 0
        };

        width = (int)rawWidth;
        height = (int)rawHeight;
        bitDepth = rawBitDepth;
        colorType = rawColorType;
        interlace = rawInterlace;
        return true;
    }
}
