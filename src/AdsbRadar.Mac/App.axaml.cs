using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using AdsbRadar.Mac.Services;
using AdsbRadar.Mac.Views;

namespace AdsbRadar.Mac;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var mainWindow = new MainWindow();
            desktop.MainWindow = mainWindow;
            ConfigureAppNativeMenu(mainWindow);
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void ConfigureAppNativeMenu(MainWindow mainWindow)
    {
        var appMenu = new NativeMenu();

        var aboutItem = new NativeMenuItem("ADS-B Radar について…");
        aboutItem.Click += (_, _) => mainWindow.ShowAboutDialog();
        appMenu.Add(aboutItem);

        appMenu.Add(new NativeMenuItemSeparator());

        var settingsItem = new NativeMenuItem("設定…")
        {
            Gesture = new KeyGesture(Key.OemComma, KeyModifiers.Meta),
        };
        settingsItem.Click += (_, _) => mainWindow.NavigateTo(AppScreen.Settings);
        appMenu.Add(settingsItem);

        appMenu.Add(new NativeMenuItemSeparator());

        var quitItem = new NativeMenuItem("ADS-B Radar を終了")
        {
            Gesture = new KeyGesture(Key.Q, KeyModifiers.Meta),
        };
        quitItem.Click += (_, _) => mainWindow.Close();
        appMenu.Add(quitItem);

        NativeMenu.SetMenu(this, appMenu);
    }
}
