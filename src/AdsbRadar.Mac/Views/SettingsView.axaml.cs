using AdsbRadar.Core.Profiles;
using AdsbRadar.Core.Settings;
using AdsbRadar.Core.Updates;
using AdsbRadar.Mac.Rendering;
using AdsbRadar.Mac.Services;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace AdsbRadar.Mac.Views;

public partial class SettingsView : UserControl
{
    private static readonly FilePickerFileType JsonFileType = new("JSON ファイル")
    {
        Patterns = ["*.json"],
        MimeTypes = ["application/json"],
        AppleUniformTypeIdentifiers = ["public.json"],
    };

    private AppStateController? _state;
    private int _activeSubTab;

    public SettingsView()
    {
        InitializeComponent();
    }

    public void Initialize(AppStateController state)
    {
        _state = state;
        _state.StateChanged += RefreshDisplay;
        _state.TileSyncProgressChanged += UpdateTileSyncStatus;
        RefreshDisplay();
    }

    public void OpenInfoTab()
    {
        SelectSubTab(2);
    }

    public async Task OpenCreditsDialogAsync()
    {
        if (_state is null) return;
        await ShowCreditsAsync();
    }

    public void ApplyTheme(ThemePalette palette)
    {
        RootGrid.Background = palette.BackgroundBrush;
        HeaderBorder.Background = palette.SurfaceBrush;
        HeaderDivider.Background = palette.DividerBrush;
        SubTabBar.Background = palette.SurfaceBrush;
        SubTabDivider.Background = palette.DividerBrush;
        SubTabSep1.Background = palette.DividerBrush;
        SubTabSep2.Background = palette.DividerBrush;
        HeaderText.Foreground = palette.ForegroundBrush;

        foreach (var sec in new[] { SecAirspace, SecDisplay, SecPolling, SecMapCache, SecInfo })
            sec.Foreground = palette.AccentBrush;
        foreach (var line in new[] { SecAirspaceLine, SecDisplayLine, SecPollingLine, SecMapCacheLine, SecInfoLine })
            line.Background = palette.DividerBrush;

        foreach (var lbl in new[]
        {
            LblProfiles, LblWriteBackRange, LblTheme, LblMaxLabels, LblGround, LblUnits,
            LblAirports, LblMapLayersHeader, LblLayerWater, LblLayerAdmin, LblLayerRoad, LblLayerRail, LblLayerRiver,
            LblInterval, LblAirLabsEnabled, LblAirLabsKey, LblCodeshare, LblHidePast, LblAirportAuto,
            LblTileSync, LblCacheManage, LblAirportData, LblBackup, LblCredits, LblDeviceInfo, LblUpdateCheck
        })
        {
            lbl.Foreground = palette.ForegroundBrush;
        }

        foreach (var note in new[]
        {
            AirLabsKeyStatusText, AirLabsPrivacyNote, TileSyncStatusText, CacheSummaryText,
            AirportDataStatusText, BackupNoteText, CurrentVersionText
        })
        {
            note.Foreground = palette.MutedTextBrush;
        }

        foreach (var div in new[]
        {
            T1D1, T1D2, T1D3, T1D4, T1D5, T1D6, T1D7, T1D8, T1D9, T1D10, T1D11, T1D12,
            T2D1, T2D2, T2D3, T2D4, T2D5, T2D6,
            T3D1, T3D2, T3D3, T3D4, T3D5, T3D6, T3D7
        })
        {
            div.Background = palette.DividerBrush;
        }

        foreach (var btn in new[]
        {
            ManageProfilesBtn, WriteBackRangeBtn, ThemeBtn, MaxLabelsBtn, GroundBtn, UnitsBtn,
            AirportsOverlayBtn, LayerWaterBtn, LayerAdminBtn, LayerRoadBtn, LayerRailBtn, LayerRiverBtn,
            IntervalBtn, AirLabsEnabledBtn, SetAirLabsKeyBtn, DeleteAirLabsKeyBtn,
            CodeshareBtn, HidePastBtn, AirportAutoBtn,
            SyncCurrentBtn, SyncAllBtn, CancelSyncBtn, VerifyCacheBtn, ClearTilesBtn, ClearBgBtn,
            FetchAirportsBtn, ImportAirportsBtn, ExportBackupBtn, ImportBackupBtn,
            CreditsBtn, DeviceInfoBtn, CheckUpdateBtn
        })
        {
            btn.Background = palette.SurfaceBrush;
            btn.Foreground = palette.ForegroundBrush;
            btn.BorderBrush = palette.DividerBrush;
        }

        UpdateSubTabStyles(palette);
    }

