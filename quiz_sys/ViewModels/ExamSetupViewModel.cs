using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Media;

namespace quiz_sys.ViewModels;

using quiz_sys.Infrastructure;
using quiz_sys.Services;

using QuizSys.Core.Infrastructure;
using QuizSys.Core.Models;
using QuizSys.Core.Services;

public sealed record OptionItem(string Value, string Label);

public sealed class CopyEditorViewModel : ObservableObject
{
    private string _brandName = string.Empty;
    private string _logoMark = string.Empty;
    private string _eyebrow = string.Empty;
    private string _title = string.Empty;
    private string _subtitle = string.Empty;
    private string _noticeTitle = string.Empty;
    private string _notice = string.Empty;
    private string _footer = string.Empty;

    public string BrandName
    {
        get => _brandName;
        set => SetProperty(ref _brandName, value);
    }

    public string LogoMark
    {
        get => _logoMark;
        set => SetProperty(ref _logoMark, value);
    }

    public string Eyebrow
    {
        get => _eyebrow;
        set => SetProperty(ref _eyebrow, value);
    }

    public string Title
    {
        get => _title;
        set => SetProperty(ref _title, value);
    }

    public string Subtitle
    {
        get => _subtitle;
        set => SetProperty(ref _subtitle, value);
    }

    public string NoticeTitle
    {
        get => _noticeTitle;
        set => SetProperty(ref _noticeTitle, value);
    }

    public string Notice
    {
        get => _notice;
        set => SetProperty(ref _notice, value);
    }

    public string Footer
    {
        get => _footer;
        set => SetProperty(ref _footer, value);
    }

    public void Load(PortalCopy copy)
    {
        BrandName = copy.BrandName;
        LogoMark = copy.LogoMark;
        Eyebrow = copy.Eyebrow;
        Title = copy.Title;
        Subtitle = copy.Subtitle;
        NoticeTitle = copy.NoticeTitle;
        Notice = copy.Notice;
        Footer = copy.Footer;
    }

    public PortalCopy ToPortalCopy() => new()
    {
        BrandName = BrandName.Trim(),
        LogoMark = LogoMark.Trim(),
        Eyebrow = Eyebrow.Trim(),
        Title = Title.Trim(),
        Subtitle = Subtitle.Trim(),
        NoticeTitle = NoticeTitle.Trim(),
        Notice = Notice.Trim(),
        Footer = Footer.Trim()
    };
}

public sealed class FieldOptionViewModel : ObservableObject
{
    private readonly Action _changed;
    private bool _enabled;
    private bool _required;

    public FieldOptionViewModel(string key, bool enabled, bool required, Action changed)
    {
        Key = key;
        Label = PortalStrings.FieldLabel(PortalLanguages.ZhHant, key);
        _changed = changed;
        _enabled = enabled;
        _required = required;
    }

    public string Key { get; }
    public string Label { get; }
    public bool CanRequire => Enabled;

    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (!SetProperty(ref _enabled, value))
            {
                return;
            }

            if (!value && _required)
            {
                _required = false;
                OnPropertyChanged(nameof(Required));
            }

            OnPropertyChanged(nameof(CanRequire));
            _changed();
        }
    }

    public bool Required
    {
        get => _required;
        set
        {
            if (value && !_enabled)
            {
                return;
            }

            if (SetProperty(ref _required, value))
            {
                _changed();
            }
        }
    }
}

public sealed record RuleTokenOption(string Key, string Token, string Label);

public sealed class ExamSetupViewModel : ObservableObject
{
    private readonly SettingsStore _store;
    private readonly ShellService _shell;
    private readonly ColorPickerService _colorPicker;
    private readonly Func<bool> _isServerRunning;
    private readonly Func<string?> _getLocalUrl;
    private readonly Action<Exception> _onError;

    private bool _loading;
    private bool _isEditable = true;
    private string _defaultLanguage = PortalLanguages.ZhHant;
    private string _themePreset = "ocean";
    private string _primaryColor = string.Empty;
    private string _themeError = string.Empty;
    private Brush _primaryPreviewBrush = Brushes.SteelBlue;
    private Brush _primarySoftPreviewBrush = Brushes.AliceBlue;
    private Brush _backgroundPreviewBrush = Brushes.WhiteSmoke;
    private Brush _surfacePreviewBrush = Brushes.White;
    private Brush _textPreviewBrush = Brushes.Black;
    private string _themeSummary = string.Empty;
    private bool _uploadOpenOnStart;
    private bool _allowMultipleFiles;
    private string _maxFilesText = "5";
    private bool _fileNameRuleEnabled;
    private string _fileNameTemplate = string.Empty;
    private string _rulePreviewText = "尚未啟用檔名規則。";
    private Brush _rulePreviewBrush = Brushes.SlateGray;
    private string _statusMessage = string.Empty;
    private bool _isError;

