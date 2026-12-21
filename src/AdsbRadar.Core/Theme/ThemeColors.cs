using System.Globalization;
using AdsbRadar.Core.Settings;

namespace AdsbRadar.Core.Theme;

/// <summary>
/// 自動（Auto）を解決した後の実表示テーマ。
/// </summary>
public enum ResolvedTheme
{
    Light,
    Dark,
    Monochrome,
}

/// <summary>
/// 昇降率の意味区分。
/// </summary>
public enum VerticalRateTrend
{
    Level,
    Climbing,
    Descending,
}

/// <summary>
/// 空港発着の遅延度合い区分。
/// </summary>
public enum DelaySeverity
{
    None,
    Minor,
    Moderate,
    Severe,
}

/// <summary>
/// UI フレームワーク非依存の RGBA 色値（Avalonia / WinUI の Color 型との名前衝突を避ける）。
/// </summary>
public readonly record struct RgbaColor(byte A, byte R, byte G, byte B)
{
    public RgbaColor WithAlpha(byte alpha) => this with { A = alpha };
}

/// <summary>
/// Hex 文字列の厳密解析および WCAG 2.1 コントラスト比計算。
/// </summary>
public static class ThemeColorParser
{
    /// <summary>
    /// "#RRGGBB" または "#AARRGGBB" 形式の hex 文字列を RGBA へ変換する。
    /// </summary>
    public static RgbaColor ParseHex(string hex)
    {
        if (string.IsNullOrEmpty(hex) || hex[0] != '#')
        {
            throw new FormatException($"不正な配色hex文字列である: '{hex}'");
        }

        var body = hex.AsSpan(1);
        if (body.Length == 6)
        {
            var r = ParseByte(body.Slice(0, 2), hex);
            var g = ParseByte(body.Slice(2, 2), hex);
            var b = ParseByte(body.Slice(4, 2), hex);
            return new RgbaColor(255, r, g, b);
        }

        if (body.Length == 8)
        {
            var a = ParseByte(body.Slice(0, 2), hex);
            var r = ParseByte(body.Slice(2, 2), hex);
            var g = ParseByte(body.Slice(4, 2), hex);
            var b = ParseByte(body.Slice(6, 2), hex);
            return new RgbaColor(a, r, g, b);
        }

        throw new FormatException($"配色hex文字列の長さが不正である: '{hex}'");
    }

    /// <summary>
    /// WCAG 2.1 準拠の相対輝度コントラスト比（1.0〜21.0）を計算する。
    /// </summary>
    public static double ComputeContrastRatio(RgbaColor fg, RgbaColor bg)
    {
        var l1 = RelativeLuminance(fg);
        var l2 = RelativeLuminance(bg);
        var lighter = Math.Max(l1, l2);
        var darker = Math.Min(l1, l2);
        return (lighter + 0.05) / (darker + 0.05);
    }

    private static byte ParseByte(ReadOnlySpan<char> chars, string original)
    {
        if (!byte.TryParse(chars, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value))
        {
            throw new FormatException($"不正な16進バイトである: '{original}'");
        }

        return value;
    }

