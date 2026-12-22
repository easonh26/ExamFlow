using System.Collections.ObjectModel;
using System.IO;

namespace quiz_sys.ViewModels;

using quiz_sys.Infrastructure;
using quiz_sys.Services;

using QuizSys.Core.Infrastructure;
using QuizSys.Core.Models;
using QuizSys.Core.Services;

public sealed record RosterColumnOption(int Index, string DisplayName);

public sealed record HeaderRowOption(int Index, string DisplayName);

public sealed class MatchKeyViewModel : ObservableObject
{
    private readonly Action _changed;
    private bool _isAvailable;
    private bool _isSelected;

    public MatchKeyViewModel(string key, string label, Action changed)
    {
        Key = key;
        Label = label;
        _changed = changed;
    }

    public string Key { get; }
    public string Label { get; }

    public bool IsAvailable
    {
        get => _isAvailable;
        private set
        {
            if (SetProperty(ref _isAvailable, value))
            {
                OnPropertyChanged(nameof(CanSelect));
            }
        }
    }

    public bool CanSelect => IsAvailable;

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (value && !IsAvailable)
            {
                return;
            }

            if (SetProperty(ref _isSelected, value))
            {
                _changed();
            }
        }
    }

    public void UpdateAvailability(bool available)
    {
        IsAvailable = available;
        if (!available && _isSelected)
        {
            _isSelected = false;
            OnPropertyChanged(nameof(IsSelected));
        }
    }

    public void SelectSilently(bool selected)
    {
        _isSelected = selected && IsAvailable;
        OnPropertyChanged(nameof(IsSelected));
    }
}

public sealed class DistributionPreviewRow
{
    public string Status { get; init; } = string.Empty;
    public string Ta { get; init; } = string.Empty;
    public string Student { get; init; } = string.Empty;
    public string FileName { get; init; } = string.Empty;
    public string Target { get; init; } = string.Empty;
}

public sealed class DistributionViewModel : ObservableObject
{
    private const int PreviewRowLimit = 200;

    private readonly ISettingsProvider _settings;
    private readonly DistributionService _distribution;
    private readonly RosterImportService _rosterService;
    private readonly FilePickerService _filePicker;
    private readonly FolderPickerService _folderPicker;
    private readonly ShellService _shell;
    private readonly Func<bool> _isServerRunning;
    private readonly Action<Exception> _onError;

    private bool _loading;
    private bool _suppressMatchChanges;
    private bool _isBusy;
    private bool _isServerRunningState;
    private RosterWorkbook? _workbook;
    private RosterTable? _table;
    private DistributionPlan? _plan;

    private string _rosterPath = string.Empty;
    private string _rosterInfo = "尚未匯入名單";
    private string _rosterError = string.Empty;
    private string _selectedCsvEncoding = RosterCsvEncodings.Auto;
    private HeaderRowOption? _selectedHeaderRow;
    private RosterColumnOption? _taColumn;
    private RosterColumnOption? _nameColumn;
    private RosterColumnOption? _studentIdColumn;
    private RosterColumnOption? _seatNoColumn;
    private RosterColumnOption? _departmentColumn;
    private RosterColumnOption? _classNameColumn;
    private string _outputFolder = string.Empty;
    private string _summaryText = "請先匯入名單檔案並選擇標題列。";
    private string _errorsText = string.Empty;
    private string _warningsText = string.Empty;
    private string _previewNote = string.Empty;
    private string _resultText = string.Empty;
    private bool _resultIsError;
    private string _lastRunDirectory = string.Empty;
    private string _lastReportPath = string.Empty;