    public ExamSetupViewModel(
        SettingsStore store,
        ShellService shell,
        ColorPickerService colorPicker,
        Func<bool> isServerRunning,
        Func<string?> getLocalUrl,
        Action<Exception> onError)
    {
        _store = store;
        _shell = shell;
        _colorPicker = colorPicker;
        _isServerRunning = isServerRunning;
        _getLocalUrl = getLocalUrl;
        _onError = onError;

        ZhCopy = new CopyEditorViewModel();
        EnCopy = new CopyEditorViewModel();
        Fields = new ObservableCollection<FieldOptionViewModel>();
        RuleTokens = new ObservableCollection<RuleTokenOption>();
        LanguageOptions =
        [
            new OptionItem(PortalLanguages.ZhHant, "繁體中文（預設中文版）"),
            new OptionItem(PortalLanguages.En, "English（預設英文版）")
        ];
        ThemeOptions = PortalTheme.Presets
            .Select(preset => new OptionItem(
                preset.Id,
                preset.Id == "ocean"
                    ? $"{preset.NameZh}（預設）"
                    : preset.NameZh))
            .ToArray();

        SaveCommand = new AsyncRelayCommand(SaveAsync, onError: _onError);
        ResetCommand = new RelayCommand(Reload);
        PreviewCommand = new RelayCommand(Preview);
        InsertTokenCommand = new RelayCommand(InsertToken);
        PickPrimaryColorCommand = new RelayCommand(PickPrimaryColor);

        Reload();
    }

    public event EventHandler? Saved;

    public CopyEditorViewModel ZhCopy { get; }
    public CopyEditorViewModel EnCopy { get; }
    public ObservableCollection<FieldOptionViewModel> Fields { get; }
    public ObservableCollection<RuleTokenOption> RuleTokens { get; }
    public IReadOnlyList<OptionItem> LanguageOptions { get; }
    public IReadOnlyList<OptionItem> ThemeOptions { get; }

    public string DefaultLanguage
    {
        get => _defaultLanguage;
        set => SetProperty(ref _defaultLanguage, value);
    }

    public string ThemePreset
    {
        get => _themePreset;
        set
        {
            if (SetProperty(ref _themePreset, value) && !_loading)
            {
                UpdateThemePreview();
            }
        }
    }

    public string PrimaryColor
    {
        get => _primaryColor;
        set
        {
            if (SetProperty(ref _primaryColor, value) && !_loading)
            {
                UpdateThemePreview();
            }
        }
    }

    public string ThemeError
    {
        get => _themeError;
        private set
        {
            if (SetProperty(ref _themeError, value))
            {
                OnPropertyChanged(nameof(HasThemeError));
            }
        }
    }

    public bool HasThemeError => !string.IsNullOrWhiteSpace(ThemeError);

    public Brush PrimaryPreviewBrush
    {
        get => _primaryPreviewBrush;
        private set => SetProperty(ref _primaryPreviewBrush, value);
    }

    public Brush PrimarySoftPreviewBrush
    {
        get => _primarySoftPreviewBrush;
        private set => SetProperty(ref _primarySoftPreviewBrush, value);
    }

    public Brush BackgroundPreviewBrush
    {
        get => _backgroundPreviewBrush;
        private set => SetProperty(ref _backgroundPreviewBrush, value);
    }

    public Brush SurfacePreviewBrush
    {
        get => _surfacePreviewBrush;
        private set => SetProperty(ref _surfacePreviewBrush, value);
    }

    public Brush TextPreviewBrush
    {
        get => _textPreviewBrush;
        private set => SetProperty(ref _textPreviewBrush, value);
    }

    public string ThemeSummary
    {
        get => _themeSummary;
        private set => SetProperty(ref _themeSummary, value);
    }

    public bool UploadOpenOnStart
    {
        get => _uploadOpenOnStart;
        set => SetProperty(ref _uploadOpenOnStart, value);
    }

