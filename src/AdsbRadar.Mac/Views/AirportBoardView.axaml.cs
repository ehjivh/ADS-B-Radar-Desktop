using AdsbRadar.Core.Adsb;
using AdsbRadar.Core.AirLabs;
using AdsbRadar.Core.Airports;
using AdsbRadar.Core.Theme;
using AdsbRadar.Mac.Rendering;
using AdsbRadar.Mac.Services;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace AdsbRadar.Mac.Views;

public partial class AirportBoardView : UserControl
{
    private AppStateController? _state;

    public AirportBoardView()
    {
        InitializeComponent();
    }

    public void Initialize(AppStateController state)
    {
        _state = state;
        _state.AirportBoardUpdated += RefreshUi;
        _state.StateChanged += RefreshUi;
        RefreshUi();
    }

    public void ApplyTheme(ThemePalette palette)
    {
        RootGrid.Background = palette.BackgroundBrush;
        HeaderBorder.Background = palette.SurfaceBrush;
        HeaderDivider.Background = palette.DividerBrush;
        ControlBarBorder.Background = palette.BackgroundBrush;
        HeaderText.Foreground = palette.ForegroundBrush;
        BoardStatusText.Foreground = palette.LabelGrayBrush;
        NoticeTopDivider.BorderBrush = palette.WarningBrush;
        NoticeTopDivider.Background = palette.WarningBannerBackgroundBrush;
        FallbackLine1.Foreground = palette.WarningBannerForegroundBrush;
        FallbackLine2.Foreground = palette.WarningBannerForegroundBrush;
        ErrorLine.Foreground = palette.DangerBrush;

        foreach (var btn in new[] { PickAirportBtn, InputIataBtn, RefreshBoardBtn })
        {
            btn.Background = palette.SurfaceBrush;
            btn.Foreground = palette.ForegroundBrush;
            btn.BorderBrush = palette.DividerBrush;
        }

        RefreshUi();
    }

    private void RefreshUi()
    {
        if (_state is null) return;
        var palette = _state.Palette;

        var (airportName, _, _) = _state.ResolveAirportInfo(_state.SelectedAirportIata);
        HeaderText.Text = $"空港発着：{_state.SelectedAirportIata} {airportName}";

        bool isAirLabs = _state.IsUsingAirLabs;
        DirGroundBtn.IsVisible = !isAirLabs;

        bool arrActive = isAirLabs
            ? _state.AirportDirection == FlightDirection.Arrival
            : _state.NearbyCategory == NearbyFlightCategory.Arrival;
        bool depActive = isAirLabs
            ? _state.AirportDirection == FlightDirection.Departure
            : _state.NearbyCategory == NearbyFlightCategory.Departure;
        bool gndActive = !isAirLabs && _state.NearbyCategory == NearbyFlightCategory.Ground;

        ApplyToggleStyle(DirArrBtn, arrActive, palette);
        ApplyToggleStyle(DirDepBtn, depActive, palette);
        ApplyToggleStyle(DirGroundBtn, gndActive, palette);

        if (_state.IsAirportFetching)
        {
            BoardStatusText.Text = "取得中…";
        }
        else if (isAirLabs)
        {
            string fetched = _state.LastAirLabsFetchEpoch.HasValue
                ? $"取得 {DisplayFormatHelper.FormatLocalTime(_state.LastAirLabsFetchEpoch.Value)}（{DisplayFormatHelper.FormatElapsed(_state.LastAirLabsFetchEpoch)}）"
                : "未取得";
            BoardStatusText.Text = $"出典: AirLabs　{fetched}　照会 {_state.AirLabsSessionQueries}回";
        }
        else
        {
            string fetched = _state.LastNearbyFetchEpoch.HasValue
                ? $"取得 {DisplayFormatHelper.FormatLocalTime(_state.LastNearbyFetchEpoch.Value)}（{DisplayFormatHelper.FormatElapsed(_state.LastNearbyFetchEpoch)}）"
                : "未取得";
            BoardStatusText.Text = $"近傍推定　{fetched}";
        }

        BuildTable(palette, isAirLabs);
        UpdateFooterNotices(isAirLabs);
    }

    private static void ApplyToggleStyle(Button btn, bool active, ThemePalette palette)
    {
        btn.Background = active ? palette.AccentBrush : palette.SurfaceBrush;
        btn.Foreground = active ? palette.AccentForegroundBrush : palette.ForegroundBrush;
        btn.BorderBrush = active ? palette.AccentBrush : palette.DividerBrush;
        btn.FontWeight = active ? FontWeight.Bold : FontWeight.Normal;
    }