    public void RefreshDisplay()
    {
        if (_state is null) return;
        var s = _state.Settings;

        WriteBackRangeBtn.Content = OnOff(s.WriteBackRange);
        ThemeBtn.Content = s.Theme switch
        {
            ThemeMode.Light => "ライト（航空図）",
            ThemeMode.Dark => "ダーク（夜間図）",
            ThemeMode.Monochrome => "モノクロ",
            _ => "自動（OS連動）"
        };
        MaxLabelsBtn.Content = s.MaxLabels.ToString();
        GroundBtn.Content = OnOff(s.ShowGroundAircraft);
        UnitsBtn.Content = s.Units == MeasurementUnits.Metric ? "m・km/h" : "ft・kt";
        AirportsOverlayBtn.Content = OnOff(s.ShowAirports);
        LayerWaterBtn.Content = LayerText(s.LayerWater);
        LayerAdminBtn.Content = LayerText(s.LayerAdmin);
        LayerRoadBtn.Content = LayerText(s.LayerRoad);
        LayerRailBtn.Content = LayerText(s.LayerRail);
        LayerRiverBtn.Content = LayerText(s.LayerRiver);

        IntervalBtn.Content = $"{s.PollIntervalSeconds} 秒";
        AirLabsEnabledBtn.Content = OnOff(s.AirLabsApiEnabled);
        bool hasKey = MacKeychainService.Instance.HasAirLabsApiKey();
        AirLabsKeyStatusText.Text = MacKeychainService.Instance.IsSupported
            ? (hasKey ? "　　設定済み（キーチェーン保護）" : "　　未設定")
            : "　　この環境ではキーチェーンを利用できません";
        DeleteAirLabsKeyBtn.IsEnabled = hasKey;
        CodeshareBtn.Content = OnOff(s.AggregateCodeshares);
        HidePastBtn.Content = OnOff(s.HidePastFlights);
        AirportAutoBtn.Content = OnOff(s.AirportAutoRefresh);

        bool childEnabled = s.AirLabsApiEnabled;
        SetAirLabsKeyBtn.IsEnabled = MacKeychainService.Instance.IsSupported;
        CodeshareBtn.IsEnabled = childEnabled;
        HidePastBtn.IsEnabled = childEnabled;

        AirportDataStatusText.Text = $"　　{_state.AirportStatusMessage}";
        FetchAirportsBtn.Content = _state.IsFetchingOurAirports ? "中止" : "取得して更新";
        CurrentVersionText.Text = $"　　現在バージョン v{MacRuntimeEnvironment.AppVersion}（{MacRuntimeEnvironment.RuntimeModeLabel}）";

        var summary = _state.GetCacheSummary();
        CacheSummaryText.Text =
            $"　　共有タイル: {summary.TileCount} 枚 / {MacStorageService.FormatBytes(summary.TileBytes)}（上限 {MacStorageService.FormatBytes(summary.TileCapBytes)}）"
            + $"　背景: {summary.BackgroundEntryCount} 件 / {MacStorageService.FormatBytes(summary.BackgroundBytes)}";

        UpdateTileSyncStatus();
    }

    private void UpdateTileSyncStatus()
    {
        if (_state is null) return;
        bool syncing = _state.IsTileSyncing;
        SyncCurrentBtn.IsVisible = !syncing;
        SyncAllBtn.IsVisible = !syncing;
        CancelSyncBtn.IsVisible = syncing;
        TileSyncStatusText.Text = string.IsNullOrWhiteSpace(_state.TileSyncStatusText)
            ? "　　待機中"
            : $"　　{_state.TileSyncStatusText}";
    }

    private void UpdateSubTabStyles(ThemePalette palette)
    {
        ApplySubTabStyle(SubTab1Btn, _activeSubTab == 0, palette);
        ApplySubTabStyle(SubTab2Btn, _activeSubTab == 1, palette);
        ApplySubTabStyle(SubTab3Btn, _activeSubTab == 2, palette);
    }

    private static void ApplySubTabStyle(Button btn, bool active, ThemePalette palette)
    {
        btn.Background = active ? palette.AccentBrush : Brushes.Transparent;
        btn.Foreground = active ? palette.AccentForegroundBrush : palette.ForegroundBrush;
        btn.FontWeight = active ? FontWeight.Bold : FontWeight.Normal;
    }

    private void SelectSubTab(int idx)
    {
        _activeSubTab = idx;
        Tab1Panel.IsVisible = idx == 0;
        Tab2Panel.IsVisible = idx == 1;
        Tab3Panel.IsVisible = idx == 2;
        if (_state is not null) UpdateSubTabStyles(_state.Palette);
        if (idx == 2) RefreshDisplay();
    }

