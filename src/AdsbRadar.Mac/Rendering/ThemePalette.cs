using AdsbRadar.Core.Theme;
using Avalonia.Media;

namespace AdsbRadar.Mac.Rendering;

/// <summary>
/// 航空図配色（ライト／ダーク）および従来の白黒（モノクロ）配色定義。
/// 色値の正本は AdsbRadar.Core.Theme.ThemeColorSchemes を参照し、Windows 版と完全一致させる。
/// </summary>
public sealed record ThemePalette(
    ThemePaletteSpec Spec,
    bool IsDark,
    bool IsMonochrome,
    Color Background,
    Color Surface,
    Color HeaderBackground,
    Color Foreground,
    Color LabelGray,
    Color MutedText,
    Color Divider,
    Color StrongDivider,
    Color Accent,
    Color AccentForeground,
    Color AccentSoft,
    Color SelectedAircraft,
    Color LandFill,
    Color WaterFill,
    Color Coastline,
    Color AdminBoundary,
    Color RiverLine,
    Color RailLine,
    Color RoadLine,
    Color AirportColor,
    Color RangeRing,
    Color RangeRingOuter,
    Color LabelPillFill,
    Color LabelPillBorder,
    Color AircraftStale,
    Color AltitudeGround,
    Color AltitudeLow,
    Color AltitudeMidLow,
    Color AltitudeMidHigh,
    Color AltitudeHigh,
    Color ClimbColor,
    Color DescentColor,
    Color DangerColor,
    Color DangerForeground,
    Color WarningColor,
    Color WarningBannerBackground,
    Color WarningBannerBorder,
    Color WarningBannerForeground,
    Color SparklineFillTop,
    Color SparklineFillBottom,
    Color ChipArrivalBg,
    Color ChipArrivalBorder,
    Color ChipArrivalFg,
    Color ChipDepartureBg,
    Color ChipDepartureBorder,
    Color ChipDepartureFg,
    Color ChipGroundBg,
    Color ChipGroundBorder,
    Color ChipGroundFg,
    Color ChipDelayMinorBg,
    Color ChipDelayMinorBorder,
    Color ChipDelayMinorFg,
    Color ChipDelayModerateBg,
    Color ChipDelayModerateBorder,
    Color ChipDelayModerateFg,
    Color ChipDangerBg,
    Color ChipDangerBorder,
    Color ChipDangerFg)
{
    public const double CornerRadiusPx = 6.0;

    public static FontFamily DefaultFontFamily { get; } =
        OperatingSystem.IsMacOS() ? new FontFamily("Hiragino Sans") : FontFamily.Default;

    /// <summary>OpenType 等幅数字（tabular figures）。</summary>
    public static FontFeatureCollection TabularFontFeatures { get; } =
        [FontFeature.Parse("+tnum")];

    public static ThemePalette Light { get; } = FromSpec(ThemeColorSchemes.Light);
    public static ThemePalette Dark { get; } = FromSpec(ThemeColorSchemes.Dark);
    public static ThemePalette Monochrome { get; } = FromSpec(ThemeColorSchemes.Monochrome);

    public static ThemePalette ForTheme(ResolvedTheme theme) => theme switch
    {
        ResolvedTheme.Dark => Dark,
        ResolvedTheme.Monochrome => Monochrome,
        _ => Light,
    };

    public static ThemePalette ForDark(bool isDark) => isDark ? Dark : Light;

    public static ThemePalette FromSpec(ThemePaletteSpec spec) => new(
        Spec: spec,
        IsDark: spec.IsDark,
        IsMonochrome: spec.IsMonochrome,
        Background: Parse(spec.Background),
        Surface: Parse(spec.Surface),
        HeaderBackground: Parse(spec.HeaderBackground),
        Foreground: Parse(spec.Foreground),
        LabelGray: Parse(spec.LabelGray),
        MutedText: Parse(spec.MutedText),
        Divider: Parse(spec.Divider),
        StrongDivider: Parse(spec.StrongDivider),
        Accent: Parse(spec.Accent),
        AccentForeground: Parse(spec.AccentForeground),
        AccentSoft: Parse(spec.AccentSoft),
        SelectedAircraft: Parse(spec.SelectedAircraft),
        LandFill: Parse(spec.LandFill),
        WaterFill: Parse(spec.WaterFill),
        Coastline: Parse(spec.Coastline),
        AdminBoundary: Parse(spec.AdminBoundary),
        RiverLine: Parse(spec.RiverLine),
        RailLine: Parse(spec.RailLine),
        RoadLine: Parse(spec.RoadLine),
        AirportColor: Parse(spec.AirportColor),
        RangeRing: Parse(spec.RangeRing),
        RangeRingOuter: Parse(spec.RangeRingOuter),
        LabelPillFill: Parse(spec.LabelPillFill),
        LabelPillBorder: Parse(spec.LabelPillBorder),
        AircraftStale: Parse(spec.AircraftStale),
        AltitudeGround: Parse(spec.AltitudeGround),
        AltitudeLow: Parse(spec.AltitudeLow),
        AltitudeMidLow: Parse(spec.AltitudeMidLow),
        AltitudeMidHigh: Parse(spec.AltitudeMidHigh),
        AltitudeHigh: Parse(spec.AltitudeHigh),
        ClimbColor: Parse(spec.ClimbColor),
        DescentColor: Parse(spec.DescentColor),
        DangerColor: Parse(spec.DangerColor),
        DangerForeground: Parse(spec.DangerForeground),
        WarningColor: Parse(spec.WarningColor),
        WarningBannerBackground: Parse(spec.WarningBannerBackground),
        WarningBannerBorder: Parse(spec.WarningBannerBorder),
        WarningBannerForeground: Parse(spec.WarningBannerForeground),
        SparklineFillTop: Parse(spec.SparklineFillTop),
        SparklineFillBottom: Parse(spec.SparklineFillBottom),
        ChipArrivalBg: Parse(spec.ChipArrivalBg),
        ChipArrivalBorder: Parse(spec.ChipArrivalBorder),
        ChipArrivalFg: Parse(spec.ChipArrivalFg),
        ChipDepartureBg: Parse(spec.ChipDepartureBg),
        ChipDepartureBorder: Parse(spec.ChipDepartureBorder),
        ChipDepartureFg: Parse(spec.ChipDepartureFg),
        ChipGroundBg: Parse(spec.ChipGroundBg),
        ChipGroundBorder: Parse(spec.ChipGroundBorder),
        ChipGroundFg: Parse(spec.ChipGroundFg),
        ChipDelayMinorBg: Parse(spec.ChipDelayMinorBg),
        ChipDelayMinorBorder: Parse(spec.ChipDelayMinorBorder),
        ChipDelayMinorFg: Parse(spec.ChipDelayMinorFg),
        ChipDelayModerateBg: Parse(spec.ChipDelayModerateBg),
        ChipDelayModerateBorder: Parse(spec.ChipDelayModerateBorder),
        ChipDelayModerateFg: Parse(spec.ChipDelayModerateFg),
        ChipDangerBg: Parse(spec.ChipDangerBg),
        ChipDangerBorder: Parse(spec.ChipDangerBorder),
        ChipDangerFg: Parse(spec.ChipDangerFg));

    public Color ResolveAltitudeColor(bool isGround, double? altitudeFt) =>
        Parse(ThemeColorSchemes.ResolveAltitudeHex(Spec, isGround, altitudeFt));

    // 互換プロパティ（既存参照はアクセント色へ寄せる）
    public Color BadgeBackground => Accent;
    public Color BadgeForeground => AccentForeground;

    public SolidColorBrush BackgroundBrush => new(Background);
    public SolidColorBrush SurfaceBrush => new(Surface);
    public SolidColorBrush HeaderBackgroundBrush => new(HeaderBackground);
    public SolidColorBrush ForegroundBrush => new(Foreground);
    public SolidColorBrush LabelGrayBrush => new(LabelGray);
    public SolidColorBrush MutedTextBrush => new(MutedText);
    public SolidColorBrush DividerBrush => new(Divider);
    public SolidColorBrush StrongDividerBrush => new(StrongDivider);
    public SolidColorBrush AccentBrush => new(Accent);
    public SolidColorBrush AccentForegroundBrush => new(AccentForeground);
    public SolidColorBrush AccentSoftBrush => new(AccentSoft);
    public SolidColorBrush SelectedAircraftBrush => new(SelectedAircraft);
    public SolidColorBrush ClimbBrush => new(ClimbColor);
    public SolidColorBrush DescentBrush => new(DescentColor);
    public SolidColorBrush DangerBrush => new(DangerColor);
    public SolidColorBrush DangerForegroundBrush => new(DangerForeground);
    public SolidColorBrush WarningBrush => new(WarningColor);
    public SolidColorBrush WarningBannerBackgroundBrush => new(WarningBannerBackground);
    public SolidColorBrush WarningBannerBorderBrush => new(WarningBannerBorder);
    public SolidColorBrush WarningBannerForegroundBrush => new(WarningBannerForeground);
    public SolidColorBrush BadgeBackgroundBrush => new(BadgeBackground);
    public SolidColorBrush BadgeForegroundBrush => new(BadgeForeground);

    public SolidColorBrush ChipArrivalBgBrush => new(ChipArrivalBg);
    public SolidColorBrush ChipArrivalBorderBrush => new(ChipArrivalBorder);
    public SolidColorBrush ChipArrivalFgBrush => new(ChipArrivalFg);
    public SolidColorBrush ChipDepartureBgBrush => new(ChipDepartureBg);
    public SolidColorBrush ChipDepartureBorderBrush => new(ChipDepartureBorder);
    public SolidColorBrush ChipDepartureFgBrush => new(ChipDepartureFg);
    public SolidColorBrush ChipGroundBgBrush => new(ChipGroundBg);
    public SolidColorBrush ChipGroundBorderBrush => new(ChipGroundBorder);
    public SolidColorBrush ChipGroundFgBrush => new(ChipGroundFg);
    public SolidColorBrush ChipDelayMinorBgBrush => new(ChipDelayMinorBg);
    public SolidColorBrush ChipDelayMinorBorderBrush => new(ChipDelayMinorBorder);
    public SolidColorBrush ChipDelayMinorFgBrush => new(ChipDelayMinorFg);
    public SolidColorBrush ChipDelayModerateBgBrush => new(ChipDelayModerateBg);
    public SolidColorBrush ChipDelayModerateBorderBrush => new(ChipDelayModerateBorder);
    public SolidColorBrush ChipDelayModerateFgBrush => new(ChipDelayModerateFg);
    public SolidColorBrush ChipDangerBgBrush => new(ChipDangerBg);
    public SolidColorBrush ChipDangerBorderBrush => new(ChipDangerBorder);
    public SolidColorBrush ChipDangerFgBrush => new(ChipDangerFg);

    private static Color Parse(string hex)
    {
        var c = ThemeColorParser.ParseHex(hex);
        return Color.FromArgb(c.A, c.R, c.G, c.B);
    }
}
