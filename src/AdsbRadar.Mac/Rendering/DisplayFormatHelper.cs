using AdsbRadar.Core.Adsb;
using AdsbRadar.Core.Settings;

namespace AdsbRadar.Mac.Rendering;

/// <summary>
/// レーダー・便詳細・空港発着画面で共通利用する表示文字列整形ヘルパー（Windows 版と同一仕様）。
/// </summary>
public static class DisplayFormatHelper
{
    public const double FeetToMeters = 0.3048;
    public const double KnotsToKmh = 1.852;

    public static string GetAircraftDisplayName(AircraftRecord ac) =>
        AdsbFiClient.CleanCallsign(ac.Callsign)
        ?? (string.IsNullOrWhiteSpace(ac.Registration) ? null : ac.Registration.Trim())
        ?? ac.Hex;

    public static string FormatAltitude(AircraftRecord ac, MeasurementUnits units, bool includeFlightLevel = false)
    {
        if (ac.IsGround) return "地上";
        if (!ac.AltitudeFt.HasValue || !double.IsFinite(ac.AltitudeFt.Value)) return "不明";

        double ft = ac.AltitudeFt.Value;
        if (units == MeasurementUnits.Metric)
        {
            return $"{(int)Math.Round(ft * FeetToMeters)} m";
        }

        int ftInt = (int)Math.Round(ft);
        if (includeFlightLevel && ftInt >= 10000)
        {
            return $"{ftInt:N0} ft（FL{(int)Math.Round(ft / 100.0)}）";
        }
        return $"{ftInt:N0} ft";
    }

    public static string FormatAltitudeValue(double? altitudeFt, MeasurementUnits units)
    {
        if (!altitudeFt.HasValue || !double.IsFinite(altitudeFt.Value)) return "不明";
        return units == MeasurementUnits.Metric
            ? $"{(int)Math.Round(altitudeFt.Value * FeetToMeters)} m"
            : $"{(int)Math.Round(altitudeFt.Value):N0} ft";
    }

    public static string FormatSpeed(double? groundSpeedKt, MeasurementUnits units)
    {
        if (!groundSpeedKt.HasValue || !double.IsFinite(groundSpeedKt.Value)) return "不明";
        return units == MeasurementUnits.Metric
            ? $"{(int)Math.Round(groundSpeedKt.Value * KnotsToKmh)} km/h"
            : $"{(int)Math.Round(groundSpeedKt.Value)} kt";
    }

    public static string FormatBaroRate(double? baroRateFpm)
    {
        if (!baroRateFpm.HasValue || !double.IsFinite(baroRateFpm.Value)) return "不明";
        int v = (int)Math.Round(baroRateFpm.Value);
        return v > 0 ? $"+{v} ft/min" : $"{v} ft/min";
    }

    public static string FormatHeading(double? trackDeg)
    {
        if (!trackDeg.HasValue || !double.IsFinite(trackDeg.Value)) return "不明";
        int deg = (int)Math.Round(trackDeg.Value) % 360;
        if (deg < 0) deg += 360;
        return $"{deg}°";
    }

    public static string FormatDistance(double distanceKm) =>
        double.IsFinite(distanceKm) ? $"{distanceKm:F1} km" : "不明";

    public static string FormatLocalTime(long epochSeconds)
    {
        var local = DateTimeOffset.FromUnixTimeSeconds(epochSeconds).ToLocalTime();
        return local.ToString("HH:mm:ss");
    }

    public static string FormatElapsed(long? epochSeconds)
    {
        if (!epochSeconds.HasValue) return "—";
        long diff = Math.Max(0, DateTimeOffset.UtcNow.ToUnixTimeSeconds() - epochSeconds.Value);
        if (diff < 60) return $"{diff}秒前";
        long mins = diff / 60;
        if (mins < 60) return $"{mins}分前";
        return $"{mins / 60}時間{mins % 60}分前";
    }

    public static string FormatFreshness(AircraftRecord ac, bool signalLost)
    {
        if (signalLost)
        {
            string ago = ac.SeenPosSeconds.HasValue ? $"{(int)Math.Round(ac.SeenPosSeconds.Value)}" : "不明";
            return $"信号消失：{ago}秒前";
        }
        if (ac.SeenPosSeconds.HasValue && double.IsFinite(ac.SeenPosSeconds.Value))
        {
            int sec = (int)Math.Round(ac.SeenPosSeconds.Value);
            return ac.Freshness == AircraftFreshness.Stale
                ? $"やや古い（{sec}秒前）"
                : $"受信中（{sec}秒前）";
        }
        return "受信中（経過不明）";
    }
}