    private void UpdateFooterNotices(bool isAirLabs)
    {
        if (_state is null) return;
        var palette = _state.Palette;

        if (!isAirLabs)
        {
            bool apiOff = !_state.Settings.AirLabsApiEnabled;
            FallbackLine1.Text = apiOff
                ? "推定表示（API利用OFF）：adsb.fi 近傍推定。時刻表・遅延は分かりません。"
                : "推定表示（APIキー未設定）：adsb.fi 近傍推定。時刻表・遅延は分かりません。";
            FallbackLine2.Text = apiOff
                ? "設定の「取得」タブで「AirLabs API を使う」を ON にすると発着表になります。"
                : "設定の「取得」タブで AirLabs API キーを登録すると発着表になります。";
            FallbackLine1.IsVisible = true;
            FallbackLine2.IsVisible = true;
            NoticeTopDivider.Background = palette.WarningBannerBackgroundBrush;
            NoticeTopDivider.BorderBrush = palette.WarningBannerBorderBrush;
        }
        else
        {
            FallbackLine1.IsVisible = false;
            FallbackLine2.IsVisible = false;
            NoticeTopDivider.Background = palette.ChipDangerBgBrush;
            NoticeTopDivider.BorderBrush = palette.ChipDangerBorderBrush;
        }

        if (!string.IsNullOrWhiteSpace(_state.AirportError))
        {
            ErrorLine.Text = _state.AirportShowingStale
                ? $"更新失敗（前回結果を表示）：{_state.AirportError}"
                : $"取得失敗：{_state.AirportError}";
            ErrorLine.IsVisible = true;
        }
        else
        {
            ErrorLine.IsVisible = false;
        }

        NoticeTopDivider.IsVisible = FallbackLine1.IsVisible || ErrorLine.IsVisible;
    }

    private void BuildTable(ThemePalette palette, bool isAirLabs)
    {
        TableHeaderHost.Children.Clear();
        TableRowsPanel.Children.Clear();

        if (_state is null) return;

        if (isAirLabs)
        {
            var dir = _state.AirportDirection;
            string col3 = dir == FlightDirection.Arrival ? "出発地" : "行先";
            string col5 = dir == FlightDirection.Arrival ? "T・G・手荷物" : "T・ゲート";
            TableHeaderHost.Children.Add(CreateHeaderRow(
                [("時刻", 2.0), ("便名", 2.0), (col3, 2.4), ("状態", 1.8), (col5, 1.8)],
                palette));

            if (_state.AirLabsFlights.Count == 0)
            {
                TableRowsPanel.Children.Add(CreateMessageRow(
                    _state.IsAirportFetching ? "読み込み中…" : "表示する便がありません。",
                    palette));
                return;
            }

            long utcOffset = AirLabsLogic.GetLocalUtcOffsetSeconds();
            foreach (var flight in _state.AirLabsFlights)
            {
                string timeText = AirLabsLogic.FormatTimePairText(flight, dir, utcOffset);
                string flightText = AirLabsLogic.FormatFlightLabel(flight);
                string otherText = AirLabsLogic.FormatCounterpartText(flight.OtherIata);
                string termText = AirLabsLogic.FormatTerminalGateText(flight, dir);
                bool delayBadge = AirLabsLogic.ShouldShowDelayBadge(flight);

                string statusText = flight.DelayMinutes.HasValue && flight.DelayMinutes.Value > 0 && delayBadge
                    ? $"遅延 +{Math.Round(flight.DelayMinutes.Value)}分"
                    : flight.StatusJa;

                TableRowsPanel.Children.Add(CreateAirLabsRow(
                    flight, timeText, flightText, otherText, statusText, delayBadge, termText, palette));
            }
        }
        else
        {
            TableHeaderHost.Children.Add(CreateHeaderRow(
                [("便名", 2.0), ("状態", 1.3), ("経路", 2.2), ("距離", 1.5), ("高度", 1.5), ("速度", 1.5)],
                palette));

            var nearby = _state.GetCurrentNearbyList();
            if (nearby.Count == 0)
            {
                TableRowsPanel.Children.Add(CreateMessageRow(
                    _state.IsAirportFetching ? "読み込み中…" : "該当する航空機がありません（半径 30 km）。",
                    palette));
                return;
            }

            foreach (var ac in nearby)
            {
                string name = DisplayFormatHelper.GetAircraftDisplayName(ac);
                string route = _state.NearbyRouteTexts.TryGetValue(ac.Hex, out string? r) ? r : "—";
                string dist = DisplayFormatHelper.FormatDistance(ac.DistanceKm);
                string alt = DisplayFormatHelper.FormatAltitude(ac, _state.Settings.Units);
                string spd = DisplayFormatHelper.FormatSpeed(ac.GroundSpeedKt, _state.Settings.Units);

                TableRowsPanel.Children.Add(CreateNearbyRow(ac, _state.NearbyCategory, name, route, dist, alt, spd, palette));
            }
        }
    }