    private void OnSubTabClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag } || !int.TryParse(tag, out int idx)) return;
        SelectSubTab(idx);
    }

    private void OnTabHostSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (sender is not Grid host || host.Children.Count == 0) return;
        if (host.Children[0] is not Control content) return;
        double available = e.NewSize.Width;
        if (available <= 0 || double.IsNaN(available) || double.IsInfinity(available)) return;
        double targetWidth = Math.Min(920.0, available);
        if (double.IsNaN(content.Width) || Math.Abs(content.Width - targetWidth) > 0.5)
        {
            content.Width = targetWidth;
        }
    }

    // --- タブ 1 ---

    private void OnToggleWriteBackRangeClick(object? sender, RoutedEventArgs e)
    {
        if (_state is null) return;
        _state.Settings.WriteBackRange = !_state.Settings.WriteBackRange;
        _state.ApplySettingsChanged();
    }

    private void OnCycleThemeClick(object? sender, RoutedEventArgs e)
    {
        if (_state is null) return;
        _state.Settings.Theme = _state.Settings.Theme switch
        {
            ThemeMode.Auto => ThemeMode.Light,
            ThemeMode.Light => ThemeMode.Dark,
            ThemeMode.Dark => ThemeMode.Monochrome,
            _ => ThemeMode.Auto
        };
        _state.ApplySettingsChanged();
    }

    private void OnCycleMaxLabelsClick(object? sender, RoutedEventArgs e)
    {
        if (_state is null) return;
        int[] values = [0, 10, 20, 30];
        int idx = Array.IndexOf(values, _state.Settings.MaxLabels);
        _state.Settings.MaxLabels = values[(idx + 1) % values.Length];
        _state.ApplySettingsChanged();
    }

    private void OnToggleGroundClick(object? sender, RoutedEventArgs e)
    {
        if (_state is null) return;
        _state.Settings.ShowGroundAircraft = !_state.Settings.ShowGroundAircraft;
        _state.ApplySettingsChanged(refreshRadar: true);
    }

    private void OnCycleUnitsClick(object? sender, RoutedEventArgs e)
    {
        if (_state is null) return;
        _state.Settings.Units = _state.Settings.Units == MeasurementUnits.FeetKnots
            ? MeasurementUnits.Metric
            : MeasurementUnits.FeetKnots;
        _state.ApplySettingsChanged();
    }

    private void OnToggleAirportsOverlayClick(object? sender, RoutedEventArgs e)
    {
        if (_state is null) return;
        _state.Settings.ShowAirports = !_state.Settings.ShowAirports;
        _state.ApplySettingsChanged();
    }

    private void OnCycleLayerClick(object? sender, RoutedEventArgs e)
    {
        if (_state is null || sender is not Button { Tag: string tag }) return;
        var s = _state.Settings;
        switch (tag)
        {
            case "water": s.LayerWater = NextLayer(s.LayerWater); break;
            case "admin": s.LayerAdmin = NextLayer(s.LayerAdmin); break;
            case "road": s.LayerRoad = NextLayer(s.LayerRoad); break;
            case "rail": s.LayerRail = NextLayer(s.LayerRail); break;
            case "river": s.LayerRiver = NextLayer(s.LayerRiver); break;
        }
        _state.ApplySettingsChanged(rebuildBackground: true);
    }

    private async void OnManageProfilesClick(object? sender, RoutedEventArgs e)
    {
        if (_state is null) return;
        await ShowProfileManagerDialogAsync();
    }

    private async Task ShowProfileManagerDialogAsync()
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
        var statusText = new TextBlock
        {
            FontSize = 12.5,
            Foreground = palette.LabelGrayBrush,
            TextWrapping = TextWrapping.Wrap,
        };

        void ReloadList(string? selectId = null)
        {
            list.Items.Clear();
            var all = ProfileCatalog.GetAll(_state.ProfileState);
            int targetIdx = 0;
            for (int i = 0; i < all.Count; i++)
            {
                var p = all[i];
                string def = string.Equals(p.Id, _state.ProfileState.DefaultId, StringComparison.Ordinal) ? " [既定]" : "";
                string kind = p.IsBuiltin ? "組み込み" : "ユーザー";
                list.Items.Add(new ListBoxItem
                {
                    Content = $"{p.Name}{def}｜{p.Lat:F3}, {p.Lon:F3}｜{p.DefaultRangeKm} km｜{kind}",
                    Tag = p,
                });
                if (selectId is not null && p.Id == selectId) targetIdx = i;
            }
            if (list.Items.Count > 0) list.SelectedIndex = targetIdx;
            statusText.Text = $"登録数：{all.Count} / {ProfileCatalog.MaxProfiles} 件";
        }

        AirspaceProfile? GetSelected() => (list.SelectedItem as ListBoxItem)?.Tag as AirspaceProfile;

        var addBtn = DialogHelper.CreateStyledButton("追加", palette, minWidth: 72);
        var editBtn = DialogHelper.CreateStyledButton("編集", palette, minWidth: 72);
        var dupBtn = DialogHelper.CreateStyledButton("複製", palette, minWidth: 72);
        var delBtn = DialogHelper.CreateStyledButton("削除", palette, minWidth: 72);
        var defBtn = DialogHelper.CreateStyledButton("既定に設定", palette, minWidth: 96);

        void UpdateButtons()
        {
            var sel = GetSelected();
            bool isUser = sel is not null && !sel.IsBuiltin;
            editBtn.IsEnabled = isUser;
            delBtn.IsEnabled = isUser;
            dupBtn.IsEnabled = sel is not null;
            defBtn.IsEnabled = sel is not null;
        }

        list.SelectionChanged += (_, _) => UpdateButtons();
        ReloadList(_state.CurrentProfile.Id);
        UpdateButtons();

        var dialog = DialogHelper.CreateModalWindow("空域プロファイル管理", 560, 440, palette, canResize: true);

        addBtn.Click += async (_, _) =>
        {
            var createdId = await ShowProfileEditDialogAsync(owner, existing: null);
            if (createdId is not null)
            {
                ReloadList(createdId);
                UpdateButtons();
            }
        };
        editBtn.Click += async (_, _) =>
        {
            var sel = GetSelected();
            if (sel is null || sel.IsBuiltin) return;
            var updatedId = await ShowProfileEditDialogAsync(owner, existing: sel);
            if (updatedId is not null)
            {
                ReloadList(updatedId);
                UpdateButtons();
            }
        };
        dupBtn.Click += (_, _) =>
        {
            var sel = GetSelected();
            if (sel is null) return;
            if (!_state.TryDuplicateProfile(sel.Id, $"{sel.Name} のコピー", out string? err))
            {
                statusText.Text = err ?? "複製に失敗しました。";
                return;
            }
            ReloadList();
            UpdateButtons();
        };
        delBtn.Click += (_, _) =>
        {
            var sel = GetSelected();
            if (sel is null || sel.IsBuiltin) return;
            if (!_state.TryDeleteUserProfile(sel.Id, out string? err))
            {
                statusText.Text = err ?? "削除に失敗しました。";
                return;
            }
            ReloadList();
            UpdateButtons();
        };
        defBtn.Click += (_, _) =>
        {
            var sel = GetSelected();
            if (sel is null) return;
            _state.SetDefaultProfile(sel.Id);
            ReloadList(sel.Id);
            UpdateButtons();
        };

        var closeBtn = DialogHelper.CreateStyledButton("閉じる", palette);
        closeBtn.Click += (_, _) => dialog.Close();

        var applyBtn = DialogHelper.CreateStyledButton("選択した空域を表示", palette, primary: true, minWidth: 150);
        applyBtn.Click += (_, _) =>
        {
            if (GetSelected() is { } chosen)
            {
                dialog.Close(chosen.Id);
            }
            else
            {
                dialog.Close();
            }
        };

        var actionRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children = { addBtn, editBtn, dupBtn, delBtn, defBtn },
        };

        dialog.Content = new Border
        {
            Padding = new Thickness(18),
            Child = new Grid
            {
                RowDefinitions = new RowDefinitions("*,Auto,Auto,Auto"),
                RowSpacing = 10,
                Children =
                {
                    list,
                    new Border { [Grid.RowProperty] = 1, Child = actionRow },
                    new Border { [Grid.RowProperty] = 2, Child = statusText },
                    new StackPanel
                    {
                        [Grid.RowProperty] = 3,
                        Orientation = Orientation.Horizontal,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Spacing = 10,
                        Children = { closeBtn, applyBtn },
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

    private async Task<string?> ShowProfileEditDialogAsync(Window owner, AirspaceProfile? existing)
    {
        if (_state is null) return null;
        var palette = _state.Palette;

        var nameBox = new TextBox { Text = existing?.Name ?? "", PlaceholderText = "例: 自宅周辺" };
        var latBox = new TextBox { Text = existing is not null ? existing.Lat.ToString("F4") : "", PlaceholderText = "例: 34.4342" };
        var lonBox = new TextBox { Text = existing is not null ? existing.Lon.ToString("F4") : "", PlaceholderText = "例: 135.2328" };
        var rangeCombo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (int r in ProfileCatalog.ValidRangesKm) rangeCombo.Items.Add(r.ToString());
        rangeCombo.SelectedItem = (existing?.DefaultRangeKm ?? 50).ToString();
        var noteBox = new TextBox { Text = existing?.Note ?? "", PlaceholderText = "任意" };
        var errText = new TextBlock
        {
            FontSize = 12.5,
            Foreground = palette.ForegroundBrush,
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        };

        TextBlock MakeLabel(string text) => new()
        {
            Text = text,
            FontSize = 13,
            Foreground = palette.LabelGrayBrush,
            Margin = new Thickness(0, 4, 0, 2),
        };

        var dialog = DialogHelper.CreateModalWindow(
            existing is null ? "プロファイル追加" : "プロファイル編集",
            440,
            470,
            palette);

        var cancelBtn = DialogHelper.CreateStyledButton("キャンセル", palette);
        cancelBtn.Click += (_, _) => dialog.Close();

        var saveBtn = DialogHelper.CreateStyledButton("保存", palette, primary: true);
        saveBtn.Click += (_, _) =>
        {
            string rangeStr = rangeCombo.SelectedItem as string ?? "50";
            if (!ProfileCatalog.TryValidate(
                    nameBox.Text ?? "",
                    latBox.Text ?? "",
                    lonBox.Text ?? "",
                    rangeStr,
                    out var validated,
                    out string? error)
                || validated is null)
            {
                errText.Text = error ?? "入力内容を確認してください。";
                return;
            }

            bool ok = existing is null
                ? _state.TryAddUserProfile(validated.Name, validated.Lat, validated.Lon, validated.DefaultRangeKm, noteBox.Text, out error)
                : _state.TryUpdateUserProfile(existing.Id, validated.Name, validated.Lat, validated.Lon, validated.DefaultRangeKm, noteBox.Text, out error);

            if (!ok)
            {
                errText.Text = error ?? "保存に失敗しました。";
                return;
            }

            string targetId = existing?.Id ?? ProfileCatalog.GetAll(_state.ProfileState).LastOrDefault()?.Id ?? "";
            dialog.Close(targetId);
        };

        dialog.Content = new Border
        {
            Padding = new Thickness(20),
            Child = new Grid
            {
                RowDefinitions = new RowDefinitions("*,Auto"),
                RowSpacing = 12,
                Children =
                {
                    new ScrollViewer
                    {
                        VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                        Content = new StackPanel
                        {
                            Spacing = 4,
                            Children =
                            {
                                MakeLabel("名称（UTF-8 120バイト以内）"),
                                nameBox,
                                MakeLabel("緯度（-90〜90）"),
                                latBox,
                                MakeLabel("経度（-180〜180）"),
                                lonBox,
                                MakeLabel("既定レンジ (km)"),
                                rangeCombo,
                                MakeLabel("メモ（任意）"),
                                noteBox,
                                errText,
                            },
                        },
                    },
                    new StackPanel
                    {
                        [Grid.RowProperty] = 1,
                        Orientation = Orientation.Horizontal,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Spacing = 10,
                        Children = { cancelBtn, saveBtn },
                    },
                },
            },
        };

        return await dialog.ShowDialog<string?>(owner);
    }

    // --- タブ 2 ---

    private void OnCycleIntervalClick(object? sender, RoutedEventArgs e)
    {
        if (_state is null) return;
        var intervals = AppSettings.ValidPollIntervalsSeconds;
        int idx = -1;
        for (int i = 0; i < intervals.Count; i++)
        {
            if (intervals[i] == _state.Settings.PollIntervalSeconds) { idx = i; break; }
        }
        _state.Settings.PollIntervalSeconds = intervals[(idx + 1) % intervals.Count];
        _state.ApplySettingsChanged();
    }

    private void OnToggleAirLabsEnabledClick(object? sender, RoutedEventArgs e)
    {
        if (_state is null) return;
        _state.Settings.AirLabsApiEnabled = !_state.Settings.AirLabsApiEnabled;
        _state.ApplySettingsChanged(refreshAirport: true);
    }

    private void OnToggleCodeshareClick(object? sender, RoutedEventArgs e)
    {
        if (_state is null) return;
        _state.Settings.AggregateCodeshares = !_state.Settings.AggregateCodeshares;
        _state.ApplySettingsChanged(refreshAirport: true);
    }

    private void OnToggleHidePastClick(object? sender, RoutedEventArgs e)
    {
        if (_state is null) return;
        _state.Settings.HidePastFlights = !_state.Settings.HidePastFlights;
        _state.ApplySettingsChanged(refreshAirport: true);
    }

    private void OnToggleAirportAutoClick(object? sender, RoutedEventArgs e)
    {
        if (_state is null) return;
        _state.Settings.AirportAutoRefresh = !_state.Settings.AirportAutoRefresh;
        _state.ApplySettingsChanged();
    }

    private async void OnSetAirLabsKeyClick(object? sender, RoutedEventArgs e)
    {
        if (_state is null) return;
        var owner = TopLevel.GetTopLevel(this) as Window;
        if (owner is null) return;

        var palette = _state.Palette;
        var label = new TextBlock
        {
            Text = "AirLabs API キー（入力内容は macOS キーチェーンへ保存されます）",
            FontSize = 13.5,
            Foreground = palette.LabelGrayBrush,
            TextWrapping = TextWrapping.Wrap,
        };
        var pwdBox = new TextBox
        {
            PasswordChar = '●',
            PlaceholderText = "API キーを貼り付け",
        };
        var note = new TextBlock
        {
            Text = "既存のキーは表示されません。空欄で保存すると削除されます。",
            FontSize = 12,
            Foreground = palette.MutedTextBrush,
            TextWrapping = TextWrapping.Wrap,
        };

        var dialog = DialogHelper.CreateModalWindow("AirLabs API キー設定", 460, 230, palette);
        var cancelBtn = DialogHelper.CreateStyledButton("キャンセル", palette);
        cancelBtn.Click += (_, _) => dialog.Close();

        var saveBtn = DialogHelper.CreateStyledButton("保存", palette, primary: true);
        saveBtn.Click += (_, _) =>
        {
            string value = pwdBox.Text ?? "";
            pwdBox.Text = "";
            dialog.Close(value);
        };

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
                        Children = { label, pwdBox, note },
                    },
                    new StackPanel
                    {
                        [Grid.RowProperty] = 1,
                        Orientation = Orientation.Horizontal,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Spacing = 10,
                        Children = { cancelBtn, saveBtn },
                    },
                },
            },
        };

        string? entered = await dialog.ShowDialog<string?>(owner);
        if (entered is null) return;

        bool ok = MacKeychainService.Instance.SaveAirLabsApiKey(entered);
        _state.AirLabsClient.ClearCache();
        _state.ApplySettingsChanged(refreshAirport: true);
        if (!ok)
        {
            await ShowMessageAsync("保存エラー", "API キーのキーチェーン保存に失敗しました。");
        }
    }

    private async void OnDeleteAirLabsKeyClick(object? sender, RoutedEventArgs e)
    {
        if (_state is null) return;
        if (!await ConfirmAsync("API キーを削除", "保存済みの AirLabs API キーをキーチェーンから削除しますか？", "削除")) return;
        MacKeychainService.Instance.DeleteAirLabsApiKey();
        _state.AirLabsClient.ClearCache();
        _state.ApplySettingsChanged(refreshAirport: true);
    }

    // --- タブ 3 ---

    private async void OnSyncCurrentTilesClick(object? sender, RoutedEventArgs e) => await ConfirmAndSyncTilesAsync(allProfiles: false);

    private async void OnSyncAllTilesClick(object? sender, RoutedEventArgs e) => await ConfirmAndSyncTilesAsync(allProfiles: true);

    private async Task ConfirmAndSyncTilesAsync(bool allProfiles)
    {
        if (_state is null) return;
        var (tiles, estBytes, uncached) = _state.EstimateTilesForSync(allProfiles);
        string scope = allProfiles ? "全空域" : $"現在の空域（{_state.CurrentProfile.Name}）";
        string msg =
            $"{scope}の地図タイルを更新します。\n対象：{tiles.Count} 枚（うち未取得 {uncached} 枚、概算ダウンロード {MacStorageService.FormatBytes(estBytes)}）\n\n開始しますか？";
        if (!await ConfirmAsync("地図タイルの更新", msg, "更新開始")) return;
        await _state.StartTileSyncAsync(allProfiles);
        RefreshDisplay();
    }

    private void OnCancelSyncClick(object? sender, RoutedEventArgs e) => _state?.CancelTileSync();

    private async void OnVerifyCacheClick(object? sender, RoutedEventArgs e)
    {
        if (_state is null) return;
        var report = await _state.VerifyTileCacheAsync(deleteCorrupted: false);
        if (report.CorruptedFiles.Count == 0)
        {
            await ShowMessageAsync(
                "キャッシュ検証",
                $"検査完了：全 {report.TotalFiles} 枚すべて正常です（合計 {MacStorageService.FormatBytes(report.TotalBytes)}）。");
            return;
        }

        bool del = await ConfirmAsync(
            "キャッシュ検証",
            $"全 {report.TotalFiles} 枚中 {report.CorruptedFiles.Count} 枚の破損を検出しました。破損ファイルを削除しますか？",
            "破損を削除");
        if (del)
        {
            await _state.VerifyTileCacheAsync(deleteCorrupted: true);
            RefreshDisplay();
        }
    }

    private async void OnClearTilesClick(object? sender, RoutedEventArgs e)
    {
        if (_state is null) return;
        if (!await ConfirmAsync("共有タイル削除", "保存済みの地図タイルキャッシュをすべて削除しますか？", "削除")) return;
        int count = await _state.ClearTileCacheAsync();
        RefreshDisplay();
        await ShowMessageAsync("削除完了", $"{count} 枚のタイルキャッシュを削除しました。");
    }

    private async void OnClearBgClick(object? sender, RoutedEventArgs e)
    {
        if (_state is null) return;
        if (!await ConfirmAsync("背景キャッシュ削除", "背景インデックスキャッシュを削除しますか？", "削除")) return;
        int count = _state.ClearBackgroundCache();
        RefreshDisplay();
        await ShowMessageAsync("削除完了", $"{count} 件の背景キャッシュを削除しました。");
    }

    private async void OnFetchAirportsClick(object? sender, RoutedEventArgs e)
    {
        if (_state is null) return;
        if (_state.IsFetchingOurAirports)
        {
            _state.CancelOurAirportsFetch();
            return;
        }

        if (!await ConfirmAsync(
                "空港データの取得",
                "OurAirports（パブリックドメイン）から日本国内の空港・滑走路データを取得してローカル保存します。開始しますか？",
                "取得する"))
        {
            return;
        }

        var (_, message) = await _state.FetchOurAirportsAsync();
        RefreshDisplay();
        await ShowMessageAsync("空港データ", message);
    }

    private async void OnImportAirportsClick(object? sender, RoutedEventArgs e)
    {
        if (_state is null) return;
        try
        {
            var topLevel = TopLevel.GetTopLevel(this);
            if (topLevel?.StorageProvider is null || !topLevel.StorageProvider.CanOpen)
            {
                await ShowMessageAsync("読み込みエラー", "この環境ではファイル選択ダイアログを利用できません。");
                return;
            }

            var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "空港データ JSON を選択",
                AllowMultiple = false,
                FileTypeFilter = [JsonFileType],
            });
            if (files.Count == 0) return;

            string json;
            await using (var stream = await files[0].OpenReadAsync())
            using (var reader = new StreamReader(stream))
            {
                json = await reader.ReadToEndAsync();
            }

            var (_, message) = _state.ImportAirportsJson(json);
            RefreshDisplay();
            await ShowMessageAsync("空港データ読み込み", message);
        }
        catch (Exception ex)
        {
            await ShowMessageAsync("読み込みエラー", ex.Message);
        }
    }

    private async void OnExportBackupClick(object? sender, RoutedEventArgs e)
    {
        if (_state is null) return;
        try
        {
            var topLevel = TopLevel.GetTopLevel(this);
            if (topLevel?.StorageProvider is null || !topLevel.StorageProvider.CanSave)
            {
                await ShowMessageAsync("エクスポートエラー", "この環境ではファイル保存ダイアログを利用できません。");
                return;
            }

            var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "設定・プロファイルのバックアップを保存",
                SuggestedFileName = "adsbradar-backup",
                DefaultExtension = "json",
                ShowOverwritePrompt = true,
                FileTypeChoices = [JsonFileType],
            });
            if (file is null) return;

            string json = _state.ExportSettingsBackupJson();
            await using (var stream = await file.OpenWriteAsync())
            await using (var writer = new StreamWriter(stream))
            {
                await writer.WriteAsync(json);
                await writer.FlushAsync();
            }

            await ShowMessageAsync("エクスポート完了", "設定と空域プロファイルを保存しました（API キーは含まれません）。");
        }
        catch (Exception ex)
        {
            await ShowMessageAsync("エクスポートエラー", ex.Message);
        }
    }

    private async void OnImportBackupClick(object? sender, RoutedEventArgs e)
    {
        if (_state is null) return;
        try
        {
            var topLevel = TopLevel.GetTopLevel(this);
            if (topLevel?.StorageProvider is null || !topLevel.StorageProvider.CanOpen)
            {
                await ShowMessageAsync("インポートエラー", "この環境ではファイル選択ダイアログを利用できません。");
                return;
            }

            var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "設定・プロファイル JSON を選択",
                AllowMultiple = false,
                FileTypeFilter = [JsonFileType],
            });
            if (files.Count == 0) return;

            string json;
            await using (var stream = await files[0].OpenReadAsync())
            using (var reader = new StreamReader(stream))
            {
                json = await reader.ReadToEndAsync();
            }

            var (_, message) = _state.ImportSettingsBackupJson(json);
            RefreshDisplay();
            await ShowMessageAsync("インポート", message);
        }
        catch (Exception ex)
        {
            await ShowMessageAsync("インポートエラー", ex.Message);
        }
    }

    private async void OnShowCreditsClick(object? sender, RoutedEventArgs e)
    {
        await ShowCreditsAsync();
    }

    private async Task ShowCreditsAsync()
    {
        string text =
            "【ライセンス・利用範囲】\n"
            + "本アプリのコードは MIT License で配布されています。\n"
            + "地図タイル・航空機データ・路線データ・空港データセットは同梱していません。\n"
            + "個人利用向けです。商用利用および施設での公開展示には使用しないでください。\n"
            + "表示は遅延・欠測・推定を含み、航空管制・航法・安全判断には使用できません。\n\n"
            + "【主な外部データ出典】\n"
            + "・地図：国土地理院 最適化ベクトルタイル（抽出・簡略化・投影変換の加工表示）\n"
            + "・航空機：adsb.fi Open Data https://adsb.fi/（座標は小数第3位に丸めて問い合わせ）\n"
            + "・推定経路：adsbdb.com（路線データ：David Taylor / Jim Mason。コールサインからの推定・10分メモリキャッシュ）\n"
            + "・空港発着：AirLabs Flight Schedules API（利用者自身のキー使用時のみ）\n"
            + "・空港・滑走路：OurAirports（パブリックドメイン）\n\n"
            + "詳細はリポジトリ直下の NOTICE.md を参照してください。";
        await ShowMessageAsync("出典・利用条件", text, width: 540, height: 390);
    }

    private async void OnShowDeviceInfoClick(object? sender, RoutedEventArgs e)
    {
        string text =
            "アプリ名：ADS-B Radar\n"
            + $"バージョン：v{MacRuntimeEnvironment.AppVersion}\n"
            + $"実行形態：{MacRuntimeEnvironment.RuntimeModeLabel}\n"
            + $"アーキテクチャ：{MacRuntimeEnvironment.ArchitectureLabel}\n"
            + $"OS：{MacRuntimeEnvironment.OsDescription}\n"
            + $"データ保存先：{MacStorageService.Instance.DataDirectory}";
        await ShowMessageAsync("版・端末情報", text, width: 520, height: 280);
    }

    private async void OnCheckUpdateClick(object? sender, RoutedEventArgs e)
    {
        if (_state is null) return;

        CheckUpdateBtn.IsEnabled = false;
        try
        {
            var latest = await _state.CheckForUpdatesAsync();
            if (latest is null)
            {
                await ShowMessageAsync("アップデート確認", "公開中のリリース情報を取得できませんでした。");
                return;
            }

            if (ReleaseUpdateChecker.IsNewer(latest.Tag, MacRuntimeEnvironment.AppVersion))
            {
                string notes = ReleaseUpdateChecker.SummarizeNotes(latest.Notes) ?? "";
                string msg = $"新しいバージョン {latest.Tag} が公開されています（現在 v{MacRuntimeEnvironment.AppVersion}）。";
                if (!string.IsNullOrWhiteSpace(notes)) msg += $"\n\n{notes}";

                if (await ConfirmAsync("アップデートあり", msg, "ダウンロードページを開く", width: 500, height: 300)
                    && !string.IsNullOrWhiteSpace(latest.HtmlUrl)
                    && Uri.TryCreate(latest.HtmlUrl, UriKind.Absolute, out var uri))
                {
                    var launcher = TopLevel.GetTopLevel(this)?.Launcher;
                    if (launcher is not null)
                    {
                        await launcher.LaunchUriAsync(uri);
                    }
                }
            }
            else
            {
                await ShowMessageAsync("アップデート確認", $"最新バージョン（v{MacRuntimeEnvironment.AppVersion}）を利用中です。");
            }
        }
        catch (Exception ex)
        {
            await ShowMessageAsync("アップデート確認エラー", ex.Message);
        }
        finally
        {
            CheckUpdateBtn.IsEnabled = true;
        }
    }

    // --- ダイアログ・表示ヘルパー ---

    private async Task ShowMessageAsync(string title, string message, double width = 500, double height = 280)
    {
        var palette = _state?.Palette ?? ThemePalette.Light;
        await DialogHelper.ShowMessageAsync(TopLevel.GetTopLevel(this) as Window, title, message, palette, width, height);
    }

    private async Task<bool> ConfirmAsync(string title, string message, string primaryText, double width = 460, double height = 220)
    {
        var palette = _state?.Palette ?? ThemePalette.Light;
        return await DialogHelper.ShowConfirmAsync(
            TopLevel.GetTopLevel(this) as Window, title, message, primaryText, palette, width, height);
    }

    private static string OnOff(bool v) => v ? "ON" : "OFF";

    private static string LayerText(MapLayerMode mode) => mode switch
    {
        MapLayerMode.On => "ON",
        MapLayerMode.Off => "OFF",
        _ => "自動"
    };

    private static MapLayerMode NextLayer(MapLayerMode mode) => mode switch
    {
        MapLayerMode.Auto => MapLayerMode.On,
        MapLayerMode.On => MapLayerMode.Off,
        _ => MapLayerMode.Auto
    };
}
