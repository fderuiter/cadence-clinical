using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

namespace Cadence.Products.Lens.ReferenceRanges.Import;

/// <summary>
/// Shared parsing helpers for CSV and OpenXML Excel spreadsheets.
/// </summary>
public static partial class TabularParsingHelpers
{
    public static readonly XNamespace SpreadsheetNamespace = "http://schemas.openxmlformats.org/spreadsheetml/2006/main"; // deid-ignore

    /// <summary>
    /// Maximum 0-based column index permitted by OpenXML SpreadsheetML (column <c>XFD</c>, 16,384th column).
    /// </summary>
    public const int MaxColumnIndex = 16_383;

    /// <summary>
    /// Opens a <see cref="ZipArchive"/> for reading while enforcing archive size and entry-count quotas.
    /// </summary>
    public static ZipArchive OpenArchive(Stream stream, TabularArchiveQuotas? quotas = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        long? compressedBytes = stream.CanSeek ? Math.Max(0L, stream.Length - stream.Position) : null;
        var tracker = new TabularQuotaTracker(quotas ?? TabularArchiveQuotas.Default, compressedBytes);
        return OpenArchive(stream, tracker);
    }

    internal static ZipArchive OpenArchive(Stream stream, TabularQuotaTracker quotaTracker)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(quotaTracker);

        if (stream.CanSeek)
        {
            quotaTracker.ValidateCompressedArchiveLength(Math.Max(0L, stream.Length - stream.Position));
        }

