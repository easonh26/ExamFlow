using System.Collections.ObjectModel;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;

namespace quiz_sys.ViewModels;

using quiz_sys.Infrastructure;
using quiz_sys.Services;

using QuizSys.Core.Infrastructure;
using QuizSys.Core.Models;
using QuizSys.Core.Services;

public sealed class NavigationItem
{
    public NavigationItem(string title, object page)
    {
        Title = title;
        Page = page;
    }

    public string Title { get; }
    public object Page { get; }
}

public sealed class MainViewModel : ObservableObject, IAsyncDisposable
{
    private readonly SettingsStore _settings;
    private readonly WebServerService _server;
    private readonly SharedFolderService _sharedFiles;
    private readonly UploadService _uploads;
    private readonly ActivityLogService _log;
    private readonly PowerKeepAwakeService _power;
    private readonly ShellService _shell;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _timer;
    private readonly string _logDirectory;
    private readonly NavigationItem _navDashboard;
    private readonly NavigationItem _navSharedFiles;
    private readonly NavigationItem _navUploads;
    private readonly NavigationItem _navDistribution;
    private readonly NavigationItem _navExamSetup;
    private readonly NavigationItem _navSettings;

    private int _selectedNavIndex;
    private object _currentPage;
    private bool _isRunning;
    private bool _isBusy;
    private bool _isUploadsOpen;
    private int _tick;
    private int _sharedFileCount;
    private long _sharedTotalBytes;
    private int _downloadCount;
    private int _uploadCount;
    private string _uptimeText = "—";
    private string _primaryUrlText = "尚未啟動";
    private string _setupSummaryText = string.Empty;
    private string _setupWarningText = string.Empty;
    private bool _refreshingStats;

