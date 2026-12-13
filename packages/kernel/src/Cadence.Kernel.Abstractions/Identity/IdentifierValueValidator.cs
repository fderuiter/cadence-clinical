using System;
using System.Text.RegularExpressions;

namespace Cadence.Kernel.Identity;

/// <summary>Check-digit verification algorithm configured on an identifier type policy (<c>WORK-FEAT-740</c>).</summary>
public enum CheckDigitAlgorithm
{
    /// <summary>No check-digit validation beyond optional regular expression matching.</summary>
    None = 0,

    /// <summary>Standard Luhn (mod 10, doubling alternating digits from right) check digit.</summary>
    Luhn = 1,

    /// <summary>Weighted Mod-10 (3-1 alternating weights from right, ISO/GS1 style) check digit.</summary>
    Mod10 = 2,

    /// <summary>Verhoeff dihedral group D5 check digit.</summary>
    Verhoeff = 3,
}

/// <summary>Uniqueness enforcement scope for active values of an identifier type (<c>WORK-FEAT-741</c>).</summary>
public enum IdentifierUniquenessScope
{
    /// <summary>Active values must be unique across all locations in the tenant.</summary>
    Global = 0,

    /// <summary>Active values must be unique within the same location, but may be reused across distinct locations.</summary>
    Location = 1,

    /// <summary>Active values are not required to be unique and may be shared across patients.</summary>
    None = 2,
}

/// <summary>
/// Pure validation specification for a tenant-configured identifier type (<c>WORK-FEAT-740</c>).
/// </summary>
public sealed record IdentifierTypeValidationSpec(
    string Code,
    string? RegexPattern,
    CheckDigitAlgorithm CheckDigitAlgorithm,
    int MaxLength = 128);

/// <summary>Result of validating a raw identifier value against an <see cref="IdentifierTypeValidationSpec"/>.</summary>
public sealed record IdentifierValidationResult(
    bool IsValid,
    string? NormalizedValue,
    string? FailureReason)
{
    /// <summary>Creates a successful validation result with the normalized value.</summary>
    public static IdentifierValidationResult Valid(string normalizedValue) => new(true, normalizedValue, null);

    /// <summary>Creates a failed validation result with a non-PII reason.</summary>
    public static IdentifierValidationResult Invalid(string reason) => new(false, null, reason);
}

/// <summary>
/// Pure, deterministic validator for patient identifier values (<c>WORK-FEAT-740</c>).
/// Rejects null/whitespace-only values, enforces ReDoS-safe bounded regex timeouts, and verifies
/// Luhn, Mod10, and Verhoeff check digits without logging or echoing raw identifier values.
/// </summary>
public static class IdentifierValueValidator
{
    /// <summary>Bounded regular expression match timeout to prevent catastrophic backtracking (ReDoS).</summary>
    public static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(200);

    private static readonly int[,] VerhoeffD =
    {
        { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9 },
        { 1, 2, 3, 4, 0, 6, 7, 8, 9, 5 },
        { 2, 3, 4, 0, 1, 7, 8, 9, 5, 6 },
        { 3, 4, 0, 1, 2, 8, 9, 5, 6, 7 },
        { 4, 0, 1, 2, 3, 9, 5, 6, 7, 8 },
        { 5, 9, 8, 7, 6, 0, 4, 3, 2, 1 },
        { 6, 5, 9, 8, 7, 1, 0, 4, 3, 2 },
        { 7, 6, 5, 9, 8, 2, 1, 0, 4, 3 },
        { 8, 7, 6, 5, 9, 3, 2, 1, 0, 4 },
        { 9, 8, 7, 6, 5, 4, 3, 2, 1, 0 },
    };

    private static readonly int[,] VerhoeffP =
    {
        { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9 },
        { 1, 5, 7, 6, 2, 8, 3, 0, 9, 4 },
        { 5, 8, 0, 3, 7, 9, 6, 1, 4, 2 },
        { 8, 9, 1, 6, 0, 4, 3, 5, 2, 7 },
        { 9, 4, 5, 3, 1, 2, 6, 8, 7, 0 },
        { 4, 2, 8, 6, 5, 7, 3, 9, 0, 1 },
        { 2, 7, 9, 3, 8, 0, 6, 4, 1, 5 },
        { 7, 0, 4, 6, 9, 1, 3, 2, 5, 8 },
    };