    public DistributionViewModel(
        ISettingsProvider settings,
        DistributionService distribution,
        RosterImportService rosterService,
        FilePickerService filePicker,
        FolderPickerService folderPicker,
        ShellService shell,
        Func<bool> isServerRunning,
        Action<Exception> onError)
    {
        _settings = settings;
        _distribution = distribution;
        _rosterService = rosterService;
        _filePicker = filePicker;
        _folderPicker = folderPicker;
        _shell = shell;
        _isServerRunning = isServerRunning;
        _onError = onError;

        EncodingOptions =
        [
            new OptionItem(RosterCsvEncodings.Auto, "自動偵測（UTF-8，失敗時嘗試 Big5）"),
            new OptionItem(RosterCsvEncodings.Utf8, "UTF-8"),
            new OptionItem(RosterCsvEncodings.Big5, "Big5（Excel 繁體中文 CSV）")
        ];

        var keyOrder = new[]
        {
            StudentFieldKeys.StudentId,
            StudentFieldKeys.Name,
            StudentFieldKeys.ClassName,
            StudentFieldKeys.Department,
            StudentFieldKeys.SeatNo
        };
        foreach (var key in keyOrder)
        {
            MatchKeys.Add(new MatchKeyViewModel(
                key,
                PortalStrings.FieldLabel(PortalLanguages.ZhHant, key),
                OnMatchKeysChanged));
        }

        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (string.IsNullOrWhiteSpace(documents))
        {
            documents = AppContext.BaseDirectory;
        }

        _outputFolder = Path.Combine(documents, "ExamFlow", "Distributions");

        PickRosterCommand = new AsyncRelayCommand(PickRosterAsync, () => !IsBusy, onError: _onError);
        BrowseOutputCommand = new RelayCommand(BrowseOutput, () => !IsBusy);
        RefreshPreviewCommand = new RelayCommand(OnRefreshPreview, () => !IsBusy);
        ExecuteCommand = new AsyncRelayCommand(
            ExecuteAsync,
            () => !IsBusy && !_isServerRunningState && _plan?.CanExecute == true,
            onError: _onError);
        OpenOutputFolderCommand = new RelayCommand(
            OpenOutputFolder,
            () => !string.IsNullOrWhiteSpace(LastRunDirectory) && Directory.Exists(LastRunDirectory));
        OpenReportCommand = new RelayCommand(
            OpenReport,
            () => !string.IsNullOrWhiteSpace(LastReportPath) && File.Exists(LastReportPath));

        RefreshServerState();
    }

    public ObservableCollection<RosterColumnOption> Columns { get; } = new();
    public ObservableCollection<HeaderRowOption> HeaderRows { get; } = new();
    public ObservableCollection<MatchKeyViewModel> MatchKeys { get; } = new();
    public ObservableCollection<DistributionPreviewRow> PreviewRows { get; } = new();
    public IReadOnlyList<OptionItem> EncodingOptions { get; }

    public bool HasRoster => _workbook is not null;
    public bool HasRosterError => !string.IsNullOrWhiteSpace(RosterError);
    public bool HasErrors => !string.IsNullOrWhiteSpace(ErrorsText);
    public bool HasWarnings => !string.IsNullOrWhiteSpace(WarningsText);
    public bool HasPreviewRows => PreviewRows.Count > 0;
    public bool HasPreviewNote => !string.IsNullOrWhiteSpace(PreviewNote);
    public bool HasResult => !string.IsNullOrWhiteSpace(ResultText);
    public bool ShowServerRunningWarning => IsServerRunning;
    public bool IsEditable => !IsBusy;

    public string RosterPath
    {
        get => _rosterPath;
        private set => SetProperty(ref _rosterPath, value);
    }

    public string RosterInfo
    {
        get => _rosterInfo;
        private set => SetProperty(ref _rosterInfo, value);
    }

    public string RosterError
    {
        get => _rosterError;
        private set
        {
            if (SetProperty(ref _rosterError, value))
            {
                OnPropertyChanged(nameof(HasRosterError));
            }
        }
    }

