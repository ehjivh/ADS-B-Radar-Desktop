using System.Runtime.InteropServices;
using AdsbRadar.Windows.Rendering;
using AdsbRadar.Windows.Services;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.System;
using WinRT.Interop;

namespace AdsbRadar.Windows.Views;

public sealed partial class MainWindow : Window
{
    public static IntPtr MainWindowHandle { get; private set; }

    private readonly AppStateController _state;
    private readonly AppWindow _appWindow;
    private bool _isFullScreen;

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    public MainWindow()
    {
        InitializeComponent();

        MainWindowHandle = WindowNative.GetWindowHandle(this);
        var windowId = Win32Interop.GetWindowIdFromWindow(MainWindowHandle);
        _appWindow = AppWindow.GetFromWindowId(windowId);
        _appWindow.Title = "ADS-B Radar";
        TrySetWindowIcon();
        _appWindow.Resize(new SizeInt32(1280, 800));

        _state = new AppStateController(DispatcherQueue);
        RadarScreen.Initialize(_state);
        FlightDetailScreen.Initialize(_state);
        AirportBoardScreen.Initialize(_state);
        SettingsScreen.Initialize(_state);

        _state.ScreenChanged += OnScreenChanged;
        _state.ThemeChanged += ApplyTheme;
        Closed += OnWindowClosed;

        _state.Initialize();
        ApplyTheme();
        UpdateActiveTab(_state.CurrentScreen);
    }

    private void OnWindowClosed(object sender, WindowEventArgs args)
    {
        _state.ScreenChanged -= OnScreenChanged;
        _state.ThemeChanged -= ApplyTheme;
        _state.Stop();
    }

    private void OnScreenChanged(AppScreen screen)
    {
        RadarScreen.Visibility = screen == AppScreen.Radar ? Visibility.Visible : Visibility.Collapsed;
        FlightDetailScreen.Visibility = screen == AppScreen.FlightDetail ? Visibility.Visible : Visibility.Collapsed;
        AirportBoardScreen.Visibility = screen == AppScreen.AirportBoard ? Visibility.Visible : Visibility.Collapsed;
        SettingsScreen.Visibility = screen == AppScreen.Settings ? Visibility.Visible : Visibility.Collapsed;

        UpdateActiveTab(screen);
    }

    private void UpdateActiveTab(AppScreen screen)
    {
        var palette = _state.Palette;
        ApplyTabStyle(TabRadarBtn, TabRadarLabel, screen == AppScreen.Radar, palette);
        ApplyTabStyle(TabDetailBtn, TabDetailLabel, screen == AppScreen.FlightDetail, palette);
        ApplyTabStyle(TabAirportBtn, TabAirportLabel, screen == AppScreen.AirportBoard, palette);
        ApplyTabStyle(TabSettingsBtn, TabSettingsLabel, screen == AppScreen.Settings, palette);
    }

    private static void ApplyTabStyle(Button btn, TextBlock label, bool active, ThemePalette palette)
    {
        btn.Background = active ? palette.AccentBrush : new SolidColorBrush(Colors.Transparent);
        label.Foreground = active ? palette.AccentForegroundBrush : palette.ForegroundBrush;
        label.FontWeight = active ? Microsoft.UI.Text.FontWeights.Bold : Microsoft.UI.Text.FontWeights.Normal;
    }

    private void ApplyTheme()
    {
        var palette = _state.Palette;
        RootGrid.RequestedTheme = palette.IsDark ? ElementTheme.Dark : ElementTheme.Light;
        RootGrid.Background = palette.BackgroundBrush;
        TabBar.Background = palette.SurfaceBrush;
        TabTopDivider.Background = palette.DividerBrush;
        TabSep1.Background = palette.DividerBrush;
        TabSep2.Background = palette.DividerBrush;
        TabSep3.Background = palette.DividerBrush;
        TabSep4.Background = palette.DividerBrush;

        GlobalRefreshBtn.Background = palette.SurfaceBrush;
        GlobalRefreshBtn.Foreground = palette.ForegroundBrush;
        GlobalRefreshBtn.BorderBrush = palette.DividerBrush;
        FullScreenBtn.Background = palette.SurfaceBrush;
        FullScreenBtn.Foreground = palette.ForegroundBrush;
        FullScreenBtn.BorderBrush = palette.DividerBrush;

        UpdateActiveTab(_state.CurrentScreen);
        ApplyTitleBarColors(palette);

        RadarScreen.ApplyTheme(palette);
        FlightDetailScreen.ApplyTheme(palette);
        AirportBoardScreen.ApplyTheme(palette);
        SettingsScreen.ApplyTheme(palette);
    }

