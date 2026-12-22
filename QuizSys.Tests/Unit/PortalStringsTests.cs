using System.Text.RegularExpressions;

namespace QuizSys.Tests.Unit;

using QuizSys.Core.Infrastructure;
using QuizSys.Core.Models;
using QuizSys.Core.Services;

public sealed class PortalStringsTests
{
    [Fact]
    public void Catalogs_ChineseAndEnglishHaveSameKeysAndPlaceholders()
    {
        var zh = PortalStrings.Catalog(PortalLanguages.ZhHant);
        var en = PortalStrings.Catalog(PortalLanguages.En);

        var missingInEn = zh.Keys.Except(en.Keys).OrderBy(key => key).ToArray();
        var missingInZh = en.Keys.Except(zh.Keys).OrderBy(key => key).ToArray();
        Assert.Empty(missingInEn);
        Assert.Empty(missingInZh);

        foreach (var (key, chinese) in zh)
        {
            var english = en[key];
            if (!key.StartsWith("default.", StringComparison.Ordinal))
            {
                Assert.False(string.IsNullOrWhiteSpace(english), key);
            }
            var zhPlaceholders = Placeholders(chinese);
            var enPlaceholders = Placeholders(english);
            Assert.True(
                zhPlaceholders.SetEquals(enPlaceholders),
                $"Placeholder mismatch for {key}: zh={string.Join(",", zhPlaceholders)} en={string.Join(",", enPlaceholders)}");
        }
    }

