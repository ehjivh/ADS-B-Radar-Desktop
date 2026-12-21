using AdsbRadar.Windows.Rendering;
using AdsbRadar.Windows.Services;
using AdsbRadar.Core.Adsb;
using AdsbRadar.Core.Profiles;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace AdsbRadar.Windows.Views;

public sealed partial class RadarView : UserControl
{
    private AppStateController? _state;
    private List<RadarAircraftItem> _lastItems = [];

    public RadarView()
    {
        InitializeComponent();
    }

    public void Initialize(AppStateController state)
    {
        _state = state;
        _state.StateChanged += RefreshUi;
        _state.RadarSceneUpdated += OnRadarSceneUpdated;
        _state.ElapsedTick += UpdateHeaderStatus;
        RefreshUi();
    }

    public void ApplyTheme(ThemePalette palette)
    {
        RootGrid.Background = palette.BackgroundBrush;
        HeaderGrid.Background = palette.SurfaceBrush;
        HeaderDivider.Background = palette.DividerBrush;
        PaneDivider.Background = palette.DividerBrush;
        RightPaneScroll.Background = palette.SurfaceBrush;
        PaneSectionLine.Background = palette.DividerBrush;

        ProfileNameText.Foreground = palette.ForegroundBrush;
        ProfileArrowText.Foreground = palette.MutedTextBrush;
        FetchStatusText.Foreground = _state?.RadarError is not null ? palette.DangerBrush : palette.LabelGrayBrush;

        RangeHeading.Foreground = palette.ForegroundBrush;
        SelectedHeading.Foreground = palette.ForegroundBrush;
        NoSelectionText.Foreground = palette.MutedTextBrush;
        SelTitleText.Foreground = palette.SelectedAircraftBrush;
        SelHintText.Foreground = palette.MutedTextBrush;

        foreach (var lbl in new[] { SelLblDist, SelLblAlt, SelLblSpd, SelLblIcao })
            lbl.Foreground = palette.LabelGrayBrush;
        foreach (var val in new[] { SelValDist, SelValAlt, SelValSpd, SelValIcao })
            val.Foreground = palette.ForegroundBrush;
        foreach (var div in new[] { SelDiv0, SelDiv1, SelDiv2, SelDiv3, SelDiv4 })
            div.Background = palette.DividerBrush;

        ManualRefreshBtn.Background = palette.SurfaceBrush;
        ManualRefreshBtn.Foreground = palette.ForegroundBrush;
        ManualRefreshBtn.BorderBrush = palette.DividerBrush;

        OpenDetailBtn.Background = palette.SurfaceBrush;
        OpenDetailBtn.Foreground = palette.AccentBrush;
        OpenDetailBtn.BorderBrush = palette.AccentBrush;

        UpdateRangeButtons(palette);
        RadarCanvas.Invalidate();
    }

    private void OnRadarSceneUpdated()
    {
        UpdateHeaderStatus();
        UpdateSelectionPane();
        RadarCanvas.Invalidate();
    }

    private void RefreshUi()
    {
        if (_state is null) return;
        ProfileNameText.Text = _state.CurrentProfile.Name;
        UpdateHeaderStatus();
        UpdateRangeButtons(_state.Palette);
        UpdateSelectionPane();
        RadarCanvas.Invalidate();
    }

    private void UpdateHeaderStatus()
    {
        if (_state is null) return;

        if (_state.IsRadarFetching)
        {
            FetchStatusText.Text = _state.LastRadarFetchEpoch.HasValue
                ? $"取得中…（前回 {DisplayFormatHelper.FormatLocalTime(_state.LastRadarFetchEpoch.Value)}）"
                : "取得中…";
            FetchStatusText.Foreground = _state.Palette.LabelGrayBrush;
            FetchStatusText.FontWeight = Microsoft.UI.Text.FontWeights.Normal;
            return;
        }

        if (_state.RadarError is not null)
        {
            string prev = _state.LastRadarFetchEpoch.HasValue
                ? $"前回 {DisplayFormatHelper.FormatLocalTime(_state.LastRadarFetchEpoch.Value)}・{DisplayFormatHelper.FormatElapsed(_state.LastRadarFetchEpoch)}"
                : "未取得";
            FetchStatusText.Text = $"取得失敗（{prev}）：{_state.RadarError}";
            FetchStatusText.Foreground = _state.Palette.DangerBrush;
            FetchStatusText.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
            return;
        }

        if (_state.LastRadarFetchEpoch.HasValue)
        {
            FetchStatusText.Text =
                $"取得 {DisplayFormatHelper.FormatLocalTime(_state.LastRadarFetchEpoch.Value)}（{DisplayFormatHelper.FormatElapsed(_state.LastRadarFetchEpoch)}）";
            FetchStatusText.Foreground = _state.Palette.LabelGrayBrush;
            FetchStatusText.FontWeight = Microsoft.UI.Text.FontWeights.Normal;
        }
        else
        {
            FetchStatusText.Text = "未取得";
            FetchStatusText.Foreground = _state.Palette.LabelGrayBrush;
            FetchStatusText.FontWeight = Microsoft.UI.Text.FontWeights.Normal;
        }
    }

