using AdsbRadar.Mac.Rendering;
using AdsbRadar.Mac.Services;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;

namespace AdsbRadar.Mac.Views;

public partial class MainWindow : Window
{
    private const string EnterFullScreenPath =
        "M5,5H10V7H7V10H5V5M14,5H19V10H17V7H14V5M17,14H19V19H14V17H17V14M10,17V19H5V14H7V17H10Z";
    private const string ExitFullScreenPath =
        "M14,14H19V16H16V19H14V14M5,14H10V19H8V16H5V14M8,5H10V10H5V8H8V5M19,8V10H14V5H16V8H19Z";

    private readonly AppStateController _state;
    private bool _dialogOpen;
    private DateTimeOffset _lastFullScreenToggleAt = DateTimeOffset.MinValue;

    public MainWindow()
    {
        InitializeComponent();
        FontFamily = ThemePalette.DefaultFontFamily;
        TextElement.SetFontFeatures(this, ThemePalette.TabularFontFeatures);

        _state = new AppStateController();
        RadarScreen.Initialize(_state);
        FlightDetailScreen.Initialize(_state);
        AirportBoardScreen.Initialize(_state);
        SettingsScreen.Initialize(_state);

        _state.ScreenChanged += OnScreenChanged;
        _state.ThemeChanged += ApplyTheme;

        BuildWindowNativeMenu();
        AddHandler(InputElement.KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);

        Opened += OnWindowOpened;
        Closed += OnWindowClosed;

        _state.AttachPlatformSettings(this.GetPlatformSettings());
        _state.Initialize();

        ApplyTheme();
        OnScreenChanged(_state.CurrentScreen);
    }

    public void NavigateTo(AppScreen screen)
    {
        _state.NavigateTo(screen);
    }

    public async void ShowAboutDialog()
    {
        if (_dialogOpen) return;
        _dialogOpen = true;
        try
        {
            string text =
                $"ADS-B Radar for Mac（v{MacRuntimeEnvironment.AppVersion}）\n"
                + $"実行形態：{MacRuntimeEnvironment.RuntimeModeLabel}\n\n"
                + "Kindle ADS-B Radar のデスクトップ版（Avalonia + Skia、AdsbRadar.Core 共有）。\n"
                + "個人利用向けであり、商用利用および施設での公開展示には使用しません。\n"
                + "表示は遅延・欠測・推定を含み、航空管制・航法・安全判断には使用できません。\n\n"
                + "主なデータ出典：\n"
                + "・地図：国土地理院 最適化ベクトルタイル（加工）\n"
                + "・航空機：adsb.fi Open Data\n"
                + "・推定経路：adsbdb.com\n"
                + "・空港発着：AirLabs Flight Schedules API（利用者自身のキー使用時）\n"
                + "・空港・滑走路：OurAirports（パブリックドメイン）";
            await DialogHelper.ShowMessageAsync(this, "ADS-B Radar について", text, _state.Palette, width: 500, height: 340);
        }
        finally
        {
            _dialogOpen = false;
        }
    }

    private void BuildWindowNativeMenu()
    {
        var windowMenu = new NativeMenu();

        // 表示
        var viewRoot = new NativeMenuItem("表示");
        var viewSub = new NativeMenu();
        var navEntries = new (string Label, AppScreen Screen, Key Key)[]
        {
            ("レーダー", AppScreen.Radar, Key.D1),
            ("便詳細", AppScreen.FlightDetail, Key.D2),
            ("空港発着", AppScreen.AirportBoard, Key.D3),
            ("設定", AppScreen.Settings, Key.D4),
        };
        foreach (var (label, screen, key) in navEntries)
        {
            var item = new NativeMenuItem(label)
            {
                Gesture = new KeyGesture(key, KeyModifiers.Meta),
            };
            var target = screen;
            item.Click += (_, _) => _state.NavigateTo(target);
            viewSub.Add(item);
        }

        viewSub.Add(new NativeMenuItemSeparator());

        var refreshItem = new NativeMenuItem("更新")
        {
            Gesture = new KeyGesture(Key.R, KeyModifiers.Meta),
        };
        refreshItem.Click += async (_, _) => await RefreshCurrentScreenAsync();
        viewSub.Add(refreshItem);

        viewSub.Add(new NativeMenuItemSeparator());

        var fullScreenViewItem = new NativeMenuItem("フルスクリーン切替")
        {
            Gesture = new KeyGesture(Key.F, KeyModifiers.Meta | KeyModifiers.Control),
        };
        fullScreenViewItem.Click += (_, _) => ToggleFullScreen();
        viewSub.Add(fullScreenViewItem);

        viewRoot.Menu = viewSub;
        windowMenu.Add(viewRoot);

        // ウィンドウ
        var winRoot = new NativeMenuItem("ウィンドウ");
        var winSub = new NativeMenu();

        var minimizeItem = new NativeMenuItem("最小化")
        {
            Gesture = new KeyGesture(Key.M, KeyModifiers.Meta),
        };
        minimizeItem.Click += (_, _) => WindowState = WindowState.Minimized;
        winSub.Add(minimizeItem);

        var fullScreenWinItem = new NativeMenuItem("フルスクリーン切替");
        fullScreenWinItem.Click += (_, _) => ToggleFullScreen();
        winSub.Add(fullScreenWinItem);

        winSub.Add(new NativeMenuItemSeparator());

        var closeWinItem = new NativeMenuItem("ウィンドウを閉じる")
        {
            Gesture = new KeyGesture(Key.W, KeyModifiers.Meta),
        };
        closeWinItem.Click += (_, _) => Close();
        winSub.Add(closeWinItem);

        winRoot.Menu = winSub;
        windowMenu.Add(winRoot);

        // ヘルプ
        var helpRoot = new NativeMenuItem("ヘルプ");
        var helpSub = new NativeMenu();

        var creditsItem = new NativeMenuItem("出典・利用条件を開く");
        creditsItem.Click += async (_, _) =>
        {
            _state.NavigateTo(AppScreen.Settings);
            SettingsScreen.OpenInfoTab();
            await SettingsScreen.OpenCreditsDialogAsync();
        };
        helpSub.Add(creditsItem);

        helpSub.Add(new NativeMenuItemSeparator());

        var aboutItem = new NativeMenuItem("ADS-B Radar について…");
        aboutItem.Click += (_, _) => ShowAboutDialog();
        helpSub.Add(aboutItem);

        helpRoot.Menu = helpSub;
        windowMenu.Add(helpRoot);

        NativeMenu.SetMenu(this, windowMenu);
    }

