using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;

using Cadence.Modules.Intelligence.Biometrics;

namespace Cadence.Modules.Intelligence.Endpoints;

public static partial class BiometricEndpoints
{
    private const int MaxBase64CharsPerFrame = ((MaxFrameBytes + 2) / 3 * 4) + 64;

    private static readonly string[] AllowedDataUriPrefixes =
    [
        "data:image/png;base64,",
        "data:image/jpeg;base64,",
        "data:image/jpg;base64,",
        "data:image/webp;base64,",
    ];

    private static bool TryDecodeAndValidateVideoFramesInMemory(
        IReadOnlyList<string> frames,
        List<byte[]> rentedBuffers,
        List<BiometricFrameInput> decodedFrames,
        out string errorMessage)
    {
        if (frames.Count > MaxFrameCount)
        {
            errorMessage = $"At most {MaxFrameCount} video frames are permitted per liveness check.";
            return false;
        }

        int totalDecodedBytes = 0;

        for (int index = 0; index < frames.Count; index++)
        {
            string? rawFrame = frames[index];
            if (string.IsNullOrWhiteSpace(rawFrame))
            {
                errorMessage = "Each video frame must be a non-empty base64-encoded PNG, JPEG, or WebP image.";
                return false;
            }

            ReadOnlySpan<char> trimmed = rawFrame.AsSpan().Trim();
            if (!TryStripOptionalImageDataUriPrefix(ref trimmed))
            {
                errorMessage = "Unsupported data URI media type; only PNG, JPEG, or WebP image frames are accepted.";
                return false;
            }

            if (trimmed.IsEmpty || trimmed.Length > MaxBase64CharsPerFrame)
            {
                errorMessage = $"Each video frame must not exceed {MaxFrameBytes} decoded bytes.";
                return false;
            }

            int maxDecodedLength = (int)Math.Min(MaxFrameBytes + 1L, ((long)trimmed.Length + 3L) / 4L * 3L);
            byte[] rentedBuffer = ArrayPool<byte>.Shared.Rent(Math.Max(64, maxDecodedLength));
            rentedBuffers.Add(rentedBuffer);

            if (!Convert.TryFromBase64String(trimmed.ToString(), rentedBuffer, out int bytesWritten))
            {
                errorMessage = "Each video frame must be valid base64 data.";
                return false;
            }

            if (bytesWritten <= 0 || bytesWritten > MaxFrameBytes)
            {
                errorMessage = $"Each video frame must be between 1 and {MaxFrameBytes} bytes.";
                return false;
            }

            totalDecodedBytes += bytesWritten;
            if (totalDecodedBytes > MaxTotalFrameBytes)
            {
                errorMessage = $"Total decoded video frame bytes must not exceed {MaxTotalFrameBytes} bytes.";
                return false;
            }

            ReadOnlySpan<byte> frameBytes = rentedBuffer.AsSpan(0, bytesWritten);
            if (!TryInspectImageHeaderAndDimensions(frameBytes, out string mediaType, out int width, out int height))
            {
                errorMessage = "Each video frame must be a valid PNG, JPEG, or WebP image with non-zero width and height.";
                return false;
            }

            decodedFrames.Add(new BiometricFrameInput(
                MediaType: mediaType,
                Width: width,
                Height: height,
                ImageBytes: rentedBuffer.AsMemory(0, bytesWritten)));
        }

        errorMessage = string.Empty;
        return true;
    }

