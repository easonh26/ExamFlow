using System.IO;

namespace quiz_sys.ViewModels;

using quiz_sys.Infrastructure;
using quiz_sys.Services;

using QuizSys.Core.Models;
using QuizSys.Core.Services;

public sealed class SettingsViewModel : ObservableObject
{
    private readonly SettingsStore _store;
    private readonly FolderPickerService _folderPicker;
    private readonly ShellService _shell;
    private readonly FirewallService _firewall;
    private readonly Func<bool> _isServerRunning;
    private readonly Action<Exception> _onError;

    private string _sharedFolder = string.Empty;
    private string _uploadFolder = string.Empty;
    private string _portText = "8080";
    private string _maxUploadText = "100";
    private bool _autoStartServer;
    private bool _preventSleep;
    private string _statusMessage = string.Empty;
    private bool _isError;
    private bool _isEditable = true;

    public SettingsViewModel(
        SettingsStore store,
        FolderPickerService folderPicker,
        ShellService shell,
        FirewallService firewall,
        Func<bool> isServerRunning,
        Action<Exception> onError)
    {
        _store = store;
        _folderPicker = folderPicker;
        _shell = shell;
        _firewall = firewall;
        _isServerRunning = isServerRunning;
        _onError = onError;

        SaveCommand = new AsyncRelayCommand(SaveAsync, onError: _onError);
        ResetCommand = new RelayCommand(Reload);
        BrowseSharedFolderCommand = new RelayCommand(BrowseSharedFolder);
        BrowseUploadFolderCommand = new RelayCommand(BrowseUploadFolder);
        OpenSharedFolderCommand = new RelayCommand(() => OpenFolder(SharedFolder));
        OpenUploadFolderCommand = new RelayCommand(() => OpenFolder(UploadFolder));
        OpenFirewallCommand = new AsyncRelayCommand(OpenFirewallAsync, onError: _onError);

        Reload();
    }

    public event EventHandler? Saved;

    public string SharedFolder
    {
        get => _sharedFolder;
        set => SetProperty(ref _sharedFolder, value);
    }

    public string UploadFolder
    {
        get => _uploadFolder;
        set => SetProperty(ref _uploadFolder, value);
    }

    public string PortText
    {
        get => _portText;
        set => SetProperty(ref _portText, value);
    }

    public string MaxUploadText
    {
        get => _maxUploadText;
        set => SetProperty(ref _maxUploadText, value);
    }

    public bool AutoStartServer
    {
        get => _autoStartServer;
        set => SetProperty(ref _autoStartServer, value);
    }

    public bool PreventSleep
    {
        get => _preventSleep;
        set => SetProperty(ref _preventSleep, value);
    }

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
        "服務運作中，所有設定已鎖定。請先回到儀表板停止服務，再修改系統或考前設定。";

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
    public RelayCommand BrowseSharedFolderCommand { get; }
    public RelayCommand BrowseUploadFolderCommand { get; }
    public RelayCommand OpenSharedFolderCommand { get; }
    public RelayCommand OpenUploadFolderCommand { get; }
    public AsyncRelayCommand OpenFirewallCommand { get; }

    public void Reload()
    {
        var settings = _store.Current.Clone();
        SharedFolder = settings.SharedFolder;
        UploadFolder = settings.UploadFolder;
        PortText = settings.Port.ToString();
        MaxUploadText = settings.MaxUploadMB.ToString();
        AutoStartServer = settings.AutoStartServer;
        PreventSleep = settings.PreventSleep;
        StatusMessage = string.Empty;
        IsError = false;
        UpdateServerState();
    }

    public void UpdateServerState()
    {
        IsEditable = !_isServerRunning();
        OnPropertyChanged(nameof(LockMessage));
    }

    private async Task SaveAsync()
    {
        if (!IsEditable)
        {
            SetStatus(LockMessage, isError: true);
            return;
        }

        if (!int.TryParse(PortText.Trim(), out var port))
        {
            SetStatus("連接埠必須是數字。", isError: true);
            return;
        }

        if (!int.TryParse(MaxUploadText.Trim(), out var maxUploadMb))
        {
            SetStatus("上傳大小上限必須是數字。", isError: true);
            return;
        }

        var settings = _store.Current.Clone();
        settings.SharedFolder = SharedFolder.Trim();
        settings.UploadFolder = UploadFolder.Trim();
        settings.Port = port;
        settings.MaxUploadMB = maxUploadMb;
        settings.AutoStartServer = AutoStartServer;
        settings.PreventSleep = PreventSleep;

        if (!string.IsNullOrWhiteSpace(settings.UploadFolder))
        {
            try
            {
                Directory.CreateDirectory(settings.UploadFolder);
            }
            catch (Exception ex)
            {
                SetStatus("無法建立上傳資料夾：" + ex.Message, isError: true);
                return;
            }
        }

        var errors = SettingsValidator.Validate(settings);
        if (errors.Count > 0)
        {
            SetStatus(string.Join(Environment.NewLine, errors), isError: true);
            return;
        }

        try
        {
            await _store.SaveAsync(settings);
            SetStatus("設定已儲存，將於下次啟動服務時套用。", isError: false);
            Saved?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            SetStatus("儲存設定失敗：" + ex.Message, isError: true);
        }
    }

    private void BrowseSharedFolder()
    {
        if (!EnsureEditable())
        {
            return;
        }

        try
        {
            var selected = _folderPicker.PickFolder("選擇要分享的資料夾", SharedFolder);
            if (selected is not null)
            {
                SharedFolder = selected;
                StatusMessage = string.Empty;
            }
        }
        catch (Exception ex)
        {
            _onError(ex);
        }
    }

    private void BrowseUploadFolder()
    {
        if (!EnsureEditable())
        {
            return;
        }

        try
        {
            var selected = _folderPicker.PickFolder("選擇答案上傳資料夾", UploadFolder);
            if (selected is not null)
            {
                UploadFolder = selected;
                StatusMessage = string.Empty;
            }
        }
        catch (Exception ex)
        {
            _onError(ex);
        }
    }

    private void OpenFolder(string path)
    {
        try
        {
            _shell.OpenFolder(path);
        }
        catch (Exception ex)
        {
            _onError(ex);
        }
    }

    private async Task OpenFirewallAsync()
    {
        if (!int.TryParse(PortText.Trim(), out var port) || port is < 1024 or > 65535)
        {
            SetStatus("請先輸入有效的連接埠（1024-65535）。", isError: true);
            return;
        }

        SetStatus("正在要求系統管理員權限…", isError: false);
        var result = await _firewall.EnsureRuleAsync(port);
        SetStatus(result.Message, isError: !result.Success);
    }

    private bool EnsureEditable()
    {
        if (IsEditable)
        {
            return true;
        }

        SetStatus(LockMessage, isError: true);
        return false;
    }

    private void SetStatus(string message, bool isError)
    {
        StatusMessage = message;
        IsError = isError;
    }
}