    private static double RelativeLuminance(RgbaColor c)
    {
        static double Linearize(byte channel)
        {
            var s = channel / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        var r = Linearize(c.R);
        var g = Linearize(c.G);
        var b = Linearize(c.B);
        return 0.2126 * r + 0.7152 * g + 0.0722 * b;
    }
}

/// <summary>
/// Windows / Mac 共通の配色定義（全色値を hex 文字列定数として保持する正本）。
/// </summary>
public sealed record ThemePaletteSpec(
    bool IsDark,
    bool IsMonochrome,
    // UI 基調
    string Background,
    string Surface,
    string HeaderBackground,
    string Foreground,
    string LabelGray,
    string MutedText,
    string Divider,
    string StrongDivider,
    string Accent,
    string AccentForeground,
    string AccentSoft,
    string SelectedAircraft,
    // 地図・レーダー
    string LandFill,
    string WaterFill,
    string Coastline,
    string AdminBoundary,
    string RiverLine,
    string RailLine,
    string RoadLine,
    string AirportColor,
    string RangeRing,
    string RangeRingOuter,
    string LabelPillFill,
    string LabelPillBorder,
    string AircraftStale,
    // 高度色グラデーション
    string AltitudeGround,
    string AltitudeLow,
    string AltitudeMidLow,
    string AltitudeMidHigh,
    string AltitudeHigh,
    // 意味色・スパークライン
    string ClimbColor,
    string DescentColor,
    string DangerColor,
    string DangerForeground,
    string WarningColor,
    string WarningBannerBackground,
    string WarningBannerBorder,
    string WarningBannerForeground,
    string SparklineFillTop,
    string SparklineFillBottom,
    // 空港発着チップ
    string ChipArrivalBg,
    string ChipArrivalBorder,
    string ChipArrivalFg,
    string ChipDepartureBg,
    string ChipDepartureBorder,
    string ChipDepartureFg,
    string ChipGroundBg,
    string ChipGroundBorder,
    string ChipGroundFg,
    string ChipDelayMinorBg,
    string ChipDelayMinorBorder,
    string ChipDelayMinorFg,
    string ChipDelayModerateBg,
    string ChipDelayModerateBorder,
    string ChipDelayModerateFg,
    string ChipDangerBg,
    string ChipDangerBorder,
    string ChipDangerFg);

/// <summary>
/// ライト（VFR 航空図）・ダーク（夜間航空図）・モノクロ（Kindle 継承）の正本配色セット。
/// </summary>
public static class ThemeColorSchemes
{
    public const double AltitudeBandMidLowFt = 10_000.0;
    public const double AltitudeBandMidHighFt = 25_000.0;
    public const double AltitudeBandHighFt = 35_000.0;
    public const double VerticalRateThresholdFpm = 64.0;
    public const double DelayModerateThresholdMinutes = 15.0;
    public const double DelaySevereThresholdMinutes = 30.0;

    /// <summary>ライト航空図（VFR セクショナルチャート風）。</summary>
    public static ThemePaletteSpec Light { get; } = new(
        IsDark: false,
        IsMonochrome: false,
        Background: "#F7F3E8",
        Surface: "#FFFDF6",
        HeaderBackground: "#EFEADF",
        Foreground: "#1F2A33",
        LabelGray: "#4A5860",
        MutedText: "#5C6B73",
        Divider: "#D8D2C0",
        StrongDivider: "#B5AD96",
        Accent: "#14507A",
        AccentForeground: "#FFFDF6",
        AccentSoft: "#E2EEF5",
        SelectedAircraft: "#C2187A",
        LandFill: "#F3EEDD",
        WaterFill: "#CFE3EC",
        Coastline: "#7FA8BC",
        AdminBoundary: "#D5CDB6",
        RiverLine: "#9CC3D6",
        RailLine: "#A89F8D",
        RoadLine: "#C9BFA6",
        AirportColor: "#14507A",
        RangeRing: "#595C6B73",
        RangeRingOuter: "#991F2A33",
        LabelPillFill: "#DCFFFDF6",
        LabelPillBorder: "#B8C9C2AE",
        AircraftStale: "#8A8F94",
        AltitudeGround: "#8A8F94",
        AltitudeLow: "#D97706",
        AltitudeMidLow: "#2E9E6B",
        AltitudeMidHigh: "#0E7C9B",
        AltitudeHigh: "#3B5BB5",
        ClimbColor: "#2E9E6B",
        DescentColor: "#D95D39",
        DangerColor: "#C0392B",
        DangerForeground: "#FFFDF6",
        WarningColor: "#D97706",
        WarningBannerBackground: "#FEF3DC",
        WarningBannerBorder: "#E5B567",
        WarningBannerForeground: "#7C4305",
        SparklineFillTop: "#4D14507A",
        SparklineFillBottom: "#0514507A",
        ChipArrivalBg: "#E2F3EB",
        ChipArrivalBorder: "#8CC8AC",
        ChipArrivalFg: "#1B6B46",
        ChipDepartureBg: "#E2EEF5",
        ChipDepartureBorder: "#9CC3D6",
        ChipDepartureFg: "#14507A",
        ChipGroundBg: "#EFEADF",
        ChipGroundBorder: "#D8D2C0",
        ChipGroundFg: "#4A5860",
        ChipDelayMinorBg: "#FEF3DC",
        ChipDelayMinorBorder: "#E5B567",
        ChipDelayMinorFg: "#7C4305",
        ChipDelayModerateBg: "#FDE2B8",
        ChipDelayModerateBorder: "#D97706",
        ChipDelayModerateFg: "#6B3502",
        ChipDangerBg: "#FBE4E1",
        ChipDangerBorder: "#C0392B",
        ChipDangerFg: "#96281B");

