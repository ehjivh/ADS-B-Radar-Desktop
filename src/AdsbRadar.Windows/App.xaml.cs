using AdsbRadar.Windows.Services;
using AdsbRadar.Windows.Views;
using Microsoft.UI.Xaml;

namespace AdsbRadar.Windows;

public partial class App : Application
{
    private Window? _window;

    public App()
    {
        InitializeComponent();
        UnhandledException += OnUnhandledException;
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _window = new MainWindow();
        _window.Activate();
    }

    private void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        try
        {
            StorageService.Instance.AppendLog($"[未処理例外] {e.Message}\n{e.Exception}");
        }
        catch
        {
            // ログ書き込み時の二次例外は無視する
        }
        e.Handled = true;
    }
}
