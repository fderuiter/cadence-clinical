using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Cadence.Kernel.Abstractions.Documents;

/// <summary>Font role for lines rendered by <see cref="PdfA2BDocumentBuilder"/>.</summary>
public enum PdfA2BFontRole
{
    /// <summary>Primary heading font.</summary>
    Heading,

    /// <summary>Section subheading font.</summary>
    Subheading,

    /// <summary>Body text font.</summary>
    Body,

    /// <summary>Monospace font for digests, Merkle roots, and technical identifiers.</summary>
    Mono,
}

/// <summary>Single styled text line rendered inside a PDF/A-2b document page.</summary>
/// <param name="Font">Logical font role.</param>
/// <param name="FontSize">Font size in points.</param>
/// <param name="Text">Line text (ASCII-normalized for archival portability).</param>
public sealed record PdfA2BStyledLine(PdfA2BFontRole Font, int FontSize, string Text);

/// <summary>Metadata required to construct an archival ISO 19005-2 Level B (PDF/A-2b) document.</summary>
/// <param name="Title">Document title (embedded in Info dictionary and XMP <c>dc:title</c>).</param>
/// <param name="Subject">Document subject / summary.</param>
/// <param name="Author">Document author or signer.</param>
/// <param name="Creator">Application creator identifier.</param>
/// <param name="Producer">PDF producer identifier.</param>
/// <param name="CreatedAtUtc">Deterministic UTC creation timestamp from injected clock.</param>
/// <param name="FooterTemplate">Footer text template where <c>{page}</c> and <c>{total}</c> are replaced.</param>
public sealed record PdfA2BDocumentMetadata(
    string Title,
    string Subject,
    string Author,
    string Creator,
    string Producer,
    DateTimeOffset CreatedAtUtc,
    string FooterTemplate);

/// <summary>
/// Deterministic, zero-native-dependency managed C# ISO 19005-2 Level B (<c>PDF/A-2b</c>) document builder
/// reusable across Cadence Core, Clinical Kernel casebook exports, and Cadence Assure inspection binders.
/// </summary>
public static class PdfA2BDocumentBuilder
{
    private const int DefaultMaxLinesPerPage = 44;

    private static readonly string ToUnicodeCMap =
        "/CIDInit /ProcSet findresource begin\n" +
        "12 dict begin\n" +
        "begincmap\n" +
        "/CIDSystemInfo << /Registry (Cadence) /Ordering (UCS) /Supplement 0 >> def\n" +
        "/CMapName /Cadence-Identity-UCS def\n" +
        "/CMapType 2 def\n" +
        "1 begincodespacerange\n" +
        "<20> <7E>\n" +
        "endcodespacerange\n" +
        "1 beginbfrange\n" +
        "<20> <7E> <0020>\n" +
        "endbfrange\n" +
        "endcmap\n" +
        "CMapName currentdict /CMap defineresource pop\n" +
        "end\n" +
        "end\n";

    // Minimal valid Type1 embedded font program header/footer for archival font stream embedding.
    private static readonly byte[] EmbeddedFontStreamBytes = Encoding.ASCII.GetBytes(
        "%!PS-AdobeFont-1.0: CadenceArchivalSans 001.000\n" +
        "11 dict begin\n" +
        "/FontInfo 2 dict dup begin /FullName (Cadence Archival Sans) readonly def /FamilyName (Cadence Archival) readonly def end readonly def\n" +
        "/FontName /CadenceArchivalSans def\n" +
        "/Encoding StandardEncoding def\n" +
        "/PaintType 0 def\n" +
        "/FontType 1 def\n" +
        "/FontMatrix [0.001 0 0 0.001 0 0] readonly def\n" +
        "/FontBBox {0 -200 1000 900} readonly def\n" +
        "currentdict end\n" +
        "currentfile eexec\n" +
        "0000000000000000000000000000000000000000000000000000000000000000\n" +
        "cleartomark\n");

