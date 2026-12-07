using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

using Cadence.Products.Allocate.Contracts;

namespace Cadence.Products.Allocate.Devices;

/// <summary>
/// Stateless engine for decoding GS1-128, GS1-DataMatrix, HIBCC-128, and HIBCC-DataMatrix UDI barcode payloads.
/// Validates GTIN Mod-10 and HIBCC Mod-43 checksums per FDA UDI Rule, EU MDR/IVDR, and ISO 14155:2020.
/// </summary>
public static class UdiParser
{
    private static readonly char[] HibccMod43Chars = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ-. $/+%".ToCharArray();

    public static ParsedUdiResponse Parse(string rawBarcode)
    {
        if (string.IsNullOrWhiteSpace(rawBarcode))
        {
            return new ParsedUdiResponse(
                RawBarcode: rawBarcode ?? string.Empty,
                UdiCarrierFormat: "RAW_UDI",
                UdiDi: string.Empty,
                LotNumber: null,
                SerialNumber: null,
                ExpirationDate: null,
                ManufacturingDate: null,
                SoftwareVersion: null,
                IsValid: false,
                ValidationErrors: ["Barcode string cannot be null or empty."]);
        }

        string trimmed = rawBarcode.Trim();
        var errors = new List<string>();

        if (trimmed.StartsWith("+", StringComparison.Ordinal)
            || trimmed.StartsWith("]d2+", StringComparison.Ordinal)
            || trimmed.StartsWith("]C0+", StringComparison.Ordinal))
        {
            return ParseHibcc(trimmed);
        }

        if (trimmed.Contains("(01)", StringComparison.Ordinal)
            || trimmed.StartsWith("01", StringComparison.Ordinal)
            || trimmed.StartsWith("]C1", StringComparison.Ordinal)
            || trimmed.StartsWith("]d2", StringComparison.Ordinal))
        {
            return ParseGs1(trimmed);
        }

        if (Regex.IsMatch(trimmed, @"^\d{14}$"))
        {
            bool validGtin = ValidateGtinMod10(trimmed);
            if (!validGtin)
            {
                errors.Add("GTIN-14 Modulo 10 check digit verification failed.");
            }

            return new ParsedUdiResponse(
                RawBarcode: trimmed,
                UdiCarrierFormat: "GS1_128",
                UdiDi: trimmed,
                LotNumber: null,
                SerialNumber: null,
                ExpirationDate: null,
                ManufacturingDate: null,
                SoftwareVersion: null,
                IsValid: validGtin,
                ValidationErrors: errors);
        }

        return new ParsedUdiResponse(
            RawBarcode: trimmed,
            UdiCarrierFormat: "RAW_UDI",
            UdiDi: trimmed,
            LotNumber: null,
            SerialNumber: null,
            ExpirationDate: null,
            ManufacturingDate: null,
            SoftwareVersion: null,
            IsValid: true,
            ValidationErrors: Array.Empty<string>());
    }

    public static bool ValidateGtinMod10(string gtin)
    {
        if (string.IsNullOrWhiteSpace(gtin) || gtin.Length != 14 || !ulong.TryParse(gtin, out _))
        {
            return false;
        }

        int sum = 0;
        for (int i = 0; i < 13; i++)
        {
            int digit = gtin[i] - '0';
            sum += (i % 2 == 0) ? digit * 3 : digit;
        }

        int checkDigit = (10 - (sum % 10)) % 10;
        return checkDigit == (gtin[13] - '0');
    }

