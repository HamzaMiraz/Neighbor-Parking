using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace NeighborParking.Api.Common;

/// <summary>Collects field-level validation failures and throws one 422 problem response.</summary>
public sealed class FieldValidator
{
    private readonly Dictionary<string, List<string>> _errors = new(StringComparer.Ordinal);

    public bool IsValid => _errors.Count == 0;

    public FieldValidator Check(bool condition, string field, string message)
    {
        if (!condition)
        {
            if (!_errors.TryGetValue(field, out var list))
            {
                list = [];
                _errors[field] = list;
            }
            list.Add(message);
        }
        return this;
    }

    public FieldValidator Length(string? value, string field, string label, int min, int max)
    {
        var length = value?.Length ?? 0;
        if (min > 0 && length == 0) return Check(false, field, $"{label} is required.");
        return Check(length >= min && length <= max, field,
            min == max ? $"{label} must be {min} characters." : $"{label} must be between {min} and {max} characters.");
    }

    public void ThrowIfInvalid()
    {
        if (!IsValid)
        {
            throw AppException.Validation(_errors.ToDictionary(x => x.Key, x => x.Value.ToArray(), StringComparer.Ordinal));
        }
    }
}

/// <summary>Input normalization shared by every endpoint, so stored values are consistent.</summary>
public static partial class Normalize
{
    /// <summary>Trims and collapses internal whitespace. Returns null for blank input.</summary>
    public static string? Text(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        return WhitespaceRegex().Replace(value.Trim(), " ");
    }

    /// <summary>Like <see cref="Text"/> but keeps line breaks (for descriptions).</summary>
    public static string? MultilineText(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var lines = value.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n')
            .Select(l => WhitespaceRegex().Replace(l.Trim(), " "));
        return MultipleBlankLinesRegex().Replace(string.Join('\n', lines).Trim(), "\n\n");
    }

    public static string Email(string? value) => (value ?? "").Trim().ToLowerInvariant();

    public static bool IsValidEmail(string email) =>
        email.Length is >= 3 and <= 254 && EmailRegex().IsMatch(email);

    /// <summary>
    /// Keeps an optional leading '+' and digits. Spaces, dashes, dots and parentheses are accepted on input.
    /// No single country's format is assumed; 6–15 digits covers E.164 and local numbers.
    /// </summary>
    public static string Phone(string? value)
    {
        var raw = (value ?? "").Trim();
        if (raw.Length == 0) return "";
        var sb = new StringBuilder(raw.Length);
        for (var i = 0; i < raw.Length; i++)
        {
            var c = raw[i];
            if (char.IsAsciiDigit(c)) sb.Append(c);
            else if (c == '+' && sb.Length == 0) sb.Append(c);
            else if (c is ' ' or '-' or '.' or '(' or ')') continue;
            else return "\u0000invalid"; // any other character makes the phone invalid
        }
        return sb.ToString();
    }

    public static bool IsValidPhone(string phone)
    {
        if (phone.Contains('\u0000', StringComparison.Ordinal)) return false;
        var digits = phone.TrimStart('+');
        return digits.Length is >= 6 and <= 15 && digits.All(char.IsAsciiDigit);
    }

    /// <summary>Upper-cases and collapses whitespace. Letters in any script, digits, spaces and dashes are allowed.</summary>
    public static string Plate(string? value) =>
        (Text(value) ?? "").ToUpper(CultureInfo.InvariantCulture);

    public static bool IsValidPlate(string plate) =>
        plate.Length is >= 2 and <= 20 && plate.All(c => char.IsLetterOrDigit(c) || IsCombiningMark(c) || c is ' ' or '-' or '·' or '.');

    // Scripts such as Bengali write vowel signs and the virama as combining marks (e.g. "ঢাকা"), not letters.
    private static bool IsCombiningMark(char c) => char.GetUnicodeCategory(c) is
        UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark;

    /// <summary>Case-insensitive key used for uniqueness of parking-slot names.</summary>
    public static string SlotKey(string name) => name.Trim().ToUpperInvariant();

    /// <summary>Normalizes a community code typed by a user: strips spaces/dashes and upper-cases.</summary>
    public static string CommunityCode(string? value) =>
        new string((value ?? "").Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();

    [GeneratedRegex(@"\n{3,}")]
    private static partial Regex MultipleBlankLinesRegex();

    [GeneratedRegex(@"^[^\s@]+@[^\s@]+\.[^\s@]{2,}$")]
    private static partial Regex EmailRegex();
}
