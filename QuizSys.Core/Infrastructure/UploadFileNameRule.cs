using System.Text;

namespace QuizSys.Core.Infrastructure;

using QuizSys.Core.Models;

public enum FileNameRuleError
{
    None,
    Empty,
    TooLong,
    InvalidCharacter,
    UnknownToken,
    NoFieldToken,
    FieldDisabled,
    FieldNotRequired,
    TooManyWildcards,
    AdjacentWildcards
}

public enum RuleSegmentKind
{
    Literal,
    Field,
    Wildcard
}

public sealed record RuleSegment(RuleSegmentKind Kind, string Text = "", string FieldKey = "");

/// <summary>
/// Compiles a small, teacher-friendly naming rule such as {className}_{name}. Tokens are
/// substituted with the values entered by the student; only a literal * wildcard is supported.
/// No regular expressions are built from user input.
/// </summary>
public sealed class UploadFileNameRule
{
    public const int MaxTemplateLength = 80;
    public const int MaxWildcards = 2;
    private const char WildcardMarker = '\0';

    private readonly IReadOnlyList<RuleSegment> _segments;

    private UploadFileNameRule(string template, IReadOnlyList<RuleSegment> segments)
    {
        Template = template;
        _segments = segments;
    }

    public string Template { get; }

    public bool HasWildcard => _segments.Any(segment => segment.Kind == RuleSegmentKind.Wildcard);

    public IReadOnlyList<RuleSegment> Segments => _segments;

    public static FileNameRuleError Validate(string? template, ExamSetup setup) =>
        Validate(template, setup.Fields);

    public static FileNameRuleError Validate(string? template, IEnumerable<StudentFieldSetting> fields)
    {
        var trimmed = (template ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            return FileNameRuleError.Empty;
        }

        if (trimmed.Length > MaxTemplateLength)
        {
            return FileNameRuleError.TooLong;
        }

        var fieldSettings = fields
            .Where(field => field is not null)
            .GroupBy(field => field.Key, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);

        var segmentKinds = new List<RuleSegmentKind>();
        var fieldTokenSeen = false;
        var wildcardCount = 0;
        var index = 0;

        while (index < trimmed.Length)
        {
            var ch = trimmed[index];
            if (ch == '{')
            {
                var close = trimmed.IndexOf('}', index + 1);
                if (close < 0)
                {
                    return FileNameRuleError.UnknownToken;
                }

                var token = trimmed[(index + 1)..close];
                if (!StudentFieldKeys.Ordered.Contains(token, StringComparer.Ordinal))
                {
                    return FileNameRuleError.UnknownToken;
                }

                if (!fieldSettings.TryGetValue(token, out var setting) || !setting.Enabled)
                {
                    return FileNameRuleError.FieldDisabled;
                }

                if (!setting.Required)
                {
                    return FileNameRuleError.FieldNotRequired;
                }

                fieldTokenSeen = true;
                segmentKinds.Add(RuleSegmentKind.Field);
                index = close + 1;
                continue;
            }

            if (ch == '}')
            {
                return FileNameRuleError.UnknownToken;
            }

            if (ch == '*')
            {
                if (segmentKinds.Count > 0 && segmentKinds[^1] == RuleSegmentKind.Wildcard)
                {
                    return FileNameRuleError.AdjacentWildcards;
                }

                wildcardCount++;
                if (wildcardCount > MaxWildcards)
                {
                    return FileNameRuleError.TooManyWildcards;
                }

                segmentKinds.Add(RuleSegmentKind.Wildcard);
                index++;
                continue;
            }

            if (char.IsControl(ch) || ch is '<' or '>' or ':' or '"' or '/' or '\\' or '|' or '?')
            {
                return FileNameRuleError.InvalidCharacter;
            }

            segmentKinds.Add(RuleSegmentKind.Literal);
            index++;
        }

        return fieldTokenSeen ? FileNameRuleError.None : FileNameRuleError.NoFieldToken;
    }

    public static bool TryCreate(
        string? template,
        ExamSetup setup,
        out UploadFileNameRule? rule,
        out FileNameRuleError error)
    {
        error = Validate(template, setup);
        if (error != FileNameRuleError.None)
        {
            rule = null;
            return false;
        }

        rule = new UploadFileNameRule((template ?? string.Empty).Trim(), ParseSegments((template ?? string.Empty).Trim()));
        return true;
    }

    public static bool TryCreate(
        string? template,
        IEnumerable<StudentFieldSetting> fields,
        out UploadFileNameRule? rule,
        out FileNameRuleError error)
    {
        var setup = new ExamSetup { Fields = fields.ToList() };
        return TryCreate(template, setup, out rule, out error);
    }

    public string Describe(string language) => PortalStrings.DescribeRuleTemplate(Template, language);

