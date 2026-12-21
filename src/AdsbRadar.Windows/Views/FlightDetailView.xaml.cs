using AdsbRadar.Core.Adsb;
using AdsbRadar.Core.AirLabs;
using AdsbRadar.Core.History;
using AdsbRadar.Core.Routes;
using AdsbRadar.Core.Theme;
using AdsbRadar.Windows.Rendering;
using AdsbRadar.Windows.Services;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AdsbRadar.Windows.Views;

public sealed partial class FlightDetailView : UserControl
{
    private AppStateController? _state;

    public FlightDetailView()
    {
        InitializeComponent();
    }

    public void Initialize(AppStateController state)
    {
        _state = state;
        _state.FlightDetailUpdated += RefreshUi;
        _state.ElapsedTick += RefreshElapsedOnly;
        RefreshUi();
    }

    public void ApplyTheme(ThemePalette palette)
    {
        RootGrid.Background = palette.BackgroundBrush;
        HeaderGrid.Background = palette.SurfaceBrush;
        HeaderDivider.Background = palette.DividerBrush;
        DetailCard.Background = palette.SurfaceBrush;
        DetailCard.BorderBrush = palette.DividerBrush;
        ActionTopDivider.Background = palette.DividerBrush;
        ActionBarBorder.Background = palette.SurfaceBrush;
        RightSectionDiv.Background = palette.DividerBrush;

        HeaderText.Foreground = palette.ForegroundBrush;
        EmptyText.Foreground = palette.MutedTextBrush;
        SparkHeading.Foreground = palette.ForegroundBrush;
        SparkStatsText.Foreground = palette.LabelGrayBrush;
        SparkCaptionText.Foreground = palette.MutedTextBrush;
        RouteHeading.Foreground = palette.ForegroundBrush;
        RouteAirlineText.Foreground = palette.ForegroundBrush;
        RouteOriginText.Foreground = palette.ForegroundBrush;
        RouteDestText.Foreground = palette.ForegroundBrush;
        RouteStatusText.Foreground = palette.LabelGrayBrush;
        RouteDisclaimerText.Foreground = palette.MutedTextBrush;

        var labels = new[]
        {
            LblCallsign, LblHex, LblReg, LblType, LblAlt, LblSpeed,
            LblHeading, LblBaro, LblSquawk, LblDist, LblBearing, LblPosition, LblFreshness
        };
        foreach (var l in labels) l.Foreground = palette.LabelGrayBrush;

        var values = new[]
        {
            ValCallsign, ValHex, ValReg, ValType, ValAlt, ValSpeed,
            ValHeading, ValBaro, ValSquawk, ValDist, ValBearing, ValPosition, ValFreshness
        };
        foreach (var v in values) v.Foreground = palette.ForegroundBrush;

        var dividers = new[]
        {
            RowDiv1, RowDiv2, RowDiv3, RowDiv4, RowDiv5, RowDiv6,
            RowDiv7, RowDiv8, RowDiv9, RowDiv10, RowDiv11, RowDiv12
        };
        foreach (var d in dividers) d.Background = palette.DividerBrush;

        RouteActionBtn.Background = palette.SurfaceBrush;
        RouteActionBtn.Foreground = palette.AccentBrush;
        RouteActionBtn.BorderBrush = palette.AccentBrush;

        RefreshTelemetryBtn.Background = palette.SurfaceBrush;
        RefreshTelemetryBtn.Foreground = palette.ForegroundBrush;
        RefreshTelemetryBtn.BorderBrush = palette.DividerBrush;

        ApplySemanticColors(palette);
        SparklineCanvas.Invalidate();
        RouteArcCanvas.Invalidate();
    }

    private void ApplySemanticColors(ThemePalette palette)
    {
        var ac = _state?.SelectedAircraft;
        if (ac is null)
        {
            ValBaro.Foreground = palette.ForegroundBrush;
            ValFreshness.Foreground = palette.ForegroundBrush;
            return;
        }

        ValBaro.Foreground = ThemeColorSchemes.ClassifyVerticalRate(ac.BaroRateFpm) switch
        {
            VerticalRateTrend.Climbing => palette.ClimbBrush,
            VerticalRateTrend.Descending => palette.DescentBrush,
            _ => palette.ForegroundBrush,
        };

        ValFreshness.Foreground = _state!.IsSelectedSignalLost
            ? palette.DangerBrush
            : (ac.Freshness == AircraftFreshness.Stale ? palette.WarningBrush : palette.ForegroundBrush);
    }

