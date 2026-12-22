using System.Globalization;
using System.Text;

namespace QuizSys.Core.Infrastructure;

using QuizSys.Core.Models;

public sealed record ThemePreset(
    string Id,
    string NameZh,
    string NameEn,
    string Primary,
    string Background,
    string Surface,
    string SurfaceAlt,
    string Text,
    string Muted,
    string Line,
    string LineStrong);

public sealed class PortalThemePalette
{
    public string PresetId { get; init; } = "ocean";
    public string Primary { get; init; } = "#2563eb";
    public string PrimaryDark { get; init; } = "#1d4ed8";
    public string PrimarySoft { get; init; } = "#eff4ff";
    public string PrimaryStrong { get; init; } = "#1d4ed8";
    public string OnPrimary { get; init; } = "#ffffff";
    public string PrimaryRgb { get; init; } = "37, 99, 235";
    public string Background { get; init; } = "#f5f7fb";
    public string Surface { get; init; } = "#ffffff";
    public string SurfaceAlt { get; init; } = "#f8fafc";
    public string SurfaceRgb { get; init; } = "255, 255, 255";
    public string Text { get; init; } = "#1f2937";
    public string Muted { get; init; } = "#64748b";
    public string Line { get; init; } = "#e2e8f0";
    public string LineStrong { get; init; } = "#cbd5e1";

    public string ToCss()
    {
        var builder = new StringBuilder();
        builder.AppendLine(":root {");
        builder.AppendLine(CultureInfo.InvariantCulture, $"  --primary: {Primary};");
        builder.AppendLine(CultureInfo.InvariantCulture, $"  --primary-dark: {PrimaryDark};");
        builder.AppendLine(CultureInfo.InvariantCulture, $"  --primary-soft: {PrimarySoft};");
        builder.AppendLine(CultureInfo.InvariantCulture, $"  --primary-strong: {PrimaryStrong};");
        builder.AppendLine(CultureInfo.InvariantCulture, $"  --primary-rgb: {PrimaryRgb};");
        builder.AppendLine(CultureInfo.InvariantCulture, $"  --on-primary: {OnPrimary};");
        builder.AppendLine(CultureInfo.InvariantCulture, $"  --bg: {Background};");
        builder.AppendLine(CultureInfo.InvariantCulture, $"  --surface: {Surface};");
        builder.AppendLine(CultureInfo.InvariantCulture, $"  --surface-alt: {SurfaceAlt};");
        builder.AppendLine(CultureInfo.InvariantCulture, $"  --surface-rgb: {SurfaceRgb};");
        builder.AppendLine(CultureInfo.InvariantCulture, $"  --text: {Text};");
        builder.AppendLine(CultureInfo.InvariantCulture, $"  --muted: {Muted};");
        builder.AppendLine(CultureInfo.InvariantCulture, $"  --line: {Line};");
        builder.AppendLine(CultureInfo.InvariantCulture, $"  --line-strong: {LineStrong};");
        builder.AppendLine("}");
        return builder.ToString();
    }
}

public static class PortalTheme
{
    public const string DefaultPresetId = "ocean";
    private static readonly Rgb White = new(255, 255, 255);
    private static readonly Rgb DarkText = new(15, 23, 42);
    private const double MinContrast = 4.5;

    public static readonly ThemePreset[] Presets =
    [
        new("ocean", "海洋藍", "Ocean", "#2563eb", "#f5f7fb", "#ffffff", "#f8fafc", "#1f2937", "#5b6b82", "#e2e8f0", "#cbd5e1"),
        new("forest", "森林綠", "Forest", "#15803d", "#f3f8f3", "#ffffff", "#f7faf7", "#1c2a22", "#5b6f63", "#dce8df", "#c3d5c8"),
        new("sunset", "暖陽橘", "Sunset", "#c2410c", "#fbf6f0", "#ffffff", "#fdf9f5", "#2b211b", "#78665a", "#ecdfd4", "#d9c6b6"),
        new("violet", "紫羅蘭", "Violet", "#6d28d9", "#f6f4fb", "#ffffff", "#faf8fd", "#241f35", "#69637c", "#e4e0ef", "#cdc6df"),
        new("graphite", "石墨", "Graphite", "#334155", "#f4f5f7", "#ffffff", "#f8f9fa", "#1c2530", "#64707f", "#dfe4ea", "#c6ced8")
    ];

    public static ThemePreset? FindPreset(string? id) =>
        Presets.FirstOrDefault(preset => string.Equals(preset.Id, id?.Trim(), StringComparison.OrdinalIgnoreCase));

    public static string PresetDisplayName(ThemePreset preset, string language) =>
        PortalLanguages.Normalize(language) == PortalLanguages.En ? preset.NameEn : preset.NameZh;

    public static bool TryNormalizeHex(string? value, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var text = value.Trim();
        if (!text.StartsWith('#'))
        {
            text = "#" + text;
        }

        if (text.Length != 7)
        {
            return false;
        }

        for (var index = 1; index < text.Length; index++)
        {
            if (!Uri.IsHexDigit(text[index]))
            {
                return false;
            }
        }

        normalized = "#" + text[1..].ToLowerInvariant();
        return true;
    }

