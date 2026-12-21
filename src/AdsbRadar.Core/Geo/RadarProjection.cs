using System.Globalization;

namespace AdsbRadar.Core.Geo;

/// <summary>
/// 2次元座標（km またはピクセル）。
/// </summary>
public readonly record struct PointD(double X, double Y);

/// <summary>
/// 経緯度（10進度、WGS84）。
/// </summary>
public readonly record struct LatLon(double Latitude, double Longitude);

/// <summary>
/// Web Mercator タイル座標。
/// </summary>
public readonly record struct TileCoord(int Z, int X, int Y)
{
    public string Key => string.Create(CultureInfo.InvariantCulture, $"{Z}/{X}/{Y}");
}

/// <summary>
/// 方位等距離投影（球面近似）、大円距離・方位、タイル列挙、および Douglas-Peucker 簡略化。
/// Kindle 版 adsbradar_projection.lua の移植である。
/// </summary>
public static class RadarProjection
{
    public const double EarthRadiusKm = 6371.0;
    public const int TileExtent = 4096;

    public static readonly IReadOnlyList<int> RangesKm = [10, 30, 50, 100, 200];

    public static int? ZoomForRange(int rangeKm) => rangeKm switch
    {
        10 => 11,
        30 => 10,
        50 => 10,
        100 => 9,
        200 => 8,
        _ => null,
    };

    /// <summary>
    /// タイル extent（4096）単位の Douglas-Peucker 許容誤差。
    /// </summary>
    public static double ToleranceForZoom(int zoom) => zoom switch
    {
        8 => 13.0,
        9 => 13.0,
        10 => 10.0,
        11 => 5.0,
        _ => 10.0,
    };

    public static bool IsValidRange(int rangeKm) => ZoomForRange(rangeKm).HasValue;

    /// <summary>
    /// 距離リングに表示する切りのよい半径（km）一覧を昇順で返す。
    /// </summary>
    public static IReadOnlyList<int> GetRangeRingDistancesKm(int rangeKm)
    {
        if (rangeKm <= 0)
        {
            return [];
        }

        return rangeKm switch
        {
            10 => [2, 4, 6, 8, 10],
            30 => [10, 20, 30],
            50 => [10, 20, 30, 40, 50],
            100 => [25, 50, 75, 100],
            200 => [50, 100, 150, 200],
            _ => BuildNiceRingDistances(rangeKm),
        };
    }

    /// <summary>
    /// レンジに応じた速度ベクトル線の予測時間（分）。
    /// </summary>
    public static double VelocityVectorMinutesForRange(int rangeKm) => rangeKm switch
    {
        10 => 0.5,
        30 => 1.0,
        50 => 1.0,
        100 => 2.0,
        200 => 3.0,
        _ => 1.5,
    };

    /// <summary>
    /// 針路方向へ数分後の予測位置までの速度ベクトル線終点をスクリーン座標で返す。
    /// 速度不明・非正、または長さが極小の場合は null を返す。
    /// </summary>
    public static PointD? ComputeVelocityVectorEnd(
        double screenX,
        double screenY,
        double groundSpeedKt,
        double trackDeg,
        int rangeKm,
        double radiusPx)
    {
        if (!double.IsFinite(groundSpeedKt) || groundSpeedKt <= 0.0 ||
            !double.IsFinite(trackDeg) ||
            rangeKm <= 0 ||
            !double.IsFinite(radiusPx) || radiusPx <= 0.0)
        {
            return null;
        }

        var minutes = VelocityVectorMinutesForRange(rangeKm);
        var distKm = groundSpeedKt * 1.852 * (minutes / 60.0);
        var lenPx = Math.Min(distKm / rangeKm * radiusPx, radiusPx * 0.35);
        if (lenPx < 2.0)
        {
            return null;
        }

        var rad = DegreesToRadians(trackDeg);
        return new PointD(screenX + lenPx * Math.Sin(rad), screenY - lenPx * Math.Cos(rad));
    }

    private static List<int> BuildNiceRingDistances(int rangeKm)
    {
        var rawStep = rangeKm / 4.0;
        var mag = Math.Pow(10.0, Math.Floor(Math.Log10(Math.Max(1.0, rawStep))));
        var norm = rawStep / mag;
        var niceNorm = norm <= 1.0 ? 1.0 : norm <= 2.0 ? 2.0 : norm <= 2.5 ? 2.5 : norm <= 5.0 ? 5.0 : 10.0;
        var step = Math.Max(1, (int)Math.Round(niceNorm * mag));

        var list = new List<int>();
        for (var d = step; d < rangeKm; d += step)
        {
            list.Add(d);
        }

        list.Add(rangeKm);
        return list;
    }