        ZipArchive? zip = null;
        try
        {
            zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
            quotaTracker.ValidateDeclaredArchiveEntryCount(zip.Entries.Count);
            return zip;
        }
        catch (InvalidDataException ex)
        {
            zip?.Dispose();
            throw new InvalidOperationException($"Invalid XLSX archive: {ex.Message}", ex);
        }
        catch
        {
            zip?.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Loads shared strings table from an OpenXML ZIP archive.
    /// </summary>
    public static List<string> LoadSharedStrings(ZipArchive zip, XNamespace? ns = null) =>
        LoadSharedStrings(zip, ns, TabularArchiveQuotas.Default);

    /// <summary>
    /// Loads shared strings table from an OpenXML ZIP archive using explicit archive and XML quotas.
    /// </summary>
    public static List<string> LoadSharedStrings(ZipArchive zip, XNamespace? ns, TabularArchiveQuotas? quotas)
    {
        ArgumentNullException.ThrowIfNull(zip);
        var tracker = new TabularQuotaTracker(quotas ?? TabularArchiveQuotas.Default);
        return LoadSharedStrings(zip, tracker, ns);
    }

    internal static List<string> LoadSharedStrings(ZipArchive zip, TabularQuotaTracker quotaTracker, XNamespace? ns = null)
    {
        ArgumentNullException.ThrowIfNull(zip);
        ArgumentNullException.ThrowIfNull(quotaTracker);
        XNamespace targetNs = ns ?? SpreadsheetNamespace;

        try
        {
            quotaTracker.ValidateDeclaredArchiveEntryCount(zip.Entries.Count);

            var sharedStrings = new List<string>();
            var sharedStringsEntry = zip.GetEntry("xl/sharedStrings.xml");
            if (sharedStringsEntry == null)
            {
                return sharedStrings;
            }

            using var entryStream = quotaTracker.OpenBoundedEntryStream(sharedStringsEntry);
            using var reader = XmlReader.Create(entryStream, CreateSafeXmlReaderSettings(quotaTracker.Quotas));

            reader.MoveToContent();
            while (!reader.EOF)
            {
                if (reader.NodeType == XmlNodeType.Element
                    && reader.LocalName == "si"
                    && reader.NamespaceURI == targetNs.NamespaceName)
                {
                    if (sharedStrings.Count >= quotaTracker.Quotas.MaxSharedStrings)
                    {
                        throw new InvalidOperationException(
                            $"Shared strings table exceeds maximum limit of {quotaTracker.Quotas.MaxSharedStrings} entries.");
                    }

                    if (XNode.ReadFrom(reader) is XElement si)
                    {
                        var textNodes = si.Descendants(targetNs + "t").Select(t => t.Value);
                        sharedStrings.Add(string.Concat(textNodes));
                    }

                    continue;
                }

                reader.Read();
            }

            return sharedStrings;
        }
        catch (Exception ex) when (ex is InvalidDataException or XmlException)
        {
            throw new InvalidOperationException($"Invalid XLSX shared strings XML: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// Loads worksheet row elements from the primary worksheet in an OpenXML ZIP archive.
    /// </summary>
    public static List<XElement> LoadWorksheetRows(ZipArchive zip, XNamespace? ns = null) =>
        LoadWorksheetRows(zip, ns, TabularArchiveQuotas.Default);

    /// <summary>
    /// Loads worksheet row elements from the primary worksheet in an OpenXML ZIP archive with an explicit row cap.
    /// </summary>
    public static List<XElement> LoadWorksheetRows(ZipArchive zip, int maxRows, XNamespace? ns = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxRows);
        return LoadWorksheetRows(zip, ns, TabularArchiveQuotas.Default with { MaxWorksheetRows = maxRows });
    }

    /// <summary>
    /// Loads worksheet row elements from the primary worksheet in an OpenXML ZIP archive using explicit archive and XML quotas.
    /// </summary>
    public static List<XElement> LoadWorksheetRows(ZipArchive zip, XNamespace? ns, TabularArchiveQuotas? quotas)
    {
        ArgumentNullException.ThrowIfNull(zip);
        var tracker = new TabularQuotaTracker(quotas ?? TabularArchiveQuotas.Default);
        return LoadWorksheetRows(zip, tracker, ns);
    }

    internal static List<XElement> LoadWorksheetRows(ZipArchive zip, TabularQuotaTracker quotaTracker, XNamespace? ns = null)
    {
        ArgumentNullException.ThrowIfNull(zip);
        ArgumentNullException.ThrowIfNull(quotaTracker);
        XNamespace targetNs = ns ?? SpreadsheetNamespace;

        ZipArchiveEntry? sheetEntry;
        try
        {
            quotaTracker.ValidateDeclaredArchiveEntryCount(zip.Entries.Count);
            sheetEntry = zip.GetEntry("xl/worksheets/sheet1.xml")
                ?? zip.Entries.FirstOrDefault(e => e.FullName.StartsWith("xl/worksheets/sheet", StringComparison.OrdinalIgnoreCase));
        }
        catch (InvalidDataException ex)
        {
            throw new InvalidOperationException($"Invalid XLSX archive structure: {ex.Message}", ex);
        }

        if (sheetEntry == null)
        {
            throw new InvalidOperationException("Invalid XLSX format: missing worksheet data.");
        }

        try
        {
            var rows = new List<XElement>();
            bool processedSheetData = false;

            using var sheetStream = quotaTracker.OpenBoundedEntryStream(sheetEntry);
            using var reader = XmlReader.Create(sheetStream, CreateSafeXmlReaderSettings(quotaTracker.Quotas));

            reader.MoveToContent();
            while (!reader.EOF)
            {
                if (!processedSheetData
                    && reader.NodeType == XmlNodeType.Element
                    && reader.LocalName == "sheetData"
                    && reader.NamespaceURI == targetNs.NamespaceName)
                {
                    processedSheetData = true;
                    if (reader.IsEmptyElement)
                    {
                        reader.Read();
                        continue;
                    }

                    reader.Read();
                    while (!reader.EOF)
                    {
                        if (reader.NodeType == XmlNodeType.EndElement
                            && reader.LocalName == "sheetData"
                            && reader.NamespaceURI == targetNs.NamespaceName)
                        {
                            reader.Read();
                            break;
                        }

                        if (reader.NodeType == XmlNodeType.Element)
                        {
                            if (reader.LocalName == "row" && reader.NamespaceURI == targetNs.NamespaceName)
                            {
                                if (rows.Count >= quotaTracker.Quotas.MaxWorksheetRows)
                                {
                                    throw new InvalidOperationException(
                                        $"Worksheet exceeds maximum limit of {quotaTracker.Quotas.MaxWorksheetRows} row elements.");
                                }

                                if (XNode.ReadFrom(reader) is XElement rowElement)
                                {
                                    rows.Add(rowElement);
                                }

                                continue;
                            }

                            reader.Skip();
                            continue;
                        }

                        reader.Read();
                    }

                    continue;
                }

                reader.Read();
            }

            return rows;
        }
        catch (Exception ex) when (ex is InvalidDataException or XmlException)
        {
            throw new InvalidOperationException($"Invalid XLSX worksheet XML: {ex.Message}", ex);
        }
    }

    private static XmlReaderSettings CreateSafeXmlReaderSettings(TabularArchiveQuotas quotas) =>
        new()
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = quotas.MaxCharactersInDocument,
            MaxCharactersFromEntities = 1_024,
            CloseInput = false,
        };
}