    /// <summary>Normalizes a non-blank identifier value for blind indexing and comparison.</summary>
    public static string Normalize(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        return value.Trim().ToUpperInvariant();
    }

    /// <summary>Validates that an optional regular expression pattern is syntactically valid.</summary>
    public static bool IsValidRegexPattern(string? pattern)
    {
        if (string.IsNullOrWhiteSpace(pattern))
        {
            return true;
        }

        try
        {
            _ = new Regex(pattern, RegexOptions.CultureInvariant, RegexTimeout);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    /// <summary>Validates <paramref name="rawValue"/> against <paramref name="spec"/>.</summary>
    public static IdentifierValidationResult Validate(string? rawValue, IdentifierTypeValidationSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        if (string.IsNullOrWhiteSpace(rawValue))
        {
            return IdentifierValidationResult.Invalid("Identifier value must not be empty or whitespace.");
        }

        var trimmed = rawValue.Trim();
        if (trimmed.Length > spec.MaxLength)
        {
            return IdentifierValidationResult.Invalid($"Identifier value exceeds maximum length of {spec.MaxLength} characters.");
        }

        if (!string.IsNullOrWhiteSpace(spec.RegexPattern))
        {
            try
            {
                if (!Regex.IsMatch(trimmed, spec.RegexPattern, RegexOptions.CultureInvariant, RegexTimeout))
                {
                    return IdentifierValidationResult.Invalid($"Identifier value does not match the configured format for '{spec.Code}'.");
                }
            }
            catch (RegexMatchTimeoutException)
            {
                return IdentifierValidationResult.Invalid($"Identifier format validation timed out for '{spec.Code}'.");
            }
            catch (ArgumentException)
            {
                return IdentifierValidationResult.Invalid($"Configured format pattern for '{spec.Code}' is invalid.");
            }
        }

        if (spec.CheckDigitAlgorithm != CheckDigitAlgorithm.None && !VerifyCheckDigit(trimmed, spec.CheckDigitAlgorithm))
        {
            return IdentifierValidationResult.Invalid(
                $"Identifier value failed {spec.CheckDigitAlgorithm} check-digit validation for '{spec.Code}'.");
        }

        return IdentifierValidationResult.Valid(trimmed.ToUpperInvariant());
    }

    /// <summary>Verifies the check digit of <paramref name="value"/> using <paramref name="algorithm"/>.</summary>
    public static bool VerifyCheckDigit(string value, CheckDigitAlgorithm algorithm)
    {
        var digits = ExtractDigits(value);
        if (digits.Length < 2)
        {
            return false;
        }

        return algorithm switch
        {
            CheckDigitAlgorithm.None => true,
            CheckDigitAlgorithm.Luhn => VerifyLuhn(digits),
            CheckDigitAlgorithm.Mod10 => VerifyMod10(digits),
            CheckDigitAlgorithm.Verhoeff => VerifyVerhoeff(digits),
            _ => false,
        };
    }

    private static string ExtractDigits(string value)
    {
        Span<char> buffer = value.Length <= 256 ? stackalloc char[value.Length] : new char[value.Length];
        var count = 0;
        foreach (var ch in value)
        {
            if (ch is >= '0' and <= '9')
            {
                buffer[count++] = ch;
            }
        }

        return new string(buffer[..count]);
    }

    private static bool VerifyLuhn(string digits)
    {
        var sum = 0;
        var doubleNext = false;
        for (var i = digits.Length - 1; i >= 0; i--)
        {
            var digit = digits[i] - '0';
            if (doubleNext)
            {
                digit *= 2;
                if (digit > 9)
                {
                    digit -= 9;
                }
            }

            sum += digit;
            doubleNext = !doubleNext;
        }

        return sum % 10 == 0;
    }

    private static bool VerifyMod10(string digits)
    {
        var sum = 0;
        for (var i = digits.Length - 1; i >= 0; i--)
        {
            var digit = digits[i] - '0';
            var posFromRight = digits.Length - 1 - i;
            var weight = posFromRight > 0 && posFromRight % 2 == 1 ? 3 : 1;
            sum += digit * weight;
        }

        return sum % 10 == 0;
    }

    private static bool VerifyVerhoeff(string digits)
    {
        var checksum = 0;
        for (var i = 0; i < digits.Length; i++)
        {
            var digit = digits[digits.Length - 1 - i] - '0';
            checksum = VerhoeffD[checksum, VerhoeffP[i % 8, digit]];
        }

        return checksum == 0;
    }
}
