using System.ComponentModel;
using System.Windows;

namespace quiz_sys;

using quiz_sys.ViewModels;

public partial class MainWindow : Window
{
    private bool _allowClose;

    public MainWindow()
    {
        InitializeComponent();
    }

    private async void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_allowClose || DataContext is not MainViewModel viewModel)
        {
            return;
        }

        if (viewModel.IsBusy)
        {
            e.Cancel = true;
            MessageBox.Show(
                "服務正在處理中，請稍候再關閉程式。",
                "ExamFlow",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        if (!viewModel.IsRunning)
        {
            return;
        }

        var result = MessageBox.Show(
            "服務正在運作中，關閉程式會停止服務，學生將無法下載或上傳。\r\n確定要關閉嗎？",
            "ExamFlow",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (result != MessageBoxResult.Yes)
        {
            e.Cancel = true;
            return;
        }

        e.Cancel = true;
        await viewModel.StopForShutdownAsync();
        _allowClose = true;
        Close();
    }
}
