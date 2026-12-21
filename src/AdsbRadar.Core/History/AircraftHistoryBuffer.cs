using System.Globalization;

namespace AdsbRadar.Core.History;

/// <summary>
/// 機体ごとの時系列標本 1 件。高度欠損（地上機等）は AltitudeFt = null で保持する。
/// </summary>
public sealed record HistorySample(
    long TimestampEpochSeconds,
    double? AltitudeFt,
    double? GroundSpeedKt = null,
    double? Lat = null,
    double? Lon = null);

/// <summary>
/// スパークライン描画用の 1 頂点。
/// </summary>
public readonly record struct SparklinePoint(int X, int Y);

/// <summary>
/// 高度履歴グラフの軸目盛り 1 件。
/// Ratio は 0.0〜1.0（Y 軸は上端 0.0・下端 1.0、X 軸は左端 0.0・右端 1.0）。
/// </summary>
public readonly record struct SparklineAxisTick(double Ratio, string Label);

/// <summary>
/// 高度履歴スパークラインの計算結果。欠測区間は Segments の分割で表現し、補間しない。
/// </summary>
public sealed record AltitudeSparkline(
    IReadOnlyList<IReadOnlyList<SparklinePoint>> Segments,
    double? MinAltitudeFt = null,
    double? MaxAltitudeFt = null,
    double? AxisMinFt = null,
    double? AxisMaxFt = null,
    long? StartTimestamp = null,
    long? EndTimestamp = null);

/// <summary>
/// 機体ごとの有界受信履歴リングバッファ（メモリ内のみ）。
/// Kindle 版 adsbradar_history.lua の移植である。
/// </summary>
public sealed class AircraftHistoryBuffer
{
    public const long DefaultMaxAgeSeconds = 1800; // 30 分
    public const int DefaultMaxPoints = 240;
    public const int DefaultMaxAircraft = 200;
    public const long DefaultVanishSeconds = 600; // 10 分
    public const double MinAxisSpanFt = 1000.0;

    private readonly long _maxAgeSeconds;
    private readonly int _maxPoints;
    private readonly int _maxAircraft;
    private readonly long _vanishSeconds;
    private readonly Dictionary<string, AircraftEntry> _byHex = new(StringComparer.OrdinalIgnoreCase);

    public AircraftHistoryBuffer(
        long maxAgeSeconds = DefaultMaxAgeSeconds,
        int maxPoints = DefaultMaxPoints,
        int maxAircraft = DefaultMaxAircraft,
        long vanishSeconds = DefaultVanishSeconds)
    {
        _maxAgeSeconds = maxAgeSeconds > 0 ? maxAgeSeconds : DefaultMaxAgeSeconds;
        _maxPoints = maxPoints > 0 ? maxPoints : DefaultMaxPoints;
        _maxAircraft = maxAircraft > 0 ? maxAircraft : DefaultMaxAircraft;
        _vanishSeconds = vanishSeconds > 0 ? vanishSeconds : DefaultVanishSeconds;
    }

    public int TrackedAircraftCount => _byHex.Count;

    /// <summary>
    /// 標本を 1 件追加する。前回以前のタイムスタンプ（重複取得・逆行）は拒否し false を返す。
    /// </summary>
    public bool Append(string? hex, HistorySample sample)
    {
        if (string.IsNullOrWhiteSpace(hex) || sample is null)
        {
            return false;
        }

        if (!_byHex.TryGetValue(hex, out var entry))
        {
            if (_byHex.Count >= _maxAircraft)
            {
                EvictOldestAircraft();
            }

            entry = new AircraftEntry();
            _byHex[hex] = entry;
        }

        if (entry.LastTimestamp.HasValue && sample.TimestampEpochSeconds <= entry.LastTimestamp.Value)
        {
            return false;
        }

        entry.Points.Add(sample);
        entry.LastTimestamp = sample.TimestampEpochSeconds;

        while (entry.Points.Count > _maxPoints)
        {
            entry.Points.RemoveAt(0);
        }

        var cutoff = sample.TimestampEpochSeconds - _maxAgeSeconds;
        while (entry.Points.Count > 0 && entry.Points[0].TimestampEpochSeconds < cutoff)
        {
            entry.Points.RemoveAt(0);
        }

        return true;
    }

    /// <summary>
    /// 古い標本と一定時間消失した機体を除去する。keepHex（選択中機体）は保持する。
    /// </summary>
    public void Prune(long nowEpochSeconds, string? keepHex = null)
    {
        var cutoff = nowEpochSeconds - _maxAgeSeconds;
        var toRemove = new List<string>();

        foreach (var (hex, entry) in _byHex)
        {
            while (entry.Points.Count > 0 && entry.Points[0].TimestampEpochSeconds < cutoff)
            {
                entry.Points.RemoveAt(0);
            }

            var isKept = keepHex is not null && string.Equals(hex, keepHex, StringComparison.OrdinalIgnoreCase);
            if (!isKept &&
                (!entry.LastTimestamp.HasValue ||
                 nowEpochSeconds - entry.LastTimestamp.Value > _vanishSeconds ||
                 entry.Points.Count == 0))
            {
                toRemove.Add(hex);
            }
        }

        foreach (var hex in toRemove)
        {
            _byHex.Remove(hex);
        }
    }