    public MainViewModel(
        SettingsStore settings,
        WebServerService server,
        SharedFolderService sharedFiles,
        UploadService uploads,
        ActivityLogService log,
        PowerKeepAwakeService power,
        ShellService shell,
        FolderPickerService folderPicker,
        FilePickerService filePicker,
        ColorPickerService colorPicker,
        FirewallService firewall,
        DistributionService distributionService,
        RosterImportService rosterImportService,
        SettingsTransferService settingsTransferService,
        string logDirectory)
    {
        _settings = settings;
        _server = server;
        _sharedFiles = sharedFiles;
        _uploads = uploads;
        _log = log;
        _power = power;
        _shell = shell;
        _dispatcher = Dispatcher.CurrentDispatcher;
        _logDirectory = logDirectory;
        _currentPage = this;

        SharedFiles = new SharedFilesViewModel(settings, sharedFiles, shell, HandleError);
        Uploads = new UploadsViewModel(settings, uploads, shell, HandleError);
        ExamSetup = new ExamSetupViewModel(
            settings,
            shell,
            colorPicker,
            () => IsRunning,
            () => Urls.FirstOrDefault(url => url.IsPrimary)?.Url
                ?? Urls.FirstOrDefault()?.Url,
            HandleError);
        Settings = new SettingsViewModel(
            settings,
            folderPicker,
            filePicker,
            shell,
            firewall,
            settingsTransferService,
            () => IsRunning,
            HandleError);
        Distribution = new DistributionViewModel(
            settings,
            distributionService,
            rosterImportService,
            filePicker,
            folderPicker,
            shell,
            () => IsRunning,
            HandleError);

        _navDashboard = new NavigationItem("儀表板", this);
        _navSharedFiles = new NavigationItem("分享檔案", SharedFiles);
        _navUploads = new NavigationItem("上傳答案", Uploads);
        _navDistribution = new NavigationItem("批改分發", Distribution);
        _navExamSetup = new NavigationItem("考前設定", ExamSetup);
        _navSettings = new NavigationItem("系統設定", Settings);
        NavItems =
        [
            _navDashboard,
            _navSharedFiles,
            _navUploads,
            _navDistribution,
            _navExamSetup,
            _navSettings
        ];

        StartServerCommand = new AsyncRelayCommand(
            StartServerAsync,
            () => !IsRunning && !IsBusy,
            HandleError);
        StopServerCommand = new AsyncRelayCommand(
            StopServerAsync,
            () => IsRunning && !IsBusy,
            HandleError);
        ToggleUploadsCommand = new RelayCommand(
            ToggleUploads,
            () => IsRunning && _server.IsUploadConfigured && !IsBusy);
        RefreshCommand = new AsyncRelayCommand(RefreshAllAsync, onError: HandleError);
        CopyUrlCommand = new RelayCommand(CopyUrl);
        OpenUrlCommand = new RelayCommand(OpenUrl);
        OpenSharedFolderCommand = new RelayCommand(() => OpenFolder(_settings.Current.SharedFolder));
        OpenUploadFolderCommand = new RelayCommand(() => OpenFolder(_settings.Current.UploadFolder));
        OpenLogFolderCommand = new RelayCommand(() => OpenFolder(_logDirectory));
        ClearActivityCommand = new RelayCommand(ClearActivity);
        ShowDashboardCommand = new RelayCommand(() => SelectPage(_navDashboard));
        ShowSharedFilesCommand = new RelayCommand(() => SelectPage(_navSharedFiles));
        ShowUploadsCommand = new RelayCommand(() => SelectPage(_navUploads));
        ShowDistributionCommand = new RelayCommand(() => SelectPage(_navDistribution));
        ShowExamSetupCommand = new RelayCommand(() => SelectPage(_navExamSetup));
        ShowSettingsCommand = new RelayCommand(() => SelectPage(_navSettings));

        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _timer.Tick += OnTimerTick;

        VersionText = "版本 " + (Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0");
    }

    public IReadOnlyList<NavigationItem> NavItems { get; }

    public SharedFilesViewModel SharedFiles { get; }
    public UploadsViewModel Uploads { get; }
    public DistributionViewModel Distribution { get; }
    public ExamSetupViewModel ExamSetup { get; }
    public SettingsViewModel Settings { get; }

    public ObservableCollection<ServerUrl> Urls { get; } = new();
    public ObservableCollection<ActivityLogEntry> RecentActivities { get; } = new();

    public string VersionText { get; }

    public int SelectedNavIndex
    {
        get => _selectedNavIndex;
        set
        {
            if (!SetProperty(ref _selectedNavIndex, value))
            {
                return;
            }

            if (value >= 0 && value < NavItems.Count)
            {
                NavigateTo(NavItems[value].Page);
            }
        }
    }

    public object CurrentPage
    {
        get => _currentPage;
        private set => SetProperty(ref _currentPage, value);
    }

    public bool IsRunning
    {
        get => _isRunning;
        private set
        {
            if (!SetProperty(ref _isRunning, value))
            {
                RefreshUploadState();
                return;
            }

            OnPropertyChanged(nameof(StatusText));
            OnPropertyChanged(nameof(StatusDetail));
            OnPropertyChanged(nameof(IsStopped));
            OnPropertyChanged(nameof(ShowUploadToggle));
            RefreshUploadState();
            Settings.UpdateServerState();
            ExamSetup.UpdateServerState();
            Distribution.RefreshServerState();
            RaiseCommandStates();
        }
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (!SetProperty(ref _isBusy, value))
            {
                return;
            }

            OnPropertyChanged(nameof(StatusText));
            OnPropertyChanged(nameof(StatusDetail));
            OnPropertyChanged(nameof(IsStopped));
            RaiseCommandStates();
        }
    }

    public bool IsStopped => !IsRunning && !IsBusy;

    public string StatusText => IsBusy
        ? "正在處理…"
        : IsRunning ? "服務運作中" : "服務已停止";

    public string StatusDetail => IsRunning
        ? $"已運作 {UptimeText}"
        : "完成考前設定後，按「啟動服務」開始。";

    public string UptimeText
    {
        get => _uptimeText;
        private set
        {
            if (SetProperty(ref _uptimeText, value))
            {
                OnPropertyChanged(nameof(StatusDetail));
            }
        }
    }

    public bool ShowUploadToggle => IsRunning && _server.IsUploadConfigured;