    public bool AllowMultipleFiles
    {
        get => _allowMultipleFiles;
        set
        {
            if (SetProperty(ref _allowMultipleFiles, value))
            {
                OnPropertyChanged(nameof(MultiFileLimitText));
            }
        }
    }

    public string MaxFilesText
    {
        get => _maxFilesText;
        set => SetProperty(ref _maxFilesText, value);
    }

    public bool FileNameRuleEnabled
    {
        get => _fileNameRuleEnabled;
        set
        {
            if (SetProperty(ref _fileNameRuleEnabled, value) && !_loading)
            {
                UpdateRulePreview();
            }
        }
    }

    public string FileNameTemplate
    {
        get => _fileNameTemplate;
        set
        {
            if (SetProperty(ref _fileNameTemplate, value) && !_loading)
            {
                UpdateRulePreview();
            }
        }
    }

    public string RulePreviewText
    {
        get => _rulePreviewText;
        private set => SetProperty(ref _rulePreviewText, value);
    }

    public Brush RulePreviewBrush
    {
        get => _rulePreviewBrush;
        private set => SetProperty(ref _rulePreviewBrush, value);
    }

    public string MultiFileHint => AllowMultipleFiles
        ? "開啟後，學生可在同一次提交中選擇多個檔案；所有檔案會一起驗證、一起儲存。"
        : "預設一次只能上傳一個檔案；開啟多檔後可設定每次最多幾個檔案。";

    public string MultiFileLimitText => "每次最多檔案數（2-10）";

    public bool IsEditable
    {
        get => _isEditable;
        private set
        {
            if (SetProperty(ref _isEditable, value))
            {
                OnPropertyChanged(nameof(HasLockMessage));
            }
        }
    }

    public bool HasLockMessage => !IsEditable;

    public string LockMessage =>
        "服務運作中，考前設定已鎖定。請先停止服務才能修改外觀、語言、上傳方式與規則。";

    public string StatusMessage
    {
        get => _statusMessage;
        private set
        {
            if (SetProperty(ref _statusMessage, value))
            {
                OnPropertyChanged(nameof(HasStatusMessage));
            }
        }
    }

    public bool IsError
    {
        get => _isError;
        private set => SetProperty(ref _isError, value);
    }

    public bool HasStatusMessage => !string.IsNullOrWhiteSpace(StatusMessage);

    public AsyncRelayCommand SaveCommand { get; }
    public RelayCommand ResetCommand { get; }
    public RelayCommand PreviewCommand { get; }
    public RelayCommand InsertTokenCommand { get; }
    public RelayCommand PickPrimaryColorCommand { get; }

    public void Reload()
    {
        _loading = true;
        try
        {
            var setup = _store.Current.ExamSetup.Clone();
            setup.Normalize();
            ZhCopy.Load(setup.ZhHant);
            EnCopy.Load(setup.En);
            DefaultLanguage = setup.DefaultLanguage;
            ThemePreset = PortalTheme.FindPreset(setup.Theme.Preset)?.Id ?? "ocean";
            PrimaryColor = setup.Theme.PrimaryColor;
            UploadOpenOnStart = setup.Upload.OpenOnStart;
            AllowMultipleFiles = setup.Upload.AllowMultipleFiles;
            MaxFilesText = setup.Upload.MaxFilesPerSubmission.ToString();

            Fields.Clear();
            foreach (var key in StudentFieldKeys.Ordered)
            {
                var setting = setup.Field(key);
                Fields.Add(new FieldOptionViewModel(
                    key,
                    setting?.Enabled ?? false,
                    setting?.Required ?? false,
                    OnFieldsChanged));
            }

            FileNameRuleEnabled = setup.FileNameRule.Enabled;
            FileNameTemplate = setup.FileNameRule.Template;
            StatusMessage = string.Empty;
            IsError = false;
        }
        finally
        {
            _loading = false;
        }

        RebuildRuleTokens();
        UpdateThemePreview();
        UpdateRulePreview();
        OnPropertyChanged(nameof(MultiFileHint));
        UpdateServerState();
    }

    public void UpdateServerState()
    {
        IsEditable = !_isServerRunning();
    }

    private void OnFieldsChanged()
    {
        if (_loading)
        {
            return;
        }

        RebuildRuleTokens();
        UpdateRulePreview();
    }

    private void RebuildRuleTokens()
    {
        RuleTokens.Clear();
        foreach (var field in Fields.Where(field => field.Enabled))
        {
            RuleTokens.Add(new RuleTokenOption(field.Key, "{" + field.Key + "}", field.Label));
        }
    }

