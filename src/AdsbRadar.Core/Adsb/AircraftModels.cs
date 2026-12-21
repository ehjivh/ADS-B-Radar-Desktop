namespace AdsbRadar.Core.Adsb;

/// <summary>
/// 航空機位置情報の鮮度区分。
/// </summary>
public enum AircraftFreshness
{
    Fresh,
    Stale,
    Drop,
}

/// <summary>
/// adsb.fi 応答から正規化した航空機 1 件。
/// </summary>
public sealed record AircraftRecord(
    string Hex,
    string? Callsign,
    string? Registration,
    string? TypeCode,
    double Lat,
    double Lon,
    bool IsGround,
    double? AltitudeFt,
    double? GroundSpeedKt,
    double? TrackDeg,
    double? BaroRateFpm,
    string? Squawk,
    double? SeenPosSeconds,
    double? SeenSeconds,
    double DistanceKm = 0.0,
    double BearingDeg = 0.0,
    AircraftFreshness Freshness = AircraftFreshness.Fresh);

/// <summary>
/// ラベル配置入力用の画面位置付き航空機。
/// </summary>
public sealed record RadarAircraftItem(
    AircraftRecord Aircraft,
    double ScreenX,
    double ScreenY);

/// <summary>
/// ラベル配置領域の矩形境界。
/// </summary>
public sealed record LabelBounds(
    double X,
    double Y,
    double Width,
    double Height);

/// <summary>
/// 衝突回避・引き出し線計算済みの航空機ラベル配置結果。
/// </summary>
public sealed record PlacedLabel(
    int ItemIndex,
    double X,
    double Y,
    double Width,
    double Height,
    IReadOnlyList<string> Lines,
    bool HasLeader,
    double AnchorX,
    double AnchorY);

/// <summary>
/// adsb.fi 取得結果。
/// </summary>
public sealed record AdsbFetchResult(
    IReadOnlyList<AircraftRecord> Aircraft,
    long FetchedAtEpochSeconds,
    string RequestUrl,
    int RawCount);