    /// <summary>
    /// 方位等距離投影の順変換。中心に対する xKm（東）と yKm（北）を返す。
    /// </summary>
    public static PointD ForwardKm(double centerLat, double centerLon, double lat, double lon)
    {
        var phi0 = DegreesToRadians(centerLat);
        var phi = DegreesToRadians(lat);
        var dLambda = DegreesToRadians(lon - centerLon);

        var cosC = Math.Sin(phi0) * Math.Sin(phi) + Math.Cos(phi0) * Math.Cos(phi) * Math.Cos(dLambda);
        cosC = Math.Clamp(cosC, -1.0, 1.0);
        var c = Math.Acos(cosC);
        if (c < 1e-12)
        {
            return new PointD(0.0, 0.0);
        }

        var k = c / Math.Sin(c);
        var x = EarthRadiusKm * k * Math.Cos(phi) * Math.Sin(dLambda);
        var y = EarthRadiusKm * k * (Math.Cos(phi0) * Math.Sin(phi) - Math.Sin(phi0) * Math.Cos(phi) * Math.Cos(dLambda));
        return new PointD(x, y);
    }

    /// <summary>
    /// 方位等距離投影の逆変換。中心からの xKm（東）、yKm（北）を経緯度へ戻す。
    /// </summary>
    public static LatLon InverseKm(double centerLat, double centerLon, double xKm, double yKm)
    {
        var rho = Math.Sqrt(xKm * xKm + yKm * yKm);
        if (rho < 1e-12)
        {
            return new LatLon(centerLat, centerLon);
        }

        var phi0 = DegreesToRadians(centerLat);
        var lam0 = DegreesToRadians(centerLon);
        var c = rho / EarthRadiusKm;
        var sinC = Math.Sin(c);
        var cosC = Math.Cos(c);

        var sinPhi = cosC * Math.Sin(phi0) + (yKm * sinC * Math.Cos(phi0)) / rho;
        sinPhi = Math.Clamp(sinPhi, -1.0, 1.0);
        var phi = Math.Asin(sinPhi);

        var lam = lam0 + Math.Atan2(
            xKm * sinC,
            rho * Math.Cos(phi0) * cosC - yKm * Math.Sin(phi0) * sinC);

        var latDeg = RadiansToDegrees(phi);
        var lonDeg = RadiansToDegrees(lam);
        lonDeg = ((lonDeg + 180.0) % 360.0 + 360.0) % 360.0 - 180.0;
        return new LatLon(latDeg, lonDeg);
    }

    /// <summary>
    /// 中心からの km 座標をレーダー画面座標（東=+X、北=-Y）へ変換する。
    /// </summary>
    public static PointD KmToScreen(PointD offsetKm, double rangeKm, double centerX, double centerY, double radiusPx)
    {
        if (rangeKm <= 0.0)
        {
            return new PointD(centerX, centerY);
        }

        var scale = radiusPx / rangeKm;
        return new PointD(centerX + offsetKm.X * scale, centerY - offsetKm.Y * scale);
    }

    /// <summary>
    /// 経緯度をレーダー画面座標へ直接変換する。
    /// </summary>
    public static PointD LatLonToScreen(
        double centerLat,
        double centerLon,
        double lat,
        double lon,
        double rangeKm,
        double centerX,
        double centerY,
        double radiusPx)
    {
        var km = ForwardKm(centerLat, centerLon, lat, lon);
        return KmToScreen(km, rangeKm, centerX, centerY, radiusPx);
    }

    /// <summary>
    /// 大円距離（km）と初期方位（度、0=北、[0, 360)）を返す。
    /// </summary>
    public static (double DistanceKm, double BearingDeg) DistanceAndBearing(
        double centerLat,
        double centerLon,
        double lat,
        double lon)
    {
        var phi0 = DegreesToRadians(centerLat);
        var phi = DegreesToRadians(lat);
        var dLambda = DegreesToRadians(lon - centerLon);

        var cosC = Math.Sin(phi0) * Math.Sin(phi) + Math.Cos(phi0) * Math.Cos(phi) * Math.Cos(dLambda);
        cosC = Math.Clamp(cosC, -1.0, 1.0);
        var dist = EarthRadiusKm * Math.Acos(cosC);

        var y = Math.Sin(dLambda) * Math.Cos(phi);
        var x = Math.Cos(phi0) * Math.Sin(phi) - Math.Sin(phi0) * Math.Cos(phi) * Math.Cos(dLambda);
        var bearing = RadiansToDegrees(Math.Atan2(y, x));
        bearing = ((bearing % 360.0) + 360.0) % 360.0;
        return (dist, bearing);
    }

    /// <summary>
    /// 経緯度を Web Mercator の小数タイル座標へ変換する。
    /// </summary>
    public static (double TileX, double TileY) LonLatToTileFraction(double lat, double lon, int zoom)
    {
        var n = Math.Pow(2.0, zoom);
        var x = (lon + 180.0) / 360.0 * n;
        var phi = DegreesToRadians(Math.Clamp(lat, -85.05112878, 85.05112878));
        var y = (1.0 - Math.Log(Math.Tan(phi) + 1.0 / Math.Cos(phi)) / Math.PI) / 2.0 * n;
        return (x, y);
    }

    /// <summary>
    /// Web Mercator の小数タイル座標を経緯度へ戻す。
    /// </summary>
    public static LatLon TileFractionToLonLat(double tileX, double tileY, int zoom)
    {
        var n = Math.Pow(2.0, zoom);
        var lon = tileX / n * 360.0 - 180.0;
        var t = Math.PI * (1.0 - 2.0 * tileY / n);
        var lat = RadiansToDegrees(Math.Atan(Math.Sinh(t)));
        return new LatLon(lat, lon);
    }