    private void InsertToken(object? parameter)
    {
        if (!IsEditable || parameter is not RuleTokenOption token)
        {
            return;
        }

        var current = FileNameTemplate;
        var needsSeparator = current.Length > 0
            && !current.EndsWith('_')
            && !current.EndsWith('-')
            && !current.EndsWith(' ')
            && !current.EndsWith('*');
        FileNameTemplate = current + (needsSeparator ? "_" : string.Empty) + token.Token;
    }

    private ExamSetup BuildSetup(out int maxFiles)
    {
        maxFiles = 5;
        int.TryParse(MaxFilesText.Trim(), out maxFiles);
        return new ExamSetup
        {
            DefaultLanguage = DefaultLanguage,
            Theme = new ThemeSettings
            {
                Preset = ThemePreset,
                PrimaryColor = PrimaryColor.Trim()
            },
            ZhHant = ZhCopy.ToPortalCopy(),
            En = EnCopy.ToPortalCopy(),
            Upload = new UploadPolicy
            {
                OpenOnStart = UploadOpenOnStart,
                AllowMultipleFiles = AllowMultipleFiles,
                MaxFilesPerSubmission = maxFiles
            },
            Fields = Fields
                .Select(field => new StudentFieldSetting
                {
                    Key = field.Key,
                    Enabled = field.Enabled,
                    Required = field.Required
                })
                .ToList(),
            FileNameRule = new FileNameRuleSettings
            {
                Enabled = FileNameRuleEnabled,
                Template = FileNameTemplate.Trim()
            }
        };
    }

    private async Task SaveAsync()
    {
        if (!IsEditable)
        {
            SetStatus(LockMessage, isError: true);
            return;
        }

        if (!int.TryParse(MaxFilesText.Trim(), out _))
        {
            SetStatus("每次最多檔案數必須是數字。", isError: true);
            return;
        }

        var settings = _store.Current.Clone();
        settings.ExamSetup = BuildSetup(out _);
        settings.Normalize();

        // Saving the exam setup must not depend on system settings such as the shared folder,
        // which may be configured separately on a fresh installation.
        var errors = SettingsValidator.ValidateExamSetup(settings);
        if (errors.Count > 0)
        {
            SetStatus(string.Join(Environment.NewLine, errors), isError: true);
            return;
        }

        try
        {
            await _store.SaveAsync(settings);
            SetStatus("考前設定已儲存，將於下次啟動服務時套用。", isError: false);
            Saved?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            SetStatus("儲存考前設定失敗：" + ex.Message, isError: true);
        }
    }

    private void PickPrimaryColor()
    {
        if (!IsEditable)
        {
            return;
        }

        var initialHex = ResolveInitialColorHex();
        try
        {
            var picked = _colorPicker.PickColor(initialHex);
            if (!string.IsNullOrWhiteSpace(picked))
            {
                PrimaryColor = picked;
            }
        }
        catch (Exception ex)
        {
            _onError(ex);
        }
    }

    private string ResolveInitialColorHex()
    {
        if (PortalTheme.TryNormalizeHex(PrimaryColor, out var normalized))
        {
            return normalized;
        }

        var theme = new ThemeSettings { Preset = ThemePreset, PrimaryColor = string.Empty };
        if (PortalTheme.TryBuild(theme, out var palette, out _))
        {
            return palette.Primary;
        }

        return PortalTheme.BuildOrDefault(theme).Primary;
    }

    private void Preview()
    {
        if (!_isServerRunning())
        {
            SetStatus("請先回到儀表板啟動服務，再預覽首頁。", isError: true);
            return;
        }

        var url = _getLocalUrl();
        if (string.IsNullOrWhiteSpace(url))
        {
            SetStatus("目前沒有可用的本機網址。", isError: true);
            return;
        }

        try
        {
            _shell.OpenUrl(url);
        }
        catch (Exception ex)
        {
            _onError(ex);
        }
    }