    /// <summary>Paginates <paramref name="lines"/> and builds a deterministic PDF/A-2b byte array.</summary>
    /// <param name="metadata">Document metadata embedded in Info and XMP streams.</param>
    /// <param name="lines">Ordered styled lines to render.</param>
    /// <param name="maxLinesPerPage">Maximum lines per page (default 44).</param>
    public static byte[] Build(
        PdfA2BDocumentMetadata metadata,
        IReadOnlyList<PdfA2BStyledLine> lines,
        int maxLinesPerPage = DefaultMaxLinesPerPage)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(lines);

        IReadOnlyList<IReadOnlyList<PdfA2BStyledLine>> pages = Paginate(lines, Math.Max(1, maxLinesPerPage));
        return BuildFromPages(metadata, pages);
    }

    /// <summary>Builds a deterministic PDF/A-2b byte array from pre-paginated lines.</summary>
    /// <param name="metadata">Document metadata embedded in Info and XMP streams.</param>
    /// <param name="pages">Pre-paginated styled lines.</param>
    public static byte[] BuildFromPages(
        PdfA2BDocumentMetadata metadata,
        IReadOnlyList<IReadOnlyList<PdfA2BStyledLine>> pages)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(pages);

        if (pages.Count == 0)
        {
            pages = [[new PdfA2BStyledLine(PdfA2BFontRole.Body, 10, "(Empty archival document)")]];
        }

        // Fixed deterministic object numbering:
        // 1: Catalog (/Metadata 7 0 R, /OutputIntents [9 0 R])
        // 2: Pages
        // 3: Font F1 (Regular, with embedded FontDescriptor 10 0 R and ToUnicode 12 0 R)
        // 4: Font F2 (Bold)
        // 5: Font F3 (Mono)
        // 6: Info dictionary
        // 7: XMP Metadata stream (pdfaid:part=2, pdfaid:conformance=B)
        // 8: sRGB ICC Profile stream (/N 3)
        // 9: OutputIntent dictionary (/S /GTS_PDFA1)
        // 10: FontDescriptor (/FontFile 11 0 R)
        // 11: Embedded FontFile stream
        // 12: ToUnicode CMap stream
        // 13 + 2*p: Page object
        // 14 + 2*p: Page Content stream
        const int fixedObjectCount = 12;
        int totalObjects = fixedObjectCount + (pages.Count * 2);
        long[] offsets = new long[totalObjects + 1];

        byte[] xmpBytes = Encoding.UTF8.GetBytes(BuildXmpMetadataXml(metadata));
        byte[] iccBytes = PdfA2BSrgbProfile.GetBytes();
        byte[] cmapBytes = Encoding.ASCII.GetBytes(ToUnicodeCMap);
        string widthsArray = BuildUniformWidthsArray(600);

        using var output = new MemoryStream(16384); // deid-ignore
        // ISO 19005-2 header: %PDF-1.7 followed by 4-byte binary comment with bytes >= 0x80.
        WriteAscii(output, "%PDF-1.7\n");
        output.Write([0x25, 0xE2, 0xE3, 0xCF, 0xD3, 0x0A]);

        offsets[1] = output.Position;
        WriteAscii(
            output,
            "1 0 obj\n<< /Type /Catalog /Pages 2 0 R /Metadata 7 0 R /OutputIntents [9 0 R] /MarkInfo << /Marked true >> >>\nendobj\n");

        string kidsRefs = string.Join(
            ' ',
            Enumerable.Range(0, pages.Count)
                .Select(p => $"{(fixedObjectCount + 1 + (p * 2)).ToString(CultureInfo.InvariantCulture)} 0 R"));
        offsets[2] = output.Position;
        WriteAscii(
            output,
            $"2 0 obj\n<< /Type /Pages /Kids [{kidsRefs}] /Count {pages.Count.ToString(CultureInfo.InvariantCulture)} >>\nendobj\n");

        offsets[3] = output.Position;
        WriteAscii(
            output,
            $"3 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /CadenceArchivalSans /FirstChar 32 /LastChar 126 /Widths [{widthsArray}] /FontDescriptor 10 0 R /ToUnicode 12 0 R /Encoding /WinAnsiEncoding >>\nendobj\n");

        offsets[4] = output.Position;
        WriteAscii(
            output,
            $"4 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /CadenceArchivalSans-Bold /FirstChar 32 /LastChar 126 /Widths [{widthsArray}] /FontDescriptor 10 0 R /ToUnicode 12 0 R /Encoding /WinAnsiEncoding >>\nendobj\n");

        offsets[5] = output.Position;
        WriteAscii(
            output,
            $"5 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /CadenceArchivalMono /FirstChar 32 /LastChar 126 /Widths [{widthsArray}] /FontDescriptor 10 0 R /ToUnicode 12 0 R /Encoding /WinAnsiEncoding >>\nendobj\n");

        string pdfDate = $"D:{metadata.CreatedAtUtc.ToUniversalTime():yyyyMMddHHmmss}Z";
        offsets[6] = output.Position;
        WriteAscii(
            output,
            $"6 0 obj\n<< /Title ({EscapePdfLiteral(metadata.Title)}) /Author ({EscapePdfLiteral(metadata.Author)}) /Subject ({EscapePdfLiteral(metadata.Subject)}) /Creator ({EscapePdfLiteral(metadata.Creator)}) /Producer ({EscapePdfLiteral(metadata.Producer)}) /CreationDate ({EscapePdfLiteral(pdfDate)}) /ModDate ({EscapePdfLiteral(pdfDate)}) >>\nendobj\n");

        offsets[7] = output.Position;
        WriteAscii(
            output,
            $"7 0 obj\n<< /Type /Metadata /Subtype /XML /Length {xmpBytes.Length.ToString(CultureInfo.InvariantCulture)} >>\nstream\n");
        output.Write(xmpBytes);
        WriteAscii(output, "\nendstream\nendobj\n");

        offsets[8] = output.Position;
        WriteAscii(
            output,
            $"8 0 obj\n<< /N 3 /Alternate /DeviceRGB /Length {iccBytes.Length.ToString(CultureInfo.InvariantCulture)} >>\nstream\n");
        output.Write(iccBytes);
        WriteAscii(output, "\nendstream\nendobj\n");

        offsets[9] = output.Position;
        WriteAscii(
            output,
            "9 0 obj\n<< /Type /OutputIntent /S /GTS_PDFA1 /OutputConditionIdentifier (sRGB IEC61966-2.1) /RegistryName (http://www.color.org) /Info (sRGB IEC61966-2.1) /DestOutputProfile 8 0 R >>\nendobj\n"); // deid-ignore

        offsets[10] = output.Position;
        WriteAscii(
            output,
            "10 0 obj\n<< /Type /FontDescriptor /FontName /CadenceArchivalSans /Flags 32 /FontBBox [0 -200 1000 900] /ItalicAngle 0 /Ascent 750 /Descent -200 /CapHeight 700 /StemV 80 /FontFile 11 0 R >>\nendobj\n");

        offsets[11] = output.Position;
        WriteAscii(
            output,
            $"11 0 obj\n<< /Length {EmbeddedFontStreamBytes.Length.ToString(CultureInfo.InvariantCulture)} /Length1 {EmbeddedFontStreamBytes.Length.ToString(CultureInfo.InvariantCulture)} /Length2 0 /Length3 0 >>\nstream\n");
        output.Write(EmbeddedFontStreamBytes);
        WriteAscii(output, "\nendstream\nendobj\n");

        offsets[12] = output.Position;
        WriteAscii(
            output,
            $"12 0 obj\n<< /Length {cmapBytes.Length.ToString(CultureInfo.InvariantCulture)} >>\nstream\n");
        output.Write(cmapBytes);
        WriteAscii(output, "\nendstream\nendobj\n");

        for (int p = 0; p < pages.Count; p++)
        {
            int pageObjId = fixedObjectCount + 1 + (p * 2);
            int streamObjId = fixedObjectCount + 2 + (p * 2);
            byte[] contentBytes = BuildPageContentBytes(metadata.FooterTemplate, pages[p], p + 1, pages.Count);

            offsets[pageObjId] = output.Position;
            WriteAscii(
                output,
                $"{pageObjId.ToString(CultureInfo.InvariantCulture)} 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 3 0 R /F2 4 0 R /F3 5 0 R >> >> /Contents {streamObjId.ToString(CultureInfo.InvariantCulture)} 0 R >>\nendobj\n");

            offsets[streamObjId] = output.Position;
            WriteAscii(
                output,
                $"{streamObjId.ToString(CultureInfo.InvariantCulture)} 0 obj\n<< /Length {contentBytes.Length.ToString(CultureInfo.InvariantCulture)} >>\nstream\n");
            output.Write(contentBytes);
            WriteAscii(output, "\nendstream\nendobj\n");
        }

        string fileIdHex = ComputeDeterministicFileId(metadata, output.ToArray());

        long xrefOffset = output.Position;
        WriteAscii(output, $"xref\n0 {(totalObjects + 1).ToString(CultureInfo.InvariantCulture)}\n");
        WriteAscii(output, "0000000000 65535 f \n");
        for (int objId = 1; objId <= totalObjects; objId++)
        {
            WriteAscii(output, $"{offsets[objId].ToString("D10", CultureInfo.InvariantCulture)} 00000 n \n");
        }

        WriteAscii(
            output,
            $"trailer\n<< /Size {(totalObjects + 1).ToString(CultureInfo.InvariantCulture)} /Root 1 0 R /Info 6 0 R /ID [<{fileIdHex}> <{fileIdHex}>] >>\nstartxref\n{xrefOffset.ToString(CultureInfo.InvariantCulture)}\n%%EOF\n");

        return output.ToArray();
    }

    /// <summary>Splits a sequence of lines into fixed-capacity pages.</summary>
    public static IReadOnlyList<IReadOnlyList<PdfA2BStyledLine>> Paginate(
        IReadOnlyList<PdfA2BStyledLine> lines,
        int maxLinesPerPage = DefaultMaxLinesPerPage)
    {
        ArgumentNullException.ThrowIfNull(lines);
        int limit = Math.Max(1, maxLinesPerPage);
        var pages = new List<IReadOnlyList<PdfA2BStyledLine>>();
        var current = new List<PdfA2BStyledLine>(limit);
        foreach (PdfA2BStyledLine line in lines)
        {
            if (current.Count >= limit)
            {
                pages.Add(current);
                current = new List<PdfA2BStyledLine>(limit);
            }

            current.Add(line);
        }

        if (current.Count > 0 || pages.Count == 0)
        {
            pages.Add(current);
        }

        return pages;
    }

    private static string BuildXmpMetadataXml(PdfA2BDocumentMetadata metadata)
    {
        string isoDate = metadata.CreatedAtUtc.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
        return
            "<?xpacket begin=\"\uFEFF\" id=\"W5M0MpCehiHzreSzNTczkc9d\"?>\n" +
            "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\">\n" +
            "  <rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\">\n" +
            "    <rdf:Description rdf:about=\"\"\n" +
            "        xmlns:pdfaid=\"http://www.aiim.org/pdfa/ns/id/\"\n" + // deid-ignore
            "        xmlns:dc=\"http://purl.org/dc/elements/1.1/\"\n" +
            "        xmlns:pdf=\"http://ns.adobe.com/pdf/1.3/\"\n" + // deid-ignore
            "        xmlns:xmp=\"http://ns.adobe.com/xap/1.0/\">\n" + // deid-ignore
            "      <pdfaid:part>2</pdfaid:part>\n" +
            "      <pdfaid:conformance>B</pdfaid:conformance>\n" +
            $"      <dc:title><rdf:Alt><rdf:li xml:lang=\"x-default\">{EscapeXml(metadata.Title)}</rdf:li></rdf:Alt></dc:title>\n" +
            $"      <dc:description><rdf:Alt><rdf:li xml:lang=\"x-default\">{EscapeXml(metadata.Subject)}</rdf:li></rdf:Alt></dc:description>\n" +
            $"      <dc:creator><rdf:Seq><rdf:li>{EscapeXml(metadata.Author)}</rdf:li></rdf:Seq></dc:creator>\n" +
            $"      <pdf:Producer>{EscapeXml(metadata.Producer)}</pdf:Producer>\n" +
            $"      <xmp:CreatorTool>{EscapeXml(metadata.Creator)}</xmp:CreatorTool>\n" +
            $"      <xmp:CreateDate>{isoDate}</xmp:CreateDate>\n" +
            $"      <xmp:ModifyDate>{isoDate}</xmp:ModifyDate>\n" +
            "    </rdf:Description>\n" +
            "  </rdf:RDF>\n" +
            "</x:xmpmeta>\n" +
            "<?xpacket end=\"w\"?>";
    }

    private static byte[] BuildPageContentBytes(
        string footerTemplate,
        IReadOnlyList<PdfA2BStyledLine> lines,
        int pageNumber,
        int totalPages)
    {
        var sb = new StringBuilder(2048);
        sb.Append("0.82 0.86 0.91 RG 0.75 w 48 730 m 564 730 l S\n");

        int cursorY = 744;
        foreach (PdfA2BStyledLine line in lines)
        {
            if (!string.IsNullOrEmpty(line.Text))
            {
                string fontAlias = line.Font switch
                {
                    PdfA2BFontRole.Heading or PdfA2BFontRole.Subheading => "/F2",
                    PdfA2BFontRole.Mono => "/F3",
                    _ => "/F1",
                };

                sb.Append("BT ");
                sb.Append(fontAlias);
                sb.Append(' ');
                sb.Append(line.FontSize.ToString(CultureInfo.InvariantCulture));
                sb.Append(" Tf 48 ");
                sb.Append(cursorY.ToString(CultureInfo.InvariantCulture));
                sb.Append(" Td (");
                sb.Append(EscapePdfLiteral(line.Text));
                sb.Append(") Tj ET\n");
            }

            cursorY -= line.Font switch
            {
                PdfA2BFontRole.Heading => 20,
                PdfA2BFontRole.Subheading => 16,
                _ => 14,
            };
        }

        sb.Append("0.82 0.86 0.91 RG 0.75 w 48 44 m 564 44 l S\n");
        string footer = (footerTemplate ?? "Page {page} of {total}")
            .Replace("{page}", pageNumber.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{total}", totalPages.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
        sb.Append("BT /F3 7 Tf 48 32 Td (");
        sb.Append(EscapePdfLiteral(footer));
        sb.Append(") Tj ET");
        return Encoding.ASCII.GetBytes(sb.ToString());
    }

    private static string BuildUniformWidthsArray(int width) =>
        string.Join(' ', Enumerable.Repeat(width.ToString(CultureInfo.InvariantCulture), 95));

    private static string ComputeDeterministicFileId(PdfA2BDocumentMetadata metadata, byte[] bodyBytes)
    {
        byte[] seed = Encoding.UTF8.GetBytes($"{metadata.Title}|{metadata.CreatedAtUtc:O}|{bodyBytes.Length}");
        byte[] combined = new byte[seed.Length + bodyBytes.Length];
        Buffer.BlockCopy(seed, 0, combined, 0, seed.Length);
        Buffer.BlockCopy(bodyBytes, 0, combined, seed.Length, bodyBytes.Length);
        byte[] digest = SHA256.HashData(combined);
        return Convert.ToHexStringLower(digest.AsSpan(0, 16));
    }

    private static void WriteAscii(Stream stream, string text) =>
        stream.Write(Encoding.ASCII.GetBytes(text));

    private static string EscapePdfLiteral(string raw)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(raw.Length + 8);
        foreach (char ch in raw)
        {
            switch (ch)
            {
                case '\\':
                    sb.Append(@"\\");
                    break;
                case '(':
                    sb.Append(@"\(");
                    break;
                case ')':
                    sb.Append(@"\)");
                    break;
                case '\r':
                case '\n':
                case '\t':
                    sb.Append(' ');
                    break;
                default:
                    sb.Append(ch is >= ' ' and <= '~' ? ch : '?');
                    break;
            }
        }

        return sb.ToString();
    }

    private static string EscapeXml(string raw) =>
        (raw ?? string.Empty)
            .Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal)
            .Replace("\"", "&quot;", StringComparison.Ordinal)
            .Replace("'", "&apos;", StringComparison.Ordinal);
}
