using System.ComponentModel;
using System.Runtime.CompilerServices;
using AdsbRadar.Core.Adsb;
using AdsbRadar.Core.AirLabs;
using AdsbRadar.Core.Airports;
using AdsbRadar.Core.Geo;
using AdsbRadar.Core.History;
using AdsbRadar.Core.Profiles;
using AdsbRadar.Core.Routes;
using AdsbRadar.Core.Settings;
using AdsbRadar.Core.Theme;
using AdsbRadar.Core.Tiles;
using AdsbRadar.Core.Updates;
using AdsbRadar.Mac.Rendering;
using Avalonia.Platform;
using Avalonia.Threading;

namespace AdsbRadar.Mac.Services;

public enum AppScreen
{
    Radar,
    FlightDetail,
    AirportBoard,
    Settings
}

public enum AirportDataStatus
{
    Missing,
    Loaded,
    Corrupted
}

public sealed record CacheSummary(
    int TileCount,
    long TileBytes,
    long TileCapBytes,
    int BackgroundEntryCount,
    long BackgroundBytes);

/// <summary>
/// Mac アプリ全体の状態・タイマー・外部通信・キャッシュ排他制御を管理する（Windows 版と同一責務）。
/// </summary>
public sealed class AppStateController : INotifyPropertyChanged
{
    private readonly DispatcherTimer _radarTimer;
    private readonly DispatcherTimer _elapsedTimer;
    private readonly DispatcherTimer _airportAutoTimer;
    private readonly SemaphoreSlim _tileLock = new(1, 1);
    private readonly object _historyLock = new();
    private readonly object _routeLock = new();

    private IPlatformSettings? _platformSettings;
    private CancellationTokenSource? _detailRouteCts;
    private CancellationTokenSource? _nearbyRouteCts;
    private CancellationTokenSource? _tileSyncCts;
    private CancellationTokenSource? _airportFetchCts;
    private CancellationTokenSource? _ourAirportsCts;
    private bool _stopped;
    private int _backgroundBuildVersion;

    public event PropertyChangedEventHandler? PropertyChanged;
    public event Action? StateChanged;
    public event Action? ElapsedTick;
    public event Action? ThemeChanged;
    public event Action<AppScreen>? ScreenChanged;
    public event Action? RadarSceneUpdated;
    public event Action? AirportBoardUpdated;
    public event Action? FlightDetailUpdated;
    public event Action? TileSyncProgressChanged;

    public SafeHttpTransport HttpTransport { get; }
    public TileCacheStore TileStore { get; }
    public AircraftHistoryBuffer HistoryBuffer { get; }
    public AirLabsClient AirLabsClient { get; }
    public AdsbdbRouteClient RouteClient { get; }

    public AppSettings Settings { get; private set; } = new();
    public ProfileState ProfileState { get; private set; } = ProfileCatalog.CreateEmptyState();
    public string? SettingsLoadError { get; private set; }
    public string? ProfilesLoadError { get; private set; }

    public AppScreen CurrentScreen { get; private set; } = AppScreen.Radar;
    public ResolvedTheme EffectiveTheme { get; private set; } = ResolvedTheme.Light;
    public bool IsDarkTheme => EffectiveTheme == ResolvedTheme.Dark;
    public ThemePalette Palette => ThemePalette.ForTheme(EffectiveTheme);

    // 空港データ
    public AirportDataset? AirportDataset { get; private set; }
    public AirportDataStatus AirportDataStatus { get; private set; } = AirportDataStatus.Missing;
    public string AirportStatusMessage { get; private set; } = "未配置";

    // レーダー状態
    public AirspaceProfile CurrentProfile { get; private set; } = ProfileCatalog.Builtins[0];
    public int CurrentRangeKm { get; private set; } = ProfileCatalog.Builtins[0].DefaultRangeKm;
    public IReadOnlyList<AircraftRecord> Aircraft { get; private set; } = [];
    public long? LastRadarFetchEpoch { get; private set; }
    public bool IsRadarFetching { get; private set; }
    public string? RadarError { get; private set; }
    public int ConsecutiveRadarFailures { get; private set; }
    public string? SelectedHex { get; private set; }
    public AircraftRecord? SelectedAircraft { get; private set; }
    public bool IsSelectedSignalLost { get; private set; }
    public MapBackgroundScene? CurrentMapScene { get; private set; }
    public bool IsMapGenerating { get; private set; }
    public int CurrentRequiredTileCount { get; private set; }
    public int CurrentCachedTileCount { get; private set; }

    // 便詳細状態
    public bool DetailFullPrecision { get; set; }
    public RouteLookupStatus? DetailRouteStatus { get; private set; }
    public EstimatedRoute? DetailRoute { get; private set; }
    public bool IsDetailRouteFetching { get; private set; }
    public bool IsDetailRouteCancelled { get; private set; }
    public string? DetailRouteError { get; private set; }

    // 空港発着状態
    public string SelectedAirportIata { get; private set; } = AppSettings.DefaultAirportIata;
    public FlightDirection AirportDirection { get; private set; } = FlightDirection.Arrival;
    public NearbyFlightCategory NearbyCategory { get; private set; } = NearbyFlightCategory.Arrival;
    public bool IsAirportFetching { get; private set; }
    public bool IsUsingAirLabs { get; private set; }
    public IReadOnlyList<ScheduledFlight> AirLabsFlights { get; private set; } = [];
    public long? LastAirLabsFetchEpoch { get; private set; }
    public int AirLabsSessionQueries { get; private set; }
    public string? AirportError { get; private set; }
    public bool AirportShowingStale { get; private set; }
    public NearbyClassificationResult NearbyResult { get; private set; } = new([], [], []);
    public long? LastNearbyFetchEpoch { get; private set; }
    public Dictionary<string, string> NearbyRouteTexts { get; } = new(StringComparer.OrdinalIgnoreCase);

    // 地図更新・OurAirports 取得状態
    public bool IsTileSyncing { get; private set; }
    public string TileSyncStatusText { get; private set; } = "";
    public TileSyncResult? LastTileSyncResult { get; private set; }
    public bool IsFetchingOurAirports { get; private set; }