    private void UpdateThemePreview()
    {
        var theme = new ThemeSettings { Preset = ThemePreset, PrimaryColor = PrimaryColor };
        if (!PortalTheme.TryBuild(theme, out var palette, out var errorKey))
        {
            ThemeError = errorKey switch
            {
                "theme.presetUnknown" => "主題預設不存在。",
                "theme.colorInvalid" => "主色格式不正確，請輸入 #RRGGBB（例如 #2563eb），或留空使用預設主色。",
                _ => "主題設定不正確。"
            };
            palette = PortalTheme.BuildOrDefault(new ThemeSettings { Preset = "ocean" });
        }
        else
        {
            ThemeError = string.Empty;
        }

        PrimaryPreviewBrush = ToBrush(palette.Primary);
        PrimarySoftPreviewBrush = ToBrush(palette.PrimarySoft);
        BackgroundPreviewBrush = ToBrush(palette.Background);
        SurfacePreviewBrush = ToBrush(palette.Surface);
        TextPreviewBrush = ToBrush(palette.Text);
        var preset = PortalTheme.FindPreset(palette.PresetId) ?? PortalTheme.Presets[0];
        ThemeSummary = $"{PortalTheme.PresetDisplayName(preset, PortalLanguages.ZhHant)} · 按鈕主色 {palette.Primary} · 背景 {palette.Background}";
    }

    private void UpdateRulePreview()
    {
        if (!FileNameRuleEnabled)
        {
            RulePreviewText = "尚未啟用檔名規則；學生可用任意支援的檔名上傳。";
            RulePreviewBrush = Brushes.SlateGray;
            return;
        }

        var setup = BuildSetup(out _);
        var error = UploadFileNameRule.Validate(FileNameTemplate, setup);
        if (error != FileNameRuleError.None)
        {
            RulePreviewText = DescribeRuleError(error, FileNameTemplate, setup);
            RulePreviewBrush = new SolidColorBrush(Color.FromRgb(185, 28, 28));
            return;
        }

        if (!UploadFileNameRule.TryCreate(FileNameTemplate, setup, out var rule, out _) || rule is null)
        {
            RulePreviewText = "檔名規則設定無效。";
            RulePreviewBrush = new SolidColorBrush(Color.FromRgb(185, 28, 28));
            return;
        }

        var samples = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [StudentFieldKeys.Name] = "王小明",
            [StudentFieldKeys.StudentId] = "112001",
            [StudentFieldKeys.SeatNo] = "12",
            [StudentFieldKeys.Department] = "資工系",
            [StudentFieldKeys.ClassName] = "資工一"
        };
        var example = rule.BuildExample(samples, ".pdf");
        var text = $"格式：{rule.Describe(PortalLanguages.ZhHant)}；範例：{example}";
        if (rule.HasWildcard)
        {
            text += "（* 代表任意文字）";
        }

        RulePreviewText = text;
        RulePreviewBrush = new SolidColorBrush(Color.FromRgb(21, 128, 61));
    }

    private static string DescribeRuleError(FileNameRuleError error, string template, ExamSetup setup)
    {
        switch (error)
        {
            case FileNameRuleError.Empty:
                return "已啟用檔名規則，請輸入命名格式或按下方按鈕加入欄位。";
            case FileNameRuleError.TooLong:
                return $"檔名規則不可超過 {UploadFileNameRule.MaxTemplateLength} 個字元。";
            case FileNameRuleError.InvalidCharacter:
                return "檔名規則含有不允許的字元（不可使用 < > : \" / \\ | ?）。";
            case FileNameRuleError.UnknownToken:
            case FileNameRuleError.NoFieldToken:
                return "檔名規則需包含起碼一個有效的欄位代碼，請用下方按鈕加入欄位。";
            case FileNameRuleError.FieldDisabled:
                return $"規則使用的「{FindFieldLabel(template, setup, requireEnabled: true)}」欄位尚未啟用。";
            case FileNameRuleError.FieldNotRequired:
                return $"規則使用的「{FindFieldLabel(template, setup, requireEnabled: false)}」欄位必須設為必填。";
            case FileNameRuleError.TooManyWildcards:
                return $"檔名規則最多可使用 {UploadFileNameRule.MaxWildcards} 個 *。";
            case FileNameRuleError.AdjacentWildcards:
                return "檔名規則不可有連續的 **。";
            default:
                return "檔名規則設定無效。";
        }
    }

    private static string FindFieldLabel(string template, ExamSetup setup, bool requireEnabled)
    {
        foreach (var key in StudentFieldKeys.Ordered)
        {
            if (!template.Contains("{" + key + "}", StringComparison.Ordinal))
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

    private static Brush ToBrush(string hex)
    {
        var color = (Color)ColorConverter.ConvertFromString(hex);
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private void SetStatus(string message, bool isError)
    {
        StatusMessage = message;
        IsError = isError;
    }
}