    private void RefreshElapsedOnly()
    {
        if (_state?.SelectedAircraft is not null && Visibility == Visibility.Visible)
        {
            ValFreshness.Text = DisplayFormatHelper.FormatFreshness(_state.SelectedAircraft, _state.IsSelectedSignalLost);
        }
    }

    private void RefreshUi()
    {
        if (_state is null) return;
        var ac = _state.SelectedAircraft;
        if (ac is null)
        {
            HeaderText.Text = "便詳細";
            EmptyText.Visibility = Visibility.Visible;
            ContentScroll.Visibility = Visibility.Collapsed;
            RouteActionBtn.IsEnabled = false;
            return;
        }

        EmptyText.Visibility = Visibility.Collapsed;
        ContentScroll.Visibility = Visibility.Visible;

        string name = DisplayFormatHelper.GetAircraftDisplayName(ac);
        HeaderText.Text = _state.IsSelectedSignalLost ? $"便詳細：{name}（信号消失）" : $"便詳細：{name}";

        var units = _state.Settings.Units;
        string? cleanCs = AdsbFiClient.CleanCallsign(ac.Callsign);

        ValCallsign.Text = cleanCs ?? "不明";
        ValHex.Text = ac.Hex;
        ValReg.Text = string.IsNullOrWhiteSpace(ac.Registration) ? "不明" : ac.Registration.Trim();
        ValType.Text = string.IsNullOrWhiteSpace(ac.TypeCode) ? "不明" : ac.TypeCode.Trim();
        ValAlt.Text = DisplayFormatHelper.FormatAltitude(ac, units, includeFlightLevel: true);
        ValSpeed.Text = DisplayFormatHelper.FormatSpeed(ac.GroundSpeedKt, units);
        ValHeading.Text = DisplayFormatHelper.FormatHeading(ac.TrackDeg);
        ValBaro.Text = DisplayFormatHelper.FormatBaroRate(ac.BaroRateFpm);
        ValSquawk.Text = string.IsNullOrWhiteSpace(ac.Squawk) ? "不明" : ac.Squawk.Trim();
        ValDist.Text = DisplayFormatHelper.FormatDistance(ac.DistanceKm);
        ValBearing.Text = DisplayFormatHelper.FormatHeading(ac.BearingDeg);
        ValPosition.Text = AdsbFiClient.FormatPositionText(ac.Lat, ac.Lon, _state.DetailFullPrecision);
        ValFreshness.Text = DisplayFormatHelper.FormatFreshness(ac, _state.IsSelectedSignalLost);
        ApplySemanticColors(_state.Palette);

        // スパークライン統計（枠外見出し）
        var samples = _state.GetSelectedHistorySamples();
        var spark = AircraftHistoryBuffer.BuildSparkline(samples, 200, 100, _state.Settings.PollIntervalSeconds * 2L);
        if (spark.MaxAltitudeFt.HasValue && spark.MinAltitudeFt.HasValue)
        {
            string maxStr = DisplayFormatHelper.FormatAltitudeValue(spark.MaxAltitudeFt, units);
            string minStr = DisplayFormatHelper.FormatAltitudeValue(spark.MinAltitudeFt, units);
            string curStr = DisplayFormatHelper.FormatAltitude(ac, units);
            SparkStatsText.Text = $"最高 {maxStr} / 最低 {minStr} / 現在 {curStr}";
        }
        else
        {
            SparkStatsText.Text = $"現在 {DisplayFormatHelper.FormatAltitude(ac, units)}";
        }
        SparklineCanvas.Invalidate();

        // 推定経路表示
        bool hasUsableCallsign = !string.IsNullOrEmpty(AdsbdbRouteClient.UsableCallsign(cleanCs));
        UpdateRouteDisplay(hasUsableCallsign);

        RouteActionBtn.IsEnabled = hasUsableCallsign || _state.IsDetailRouteFetching;
        RouteActionBtn.Content = _state.IsDetailRouteFetching ? "照会を中止" : "経路を再照会";
    }