    [Fact]
    public void Catalogs_DefaultVisibleCopyAvoidsBannedDistributionWording()
    {
        foreach (var language in PortalLanguages.Supported)
        {
            foreach (var (key, value) in PortalStrings.Catalog(language))
            {
                Assert.DoesNotContain("內網", value);
                Assert.DoesNotContain("檔案分發", value);
                Assert.DoesNotContain("QUIZ FILE DISTRIBUTION", value, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("QuizSys", value);
                Assert.DoesNotContain("ExamFlow", value);
            }
        }
    }

    [Fact]
    public void FormatTemplate_DoesNotRescanValues()
    {
        var result = PortalStrings.FormatTemplate(
            "{a}/{b}",
            new Dictionary<string, string> { ["a"] = "{b}", ["b"] = "value" });

        Assert.Equal("{b}/value", result);
    }

    [Fact]
    public void DescribeError_LocalizesFieldRulePatternAndTypes()
    {
        var args = new Dictionary<string, string>
        {
            ["file"] = "answer.pdf",
            ["pattern"] = "{className}_{name}",
            ["example"] = "資工一_王小明.pdf"
        };

        var zh = PortalStrings.DescribeError(PortalLanguages.ZhHant, "err.fileNameRuleMismatch", args);
        var en = PortalStrings.DescribeError(PortalLanguages.En, "err.fileNameRuleMismatch", args);

        Assert.Contains("班級_姓名", zh);
        Assert.Contains("answer.pdf", zh);
        Assert.Contains("資工一_王小明.pdf", zh);
        Assert.Contains("Class_Name", en);
        Assert.Contains("answer.pdf", en);

        var fieldEn = PortalStrings.DescribeError(
            PortalLanguages.En,
            "err.fieldRequired",
            new Dictionary<string, string> { ["field"] = StudentFieldKeys.StudentId });
        Assert.Equal("Please enter Student ID.", fieldEn);

        var typeEn = PortalStrings.DescribeError(
            PortalLanguages.En,
            "err.unsupportedExtension",
            new Dictionary<string, string> { ["file"] = "a.exe" });
        Assert.Contains("PDF", typeEn);
    }

    [Fact]
    public void CopyResolver_FallsBackPerFieldToDefaultLanguageThenBuiltIn()
    {
        var setup = AppSettings.CreateDefault().ExamSetup;
        setup.DefaultLanguage = PortalLanguages.ZhHant;
        setup.ZhHant.BrandName = "中文品牌";
        setup.ZhHant.Title = "中文標題";
        setup.ZhHant.Subtitle = "";
        setup.ZhHant.Footer = "{brand}";
        setup.En.Title = "English Title";

        var en = PortalCopyResolver.Resolve(setup, PortalLanguages.En, "host");
        Assert.Equal("English Title", en.Title);
        Assert.Equal("中文品牌", en.BrandName);
        Assert.Equal("Select the file you need", en.Subtitle);
        Assert.Equal("中文品牌", en.Footer);

        var zh = PortalCopyResolver.Resolve(setup, PortalLanguages.ZhHant, "host");
        Assert.Equal("中文標題", zh.Title);
        Assert.Equal("中文品牌", zh.BrandName);
        Assert.Equal("中文品牌", zh.Footer);
    }

    [Fact]
    public void CopyResolver_DefaultsAreNeutralAndHostAppearsOnlyWhenRequested()
    {
        var setup = AppSettings.CreateDefault().ExamSetup;
        var zh = PortalCopyResolver.Resolve(setup, PortalLanguages.ZhHant, "teacher-pc");
        var en = PortalCopyResolver.Resolve(setup, PortalLanguages.En, "teacher-pc");

        Assert.Equal("考試入口", zh.Title);
        Assert.Equal("Exam Portal", en.Title);
        Assert.Equal("考試入口", zh.Footer);
        Assert.DoesNotContain("teacher-pc", zh.Footer);
        Assert.DoesNotContain("teacher-pc", en.Footer);

        setup.ZhHant.Footer = "{brand} · {host}";
        var withHost = PortalCopyResolver.Resolve(setup, PortalLanguages.ZhHant, "teacher-pc");
        Assert.Equal("考試入口 · teacher-pc", withHost.Footer);
    }

    [Fact]
    public void Renderer_HomeEncodesCopyAndRendersOnlyEnabledFieldsAndCtaStates()
    {
        var settings = AppSettings.CreateDefault();
        settings.ExamSetup.ZhHant.BrandName = "A&B";
        settings.ExamSetup.ZhHant.Title = "<script>alert(1)</script>";
        settings.ExamSetup.Fields.First(field => field.Key == StudentFieldKeys.StudentId).Enabled = true;
        settings.ExamSetup.Fields.First(field => field.Key == StudentFieldKeys.SeatNo).Enabled = false;
        var renderer = new PortalRenderer();

        var home = renderer.RenderHome(settings, PortalLanguages.ZhHant, uploadsOpen: true, "teacher-pc");
        Assert.DoesNotContain("<script>alert(1)</script>", home);
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", home);
        Assert.Contains("A&amp;B", home);
        Assert.Contains("class=\"upload-cta\"", home);
        Assert.DoesNotContain("{{", home);
        Assert.DoesNotContain("內網", home);

        var paused = renderer.RenderHome(settings, PortalLanguages.ZhHant, uploadsOpen: false, "teacher-pc");
        Assert.Contains("upload-cta-paused", paused);
        Assert.Contains("aria-disabled=\"true\"", paused);

        var upload = renderer.RenderUpload(settings, PortalLanguages.En, "token-123", "teacher-pc");
        Assert.Contains("id=\"field-name\"", upload);
        Assert.Contains("id=\"field-studentId\"", upload);
        Assert.DoesNotContain("id=\"field-seatNo\"", upload);
        Assert.Contains("name=\"token\" value=\"token-123\"", upload);
        Assert.Contains("Submit answers", upload);

        var message = renderer.RenderMessagePage(settings, PortalLanguages.En, "404", "Not here", "<bad>", "teacher-pc");
        Assert.Contains("&lt;bad&gt;", message);
        Assert.Contains("Not here", message);
        Assert.DoesNotContain("<bad>", message);
    }

    [Fact]
    public void Renderer_UploadRuleHintAndExampleAreLocalized()
    {
        var settings = AppSettings.CreateDefault();
        var className = settings.ExamSetup.Field(StudentFieldKeys.ClassName)!;
        className.Enabled = true;
        className.Required = true;
        settings.ExamSetup.FileNameRule.Enabled = true;
        settings.ExamSetup.FileNameRule.Template = "{className}_{name}_*";
        var renderer = new PortalRenderer();

        var zh = renderer.RenderUpload(settings, PortalLanguages.ZhHant, "token");
        var en = renderer.RenderUpload(settings, PortalLanguages.En, "token");

        Assert.Contains("班級_姓名_*", zh);
        Assert.Contains("＊ 代表任意文字", zh);
        Assert.Contains("Class_Name_*", en);
        Assert.Contains("* matches any text", en);
        Assert.Contains("data-rule-enabled=\"true\"", en);
    }

    private static HashSet<string> Placeholders(string value) =>
        Regex.Matches(value, @"\{([A-Za-z0-9_]+)\}")
            .Select(match => match.Groups[1].Value)
            .ToHashSet(StringComparer.Ordinal);
}