    public string SelectedCsvEncoding
    {
        get => _selectedCsvEncoding;
        set
        {
            if (!SetProperty(ref _selectedCsvEncoding, value) || _loading)
            {
                return;
            }

            if (!string.IsNullOrWhiteSpace(RosterPath)
                && string.Equals(Path.GetExtension(RosterPath), ".csv", StringComparison.OrdinalIgnoreCase)
                && !IsBusy)
            {
                _ = LoadRosterAsync(RosterPath, resetEncoding: false);
            }
        }
    }

    public HeaderRowOption? SelectedHeaderRow
    {
        get => _selectedHeaderRow;
        set
        {
            if (SetProperty(ref _selectedHeaderRow, value) && !_loading)
            {
                ApplyHeaderRow();
            }
        }
    }

    public RosterColumnOption? TaColumn
    {
        get => _taColumn;
        set
        {
            if (SetProperty(ref _taColumn, value))
            {
                OnMappingChanged();
            }
        }
    }

    public RosterColumnOption? NameColumn
    {
        get => _nameColumn;
        set
        {
            if (SetProperty(ref _nameColumn, value))
            {
                OnMappingChanged();
            }
        }
    }

    public RosterColumnOption? StudentIdColumn
    {
        get => _studentIdColumn;
        set
        {
            if (SetProperty(ref _studentIdColumn, value))
            {
                OnMappingChanged();
            }
        }
    }

    public RosterColumnOption? SeatNoColumn
    {
        get => _seatNoColumn;
        set
        {
            if (SetProperty(ref _seatNoColumn, value))
            {
                OnMappingChanged();
            }
        }
    }

    public RosterColumnOption? DepartmentColumn
    {
        get => _departmentColumn;
        set
        {
            if (SetProperty(ref _departmentColumn, value))
            {
                OnMappingChanged();
            }
        }
    }

    public RosterColumnOption? ClassNameColumn
    {
        get => _classNameColumn;
        set
        {
            if (SetProperty(ref _classNameColumn, value))
            {
                OnMappingChanged();
            }
        }
    }

    public string OutputFolder
    {
        get => _outputFolder;
        set
        {
            if (SetProperty(ref _outputFolder, value) && !_loading)
            {
                RebuildPlan();
            }
        }
    }

    public string SummaryText
    {
        get => _summaryText;
        private set => SetProperty(ref _summaryText, value);
    }

    public string ErrorsText
    {
        get => _errorsText;
        private set
        {
            if (SetProperty(ref _errorsText, value))
            {
                OnPropertyChanged(nameof(HasErrors));
            }
        }
    }

    public string WarningsText
    {
        get => _warningsText;
        private set
        {
            if (SetProperty(ref _warningsText, value))
            {
                OnPropertyChanged(nameof(HasWarnings));
            }
        }
    }

    public string PreviewNote
    {
        get => _previewNote;
        private set
        {
            if (SetProperty(ref _previewNote, value))
            {
                OnPropertyChanged(nameof(HasPreviewNote));
            }
        }
    }

    public string ResultText
    {
        get => _resultText;
        private set
        {
            if (SetProperty(ref _resultText, value))
            {
                OnPropertyChanged(nameof(HasResult));
            }
        }
    }

    public bool ResultIsError
    {
        get => _resultIsError;
        private set => SetProperty(ref _resultIsError, value);
    }

    public string LastRunDirectory
    {
        get => _lastRunDirectory;
        private set => SetProperty(ref _lastRunDirectory, value);
    }