    private static bool TryStripOptionalImageDataUriPrefix(ref ReadOnlySpan<char> frameChars)
    {
        if (!frameChars.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        foreach (string prefix in AllowedDataUriPrefixes)
        {
            if (frameChars.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                frameChars = frameChars[prefix.Length..].Trim();
                return true;
            }
        }

        return false;
    }

    internal static bool HasValidImageHeaderAndDimensions(ReadOnlySpan<byte> bytes) =>
        TryInspectImageHeaderAndDimensions(bytes, out _, out _, out _);

    private static bool TryInspectImageHeaderAndDimensions(
        ReadOnlySpan<byte> bytes,
        out string mediaType,
        out int width,
        out int height)
    {
        if (TryInspectPng(bytes, out width, out height))
        {
            mediaType = "image/png";
            return true;
        }

        if (TryInspectJpeg(bytes, out width, out height))
        {
            mediaType = "image/jpeg";
            return true;
        }

        if (TryInspectWebP(bytes, out width, out height))
        {
            mediaType = "image/webp";
            return true;
        }

        mediaType = string.Empty;
        width = 0;
        height = 0;
        return false;
    }

    private static bool TryInspectPng(ReadOnlySpan<byte> bytes, out int width, out int height)
    {
        width = 0;
        height = 0;

        // 8-byte PNG signature + 25-byte IHDR chunk (4 length + 4 "IHDR" + 13 IHDR data + 4 CRC) = 33 bytes minimum.
        ReadOnlySpan<byte> pngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        if (bytes.Length < 33 || !bytes[..8].SequenceEqual(pngSignature))
        {
            return false;
        }

        uint ihdrLength = BinaryPrimitives.ReadUInt32BigEndian(bytes.Slice(8, 4));
        if (ihdrLength != 13 || !bytes.Slice(12, 4).SequenceEqual("IHDR"u8))
        {
            return false;
        }

        uint rawWidth = BinaryPrimitives.ReadUInt32BigEndian(bytes.Slice(16, 4));
        uint rawHeight = BinaryPrimitives.ReadUInt32BigEndian(bytes.Slice(20, 4));
        if (rawWidth == 0 || rawWidth > int.MaxValue || rawHeight == 0 || rawHeight > int.MaxValue)
        {
            return false;
        }

        width = (int)rawWidth;
        height = (int)rawHeight;
        return true;
    }

    private static bool TryInspectJpeg(ReadOnlySpan<byte> bytes, out int width, out int height)
    {
        width = 0;
        height = 0;

        // SOI (FF D8) followed by markers starting with FF.
        if (bytes.Length < 11 || bytes[0] != 0xFF || bytes[1] != 0xD8 || bytes[2] != 0xFF)
        {
            return false;
        }

        int offset = 2;
        while (offset < bytes.Length)
        {
            if (bytes[offset] != 0xFF)
            {
                return false;
            }

            while (offset < bytes.Length && bytes[offset] == 0xFF)
            {
                offset++;
            }

            if (offset >= bytes.Length)
            {
                return false;
            }

            byte marker = bytes[offset++];

            // Standalone markers with no payload length: TEM (0x01) and RST0..RST7 (0xD0..0xD7).
            if (marker == 0x01 || (marker >= 0xD0 && marker <= 0xD7))
            {
                continue;
            }

            // EOI (0xD9) or SOS (0xDA) reached before any SOF header.
            if (marker == 0xD9 || marker == 0xDA)
            {
                return false;
            }

            if (offset + 2 > bytes.Length)
            {
                return false;
            }

            ushort segmentLength = BinaryPrimitives.ReadUInt16BigEndian(bytes.Slice(offset, 2));
            if (segmentLength < 2 || offset + segmentLength > bytes.Length)
            {
                return false;
            }

            if (IsJpegStartOfFrameMarker(marker))
            {
                if (segmentLength < 8)
                {
                    return false;
                }

                ushort rawHeight = BinaryPrimitives.ReadUInt16BigEndian(bytes.Slice(offset + 3, 2));
                ushort rawWidth = BinaryPrimitives.ReadUInt16BigEndian(bytes.Slice(offset + 5, 2));
                if (rawWidth == 0 || rawHeight == 0)
                {
                    return false;
                }

                width = rawWidth;
                height = rawHeight;
                return true;
            }

            offset += segmentLength;
        }

        return false;
    }

    private static bool IsJpegStartOfFrameMarker(byte marker) =>
        marker is >= 0xC0 and <= 0xCF && marker != 0xC4 && marker != 0xC8 && marker != 0xCC;

    private static bool TryInspectWebP(ReadOnlySpan<byte> bytes, out int width, out int height)
    {
        width = 0;
        height = 0;

        if (bytes.Length < 25
            || !bytes[..4].SequenceEqual("RIFF"u8)
            || !bytes.Slice(8, 4).SequenceEqual("WEBP"u8))
        {
            return false;
        }

        uint riffSize = BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(4, 4));
        if (riffSize < 12)
        {
            return false;
        }

        ReadOnlySpan<byte> chunkType = bytes.Slice(12, 4);
        uint chunkSize = BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(16, 4));

        if (chunkType.SequenceEqual("VP8 "u8))
        {
            // Lossy VP8 bitstream header: 3-byte frame tag + 3-byte keyframe start code (9D 01 2A) + 2-byte width + 2-byte height.
            if (bytes.Length < 30 || chunkSize < 10)
            {
                return false;
            }

            if (bytes[23] != 0x9D || bytes[24] != 0x01 || bytes[25] != 0x2A)
            {
                return false;
            }

            width = BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(26, 2)) & 0x3FFF;
            height = BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(28, 2)) & 0x3FFF;
            return width > 0 && height > 0;
        }

        if (chunkType.SequenceEqual("VP8L"u8))
        {
            // Lossless VP8L bitstream header: 1-byte signature (0x2F) + packed 14-bit (width - 1) and 14-bit (height - 1).
            if (bytes.Length < 25 || chunkSize < 5 || bytes[20] != 0x2F)
            {
                return false;
            }

            uint packed = BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(21, 4));
            width = (int)(packed & 0x3FFF) + 1;
            height = (int)((packed >> 14) & 0x3FFF) + 1;
            return width > 0 && height > 0;
        }

        if (chunkType.SequenceEqual("VP8X"u8))
        {
            // Extended VP8X header: 4-byte flags/reserved + 24-bit (width - 1) + 24-bit (height - 1).
            if (bytes.Length < 30 || chunkSize < 10)
            {
                return false;
            }

            long rawWidth = (bytes[24] | (bytes[25] << 8) | (bytes[26] << 16)) + 1L;
            long rawHeight = (bytes[27] | (bytes[28] << 8) | (bytes[29] << 16)) + 1L;
            if (rawWidth <= 0 || rawWidth > int.MaxValue || rawHeight <= 0 || rawHeight > int.MaxValue || rawWidth * rawHeight > uint.MaxValue)
            {
                return false;
            }

            width = (int)rawWidth;
            height = (int)rawHeight;
            return true;
        }

        return false;
    }
}
