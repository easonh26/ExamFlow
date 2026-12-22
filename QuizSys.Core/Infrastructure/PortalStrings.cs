using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace QuizSys.Core.Infrastructure;

using QuizSys.Core.Models;

public static partial class PortalStrings
{
    private static readonly ConcurrentDictionary<string, IReadOnlyDictionary<string, string>> Catalogs =
        new(StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<string> Languages => PortalLanguages.Supported;

    public static string NormalizeLanguage(string? language) => PortalLanguages.Normalize(language);

    public static string OtherLanguage(string language) =>
        NormalizeLanguage(language) == PortalLanguages.En ? PortalLanguages.ZhHant : PortalLanguages.En;

    public static string DateLocale(string language) =>
        NormalizeLanguage(language) == PortalLanguages.En ? "en-US" : "zh-TW";

    public static IReadOnlyDictionary<string, string> Catalog(string language)
    {
        var normalized = NormalizeLanguage(language);
        return Catalogs.GetOrAdd(normalized, static code =>
        {
            var json = EmbeddedWebContent.GetText($"Localization/{code}.json");
            var dictionary = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(json)
                ?? new Dictionary<string, string>();
            return new Dictionary<string, string>(dictionary, StringComparer.Ordinal);
        });
    }

    public static bool HasKey(string language, string key) =>
        Catalog(language).ContainsKey(key);

    public static string Get(string language, string key)
    {
        var normalized = NormalizeLanguage(language);
        if (Catalog(normalized).TryGetValue(key, out var value))
        {
            return value;
        }

        if (Catalog(PortalLanguages.ZhHant).TryGetValue(key, out var fallback))
        {
            return fallback;
        }

        return key;
    }

    public static string Format(
        string language,
        string key,
        params (string Name, string Value)[] arguments)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, value) in arguments)
        {
            map[name] = value;
        }

        return FormatTemplate(Get(language, key), map);
    }

    public static string Format(
        string language,
        string key,
        IReadOnlyDictionary<string, string>? arguments) =>
        FormatTemplate(Get(language, key), arguments);

    public static string FormatTemplate(string template, IReadOnlyDictionary<string, string>? arguments)
    {
        if (string.IsNullOrEmpty(template) || arguments is null || arguments.Count == 0)
        {
            return template;
        }

        return PlaceholderPattern().Replace(template, match =>
        {
            var name = match.Groups[1].Value;
            return arguments.TryGetValue(name, out var value) ? value : match.Value;
        });
    }

    public static string FieldLabel(string language, string fieldKey) =>
        Get(language, "field." + fieldKey);

    public static string DescribeRuleTemplate(string? template, string language)
    {
        if (string.IsNullOrEmpty(template))
        {
            return string.Empty;
        }

        return TokenPattern().Replace(template, match =>
        {
            var key = match.Groups[1].Value;
            return StudentFieldKeys.Ordered.Contains(key, StringComparer.Ordinal)
                ? FieldLabel(language, key)
                : match.Value;
        });
    }

    /// <summary>
    /// Formats a domain error key, translating field keys, rule templates and accepted file types
    /// into presentation text for the requested language.
    /// </summary>
    public static string DescribeError(
        string language,
        string errorKey,
        IReadOnlyDictionary<string, string>? arguments)
    {
        var copy = new Dictionary<string, string>(StringComparer.Ordinal);
        if (arguments is not null)
        {
            foreach (var pair in arguments)
            {
                copy[pair.Key] = pair.Value;
            }
        }

        if (copy.TryGetValue("field", out var fieldKey) && StudentFieldKeys.Ordered.Contains(fieldKey, StringComparer.Ordinal))
        {
            copy["field"] = FieldLabel(language, fieldKey);
        }

        if (copy.TryGetValue("pattern", out var pattern))
        {
            copy["pattern"] = DescribeRuleTemplate(pattern, language);
        }

        if (!copy.ContainsKey("types"))
        {
            copy["types"] = Get(language, "upload.acceptedTypes");
        }

        return Format(language, errorKey, copy);
    }

    public static string[] GetKeys(string language) =>
        Catalog(language).Keys.OrderBy(key => key, StringComparer.Ordinal).ToArray();

    [GeneratedRegex(@"\{([A-Za-z0-9_]+)\}", RegexOptions.CultureInvariant)]
    private static partial Regex PlaceholderPattern();

    [GeneratedRegex(@"\{([A-Za-z0-9_]+)\}", RegexOptions.CultureInvariant)]
    private static partial Regex TokenPattern();
}
