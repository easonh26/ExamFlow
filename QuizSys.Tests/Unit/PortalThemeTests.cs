namespace QuizSys.Tests.Unit;

using QuizSys.Core.Infrastructure;
using QuizSys.Core.Models;

public sealed class PortalThemeTests
{
    [Fact]
    public void Presets_AllBuildWithAccessiblePrimaryAndText()
    {
        foreach (var preset in PortalTheme.Presets)
        {
            var settings = new ThemeSettings { Preset = preset.Id };
            Assert.True(PortalTheme.TryBuild(settings, out var palette, out var error), error);
            Assert.Equal(preset.Id, palette.PresetId);
            Assert.True(PortalTheme.ContrastRatio(palette.OnPrimary, palette.Primary) >= 4.5, preset.Id + " on-primary");
            Assert.True(PortalTheme.ContrastRatio(palette.PrimaryStrong, palette.Surface) >= 4.5, preset.Id + " primary-strong");
            Assert.True(PortalTheme.ContrastRatio(palette.Text, palette.Background) >= 7.0, preset.Id + " text");
            Assert.True(PortalTheme.ContrastRatio(palette.Muted, palette.Background) >= 4.5, preset.Id + " muted");
        }
    }

    [Theory]
    [InlineData("#facc15")]
    [InlineData("#777777")]
    [InlineData("#ffffff")]
    [InlineData("#000000")]
    [InlineData("#60a5fa")]
    [InlineData("#ff00ff")]
    public void CustomPrimary_StillProducesAccessibleColors(string hex)
    {
        var settings = new ThemeSettings { Preset = "ocean", PrimaryColor = hex };
        Assert.True(PortalTheme.TryBuild(settings, out var palette, out var error), error);

        Assert.StartsWith("#", palette.Primary);
        Assert.Equal(7, palette.Primary.Length);
        Assert.True(PortalTheme.ContrastRatio(palette.OnPrimary, palette.Primary) >= 4.5, hex);
        Assert.True(PortalTheme.ContrastRatio(palette.PrimaryStrong, palette.Surface) >= 4.5, hex);

        var css = palette.ToCss();
        Assert.Contains($"--primary: {palette.Primary};", css);
        Assert.Contains($"--on-primary: {palette.OnPrimary};", css);
        Assert.DoesNotContain(hex == "#ffffff" ? "javascript" : "{{", css);
    }

    [Theory]
    [InlineData("blue")]
    [InlineData("#12345")]
    [InlineData("#1234567")]
    [InlineData("#gggggg")]
    [InlineData("#fff; } body { color: red")]
    public void TryBuild_RejectsMalformedCustomColors(string hex)
    {
        var settings = new ThemeSettings { Preset = "ocean", PrimaryColor = hex };

        Assert.False(PortalTheme.TryBuild(settings, out _, out var error));
        Assert.Equal("theme.colorInvalid", error);
    }

    [Fact]
    public void TryBuild_RejectsUnknownPresetAndNormalizesHexCase()
    {
        Assert.False(PortalTheme.TryBuild(new ThemeSettings { Preset = "unknown" }, out _, out var presetError));
        Assert.Equal("theme.presetUnknown", presetError);

        Assert.True(PortalTheme.TryBuild(new ThemeSettings { Preset = "FOREST", PrimaryColor = "ABCDEF" }, out var palette, out _));
        Assert.Equal("forest", palette.PresetId);
        Assert.StartsWith("#", palette.Primary);
        Assert.Equal(palette.Primary, palette.Primary.ToLowerInvariant());
        Assert.Equal("ABCDEF", palette.Primary[1..].ToUpperInvariant());
    }

    [Fact]
    public void BuildOrDefault_FallsBackToOceanForInvalidSettings()
    {
        var palette = PortalTheme.BuildOrDefault(new ThemeSettings { Preset = "missing" });

        Assert.Equal("ocean", palette.PresetId);
        Assert.Equal("#2563eb", palette.Primary);
    }

    [Fact]
    public void Presets_HaveDistinctNamesAndIds()
    {
        Assert.Equal(PortalTheme.Presets.Length, PortalTheme.Presets.Select(preset => preset.Id).Distinct().Count());
        Assert.Contains(PortalTheme.Presets, preset => PortalTheme.PresetDisplayName(preset, PortalLanguages.ZhHant) == "森林綠");
        Assert.Contains(PortalTheme.Presets, preset => PortalTheme.PresetDisplayName(preset, PortalLanguages.En) == "Forest");
    }
}