    public IReadOnlyList<HistorySample> GetPoints(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex) || !_byHex.TryGetValue(hex, out var entry))
        {
            return [];
        }

        return entry.Points.ToArray();
    }

    public long? GetLastTimestamp(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex) || !_byHex.TryGetValue(hex, out var entry))
        {
            return null;
        }

        return entry.LastTimestamp;
    }

    public void Clear() => _byHex.Clear();

    /// <summary>
    /// 高度標本列を幅 width・高さ height の矩形へ写すスパークラインを計算する。
    /// gapSeconds を超える欠測区間は別セグメントへ分割し、補間しない。
    /// Y 軸には高度幅の 10% 余白（最小軸幅 1,000 ft）を設ける。
    /// </summary>
    public static AltitudeSparkline BuildSparkline(
        IReadOnlyList<HistorySample>? points,
        int width,
        int height,
        long? gapSeconds = null)
    {
        if (points is null || points.Count == 0 || width <= 0 || height <= 0)
        {
            return new AltitudeSparkline([]);
        }

        var usable = new List<HistorySample>(points.Count);
        foreach (var p in points)
        {
            if (p.AltitudeFt.HasValue && double.IsFinite(p.AltitudeFt.Value))
            {
                usable.Add(p);
            }
        }

        if (usable.Count == 0)
        {
            return new AltitudeSparkline([]);
        }

        var t0 = usable[0].TimestampEpochSeconds;
        var t1 = usable[^1].TimestampEpochSeconds;
        var minAlt = usable[0].AltitudeFt!.Value;
        var maxAlt = minAlt;

        for (var i = 1; i < usable.Count; i++)
        {
            var alt = usable[i].AltitudeFt!.Value;
            if (alt < minAlt) minAlt = alt;
            if (alt > maxAlt) maxAlt = alt;
        }

        var rawSpan = maxAlt - minAlt;
        var pad = rawSpan * 0.10;
        if (rawSpan + 2.0 * pad < MinAxisSpanFt)
        {
            pad = (MinAxisSpanFt - rawSpan) / 2.0;
        }

        var axisMin = minAlt - pad;
        var axisMax = maxAlt + pad;
        var axisSpan = axisMax - axisMin;
        var tSpan = t1 - t0;

        var segments = new List<IReadOnlyList<SparklinePoint>>();
        List<SparklinePoint>? current = null;
        HistorySample? prev = null;

        foreach (var p in usable)
        {
            int x = tSpan > 0
                ? (int)Math.Floor((p.TimestampEpochSeconds - t0) / (double)tSpan * (width - 1) + 0.5)
                : width / 2;

            var y = (int)Math.Floor((1.0 - (p.AltitudeFt!.Value - axisMin) / axisSpan) * (height - 1) + 0.5);

            if (prev is null || (gapSeconds.HasValue && p.TimestampEpochSeconds - prev.TimestampEpochSeconds > gapSeconds.Value))
            {
                current = new List<SparklinePoint>();
                segments.Add(current);
            }

            current!.Add(new SparklinePoint(x, y));
            prev = p;
        }

        return new AltitudeSparkline(segments, minAlt, maxAlt, axisMin, axisMax, t0, t1);
    }

    /// <summary>
    /// Y 軸（高度 ft）の切りのよい目盛り一覧を計算する。
    /// Ratio は上端 0.0〜下端 1.0 の正規化位置。
    /// </summary>
    public static IReadOnlyList<SparklineAxisTick> BuildAltitudeAxisTicks(
        double axisMinFt,
        double axisMaxFt,
        double? minDataAltFt = null)
    {
        if (!double.IsFinite(axisMinFt) || !double.IsFinite(axisMaxFt) || axisMaxFt <= axisMinFt)
        {
            return [];
        }

        double[] niceSteps = [100, 200, 250, 500, 1000, 2000, 2500, 5000, 10000, 20000, 50000];
        bool preferNonNeg = !minDataAltFt.HasValue || minDataAltFt.Value >= 0.0;

        List<double> Collect(double step, bool nonNegativeOnly)
        {
            var list = new List<double>();
            double first = Math.Ceiling(axisMinFt / step) * step;
            for (double v = first; v <= axisMaxFt + step * 1e-6; v += step)
            {
                double normalized = Math.Abs(v) < 1e-9 ? 0.0 : v;
                if (nonNegativeOnly && normalized < 0.0)
                {
                    continue;
                }

                list.Add(normalized);
                if (list.Count >= 20)
                {
                    break;
                }
            }

            return list;
        }

        List<double>? chosen = null;

        if (preferNonNeg)
        {
            foreach (var step in niceSteps)
            {
                var candidate = Collect(step, nonNegativeOnly: true);
                if (candidate.Count is >= 3 and <= 4)
                {
                    chosen = candidate;
                    break;
                }
            }

            if (chosen is null)
            {
                foreach (var step in niceSteps)
                {
                    var candidate = Collect(step, nonNegativeOnly: true);
                    if (candidate.Count is >= 2 and <= 5)
                    {
                        chosen = candidate;
                        break;
                    }
                }
            }
        }

        if (chosen is null)
        {
            foreach (var step in niceSteps)
            {
                var candidate = Collect(step, nonNegativeOnly: false);
                if (candidate.Count is >= 2 and <= 5)
                {
                    chosen = candidate;
                    break;
                }
            }
        }

        if (chosen is null)
        {
            chosen = [axisMinFt, (axisMinFt + axisMaxFt) / 2.0, axisMaxFt];
        }

        double span = axisMaxFt - axisMinFt;
        var ticks = new List<SparklineAxisTick>(chosen.Count);
        foreach (var v in chosen)
        {
            double ratio = Math.Clamp((axisMaxFt - v) / span, 0.0, 1.0);
            string label = string.Format(CultureInfo.InvariantCulture, "{0:N0} ft", (int)Math.Round(v));
            ticks.Add(new SparklineAxisTick(ratio, label));
        }

        return ticks;
    }

    /// <summary>
    /// X 軸（時刻）の切りのよい目盛り一覧をローカル時刻基準で計算する。
    /// Ratio は左端 0.0〜右端 1.0 の正規化位置。
    /// </summary>
    public static IReadOnlyList<SparklineAxisTick> BuildTimeAxisTicks(
        long startEpochSeconds,
        long endEpochSeconds,
        TimeSpan localOffset,
        int maxTicks = 5)
    {
        maxTicks = Math.Clamp(maxTicks, 2, 8);

        static string FormatTime(long epochSeconds, TimeSpan offset, bool includeSeconds) =>
            DateTimeOffset.FromUnixTimeSeconds(epochSeconds)
                .ToOffset(offset)
                .ToString(includeSeconds ? "HH:mm:ss" : "HH:mm", CultureInfo.InvariantCulture);

        if (endEpochSeconds <= startEpochSeconds)
        {
            return [new SparklineAxisTick(0.5, FormatTime(endEpochSeconds, localOffset, includeSeconds: false))];
        }

        long tSpan = endEpochSeconds - startEpochSeconds;
        long offsetSec = (long)localOffset.TotalSeconds;
        long localStart = startEpochSeconds + offsetSec;
        long localEnd = endEpochSeconds + offsetSec;
        long[] niceSteps = [10, 15, 30, 60, 120, 300, 600, 900];

        List<long> Collect(long step)
        {
            var list = new List<long>();
            long firstLocal = (long)Math.Ceiling(localStart / (double)step) * step;
            for (long lt = firstLocal; lt <= localEnd; lt += step)
            {
                list.Add(lt - offsetSec);
                if (list.Count >= 20)
                {
                    break;
                }
            }

            return list;
        }

        List<long>? chosen = null;
        long chosenStep = 0;

        if (maxTicks >= 3)
        {
            foreach (var step in niceSteps)
            {
                var candidate = Collect(step);
                if (candidate.Count >= 3 && candidate.Count <= maxTicks)
                {
                    chosen = candidate;
                    chosenStep = step;
                    break;
                }
            }
        }

        if (chosen is null)
        {
            foreach (var step in niceSteps)
            {
                var candidate = Collect(step);
                if (candidate.Count >= 2 && candidate.Count <= maxTicks)
                {
                    chosen = candidate;
                    chosenStep = step;
                    break;
                }
            }
        }

        if (chosen is null)
        {
            chosen = [startEpochSeconds, endEpochSeconds];
            chosenStep = 0;
        }

        bool includeSeconds = chosenStep < 60;
        var ticks = new List<SparklineAxisTick>(chosen.Count);
        foreach (var ts in chosen)
        {
            double ratio = Math.Clamp((ts - startEpochSeconds) / (double)tSpan, 0.0, 1.0);
            ticks.Add(new SparklineAxisTick(ratio, FormatTime(ts, localOffset, includeSeconds)));
        }

        return ticks;
    }

    private void EvictOldestAircraft()
    {
        string? oldestHex = null;
        long? oldestT = null;

        foreach (var (hex, entry) in _byHex)
        {
            if (!oldestT.HasValue || (entry.LastTimestamp ?? long.MinValue) < oldestT.Value)
            {
                oldestHex = hex;
                oldestT = entry.LastTimestamp ?? long.MinValue;
            }
        }

        if (oldestHex is not null)
        {
            _byHex.Remove(oldestHex);
        }
    }

    private sealed class AircraftEntry
    {
        public List<HistorySample> Points { get; } = [];
        public long? LastTimestamp { get; set; }
    }
}