    public static bool TryBuild(
        ThemeSettings? settings,
        out PortalThemePalette palette,
        out string error)
    {
        palette = BuildPalette(Presets[0], null);
        error = string.Empty;

        var presetId = string.IsNullOrWhiteSpace(settings?.Preset) ? DefaultPresetId : settings!.Preset.Trim();
        var preset = FindPreset(presetId);
        if (preset is null)
        {
            error = "theme.presetUnknown";
            return false;
        }

        Rgb? custom = null;
        var requested = settings?.PrimaryColor?.Trim() ?? string.Empty;
        if (requested.Length > 0)
        {
            if (!TryNormalizeHex(requested, out var hex))
            {
                error = "theme.colorInvalid";
                return false;
            }

            custom = ParseHex(hex);
        }

        palette = BuildPalette(preset, custom);
        return true;
    }

    public static PortalThemePalette BuildOrDefault(ThemeSettings? settings) =>
        TryBuild(settings, out var palette, out _) ? palette : BuildPalette(Presets[0], null);

    public static double ContrastRatio(string firstHex, string secondHex) =>
        Contrast(ParseHex(firstHex), ParseHex(secondHex));

    private static PortalThemePalette BuildPalette(ThemePreset preset, Rgb? customPrimary)
    {
        var chosen = customPrimary ?? ParseHex(preset.Primary);
        var effective = chosen;
        var whiteContrast = Contrast(effective, White);
        var darkContrast = Contrast(effective, DarkText);

        Rgb onPrimary;
        if (whiteContrast >= MinContrast)
        {
            onPrimary = White;
        }
        else if (darkContrast >= MinContrast)
        {
            onPrimary = DarkText;
        }
        else
        {
            effective = DarkenUntilContrast(effective, White);
            onPrimary = White;
        }

        var surface = ParseHex(preset.Surface);
        var primaryStrong = effective;
        var guard = 0;
        while (Contrast(primaryStrong, surface) < MinContrast && guard++ < 40)
        {
            primaryStrong = Mix(primaryStrong, new Rgb(0, 0, 0), 0.06);
        }

        return new PortalThemePalette
        {
            PresetId = preset.Id,
            Primary = ToHex(effective),
            PrimaryDark = ToHex(Mix(effective, new Rgb(0, 0, 0), 0.14)),
            PrimarySoft = ToHex(Mix(effective, White, 0.08)),
            PrimaryStrong = ToHex(primaryStrong),
            OnPrimary = ToHex(onPrimary),
            PrimaryRgb = $"{effective.R}, {effective.G}, {effective.B}",
            Background = preset.Background.ToLowerInvariant(),
            Surface = preset.Surface.ToLowerInvariant(),
            SurfaceAlt = preset.SurfaceAlt.ToLowerInvariant(),
            SurfaceRgb = $"{surface.R}, {surface.G}, {surface.B}",
            Text = preset.Text.ToLowerInvariant(),
            Muted = preset.Muted.ToLowerInvariant(),
            Line = preset.Line.ToLowerInvariant(),
            LineStrong = preset.LineStrong.ToLowerInvariant()
        };
    }

    private static Rgb DarkenUntilContrast(Rgb color, Rgb background)
    {
        var current = color;
        for (var step = 0; step < 40 && Contrast(current, background) < MinContrast; step++)
        {
            current = Mix(current, new Rgb(0, 0, 0), 0.05);
        }

        return current;
    }

    private static Rgb ParseHex(string hex)
    {
        var value = hex.TrimStart('#');
        return new Rgb(
            byte.Parse(value[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture),
            byte.Parse(value[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture),
            byte.Parse(value[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture));
    }

    private static string ToHex(Rgb color) => $"#{color.R:x2}{color.G:x2}{color.B:x2}";

    private static Rgb Mix(Rgb first, Rgb second, double firstWeight)
    {
        static byte Blend(byte a, byte b, double weight) =>
            (byte)Math.Clamp((int)Math.Round(a * weight + b * (1 - weight), MidpointRounding.AwayFromZero), 0, 255);

        return new Rgb(
            Blend(first.R, second.R, firstWeight),
            Blend(first.G, second.G, firstWeight),
            Blend(first.B, second.B, firstWeight));
    }

    private static double Contrast(Rgb first, Rgb second)
    {
        var lighter = Math.Max(Luminance(first), Luminance(second));
        var darker = Math.Min(Luminance(first), Luminance(second));
        return (lighter + 0.05) / (darker + 0.05);
    }

    private static double Luminance(Rgb color)
    {
        static double Channel(byte value)
        {
            var srgb = value / 255.0;
            return srgb <= 0.04045 ? srgb / 12.92 : Math.Pow((srgb + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Channel(color.R) + 0.7152 * Channel(color.G) + 0.0722 * Channel(color.B);
    }

    private readonly record struct Rgb(byte R, byte G, byte B);
}