    public static bool IsHibccMod43Valid(string code)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length < 2)
        {
            return false;
        }

        int sum = 0;
        string payload = code[..^1];
        char expectedCheck = code[^1];

        foreach (char c in payload)
        {
            int index = Array.IndexOf(HibccMod43Chars, char.ToUpperInvariant(c));
            if (index == -1)
            {
                return false;
            }

            sum += index;
        }

        int checkIndex = sum % 43;
        return HibccMod43Chars[checkIndex] == char.ToUpperInvariant(expectedCheck);
    }

    private static ParsedUdiResponse ParseGs1(string barcode)
    {
        var errors = new List<string>();
        string clean = barcode;

        if (clean.StartsWith("]C1", StringComparison.Ordinal) || clean.StartsWith("]d2", StringComparison.Ordinal))
        {
            clean = clean[3..];
        }

        string carrierFormat = barcode.Contains("]d2", StringComparison.Ordinal) || barcode.Contains("DataMatrix", StringComparison.Ordinal)
            ? "GS1_DATAMATRIX"
            : "GS1_128";

        string udiDi = string.Empty;
        string? lotNumber = null;
        string? serialNumber = null;
        string? expirationDate = null;
        string? manufacturingDate = null;
        string? softwareVersion = null;

        if (clean.Contains("(01)", StringComparison.Ordinal))
        {
            MatchCollection matches = Regex.Matches(clean, @"\((?<ai>\d{2,4})\)(?<val>[^\(\)]+)");
            for (int m = 0; m < matches.Count; m++)
            {
                Match match = matches[m];
                string ai = match.Groups["ai"].Value;
                string val = match.Groups["val"].Value.Trim();

                switch (ai)
                {
                    case "01": udiDi = val; break;
                    case "10": lotNumber = val; break;
                    case "11": manufacturingDate = FormatGs1Date(val); break;
                    case "17": expirationDate = FormatGs1Date(val); break;
                    case "21": serialNumber = val; break;
                    case "8012": softwareVersion = val; break;
                }
            }
        }
        else
        {
            int index = 0;
            while (index < clean.Length)
            {
                if (clean[index] == '\x1d' || clean[index] == '\u001d')
                {
                    index++;
                    continue;
                }

                if (index + 2 <= clean.Length && clean.AsSpan(index, 2).SequenceEqual("01") && index + 16 <= clean.Length)
                {
                    udiDi = clean.Substring(index + 2, 14);
                    index += 16;
                }
                else if (index + 2 <= clean.Length && clean.AsSpan(index, 2).SequenceEqual("17") && index + 8 <= clean.Length)
                {
                    expirationDate = FormatGs1Date(clean.Substring(index + 2, 6));
                    index += 8;
                }
                else if (index + 2 <= clean.Length && clean.AsSpan(index, 2).SequenceEqual("11") && index + 8 <= clean.Length)
                {
                    manufacturingDate = FormatGs1Date(clean.Substring(index + 2, 6));
                    index += 8;
                }
                else if (index + 2 <= clean.Length && clean.AsSpan(index, 2).SequenceEqual("10"))
                {
                    index += 2;
                    int end = clean.IndexOfAny(['\x1d', '\u001d'], index);
                    if (end == -1)
                    {
                        int next21 = clean.IndexOf("21", index, StringComparison.Ordinal);
                        int next17 = clean.IndexOf("17", index, StringComparison.Ordinal);
                        int next11 = clean.IndexOf("11", index, StringComparison.Ordinal);
                        int nextAi = Math.Min(next21 == -1 ? int.MaxValue : next21, Math.Min(next17 == -1 ? int.MaxValue : next17, next11 == -1 ? int.MaxValue : next11));
                        end = nextAi == int.MaxValue ? clean.Length : nextAi;
                    }

                    lotNumber = clean[index..end];
                    index = end;
                }
                else if (index + 2 <= clean.Length && clean.AsSpan(index, 2).SequenceEqual("21"))
                {
                    index += 2;
                    int end = clean.IndexOfAny(['\x1d', '\u001d'], index);
                    if (end == -1)
                    {
                        end = clean.Length;
                    }

                    serialNumber = clean[index..end];
                    index = end;
                }
                else if (index + 4 <= clean.Length && clean.AsSpan(index, 4).SequenceEqual("8012"))
                {
                    index += 4;
                    int end = clean.IndexOfAny(['\x1d', '\u001d'], index);
                    if (end == -1)
                    {
                        end = clean.Length;
                    }

                    softwareVersion = clean[index..end];
                    index = end;
                }
                else
                {
                    index++;
                }
            }
        }

        if (string.IsNullOrEmpty(udiDi))
        {
            errors.Add("GS1 barcode missing required AI (01) GTIN / Device Identifier.");
        }
        else if (udiDi.Length == 14 && !ValidateGtinMod10(udiDi))
        {
            errors.Add("GTIN-14 Modulo 10 check digit verification failed.");
        }

        return new ParsedUdiResponse(
            RawBarcode: barcode,
            UdiCarrierFormat: carrierFormat,
            UdiDi: udiDi,
            LotNumber: lotNumber,
            SerialNumber: serialNumber,
            ExpirationDate: expirationDate,
            ManufacturingDate: manufacturingDate,
            SoftwareVersion: softwareVersion,
            IsValid: errors.Count == 0,
            ValidationErrors: errors);
    }

    private static ParsedUdiResponse ParseHibcc(string barcode)
    {
        var errors = new List<string>();
        string clean = barcode;

        if (clean.StartsWith("]d2", StringComparison.Ordinal) || clean.StartsWith("]C0", StringComparison.Ordinal) || clean.StartsWith("]C1", StringComparison.Ordinal))
        {
            clean = clean[3..];
        }

        string carrierFormat = barcode.Contains("DataMatrix", StringComparison.Ordinal) || barcode.StartsWith("]d2", StringComparison.Ordinal) || barcode.StartsWith("]C0", StringComparison.Ordinal)
            ? "HIBCC_DATAMATRIX"
            : "HIBCC_128";

        string primary = clean;
        string secondary = string.Empty;

        int slashPos = clean.IndexOf('/');
        if (slashPos != -1)
        {
            primary = clean[..slashPos];
            secondary = clean[(slashPos + 1)..];
        }
        else
        {
            int secPos = clean.IndexOf("$$", 1, StringComparison.Ordinal);
            if (secPos == -1)
            {
                secPos = clean.IndexOf("+$", 1, StringComparison.Ordinal);
            }

            if (secPos != -1)
            {
                primary = clean[..secPos];
                secondary = clean[secPos..];
            }
        }

        string udiDi = primary;
        if (primary.StartsWith("+", StringComparison.Ordinal) && primary.Length >= 5)
        {
            udiDi = primary[1..];
            if (!IsHibccMod43Valid(primary))
            {
                errors.Add("HIBCC Modulo 43 check character verification failed.");
            }
        }
        else
        {
            errors.Add("Invalid HIBCC primary barcode structure.");
        }

        string? lotNumber = null;
        string? serialNumber = null;
        string? expirationDate = null;

        if (!string.IsNullOrEmpty(secondary))
        {
            bool hasMod43 = IsHibccMod43Valid(secondary) || IsHibccMod43Valid("+" + secondary);

            if (secondary.StartsWith("$$7", StringComparison.Ordinal) || secondary.StartsWith("$7", StringComparison.Ordinal))
            {
                int start = secondary.StartsWith("$$7", StringComparison.Ordinal) ? 3 : 2;
                string rem = secondary[start..];
                serialNumber = hasMod43 && rem.Length > 1 ? rem[..^1] : rem;
            }
            else if (secondary.StartsWith("$$3", StringComparison.Ordinal) || secondary.StartsWith("$3", StringComparison.Ordinal))
            {
                int dateStart = secondary.StartsWith("$$3", StringComparison.Ordinal) ? 3 : 2;
                if (secondary.Length >= dateStart + 6)
                {
                    expirationDate = FormatGs1Date(secondary.Substring(dateStart, 6));
                    string remainder = secondary[(dateStart + 6)..];
                    if (!string.IsNullOrEmpty(remainder))
                    {
                        if (remainder.StartsWith("/S", StringComparison.OrdinalIgnoreCase) || remainder.StartsWith("16S", StringComparison.OrdinalIgnoreCase))
                        {
                            int sIndex = remainder.IndexOf('S') + 1;
                            string rem = remainder[sIndex..];
                            serialNumber = hasMod43 && rem.Length > 1 ? rem[..^1] : rem;
                        }
                        else
                        {
                            lotNumber = hasMod43 && remainder.Length > 1 ? remainder[..^1] : remainder;
                        }
                    }
                }
            }
            else if (secondary.StartsWith("+$", StringComparison.Ordinal) || secondary.StartsWith("$", StringComparison.Ordinal))
            {
                int start = secondary.StartsWith("+$", StringComparison.Ordinal) ? 2 : 1;
                string remainder = secondary[start..];
                lotNumber = hasMod43 && remainder.Length > 1 ? remainder[..^1] : remainder;
            }
            else
            {
                lotNumber = hasMod43 && secondary.Length > 1 ? secondary[..^1] : secondary;
            }
        }

        return new ParsedUdiResponse(
            RawBarcode: barcode,
            UdiCarrierFormat: carrierFormat,
            UdiDi: udiDi,
            LotNumber: lotNumber,
            SerialNumber: serialNumber,
            ExpirationDate: expirationDate,
            ManufacturingDate: null,
            SoftwareVersion: null,
            IsValid: errors.Count == 0,
            ValidationErrors: errors);
    }

    private static string? FormatGs1Date(string yymmdd)
    {
        if (yymmdd.Length != 6 || !int.TryParse(yymmdd, out _))
        {
            return yymmdd;
        }

        int yy = int.Parse(yymmdd[..2], CultureInfo.InvariantCulture);
        int mm = int.Parse(yymmdd.Substring(2, 2), CultureInfo.InvariantCulture);
        int dd = int.Parse(yymmdd.Substring(4, 2), CultureInfo.InvariantCulture);

        int year = 2000 + yy;
        if (mm < 1 || mm > 12)
        {
            return yymmdd;
        }

        if (dd == 0)
        {
            dd = DateTime.DaysInMonth(year, mm);
        }

        return new DateTime(year, mm, dd, 23, 59, 59, DateTimeKind.Utc).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
    }
}
