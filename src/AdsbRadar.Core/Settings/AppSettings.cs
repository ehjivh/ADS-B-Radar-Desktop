using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using AdsbRadar.Core.AirLabs;
using AdsbRadar.Core.Profiles;

namespace AdsbRadar.Core.Settings;

/// <summary>
/// 表示テーマ。既定は OS 連動の Auto。Monochrome は Kindle 版由来の白黒表示。
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<ThemeMode>))]
public enum ThemeMode
{
    Auto,
    Light,
    Dark,
    Monochrome,
}

/// <summary>
/// 高度・速度の表示単位。
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<MeasurementUnits>))]
public enum MeasurementUnits
{
    FeetKnots,
    Metric,
}

/// <summary>
/// 地図レイヤーごとの表示指定。Auto はレンジに応じた既定に従う。
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<MapLayerMode>))]
public enum MapLayerMode
{
    Auto,
    On,
    Off,
}

/// <summary>
/// 特定レンジで実際に有効な地図レイヤー集合。
/// </summary>
public readonly record struct EffectiveMapLayers(
    bool Water,
    bool Admin,
    bool Road,
    bool Rail,
    bool River)
{
    /// <summary>
    /// Kindle 版と同じ 5 文字のレイヤー署名（例: "WADLR" / "WA---"）。
    /// </summary>
    public string ToSignature() => string.Concat(
        Water ? "W" : "-",
        Admin ? "A" : "-",
        Road ? "D" : "-",
        Rail ? "L" : "-",
        River ? "R" : "-");
}

/// <summary>
/// デスクトップ版アプリ設定。API キーなどの認証情報はここには含めない。
/// </summary>
public sealed class AppSettings
{
    public const int CurrentVersion = 1;
    public const int DefaultMaxLabels = 20;
    public const int DefaultPollIntervalSeconds = 20;
    public const string DefaultAirportIata = "KIX";

    public static readonly IReadOnlyList<int> ValidPollIntervalsSeconds = [10, 15, 20, 30, 60];

    [JsonPropertyName("version")]
    public int Version { get; set; } = CurrentVersion;

    [JsonPropertyName("theme")]
    public ThemeMode Theme { get; set; } = ThemeMode.Auto;

    [JsonPropertyName("write_back_range")]
    public bool WriteBackRange { get; set; } = true;

    [JsonPropertyName("max_labels")]
    public int MaxLabels { get; set; } = DefaultMaxLabels;

    [JsonPropertyName("show_ground_aircraft")]
    public bool ShowGroundAircraft { get; set; } = true;

    [JsonPropertyName("show_airports")]
    public bool ShowAirports { get; set; } = true;

    [JsonPropertyName("units")]
    public MeasurementUnits Units { get; set; } = MeasurementUnits.FeetKnots;

    [JsonPropertyName("layer_water")]
    public MapLayerMode LayerWater { get; set; } = MapLayerMode.Auto;

    [JsonPropertyName("layer_admin")]
    public MapLayerMode LayerAdmin { get; set; } = MapLayerMode.Auto;

    [JsonPropertyName("layer_road")]
    public MapLayerMode LayerRoad { get; set; } = MapLayerMode.Auto;

    [JsonPropertyName("layer_rail")]
    public MapLayerMode LayerRail { get; set; } = MapLayerMode.Auto;

    [JsonPropertyName("layer_river")]
    public MapLayerMode LayerRiver { get; set; } = MapLayerMode.Auto;

    [JsonPropertyName("poll_interval_seconds")]
    public int PollIntervalSeconds { get; set; } = DefaultPollIntervalSeconds;

    [JsonPropertyName("airport_iata")]
    public string AirportIata { get; set; } = DefaultAirportIata;

    /// <summary>AirLabs 関連設定 1/3：AirLabs API を使う（既定 ON）。</summary>
    [JsonPropertyName("airlabs_api_enabled")]
    public bool AirLabsApiEnabled { get; set; } = true;

    /// <summary>AirLabs 関連設定 2/3：コードシェア便を集約（既定 ON）。</summary>
    [JsonPropertyName("aggregate_codeshares")]
    public bool AggregateCodeshares { get; set; } = true;

    /// <summary>AirLabs 関連設定 3/3：10 分以上前の過去便を非表示（既定 OFF）。</summary>
    [JsonPropertyName("hide_past_flights")]
    public bool HidePastFlights { get; set; } = false;