    private void UpdateRouteDisplay(bool hasUsableCallsign)
    {
        if (_state is null) return;

        RouteAirlineText.Visibility = Visibility.Collapsed;
        RouteOriginText.Visibility = Visibility.Collapsed;
        RouteDestText.Visibility = Visibility.Collapsed;
        RouteArcCanvas.Visibility = Visibility.Collapsed;
        RouteStatusText.Visibility = Visibility.Visible;

        if (!hasUsableCallsign)
        {
            RouteStatusText.Text = "コールサインがないため照会できません。";
            return;
        }
        if (_state.IsDetailRouteFetching)
        {
            RouteStatusText.Text = "照会中…";
            return;
        }
        if (_state.IsDetailRouteCancelled)
        {
            RouteStatusText.Text = "照会を中止しました。";
            return;
        }

        switch (_state.DetailRouteStatus)
        {
            case RouteLookupStatus.Found when _state.DetailRoute is not null:
            {
                RouteStatusText.Visibility = Visibility.Collapsed;
                var route = _state.DetailRoute;
                RouteArcCanvas.Visibility = Visibility.Visible;
                RouteArcCanvas.Invalidate();
                if (!string.IsNullOrWhiteSpace(route.Airline))
                {
                    RouteAirlineText.Text = route.Airline;
                    RouteAirlineText.Visibility = Visibility.Visible;
                }
                RouteOriginText.Text =
                    $"出発：{AdsbdbRouteClient.FormatAirportShortText(route.Origin, (iata, name) => AirLabsLogic.GetShortName(iata, name))}";
                RouteDestText.Text =
                    $"到着：{AdsbdbRouteClient.FormatAirportShortText(route.Destination, (iata, name) => AirLabsLogic.GetShortName(iata, name))}";
                RouteOriginText.Visibility = Visibility.Visible;
                RouteDestText.Visibility = Visibility.Visible;
                break;
            }
            case RouteLookupStatus.NotFound:
                RouteStatusText.Text = "経路情報なし。";
                break;
            case RouteLookupStatus.Error:
                RouteStatusText.Text = string.IsNullOrWhiteSpace(_state.DetailRouteError)
                    ? "経路照会に失敗しました。"
                    : $"経路照会に失敗しました：{_state.DetailRouteError}";
                break;
            default:
                RouteStatusText.Text = "未照会（「経路を再照会」で取得できます）。";
                break;
        }
    }

    private void OnSparklineDraw(CanvasControl sender, CanvasDrawEventArgs args)
    {
        if (_state is null) return;
        SparklineRenderer.Draw(
            args.DrawingSession,
            (float)sender.ActualWidth,
            (float)sender.ActualHeight,
            _state.GetSelectedHistorySamples(),
            _state.Settings.PollIntervalSeconds,
            _state.Palette);
    }

    private void OnRouteArcDraw(CanvasControl sender, CanvasDrawEventArgs args)
    {
        if (_state is null) return;
        var route = _state.DetailRouteStatus == RouteLookupStatus.Found ? _state.DetailRoute : null;
        RouteArcRenderer.Draw(
            args.DrawingSession,
            (float)sender.ActualWidth,
            (float)sender.ActualHeight,
            route,
            _state.Palette);
    }

    private void OnTogglePositionPrecision(object sender, RoutedEventArgs e)
    {
        if (_state?.SelectedAircraft is null) return;
        _state.DetailFullPrecision = !_state.DetailFullPrecision;
        ValPosition.Text = AdsbFiClient.FormatPositionText(
            _state.SelectedAircraft.Lat,
            _state.SelectedAircraft.Lon,
            _state.DetailFullPrecision);
    }

    private async void OnRouteActionClick(object sender, RoutedEventArgs e)
    {
        if (_state is null) return;
        if (_state.IsDetailRouteFetching)
        {
            _state.CancelDetailRoute();
        }
        else
        {
            await _state.QueryDetailRouteAsync(forceRefresh: true);
        }
    }

    private async void OnRefreshTelemetryClick(object sender, RoutedEventArgs e)
    {
        if (_state is null) return;
        await _state.RefreshRadarAsync(force: true);
    }
}