    private void UpdateRangeButtons(ThemePalette palette)
    {
        int activeRange = _state?.CurrentRangeKm ?? 50;
        var buttons = new (Button Btn, int Km)[]
        {
            (Range10Btn, 10),
            (Range30Btn, 30),
            (Range50Btn, 50),
            (Range100Btn, 100),
            (Range200Btn, 200)
        };

        foreach (var (btn, km) in buttons)
        {
            bool active = km == activeRange;
            btn.Background = active ? palette.AccentBrush : palette.SurfaceBrush;
            btn.Foreground = active ? palette.AccentForegroundBrush : palette.ForegroundBrush;
            btn.BorderBrush = active ? palette.AccentBrush : palette.DividerBrush;
            btn.FontWeight = active ? Microsoft.UI.Text.FontWeights.Bold : Microsoft.UI.Text.FontWeights.Normal;
        }
    }

    private void UpdateSelectionPane()
    {
        if (_state is null) return;
        var ac = _state.SelectedAircraft;
        if (ac is null)
        {
            NoSelectionText.Visibility = Visibility.Visible;
            SelectionPanel.Visibility = Visibility.Collapsed;
            return;
        }

        NoSelectionText.Visibility = Visibility.Collapsed;
        SelectionPanel.Visibility = Visibility.Visible;

        string name = DisplayFormatHelper.GetAircraftDisplayName(ac);
        string type = string.IsNullOrWhiteSpace(ac.TypeCode) ? "" : $"  {ac.TypeCode}";
        string lost = _state.IsSelectedSignalLost ? "（信号消失）" : "";
        SelTitleText.Text = $"{name}{type}{lost}";

        SelValDist.Text = $"{DisplayFormatHelper.FormatDistance(ac.DistanceKm)} / {DisplayFormatHelper.FormatHeading(ac.BearingDeg)}";
        SelValAlt.Text = $"{DisplayFormatHelper.FormatAltitude(ac, _state.Settings.Units)} / {DisplayFormatHelper.FormatBaroRate(ac.BaroRateFpm)}";
        SelValSpd.Text = $"{DisplayFormatHelper.FormatSpeed(ac.GroundSpeedKt, _state.Settings.Units)} / {DisplayFormatHelper.FormatHeading(ac.TrackDeg)}";
        SelValIcao.Text = ac.Hex;
    }

    private void OnRadarDraw(CanvasControl sender, CanvasDrawEventArgs args)
    {
        if (_state is null) return;

        float width = (float)sender.ActualWidth;
        float height = (float)sender.ActualHeight;
        var geom = RadarRenderer.ComputeGeometry(width, height);
        _lastItems = RadarRenderer.BuildScreenItems(_state.Aircraft, _state.CurrentProfile, _state.CurrentRangeKm, geom);

        RadarRenderer.Draw(
            args.DrawingSession,
            width,
            height,
            _state.CurrentProfile,
            _state.CurrentRangeKm,
            _state.Aircraft,
            _state.SelectedHex,
            _state.Settings,
            _state.CurrentMapScene,
            _state.IsMapGenerating,
            _state.AirportDataset,
            _state.Palette,
            _state.GetAircraftTrailsSnapshot());
    }

    private void OnRadarPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_state is null) return;
        var point = e.GetCurrentPoint(RadarCanvas).Position;
        var hit = RadarRenderer.HitTest(_lastItems, (float)point.X, (float)point.Y);
        _state.SelectAircraft(hit?.Hex, openDetailIfSame: hit is not null);
    }

    private void OnRadarDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (_state is null) return;
        var point = e.GetPosition(RadarCanvas);
        var hit = RadarRenderer.HitTest(_lastItems, (float)point.X, (float)point.Y);
        if (hit is not null)
        {
            _state.OpenFlightDetail(hit);
        }
    }

    private void OnRangeClick(object sender, RoutedEventArgs e)
    {
        if (_state is null) return;
        if (sender is Button { Tag: string tag } && int.TryParse(tag, out int km))
        {
            _state.SetRangeKm(km);
        }
    }

    private async void OnManualRefreshClick(object sender, RoutedEventArgs e)
    {
        if (_state is null) return;
        await _state.RefreshRadarAsync(force: true);
    }

    private void OnOpenDetailClick(object sender, RoutedEventArgs e)
    {
        if (_state?.SelectedAircraft is not null)
        {
            _state.OpenFlightDetail(_state.SelectedAircraft);
        }
    }

    private async void OnProfileClick(object sender, RoutedEventArgs e)
    {
        if (_state is null) return;

        var profiles = ProfileCatalog.GetAll(_state.ProfileState);
        var list = new ListView
        {
            SelectionMode = ListViewSelectionMode.Single,
            MaxHeight = 360,
            MinWidth = 360
        };

        int selectedIdx = -1;
        for (int i = 0; i < profiles.Count; i++)
        {
            var p = profiles[i];
            string badge = string.Equals(p.Id, _state.ProfileState.DefaultId, StringComparison.Ordinal) ? " [既定]" : "";
            string kind = p.IsBuiltin ? "組み込み" : "ユーザー";
            list.Items.Add(new ListViewItem
            {
                Content = $"{p.Name}{badge}（{p.DefaultRangeKm} km / {kind}）",
                Tag = p.Id
            });
            if (string.Equals(p.Id, _state.CurrentProfile.Id, StringComparison.Ordinal))
            {
                selectedIdx = i;
            }
        }
        list.SelectedIndex = selectedIdx;

        var dialog = new ContentDialog
        {
            Title = "空域プロファイルの選択",
            Content = list,
            PrimaryButtonText = "切り替える",
            CloseButtonText = "キャンセル",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = RootGrid.XamlRoot,
            RequestedTheme = _state.IsDarkTheme ? ElementTheme.Dark : ElementTheme.Light
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary
            && list.SelectedItem is ListViewItem { Tag: string id })
        {
            _state.SelectProfile(id);
        }
    }
}
