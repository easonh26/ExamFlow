using System.Collections.ObjectModel;

namespace quiz_sys.ViewModels;

using quiz_sys.Infrastructure;
using quiz_sys.Services;

using QuizSys.Core.Models;
using QuizSys.Core.Services;

public sealed class UploadsViewModel : ObservableObject
{
    private readonly ISettingsProvider _settings;
    private readonly UploadService _uploads;
    private readonly ShellService _shell;
    private readonly Action<Exception> _onError;
    private readonly ObservableCollection<UploadRow> _files = new();
    private string _summaryText = "尚未載入";
    private bool _isBusy;

    public UploadsViewModel(
        ISettingsProvider settings,
        UploadService uploads,
        ShellService shell,
        Action<Exception> onError)
    {
        _settings = settings;
        _uploads = uploads;
        _shell = shell;
        _onError = onError;

        RefreshCommand = new AsyncRelayCommand(RefreshAsync, onError: _onError);
        OpenFolderCommand = new RelayCommand(OpenFolder);
        OpenFileCommand = new RelayCommand(OpenFile);
    }

    public ObservableCollection<UploadRow> Files => _files;

    public string SummaryText
    {
        get => _summaryText;
        private set => SetProperty(ref _summaryText, value);
    }

    public bool IsEmpty => _files.Count == 0;

    public bool IsBusy
    {
        get => _isBusy;
        private set => SetProperty(ref _isBusy, value);
    }

    public AsyncRelayCommand RefreshCommand { get; }
    public RelayCommand OpenFolderCommand { get; }
    public RelayCommand OpenFileCommand { get; }

    public async Task RefreshAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var items = await Task.Run(() => _uploads.ListUploadedFiles());
            _files.Clear();
            foreach (var item in items)
            {
                _files.Add(new UploadRow
                {
                    FileName = item.FileName,
                    FullPath = item.FullPath,
                    SizeText = DisplayFormat.Bytes(item.SizeBytes),
                    ModifiedText = DisplayFormat.DateTimeText(item.ModifiedAt)
                });
            }

            SummaryText = _files.Count == 0
                ? "目前沒有上傳檔案"
                : $"{_files.Count} 個檔案 · 最新 {_files[0].ModifiedText}";
            OnPropertyChanged(nameof(IsEmpty));
        }
        catch (Exception ex)
        {
            _onError(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void OpenFolder()
    {
        try
        {
            _shell.OpenFolder(_settings.Current.UploadFolder);
        }
        catch (Exception ex)
        {
            _onError(ex);
        }
    }

    private void OpenFile(object? parameter)
    {
        if (parameter is not UploadRow row)
        {
            return;
        }

        try
        {
            _shell.OpenFile(row.FullPath);
        }
        catch (Exception ex)
        {
            _onError(ex);
        }
    }
}

public sealed class UploadRow
{
    public string FileName { get; init; } = string.Empty;
    public string FullPath { get; init; } = string.Empty;
    public string SizeText { get; init; } = string.Empty;
    public string ModifiedText { get; init; } = string.Empty;
}