    public string LastReportPath
    {
        get => _lastReportPath;
        private set => SetProperty(ref _lastReportPath, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                OnPropertyChanged(nameof(IsEditable));
                RaiseCommandStates();
            }
        }
    }

    public bool IsServerRunning
    {
        get => _isServerRunningState;
        private set
        {
            if (SetProperty(ref _isServerRunningState, value))
            {
                OnPropertyChanged(nameof(ShowServerRunningWarning));
                OnPropertyChanged(nameof(ServerRunningMessage));
            }
        }
    }

    public string ServerRunningMessage =>
        "服務正在運作中，為避免分發期間又有新上傳，請先回到儀表板停止服務再執行分發。";

    public AsyncRelayCommand PickRosterCommand { get; }
    public RelayCommand BrowseOutputCommand { get; }
    public RelayCommand RefreshPreviewCommand { get; }
    public AsyncRelayCommand ExecuteCommand { get; }
    public RelayCommand OpenOutputFolderCommand { get; }
    public RelayCommand OpenReportCommand { get; }

    public Task RefreshAsync()
    {
        RefreshServerState();
        if (_table is not null)
        {
            RebuildPlan();
        }

        return Task.CompletedTask;
    }

    public void RefreshServerState()
    {
        var running = _isServerRunning();
        if (IsServerRunning != running)
        {
            IsServerRunning = running;
        }

        RaiseCommandStates();
    }

    private async Task PickRosterAsync()
    {
        var path = _filePicker.PickFile(
            "選擇學生名單（含助教欄位）",
            "學生名單 (*.xlsx;*.csv)|*.xlsx;*.csv|Excel 活頁簿 (*.xlsx)|*.xlsx|CSV 名單 (*.csv)|*.csv",
            string.IsNullOrWhiteSpace(RosterPath) ? _settings.Current.UploadFolder : RosterPath);
        if (path is null)
        {
            return;
        }

        await LoadRosterAsync(path, resetEncoding: true);
    }

    private async Task LoadRosterAsync(string path, bool resetEncoding)
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        RosterError = string.Empty;
        ClearResult();
        try
        {
            var encoding = SelectedCsvEncoding;
            var workbook = await Task.Run(() => _rosterService.ReadFile(path, encoding));
            _workbook = workbook;
            _table = null;
            RosterPath = path;
            RosterInfo = $"{Path.GetFileName(path)} · {workbook.Rows.Count} 列非空白資料";
            RosterError = string.Empty;

            _loading = true;
            try
            {
                HeaderRows.Clear();
                var previewIndex = 0;
                foreach (var row in workbook.Rows)
                {
                    HeaderRows.Add(new HeaderRowOption(previewIndex, DescribeHeaderRow(row)));
                    previewIndex++;
                }

                var defaultHeader = SuggestHeaderIndex(workbook);
                _selectedHeaderRow = HeaderRows.ElementAtOrDefault(defaultHeader);
                OnPropertyChanged(nameof(SelectedHeaderRow));
            }
            finally
            {
                _loading = false;
            }

            ApplyHeaderRow();
        }
        catch (RosterImportException ex)
        {
            _workbook = null;
            _table = null;
            RosterPath = path;
            RosterInfo = "名單讀取失敗";
            ClearRosterView();
            RosterError = ex.Message;
            RebuildPlan();
        }
        catch (Exception ex)
        {
            _workbook = null;
            _table = null;
            ClearRosterView();
            RosterError = "讀取名單失敗：" + ex.Message;
            RebuildPlan();
        }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(HasRoster));
            RaiseCommandStates();
        }
    }

    private void ApplyHeaderRow()
    {
        if (_workbook is null || SelectedHeaderRow is null)
        {
            return;
        }

        try
        {
            var table = _rosterService.CreateTable(_workbook, SelectedHeaderRow.Index);
            _table = table;
            RosterError = string.Empty;
            RosterInfo = $"{Path.GetFileName(RosterPath)} · 第 {SelectedHeaderRow.Index + 1} 列為標題 · {table.Rows.Count} 列學生資料";
            BuildColumnsAndSuggest(table);
        }
        catch (RosterImportException ex)
        {
            _table = null;
            ClearColumns();
            RosterError = ex.Message;
        }

        OnPropertyChanged(nameof(HasRoster));
        RebuildPlan();
    }

    private void BuildColumnsAndSuggest(RosterTable table)
    {
        _loading = true;
        try
        {
            Columns.Clear();
            Columns.Add(new RosterColumnOption(-1, "（不使用）"));
            for (var column = 0; column < table.Headers.Count; column++)
            {
                var header = table.Headers[column].Trim();
                var display = header.Length > 0 ? header : "（空白標題）";
                Columns.Add(new RosterColumnOption(column, $"第 {column + 1} 欄：{display}"));
            }

            var suggestions = RosterImportService.SuggestColumns(table.Headers);
            TaColumn = FindColumn(suggestions, "ta");
            StudentIdColumn = FindColumn(suggestions, StudentFieldKeys.StudentId);
            NameColumn = FindColumn(suggestions, StudentFieldKeys.Name);
            SeatNoColumn = FindColumn(suggestions, StudentFieldKeys.SeatNo);
            DepartmentColumn = FindColumn(suggestions, StudentFieldKeys.Department);
            ClassNameColumn = FindColumn(suggestions, StudentFieldKeys.ClassName);
        }
        finally
        {
            _loading = false;
        }

        UpdateMatchAvailability(resetDefaults: true);
    }

    private RosterColumnOption FindColumn(IReadOnlyDictionary<string, int> suggestions, string key)
    {
        if (suggestions.TryGetValue(key, out var index))
        {
            var match = Columns.FirstOrDefault(column => column.Index == index);
            if (match is not null)
            {
                return match;
            }
        }

        return Columns[0];
    }

    private void ClearColumns()
    {
        _loading = true;
        try
        {
            Columns.Clear();
            Columns.Add(new RosterColumnOption(-1, "（不使用）"));
            TaColumn = Columns[0];
            StudentIdColumn = Columns[0];
            NameColumn = Columns[0];
            SeatNoColumn = Columns[0];
            DepartmentColumn = Columns[0];
            ClassNameColumn = Columns[0];
        }
        finally
        {
            _loading = false;
        }

        UpdateMatchAvailability(resetDefaults: true);
    }

    private void ClearRosterView()
    {
        _loading = true;
        try
        {
            HeaderRows.Clear();
            _selectedHeaderRow = null;
            OnPropertyChanged(nameof(SelectedHeaderRow));
        }
        finally
        {
            _loading = false;
        }

        ClearColumns();
        OnPropertyChanged(nameof(HasRoster));
    }

    private void OnMappingChanged()
    {
        if (_loading)
        {
            return;
        }

        UpdateMatchAvailability(resetDefaults: false);
        RebuildPlan();
    }

    private void UpdateMatchAvailability(bool resetDefaults)
    {
        if (_table is null)
        {
            UpdateKeys(available => false);
            return;
        }

        var setup = _settings.Current.ExamSetup;
        var fieldColumns = GetMappedColumns();
        var selectedBefore = MatchKeys.Where(key => key.IsSelected).Select(key => key.Key).ToHashSet(StringComparer.Ordinal);

        _suppressMatchChanges = true;
        try
        {
            foreach (var key in MatchKeys)
            {
                var enabled = setup.Field(key.Key)?.Enabled == true;
                var mapped = fieldColumns.TryGetValue(key.Key, out var column) && column >= 0 && column < _table.Headers.Count;
                key.UpdateAvailability(enabled && mapped);
            }

            if (resetDefaults || selectedBefore.Count == 0 || !MatchKeys.Any(key => key.IsSelected))
            {
                ApplyDefaultKeys();
            }
            else
            {
                foreach (var key in MatchKeys)
                {
                    key.SelectSilently(selectedBefore.Contains(key.Key));
                }
            }
        }
        finally
        {
            _suppressMatchChanges = false;
        }
    }

    private void UpdateKeys(Func<string, bool> available)
    {
        _suppressMatchChanges = true;
        try
        {
            foreach (var key in MatchKeys)
            {
                key.UpdateAvailability(available(key.Key));
            }
        }
        finally
        {
            _suppressMatchChanges = false;
        }
    }

    private void ApplyDefaultKeys()
    {
        var available = MatchKeys.Where(key => key.IsAvailable).Select(key => key.Key).ToHashSet(StringComparer.Ordinal);
        var chosen = new List<string>();
        if (available.Contains(StudentFieldKeys.StudentId))
        {
            chosen.Add(StudentFieldKeys.StudentId);
        }
        else if (available.Contains(StudentFieldKeys.Name) && available.Contains(StudentFieldKeys.ClassName))
        {
            chosen.Add(StudentFieldKeys.Name);
            chosen.Add(StudentFieldKeys.ClassName);
        }
        else if (available.Contains(StudentFieldKeys.Name) && available.Contains(StudentFieldKeys.Department))
        {
            chosen.Add(StudentFieldKeys.Name);
            chosen.Add(StudentFieldKeys.Department);
        }
        else if (available.Count > 0)
        {
            chosen.Add(available.First());
        }

        foreach (var key in MatchKeys)
        {
            key.SelectSilently(chosen.Contains(key.Key));
        }
    }

    private void OnMatchKeysChanged()
    {
        if (_suppressMatchChanges || _loading)
        {
            return;
        }

        RebuildPlan();
    }

    private Dictionary<string, int> GetMappedColumns()
    {
        var result = new Dictionary<string, int>(StringComparer.Ordinal);
        AddColumn(StudentFieldKeys.Name, NameColumn);
        AddColumn(StudentFieldKeys.StudentId, StudentIdColumn);
        AddColumn(StudentFieldKeys.SeatNo, SeatNoColumn);
        AddColumn(StudentFieldKeys.Department, DepartmentColumn);
        AddColumn(StudentFieldKeys.ClassName, ClassNameColumn);
        return result;

        void AddColumn(string key, RosterColumnOption? option)
        {
            if (option is not null && option.Index >= 0)
            {
                result[key] = option.Index;
            }
        }
    }

    private void RebuildPlan()
    {
        var running = _isServerRunning();
        if (IsServerRunning != running)
        {
            IsServerRunning = running;
        }

        if (_table is null)
        {
            _plan = null;
            ErrorsText = string.Empty;
            WarningsText = string.Empty;
            PreviewRows.Clear();
            PreviewNote = string.Empty;
            SummaryText = "請先匯入名單檔案並選擇標題列。";
            OnPropertyChanged(nameof(HasPreviewRows));
            OnPropertyChanged(nameof(HasPreviewNote));
            RaiseCommandStates();
            return;
        }

        try
        {
            var mapping = new RosterMapping
            {
                TaColumn = TaColumn?.Index ?? -1,
                FieldColumns = GetMappedColumns()
            };
            var keys = MatchKeys.Where(key => key.IsSelected).Select(key => key.Key).ToList();
            _plan = _distribution.BuildPlan(
                _settings.Current.Clone(),
                _table,
                mapping,
                keys,
                OutputFolder);
        }
        catch (Exception ex)
        {
            _plan = null;
            ErrorsText = "無法建立分發預覽：" + ex.Message;
            WarningsText = string.Empty;
            PreviewRows.Clear();
            PreviewNote = string.Empty;
            SummaryText = "分發預覽發生錯誤。";
            OnPropertyChanged(nameof(HasPreviewRows));
            OnPropertyChanged(nameof(HasPreviewNote));
            RaiseCommandStates();
            return;
        }

        ErrorsText = JoinBullets(_plan.Errors);
        WarningsText = JoinBullets(_plan.Warnings);

        PreviewRows.Clear();
        var previewRows = BuildPreviewRows(_plan, out var totalRows).ToList();
        foreach (var row in previewRows)
        {
            PreviewRows.Add(row);
        }

        PreviewNote = totalRows > PreviewRowLimit
            ? $"僅顯示前 {PreviewRowLimit} 列（共 {totalRows} 列），完整結果請執行後查看分發報告。"
            : string.Empty;
        var matchedStudents = _plan.Assignments
            .Where(item => item.Matched && item.Student is not null)
            .Select(item => item.Student!.Key)
            .Distinct(StringComparer.Ordinal)
            .Count();
        SummaryText = $"名單 {_plan.Students.Count} 人 · 已匹配 {matchedStudents} 人 / {_plan.MatchedSubmissions} 筆提交（{_plan.MatchedFiles} 檔）"
            + $" · 未匹配 {_plan.UnmatchedSubmissions} 筆（{_plan.UnmatchedFiles} 檔）"
            + $" · 缺交 {_plan.MissingStudents.Count} 人"
            + $" · 未追蹤舊檔 {_plan.UntrackedFiles.Count} 個";
        OnPropertyChanged(nameof(HasPreviewRows));
        OnPropertyChanged(nameof(HasPreviewNote));
        RaiseCommandStates();
    }

    private static IEnumerable<DistributionPreviewRow> BuildPreviewRows(DistributionPlan plan, out int totalRows)
    {
        var rows = new List<DistributionPreviewRow>();
        var total = 0;

        foreach (var assignment in plan.Assignments.Where(item => item.Matched))
        {
            foreach (var file in assignment.Submission.Files)
            {
                total++;
                if (rows.Count < PreviewRowLimit)
                {
                    rows.Add(new DistributionPreviewRow
                    {
                        Status = "已分發",
                        Ta = assignment.TaName ?? string.Empty,
                        Student = DescribeStudent(assignment.Student?.Fields),
                        FileName = file.SavedName,
                        Target = CombineRelative(assignment.OutputRelativeDirectory, file.SavedName)
                    });
                }
            }
        }

        foreach (var student in plan.MissingStudents)
        {
            total++;
            if (rows.Count < PreviewRowLimit)
            {
                rows.Add(new DistributionPreviewRow
                {
                    Status = "缺交",
                    Ta = student.TaName,
                    Student = DescribeStudent(student.Fields),
                    FileName = string.Empty,
                    Target = "（列在分發報告中）"
                });
            }
        }

        foreach (var assignment in plan.Assignments.Where(item => !item.Matched))
        {
            foreach (var file in assignment.Submission.Files)
            {
                total++;
                if (rows.Count < PreviewRowLimit)
                {
                    rows.Add(new DistributionPreviewRow
                    {
                        Status = "未匹配",
                        Ta = string.Empty,
                        Student = DescribeStudent(assignment.Submission.Fields),
                        FileName = file.SavedName,
                        Target = CombineRelative(assignment.OutputRelativeDirectory, file.SavedName)
                    });
                }
            }
        }

        foreach (var untracked in plan.UntrackedFiles)
        {
            total++;
            if (rows.Count < PreviewRowLimit)
            {
                rows.Add(new DistributionPreviewRow
                {
                    Status = "未追蹤",
                    FileName = untracked,
                    Target = "（不分發）"
                });
            }
        }

        totalRows = total;
        return rows;
    }

    private static string DescribeStudent(IReadOnlyDictionary<string, string>? fields)
    {
        if (fields is null)
        {
            return string.Empty;
        }

        return string.Join(
            " · ",
            StudentFieldKeys.Ordered
                .Select(key => fields.TryGetValue(key, out var value) ? value : string.Empty)
                .Where(value => !string.IsNullOrWhiteSpace(value)));
    }

    private static string CombineRelative(string directory, string fileName) =>
        string.IsNullOrWhiteSpace(directory) ? fileName : directory.Replace('\\', '/') + "/" + fileName;

    private static string JoinBullets(IReadOnlyList<string> items) =>
        string.Join(Environment.NewLine, items.Select(item => "• " + item));

    private static string DescribeHeaderRow(RosterRow row)
    {
        var preview = string.Join(
            " ｜ ",
            row.Cells.Take(8).Select(cell =>
            {
                var text = cell.Trim();
                if (text.Length == 0)
                {
                    return "（空白）";
                }

                return text.Length <= 18 ? text : text[..18] + "…";
            }));
        if (row.Cells.Count > 8)
        {
            preview += " ｜ …";
        }

        return $"第 {row.RowNumber} 列：{preview}";
    }

    private static int SuggestHeaderIndex(RosterWorkbook workbook)
    {
        var bestIndex = 0;
        var bestScore = 0;
        for (var index = 0; index < workbook.Rows.Count && index < 20; index++)
        {
            var cells = workbook.Rows[index].Cells;
            var suggestions = RosterImportService.SuggestColumns(cells);
            var score = suggestions.Count;
            if (suggestions.ContainsKey("ta"))
            {
                score += 2;
            }

            if (score > bestScore)
            {
                bestScore = score;
                bestIndex = index;
            }
        }

        return bestIndex;
    }

    private void BrowseOutput()
    {
        if (IsBusy)
        {
            return;
        }

        var selected = _folderPicker.PickFolder("選擇分發輸出資料夾", OutputFolder);
        if (selected is not null)
        {
            OutputFolder = selected;
        }
    }

    private void OnRefreshPreview()
    {
        RebuildPlan();
    }

    private async Task ExecuteAsync()
    {
        if (_isServerRunning())
        {
            SetResult("請先停止服務，再執行分發。", isError: true);
            return;
        }

        RebuildPlan();
        if (_plan is null || !_plan.CanExecute)
        {
            SetResult("分發預覽仍有錯誤，請先修正紅字項目再執行。", isError: true);
            return;
        }

        IsBusy = true;
        try
        {
            var result = await _distribution.ExecuteAsync(_plan);
            LastRunDirectory = result.RunDirectory;
            LastReportPath = result.ReportPath;
            RaiseCommandStates();
            SetResult(
                $"分發完成：已複製 {result.FilesCopied} 個檔案（已匹配 {result.MatchedFiles}、未匹配 {result.UnmatchedFiles}）。"
                + Environment.NewLine
                + $"缺交 {result.MissingStudents} 人；未追蹤舊檔 {result.UntrackedFiles} 個。"
                + Environment.NewLine
                + $"輸出資料夾：{result.RunDirectory}",
                isError: false);
        }
        catch (DistributionException ex)
        {
            SetResult("分發失敗：" + ex.Message, isError: true);
        }
        catch (Exception ex)
        {
            SetResult("分發失敗：" + ex.Message, isError: true);
            _onError(ex);
        }
        finally
        {
            IsBusy = false;
            RebuildPlan();
        }
    }

    private void OpenOutputFolder()
    {
        if (!string.IsNullOrWhiteSpace(LastRunDirectory))
        {
            _shell.OpenFolder(LastRunDirectory);
        }
    }

    private void OpenReport()
    {
        if (!string.IsNullOrWhiteSpace(LastReportPath))
        {
            _shell.OpenFile(LastReportPath);
        }
    }

    private void SetResult(string text, bool isError)
    {
        ResultText = text;
        ResultIsError = isError;
    }

    private void ClearResult()
    {
        ResultText = string.Empty;
        ResultIsError = false;
        LastRunDirectory = string.Empty;
        LastReportPath = string.Empty;
        RaiseCommandStates();
    }

    private void RaiseCommandStates()
    {
        PickRosterCommand.RaiseCanExecuteChanged();
        BrowseOutputCommand.RaiseCanExecuteChanged();
        RefreshPreviewCommand.RaiseCanExecuteChanged();
        ExecuteCommand.RaiseCanExecuteChanged();
        OpenOutputFolderCommand.RaiseCanExecuteChanged();
        OpenReportCommand.RaiseCanExecuteChanged();
    }
}
