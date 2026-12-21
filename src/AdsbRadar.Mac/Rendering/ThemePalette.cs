using Avalonia.Media;

namespace AdsbRadar.Mac.Rendering;

/// <summary>
/// モノクロ高コントラストのライト／ダーク配色定義（Kindle 版・Windows 版と同一 RGB 値）。
/// 色による区別に頼らず、線種・線幅・太字・反転バッジで状態を表現する。
/// </summary>
public sealed record ThemePalette(
    bool IsDark,
    Color Background,
    Color Foreground,
    Color LabelGray,
    Color MutedText,
    Color Divider,
    Color StrongDivider,
    Color HeaderBackground,
    Color WaterFill,
    Color Coastline,
    Color AdminBoundary,
    Color RiverLine,
    Color RailLine,
    Color RoadLine,
    Color AirportColor,
    Color AircraftStale,
    Color BadgeBackground,
    Color BadgeForeground)
{
    public static FontFamily DefaultFontFamily { get; } =
        OperatingSystem.IsMacOS() ? new FontFamily("Hiragino Sans") : FontFamily.Default;

    public static ThemePalette Light { get; } = new(
        IsDark: false,
        Background: Color.FromArgb(255, 255, 255, 255),
        Foreground: Color.FromArgb(255, 0, 0, 0),
        LabelGray: Color.FromArgb(255, 51, 51, 51),
        MutedText: Color.FromArgb(255, 102, 102, 102),
        Divider: Color.FromArgb(255, 153, 153, 153),
        StrongDivider: Color.FromArgb(255, 0, 0, 0),
        HeaderBackground: Color.FromArgb(255, 235, 235, 235),
        WaterFill: Color.FromArgb(255, 223, 223, 223),
        Coastline: Color.FromArgb(255, 51, 51, 51),
        AdminBoundary: Color.FromArgb(255, 136, 136, 136),
        RiverLine: Color.FromArgb(255, 119, 119, 119),
        RailLine: Color.FromArgb(255, 85, 85, 85),
        RoadLine: Color.FromArgb(255, 170, 170, 170),
        AirportColor: Color.FromArgb(255, 68, 68, 68),
        AircraftStale: Color.FromArgb(255, 119, 119, 119),
        BadgeBackground: Color.FromArgb(255, 0, 0, 0),
        BadgeForeground: Color.FromArgb(255, 255, 255, 255));

    public static ThemePalette Dark { get; } = new(
        IsDark: true,
        Background: Color.FromArgb(255, 0, 0, 0),
        Foreground: Color.FromArgb(255, 255, 255, 255),
        LabelGray: Color.FromArgb(255, 204, 204, 204),
        MutedText: Color.FromArgb(255, 153, 153, 153),
        Divider: Color.FromArgb(255, 85, 85, 85),
        StrongDivider: Color.FromArgb(255, 255, 255, 255),
        HeaderBackground: Color.FromArgb(255, 31, 31, 31),
        WaterFill: Color.FromArgb(255, 34, 34, 34),
        Coastline: Color.FromArgb(255, 204, 204, 204),
        AdminBoundary: Color.FromArgb(255, 119, 119, 119),
        RiverLine: Color.FromArgb(255, 136, 136, 136),
        RailLine: Color.FromArgb(255, 170, 170, 170),
        RoadLine: Color.FromArgb(255, 85, 85, 85),
        AirportColor: Color.FromArgb(255, 187, 187, 187),
        AircraftStale: Color.FromArgb(255, 136, 136, 136),
        BadgeBackground: Color.FromArgb(255, 255, 255, 255),
        BadgeForeground: Color.FromArgb(255, 0, 0, 0));

    public static ThemePalette ForDark(bool isDark) => isDark ? Dark : Light;

    public SolidColorBrush BackgroundBrush => new(Background);
    public SolidColorBrush ForegroundBrush => new(Foreground);
    public SolidColorBrush LabelGrayBrush => new(LabelGray);
    public SolidColorBrush MutedTextBrush => new(MutedText);
    public SolidColorBrush DividerBrush => new(Divider);
    public SolidColorBrush StrongDividerBrush => new(StrongDivider);
    public SolidColorBrush HeaderBackgroundBrush => new(HeaderBackground);
    public SolidColorBrush BadgeBackgroundBrush => new(BadgeBackground);
    public SolidColorBrush BadgeForegroundBrush => new(BadgeForeground);
}
