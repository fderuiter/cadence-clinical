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
    private static string ParseExpenseDate(string text)
    {
        var iso = IsoDateRegex.Match(text);
        if (iso.Success)
        {
            return $"{iso.Groups[1].Value}-{iso.Groups[2].Value}-{iso.Groups[3].Value}";
        }

        var us = UsDateRegex.Match(text);
        if (us.Success
            && int.TryParse(us.Groups[1].Value, out int m)
            && int.TryParse(us.Groups[2].Value, out int d)
            && int.TryParse(us.Groups[3].Value, out int y))
        {
            return $"{y:D4}-{m:D2}-{d:D2}";
        }

        var named = NamedMonthDateRegex.Match(text);
        if (named.Success && DateTime.TryParse($"{named.Groups[1].Value} {named.Groups[2].Value}, {named.Groups[3].Value}", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime dt))
        {
            return dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        return string.Empty;
    }

    private static decimal ParseGrossAmount(string text)
    {
        var labeledMatches = LabeledTotalRegex.Matches(text);
        if (labeledMatches.Count > 0)
        {
            string val = labeledMatches[^1].Groups[1].Value;
            if (decimal.TryParse(val, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal parsedLabeled) && parsedLabeled > 0m)
            {
                return parsedLabeled;
            }
        }

        var currencyMatches = CurrencyAmountRegex.Matches(text);
        if (currencyMatches.Count > 0)
        {
            string val = currencyMatches[^1].Groups[1].Value;
            if (decimal.TryParse(val, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal parsedCurrency) && parsedCurrency > 0m)
            {
                return parsedCurrency;
            }
        }

        var standaloneMatches = StandaloneAmountRegex.Matches(text);
        if (standaloneMatches.Count > 0)
        {
            string val = standaloneMatches[^1].Groups[1].Value;
            if (decimal.TryParse(val, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal parsedStandalone) && parsedStandalone > 0m)
            {
                return parsedStandalone;
            }
        }

        return 0m;
    }

    private static string ParseMerchantName(string text)
    {
        var explicitMatch = ExplicitMerchantRegex.Match(text);
        if (explicitMatch.Success)
        {
            string candidate = explicitMatch.Groups[1].Value.Trim();
            if (candidate.Length is >= 2 and <= 60)
            {
                return candidate;
            }
        }

        foreach (string rawLine in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string line = rawLine.Trim().Trim('-', '=', '*', '#').Trim();
            if (line.Length is < 2 or > 60)
            {
                continue;
            }

            if (IgnoredHeaderPhrases.Any(h => line.Equals(h, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            if (line.StartsWith("DATE", StringComparison.OrdinalIgnoreCase)
                || line.StartsWith("TOTAL", StringComparison.OrdinalIgnoreCase)
                || line.StartsWith("SUBTOTAL", StringComparison.OrdinalIgnoreCase)
                || line.StartsWith("AMOUNT", StringComparison.OrdinalIgnoreCase)
                || line.StartsWith("FARE", StringComparison.OrdinalIgnoreCase)
                || line.StartsWith("CARD", StringComparison.OrdinalIgnoreCase)
                || line.StartsWith("CATEGORY", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (IsoDateRegex.IsMatch(line) && line.Length <= 12)
            {
                continue;
            }

            if (Regex.IsMatch(line, @"^\$?\d+\.\d{2}$"))
            {
                continue;
            }

            int letters = line.Count(char.IsLetter);
            if (letters >= 2)
            {
                return line;
            }
        }

        return string.Empty;
    }

    private static string InferCategory(string text, string merchantName, string? categoryHint)
    {
        string combined = $"{merchantName}\n{text}".ToLowerInvariant();

        if (ContainsAny(combined, ["mileage", "odometer", "irs mileage"]))
        {
            return "MILEAGE";
        }

        if (ContainsAny(combined, ["shell", "chevron", "exxon", "mobil", "texaco", "sunoco", "valero", "citgo", "arco", "fuel", "gasoline", "unleaded", "diesel", "gallons", "pump", "petrol", "gas station"]))
        {
            return "FUEL";
        }

        if (ContainsAny(combined, ["parking", "garage", "valet", "parkwhiz", "spothero", "impark", "meter"]))
        {
            return "PARKING";
        }

        if (ContainsAny(combined, ["cafe", "coffee", "bistro", "restaurant", "diner", "grill", "bakery", "kitchen", "lunch", "dinner", "breakfast", "meal", "burger", "pizza", "deli", "starbucks", "panera", "catering"]))
        {
            return "MEAL";
        }

        if (ContainsAny(combined, ["hotel", "inn", "suites", "marriott", "hilton", "hyatt", "lodging", "motel", "room charge", "nightly"]))
        {
            return "LODGING";
        }

        if (ContainsAny(combined, ["transit", "metro", "subway", "rail", "train", "amtrak", "bus", "fare", "uber", "lyft", "taxi", "cab", "shuttle", "toll", "turnpike"]))
        {
            return "TRANSIT";
        }

        if (!string.IsNullOrWhiteSpace(categoryHint))
        {
            return categoryHint.Trim().ToUpperInvariant();
        }

        return "OTHER";
    }

    private static bool ContainsAny(string haystack, string[] needles) =>
        needles.Any(needle => haystack.Contains(needle, StringComparison.Ordinal));
}
