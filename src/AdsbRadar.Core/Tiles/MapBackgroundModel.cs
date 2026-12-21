using System.Globalization;
using AdsbRadar.Core.Geo;
using AdsbRadar.Core.Profiles;
using AdsbRadar.Core.Settings;

namespace AdsbRadar.Core.Tiles;

/// <summary>
/// 背景ベクタ描画パスの種別。描画順はこの列挙値の順と一致する。
/// </summary>
public enum MapRenderKind
{
    WaterFill = 0,
    AdminBoundary = 1,
    RiverLine = 2,
    RailLine = 3,
    RoadLine = 4,
    Coastline = 5,
}

/// <summary>
/// レーダー画面座標へ変換済みの単一パス。
/// </summary>
public sealed record MapVectorPath(IReadOnlyList<PointD> Points, bool Closed);

/// <summary>
/// UI 描画層（Win2D / Skia）へ渡す背景ベクタ地物の中間表現。
/// </summary>
public sealed record MapVectorFeature(
    MapRenderKind Kind,
    int VtCode,
    IReadOnlyList<MapVectorPath> Paths);

/// <summary>
/// 1 画面分のレーダー背景中間表現。
/// </summary>
public sealed record MapBackgroundScene(
    string CacheKey,
    double CenterX,
    double CenterY,
    double RadiusPx,
    int RangeKm,
    EffectiveMapLayers Layers,
    IReadOnlyList<MapVectorFeature> Features,
    int LoadedTileCount);

/// <summary>
/// 背景キャッシュキーの分解結果。
/// </summary>
public sealed record ParsedBackgroundKey(
    string ProfileId,
    double Lat,
    double Lon,
    int RangeKm,
    string LayerSignature,
    int SizePx);

/// <summary>
/// 背景キャッシュ LRU 索引の 1 項目。
/// </summary>
public sealed record BackgroundLruEntry(
    long UsedEpochSeconds,
    string FileName,
    string Key);

/// <summary>
/// 背景生成用の中間表現構築、背景キャッシュキー／ファイル名、および LRU 索引管理。
/// Kindle 版 adsbradar_background.lua および main.lua の描画順に対応。
/// </summary>
public static class MapBackgroundModel
{
    public const int DefaultMaxEntries = 10;