    public bool IsUploadsOpen
    {
        get => _isUploadsOpen;
        private set
        {
            if (SetProperty(ref _isUploadsOpen, value))
            {
                OnPropertyChanged(nameof(UploadStatusText));
                OnPropertyChanged(nameof(UploadToggleText));
            }
        }
    }

    public string UploadStatusText => !IsRunning
        ? "尚未啟動"
        : !_server.IsUploadConfigured
            ? "本次考試未開放上傳"
            : IsUploadsOpen ? "目前開放上傳中" : "上傳已暫停";

    public string UploadToggleText => IsUploadsOpen ? "暫停上傳" : "恢復上傳";

    public string SharedFolderDisplay => _settings.Current.SharedFolder;
    public string UploadFolderDisplay => _settings.Current.UploadFolder;

    public int SharedFileCount
    {
        get => _sharedFileCount;
        private set
        {
            if (SetProperty(ref _sharedFileCount, value))
            {
                OnPropertyChanged(nameof(SharedSummaryText));
            }
        }
    }

    public long SharedTotalBytes
    {
        get => _sharedTotalBytes;
        private set
        {
            if (SetProperty(ref _sharedTotalBytes, value))
            {
                OnPropertyChanged(nameof(SharedSummaryText));
            }
        }
    }

    public string SharedSummaryText =>
        $"{SharedFileCount} 個檔案 / {DisplayFormat.Bytes(SharedTotalBytes)}";

    public int DownloadCount
    {
        get => _downloadCount;
        private set => SetProperty(ref _downloadCount, value);
    }

    public int UploadCount
    {
        get => _uploadCount;
        private set => SetProperty(ref _uploadCount, value);
    }

    public bool HasUrls => Urls.Count > 0;

    public string PrimaryUrlText
    {
        get => _primaryUrlText;
        private set => SetProperty(ref _primaryUrlText, value);
    }

    public string SetupSummaryText
    {
        get => _setupSummaryText;
        private set => SetProperty(ref _setupSummaryText, value);
    }

    public string SetupWarningText
    {
        get => _setupWarningText;
        private set
        {
            if (SetProperty(ref _setupWarningText, value))
            {
                OnPropertyChanged(nameof(HasSetupWarning));
            }
        }
    }

    public bool HasSetupWarning => !string.IsNullOrWhiteSpace(SetupWarningText);

    public AsyncRelayCommand StartServerCommand { get; }
    public AsyncRelayCommand StopServerCommand { get; }
    public RelayCommand ToggleUploadsCommand { get; }
    public AsyncRelayCommand RefreshCommand { get; }
    public RelayCommand CopyUrlCommand { get; }
    public RelayCommand OpenUrlCommand { get; }
    public RelayCommand OpenSharedFolderCommand { get; }
    public RelayCommand OpenUploadFolderCommand { get; }
    public RelayCommand OpenLogFolderCommand { get; }
    public RelayCommand ClearActivityCommand { get; }
    public RelayCommand ShowDashboardCommand { get; }
    public RelayCommand ShowSharedFilesCommand { get; }
    public RelayCommand ShowUploadsCommand { get; }
    public RelayCommand ShowDistributionCommand { get; }
    public RelayCommand ShowExamSetupCommand { get; }
    public RelayCommand ShowSettingsCommand { get; }

    public void Initialize()
    {
        _log.EntryAdded += OnLogEntryAdded;
        _uploads.UploadSaved += OnUploadSaved;
        _server.StateChanged += OnServerStateChanged;
        Settings.Saved += OnSettingsSaved;
        ExamSetup.Saved += OnExamSetupSaved;

        foreach (var entry in _log.Recent.Reverse().Take(8))
        {
            RecentActivities.Add(entry);
        }

        RefreshUrls();
        UpdateSetupSummary();
        Settings.UpdateServerState();
        ExamSetup.UpdateServerState();
        Distribution.RefreshServerState();
        _ = RefreshStatsAsync();
    }

    public async Task StartIfAutoAsync()
    {
        if (_settings.Current.AutoStartServer && !IsRunning)
        {
            await StartServerAsync();
        }
    }