    public AppStateController()
    {
        HttpTransport = new SafeHttpTransport();
        TileStore = new TileCacheStore(MacStorageService.Instance.TilesDirectory, TileCache.CapBytes);
        HistoryBuffer = new AircraftHistoryBuffer();
        AirLabsClient = new AirLabsClient(HttpTransport);
        RouteClient = new AdsbdbRouteClient(HttpTransport);

        _radarTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(AppSettings.DefaultPollIntervalSeconds),
        };
        _radarTimer.Tick += async (_, _) =>
        {
            if (_stopped) return;
            await RefreshRadarAsync(force: false);
        };

        _elapsedTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(1),
        };
        _elapsedTimer.Tick += (_, _) =>
        {
            if (_stopped) return;
            ElapsedTick?.Invoke();
        };

        _airportAutoTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMinutes(10),
        };
        _airportAutoTimer.Tick += async (_, _) =>
        {
            if (_stopped) return;
            if (Settings.AirportAutoRefresh && IsAirLabsAvailable())
            {
                await RefreshAirportBoardAsync(forceRefresh: true);
            }
        };
    }

    public void AttachPlatformSettings(IPlatformSettings? platformSettings)
    {
        if (ReferenceEquals(_platformSettings, platformSettings))
        {
            return;
        }
        if (_platformSettings is not null)
        {
            _platformSettings.ColorValuesChanged -= OnPlatformColorValuesChanged;
        }
        _platformSettings = platformSettings;
        if (_platformSettings is not null)
        {
            _platformSettings.ColorValuesChanged += OnPlatformColorValuesChanged;
        }
        UpdateEffectiveTheme(notify: true);
    }

    public void Initialize()
    {
        LoadSettings();
        LoadProfiles();
        LoadAirportsFromDisk();
        UpdateEffectiveTheme(notify: false);

        SelectedAirportIata = AirLabsLogic.NormalizeIata(Settings.AirportIata) ?? AppSettings.DefaultAirportIata;
        IsUsingAirLabs = IsAirLabsAvailable();
        ApplyActiveProfile(CurrentProfile.Id, reloadBackground: true);

        UpdateTimerIntervals();
        _radarTimer.Start();
        _elapsedTimer.Start();
        UpdateAirportAutoTimer();

        StateChanged?.Invoke();
        _ = RefreshRadarAsync(force: true);
    }

    public void Stop()
    {
        if (_stopped) return;
        _stopped = true;

        _radarTimer.Stop();
        _elapsedTimer.Stop();
        _airportAutoTimer.Stop();

        CancelCts(ref _detailRouteCts);
        CancelCts(ref _nearbyRouteCts);
        CancelCts(ref _tileSyncCts);
        CancelCts(ref _airportFetchCts);
        CancelCts(ref _ourAirportsCts);

        if (_platformSettings is not null)
        {
            _platformSettings.ColorValuesChanged -= OnPlatformColorValuesChanged;
            _platformSettings = null;
        }

        HttpTransport.Dispose();
    }

    public bool IsAirLabsAvailable() =>
        Settings.AirLabsApiEnabled && MacKeychainService.Instance.HasAirLabsApiKey();

    public void NavigateTo(AppScreen screen)
    {
        if (CurrentScreen == screen) return;
        CurrentScreen = screen;
        RaisePropertyChanged(nameof(CurrentScreen));
        ScreenChanged?.Invoke(screen);

        if (screen == AppScreen.AirportBoard)
        {
            _ = RefreshAirportBoardAsync(forceRefresh: false);
        }
        else if (screen == AppScreen.FlightDetail && SelectedAircraft is not null)
        {
            FlightDetailUpdated?.Invoke();
        }
        else if (screen == AppScreen.Radar)
        {
            RadarSceneUpdated?.Invoke();
        }
    }

    public void UpdateEffectiveTheme(bool notify = true)
    {
        var newTheme = ThemeColorSchemes.Resolve(Settings.Theme, DetectSystemDarkTheme());
        bool changed = newTheme != EffectiveTheme;
        EffectiveTheme = newTheme;
        if (notify && changed)
        {
            RaisePropertyChanged(nameof(EffectiveTheme));
            RaisePropertyChanged(nameof(IsDarkTheme));
            RaisePropertyChanged(nameof(Palette));
            ThemeChanged?.Invoke();
            RadarSceneUpdated?.Invoke();
            AirportBoardUpdated?.Invoke();
            FlightDetailUpdated?.Invoke();
        }
    }

    public void SaveSettings()
    {
        Settings.Normalize();
        try
        {
            MacStorageService.Instance.WriteTextAtomic(
                MacStorageService.Instance.GetPath(MacStorageService.SettingsFileName),
                Settings.Encode());
        }
        catch (Exception ex)
        {
            MacStorageService.Instance.AppendLog($"[設定保存失敗] {ex.GetType().Name}: {ex.Message}");
        }
    }

    public void SaveProfiles()
    {
        try
        {
            MacStorageService.Instance.WriteTextAtomic(
                MacStorageService.Instance.GetPath(MacStorageService.ProfilesFileName),
                ProfileCatalog.EncodeState(ProfileState));
        }
        catch (Exception ex)
        {
            MacStorageService.Instance.AppendLog($"[プロファイル保存失敗] {ex.GetType().Name}: {ex.Message}");
        }
    }

    public void ApplySettingsChanged(bool rebuildBackground = false, bool refreshRadar = false, bool refreshAirport = false)
    {
        Settings.Normalize();
        SaveSettings();
        UpdateEffectiveTheme(notify: true);
        UpdateTimerIntervals();
        IsUsingAirLabs = IsAirLabsAvailable();
        UpdateAirportAutoTimer();

        if (rebuildBackground)
        {
            _ = RebuildBackgroundSceneAsync();
        }
        if (refreshRadar)
        {
            _ = RefreshRadarAsync(force: true);
        }
        if (refreshAirport && CurrentScreen == AppScreen.AirportBoard)
        {
            _ = RefreshAirportBoardAsync(forceRefresh: false);
        }

        StateChanged?.Invoke();
        RadarSceneUpdated?.Invoke();
        FlightDetailUpdated?.Invoke();
        AirportBoardUpdated?.Invoke();
    }

    public void SelectProfile(string profileId)
    {
        ApplyActiveProfile(profileId, reloadBackground: true);
        SaveProfiles();
        _ = RefreshRadarAsync(force: true);
        StateChanged?.Invoke();
    }

    public void SetRangeKm(int rangeKm)
    {
        if (!RadarProjection.IsValidRange(rangeKm)) return;
        if (CurrentRangeKm == rangeKm) return;

        CurrentRangeKm = rangeKm;
        if (Settings.WriteBackRange)
        {
            if (ProfileCatalog.TrySetDefaultRange(ProfileState, CurrentProfile.Id, rangeKm, out _))
            {
                SaveProfiles();
            }
        }

        _ = RebuildBackgroundSceneAsync();
        _ = RefreshRadarAsync(force: true);
        StateChanged?.Invoke();
        RadarSceneUpdated?.Invoke();
    }

    public async Task RefreshRadarAsync(bool force = false)
    {
        if (_stopped) return;
        if (IsRadarFetching && !force) return;

        var profile = CurrentProfile;
        int rangeKm = CurrentRangeKm;
        bool showGround = Settings.ShowGroundAircraft;
        int interval = Settings.PollIntervalSeconds;

        IsRadarFetching = true;
        RadarSceneUpdated?.Invoke();

        try
        {
            var result = await AdsbFiClient.FetchAsync(
                HttpTransport,
                profile.Lat,
                profile.Lon,
                rangeKm,
                showGround,
                interval);

            if (_stopped) return;

            ConsecutiveRadarFailures = 0;
            RadarError = null;
            LastRadarFetchEpoch = result.FetchedAtEpochSeconds;
            Aircraft = result.Aircraft;

            lock (_historyLock)
            {
                foreach (var ac in result.Aircraft)
                {
                    HistoryBuffer.Append(
                        ac.Hex,
                        new HistorySample(result.FetchedAtEpochSeconds, ac.AltitudeFt, ac.GroundSpeedKt, ac.Lat, ac.Lon));
                }
                HistoryBuffer.Prune(result.FetchedAtEpochSeconds, SelectedHex);
            }

            if (!string.IsNullOrEmpty(SelectedHex))
            {
                var found = result.Aircraft.FirstOrDefault(
                    a => string.Equals(a.Hex, SelectedHex, StringComparison.OrdinalIgnoreCase));
                if (found is not null)
                {
                    SelectedAircraft = found;
                    IsSelectedSignalLost = false;
                }
                else
                {
                    IsSelectedSignalLost = true;
                }
            }
        }
        catch (Exception ex)
        {
            if (_stopped) return;
            ConsecutiveRadarFailures++;
            RadarError = ex.Message;
            MacStorageService.Instance.AppendLog($"[レーダー取得失敗] {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            if (!_stopped)
            {
                IsRadarFetching = false;
                UpdateTimerIntervals();
                RadarSceneUpdated?.Invoke();
                FlightDetailUpdated?.Invoke();
                StateChanged?.Invoke();
            }
        }
    }

    public void SelectAircraft(string? hex, bool openDetailIfSame = false)
    {
        if (string.IsNullOrWhiteSpace(hex))
        {
            SelectedHex = null;
            SelectedAircraft = null;
            IsSelectedSignalLost = false;
            RadarSceneUpdated?.Invoke();
            return;
        }

        if (openDetailIfSame && string.Equals(SelectedHex, hex, StringComparison.OrdinalIgnoreCase) && SelectedAircraft is not null)
        {
            OpenFlightDetail(SelectedAircraft);
            return;
        }

        var target = Aircraft.FirstOrDefault(a => string.Equals(a.Hex, hex, StringComparison.OrdinalIgnoreCase));
        if (target is null)
        {
            SelectedHex = null;
            SelectedAircraft = null;
            IsSelectedSignalLost = false;
        }
        else
        {
            SelectedHex = target.Hex;
            SelectedAircraft = target;
            IsSelectedSignalLost = false;
        }

        RadarSceneUpdated?.Invoke();
        FlightDetailUpdated?.Invoke();
    }

    public void OpenFlightDetail(AircraftRecord aircraft)
    {
        SelectedHex = aircraft.Hex;
        SelectedAircraft = aircraft;
        IsSelectedSignalLost = !Aircraft.Any(a => string.Equals(a.Hex, aircraft.Hex, StringComparison.OrdinalIgnoreCase));
        DetailFullPrecision = false;
        DetailRoute = null;
        DetailRouteStatus = null;
        DetailRouteError = null;
        IsDetailRouteCancelled = false;

        CurrentScreen = AppScreen.FlightDetail;
        RaisePropertyChanged(nameof(CurrentScreen));
        ScreenChanged?.Invoke(CurrentScreen);
        FlightDetailUpdated?.Invoke();

        _ = QueryDetailRouteAsync(forceRefresh: false);
    }

    public IReadOnlyList<HistorySample> GetSelectedHistorySamples()
    {
        if (string.IsNullOrEmpty(SelectedHex)) return [];
        lock (_historyLock)
        {
            return HistoryBuffer.GetPoints(SelectedHex);
        }
    }

    /// <summary>
    /// 既存履歴バッファから表示中機体の直近航跡座標スナップショットを取得する（追加通信なし）。
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<LatLon>> GetAircraftTrailsSnapshot(int maxPointsPerAircraft = 18)
    {
        var current = Aircraft;
        if (current.Count == 0 || maxPointsPerAircraft <= 0)
        {
            return new Dictionary<string, IReadOnlyList<LatLon>>(StringComparer.OrdinalIgnoreCase);
        }

        var result = new Dictionary<string, IReadOnlyList<LatLon>>(current.Count, StringComparer.OrdinalIgnoreCase);
        lock (_historyLock)
        {
            foreach (var ac in current)
            {
                var samples = HistoryBuffer.GetPoints(ac.Hex);
                if (samples.Count < 2) continue;

                var start = Math.Max(0, samples.Count - maxPointsPerAircraft);
                var coords = new List<LatLon>(samples.Count - start);
                for (int i = start; i < samples.Count; i++)
                {
                    var s = samples[i];
                    if (s.Lat.HasValue && s.Lon.HasValue && double.IsFinite(s.Lat.Value) && double.IsFinite(s.Lon.Value))
                    {
                        coords.Add(new LatLon(s.Lat.Value, s.Lon.Value));
                    }
                }

                if (coords.Count >= 2)
                {
                    result[ac.Hex] = coords;
                }
            }
        }

        return result;
    }

    public async Task QueryDetailRouteAsync(bool forceRefresh)
    {
        CancelCts(ref _detailRouteCts);
        var aircraft = SelectedAircraft;
        if (aircraft is null) return;

        string? callsign = AdsbdbRouteClient.UsableCallsign(AdsbFiClient.CleanCallsign(aircraft.Callsign));
        if (string.IsNullOrEmpty(callsign))
        {
            DetailRoute = null;
            DetailRouteStatus = RouteLookupStatus.InvalidCallsign;
            DetailRouteError = null;
            IsDetailRouteFetching = false;
            IsDetailRouteCancelled = false;
            FlightDetailUpdated?.Invoke();
            return;
        }

        var cts = new CancellationTokenSource();
        _detailRouteCts = cts;
        IsDetailRouteFetching = true;
        IsDetailRouteCancelled = false;
        DetailRouteError = null;
        FlightDetailUpdated?.Invoke();

        try
        {
            RouteLookupResult res;
            lock (_routeLock)
            {
                RouteClient.PruneExpiredCache();
            }
            res = await RouteClient.LookupAsync(callsign, forceRefresh, cts.Token);

            if (cts.IsCancellationRequested || _stopped) return;
            if (!string.Equals(SelectedHex, aircraft.Hex, StringComparison.OrdinalIgnoreCase)) return;

            DetailRouteStatus = res.Status;
            DetailRoute = res.Route;
            DetailRouteError = res.ErrorMessage;
        }
        catch (OperationCanceledException)
        {
            if (!_stopped && ReferenceEquals(_detailRouteCts, cts))
            {
                IsDetailRouteCancelled = true;
            }
        }
        catch (Exception ex)
        {
            if (!_stopped && ReferenceEquals(_detailRouteCts, cts))
            {
                DetailRouteStatus = RouteLookupStatus.Error;
                DetailRouteError = ex.Message;
            }
        }
        finally
        {
            if (!_stopped && ReferenceEquals(_detailRouteCts, cts))
            {
                IsDetailRouteFetching = false;
                FlightDetailUpdated?.Invoke();
            }
            cts.Dispose();
        }
    }

    public void CancelDetailRoute()
    {
        if (_detailRouteCts is null) return;
        CancelCts(ref _detailRouteCts);
        IsDetailRouteFetching = false;
        IsDetailRouteCancelled = true;
        FlightDetailUpdated?.Invoke();
    }

    public (string Name, double Lat, double Lon) ResolveAirportInfo(string? iata)
    {
        string normalized = AirLabsLogic.NormalizeIata(iata) ?? AppSettings.DefaultAirportIata;
        if (AirportDataset is not null)
        {
            var entry = AirportDataset.Airports.FirstOrDefault(
                a => string.Equals(a.Iata, normalized, StringComparison.OrdinalIgnoreCase));
            if (entry is not null)
            {
                string display = !string.IsNullOrWhiteSpace(entry.Name)
                    ? entry.Name!
                    : (AirLabsLogic.GetShortName(normalized) ?? normalized);
                return (display, entry.Lat, entry.Lon);
            }
        }

        var preset = AirLabsLogic.MajorAirportPresets.FirstOrDefault(
            p => string.Equals(p.Iata, normalized, StringComparison.OrdinalIgnoreCase));
        if (preset is not null)
        {
            return (preset.Name, preset.Lat, preset.Lon);
        }

        string? shortName = AirLabsLogic.GetShortName(normalized);
        return (shortName ?? normalized, CurrentProfile.Lat, CurrentProfile.Lon);
    }

    public bool TryResolveAirportCoords(string? iata, out double lat, out double lon, out string name)
    {
        string? normalized = AirLabsLogic.NormalizeIata(iata);
        if (normalized is null)
        {
            lat = 0; lon = 0; name = "";
            return false;
        }

        if (AirportDataset is not null)
        {
            var entry = AirportDataset.Airports.FirstOrDefault(
                a => string.Equals(a.Iata, normalized, StringComparison.OrdinalIgnoreCase));
            if (entry is not null)
            {
                lat = entry.Lat;
                lon = entry.Lon;
                name = entry.Name ?? normalized;
                return true;
            }
        }

        var preset = AirLabsLogic.MajorAirportPresets.FirstOrDefault(
            p => string.Equals(p.Iata, normalized, StringComparison.OrdinalIgnoreCase));
        if (preset is not null)
        {
            lat = preset.Lat;
            lon = preset.Lon;
            name = preset.Name;
            return true;
        }

        lat = 0; lon = 0; name = "";
        return false;
    }

    public void SetAirportIata(string iata)
    {
        string? normalized = AirLabsLogic.NormalizeIata(iata);
        if (normalized is null) return;
        SelectedAirportIata = normalized;
        Settings.AirportIata = normalized;
        SaveSettings();
        AirLabsFlights = [];
        NearbyResult = new([], [], []);
        NearbyRouteTexts.Clear();
        AirportError = null;
        AirportShowingStale = false;
        _ = RefreshAirportBoardAsync(forceRefresh: false);
    }

    public void SetAirportDirection(FlightDirection direction)
    {
        AirportDirection = direction;
        NearbyCategory = direction == FlightDirection.Arrival
            ? NearbyFlightCategory.Arrival
            : NearbyFlightCategory.Departure;
        _ = RefreshAirportBoardAsync(forceRefresh: false);
    }

    public void SetNearbyCategory(NearbyFlightCategory category)
    {
        NearbyCategory = category;
        if (category == NearbyFlightCategory.Arrival) AirportDirection = FlightDirection.Arrival;
        else if (category == NearbyFlightCategory.Departure) AirportDirection = FlightDirection.Departure;
        AirportBoardUpdated?.Invoke();
        _ = StartNearbyRouteLookupsAsync();
    }

    public async Task RefreshAirportBoardAsync(bool forceRefresh = false)
    {
        if (_stopped) return;

        CancelCts(ref _airportFetchCts);
        CancelCts(ref _nearbyRouteCts);
        var cts = new CancellationTokenSource();
        _airportFetchCts = cts;

        IsUsingAirLabs = IsAirLabsAvailable();
        IsAirportFetching = true;
        AirportError = null;
        AirportShowingStale = false;
        AirportBoardUpdated?.Invoke();

        try
        {
            if (IsUsingAirLabs)
            {
                string? apiKey = MacKeychainService.Instance.GetAirLabsApiKey();
                long utcOffset = AirLabsLogic.GetLocalUtcOffsetSeconds();
                var result = await AirLabsClient.GetSchedulesAsync(
                    AirportDirection,
                    SelectedAirportIata,
                    apiKey,
                    Settings.AirLabsApiEnabled,
                    forceRefresh,
                    utcOffset,
                    cts.Token);

                if (cts.IsCancellationRequested || _stopped) return;

                AirLabsSessionQueries = AirLabsClient.SessionQueryCount;

                if (result.Success)
                {
                    long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                    var list = result.Flights;
                    if (Settings.AggregateCodeshares)
                    {
                        list = AirLabsLogic.AggregateCodeshares(list, AirportDirection, utcOffset);
                    }
                    list = AirLabsLogic.OrderFlights(list, AirportDirection, now, Settings.HidePastFlights, utcOffset);
                    AirLabsFlights = list;
                    LastAirLabsFetchEpoch = now;
                    AirportError = null;
                    AirportShowingStale = false;
                }
                else
                {
                    AirportError = result.ErrorMessage ?? "AirLabs の取得に失敗しました。";
                    AirportShowingStale = AirLabsFlights.Count > 0;
                    MacStorageService.Instance.AppendLog($"[AirLabs取得失敗] {AirportError}");
                }
            }
            else
            {
                double lat = CurrentProfile.Lat;
                double lon = CurrentProfile.Lon;
                if (TryResolveAirportCoords(SelectedAirportIata, out double aLat, out double aLon, out _))
                {
                    lat = aLat;
                    lon = aLon;
                }

                var fetch = await AdsbFiClient.FetchAsync(
                    HttpTransport,
                    lat,
                    lon,
                    (int)AirLabsLogic.NearbyRangeKm,
                    showGround: true,
                    intervalSeconds: Settings.PollIntervalSeconds,
                    cancellationToken: cts.Token);

                if (cts.IsCancellationRequested || _stopped) return;

                NearbyResult = AirLabsLogic.ClassifyNearbyList(fetch.Aircraft);
                LastNearbyFetchEpoch = fetch.FetchedAtEpochSeconds;
                AirportError = null;
                AirportShowingStale = false;
                _ = StartNearbyRouteLookupsAsync();
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            if (_stopped || cts.IsCancellationRequested) return;
            AirportError = ex.Message;
            AirportShowingStale = IsUsingAirLabs ? AirLabsFlights.Count > 0 : LastNearbyFetchEpoch.HasValue;
            MacStorageService.Instance.AppendLog($"[空港発着取得失敗] {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            if (!_stopped && ReferenceEquals(_airportFetchCts, cts))
            {
                IsAirportFetching = false;
                AirportBoardUpdated?.Invoke();
            }
            cts.Dispose();
        }
    }

    public IReadOnlyList<AircraftRecord> GetCurrentNearbyList() => NearbyCategory switch
    {
        NearbyFlightCategory.Departure => NearbyResult.Departures,
        NearbyFlightCategory.Ground => NearbyResult.Ground,
        _ => NearbyResult.Arrivals
    };

    private async Task StartNearbyRouteLookupsAsync()
    {
        if (IsUsingAirLabs || _stopped) return;
        CancelCts(ref _nearbyRouteCts);
        var cts = new CancellationTokenSource();
        _nearbyRouteCts = cts;

        var items = GetCurrentNearbyList().Take(25).ToList();
        foreach (var ac in items)
        {
            if (cts.IsCancellationRequested || _stopped) break;
            string? cs = AdsbdbRouteClient.UsableCallsign(AdsbFiClient.CleanCallsign(ac.Callsign));
            if (string.IsNullOrEmpty(cs))
            {
                NearbyRouteTexts[ac.Hex] = "—";
                continue;
            }

            if (NearbyRouteTexts.TryGetValue(ac.Hex, out string? existing) && existing != "照会中…")
            {
                continue;
            }

            NearbyRouteTexts[ac.Hex] = "照会中…";
            AirportBoardUpdated?.Invoke();

            try
            {
                var res = await RouteClient.LookupAsync(cs, forceRefresh: false, cts.Token);
                if (cts.IsCancellationRequested || _stopped) break;
                NearbyRouteTexts[ac.Hex] = res.Status == RouteLookupStatus.Found
                    ? (AdsbdbRouteClient.FormatIataPairText(res.Route) ?? "経路不明")
                    : "経路不明";
                AirportBoardUpdated?.Invoke();
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                NearbyRouteTexts[ac.Hex] = "経路不明";
            }
        }
    }

    public async Task RebuildBackgroundSceneAsync()
    {
        int buildId = Interlocked.Increment(ref _backgroundBuildVersion);
        var profile = CurrentProfile;
        int rangeKm = CurrentRangeKm;
        var layers = Settings.GetEffectiveLayers(rangeKm);
        var requiredTiles = RadarProjection.TilesForRange(profile.Lat, profile.Lon, rangeKm);

        CurrentRequiredTileCount = requiredTiles.Count;
        IsMapGenerating = true;
        RadarSceneUpdated?.Invoke();

        try
        {
            var scene = await Task.Run(async () =>
            {
                var loaded = new Dictionary<TileCoord, CachedTile>();
                await _tileLock.WaitAsync().ConfigureAwait(false);
                try
                {
                    foreach (var tile in requiredTiles)
                    {
                        if (TileStore.TryLoad(tile, out var cached, out _) && cached is not null)
                        {
                            loaded[tile] = cached;
                        }
                    }
                }
                finally
                {
                    _tileLock.Release();
                }

                // 正規化サイズ 1000 で構築し、描画時に実際のキャンバス座標へスケール変換する
                var built = MapBackgroundModel.BuildRadarScene(profile, rangeKm, layers, 1000, loaded);

                try
                {
                    string sig = layers.ToSignature();
                    string key = MapBackgroundModel.BuildKey(profile, rangeKm, sig, 1000);
                    string fileName = MapBackgroundModel.ComputeFileName(key);
                    string? indexText = MacStorageService.Instance.ReadTextIfExists(MacStorageService.Instance.BackgroundIndexPath);
                    var entries = MapBackgroundModel.DecodeIndex(indexText);
                    var (updated, _) = MapBackgroundModel.TouchIndex(
                        entries, fileName, key, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                    MacStorageService.Instance.WriteTextAtomic(
                        MacStorageService.Instance.BackgroundIndexPath,
                        MapBackgroundModel.EncodeIndex(updated));
                }
                catch
                {
                    // 背景 LRU インデックス更新失敗は描画を止めない
                }

                return (Scene: built, LoadedCount: loaded.Count);
            });

            if (buildId != _backgroundBuildVersion || _stopped) return;
            CurrentMapScene = scene.Scene;
            CurrentCachedTileCount = scene.LoadedCount;
        }
        catch (Exception ex)
        {
            MacStorageService.Instance.AppendLog($"[背景構築失敗] {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            if (buildId == _backgroundBuildVersion && !_stopped)
            {
                IsMapGenerating = false;
                RadarSceneUpdated?.Invoke();
            }
        }
    }

    public (List<TileCoord> Tiles, long EstimatedBytes, int UncachedCount) EstimateTilesForSync(bool allProfiles)
    {
        var set = new HashSet<TileCoord>();
        if (allProfiles)
        {
            foreach (var p in ProfileCatalog.GetAll(ProfileState))
            {
                foreach (var t in RadarProjection.TilesForRanges(p.Lat, p.Lon, RadarProjection.RangesKm))
                {
                    set.Add(t);
                }
            }
        }
        else
        {
            foreach (var t in RadarProjection.TilesForRanges(CurrentProfile.Lat, CurrentProfile.Lon, RadarProjection.RangesKm))
            {
                set.Add(t);
            }
        }

        var list = set.ToList();
        var (bytes, uncached) = TileCache.EstimateDownloadBytes(list, t => TileStore.Exists(t));
        return (list, bytes, uncached);
    }

    public async Task StartTileSyncAsync(bool allProfiles)
    {
        if (IsTileSyncing || _stopped) return;
        CancelCts(ref _tileSyncCts);
        var cts = new CancellationTokenSource();
        _tileSyncCts = cts;

        var (tiles, _, _) = EstimateTilesForSync(allProfiles);
        IsTileSyncing = true;
        LastTileSyncResult = null;
        TileSyncStatusText = $"更新準備中…（対象 {tiles.Count} 枚）";
        TileSyncProgressChanged?.Invoke();

        var progress = new Progress<TileSyncProgress>(p =>
        {
            if (_stopped) return;
            string statusJa = p.Status switch
            {
                "updated" => "更新",
                "not_modified" => "変更なし",
                _ => "失敗"
            };
            TileSyncStatusText = $"更新中 {p.Completed}／{p.Total} 枚（直前: {p.CurrentTile.Key} {statusJa}）";
            TileSyncProgressChanged?.Invoke();
        });

        try
        {
            TileSyncResult result;
            await _tileLock.WaitAsync(cts.Token);
            try
            {
                result = await TileStore.SyncTilesAsync(HttpTransport, tiles, progress, cancellationToken: cts.Token);
            }
            finally
            {
                _tileLock.Release();
            }

            LastTileSyncResult = result;
            TileSyncStatusText =
                $"完了：更新 {result.UpdatedCount} / 変更なし {result.NotModifiedCount} / 失敗 {result.FailedCount} / 追い出し {result.EvictedCount}";
            await RebuildBackgroundSceneAsync();
        }
        catch (OperationCanceledException)
        {
            TileSyncStatusText = "地図更新を中止しました。";
        }
        catch (Exception ex)
        {
            TileSyncStatusText = $"地図更新に失敗しました：{ex.Message}";
            MacStorageService.Instance.AppendLog($"[地図更新失敗] {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            if (ReferenceEquals(_tileSyncCts, cts))
            {
                IsTileSyncing = false;
                TileSyncProgressChanged?.Invoke();
            }
            cts.Dispose();
        }
    }

    public void CancelTileSync()
    {
        CancelCts(ref _tileSyncCts);
    }

    public async Task<TileVerificationReport> VerifyTileCacheAsync(bool deleteCorrupted)
    {
        await _tileLock.WaitAsync();
        try
        {
            var report = await Task.Run(() => TileStore.VerifyAndRepair(deleteCorrupted));
            if (deleteCorrupted)
            {
                _ = RebuildBackgroundSceneAsync();
            }
            return report;
        }
        finally
        {
            _tileLock.Release();
        }
    }

    public async Task<int> ClearTileCacheAsync()
    {
        await _tileLock.WaitAsync();
        try
        {
            int deleted = await Task.Run(() => TileStore.ClearAll());
            await RebuildBackgroundSceneAsync();
            return deleted;
        }
        finally
        {
            _tileLock.Release();
        }
    }

    public int ClearBackgroundCache()
    {
        int deleted = 0;
        try
        {
            string dir = MacStorageService.Instance.BackgroundsDirectory;
            if (Directory.Exists(dir))
            {
                foreach (string file in Directory.EnumerateFiles(dir, "*", SearchOption.TopDirectoryOnly))
                {
                    try
                    {
                        File.Delete(file);
                        deleted++;
                    }
                    catch
                    {
                        // 個別削除失敗は無視する
                    }
                }
            }
        }
        catch (Exception ex)
        {
            MacStorageService.Instance.AppendLog($"[背景キャッシュ削除失敗] {ex.GetType().Name}");
        }
        return deleted;
    }

    public CacheSummary GetCacheSummary()
    {
        var (tileCount, tileBytes) = MacStorageService.GetDirectoryStats(MacStorageService.Instance.TilesDirectory);
        string? indexText = MacStorageService.Instance.ReadTextIfExists(MacStorageService.Instance.BackgroundIndexPath);
        var entries = MapBackgroundModel.DecodeIndex(indexText);
        var (_, bgBytes) = MacStorageService.GetDirectoryStats(MacStorageService.Instance.BackgroundsDirectory);
        return new CacheSummary(tileCount, tileBytes, TileStore.CapBytes, entries.Count, bgBytes);
    }

    public async Task<(bool Success, string Message)> FetchOurAirportsAsync()
    {
        if (IsFetchingOurAirports) return (false, "取得中です。");
        CancelCts(ref _ourAirportsCts);
        var cts = new CancellationTokenSource();
        _ourAirportsCts = cts;
        IsFetchingOurAirports = true;
        StateChanged?.Invoke();

        try
        {
            var (dataset, normalizedJson) = await AirportCatalog.FetchAndExtractFromOurAirportsAsync(
                HttpTransport, "JP", DateOnly.FromDateTime(DateTime.Now), cts.Token);
            MacStorageService.Instance.WriteTextAtomic(
                MacStorageService.Instance.GetPath(MacStorageService.AirportsFileName),
                normalizedJson);
            AirportDataset = dataset;
            AirportDataStatus = AirportDataStatus.Loaded;
            AirportStatusMessage = FormatAirportStatus(dataset);
            RadarSceneUpdated?.Invoke();
            AirportBoardUpdated?.Invoke();
            return (true, $"空港データを更新しました（{AirportStatusMessage}）。");
        }
        catch (OperationCanceledException)
        {
            return (false, "取得を中止しました。");
        }
        catch (Exception ex)
        {
            MacStorageService.Instance.AppendLog($"[OurAirports取得失敗] {ex.GetType().Name}: {ex.Message}");
            return (false, $"取得に失敗しました：{ex.Message}");
        }
        finally
        {
            if (ReferenceEquals(_ourAirportsCts, cts))
            {
                IsFetchingOurAirports = false;
                StateChanged?.Invoke();
            }
            cts.Dispose();
        }
    }

    public void CancelOurAirportsFetch() => CancelCts(ref _ourAirportsCts);

    public (bool Success, string Message) ImportAirportsJson(string json)
    {
        if (!AirportCatalog.TryParseJson(json, out var dataset, out string? error) || dataset is null)
        {
            return (false, $"空港データ JSON を読み込めません：{error ?? "形式不正"}");
        }

        try
        {
            MacStorageService.Instance.WriteTextAtomic(
                MacStorageService.Instance.GetPath(MacStorageService.AirportsFileName),
                json);
            AirportDataset = dataset;
            AirportDataStatus = AirportDataStatus.Loaded;
            AirportStatusMessage = FormatAirportStatus(dataset);
            RadarSceneUpdated?.Invoke();
            AirportBoardUpdated?.Invoke();
            return (true, $"空港データを読み込みました（{AirportStatusMessage}）。");
        }
        catch (Exception ex)
        {
            return (false, $"保存に失敗しました：{ex.Message}");
        }
    }

    public string ExportSettingsBackupJson() =>
        SettingsBackupBundle.Encode(Settings, ProfileState);

    public (bool Success, string Message) ImportSettingsBackupJson(string json)
    {
        if (SettingsBackupBundle.TryDecode(json, out var newSettings, out var newProfiles, out string? bundleErr)
            && newSettings is not null && newProfiles is not null)
        {
            Settings = newSettings;
            Settings.Normalize();
            ProfileState = newProfiles;
            SaveSettings();
            SaveProfiles();
            ApplyActiveProfile(ProfileState.CurrentId, reloadBackground: true);
            ApplySettingsChanged(rebuildBackground: false, refreshRadar: true, refreshAirport: true);
            return (true, "設定と空域プロファイルをインポートしました（API キーは対象外）。");
        }

        // Kindle 版 profiles.json 単体のインポートにも対応
        if (ProfileCatalog.TryDecodeState(json, out var kindleProfiles, out string? profileErr)
            && kindleProfiles is not null)
        {
            ProfileState = kindleProfiles;
            SaveProfiles();
            ApplyActiveProfile(ProfileState.CurrentId, reloadBackground: true);
            StateChanged?.Invoke();
            return (true, "空域プロファイル（profiles.json 互換）をインポートしました。");
        }

        return (false, $"インポートに失敗しました：{bundleErr ?? profileErr ?? "形式が正しくありません。"}");
    }

    public async Task<ReleaseInfo?> CheckForUpdatesAsync() =>
        await ReleaseUpdateChecker.FetchLatestAsync(HttpTransport);

    // --- プロファイル CRUD ---

    public bool TryAddUserProfile(string name, double lat, double lon, int rangeKm, string? note, out string? error)
    {
        if (!ProfileCatalog.TryAddUserProfile(
                ProfileState, name, lat, lon, rangeKm, note, DateTimeOffset.UtcNow.ToUnixTimeSeconds(), out _, out error))
        {
            return false;
        }
        SaveProfiles();
        StateChanged?.Invoke();
        return true;
    }

    public bool TryUpdateUserProfile(string id, string name, double lat, double lon, int rangeKm, string? note, out string? error)
    {
        if (!ProfileCatalog.TryUpdateUserProfile(ProfileState, id, name, lat, lon, rangeKm, note, out var updated, out error))
        {
            return false;
        }
        SaveProfiles();
        if (updated is not null && string.Equals(CurrentProfile.Id, id, StringComparison.Ordinal))
        {
            ApplyActiveProfile(id, reloadBackground: true);
            _ = RefreshRadarAsync(force: true);
        }
        StateChanged?.Invoke();
        return true;
    }

    public bool TryDuplicateProfile(string sourceId, string? newName, out string? error)
    {
        if (!ProfileCatalog.TryDuplicate(
                ProfileState, sourceId, newName, DateTimeOffset.UtcNow.ToUnixTimeSeconds(), out _, out error))
        {
            return false;
        }
        SaveProfiles();
        StateChanged?.Invoke();
        return true;
    }

    public bool TryDeleteUserProfile(string id, out string? error)
    {
        if (!ProfileCatalog.TryDeleteUserProfile(ProfileState, id, out error))
        {
            return false;
        }
        SaveProfiles();
        if (string.Equals(CurrentProfile.Id, id, StringComparison.Ordinal))
        {
            ApplyActiveProfile(ProfileState.CurrentId, reloadBackground: true);
            _ = RefreshRadarAsync(force: true);
        }
        StateChanged?.Invoke();
        return true;
    }

    public void SetDefaultProfile(string id)
    {
        var found = ProfileCatalog.Find(ProfileState, id);
        if (found is null) return;
        ProfileState.DefaultId = found.Id;
        SaveProfiles();
        StateChanged?.Invoke();
    }

    // --- 内部ヘルパー ---

    private void LoadSettings()
    {
        string path = MacStorageService.Instance.GetPath(MacStorageService.SettingsFileName);
        string? text = MacStorageService.Instance.ReadTextIfExists(path);
        if (string.IsNullOrWhiteSpace(text))
        {
            Settings = new AppSettings();
            SettingsLoadError = null;
            return;
        }

        if (AppSettings.TryDecode(text, out var decoded, out string? error) && decoded is not null)
        {
            decoded.Normalize();
            Settings = decoded;
            SettingsLoadError = null;
        }
        else
        {
            Settings = new AppSettings();
            SettingsLoadError = error ?? "設定ファイルの形式が不正です。既定値で起動しました。";
            MacStorageService.Instance.AppendLog($"[設定読込エラー] {SettingsLoadError}");
        }
    }

    private void LoadProfiles()
    {
        string path = MacStorageService.Instance.GetPath(MacStorageService.ProfilesFileName);
        string? text = MacStorageService.Instance.ReadTextIfExists(path);
        if (string.IsNullOrWhiteSpace(text))
        {
            ProfileState = ProfileCatalog.CreateEmptyState();
            ProfilesLoadError = null;
            CurrentProfile = ProfileCatalog.Builtins[0];
            return;
        }

        if (ProfileCatalog.TryDecodeState(text, out var decoded, out string? error) && decoded is not null)
        {
            ProfileState = decoded;
            ProfilesLoadError = null;
        }
        else
        {
            ProfileState = ProfileCatalog.CreateEmptyState();
            ProfilesLoadError = error ?? "profiles.json の形式が不正です。組み込みプリセットで起動しました。";
            MacStorageService.Instance.AppendLog($"[プロファイル読込エラー] {ProfilesLoadError}");
        }

        var initial = ProfileCatalog.Find(ProfileState, ProfileState.CurrentId)
            ?? ProfileCatalog.Find(ProfileState, ProfileState.DefaultId)
            ?? ProfileCatalog.Builtins[0];
        CurrentProfile = initial;
    }

    private void LoadAirportsFromDisk()
    {
        string path = MacStorageService.Instance.GetPath(MacStorageService.AirportsFileName);
        string? text = MacStorageService.Instance.ReadTextIfExists(path);
        if (string.IsNullOrWhiteSpace(text))
        {
            AirportDataset = null;
            AirportDataStatus = AirportDataStatus.Missing;
            AirportStatusMessage = "未配置";
            return;
        }

        if (AirportCatalog.TryParseJson(text, out var dataset, out string? error) && dataset is not null)
        {
            AirportDataset = dataset;
            AirportDataStatus = AirportDataStatus.Loaded;
            AirportStatusMessage = FormatAirportStatus(dataset);
        }
        else
        {
            AirportDataset = null;
            AirportDataStatus = AirportDataStatus.Corrupted;
            AirportStatusMessage = $"破損（{error ?? "解析失敗"}）";
        }
    }

    private static string FormatAirportStatus(AirportDataset dataset)
    {
        string gen = string.IsNullOrWhiteSpace(dataset.Meta.GeneratedAt)
            ? ""
            : $"（{dataset.Meta.GeneratedAt} 生成）";
        return $"{dataset.Airports.Count} 件{gen}";
    }

    private void ApplyActiveProfile(string? profileId, bool reloadBackground)
    {
        var profile = ProfileCatalog.Find(ProfileState, profileId)
            ?? ProfileCatalog.Find(ProfileState, ProfileState.DefaultId)
            ?? ProfileCatalog.Builtins[0];

        CurrentProfile = profile;
        ProfileState.CurrentId = profile.Id;

        if (ProfileState.RangeOverrides.TryGetValue(profile.Id, out int overrideRange)
            && RadarProjection.IsValidRange(overrideRange))
        {
            CurrentRangeKm = overrideRange;
        }
        else
        {
            CurrentRangeKm = RadarProjection.IsValidRange(profile.DefaultRangeKm)
                ? profile.DefaultRangeKm
                : 50;
        }

        if (reloadBackground)
        {
            _ = RebuildBackgroundSceneAsync();
        }
    }

    private void UpdateTimerIntervals()
    {
        int seconds = ConsecutiveRadarFailures > 0
            ? AdsbFiClient.ComputeBackoffDelaySeconds(Settings.PollIntervalSeconds, ConsecutiveRadarFailures)
            : Settings.PollIntervalSeconds;
        _radarTimer.Interval = TimeSpan.FromSeconds(Math.Max(10, seconds));
    }

    private void UpdateAirportAutoTimer()
    {
        if (Settings.AirportAutoRefresh && IsAirLabsAvailable())
        {
            if (!_airportAutoTimer.IsEnabled) _airportAutoTimer.Start();
        }
        else
        {
            if (_airportAutoTimer.IsEnabled) _airportAutoTimer.Stop();
        }
    }

    private void OnPlatformColorValuesChanged(object? sender, PlatformColorValues e)
    {
        if (_stopped || Settings.Theme != ThemeMode.Auto)
        {
            return;
        }
        Dispatcher.UIThread.Post(() =>
        {
            if (!_stopped && Settings.Theme == ThemeMode.Auto)
            {
                UpdateEffectiveTheme(notify: true);
            }
        });
    }

    private bool DetectSystemDarkTheme()
    {
        try
        {
            var colors = _platformSettings?.GetColorValues();
            if (colors is null) return false;
            return colors.ThemeVariant == PlatformThemeVariant.Dark;
        }
        catch
        {
            return false;
        }
    }

    private static void CancelCts(ref CancellationTokenSource? cts)
    {
        var current = Interlocked.Exchange(ref cts, null);
        if (current is not null)
        {
            try
            {
                current.Cancel();
            }
            catch
            {
                // 破棄済みは無視する
            }
        }
    }

    private void RaisePropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