    /// <summary>
    /// タイルデータからレーダー画面座標へ変換済みの背景描画中間表現を構築する。
    /// 描画順：水域塗り → 行政界 → 河川 → 鉄道 → 道路 → 海岸線（WA 5100..5199）。
    /// </summary>
    public static MapBackgroundScene BuildRadarScene(
        AirspaceProfile profile,
        int rangeKm,
        EffectiveMapLayers layers,
        int sizePx,
        IReadOnlyDictionary<TileCoord, CachedTile> loadedTiles,
        double? centerX = null,
        double? centerY = null,
        double? radiusPx = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(loadedTiles);

        var cx = centerX ?? sizePx / 2.0;
        var cy = centerY ?? sizePx / 2.0;
        var r = radiusPx ?? sizePx / 2.0;
        var key = BuildKey(profile, rangeKm, layers.ToSignature(), sizePx);
        var features = new List<MapVectorFeature>();

        if (loadedTiles.Count == 0)
        {
            return new MapBackgroundScene(key, cx, cy, r, rangeKm, layers, features, 0);
        }

        // 描画順を決定的に保つためタイル座標をソートして走査する。
        var orderedTiles = loadedTiles
            .OrderBy(kv => kv.Key.Z)
            .ThenBy(kv => kv.Key.X)
            .ThenBy(kv => kv.Key.Y)
            .ToList();

        var passes = new (string SourceLayer, MapRenderKind Kind, bool Enabled)[]
        {
            ("WA", MapRenderKind.WaterFill, layers.Water),
            ("AdmBdry", MapRenderKind.AdminBoundary, layers.Admin),
            ("RvrCL", MapRenderKind.RiverLine, layers.River),
            ("RailCL", MapRenderKind.RailLine, layers.Rail),
            ("RdCL", MapRenderKind.RoadLine, layers.Road),
            ("WA", MapRenderKind.Coastline, layers.Water),
        };

        foreach (var pass in passes)
        {
            if (!pass.Enabled)
            {
                continue;
            }

            foreach (var (tile, cached) in orderedTiles)
            {
                foreach (var feat in cached.Features)
                {
                    if (!string.Equals(feat.Layer, pass.SourceLayer, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if (pass.Kind == MapRenderKind.Coastline &&
                        !(feat.VtCode >= 5100 && feat.VtCode < 5200))
                    {
                        continue;
                    }

                    var screenPaths = new List<MapVectorPath>(feat.Paths.Count);
                    foreach (var path in feat.Paths)
                    {
                        if (path.Points.Length / 2 < 2)
                        {
                            continue;
                        }

                        if (pass.Kind == MapRenderKind.Coastline)
                        {
                            // MVT タイル境界でクリップされた海域ポリゴンの外周辺（縦横の直線）を除外する。
                            var interiorRuns = ExtractInteriorCoastlineRuns(path);
                            foreach (var run in interiorRuns)
                            {
                                var projected = ProjectTilePoints(run.Points, tile, profile, rangeKm, cx, cy, r);
                                screenPaths.Add(new MapVectorPath(projected, run.Closed));
                            }
                        }
                        else
                        {
                            var projected = ProjectTilePoints(path.Points, tile, profile, rangeKm, cx, cy, r);
                            screenPaths.Add(new MapVectorPath(projected, path.Closed));
                        }
                    }

                    if (screenPaths.Count > 0)
                    {
                        features.Add(new MapVectorFeature(pass.Kind, feat.VtCode, screenPaths));
                    }
                }
            }
        }

        return new MapBackgroundScene(key, cx, cy, r, rangeKm, layers, features, orderedTiles.Count);
    }

    private static PointD[] ProjectTilePoints(
        int[] points,
        TileCoord tile,
        AirspaceProfile profile,
        int rangeKm,
        double cx,
        double cy,
        double r)
    {
        var pointCount = points.Length / 2;
        var screenPoints = new PointD[pointCount];
        for (var i = 0; i < pointCount; i++)
        {
            var fx = tile.X + points[i * 2] / (double)RadarProjection.TileExtent;
            var fy = tile.Y + points[i * 2 + 1] / (double)RadarProjection.TileExtent;
            var latLon = RadarProjection.TileFractionToLonLat(fx, fy, tile.Z);
            screenPoints[i] = RadarProjection.LatLonToScreen(
                profile.Lat,
                profile.Lon,
                latLon.Latitude,
                latLon.Longitude,
                rangeKm,
                cx,
                cy,
                r);
        }

        return screenPoints;
    }

    /// <summary>
    /// タイル外周またはバッファ外側に沿う境界辺かどうかを判定する。
    /// </summary>
    private static bool IsTileBoundaryEdge(int x0, int y0, int x1, int y1)
    {
        const int minBound = 2;
        const int maxBound = RadarProjection.TileExtent - 2;
        return (x0 <= minBound && x1 <= minBound)
            || (x0 >= maxBound && x1 >= maxBound)
            || (y0 <= minBound && y1 <= minBound)
            || (y0 >= maxBound && y1 >= maxBound);
    }

    /// <summary>
    /// 海域ポリゴン外周からタイル境界辺を除いた連続線分（真の海岸線）を抽出する。
    /// 全辺がタイル内側にある閉パス（島など）は閉じたまま返す。
    /// </summary>
    private static List<CachedTilePath> ExtractInteriorCoastlineRuns(CachedTilePath path)
    {
        var n = path.Points.Length / 2;
        var edgeCount = path.Closed ? n : n - 1;
        if (edgeCount <= 0)
        {
            return [];
        }

        var runs = new List<List<int>>();
        List<int>? current = null;
        var droppedAny = false;

        for (var i = 0; i < edgeCount; i++)
        {
            var next = (i + 1) % n;
            var x0 = path.Points[i * 2];
            var y0 = path.Points[i * 2 + 1];
            var x1 = path.Points[next * 2];
            var y1 = path.Points[next * 2 + 1];

            if (IsTileBoundaryEdge(x0, y0, x1, y1))
            {
                droppedAny = true;
                current = null;
                continue;
            }

            if (current is null)
            {
                current = [x0, y0, x1, y1];
                runs.Add(current);
            }
            else
            {
                current.Add(x1);
                current.Add(y1);
            }
        }

        if (runs.Count == 0)
        {
            return [];
        }

        if (!droppedAny && path.Closed)
        {
            return [path];
        }

        // 閉パスで先頭ランと末尾ランが頂点 0 で繋がる場合は 1 本へ結合する。
        if (path.Closed && runs.Count >= 2)
        {
            var first = runs[0];
            var last = runs[^1];
            if (last[^2] == first[0] && last[^1] == first[1])
            {
                for (var i = 2; i < first.Count; i++)
                {
                    last.Add(first[i]);
                }

                runs.RemoveAt(0);
            }
        }

        var result = new List<CachedTilePath>(runs.Count);
        foreach (var run in runs)
        {
            if (run.Count >= 4)
            {
                result.Add(new CachedTilePath(run.ToArray(), Closed: false));
            }
        }

        return result;
    }

    /// <summary>
    /// プロファイル・座標・レンジ・レイヤー署名・寸法から背景キャッシュキーを生成する。
    /// </summary>
    public static string BuildKey(AirspaceProfile profile, int rangeKm, string layerSignature, int sizePx)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{profile.Id}|{profile.Lat:F6},{profile.Lon:F6}|{rangeKm}|{layerSignature}|{sizePx}");
    }

    /// <summary>
    /// 背景キャッシュキーを分解する。不正形式なら false を返す。
    /// </summary>
    public static bool TryParseKey(string? key, out ParsedBackgroundKey? parsed)
    {
        parsed = null;
        if (string.IsNullOrEmpty(key))
        {
            return false;
        }

        var parts = key.Split('|');
        if (parts.Length != 5 || string.IsNullOrEmpty(parts[0]))
        {
            return false;
        }

        var coordParts = parts[1].Split(',');
        if (coordParts.Length != 2)
        {
            return false;
        }

        if (!double.TryParse(coordParts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var lat) ||
            !double.TryParse(coordParts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var lon) ||
            !int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var rangeKm) ||
            !int.TryParse(parts[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out var sizePx))
        {
            return false;
        }

        parsed = new ParsedBackgroundKey(parts[0], lat, lon, rangeKm, parts[3], sizePx);
        return true;
    }

    /// <summary>
    /// キーから安全な背景キャッシュファイル名（bg_xxxxxxxxxxxxxxxx.adbg）を生成する。
    /// </summary>
    public static string ComputeFileName(string key)
    {
        ArgumentNullException.ThrowIfNull(key);

        uint h1 = 5381;
        uint h2 = 0;
        var bytes = System.Text.Encoding.UTF8.GetBytes(key);
        foreach (var b in bytes)
        {
            h1 = unchecked(h1 * 33U + b);
            h2 = unchecked(h2 * 31U + b);
        }

        return string.Create(CultureInfo.InvariantCulture, $"bg_{h1:x8}{h2:x8}.adbg");
    }

    /// <summary>
    /// LRU 索引を TSV 形式（used\tfile\tkey）へ符号化する。
    /// </summary>
    public static string EncodeIndex(IReadOnlyList<BackgroundLruEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if (entries.Count == 0)
        {
            return string.Empty;
        }

        var lines = new string[entries.Count];
        for (var i = 0; i < entries.Count; i++)
        {
            var e = entries[i];
            lines[i] = string.Create(CultureInfo.InvariantCulture, $"{e.UsedEpochSeconds}\t{e.FileName}\t{e.Key}");
        }

        return string.Join('\n', lines) + "\n";
    }

    /// <summary>
    /// TSV 形式の LRU 索引を復号する。
    /// </summary>
    public static List<BackgroundLruEntry> DecodeIndex(string? text)
    {
        var entries = new List<BackgroundLruEntry>();
        if (string.IsNullOrEmpty(text))
        {
            return entries;
        }

        foreach (var rawLine in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var firstTab = rawLine.IndexOf('\t');
            if (firstTab <= 0)
            {
                continue;
            }

            var secondTab = rawLine.IndexOf('\t', firstTab + 1);
            if (secondTab <= firstTab + 1)
            {
                continue;
            }

            var usedText = rawLine[..firstTab];
            if (!long.TryParse(usedText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var used))
            {
                continue;
            }

            var file = rawLine[(firstTab + 1)..secondTab];
            var key = rawLine[(secondTab + 1)..];
            entries.Add(new BackgroundLruEntry(used, file, key));
        }

        return entries;
    }

    /// <summary>
    /// 項目を末尾（最新）へ移動・追加し、上限を超えた古い項目を追い出し一覧として返す。
    /// </summary>
    public static (List<BackgroundLruEntry> Entries, List<BackgroundLruEntry> Evicted) TouchIndex(
        IReadOnlyList<BackgroundLruEntry> entries,
        string fileName,
        string key,
        long nowEpochSeconds,
        int maxEntries = DefaultMaxEntries)
    {
        ArgumentNullException.ThrowIfNull(entries);

        var updated = new List<BackgroundLruEntry>(entries.Count + 1);
        foreach (var entry in entries)
        {
            if (!string.Equals(entry.FileName, fileName, StringComparison.Ordinal))
            {
                updated.Add(entry);
            }
        }

        updated.Add(new BackgroundLruEntry(nowEpochSeconds, fileName, key));

        var evicted = new List<BackgroundLruEntry>();
        while (updated.Count > maxEntries)
        {
            evicted.Add(updated[0]);
            updated.RemoveAt(0);
        }

        return (updated, evicted);
    }
}