    public bool IsMatch(string? fileNameWithoutExtension, IReadOnlyDictionary<string, string> fields)
    {
        var normalizedText = StudentFieldPolicy.NormalizeText(fileNameWithoutExtension);
        var builder = new StringBuilder();
        foreach (var segment in _segments)
        {
            switch (segment.Kind)
            {
                case RuleSegmentKind.Literal:
                    builder.Append(segment.Text);
                    break;
                case RuleSegmentKind.Field:
                    if (!fields.TryGetValue(segment.FieldKey, out var value) || string.IsNullOrWhiteSpace(value))
                    {
                        return false;
                    }

                    builder.Append(StudentFieldPolicy.NormalizeText(value));
                    break;
                case RuleSegmentKind.Wildcard:
                    builder.Append(WildcardMarker);
                    break;
            }
        }

        // Normalize the expanded pattern as a whole so spaces between tokens collapse consistently.
        var pattern = StudentFieldPolicy.NormalizeText(builder.ToString());
        if (pattern.IndexOf(WildcardMarker) < 0)
        {
            return string.Equals(pattern, normalizedText, StringComparison.Ordinal);
        }

        var parts = pattern.Split(WildcardMarker);
        return MatchesWildcardParts(parts, normalizedText);
    }

    public string BuildExample(IReadOnlyDictionary<string, string> fields, string? extension)
    {
        var builder = new StringBuilder();
        foreach (var segment in _segments)
        {
            switch (segment.Kind)
            {
                case RuleSegmentKind.Literal:
                    builder.Append(segment.Text);
                    break;
                case RuleSegmentKind.Field:
                    if (fields.TryGetValue(segment.FieldKey, out var value))
                    {
                        builder.Append(value.Trim());
                    }

                    break;
            }
        }

        var safeExtension = SanitizeExtension(extension);
        var room = Math.Max(1, 140 - safeExtension.Length);
        var stem = SanitizeExampleStem(builder.ToString(), room);
        return stem + safeExtension;
    }

    private static bool MatchesWildcardParts(IReadOnlyList<string> parts, string text)
    {
        if (parts.Count == 1)
        {
            return string.Equals(parts[0], text, StringComparison.Ordinal);
        }

        var first = parts[0];
        var last = parts[^1];
        if (!text.StartsWith(first, StringComparison.Ordinal))
        {
            return false;
        }

        if (!text.EndsWith(last, StringComparison.Ordinal))
        {
            return false;
        }

        var position = first.Length;
        var limit = text.Length - last.Length;
        if (position > limit)
        {
            return false;
        }

        for (var index = 1; index < parts.Count - 1; index++)
        {
            var part = parts[index];
            if (part.Length == 0)
            {
                continue;
            }

            var available = limit - position;
            if (available < part.Length)
            {
                return false;
            }

            var found = text.IndexOf(part, position, available, StringComparison.Ordinal);
            if (found < 0)
            {
                return false;
            }

            position = found + part.Length;
            if (position > limit)
            {
                return false;
            }
        }

        return position <= limit;
    }

    private static IReadOnlyList<RuleSegment> ParseSegments(string template)
    {
        var segments = new List<RuleSegment>();
        var literal = new StringBuilder();

        void FlushLiteral()
        {
            if (literal.Length > 0)
            {
                segments.Add(new RuleSegment(RuleSegmentKind.Literal, literal.ToString()));
                literal.Clear();
            }
        }

        var index = 0;
        while (index < template.Length)
        {
            var ch = template[index];
            if (ch == '{')
            {
                var close = template.IndexOf('}', index + 1);
                FlushLiteral();
                segments.Add(new RuleSegment(RuleSegmentKind.Field, FieldKey: template[(index + 1)..close]));
                index = close + 1;
            }
            else if (ch == '*')
            {
                FlushLiteral();
                segments.Add(new RuleSegment(RuleSegmentKind.Wildcard));
                index++;
            }
            else
            {
                literal.Append(ch);
                index++;
            }
        }

        FlushLiteral();
        return segments;
    }

    private static string SanitizeExtension(string? extension)
    {
        if (string.IsNullOrWhiteSpace(extension))
        {
            return string.Empty;
        }

        var value = extension.Trim();
        if (!value.StartsWith('.'))
        {
            value = "." + value;
        }

        var builder = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            builder.Append(char.IsControl(ch) || ch is '<' or '>' or ':' or '"' or '/' or '\\' or '|' or '?' or '*' ? '_' : ch);
        }

        return FileNamePolicy.TruncateFileName("x" + builder, 16)[1..];
    }

    private static string SanitizeExampleStem(string value, int maxLength)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var ch in value.Trim())
        {
            builder.Append(char.IsControl(ch) || ch is '<' or '>' or ':' or '"' or '/' or '\\' or '|' or '?' or '*' ? '_' : ch);
        }

        var stem = builder.ToString().Trim().TrimEnd('.', ' ');
        if (stem.Length == 0)
        {
            stem = "file";
        }

        return stem.Length <= maxLength ? stem : stem[..Math.Max(1, maxLength)].TrimEnd('.', ' ');
    }
}