    public async Task StopForShutdownAsync()
    {
        if (IsRunning)
        {
            await StopServerAsync();
        }
        else
        {
            _power.Disable();
            _timer.Stop();
        }
    }

    public void Shutdown()
    {
        _timer.Stop();
        _power.Disable();
        _log.EntryAdded -= OnLogEntryAdded;
        _uploads.UploadSaved -= OnUploadSaved;
        _server.StateChanged -= OnServerStateChanged;
        Settings.Saved -= OnSettingsSaved;
        ExamSetup.Saved -= OnExamSetupSaved;
    }

    public async ValueTask DisposeAsync()
    {
        Shutdown();
        await _server.DisposeAsync();
    }

    private void SelectPage(NavigationItem item)
    {
        var index = -1;
        for (var i = 0; i < NavItems.Count; i++)
        {
            if (ReferenceEquals(NavItems[i], item))
            {
                index = i;
                break;
            }
        }

        if (index >= 0)
        {
            var alreadySelected = _selectedNavIndex == index;
            SelectedNavIndex = index;
            if (alreadySelected && ReferenceEquals(CurrentPage, item.Page))
            {
                NavigateTo(item.Page);
            }
        }
    }

    private void NavigateTo(object page)
    {
        CurrentPage = page;

        if (ReferenceEquals(page, this))
        {
            _ = RefreshStatsAsync();
            UpdateSetupSummary();
        }
        else if (ReferenceEquals(page, SharedFiles))
        {
            _ = SharedFiles.RefreshAsync();
        }
        else if (ReferenceEquals(page, Uploads))
        {
            _ = Uploads.RefreshAsync();
        }
        else if (ReferenceEquals(page, Distribution))
        {
            _ = Distribution.RefreshAsync();
        }
        else if (ReferenceEquals(page, ExamSetup))
        {
            ExamSetup.Reload();
        }
        else if (ReferenceEquals(page, Settings))
        {
            Settings.Reload();
        }
    }