    private void TrySetWindowIcon()
    {
        try
        {
            // unpackaged 実行時は exe 同階層（または Assets 配下）の .ico をタイトルバー・タスクバーへ適用する
            // MSIX 実行時は .ico を同梱せずマニフェストの PNG アイコンが使われるためスキップされる
            string[] candidates =
            [
                Path.Combine(AppContext.BaseDirectory, "AdsbRadar.ico"),
                Path.Combine(AppContext.BaseDirectory, "Assets", "AdsbRadar.ico"),
            ];
            foreach (var icoPath in candidates)
            {
                if (File.Exists(icoPath))
                {
                    _appWindow.SetIcon(icoPath);
                    break;
                }
            }
        }
        catch
        {
            // アイコン設定非対応環境では exe 埋め込みまたは既定アイコンのまま継続する
        }
    }

    private void ApplyTitleBarColors(ThemePalette palette)
    {
        try
        {
            int useDark = palette.IsDark ? 1 : 0;
            _ = DwmSetWindowAttribute(MainWindowHandle, 20, ref useDark, sizeof(int));

            if (AppWindowTitleBar.IsCustomizationSupported())
            {
                var tb = _appWindow.TitleBar;
                tb.BackgroundColor = palette.Surface;
                tb.InactiveBackgroundColor = palette.Surface;
                tb.ForegroundColor = palette.Foreground;
                tb.InactiveForegroundColor = palette.MutedText;
                tb.ButtonBackgroundColor = palette.Surface;
                tb.ButtonInactiveBackgroundColor = palette.Surface;
                tb.ButtonForegroundColor = palette.Foreground;
                tb.ButtonInactiveForegroundColor = palette.MutedText;
                tb.ButtonHoverBackgroundColor = palette.HeaderBackground;
                tb.ButtonHoverForegroundColor = palette.Foreground;
                tb.ButtonPressedBackgroundColor = palette.Divider;
                tb.ButtonPressedForegroundColor = palette.Foreground;
            }
        }
        catch
        {
            // 古い Windows 環境などでタイトルバー配色 API が使えない場合は既定のまま継続する
        }
    }

    private void OnTabClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag }) return;
        var screen = tag switch
        {
            "detail" => AppScreen.FlightDetail,
            "airport" => AppScreen.AirportBoard,
            "settings" => AppScreen.Settings,
            _ => AppScreen.Radar
        };
        _state.NavigateTo(screen);
    }

    private async void OnRefreshClick(object sender, RoutedEventArgs e) => await RefreshCurrentScreenAsync();

    private void OnFullScreenClick(object sender, RoutedEventArgs e) => SetFullScreen(!_isFullScreen);

    private void SetFullScreen(bool enable)
    {
        try
        {
            _isFullScreen = enable;
            _appWindow.SetPresenter(enable ? AppWindowPresenterKind.FullScreen : AppWindowPresenterKind.Overlapped);
            FullScreenIcon.Symbol = enable ? Symbol.BackToWindow : Symbol.FullScreen;
        }
        catch
        {
            // プレゼンター切替非対応環境では無視する
        }
    }

    private async void OnRootKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.F11)
        {
            SetFullScreen(!_isFullScreen);
            e.Handled = true;
            return;
        }

        if (e.Key == VirtualKey.Escape && _isFullScreen)
        {
            SetFullScreen(false);
            e.Handled = true;
            return;
        }

        if (e.Key == VirtualKey.F5)
        {
            await RefreshCurrentScreenAsync();
            e.Handled = true;
            return;
        }

        // テキスト入力欄へフォーカスがあるときは数字キーでの画面切替を抑止する
        var focused = FocusManager.GetFocusedElement(RootGrid.XamlRoot);
        if (focused is TextBox or PasswordBox or AutoSuggestBox)
        {
            return;
        }

        switch (e.Key)
        {
            case VirtualKey.Number1:
            case VirtualKey.NumberPad1:
                _state.NavigateTo(AppScreen.Radar);
                e.Handled = true;
                break;
            case VirtualKey.Number2:
            case VirtualKey.NumberPad2:
                _state.NavigateTo(AppScreen.FlightDetail);
                e.Handled = true;
                break;
            case VirtualKey.Number3:
            case VirtualKey.NumberPad3:
                _state.NavigateTo(AppScreen.AirportBoard);
                e.Handled = true;
                break;
            case VirtualKey.Number4:
            case VirtualKey.NumberPad4:
                _state.NavigateTo(AppScreen.Settings);
                e.Handled = true;
                break;
        }
    }

    private async Task RefreshCurrentScreenAsync()
    {
        switch (_state.CurrentScreen)
        {
            case AppScreen.Radar:
                await _state.RefreshRadarAsync(force: true);
                break;
            case AppScreen.FlightDetail:
                await _state.RefreshRadarAsync(force: true);
                if (_state.SelectedAircraft is not null)
                {
                    await _state.QueryDetailRouteAsync(forceRefresh: true);
                }
                break;
            case AppScreen.AirportBoard:
                await _state.RefreshAirportBoardAsync(forceRefresh: true);
                break;
            case AppScreen.Settings:
                SettingsScreen.RefreshDisplay();
                break;
        }
    }
}
