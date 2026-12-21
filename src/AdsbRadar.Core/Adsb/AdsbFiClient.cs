using System.Globalization;
using System.Text;
using System.Text.Json;
using AdsbRadar.Core.Geo;
using AdsbRadar.Core.Http;
using AdsbRadar.Core.Internal;
using AdsbRadar.Core.Settings;

namespace AdsbRadar.Core.Adsb;

/// <summary>
/// adsb.fi Open Data API クライアント処理および航空機正規化・鮮度判定・ラベル配置ロジック。
/// Kindle 版 adsbradar_adsb.lua の移植である。
/// </summary>
public static class AdsbFiClient
{
    public const int MaxQueryRadiusNm = 250;
    public const int DefaultPollIntervalSeconds = 20;
    public const int MaxBackoffSeconds = 300;
    public const double LabelPaddingWidth = 8.0;
    public const double LabelPaddingHeight = 4.0;
    public const double LabelCollisionGap = 2.0;

    /// <summary>
    /// 表示レンジ（km）から問い合わせ半径（海里）へ換算する。上限 250 NM。
    /// </summary>
    public static int QueryRadiusNm(int rangeKm)
    {
        var nm = (int)Math.Ceiling(rangeKm / 1.852) + 2;
        return Math.Min(MaxQueryRadiusNm, Math.Max(1, nm));
    }

