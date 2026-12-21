using AdsbRadar.Core.Profiles;
using AdsbRadar.Mac.Rendering;
using AdsbRadar.Mac.Services;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace AdsbRadar.Mac.Views;

public partial class RadarView : UserControl
{
    private AppStateController? _state;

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
        HeaderBorder.Background = palette.SurfaceBrush;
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
        UpdateCanvas();
    }

    private void OnRadarSceneUpdated()
    {
        UpdateHeaderStatus();
        UpdateSelectionPane();
        UpdateCanvas();
    }

    private void RefreshUi()
    {
        if (_state is null) return;
        ProfileNameText.Text = _state.CurrentProfile.Name;
        UpdateHeaderStatus();
        UpdateRangeButtons(_state.Palette);
        UpdateSelectionPane();
        UpdateCanvas();
    }

    private void UpdateCanvas()
    {
        if (_state is null) return;
        RadarCanvas.Update(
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

    private void UpdateHeaderStatus()
    {
        if (_state is null) return;

        if (_state.IsRadarFetching)
        {
            FetchStatusText.Text = _state.LastRadarFetchEpoch.HasValue
                ? $"取得中…（前回 {DisplayFormatHelper.FormatLocalTime(_state.LastRadarFetchEpoch.Value)}）"
                : "取得中…";
            FetchStatusText.Foreground = _state.Palette.LabelGrayBrush;
            FetchStatusText.FontWeight = FontWeight.Normal;
            return;
        }

        if (_state.RadarError is not null)
        {
            string prev = _state.LastRadarFetchEpoch.HasValue
                ? $"前回 {DisplayFormatHelper.FormatLocalTime(_state.LastRadarFetchEpoch.Value)}・{DisplayFormatHelper.FormatElapsed(_state.LastRadarFetchEpoch)}"
                : "未取得";
            FetchStatusText.Text = $"取得失敗（{prev}）：{_state.RadarError}";
            FetchStatusText.Foreground = _state.Palette.DangerBrush;
            FetchStatusText.FontWeight = FontWeight.SemiBold;
            return;
        }

        if (_state.LastRadarFetchEpoch.HasValue)
        {
            FetchStatusText.Text =
                $"取得 {DisplayFormatHelper.FormatLocalTime(_state.LastRadarFetchEpoch.Value)}（{DisplayFormatHelper.FormatElapsed(_state.LastRadarFetchEpoch)}）";
            FetchStatusText.Foreground = _state.Palette.LabelGrayBrush;
            FetchStatusText.FontWeight = FontWeight.Normal;
        }
        else
        {
            FetchStatusText.Text = "未取得";
            FetchStatusText.Foreground = _state.Palette.LabelGrayBrush;
            FetchStatusText.FontWeight = FontWeight.Normal;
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
            btn.FontWeight = active ? FontWeight.Bold : FontWeight.Normal;
        }
    }

    private void UpdateSelectionPane()
    {
        if (_state is null) return;
        var ac = _state.SelectedAircraft;
        if (ac is null)
        {
            NoSelectionText.IsVisible = true;
            SelectionPanel.IsVisible = false;
            return;
        }

        NoSelectionText.IsVisible = false;
        SelectionPanel.IsVisible = true;

        string name = DisplayFormatHelper.GetAircraftDisplayName(ac);
        string type = string.IsNullOrWhiteSpace(ac.TypeCode) ? "" : $"  {ac.TypeCode}";
        string lost = _state.IsSelectedSignalLost ? "（信号消失）" : "";
        SelTitleText.Text = $"{name}{type}{lost}";

        SelValDist.Text = $"{DisplayFormatHelper.FormatDistance(ac.DistanceKm)} / {DisplayFormatHelper.FormatHeading(ac.BearingDeg)}";
        SelValAlt.Text = $"{DisplayFormatHelper.FormatAltitude(ac, _state.Settings.Units)} / {DisplayFormatHelper.FormatBaroRate(ac.BaroRateFpm)}";
        SelValSpd.Text = $"{DisplayFormatHelper.FormatSpeed(ac.GroundSpeedKt, _state.Settings.Units)} / {DisplayFormatHelper.FormatHeading(ac.TrackDeg)}";
        SelValIcao.Text = ac.Hex;
    }

    private void OnRadarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_state is null) return;
        var current = e.GetCurrentPoint(RadarCanvas);
        if (!current.Properties.IsLeftButtonPressed) return;
        var hit = RadarCanvas.HitTest(current.Position);
        _state.SelectAircraft(hit?.Hex, openDetailIfSame: hit is not null);
    }

    private void OnRadarDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (_state is null) return;
        var point = e.GetPosition(RadarCanvas);
        var hit = RadarCanvas.HitTest(point);
        if (hit is not null)
        {
            _state.OpenFlightDetail(hit);
        }
    }

    private void OnRangeClick(object? sender, RoutedEventArgs e)
    {
        if (_state is null) return;
        if (sender is Button { Tag: string tag } && int.TryParse(tag, out int km))
        {
            _state.SetRangeKm(km);
        }
    }

    private async void OnManualRefreshClick(object? sender, RoutedEventArgs e)
    {
        if (_state is null) return;
        await _state.RefreshRadarAsync(force: true);
    }

    private void OnOpenDetailClick(object? sender, RoutedEventArgs e)
    {
        if (_state?.SelectedAircraft is not null)
        {
            _state.OpenFlightDetail(_state.SelectedAircraft);
        }
    }

    private async void OnProfileClick(object? sender, RoutedEventArgs e)
    {
        if (_state is null) return;
        var owner = TopLevel.GetTopLevel(this) as Window;
        if (owner is null) return;

        var palette = _state.Palette;
        var list = new ListBox
        {
            SelectionMode = SelectionMode.Single,
            Background = palette.BackgroundBrush,
            BorderBrush = palette.DividerBrush,
            BorderThickness = new Thickness(1),
        };

        var profiles = ProfileCatalog.GetAll(_state.ProfileState);
        int selectedIdx = -1;
        for (int i = 0; i < profiles.Count; i++)
        {
            var p = profiles[i];
            string badge = string.Equals(p.Id, _state.ProfileState.DefaultId, StringComparison.Ordinal) ? " [既定]" : "";
            string kind = p.IsBuiltin ? "組み込み" : "ユーザー";
            list.Items.Add(new ListBoxItem
            {
                Content = $"{p.Name}{badge}（{p.DefaultRangeKm} km / {kind}）",
                Tag = p.Id,
            });
            if (string.Equals(p.Id, _state.CurrentProfile.Id, StringComparison.Ordinal))
            {
                selectedIdx = i;
            }
        }
        list.SelectedIndex = selectedIdx;

        var dialog = DialogHelper.CreateModalWindow("空域プロファイルの選択", 460, 420, palette, canResize: true);
        var cancelBtn = DialogHelper.CreateStyledButton("キャンセル", palette);
        cancelBtn.Click += (_, _) => dialog.Close();

        var switchBtn = DialogHelper.CreateStyledButton("切り替える", palette, primary: true);
        switchBtn.Click += (_, _) =>
        {
            if (list.SelectedItem is ListBoxItem { Tag: string id })
            {
                dialog.Close(id);
            }
            else
            {
                dialog.Close();
            }
        };

        dialog.Content = new Border
        {
            Padding = new Thickness(18),
            Child = new Grid
            {
                RowDefinitions = new RowDefinitions("*,Auto"),
                RowSpacing = 12,
                Children =
                {
                    list,
                    new StackPanel
                    {
                        [Grid.RowProperty] = 1,
                        Orientation = Orientation.Horizontal,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Spacing = 10,
                        Children = { cancelBtn, switchBtn },
                    },
                },
            },
        };

        string? chosenId = await dialog.ShowDialog<string?>(owner);
        if (!string.IsNullOrEmpty(chosenId))
        {
            _state.SelectProfile(chosenId);
        }
    }
}
