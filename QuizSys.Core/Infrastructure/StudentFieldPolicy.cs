using System.Text.RegularExpressions;

namespace QuizSys.Core.Infrastructure;

using QuizSys.Core.Models;

public sealed record StudentFieldDefinition(
    string Key,
    int MaxLength,
    string InputMode,
    string Autocomplete);

public enum StudentFieldValueError
{
    None,
    TooLong,
    InvalidCharacter
}

public static partial class StudentFieldPolicy
{
    private static readonly StudentFieldDefinition[] Definitions =
    [
        new(StudentFieldKeys.Name, 40, "text", "name"),
        new(StudentFieldKeys.StudentId, 30, "text", "off"),
        new(StudentFieldKeys.SeatNo, 10, "numeric", "off"),
        new(StudentFieldKeys.Department, 40, "text", "off"),
        new(StudentFieldKeys.ClassName, 30, "text", "off")
    ];

    public static IReadOnlyList<StudentFieldDefinition> All => Definitions;

    public static StudentFieldDefinition Get(string key) =>
        Definitions.FirstOrDefault(definition => string.Equals(definition.Key, key, StringComparison.Ordinal))
        ?? Definitions[0];

    public static bool IsKnownKey(string? key) =>
        key is not null && Definitions.Any(definition => string.Equals(definition.Key, key, StringComparison.Ordinal));

    /// <summary>
    /// Trims a submitted value and checks length and control characters. Comparison-friendly
    /// normalization is deliberately kept separate so displayed and stored values stay intact.
    /// </summary>
    public static StudentFieldValueError ValidateRawValue(string key, string? value)
    {
        var text = (value ?? string.Empty).Trim();
        if (text.Length > Get(key).MaxLength)
        {
            return StudentFieldValueError.TooLong;
        }

        foreach (var ch in text)
        {
            if (char.IsControl(ch) || ch is '\u2028' or '\u2029')
            {
                return StudentFieldValueError.InvalidCharacter;
            }
        }

        return StudentFieldValueError.None;
    }

    /// <summary>
    /// Shared normalization for file-name validation and roster matching. Student IDs keep leading
    /// zeros; purely numeric seat numbers drop them so 02 and 2 refer to the same seat.
    /// </summary>
    public static string NormalizeForMatch(string key, string? value)
    {
        var text = (value ?? string.Empty).Normalize(System.Text.NormalizationForm.FormKC);
        text = WhitespacePattern().Replace(text.Trim(), " ").ToLowerInvariant();

        if (string.Equals(key, StudentFieldKeys.SeatNo, StringComparison.Ordinal)
            && text.Length > 0
            && text.All(char.IsAsciiDigit))
        {
            text = text.TrimStart('0');
            if (text.Length == 0)
            {
                text = "0";
            }
        }

        return text;
    }

    public static string NormalizeText(string? value)
    {
        var text = (value ?? string.Empty).Normalize(System.Text.NormalizationForm.FormKC);
        return WhitespacePattern().Replace(text.Trim(), " ").ToLowerInvariant();
    }

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex WhitespacePattern();
}