    /// <summary>
    /// 中心座標を小数第 3 位（約 100 m）に丸めた adsb.fi API v3 URL を構築する。
    /// </summary>
    public static string BuildUrl(double centerLat, double centerLon, int rangeKm)
    {
        var roundedLat = Math.Round(centerLat, 3, MidpointRounding.AwayFromZero);
        var roundedLon = Math.Round(centerLon, 3, MidpointRounding.AwayFromZero);
        var distNm = QueryRadiusNm(rangeKm);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"https://opendata.adsb.fi/api/v3/lat/{roundedLat:F3}/lon/{roundedLon:F3}/dist/{distNm}");
    }

    /// <summary>
    /// コールサインの "@" プレースホルダと空白を除去し、空なら null を返す。
    /// </summary>
    public static string? CleanCallsign(string? raw)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return null;
        }

        var sb = new StringBuilder(raw.Length);
        foreach (var ch in raw)
        {
            if (ch != '@' && !char.IsWhiteSpace(ch))
            {
                sb.Append(ch);
            }
        }

        return sb.Length == 0 ? null : sb.ToString();
    }

    /// <summary>
    /// 便詳細画面用の位置表示文字列。既定は小数第 3 位、fullPrecision 時は第 6 位。
    /// </summary>
    public static string FormatPositionText(double? lat, double? lon, bool fullPrecision = false)
    {
        if (!lat.HasValue || !lon.HasValue || !double.IsFinite(lat.Value) || !double.IsFinite(lon.Value))
        {
            return "不明";
        }

        return fullPrecision
            ? string.Create(CultureInfo.InvariantCulture, $"{lat.Value:F6}, {lon.Value:F6}")
            : string.Create(CultureInfo.InvariantCulture, $"{lat.Value:F3}, {lon.Value:F3}");
    }

    /// <summary>
    /// seen_pos（秒）と取得間隔（秒）から鮮度区分を返す。
    /// 1.5 倍超は Stale（薄く描画）、3 倍超は Drop（除外）。
    /// </summary>
    public static AircraftFreshness EvaluateFreshness(double? seenPosSeconds, int intervalSeconds = DefaultPollIntervalSeconds)
    {
        if (!seenPosSeconds.HasValue)
        {
            return AircraftFreshness.Fresh;
        }

        var interval = intervalSeconds > 0 ? intervalSeconds : DefaultPollIntervalSeconds;
        if (seenPosSeconds.Value > interval * 3.0)
        {
            return AircraftFreshness.Drop;
        }

        if (seenPosSeconds.Value > interval * 1.5)
        {
            return AircraftFreshness.Stale;
        }

        return AircraftFreshness.Fresh;
    }

    /// <summary>
    /// adsb.fi 生 JSON オブジェクト 1 件を正規化する。緯度・経度欠損は null。
    /// </summary>
    public static AircraftRecord? NormalizeAircraft(JsonElement raw)
    {
        if (raw.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var lat = JsonHelpers.GetDoubleOrNull(raw, "lat");
        var lon = JsonHelpers.GetDoubleOrNull(raw, "lon");
        if (!lat.HasValue || !lon.HasValue)
        {
            return null;
        }

        var isGround = false;
        double? altFt = null;
        if (raw.TryGetProperty("alt_baro", out var altBaroProp))
        {
            if (altBaroProp.ValueKind == JsonValueKind.String &&
                string.Equals(altBaroProp.GetString()?.Trim(), "ground", StringComparison.OrdinalIgnoreCase))
            {
                isGround = true;
            }
            else
            {
                altFt = JsonHelpers.ToDoubleOrNull(altBaroProp);
            }
        }

        if (!isGround && !altFt.HasValue)
        {
            altFt = JsonHelpers.GetDoubleOrNull(raw, "alt_geom");
        }

        var trackDeg = JsonHelpers.GetDoubleOrNull(raw, "track")
            ?? JsonHelpers.GetDoubleOrNull(raw, "true_heading")
            ?? JsonHelpers.GetDoubleOrNull(raw, "mag_heading");

        var baroRate = JsonHelpers.GetDoubleOrNull(raw, "baro_rate")
            ?? JsonHelpers.GetDoubleOrNull(raw, "geom_rate");

        return new AircraftRecord(
            Hex: JsonHelpers.GetTrimmedString(raw, "hex") ?? "?",
            Callsign: CleanCallsign(JsonHelpers.GetTrimmedString(raw, "flight")),
            Registration: JsonHelpers.GetTrimmedString(raw, "r"),
            TypeCode: JsonHelpers.GetTrimmedString(raw, "t"),
            Lat: lat.Value,
            Lon: lon.Value,
            IsGround: isGround,
            AltitudeFt: altFt,
            GroundSpeedKt: JsonHelpers.GetDoubleOrNull(raw, "gs"),
            TrackDeg: trackDeg,
            BaroRateFpm: baroRate,
            Squawk: JsonHelpers.GetStringOrNumber(raw, "squawk"),
            SeenPosSeconds: JsonHelpers.GetDoubleOrNull(raw, "seen_pos"),
            SeenSeconds: JsonHelpers.GetDoubleOrNull(raw, "seen"));
    }

    /// <summary>
    /// adsb.fi JSON 応答を解析し、距離・鮮度・地上機設定で絞り込む。
    /// </summary>
    public static (List<AircraftRecord> Aircraft, int RawCount) ParseAndFilter(
        string? json,
        double centerLat,
        double centerLon,
        int rangeKm,
        bool showGround = true,
        int intervalSeconds = DefaultPollIntervalSeconds)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return ([], 0);
        }

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            return ([], 0);
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("ac", out var acProp) ||
                acProp.ValueKind != JsonValueKind.Array)
            {
                return ([], 0);
            }

            var rawCount = 0;
            var list = new List<AircraftRecord>();
            foreach (var elem in acProp.EnumerateArray())
            {
                rawCount++;
                var normalized = NormalizeAircraft(elem);
                if (normalized is null)
                {
                    continue;
                }

                var (distKm, bearingDeg) = RadarProjection.DistanceAndBearing(
                    centerLat, centerLon, normalized.Lat, normalized.Lon);
                var freshness = EvaluateFreshness(normalized.SeenPosSeconds, intervalSeconds);

                if (distKm <= rangeKm &&
                    freshness != AircraftFreshness.Drop &&
                    (showGround || !normalized.IsGround))
                {
                    list.Add(normalized with
                    {
                        DistanceKm = distKm,
                        BearingDeg = bearingDeg,
                        Freshness = freshness,
                    });
                }
            }

            return (list, rawCount);
        }
    }

    /// <summary>
    /// ラベル 3 段（コールサイン／登録番号／Hex、高度、速度）の文字列配列を生成する。
    /// </summary>
    public static string[] FormatLabelLines(AircraftRecord aircraft, MeasurementUnits units)
    {
        ArgumentNullException.ThrowIfNull(aircraft);

        var name = CleanCallsign(aircraft.Callsign)
            ?? aircraft.Registration
            ?? aircraft.Hex;

        var lines = new List<string>(3) { name };

        if (aircraft.IsGround)
        {
            lines.Add("GND");
        }
        else if (aircraft.AltitudeFt.HasValue)
        {
            if (units == MeasurementUnits.Metric)
            {
                var meters = (int)Math.Floor(aircraft.AltitudeFt.Value * 0.3048 + 0.5);
                lines.Add(string.Create(CultureInfo.InvariantCulture, $"{meters}m"));
            }
            else if (aircraft.AltitudeFt.Value >= 10000.0)
            {
                var fl = (int)Math.Floor(aircraft.AltitudeFt.Value / 100.0 + 0.5);
                lines.Add(string.Create(CultureInfo.InvariantCulture, $"FL{fl}"));
            }
            else
            {
                var ft = (int)Math.Floor(aircraft.AltitudeFt.Value + 0.5);
                lines.Add(string.Create(CultureInfo.InvariantCulture, $"{ft}ft"));
            }
        }

        if (aircraft.GroundSpeedKt.HasValue)
        {
            if (units == MeasurementUnits.Metric)
            {
                var kmh = (int)Math.Floor(aircraft.GroundSpeedKt.Value * 1.852 + 0.5);
                lines.Add(string.Create(CultureInfo.InvariantCulture, $"{kmh}km/h"));
            }
            else
            {
                var kt = (int)Math.Floor(aircraft.GroundSpeedKt.Value + 0.5);
                lines.Add(string.Create(CultureInfo.InvariantCulture, $"{kt}kt"));
            }
        }

        return lines.ToArray();
    }

    public static string FormatLabelText(AircraftRecord aircraft, MeasurementUnits units) =>
        string.Join(' ', FormatLabelLines(aircraft, units));

    /// <summary>
    /// 距離リング数値ラベルの配置点（北東 45 度軸上）。
    /// </summary>
    public static PointD RingLabelPoint(double centerX, double centerY, double radiusPx)
    {
        const double invSqrt2 = 0.7071067811865476;
        var d = radiusPx * invSqrt2;
        return new PointD(Math.Floor(centerX + d + 0.5), Math.Floor(centerY - d + 0.5));
    }

    /// <summary>
    /// 優先順位（選択中＞近距離＞低高度）に基づき、衝突回避・引き出し線接続点付きのラベル配置を計算する。
    /// </summary>
    public static List<PlacedLabel> PlaceLabels(
        IReadOnlyList<RadarAircraftItem> items,
        int maxLabels,
        string? selectedHex,
        MeasurementUnits units,
        Func<IReadOnlyList<string>, (double Width, double Height)> measureLines,
        LabelBounds? bounds = null)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(measureLines);

        if (maxLabels <= 0 || items.Count == 0)
        {
            return [];
        }

        var order = Enumerable.Range(0, items.Count).ToList();
        order.Sort((a, b) =>
        {
            var aa = items[a].Aircraft;
            var bb = items[b].Aircraft;
            var aSel = selectedHex is not null && string.Equals(aa.Hex, selectedHex, StringComparison.OrdinalIgnoreCase);
            var bSel = selectedHex is not null && string.Equals(bb.Hex, selectedHex, StringComparison.OrdinalIgnoreCase);
            if (aSel != bSel)
            {
                return aSel ? -1 : 1;
            }

            var distCmp = aa.DistanceKm.CompareTo(bb.DistanceKm);
            if (distCmp != 0)
            {
                return distCmp;
            }

            var altA = aa.AltitudeFt ?? 1e9;
            var altB = bb.AltitudeFt ?? 1e9;
            var altCmp = altA.CompareTo(altB);
            return altCmp != 0 ? altCmp : a.CompareTo(b);
        });

        var accepted = new List<PlacedLabel>(Math.Min(maxLabels, items.Count));
        foreach (var index in order)
        {
            if (accepted.Count >= maxLabels)
            {
                break;
            }

            var item = items[index];
            var lines = FormatLabelLines(item.Aircraft, units);
            var (w, h) = measureLines(lines);
            var rw = w + LabelPaddingWidth;
            var rh = h + LabelPaddingHeight;

            var candidates = BuildOffsetCandidates(rw, rh);
            PlacedLabel? placed = null;

            for (var ci = 0; ci < candidates.Count; ci++)
            {
                var offset = candidates[ci];
                var x = item.ScreenX + offset.X;
                var y = item.ScreenY + offset.Y;

                if (bounds is not null)
                {
                    if (x < bounds.X || y < bounds.Y ||
                        x + rw > bounds.X + bounds.Width ||
                        y + rh > bounds.Y + bounds.Height)
                    {
                        continue;
                    }
                }

                var collides = false;
                for (var j = 0; j < accepted.Count; j++)
                {
                    if (RectsOverlap(x, y, rw, rh, accepted[j], LabelCollisionGap))
                    {
                        collides = true;
                        break;
                    }
                }

                if (!collides)
                {
                    var anchorX = Math.Clamp(item.ScreenX, x, x + rw);
                    var anchorY = Math.Clamp(item.ScreenY, y, y + rh);
                    placed = new PlacedLabel(
                        ItemIndex: index,
                        X: x,
                        Y: y,
                        Width: rw,
                        Height: rh,
                        Lines: lines,
                        HasLeader: ci > 0,
                        AnchorX: anchorX,
                        AnchorY: anchorY);
                    break;
                }
            }

            if (placed is not null)
            {
                accepted.Add(placed);
            }
        }

        return accepted;
    }

    private static List<PointD> BuildOffsetCandidates(double rw, double rh)
    {
        var halfRh = Math.Floor(rh / 2.0);
        var halfRw = Math.Floor(rw / 2.0);
        PointD[] baseOffsets =
        [
            new(14, -halfRh),
            new(14, -rh - 10),
            new(14, 10),
            new(-14 - rw, -halfRh),
            new(-14 - rw, -rh - 10),
            new(-14 - rw, 10),
            new(-halfRw, -rh - 16),
            new(-halfRw, 16),
        ];

        var candidates = new List<PointD>(baseOffsets.Length * (1 + 7 * 8) + 7 * 8);
        candidates.AddRange(baseOffsets);

        for (var step = 1; step <= 7; step++)
        {
            var dx = step * 36.0;
            var dy = step * 26.0;
            foreach (var p in baseOffsets)
            {
                candidates.Add(new PointD(p.X + dx, p.Y));
                candidates.Add(new PointD(p.X - dx, p.Y));
                candidates.Add(new PointD(p.X, p.Y + dy));
                candidates.Add(new PointD(p.X, p.Y - dy));
                candidates.Add(new PointD(p.X + dx, p.Y + dy));
                candidates.Add(new PointD(p.X + dx, p.Y - dy));
                candidates.Add(new PointD(p.X - dx, p.Y + dy));
                candidates.Add(new PointD(p.X - dx, p.Y - dy));
            }

            var radius = 70.0 + step * 55.0;
            for (var deg = 0; deg <= 315; deg += 45)
            {
                var rad = deg * (Math.PI / 180.0);
                candidates.Add(new PointD(
                    Math.Floor(radius * Math.Sin(rad) - rw / 2.0),
                    Math.Floor(-radius * Math.Cos(rad) - rh / 2.0)));
            }
        }

        return candidates;
    }

    private static bool RectsOverlap(double ax, double ay, double aw, double ah, PlacedLabel b, double gap) =>
        ax - gap < b.X + b.Width &&
        b.X - gap < ax + aw &&
        ay - gap < b.Y + b.Height &&
        b.Y - gap < ay + ah;

    /// <summary>
    /// 連続失敗回数に対する指数バックオフ秒数（上限 300 秒）。
    /// </summary>
    public static int ComputeBackoffDelaySeconds(int intervalSeconds, int consecutiveFailures)
    {
        if (consecutiveFailures <= 0)
        {
            return intervalSeconds;
        }

        var factor = 1 << Math.Min(consecutiveFailures, 4);
        var delay = intervalSeconds * factor;
        return Math.Min(MaxBackoffSeconds, delay);
    }

    /// <summary>
    /// モック差し替え可能な HTTP 経由で adsb.fi から航空機一覧を取得・絞り込みする。
    /// </summary>
    public static async Task<AdsbFetchResult> FetchAsync(
        IHttpTransport transport,
        double centerLat,
        double centerLon,
        int rangeKm,
        bool showGround = true,
        int intervalSeconds = DefaultPollIntervalSeconds,
        Func<long>? nowEpochSeconds = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(transport);

        var url = BuildUrl(centerLat, centerLon, rangeKm);
        var request = new HttpTransportRequest(url, Timeout: TimeSpan.FromSeconds(15));
        var response = await transport.GetAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccess)
        {
            throw new InvalidOperationException($"adsb.fi HTTP {response.StatusCode}");
        }

        var body = response.BodyAsUtf8();
        var (aircraft, rawCount) = ParseAndFilter(body, centerLat, centerLon, rangeKm, showGround, intervalSeconds);
        var fetchedAt = nowEpochSeconds?.Invoke() ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        return new AdsbFetchResult(aircraft, fetchedAt, url, rawCount);
    }
}
