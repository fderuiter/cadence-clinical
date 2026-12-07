using System;
using System.Collections.Generic;
using System.Text;
using System.Xml.Linq;

namespace Cadence.Products.Folio.Coding;

public static partial class TabularParsingHelpers
{
    public static List<string> ExtractRowValues(XElement xmlRow, XNamespace sns, List<string> sharedStrings, int maxColumnIndex)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxColumnIndex);
        int effectiveMaxColumnIndex = Math.Min(maxColumnIndex, MaxColumnIndex);

        var values = new List<string>();
        if (xmlRow is null)
        {
            return values;
        }

        int currentColIndex = 0;

        foreach (XElement c in xmlRow.Elements(sns + "c"))
        {
            string? r = c.Attribute("r")?.Value;
            int colIndex = ColumnNameToIndex(r!, effectiveMaxColumnIndex);
            if (colIndex < currentColIndex)
            {
                throw new InvalidOperationException(
                    $"Invalid cell reference '{r}': cell coordinates must appear in strictly increasing column order.");
            }

            while (currentColIndex < colIndex)
            {
                values.Add(string.Empty);
                currentColIndex++;
            }

            string t = c.Attribute("t")?.Value ?? string.Empty;
            string val = c.Element(sns + "v")?.Value ?? string.Empty;

            if (t == "s" && int.TryParse(val, out int sharedIndex) && sharedStrings is not null && sharedIndex >= 0 && sharedIndex < sharedStrings.Count)
            {
                val = sharedStrings[sharedIndex];
            }
            else if (t == "inlineStr")
            {
                val = c.Element(sns + "is")?.Element(sns + "t")?.Value ?? string.Empty;
            }

            values.Add(val);
            currentColIndex++;
        }

        return values;
    }

    public static List<string> ExtractRowValues(XElement xmlRow, List<string> sharedStrings, int maxColumnIndex) =>
        ExtractRowValues(xmlRow, SpreadsheetNamespace, sharedStrings, maxColumnIndex);

    public static int ColumnNameToIndex(string cellRef, int maxColumnIndex)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxColumnIndex);
        int effectiveMaxColumnIndex = Math.Min(maxColumnIndex, MaxColumnIndex);

        if (string.IsNullOrWhiteSpace(cellRef))
        {
            throw new InvalidOperationException("Invalid cell reference: cell coordinates cannot be null or empty.");
        }

        int letterCount = 0;
        while (letterCount < cellRef.Length && char.IsAsciiLetter(cellRef[letterCount]))
        {
            letterCount++;
        }

        if (letterCount == 0)
        {
            throw new InvalidOperationException($"Invalid cell reference '{cellRef}': missing column coordinates.");
        }

        if (letterCount < cellRef.Length)
        {
            if (cellRef[letterCount] == '0')
            {
                throw new InvalidOperationException($"Invalid cell reference '{cellRef}': row coordinate must be 1-based.");
            }

            for (int i = letterCount; i < cellRef.Length; i++)
            {
                if (!char.IsAsciiDigit(cellRef[i]))
                {
                    throw new InvalidOperationException($"Invalid cell reference '{cellRef}': malformed cell coordinates.");
                }
            }
        }

        int sum = 0;
        try
        {
            for (int i = 0; i < letterCount; i++)
            {
                char upper = char.ToUpperInvariant(cellRef[i]);
                int digit = upper - 'A' + 1;
                sum = checked((sum * 26) + digit);
                if (checked(sum - 1) > effectiveMaxColumnIndex)
                {
                    throw new InvalidOperationException(
                        $"Cell reference '{cellRef}' exceeds the maximum allowed column index of {effectiveMaxColumnIndex}.");
                }
            }

            return checked(sum - 1);
        }
        catch (OverflowException ex)
        {
            throw new InvalidOperationException(
                $"Cell reference '{cellRef}' overflows column index bounds.", ex);
        }
    }

    public static List<string> SplitCsvLine(string line)
    {
        var result = new List<string>();
        if (line is null)
        {
            return result;
        }

        var sb = new StringBuilder();
        bool inQuotes = false;
        int i = 0;

        while (i < line.Length)
        {
            char c = line[i];
            if (c == '"')
            {
                if (inQuotes && i + 1 < line.Length && line[i + 1] == '"')
                {
                    sb.Append('"');
                    i += 2;
                    continue;
                }

                inQuotes = !inQuotes;
            }
            else if (c == ',' && !inQuotes)
            {
                result.Add(sb.ToString().Trim());
                sb.Clear();
            }
            else
            {
                sb.Append(c);
            }

            i++;
        }

        result.Add(sb.ToString().Trim());
        return result;
    }

    public static string GetValue(IReadOnlyList<string>? values, int index)
    {
        if (values is null || index < 0 || index >= values.Count)
        {
            return string.Empty;
        }

        return values[index]?.Trim() ?? string.Empty;
    }

    public static string GetValue(List<string>? values, int index) =>
        GetValue((IReadOnlyList<string>?)values, index);
}