    private void OnWindowOpened(object? sender, EventArgs e)
    {
        _state.AttachPlatformSettings(this.GetPlatformSettings());
        UpdateFullScreenButton(WindowState == WindowState.FullScreen);
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _state.ScreenChanged -= OnScreenChanged;
        _state.ThemeChanged -= ApplyTheme;
        _state.Stop();
    }

    private void OnScreenChanged(AppScreen screen)
    {
        RadarScreen.IsVisible = screen == AppScreen.Radar;
        FlightDetailScreen.IsVisible = screen == AppScreen.FlightDetail;
        AirportBoardScreen.IsVisible = screen == AppScreen.AirportBoard;
        SettingsScreen.IsVisible = screen == AppScreen.Settings;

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
        btn.Background = active ? palette.AccentBrush : Brushes.Transparent;
        label.Foreground = active ? palette.AccentForegroundBrush : palette.ForegroundBrush;
        label.FontWeight = active ? FontWeight.Bold : FontWeight.Normal;
    }

    private void ApplyTheme()
    {
        var palette = _state.Palette;
        var variant = palette.IsDark ? ThemeVariant.Dark : ThemeVariant.Light;
        RequestedThemeVariant = variant;
        if (Application.Current is not null)
        {
            Application.Current.RequestedThemeVariant = variant;
        }

        Background = palette.BackgroundBrush;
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

        RadarScreen.ApplyTheme(palette);
        FlightDetailScreen.ApplyTheme(palette);
        AirportBoardScreen.ApplyTheme(palette);
        SettingsScreen.ApplyTheme(palette);
    }

    private void OnTabClick(object? sender, RoutedEventArgs e)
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

    private async void OnRefreshClick(object? sender, RoutedEventArgs e) => await RefreshCurrentScreenAsync();

    private void OnFullScreenClick(object? sender, RoutedEventArgs e) => ToggleFullScreen();

    private void ToggleFullScreen()
    {
        var now = DateTimeOffset.UtcNow;
        if ((now - _lastFullScreenToggleAt).TotalMilliseconds < 250)
        {
            return;
        }
        _lastFullScreenToggleAt = now;
        bool enable = WindowState != WindowState.FullScreen;
        WindowState = enable ? WindowState.FullScreen : WindowState.Normal;
        UpdateFullScreenButton(enable);
    }

    private void UpdateFullScreenButton(bool isFullScreen)
    {
        FullScreenIcon.Data = Geometry.Parse(isFullScreen ? ExitFullScreenPath : EnterFullScreenPath);
        string tip = isFullScreen ? "フルスクリーンを解除 (Esc)" : "フルスクリーン切替 (⌃⌘F)";
        ToolTip.SetTip(FullScreenBtn, tip);
        AutomationProperties.SetName(FullScreenBtn, tip);
    }

    private async void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        bool meta = e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);

        if (meta && ctrl && e.Key == Key.F)
        {
            ToggleFullScreen();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape && WindowState == WindowState.FullScreen)
        {
            WindowState = WindowState.Normal;
            UpdateFullScreenButton(false);
            e.Handled = true;
            return;
        }

        if ((meta && !ctrl && e.Key == Key.R) || e.Key == Key.F5)
        {
            await RefreshCurrentScreenAsync();
            e.Handled = true;
            return;
        }

        if (meta && !ctrl)
        {
            switch (e.Key)
            {
                case Key.D1: _state.NavigateTo(AppScreen.Radar); e.Handled = true; return;
                case Key.D2: _state.NavigateTo(AppScreen.FlightDetail); e.Handled = true; return;
                case Key.D3: _state.NavigateTo(AppScreen.AirportBoard); e.Handled = true; return;
                case Key.D4: _state.NavigateTo(AppScreen.Settings); e.Handled = true; return;
            }
        }

        // テキスト入力欄やリストへフォーカスがあるときは数字キーでの画面切替を抑止する
        if (!meta && !ctrl && FocusManager?.GetFocusedElement() is not (TextBox or ComboBox or ListBox or ListBoxItem))
        {
            switch (e.Key)
            {
                case Key.D1:
                case Key.NumPad1:
                    _state.NavigateTo(AppScreen.Radar);
                    e.Handled = true;
                    break;
                case Key.D2:
                case Key.NumPad2:
                    _state.NavigateTo(AppScreen.FlightDetail);
                    e.Handled = true;
                    break;
                case Key.D3:
                case Key.NumPad3:
                    _state.NavigateTo(AppScreen.AirportBoard);
                    e.Handled = true;
                    break;
                case Key.D4:
                case Key.NumPad4:
                    _state.NavigateTo(AppScreen.Settings);
                    e.Handled = true;
                    break;
            }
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