    /// <summary>
    /// 指定レンジの円を覆う Web Mercator タイル座標（外接矩形）を x, y 昇順で列挙する。
    /// </summary>
    public static List<TileCoord> TilesForRange(double centerLat, double centerLon, int rangeKm)
    {
        var zoomOpt = ZoomForRange(rangeKm);
        if (!zoomOpt.HasValue)
        {
            return new List<TileCoord>();
        }

        var z = zoomOpt.Value;
        var dLat = rangeKm / 111.32;
        var cosLat = Math.Cos(DegreesToRadians(centerLat));
        if (Math.Abs(cosLat) < 0.01)
        {
            cosLat = 0.01;
        }

        var dLon = rangeKm / (111.32 * cosLat);
        var maxIndex = (1 << z) - 1;

        var (fx0, fy1) = LonLatToTileFraction(centerLat - dLat, centerLon - dLon, z);
        var (fx1, fy0) = LonLatToTileFraction(centerLat + dLat, centerLon + dLon, z);

        var x0 = Math.Clamp((int)Math.Floor(fx0), 0, maxIndex);
        var x1 = Math.Clamp((int)Math.Floor(fx1), 0, maxIndex);
        var y0 = Math.Clamp((int)Math.Floor(fy0), 0, maxIndex);
        var y1 = Math.Clamp((int)Math.Floor(fy1), 0, maxIndex);

        var tiles = new List<TileCoord>((x1 - x0 + 1) * (y1 - y0 + 1));
        for (var x = x0; x <= x1; x++)
        {
            for (var y = y0; y <= y1; y++)
            {
                tiles.Add(new TileCoord(z, x, y));
            }
        }

        return tiles;
    }

    /// <summary>
    /// 複数レンジ分のタイルの和集合を z, x, y 昇順で返す。
    /// </summary>
    public static List<TileCoord> TilesForRanges(double centerLat, double centerLon, IEnumerable<int> rangesKm)
    {
        var seen = new HashSet<TileCoord>();
        var list = new List<TileCoord>();
        foreach (var range in rangesKm)
        {
            foreach (var tile in TilesForRange(centerLat, centerLon, range))
            {
                if (seen.Add(tile))
                {
                    list.Add(tile);
                }
            }
        }

        list.Sort((a, b) =>
        {
            var cmp = a.Z.CompareTo(b.Z);
            if (cmp != 0) return cmp;
            cmp = a.X.CompareTo(b.X);
            if (cmp != 0) return cmp;
            return a.Y.CompareTo(b.Y);
        });
        return list;
    }

    /// <summary>
    /// 平坦配列 [x0, y0, x1, y1, ...] に対する反復版 Douglas-Peucker 簡略化。
    /// </summary>
    public static double[] Simplify(IReadOnlyList<double> points, double tolerance)
    {
        var n = points.Count / 2;
        if (n <= 2)
        {
            var copy = new double[points.Count];
            for (var i = 0; i < points.Count; i++)
            {
                copy[i] = points[i];
            }

            return copy;
        }

        var keep = new bool[n];
        keep[0] = true;
        keep[n - 1] = true;

        var stack = new Stack<(int First, int Last)>();
        stack.Push((0, n - 1));
        var tol2 = tolerance * tolerance;

        while (stack.Count > 0)
        {
            var (first, last) = stack.Pop();
            var x1 = points[first * 2];
            var y1 = points[first * 2 + 1];
            var x2 = points[last * 2];
            var y2 = points[last * 2 + 1];
            var dx = x2 - x1;
            var dy = y2 - y1;
            var len2 = dx * dx + dy * dy;

            var maxD2 = 0.0;
            var maxIndex = -1;
            for (var i = first + 1; i < last; i++)
            {
                var px = points[i * 2];
                var py = points[i * 2 + 1];
                double d2;
                if (len2 == 0.0)
                {
                    var ox = px - x1;
                    var oy = py - y1;
                    d2 = ox * ox + oy * oy;
                }
                else
                {
                    var cross = dx * (py - y1) - dy * (px - x1);
                    d2 = (cross * cross) / len2;
                }

                if (d2 > maxD2)
                {
                    maxD2 = d2;
                    maxIndex = i;
                }
            }

            if (maxIndex >= 0 && maxD2 > tol2)
            {
                keep[maxIndex] = true;
                stack.Push((first, maxIndex));
                stack.Push((maxIndex, last));
            }
        }

        var count = 0;
        for (var i = 0; i < n; i++)
        {
            if (keep[i])
            {
                count++;
            }
        }

        var result = new double[count * 2];
        var outIndex = 0;
        for (var i = 0; i < n; i++)
        {
            if (keep[i])
            {
                result[outIndex++] = points[i * 2];
                result[outIndex++] = points[i * 2 + 1];
            }
        }

        return result;
    }

    private static double DegreesToRadians(double deg) => deg * (Math.PI / 180.0);

    private static double RadiansToDegrees(double rad) => rad * (180.0 / Math.PI);
}