    /// <summary>ダーク夜間航空図（アイコン原画 #0B132B 基調）。</summary>
    public static ThemePaletteSpec Dark { get; } = new(
        IsDark: true,
        IsMonochrome: false,
        Background: "#0B132B",
        Surface: "#101B36",
        HeaderBackground: "#152345",
        Foreground: "#E8EDF2",
        LabelGray: "#B4C2CE",
        MutedText: "#93A3B1",
        Divider: "#24344D",
        StrongDivider: "#364D70",
        Accent: "#35B6D9",
        AccentForeground: "#07131F",
        AccentSoft: "#16334A",
        SelectedAircraft: "#E548A2",
        LandFill: "#12203F",
        WaterFill: "#070D1F",
        Coastline: "#2E5A78",
        AdminBoundary: "#1E2E47",
        RiverLine: "#234763",
        RailLine: "#344968",
        RoadLine: "#273854",
        AirportColor: "#5AC3E0",
        RangeRing: "#5993A3B1",
        RangeRingOuter: "#8C4B6D94",
        LabelPillFill: "#D90E1833",
        LabelPillBorder: "#B82E4366",
        AircraftStale: "#6E7F91",
        AltitudeGround: "#8E9AA8",
        AltitudeLow: "#F59E2D",
        AltitudeMidLow: "#46C98B",
        AltitudeMidHigh: "#38BCDD",
        AltitudeHigh: "#7396F5",
        ClimbColor: "#46C98B",
        DescentColor: "#F27B57",
        DangerColor: "#D9483B",
        DangerForeground: "#FFFFFF",
        WarningColor: "#F59E2D",
        WarningBannerBackground: "#2A2112",
        WarningBannerBorder: "#7A561A",
        WarningBannerForeground: "#F8C46A",
        SparklineFillTop: "#5935B6D9",
        SparklineFillBottom: "#0535B6D9",
        ChipArrivalBg: "#123026",
        ChipArrivalBorder: "#2B7A5A",
        ChipArrivalFg: "#7AE0AE",
        ChipDepartureBg: "#132D42",
        ChipDepartureBorder: "#2E688A",
        ChipDepartureFg: "#7DD4EE",
        ChipGroundBg: "#182540",
        ChipGroundBorder: "#2E4163",
        ChipGroundFg: "#B4C2CE",
        ChipDelayMinorBg: "#2A2112",
        ChipDelayMinorBorder: "#6E4E19",
        ChipDelayMinorFg: "#F8C46A",
        ChipDelayModerateBg: "#3E2B10",
        ChipDelayModerateBorder: "#B87816",
        ChipDelayModerateFg: "#FFD58A",
        ChipDangerBg: "#3B1A1D",
        ChipDangerBorder: "#D9483B",
        ChipDangerFg: "#FF9990");

    /// <summary>従来の白黒表示（Kindle 版継承のモノクロ高コントラスト）。</summary>
    public static ThemePaletteSpec Monochrome { get; } = new(
        IsDark: false,
        IsMonochrome: true,
        Background: "#FFFFFF",
        Surface: "#FFFFFF",
        HeaderBackground: "#EBEBEB",
        Foreground: "#000000",
        LabelGray: "#333333",
        MutedText: "#666666",
        Divider: "#999999",
        StrongDivider: "#000000",
        Accent: "#000000",
        AccentForeground: "#FFFFFF",
        AccentSoft: "#EBEBEB",
        SelectedAircraft: "#000000",
        LandFill: "#FFFFFF",
        WaterFill: "#DFDFDF",
        Coastline: "#333333",
        AdminBoundary: "#888888",
        RiverLine: "#777777",
        RailLine: "#555555",
        RoadLine: "#AAAAAA",
        AirportColor: "#444444",
        RangeRing: "#73666666",
        RangeRingOuter: "#000000",
        LabelPillFill: "#E6FFFFFF",
        LabelPillBorder: "#999999",
        AircraftStale: "#777777",
        AltitudeGround: "#666666",
        AltitudeLow: "#000000",
        AltitudeMidLow: "#000000",
        AltitudeMidHigh: "#000000",
        AltitudeHigh: "#000000",
        ClimbColor: "#000000",
        DescentColor: "#000000",
        DangerColor: "#000000",
        DangerForeground: "#FFFFFF",
        WarningColor: "#333333",
        WarningBannerBackground: "#F2F2F2",
        WarningBannerBorder: "#666666",
        WarningBannerForeground: "#000000",
        SparklineFillTop: "#26000000",
        SparklineFillBottom: "#03000000",
        ChipArrivalBg: "#FFFFFF",
        ChipArrivalBorder: "#666666",
        ChipArrivalFg: "#000000",
        ChipDepartureBg: "#F2F2F2",
        ChipDepartureBorder: "#666666",
        ChipDepartureFg: "#000000",
        ChipGroundBg: "#EBEBEB",
        ChipGroundBorder: "#888888",
        ChipGroundFg: "#333333",
        ChipDelayMinorBg: "#F5F5F5",
        ChipDelayMinorBorder: "#777777",
        ChipDelayMinorFg: "#000000",
        ChipDelayModerateBg: "#E0E0E0",
        ChipDelayModerateBorder: "#333333",
        ChipDelayModerateFg: "#000000",
        ChipDangerBg: "#F2F2F2",
        ChipDangerBorder: "#000000",
        ChipDangerFg: "#000000");

