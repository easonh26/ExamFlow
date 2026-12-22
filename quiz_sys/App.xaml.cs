using System.IO;
using System.Windows;

namespace quiz_sys;

using quiz_sys.Services;
using quiz_sys.ViewModels;

using QuizSys.Core.Infrastructure;
using QuizSys.Core.Services;

public partial class App : Application
{
    private MainViewModel? _mainViewModel;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        try
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(localAppData))
            {
                localAppData = AppContext.BaseDirectory;
            }

            var appData = AppDataPaths.GetAppDataDirectory(localAppData);
            var logDirectory = AppDataPaths.GetLogDirectory(localAppData);
            Directory.CreateDirectory(appData);
            Directory.CreateDirectory(logDirectory);

            var settingsService = new SettingsService(AppDataPaths.GetSettingsPath(localAppData));
            var settingsStore = new SettingsStore(settingsService);
            await settingsStore.LoadAsync();

            var activityLog = new ActivityLogService(TimeProvider.System, logDirectory);
            var sharedFiles = new SharedFolderService(settingsStore);
            var uploads = new UploadService(settingsStore);
            uploads.DeleteStaleParts(TimeSpan.FromHours(24));

            var webServer = new WebServerService(settingsStore, sharedFiles, uploads, activityLog);
            var mainViewModel = new MainViewModel(
                settingsStore,
                webServer,
                sharedFiles,
                uploads,
                activityLog,
                new PowerKeepAwakeService(),
                new ShellService(),
                new FolderPickerService(),
                new FilePickerService(),
                new ColorPickerService(),
                new FirewallService(),
                new DistributionService(),
                new RosterImportService(),
                new SettingsTransferService(),
                logDirectory);

            mainViewModel.Initialize();
            _mainViewModel = mainViewModel;

            var window = new MainWindow
            {
                DataContext = mainViewModel
            };
            MainWindow = window;
            window.Show();

            await mainViewModel.StartIfAutoAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                "ExamFlow 啟動失敗：" + Environment.NewLine + ex.Message,
                "ExamFlow",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _mainViewModel?.Shutdown();
        base.OnExit(e);
    }
}