    private async Task StartServerAsync()
    {
        if (IsRunning || IsBusy)
        {
            return;
        }

        var settings = _settings.Current;
        if (!string.IsNullOrWhiteSpace(settings.UploadFolder))
        {
            try
            {
                Directory.CreateDirectory(settings.UploadFolder);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "無法建立上傳資料夾：" + ex.Message,
                    "ExamFlow",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                SelectPage(_navSettings);
                return;
            }
        }

        var errors = SettingsValidator.Validate(settings);
        if (errors.Count > 0)
        {
            MessageBox.Show(
                "無法啟動服務：" + Environment.NewLine + string.Join(Environment.NewLine, errors),
                "ExamFlow",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            var examKeys = new[]
            {
                "欄位", "檔名", "主題", "主色", "標題", "副標題", "公告", "品牌", "標誌", "眉標", "頁尾", "語言", "檔案上限"
            };
            SelectPage(errors.Any(error => examKeys.Any(key => error.Contains(key, StringComparison.Ordinal)))
                ? _navExamSetup
                : _navSettings);
            return;
        }

        IsBusy = true;
        try
        {
            await _server.StartAsync();
            IsRunning = true;
            _tick = 0;
            UptimeText = "00:00";
            RefreshUrls();
            RefreshUploadState();
            if (settings.PreventSleep)
            {
                _power.Enable();
            }

            _timer.Start();
            await RefreshStatsAsync();
        }
        catch (WebServerStartException ex)
        {
            IsRunning = false;
            MessageBox.Show(ex.Message, "無法啟動服務", MessageBoxButton.OK, MessageBoxImage.Warning);
            _log.Add("服務", ex.Message, false);
        }
        catch (Exception ex)
        {
            IsRunning = false;
            HandleError(ex);
        }
        finally
        {
            IsBusy = false;
            RefreshUploadState();
        }
    }

    private async Task StopServerAsync()
    {
        if (!IsRunning || IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            await _server.StopAsync();
            IsRunning = false;
            UptimeText = "—";
            Urls.Clear();
            PrimaryUrlText = "尚未啟動";
            OnPropertyChanged(nameof(HasUrls));
            _power.Disable();
            _timer.Stop();
        }
        catch (Exception ex)
        {
            HandleError(ex);
        }
        finally
        {
            IsBusy = false;
            RefreshUploadState();
        }
    }

    private void ToggleUploads()
    {
        if (!IsRunning || !_server.IsUploadConfigured || IsBusy)
        {
            return;
        }

        _server.SetUploadsOpen(!_server.IsUploadsOpen);
        RefreshUploadState();
    }

    private void RefreshUploadState()
    {
        IsUploadsOpen = IsRunning && _server.IsUploadConfigured && _server.IsUploadsOpen;
        OnPropertyChanged(nameof(ShowUploadToggle));
        OnPropertyChanged(nameof(UploadStatusText));
        OnPropertyChanged(nameof(UploadToggleText));
        ToggleUploadsCommand.RaiseCanExecuteChanged();
    }

    private void UpdateSetupSummary()
    {
        var settings = _settings.Current;
        var setup = settings.ExamSetup;
        var language = PortalLanguages.Normalize(setup.DefaultLanguage);
        var copy = PortalCopyResolver.Resolve(setup, language, Environment.MachineName);
        var fields = setup.Fields
            .Where(field => field.Enabled)
            .Select(field => PortalStrings.FieldLabel(PortalLanguages.ZhHant, field.Key) + (field.Required ? "（必填）" : "（選填）"))
            .ToList();
        var fieldText = fields.Count == 0 ? "未收集學生資料（無法使用批改分發）" : string.Join("、", fields);
        var uploadText = !setup.Upload.OpenOnStart
            ? "不開放上傳"
            : setup.Upload.AllowMultipleFiles
                ? $"開放，每次最多 {setup.Upload.EffectiveMaxFiles} 個檔案"
                : "開放，一次一個檔案";
        var ruleText = "關閉";
        if (setup.FileNameRule.Enabled)
        {
            ruleText = UploadFileNameRule.TryCreate(setup.FileNameRule.Template, setup, out var rule, out _) && rule is not null
                ? $"啟用（{rule.Describe(PortalLanguages.ZhHant)}）"
                : "啟用（設定有誤）";
        }

        var theme = PortalTheme.FindPreset(setup.Theme.Preset);
        SetupSummaryText =
            $"品牌：{copy.BrandName} · 預設語言：{(language == PortalLanguages.En ? "English" : "繁體中文")} · 主題：{theme?.NameZh ?? setup.Theme.Preset}"
            + Environment.NewLine
            + $"學生欄位：{fieldText}"
            + Environment.NewLine
            + $"上傳：{uploadText} · 檔名規則：{ruleText}";
        SetupWarningText = string.Join(Environment.NewLine, SettingsValidator.GetWarnings(settings));
    }

    private async Task RefreshAllAsync()
    {
        RefreshUrls();
        UpdateSetupSummary();
        await RefreshStatsAsync();
        await SharedFiles.RefreshAsync();
        await Uploads.RefreshAsync();
        await Distribution.RefreshAsync();
    }

    private async Task RefreshStatsAsync()
    {
        if (_refreshingStats)
        {
            return;
        }

        _refreshingStats = true;
        try
        {
            var files = await Task.Run(() => _sharedFiles.GetFiles());
            var uploads = await Task.Run(() => _uploads.ListUploadedFiles());
            SharedFileCount = files.Files.Count;
            SharedTotalBytes = files.TotalBytes;
            DownloadCount = _sharedFiles.TotalDownloads;
            UploadCount = uploads.Count;
        }
        catch (Exception ex)
        {
            _log.Add("錯誤", "更新統計失敗：" + ex.Message, false);
        }
        finally
        {
            _refreshingStats = false;
        }
    }

    private void RefreshUrls()
    {
        var urls = _server.GetUrls();
        Urls.Clear();
        foreach (var url in urls)
        {
            Urls.Add(url);
        }

        PrimaryUrlText = Urls.FirstOrDefault(url => url.IsPrimary)?.Url
            ?? Urls.FirstOrDefault()?.Url
            ?? "尚未啟動";
        OnPropertyChanged(nameof(HasUrls));
    }

    private void OnTimerTick(object? sender, EventArgs e)
    {
        if (!IsRunning)
        {
            return;
        }

        if (_server.StartedAt is { } startedAt)
        {
            UptimeText = DisplayFormat.Duration(DateTimeOffset.Now - startedAt);
        }

        _tick++;
        if (_tick % 5 == 0)
        {
            RefreshUrls();
        }

        if (_tick % 10 == 0)
        {
            _ = RefreshStatsAsync();
        }
    }

    private void OnLogEntryAdded(object? sender, ActivityLogEntry entry)
    {
        if (_dispatcher.CheckAccess())
        {
            AddActivity(entry);
        }
        else
        {
            _dispatcher.BeginInvoke(new Action(() => AddActivity(entry)));
        }
    }

    private void AddActivity(ActivityLogEntry entry)
    {
        RecentActivities.Insert(0, entry);
        while (RecentActivities.Count > 8)
        {
            RecentActivities.RemoveAt(RecentActivities.Count - 1);
        }

        if (entry.Category == "下載")
        {
            DownloadCount = _sharedFiles.TotalDownloads;
        }
    }

    private void OnUploadSaved(object? sender, UploadResult result)
    {
        _dispatcher.BeginInvoke(new Action(() =>
        {
            UploadCount = _uploads.ListUploadedFiles().Count;
            _ = Uploads.RefreshAsync();
            _ = RefreshStatsAsync();
        }));
    }

    private void OnServerStateChanged(object? sender, EventArgs e)
    {
        if (_dispatcher.CheckAccess())
        {
            IsRunning = _server.IsRunning;
        }
        else
        {
            _dispatcher.BeginInvoke(new Action(() => IsRunning = _server.IsRunning));
        }
    }

    private async void OnSettingsSaved(object? sender, EventArgs e)
    {
        try
        {
            OnPropertyChanged(nameof(SharedFolderDisplay));
            OnPropertyChanged(nameof(UploadFolderDisplay));
            UpdateSetupSummary();
            await SharedFiles.RefreshAsync();
            await Uploads.RefreshAsync();
            RefreshUrls();
            await RefreshStatsAsync();
        }
        catch (Exception ex)
        {
            HandleError(ex);
        }
    }

    private void OnExamSetupSaved(object? sender, EventArgs e)
    {
        UpdateSetupSummary();
    }

    private void CopyUrl(object? parameter)
    {
        var url = parameter as ServerUrl;
        var text = url?.Url ?? PrimaryUrlText;
        if (string.IsNullOrWhiteSpace(text) || text == "尚未啟動")
        {
            return;
        }

        try
        {
            Clipboard.SetText(text);
        }
        catch (Exception ex)
        {
            HandleError(ex);
        }
    }

    private void OpenUrl(object? parameter)
    {
        var url = parameter as ServerUrl;
        var text = url?.Url ?? PrimaryUrlText;
        if (string.IsNullOrWhiteSpace(text) || text == "尚未啟動")
        {
            return;
        }

        try
        {
            _shell.OpenUrl(text);
        }
        catch (Exception ex)
        {
            HandleError(ex);
        }
    }

    private void OpenFolder(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            MessageBox.Show("尚未設定資料夾。", "ExamFlow", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            _shell.OpenFolder(path);
        }
        catch (Exception ex)
        {
            HandleError(ex);
        }
    }

    private void ClearActivity()
    {
        _log.Clear();
        RecentActivities.Clear();
    }

    private void RaiseCommandStates()
    {
        StartServerCommand.RaiseCanExecuteChanged();
        StopServerCommand.RaiseCanExecuteChanged();
        ToggleUploadsCommand.RaiseCanExecuteChanged();
    }

    private void HandleError(Exception ex)
    {
        _log.Add("錯誤", ex.Message, false);
        MessageBox.Show(ex.Message, "ExamFlow", MessageBoxButton.OK, MessageBoxImage.Warning);
    }
}
