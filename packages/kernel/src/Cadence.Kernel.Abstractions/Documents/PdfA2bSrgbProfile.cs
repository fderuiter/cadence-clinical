using System;
using System.Buffers.Binary;
using System.Text;

namespace Cadence.Kernel.Abstractions.Documents;

/// <summary>
/// Builds a deterministic, valid minimal sRGB IEC61966-2.1 ICC v2.1 profile (RGB matrix/TRC)
/// in managed C# with zero native dependencies for PDF/A-2b <c>OutputIntent</c> embedding.
/// </summary>
internal static class PdfA2BSrgbProfile
{
    private static readonly Lazy<byte[]> CachedProfile = new(BuildProfileBytes);

    /// <summary>Returns the canonical sRGB ICC profile byte array.</summary>
    public static byte[] GetBytes() => CachedProfile.Value;

    private static byte[] BuildProfileBytes()
    {
        // Standard ICC v2.1 header (128 bytes) + tag table (4 + 9*12 = 112 bytes) + tag payloads.
        byte[] descTag = BuildTextDescriptionTag("sRGB IEC61966-2.1");
        byte[] cprtTag = BuildTextTag("Cadence Clinical Archival sRGB Profile");
        byte[] wtptTag = BuildXyzTag(0.9505, 1.0000, 1.0890); // D65
        byte[] rXyzTag = BuildXyzTag(0.4361, 0.2225, 0.0139);
        byte[] gXyzTag = BuildXyzTag(0.3851, 0.7169, 0.0971);
        byte[] bXyzTag = BuildXyzTag(0.1431, 0.0606, 0.7141);
        byte[] trcTag = BuildGammaCurveTag(2.2);

        (string Sig, byte[] Data)[] tags =
        [
            ("desc", descTag),
            ("cprt", cprtTag),
            ("wtpt", wtptTag),
            ("rXYZ", rXyzTag),
            ("gXYZ", gXyzTag),
            ("bXYZ", bXyzTag),
            ("rTRC", trcTag),
            ("gTRC", trcTag),
            ("bTRC", trcTag),
        ];

        const int headerSize = 128;
        int tagTableSize = 4 + (tags.Length * 12);
        int cursor = Align4(headerSize + tagTableSize);

        // Share TRC payload offset across rTRC, gTRC, bTRC.
        int[] offsets = new int[tags.Length];
        int trcOffset = -1;
        for (int i = 0; i < tags.Length; i++)
        {
            if (ReferenceEquals(tags[i].Data, trcTag) && trcOffset >= 0)
            {
                offsets[i] = trcOffset;
                continue;
            }

            offsets[i] = cursor;
            if (ReferenceEquals(tags[i].Data, trcTag))
            {
                trcOffset = cursor;
            }

            cursor = Align4(cursor + tags[i].Data.Length);
        }

        byte[] profile = new byte[cursor];
        BinaryPrimitives.WriteUInt32BigEndian(profile.AsSpan(0, 4), (uint)profile.Length);
        WriteAscii(profile, 4, "CADN"); // CMM type
        profile[8] = 2; // ICC v2.1.0
        profile[9] = 0x10;
        WriteAscii(profile, 12, "mntr"); // Display device
        WriteAscii(profile, 16, "RGB "); // Color space
        WriteAscii(profile, 20, "XYZ "); // PCS
        BinaryPrimitives.WriteUInt16BigEndian(profile.AsSpan(24, 2), 2026);
        BinaryPrimitives.WriteUInt16BigEndian(profile.AsSpan(26, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(profile.AsSpan(28, 2), 1);
        WriteAscii(profile, 36, "acsp"); // Profile file signature
        WriteAscii(profile, 40, "APPL");
        // PCS illuminant D50 (0.9642, 1.0000, 0.8249) in s15Fixed16Number
        BinaryPrimitives.WriteInt32BigEndian(profile.AsSpan(68, 4), ToS15Fixed16(0.9642));
        BinaryPrimitives.WriteInt32BigEndian(profile.AsSpan(72, 4), ToS15Fixed16(1.0000));
        BinaryPrimitives.WriteInt32BigEndian(profile.AsSpan(76, 4), ToS15Fixed16(0.8249));
        WriteAscii(profile, 80, "CADN");

        BinaryPrimitives.WriteUInt32BigEndian(profile.AsSpan(headerSize, 4), (uint)tags.Length);
        for (int i = 0; i < tags.Length; i++)
        {
            int entryPos = headerSize + 4 + (i * 12);
            WriteAscii(profile, entryPos, tags[i].Sig);
            BinaryPrimitives.WriteUInt32BigEndian(profile.AsSpan(entryPos + 4, 4), (uint)offsets[i]);
            BinaryPrimitives.WriteUInt32BigEndian(profile.AsSpan(entryPos + 8, 4), (uint)tags[i].Data.Length);
            Buffer.BlockCopy(tags[i].Data, 0, profile, offsets[i], tags[i].Data.Length);
        }

        return profile;
    }

    private static byte[] BuildXyzTag(double x, double y, double z)
    {
        byte[] buf = new byte[20];
        WriteAscii(buf, 0, "XYZ ");
        BinaryPrimitives.WriteInt32BigEndian(buf.AsSpan(8, 4), ToS15Fixed16(x));
        BinaryPrimitives.WriteInt32BigEndian(buf.AsSpan(12, 4), ToS15Fixed16(y));
        BinaryPrimitives.WriteInt32BigEndian(buf.AsSpan(16, 4), ToS15Fixed16(z));
        return buf;
    }

    private static byte[] BuildGammaCurveTag(double gamma)
    {
        byte[] buf = new byte[14];
        WriteAscii(buf, 0, "curv");
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(8, 4), 1);
        ushort u8Fixed8 = (ushort)Math.Round(gamma * 256.0);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(12, 2), u8Fixed8);
        return buf;
    }

    private static byte[] BuildTextTag(string text)
    {
        byte[] ascii = Encoding.ASCII.GetBytes(text);
        byte[] buf = new byte[8 + ascii.Length + 1];
        WriteAscii(buf, 0, "text");
        Buffer.BlockCopy(ascii, 0, buf, 8, ascii.Length);
        return buf;
    }

    private static byte[] BuildTextDescriptionTag(string text)
    {
        byte[] ascii = Encoding.ASCII.GetBytes(text);
        int asciiCount = ascii.Length + 1;
        // 'desc' (4) + reserved (4) + asciiCount (4) + ascii + unicode (8) + scriptcode (67)
        byte[] buf = new byte[12 + asciiCount + 8 + 67];
        WriteAscii(buf, 0, "desc");
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(8, 4), (uint)asciiCount);
        Buffer.BlockCopy(ascii, 0, buf, 12, ascii.Length);
        return buf;
    }

    private static int ToS15Fixed16(double value) => (int)Math.Round(value * 65536.0);

    private static int Align4(int value) => (value + 3) & ~3;

    private static void WriteAscii(byte[] destination, int offset, string text)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(text);
        Buffer.BlockCopy(bytes, 0, destination, offset, bytes.Length);
    }
}