    private static Border CreateHeaderRow(IReadOnlyList<(string Title, double Weight)> columns, ThemePalette palette)
    {
        var grid = new Grid { MinHeight = 40 };
        for (int i = 0; i < columns.Count; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(columns[i].Weight, GridUnitType.Star));
            var cell = new Border
            {
                BorderBrush = palette.DividerBrush,
                BorderThickness = i == 0 ? new Thickness(0) : new Thickness(1, 0, 0, 0),
                Padding = new Thickness(8, 6, 8, 6),
                Child = new TextBlock
                {
                    Text = columns[i].Title,
                    FontSize = 14,
                    FontWeight = FontWeight.Bold,
                    Foreground = palette.ForegroundBrush,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextWrapping = TextWrapping.Wrap,
                },
            };
            Grid.SetColumn(cell, i);
            grid.Children.Add(cell);
        }

        return new Border
        {
            Background = palette.HeaderBackgroundBrush,
            BorderBrush = palette.DividerBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(ThemePalette.CornerRadiusPx, ThemePalette.CornerRadiusPx, 0, 0),
            Child = grid,
        };
    }

    private static Border CreateMessageRow(string message, ThemePalette palette) => new()
    {
        Background = palette.SurfaceBrush,
        BorderBrush = palette.DividerBrush,
        BorderThickness = new Thickness(1, 0, 1, 1),
        Padding = new Thickness(12, 20, 12, 20),
        Child = new TextBlock
        {
            Text = message,
            FontSize = 14,
            Foreground = palette.MutedTextBrush,
            TextWrapping = TextWrapping.Wrap,
        },
    };

    private static Border CreateChip(
        string text,
        IBrush background,
        IBrush border,
        IBrush foreground,
        bool bold = false) => new()
    {
        Background = background,
        BorderBrush = border,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(ThemePalette.CornerRadiusPx),
        Padding = new Thickness(7, 2, 7, 2),
        VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock
        {
            Text = text,
            FontSize = 12.5,
            FontWeight = bold ? FontWeight.Bold : FontWeight.SemiBold,
            Foreground = foreground,
            TextWrapping = TextWrapping.Wrap,
        },
    };

    private Button CreateAirLabsRow(
        ScheduledFlight flight,
        string timeText,
        string flightText,
        string otherText,
        string statusText,
        bool delayBadge,
        string termText,
        ThemePalette palette)
    {
        var grid = new Grid { MinHeight = 42 };
        double[] weights = [2.0, 2.0, 2.4, 1.8, 1.8];
        foreach (double w in weights)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(w, GridUnitType.Star));
        }

        AddTextCell(grid, 0, timeText, true, palette, hasLeftBorder: false);
        AddTextCell(grid, 1, flightText, false, palette, hasLeftBorder: true);
        AddTextCell(grid, 2, otherText, false, palette, hasLeftBorder: true);

        var statusContainer = new Border
        {
            BorderBrush = palette.DividerBrush,
            BorderThickness = new Thickness(1, 0, 0, 0),
            Padding = new Thickness(8, 5, 8, 5),
        };
        var delaySeverity = ThemeColorSchemes.ClassifyDelay(flight.DelayMinutes);
        if (delayBadge || delaySeverity == DelaySeverity.Severe)
        {
            // 30分以上の遅延は赤系の反転バッジを維持
            statusContainer.Child = CreateChip(
                statusText,
                palette.DangerBrush,
                palette.DangerBrush,
                palette.DangerForegroundBrush,
                bold: true);
        }
        else
        {
            var chips = new WrapPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
            };

            bool isCancelled = string.Equals(flight.Status, "cancelled", StringComparison.OrdinalIgnoreCase);
            bool isLanded = string.Equals(flight.Status, "landed", StringComparison.OrdinalIgnoreCase);
            bool isActive = string.Equals(flight.Status, "active", StringComparison.OrdinalIgnoreCase);

            var statusChip = isCancelled
                ? CreateChip(flight.StatusJa, palette.ChipDangerBgBrush, palette.ChipDangerBorderBrush, palette.ChipDangerFgBrush, bold: true)
                : isLanded
                    ? CreateChip(flight.StatusJa, palette.ChipArrivalBgBrush, palette.ChipArrivalBorderBrush, palette.ChipArrivalFgBrush)
                    : isActive
                        ? CreateChip(flight.StatusJa, palette.ChipDepartureBgBrush, palette.ChipDepartureBorderBrush, palette.ChipDepartureFgBrush)
                        : CreateChip(flight.StatusJa, palette.ChipGroundBgBrush, palette.ChipGroundBorderBrush, palette.ChipGroundFgBrush);
            statusChip.Margin = new Thickness(0, 1, 4, 1);
            chips.Children.Add(statusChip);

            if (delaySeverity == DelaySeverity.Moderate)
            {
                var dChip = CreateChip(
                    $"+{Math.Round(flight.DelayMinutes!.Value)}分",
                    palette.ChipDelayModerateBgBrush,
                    palette.ChipDelayModerateBorderBrush,
                    palette.ChipDelayModerateFgBrush,
                    bold: true);
                dChip.Margin = new Thickness(0, 1, 0, 1);
                chips.Children.Add(dChip);
            }
            else if (delaySeverity == DelaySeverity.Minor)
            {
                var dChip = CreateChip(
                    $"+{Math.Round(flight.DelayMinutes!.Value)}分",
                    palette.ChipDelayMinorBgBrush,
                    palette.ChipDelayMinorBorderBrush,
                    palette.ChipDelayMinorFgBrush);
                dChip.Margin = new Thickness(0, 1, 0, 1);
                chips.Children.Add(dChip);
            }

            statusContainer.Child = chips;
        }
        Grid.SetColumn(statusContainer, 3);
        grid.Children.Add(statusContainer);

        AddTextCell(grid, 4, termText, false, palette, hasLeftBorder: true);

        var rowBtn = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(0),
            Background = palette.SurfaceBrush,
            BorderBrush = palette.DividerBrush,
            BorderThickness = new Thickness(1, 0, 1, 1),
            CornerRadius = new CornerRadius(0),
            Content = grid,
        };
        rowBtn.Click += async (_, _) => await OnAirLabsRowClickAsync(flight);
        return rowBtn;
    }

    private Button CreateNearbyRow(
        AircraftRecord ac,
        NearbyFlightCategory category,
        string name,
        string route,
        string dist,
        string alt,
        string spd,
        ThemePalette palette)
    {
        var grid = new Grid { MinHeight = 42 };
        double[] weights = [2.0, 1.3, 2.2, 1.5, 1.5, 1.5];
        foreach (double w in weights)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(w, GridUnitType.Star));
        }

        AddTextCell(grid, 0, name, true, palette, hasLeftBorder: false);

        var catContainer = new Border
        {
            BorderBrush = palette.DividerBrush,
            BorderThickness = new Thickness(1, 0, 0, 0),
            Padding = new Thickness(8, 5, 8, 5),
        };
        catContainer.Child = category switch
        {
            NearbyFlightCategory.Arrival => CreateChip("到着", palette.ChipArrivalBgBrush, palette.ChipArrivalBorderBrush, palette.ChipArrivalFgBrush),
            NearbyFlightCategory.Departure => CreateChip("出発", palette.ChipDepartureBgBrush, palette.ChipDepartureBorderBrush, palette.ChipDepartureFgBrush),
            _ => CreateChip("地上", palette.ChipGroundBgBrush, palette.ChipGroundBorderBrush, palette.ChipGroundFgBrush),
        };
        Grid.SetColumn(catContainer, 1);
        grid.Children.Add(catContainer);

        AddTextCell(grid, 2, route, false, palette, hasLeftBorder: true);
        AddTextCell(grid, 3, dist, false, palette, hasLeftBorder: true);
        AddTextCell(grid, 4, alt, false, palette, hasLeftBorder: true);
        AddTextCell(grid, 5, spd, false, palette, hasLeftBorder: true);

        var rowBtn = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(0),
            Background = palette.SurfaceBrush,
            BorderBrush = palette.DividerBrush,
            BorderThickness = new Thickness(1, 0, 1, 1),
            CornerRadius = new CornerRadius(0),
            Content = grid,
        };
        rowBtn.Click += (_, _) => _state?.OpenFlightDetail(ac);
        return rowBtn;
    }

    private static void AddTextCell(
        Grid grid,
        int col,
        string text,
        bool bold,
        ThemePalette palette,
        bool hasLeftBorder)
    {
        var border = new Border
        {
            BorderBrush = palette.DividerBrush,
            BorderThickness = hasLeftBorder ? new Thickness(1, 0, 0, 0) : new Thickness(0),
            Padding = new Thickness(8, 6, 8, 6),
            Child = new TextBlock
            {
                Text = text,
                FontSize = 14,
                FontWeight = bold ? FontWeight.Bold : FontWeight.Normal,
                Foreground = palette.ForegroundBrush,
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
            },
        };
        Grid.SetColumn(border, col);
        grid.Children.Add(border);
    }

    private async Task OnAirLabsRowClickAsync(ScheduledFlight flight)
    {
        if (_state is null) return;

        // レーダー追跡中の機体とコールサイン（コードシェア含む）が一致すれば便詳細を開く
        var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void AddCandidate(string? s)
        {
            string? cleaned = AdsbFiClient.CleanCallsign(s);
            if (!string.IsNullOrEmpty(cleaned)) candidates.Add(cleaned);
        }
        AddCandidate(flight.FlightIcao);
        AddCandidate(flight.FlightIata);
        foreach (var cs in flight.CodeshareFlights)
        {
            AddCandidate(cs);
        }

        var matched = _state.Aircraft.FirstOrDefault(ac =>
        {
            string? c = AdsbFiClient.CleanCallsign(ac.Callsign);
            return c is not null && candidates.Contains(c);
        });

        if (matched is not null)
        {
            _state.OpenFlightDetail(matched);
            return;
        }

        var lines = new List<string>
        {
            $"便名：{AirLabsLogic.FormatFlightLabel(flight)}",
            $"状態：{flight.StatusJa}" + (flight.DelayMinutes is > 0 ? $"（+{Math.Round(flight.DelayMinutes.Value)}分）" : ""),
            $"出発：{flight.DepIata ?? "—"}　定刻 {flight.DepTime ?? "—"} / 推定 {flight.DepEstimated ?? "—"} / 実績 {flight.DepActual ?? "—"}",
            $"到着：{flight.ArrIata ?? "—"}　定刻 {flight.ArrTime ?? "—"} / 推定 {flight.ArrEstimated ?? "—"} / 実績 {flight.ArrActual ?? "—"}",
            $"ターミナル等：{AirLabsLogic.FormatTerminalGateText(flight, _state.AirportDirection)}",
        };
        if (flight.CodeshareFlights.Count > 0)
        {
            lines.Add($"コードシェア：{string.Join(", ", flight.CodeshareFlights)}");
        }

        await DialogHelper.ShowMessageAsync(
            TopLevel.GetTopLevel(this) as Window,
            "便情報（AirLabs）",
            string.Join("\n", lines),
            _state.Palette,
            width: 480,
            height: 290);
    }

    private void OnDirArrClick(object? sender, RoutedEventArgs e)
    {
        if (_state is null) return;
        if (_state.IsUsingAirLabs) _state.SetAirportDirection(FlightDirection.Arrival);
        else _state.SetNearbyCategory(NearbyFlightCategory.Arrival);
    }

    private void OnDirDepClick(object? sender, RoutedEventArgs e)
    {
        if (_state is null) return;
        if (_state.IsUsingAirLabs) _state.SetAirportDirection(FlightDirection.Departure);
        else _state.SetNearbyCategory(NearbyFlightCategory.Departure);
    }

    private void OnDirGroundClick(object? sender, RoutedEventArgs e)
    {
        _state?.SetNearbyCategory(NearbyFlightCategory.Ground);
    }

    private async void OnRefreshClick(object? sender, RoutedEventArgs e)
    {
        if (_state is null) return;
        await _state.RefreshAirportBoardAsync(forceRefresh: true);
    }

    private async void OnInputIataClick(object? sender, RoutedEventArgs e)
    {
        if (_state is null) return;
        var owner = TopLevel.GetTopLevel(this) as Window;
        if (owner is null) return;

        var palette = _state.Palette;
        var label = new TextBlock
        {
            Text = "3文字の IATA コード（例: KIX, HND, NRT）",
            FontSize = 13.5,
            Foreground = palette.LabelGrayBrush,
        };
        var box = new TextBox
        {
            Text = _state.SelectedAirportIata,
            MaxLength = 4,
            PlaceholderText = "例: KIX",
        };
        var dialog = DialogHelper.CreateModalWindow("IATA コードを直接入力", 380, 190, palette);
        var cancelBtn = DialogHelper.CreateStyledButton("キャンセル", palette);
        cancelBtn.Click += (_, _) => dialog.Close();

        var okBtn = DialogHelper.CreateStyledButton("切り替える", palette, primary: true);
        okBtn.Click += (_, _) => dialog.Close(box.Text ?? "");

        dialog.Content = new Border
        {
            Padding = new Thickness(20),
            Child = new Grid
            {
                RowDefinitions = new RowDefinitions("*,Auto"),
                RowSpacing = 14,
                Children =
                {
                    new StackPanel
                    {
                        Spacing = 8,
                        Children = { label, box },
                    },
                    new StackPanel
                    {
                        [Grid.RowProperty] = 1,
                        Orientation = Orientation.Horizontal,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Spacing = 10,
                        Children = { cancelBtn, okBtn },
                    },
                },
            },
        };

        string? input = await dialog.ShowDialog<string?>(owner);
        string? normalized = AirLabsLogic.NormalizeIata(input);
        if (normalized is not null)
        {
            _state.SetAirportIata(normalized);
        }
    }

    private async void OnPickAirportClick(object? sender, RoutedEventArgs e)
    {
        if (_state is null) return;
        var owner = TopLevel.GetTopLevel(this) as Window;
        if (owner is null) return;

        var palette = _state.Palette;
        var searchBox = new TextBox { PlaceholderText = "IATA・空港名・都市名で絞り込み" };
        var list = new ListBox
        {
            SelectionMode = SelectionMode.Single,
            Background = palette.BackgroundBrush,
            BorderBrush = palette.DividerBrush,
            BorderThickness = new Thickness(1),
        };

        void Populate(string query)
        {
            list.Items.Clear();
            if (_state.AirportDataset is not null)
            {
                var matches = AirportCatalog.SearchAirportsWithIata(_state.AirportDataset, query, maxResults: 50);
                foreach (var a in matches)
                {
                    list.Items.Add(new ListBoxItem
                    {
                        Content = $"{a.Iata}  {a.Name ?? ""}" + (string.IsNullOrWhiteSpace(a.Municipality) ? "" : $"（{a.Municipality}）"),
                        Tag = a.Iata,
                    });
                }
            }
            else
            {
                foreach (var p in AirLabsLogic.MajorAirportPresets)
                {
                    if (!string.IsNullOrWhiteSpace(query)
                        && !p.Iata.Contains(query, StringComparison.OrdinalIgnoreCase)
                        && !p.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    list.Items.Add(new ListBoxItem
                    {
                        Content = $"{p.Iata}  {p.Name}",
                        Tag = p.Iata,
                    });
                }
            }
            if (list.Items.Count > 0) list.SelectedIndex = 0;
        }

        searchBox.TextChanged += (_, _) => Populate(searchBox.Text ?? "");
        Populate("");

        var topPanel = new StackPanel { Spacing = 8 };
        if (_state.AirportDataset is null)
        {
            topPanel.Children.Add(new TextBlock
            {
                Text = "空港データ未配置のため主要 8 空港を表示しています（設定タブから取得可）。",
                FontSize = 12,
                Foreground = palette.LabelGrayBrush,
                TextWrapping = TextWrapping.Wrap,
            });
        }
        topPanel.Children.Add(searchBox);

        var dialog = DialogHelper.CreateModalWindow("空港を選ぶ", 480, 460, palette, canResize: true);
        var cancelBtn = DialogHelper.CreateStyledButton("キャンセル", palette);
        cancelBtn.Click += (_, _) => dialog.Close();

        var switchBtn = DialogHelper.CreateStyledButton("切り替える", palette, primary: true);
        switchBtn.Click += (_, _) =>
        {
            if (list.SelectedItem is ListBoxItem { Tag: string iata })
            {
                dialog.Close(iata);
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
                RowDefinitions = new RowDefinitions("Auto,*,Auto"),
                RowSpacing = 10,
                Children =
                {
                    topPanel,
                    new Border
                    {
                        [Grid.RowProperty] = 1,
                        Child = list,
                    },
                    new StackPanel
                    {
                        [Grid.RowProperty] = 2,
                        Orientation = Orientation.Horizontal,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Spacing = 10,
                        Children = { cancelBtn, switchBtn },
                    },
                },
            },
        };

        string? chosen = await dialog.ShowDialog<string?>(owner);
        if (!string.IsNullOrEmpty(chosen))
        {
            _state.SetAirportIata(chosen);
        }
    }
}
