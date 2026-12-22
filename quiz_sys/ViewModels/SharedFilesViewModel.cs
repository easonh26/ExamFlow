using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;

namespace quiz_sys.ViewModels;

using quiz_sys.Infrastructure;
using quiz_sys.Services;

using QuizSys.Core.Models;
using QuizSys.Core.Services;

public sealed class SharedFilesViewModel : ObservableObject
{
    private readonly ISettingsProvider _settings;
    private readonly SharedFolderService _sharedFiles;
    private readonly ShellService _shell;
    private readonly Action<Exception> _onError;
    private readonly ObservableCollection<SharedFileRow> _files = new();
    private string _searchText = string.Empty;
    private string _summaryText = "尚未載入";
    private string _error = string.Empty;
    private bool _isBusy;

    public SharedFilesViewModel(
        ISettingsProvider settings,
        SharedFolderService sharedFiles,
        ShellService shell,
        Action<Exception> onError)
    {
        _settings = settings;
        _sharedFiles = sharedFiles;
        _shell = shell;
        _onError = onError;

        FilesView = CollectionViewSource.GetDefaultView(_files);
        FilesView.Filter = FilterFile;

        RefreshCommand = new AsyncRelayCommand(RefreshAsync, onError: _onError);
        OpenFolderCommand = new RelayCommand(OpenFolder);
        OpenFileCommand = new RelayCommand(OpenFile);
    }

    public ICollectionView FilesView { get; }

    public ObservableCollection<SharedFileRow> Files => _files;

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value))
            {
                FilesView.Refresh();
                OnPropertyChanged(nameof(IsEmpty));
            }
        }
    }

    public string SummaryText
    {
        get => _summaryText;
        private set => SetProperty(ref _summaryText, value);
    }

    public string Error
    {
        get => _error;
        private set
        {
            if (SetProperty(ref _error, value))
            {
                OnPropertyChanged(nameof(HasError));
            }
        }
    }

    public bool HasError => !string.IsNullOrWhiteSpace(Error);

    public bool IsEmpty => FilesView.IsEmpty;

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
            var result = await Task.Run(() => _sharedFiles.GetFiles());
            _files.Clear();
            foreach (var file in result.Files)
            {
                _files.Add(new SharedFileRow
                {
                    Id = file.Id,
                    Name = file.Name,
                    Folder = string.IsNullOrWhiteSpace(file.Folder) ? "根目錄" : file.Folder,
                    SizeText = DisplayFormat.Bytes(file.SizeBytes),
                    ModifiedText = DisplayFormat.DateTimeText(file.ModifiedAt),
                    DownloadCount = file.DownloadCount
                });
            }

            Error = result.Error ?? string.Empty;
            SummaryText = $"{result.Files.Count} 個檔案 · {DisplayFormat.Bytes(result.TotalBytes)}";
            OnPropertyChanged(nameof(IsEmpty));
        }
        catch (Exception ex)
        {
            Error = ex.Message;
            _onError(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool FilterFile(object item)
    {
        if (item is not SharedFileRow row || string.IsNullOrWhiteSpace(SearchText))
        {
            return true;
        }

        return row.Name.Contains(SearchText, StringComparison.OrdinalIgnoreCase)
            || row.Folder.Contains(SearchText, StringComparison.OrdinalIgnoreCase);
    }

    private void OpenFolder()
    {
        try
        {
            _shell.OpenFolder(_settings.Current.SharedFolder);
        }
        catch (Exception ex)
        {
            _onError(ex);
        }
    }

    private void OpenFile(object? parameter)
    {
        if (parameter is not SharedFileRow row)
        {
            return;
        }

        try
        {
            var resolved = _sharedFiles.Resolve(row.Id);
            if (resolved.Error is not null)
            {
                throw new InvalidOperationException(resolved.Error);
            }

            _shell.OpenFile(resolved.FullPath);
        }
        catch (Exception ex)
        {
            _onError(ex);
        }
    }
}

public sealed class SharedFileRow
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Folder { get; init; } = string.Empty;
    public string SizeText { get; init; } = string.Empty;
    public string ModifiedText { get; init; } = string.Empty;
    public int DownloadCount { get; init; }
}