    [JsonPropertyName("airport_auto_refresh")]
    public bool AirportAutoRefresh { get; set; } = false;

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true,
    };

    /// <summary>
    /// レンジに応じた各レイヤーの有効状態を返す（仕様書 4.2）。
    /// 海岸線・水域と行政界は既定 ON、道路・鉄道・河川は 50km 以下で ON。
    /// </summary>
    public EffectiveMapLayers GetEffectiveLayers(int rangeKm)
    {
        static bool Resolve(MapLayerMode mode, bool autoOn) => mode switch
        {
            MapLayerMode.On => true,
            MapLayerMode.Off => false,
            _ => autoOn,
        };

        var near = rangeKm <= 50;
        return new EffectiveMapLayers(
            Water: Resolve(LayerWater, true),
            Admin: Resolve(LayerAdmin, true),
            Road: Resolve(LayerRoad, near),
            Rail: Resolve(LayerRail, near),
            River: Resolve(LayerRiver, near));
    }

    /// <summary>
    /// 不正値や範囲外の値を既定・許容範囲へ整える。
    /// </summary>
    public void Normalize()
    {
        Version = CurrentVersion;

        if (!Enum.IsDefined(Theme))
        {
            Theme = ThemeMode.Auto;
        }

        if (!Enum.IsDefined(Units))
        {
            Units = MeasurementUnits.FeetKnots;
        }

        if (!Enum.IsDefined(LayerWater)) LayerWater = MapLayerMode.Auto;
        if (!Enum.IsDefined(LayerAdmin)) LayerAdmin = MapLayerMode.Auto;
        if (!Enum.IsDefined(LayerRoad)) LayerRoad = MapLayerMode.Auto;
        if (!Enum.IsDefined(LayerRail)) LayerRail = MapLayerMode.Auto;
        if (!Enum.IsDefined(LayerRiver)) LayerRiver = MapLayerMode.Auto;

        MaxLabels = Math.Clamp(MaxLabels, 0, 100);

        if (!ValidPollIntervalsSeconds.Contains(PollIntervalSeconds))
        {
            PollIntervalSeconds = DefaultPollIntervalSeconds;
        }

        AirportIata = AirLabsLogic.NormalizeIata(AirportIata) ?? DefaultAirportIata;
    }

    public string Encode()
    {
        Normalize();
        return JsonSerializer.Serialize(this, SerializerOptions) + "\n";
    }

    public static bool TryDecode(string? json, out AppSettings? settings, out string? error)
    {
        settings = null;
        if (string.IsNullOrWhiteSpace(json))
        {
            error = "設定JSONが空である";
            return false;
        }

        try
        {
            var parsed = JsonSerializer.Deserialize<AppSettings>(json, SerializerOptions);
            if (parsed is null)
            {
                error = "設定JSONを解釈できない";
                return false;
            }

            parsed.Normalize();
            settings = parsed;
            error = null;
            return true;
        }
        catch (JsonException ex)
        {
            error = $"設定JSONの解析に失敗した: {ex.Message}";
            return false;
        }
    }
}

/// <summary>
/// 設定と空域プロファイルをまとめてエクスポート／インポートするための束（認証情報は除外）。
/// </summary>
public sealed class SettingsBackupBundle
{
    [JsonPropertyName("version")]
    public int Version { get; set; } = 1;

    [JsonPropertyName("settings")]
    public AppSettings Settings { get; set; } = new();

    [JsonPropertyName("profiles_json")]
    public string ProfilesJson { get; set; } = string.Empty;

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true,
    };

    public static string Encode(AppSettings settings, ProfileState profileState)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(profileState);

        settings.Normalize();
        var bundle = new SettingsBackupBundle
        {
            Version = 1,
            Settings = settings,
            ProfilesJson = ProfileCatalog.EncodeState(profileState),
        };
        return JsonSerializer.Serialize(bundle, SerializerOptions) + "\n";
    }

    public static bool TryDecode(
        string? json,
        out AppSettings? settings,
        out ProfileState? profileState,
        out string? error)
    {
        settings = null;
        profileState = null;

        if (string.IsNullOrWhiteSpace(json))
        {
            error = "バックアップJSONが空である";
            return false;
        }

        try
        {
            var bundle = JsonSerializer.Deserialize<SettingsBackupBundle>(json, SerializerOptions);
            if (bundle is null || bundle.Settings is null)
            {
                error = "バックアップJSONの構造が不正である";
                return false;
            }

            if (!ProfileCatalog.TryDecodeState(bundle.ProfilesJson, out var decodedProfiles, out var profileError))
            {
                error = $"プロファイル復元エラー: {profileError}";
                return false;
            }

            bundle.Settings.Normalize();
            settings = bundle.Settings;
            profileState = decodedProfiles;
            error = null;
            return true;
        }
        catch (JsonException ex)
        {
            error = $"バックアップJSONの解析に失敗した: {ex.Message}";
            return false;
        }
    }
}
