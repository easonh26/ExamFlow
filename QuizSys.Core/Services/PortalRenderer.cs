using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Text.Unicode;

namespace QuizSys.Core.Services;

using QuizSys.Core.Infrastructure;
using QuizSys.Core.Models;

public sealed class PortalRenderer
{
    private static readonly HtmlEncoder Html = HtmlEncoder.Create(UnicodeRanges.All);

    private static readonly Regex TemplatePattern = new(
        @"\{\{([A-Z0-9_]+)\}\}",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static string Encode(string? value) => Html.Encode(value ?? string.Empty);

    public string RenderHome(
        AppSettings settings,
        string language,
        bool uploadsOpen,
        string currentPath = "/",
        string? hostName = null)
    {
        language = PortalLanguages.Normalize(language);
        hostName ??= Environment.MachineName;
        var setup = settings.ExamSetup;
        var copy = PortalCopyResolver.Resolve(setup, language, hostName);
        var palette = PortalTheme.BuildOrDefault(setup.Theme);
        var values = BuildCommonValues(settings, language, copy, palette, currentPath);

        values["PAGE_TITLE"] = Encode(copy.Title);
        values["HERO_CLASS"] = setup.Upload.OpenOnStart ? "hero-home" : "hero-home no-cta";
        values["EYEBROW_BLOCK"] = BuildEyebrow(copy);
        values["TITLE"] = Encode(copy.Title);
        values["SUBTITLE"] = Encode(copy.Subtitle);
        values["CTA_BLOCK"] = BuildUploadCallToAction(setup, language, uploadsOpen);
        values["NOTICE_BLOCK"] = BuildNotice(copy);
        values["TOOLBAR_ARIA"] = Encode(Get(language, "home.toolbarAria"));
        values["SUMMARY_LOADING"] = Encode(Get(language, "home.summaryLoading"));
        values["SEARCH_LABEL"] = Encode(Get(language, "home.searchLabel"));
        values["SEARCH_PLACEHOLDER"] = Encode(Get(language, "home.searchPlaceholder"));
        values["FILE_LIST_ARIA"] = Encode(Get(language, "home.fileListAria"));
        values["EMPTY_TITLE"] = Encode(Get(language, "home.emptyNoFilesTitle"));
        values["EMPTY_DESC"] = Encode(Get(language, "home.emptyNoFilesDesc"));
        values["REFRESH_LABEL"] = Encode(Get(language, "home.refresh"));
        values["NOSCRIPT"] = Encode(Get(language, "common.noscriptFiles"));

        return RenderTemplate("index.html", values);
    }

    public string RenderUpload(
        AppSettings settings,
        string language,
        string uploadToken,
        string currentPath = "/upload",
        string? hostName = null)
    {
        language = PortalLanguages.Normalize(language);
        hostName ??= Environment.MachineName;
        var setup = settings.ExamSetup;
        var copy = PortalCopyResolver.Resolve(setup, language, hostName);
        var palette = PortalTheme.BuildOrDefault(setup.Theme);
        var values = BuildCommonValues(settings, language, copy, palette, currentPath);

        var allowMultiple = setup.Upload.AllowMultipleFiles;
        var maxFiles = setup.Upload.EffectiveMaxFiles;
        var requiredFields = setup.Fields.Where(field => field.Enabled && field.Required).ToList();
        var hasRequired = requiredFields.Count > 0;

        values["PAGE_TITLE"] = Encode($"{Get(language, "upload.pageTitle")} · {copy.BrandName}");
        values["BACK_TO_FILES"] = Encode(Get(language, "common.backToFiles"));
        values["UPLOAD_TITLE"] = Encode(Get(language, "upload.pageTitle"));
        values["UPLOAD_SUBTITLE"] = Encode(Get(language, "upload.heroSubtitle"));
        values["TOKEN"] = Encode(uploadToken);
        values["MAX_UPLOAD_MB"] = settings.MaxUploadMB.ToString();
        values["MAX_FILES"] = maxFiles.ToString();
        values["ALLOW_MULTIPLE"] = allowMultiple ? "true" : "false";
        values["MULTIPLE_ATTR"] = allowMultiple ? "multiple" : string.Empty;
        values["ACCEPTED_EXTENSIONS"] = Encode(FileNamePolicy.AcceptedExtensionsCsv);
        values["FIELDS_BLOCK"] = BuildFields(setup, language, hasRequired);
        values["FIELDS_NOTE_BLOCK"] = hasRequired
            ? $"<p class=\"field-note\">{Encode(Get(language, "upload.requiredNote"))}</p>"
            : string.Empty;
        values["FILES_LABEL"] = Encode(Get(language, "upload.filesLabel"));
        values["DROPZONE_TEXT"] = Encode(Get(language, allowMultiple ? "upload.dropzoneMulti" : "upload.dropzoneSingle"));
        values["DROPZONE_ARIA"] = Encode(Get(language, "upload.dropzoneAria"));
        var acceptedTypes = Get(language, "upload.acceptedTypes");
        values["DROPZONE_HINT"] = Encode(allowMultiple
            ? PortalStrings.Format(language, "upload.dropzoneHintMulti", ("types", acceptedTypes), ("max", settings.MaxUploadMB.ToString()), ("maxFiles", maxFiles.ToString()))
            : PortalStrings.Format(language, "upload.dropzoneHint", ("types", acceptedTypes), ("max", settings.MaxUploadMB.ToString())));

        var ruleEnabled = false;
        UploadFileNameRule? rule = null;
        if (setup.FileNameRule.Enabled
            && UploadFileNameRule.TryCreate(setup.FileNameRule.Template, setup, out rule, out _)
            && rule is not null)
        {
            ruleEnabled = true;
        }

        values["RULE_ENABLED"] = ruleEnabled ? "true" : "false";
        values["RULE_TEMPLATE"] = Encode(ruleEnabled ? setup.FileNameRule.Template : string.Empty);
        values["RULE_HINT_BLOCK"] = ruleEnabled ? BuildRuleHint(rule!, language) : string.Empty;

        values["SELECTED_LIST_ARIA"] = Encode(Get(language, "upload.fileListAria"));
        values["PROGRESS_PREPARING"] = Encode(Get(language, "upload.preparing"));
        values["CANCEL_LABEL"] = Encode(Get(language, "upload.cancel"));
        values["START_LABEL"] = Encode(Get(language, "upload.start"));
        values["SUCCESS_TITLE"] = Encode(Get(language, "upload.successTitle"));
        values["SUCCESS_SAVED"] = Encode(Get(language, "upload.successSaved"));
        values["SUCCESS_NOTE"] = Encode(Get(language, "upload.successNote"));
        values["AGAIN_LABEL"] = Encode(Get(language, "upload.again"));
        values["PRIVACY_NOTE"] = Encode(Get(language, "upload.privacyNote"));
        values["NOSCRIPT"] = Encode(Get(language, "common.noscriptUpload"));
        values["BACK_HOME_URL"] = Encode(LangUrl("/", language));

        return RenderTemplate("upload.html", values);
    }

    public string RenderMessagePage(
        AppSettings settings,
        string language,
        string? statusCode,
        string title,
        string message,
        string currentPath = "/",
        string? hostName = null)
    {
        language = PortalLanguages.Normalize(language);
        hostName ??= Environment.MachineName;
        var setup = settings.ExamSetup;
        var copy = PortalCopyResolver.Resolve(setup, language, hostName);
        var palette = PortalTheme.BuildOrDefault(setup.Theme);
        var values = BuildCommonValues(settings, language, copy, palette, currentPath);

        values["PAGE_TITLE"] = Encode($"{title} · {copy.BrandName}");
        values["STATUS"] = Encode(statusCode ?? string.Empty);
        values["TITLE"] = Encode(title);
        values["MESSAGE"] = Encode(message);
        values["HOME_LABEL"] = Encode(Get(language, "common.homeButton"));

        return RenderTemplate("error.html", values);
    }

    public string BuildThemeCss(AppSettings settings) =>
        PortalTheme.BuildOrDefault(settings.ExamSetup.Theme).ToCss();

    public string BuildClientStringsScript(string language)
    {
        var normalized = PortalLanguages.Normalize(language);
        var catalog = PortalStrings.Catalog(normalized);
        var json = JsonSerializer.Serialize(catalog, new JsonSerializerOptions
        {
            Encoder = JavaScriptEncoder.Default
        });
        var languageJson = JsonSerializer.Serialize(normalized);
        return $"window.__PORTAL_I18N__ = {json};\nwindow.__PORTAL_LANG__ = {languageJson};\n";
    }

    private Dictionary<string, string> BuildCommonValues(
        AppSettings settings,
        string language,
        ResolvedPortalCopy copy,
        PortalThemePalette palette,
        string currentPath)
    {
        var otherLanguage = PortalStrings.OtherLanguage(language);
        var css = palette.ToCss();
        var themeVersion = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(css)))[..10].ToLowerInvariant();
        var switchUrl = BuildLangSwitchUrl(currentPath, otherLanguage);
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["HTML_LANG"] = Encode(language),
            ["THEME_VERSION"] = Encode(themeVersion),
            ["LANG"] = Encode(language),
            ["OTHER_LANG"] = Encode(otherLanguage),
            ["BRAND_HOME_ARIA"] = Encode(PortalStrings.Format(language, "common.brandHomeAria", ("brand", copy.BrandName))),
            ["BRAND_HOME_URL"] = Encode(LangUrl("/", language)),
            ["LOGO_MARK"] = Encode(copy.LogoMark),
            ["BRAND_NAME"] = Encode(copy.BrandName),
            ["LANG_SWITCH_URL"] = Encode(switchUrl),
            ["LANG_SWITCH_LABEL"] = Encode(Get(language, "language.switchLabel")),
            ["LANG_SWITCH_ARIA"] = Encode(Get(language, "language.switchAria")),
            ["FOOTER"] = Encode(copy.Footer)
        };
        return values;
    }

    private static string BuildLangSwitchUrl(string currentPath, string targetLanguage)
    {
        var basePath = string.IsNullOrWhiteSpace(currentPath) ? "/" : currentPath;
        if (!basePath.StartsWith('/'))
        {
            basePath = "/";
        }

        var queryIndex = basePath.IndexOf('?');
        if (queryIndex >= 0)
        {
            basePath = basePath[..queryIndex];
        }

        return $"{basePath}?lang={Uri.EscapeDataString(targetLanguage)}";
    }

    private static string LangUrl(string path, string language) =>
        $"{path}?lang={Uri.EscapeDataString(language)}";

    private static string BuildEyebrow(ResolvedPortalCopy copy) =>
        string.IsNullOrWhiteSpace(copy.Eyebrow)
            ? string.Empty
            : $"<p class=\"eyebrow\">{Encode(copy.Eyebrow)}</p>";

    private static string BuildNotice(ResolvedPortalCopy copy)
    {
        if (string.IsNullOrWhiteSpace(copy.Notice))
        {
            return string.Empty;
        }

        return $"""
                <div class="notice" role="note">
                  <strong>{Encode(copy.NoticeTitle)}</strong>
                  <span>{Encode(copy.Notice)}</span>
                </div>
                """;
    }

    private static string BuildUploadCallToAction(ExamSetup setup, string language, bool uploadsOpen)
    {
        if (!setup.Upload.OpenOnStart)
        {
            return string.Empty;
        }

        if (uploadsOpen)
        {
            return $"""
                    <aside class="upload-cta" aria-labelledby="upload-cta-title">
                      <span class="upload-cta-icon" aria-hidden="true">↑</span>
                      <div class="upload-cta-copy">
                        <h2 id="upload-cta-title">{Encode(Get(language, "home.uploadCardTitle"))}</h2>
                        <p>{Encode(Get(language, "home.uploadCardBody"))}</p>
                      </div>
                      <a class="btn btn-primary btn-large" href="{Encode(LangUrl("/upload", language))}">{Encode(Get(language, "home.uploadButton"))}</a>
                    </aside>
                    """;
        }

        return $"""
                <aside class="upload-cta upload-cta-paused" aria-labelledby="upload-cta-title">
                  <span class="upload-cta-icon" aria-hidden="true">↑</span>
                  <div class="upload-cta-copy">
                    <h2 id="upload-cta-title">{Encode(Get(language, "home.uploadPausedTitle"))}</h2>
                    <p>{Encode(Get(language, "home.uploadPausedBody"))}</p>
                  </div>
                  <span class="btn btn-primary btn-large is-disabled" aria-disabled="true">{Encode(Get(language, "home.uploadPausedButton"))}</span>
                </aside>
                """;
    }

    private static string BuildFields(ExamSetup setup, string language, bool hasRequired)
    {
        var builder = new StringBuilder();
        builder.AppendLine("<div class=\"field-grid\">");
        foreach (var field in setup.Fields.Where(field => field.Enabled))
        {
            var definition = StudentFieldPolicy.Get(field.Key);
            var label = Encode(PortalStrings.FieldLabel(language, field.Key));
            var hint = Encode(Get(language, field.Required ? "upload.required" : "upload.optional"));
            var hintPrefix = field.Required ? "<span class=\"required-mark\" aria-hidden=\"true\">*</span>" : string.Empty;
            var requiredAttribute = field.Required ? " required" : string.Empty;
            var id = "field-" + field.Key;
            var errorId = id + "-error";
            builder.AppendLine($"""
                                <div class="field">
                                  <label for="{id}"><span class="field-label-text">{label}</span><span class="field-hint">{hintPrefix}{hint}</span></label>
                                  <input id="{id}" name="{Encode(field.Key)}" type="text" maxlength="{definition.MaxLength}" inputmode="{Encode(definition.InputMode)}" autocomplete="{Encode(definition.Autocomplete)}" data-field-key="{Encode(field.Key)}" data-max-length="{definition.MaxLength}" aria-describedby="{errorId}"{requiredAttribute}>
                                  <p class="field-error" id="{errorId}" role="alert" hidden></p>
                                </div>
                                """);
        }

        builder.AppendLine("</div>");
        return builder.ToString();
    }

    private static string BuildRuleHint(UploadFileNameRule rule, string language)
    {
        var pattern = rule.Describe(language);
        var hint = Encode(PortalStrings.Format(language, "upload.ruleHint", ("pattern", pattern)));
        var wildcard = rule.HasWildcard
            ? $"<p class=\"rule-wildcard\">{Encode(Get(language, "upload.ruleWildcardNote"))}</p>"
            : string.Empty;
        return $"""
                <div class="rule-box" id="rule-hint">
                  <p class="rule-line">{hint}</p>
                  {wildcard}
                  <p class="rule-example" id="rule-example" hidden></p>
                </div>
                """;
    }

    private static string Get(string language, string key) => PortalStrings.Get(language, key);

    private static string RenderTemplate(string name, IReadOnlyDictionary<string, string> values)
    {
        var template = EmbeddedWebContent.GetText(name);
        return TemplatePattern.Replace(template, match =>
            values.TryGetValue(match.Groups[1].Value, out var value) ? value : match.Value);
    }
}
