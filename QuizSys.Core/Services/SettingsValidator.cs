namespace QuizSys.Core.Services;

using QuizSys.Core.Infrastructure;
using QuizSys.Core.Models;

public static class SettingsValidator
{
    public static IReadOnlyList<string> Validate(AppSettings settings, bool allowEphemeralPort = false)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(settings.SharedFolder))
        {
            errors.Add("請選擇分享資料夾。");
        }
        else if (!Directory.Exists(settings.SharedFolder))
        {
            errors.Add("分享資料夾不存在或無法讀取。");
        }

        if (string.IsNullOrWhiteSpace(settings.UploadFolder))
        {
            errors.Add("請選擇上傳資料夾。");
        }

        if (!string.IsNullOrWhiteSpace(settings.SharedFolder)
            && !string.IsNullOrWhiteSpace(settings.UploadFolder)
            && FolderOverlapValidator.AreOverlapping(settings.SharedFolder, settings.UploadFolder))
        {
            errors.Add("上傳資料夾不可與分享資料夾重疊。");
        }

        errors.AddRange(ValidatePortable(settings, allowEphemeralPort));
        return errors;
    }

    public static IReadOnlyList<string> ValidateExamSetup(AppSettings settings)
    {
        var errors = new List<string>();
        ValidateSetup(settings.ExamSetup ?? new ExamSetup(), errors);
        return errors;
    }

    /// <summary>
    /// Validates the portable settings that can travel through an export file. Folder paths are
    /// deliberately excluded because import keeps the current machine's folders.
    /// </summary>
    public static IReadOnlyList<string> ValidatePortable(AppSettings settings, bool allowEphemeralPort = false)
    {
        var errors = new List<string>();

        if (!(allowEphemeralPort && settings.Port == 0) && settings.Port is < 1024 or > 65535)
        {
            errors.Add("連接埠必須介於 1024 到 65535。");
        }

        if (settings.MaxUploadMB is < 1 or > 2048)
        {
            errors.Add("上傳大小上限必須介於 1 到 2048 MB。");
        }

        errors.AddRange(ValidateExamSetup(settings));
        return errors;
    }

    public static IReadOnlyList<string> GetWarnings(AppSettings settings)
    {
        var warnings = new List<string>();
        var setup = settings.ExamSetup ?? new ExamSetup();
        if (!setup.HasEnabledStudentFields)
        {
            warnings.Add("尚未啟用任何學生欄位，考後將無法使用批改分發自動比對學生。");
        }

        return warnings;
    }

    private static void ValidateSetup(ExamSetup setup, List<string> errors)
    {
        if (!PortalLanguages.IsSupported(setup.DefaultLanguage))
        {
            errors.Add("預設語言只支援繁體中文或 English。");
        }

        if (!PortalTheme.TryBuild(setup.Theme, out _, out var themeError))
        {
            errors.Add(themeError switch
            {
                "theme.presetUnknown" => "主題預設不存在。",
                "theme.colorInvalid" => "主色格式不正確，請輸入 #RRGGBB。",
                _ => "主題設定不正確。"
            });
        }

        ValidateCopy(setup.ZhHant, "中文", errors);
        ValidateCopy(setup.En, "English", errors);

        ValidateFields(setup, errors);

        if (setup.Upload.AllowMultipleFiles && setup.Upload.MaxFilesPerSubmission is < 2 or > 10)
        {
            errors.Add("允許一次上傳多個檔案時，每次檔案上限必須介於 2 到 10 個。");
        }

        if (setup.FileNameRule.Enabled)
        {
            ValidateFileNameRule(setup, errors);
        }
    }

    private static void ValidateCopy(PortalCopy? copy, string languageName, List<string> errors)
    {
        if (copy is null)
        {
            return;
        }

        CheckLength(copy.BrandName, 60, $"{languageName}品牌名稱", errors);
        CheckLength(copy.LogoMark, 4, $"{languageName}標誌文字", errors);
        CheckLength(copy.Eyebrow, 80, $"{languageName}眉標", errors);
        CheckLength(copy.Title, 100, $"{languageName}主標題", errors);
        CheckLength(copy.Subtitle, 200, $"{languageName}副標題", errors);
        CheckLength(copy.NoticeTitle, 40, $"{languageName}公告標題", errors);
        CheckLength(copy.Notice, 2000, $"{languageName}公告內容", errors);
        CheckLength(copy.Footer, 200, $"{languageName}頁尾", errors);
    }

    private static void CheckLength(string? value, int maxLength, string label, List<string> errors)
    {
        if (value is not null && value.Length > maxLength)
        {
            errors.Add($"{label}不可超過 {maxLength} 個字元。");
        }
    }

    private static void ValidateFields(ExamSetup setup, List<string> errors)
    {
        var fields = setup.Fields ?? [];
        var keys = fields.Select(field => field.Key).ToList();
        var complete = keys.Count == StudentFieldKeys.Ordered.Length
            && StudentFieldKeys.Ordered.All(keys.Contains)
            && keys.Distinct(StringComparer.Ordinal).Count() == keys.Count;
        if (!complete)
        {
            errors.Add("學生欄位設定不完整。");
            return;
        }

        foreach (var field in fields)
        {
            if (!field.Enabled && field.Required)
            {
                errors.Add($"「{PortalStrings.FieldLabel(PortalLanguages.ZhHant, field.Key)}」未啟用時不可設為必填。");
            }
        }
    }

    private static void ValidateFileNameRule(ExamSetup setup, List<string> errors)
    {
        var ruleError = UploadFileNameRule.Validate(setup.FileNameRule.Template, setup);
        switch (ruleError)
        {
            case FileNameRuleError.None:
                break;
            case FileNameRuleError.Empty:
                errors.Add("已啟用檔名規則，請輸入命名格式。");
                break;
            case FileNameRuleError.TooLong:
                errors.Add($"檔名規則不可超過 {UploadFileNameRule.MaxTemplateLength} 個字元。");
                break;
            case FileNameRuleError.InvalidCharacter:
                errors.Add("檔名規則含有不允許的字元（不可使用 < > : \" / \\ | ?）。");
                break;
            case FileNameRuleError.UnknownToken:
                errors.Add("檔名規則含有無效的欄位代碼。");
                break;
            case FileNameRuleError.NoFieldToken:
                errors.Add("檔名規則至少要加入一個學生欄位。");
                break;
            case FileNameRuleError.FieldDisabled:
                errors.Add($"檔名規則使用的「{FindFieldWithIssue(setup, requireEnabled: true)}」欄位尚未啟用。");
                break;
            case FileNameRuleError.FieldNotRequired:
                errors.Add($"檔名規則使用的「{FindFieldWithIssue(setup, requireEnabled: false)}」欄位必須設為必填，才能用於檔名驗證。");
                break;
            case FileNameRuleError.TooManyWildcards:
                errors.Add($"檔名規則最多可使用 {UploadFileNameRule.MaxWildcards} 個 *。");
                break;
            case FileNameRuleError.AdjacentWildcards:
                errors.Add("檔名規則不可有連續的 **。");
                break;
        }
    }

    private static string FindFieldWithIssue(ExamSetup setup, bool requireEnabled)
    {
        foreach (var key in StudentFieldKeys.Ordered)
        {
            var token = "{" + key + "}";
            if (!setup.FileNameRule.Template.Contains(token, StringComparison.Ordinal))
            {
                continue;
            }

            var field = setup.Field(key);
            if (field is null)
            {
                continue;
            }

            if (requireEnabled && !field.Enabled)
            {
                return PortalStrings.FieldLabel(PortalLanguages.ZhHant, key);
            }

            if (!requireEnabled && field.Enabled && !field.Required)
            {
                return PortalStrings.FieldLabel(PortalLanguages.ZhHant, key);
            }
        }

        return "學生";
    }
}