    /// <summary>設定値と OS ダーク状態から実表示テーマを解決する。</summary>
    public static ResolvedTheme Resolve(ThemeMode mode, bool systemIsDark) => mode switch
    {
        ThemeMode.Light => ResolvedTheme.Light,
        ThemeMode.Dark => ResolvedTheme.Dark,
        ThemeMode.Monochrome => ResolvedTheme.Monochrome,
        _ => systemIsDark ? ResolvedTheme.Dark : ResolvedTheme.Light,
    };

    /// <summary>実表示テーマに対応する配色正本を返す。</summary>
    public static ThemePaletteSpec ForTheme(ResolvedTheme theme) => theme switch
    {
        ResolvedTheme.Dark => Dark,
        ResolvedTheme.Monochrome => Monochrome,
        _ => Light,
    };

    /// <summary>高度（ft）と地上フラグに応じた機体マーカー色 hex を返す。</summary>
    public static string ResolveAltitudeHex(ThemePaletteSpec spec, bool isGround, double? altitudeFt)
    {
        ArgumentNullException.ThrowIfNull(spec);

        if (isGround)
        {
            return spec.AltitudeGround;
        }

        if (!altitudeFt.HasValue || !double.IsFinite(altitudeFt.Value))
        {
            return spec.IsMonochrome ? spec.Foreground : spec.MutedText;
        }

        if (spec.IsMonochrome)
        {
            return spec.Foreground;
        }

        var ft = altitudeFt.Value;
        if (ft < AltitudeBandMidLowFt) return spec.AltitudeLow;
        if (ft < AltitudeBandMidHighFt) return spec.AltitudeMidLow;
        if (ft < AltitudeBandHighFt) return spec.AltitudeMidHigh;
        return spec.AltitudeHigh;
    }

    /// <summary>昇降率（ft/min）を上昇／下降／水平へ分類する（ADS-B の 64 ft/min 分解能基準）。</summary>
    public static VerticalRateTrend ClassifyVerticalRate(double? baroRateFpm)
    {
        if (!baroRateFpm.HasValue || !double.IsFinite(baroRateFpm.Value))
        {
            return VerticalRateTrend.Level;
        }

        if (baroRateFpm.Value >= VerticalRateThresholdFpm) return VerticalRateTrend.Climbing;
        if (baroRateFpm.Value <= -VerticalRateThresholdFpm) return VerticalRateTrend.Descending;
        return VerticalRateTrend.Level;
    }

    /// <summary>遅延分数（分）を表示区分へ分類する。</summary>
    public static DelaySeverity ClassifyDelay(double? delayMinutes)
    {
        if (!delayMinutes.HasValue || !double.IsFinite(delayMinutes.Value) || delayMinutes.Value <= 0.0)
        {
            return DelaySeverity.None;
        }

        if (delayMinutes.Value >= DelaySevereThresholdMinutes) return DelaySeverity.Severe;
        if (delayMinutes.Value >= DelayModerateThresholdMinutes) return DelaySeverity.Moderate;
        return DelaySeverity.Minor;
    }
}
