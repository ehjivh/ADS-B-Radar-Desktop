using System.Globalization;
using System.Text;
using AdsbRadar.Core.Geo;
using AdsbRadar.Core.Http;

namespace AdsbRadar.Core.Tiles;

/// <summary>
/// キャッシュ済みタイルの単一パス（extent 4096 単位の整数座標 [x0, y0, ...]）。
/// </summary>
public sealed record CachedTilePath(int[] Points, bool Closed);

/// <summary>
/// キャッシュ済みタイルの単一地物。島・穴を偶奇規則で塗り分けるため複数パスをまとめて保持する。
/// </summary>
public sealed record CachedTileFeature(
    string Layer,
    int VtCode,
    IReadOnlyList<CachedTilePath> Paths);

/// <summary>
/// 共有タイルキャッシュのメタ情報。
/// </summary>
public sealed record CachedTileMetadata(string? ETag, long FetchedAtEpochSeconds);

/// <summary>
/// デコード済み共有タイルキャッシュ（ADST1 形式）。
/// </summary>
public sealed record CachedTile(
    IReadOnlyList<CachedTileFeature> Features,
    CachedTileMetadata Metadata);

/// <summary>
/// キャッシュ容量追い出し計算用のファイル情報。
/// </summary>
public sealed record TileCacheEntryInfo(
    string Name,
    long Bytes,
    long FetchedAtEpochSeconds);

/// <summary>
/// 容量上限超過時の追い出し計画。
/// </summary>
public sealed record TileEvictionPlan(
    IReadOnlyList<string> FilesToDelete,
    long FreedBytes);

/// <summary>
/// キャッシュ破損検証レポート。
/// </summary>
public sealed record TileVerificationReport(
    int TotalFiles,
    int ValidFiles,
    IReadOnlyList<string> CorruptedFiles,
    long TotalBytes);

/// <summary>
/// タイル同期の進捗通知。
/// </summary>
public sealed record TileSyncProgress(
    int Completed,
    int Total,
    TileCoord CurrentTile,
    string Status);

/// <summary>
/// タイル同期の結果サマリー。
/// </summary>
public sealed record TileSyncResult(
    int TotalRequested,
    int UpdatedCount,
    int NotModifiedCount,
    int FailedCount,
    int EvictedCount,
    long BytesDownloaded,
    IReadOnlyList<string> Errors);

/// <summary>
/// 国土地理院・最適化ベクトルタイルの共有キャッシュ形式（ADST1）と抽出・容量管理ロジック。
/// Kindle 版 adsbradar_tilecache.lua の移植である。
/// </summary>
public static class TileCache
{
    public const string TileUrlTemplate = "https://cyberjapandata.gsi.go.jp/xyz/optimal_bvmap-v1/{0}/{1}/{2}.pbf";
    public const long CapBytes = 100L * 1024L * 1024L;
    public const string FileHeaderMagic = "ADST1";

    public static readonly IReadOnlySet<string> WantedLayers = new HashSet<string>(StringComparer.Ordinal)
    {
        "WA",
        "AdmBdry",
        "RdCL",
        "RailCL",
        "RvrCL",
    };

    /// <summary>
    /// キャッシュ出力を決定的に保つための固定レイヤー順。
    /// </summary>
    public static readonly IReadOnlyList<string> LayerOrder =
    [
        "WA",
        "AdmBdry",
        "RvrCL",
        "RailCL",
        "RdCL",
    ];

    private static readonly HashSet<string> KeptRoadCategories = new(StringComparer.Ordinal)
    {
        "国道",
        "高速自動車国道等",
        "都道府県道",
    };

    /// <summary>
    /// 国土地理院・最適化ベクトルタイルの取得 URL を構築する。
    /// </summary>
    public static string BuildTileUrl(TileCoord tile) =>
        string.Create(CultureInfo.InvariantCulture, $"https://cyberjapandata.gsi.go.jp/xyz/optimal_bvmap-v1/{tile.Z}/{tile.X}/{tile.Y}.pbf");

    /// <summary>
    /// 保持規則に基づき地物を採否判定する。
    /// WA は海域（5100〜5199）と湖沼（5231/5233/5242）、RdCL は国道・高速・都道府県道のみ保持する。
    /// </summary>
    public static bool KeepFeature(string layerName, MvtFeature feature)
    {
        ArgumentNullException.ThrowIfNull(feature);

        if (string.Equals(layerName, "WA", StringComparison.Ordinal))
        {
            var code = feature.VtCode ?? 0;
            return (code >= 5100 && code < 5200)
                || code == 5231
                || code == 5233
                || code == 5242;
        }

        if (string.Equals(layerName, "RdCL", StringComparison.Ordinal))
        {
            return feature.RoadCategory is not null && KeptRoadCategories.Contains(feature.RoadCategory);
        }

        return WantedLayers.Contains(layerName);
    }

    /// <summary>
    /// デコード済み MVT レイヤー群から保持対象の地物を抽出し、Douglas-Peucker 等で簡略化する。
    /// </summary>
    public static List<CachedTileFeature> Extract(
        IReadOnlyDictionary<string, MvtLayer> layers,
        double tolerance,
        Func<IReadOnlyList<double>, double, double[]>? simplify = null)
    {
        ArgumentNullException.ThrowIfNull(layers);
        var simplifyFn = simplify ?? RadarProjection.Simplify;

        var result = new List<CachedTileFeature>();
        foreach (var layerName in LayerOrder)
        {
            if (!layers.TryGetValue(layerName, out var layer))
            {
                continue;
            }

            foreach (var feature in layer.Features)
            {
                if (feature.Paths.Count == 0 || !KeepFeature(layerName, feature))
                {
                    continue;
                }

                var cachedPaths = new List<CachedTilePath>(feature.Paths.Count);
                foreach (var path in feature.Paths)
                {
                    if (path.Points.Length < 4)
                    {
                        continue;
                    }

                    var simplified = simplifyFn(path.Points, tolerance);
                    if (simplified.Length < 4)
                    {
                        continue;
                    }

                    var intPoints = new int[simplified.Length];
                    for (var i = 0; i < simplified.Length; i++)
                    {
                        intPoints[i] = (int)Math.Floor(simplified[i] + 0.5);
                    }

                    cachedPaths.Add(new CachedTilePath(intPoints, path.Closed));
                }

                if (cachedPaths.Count > 0)
                {
                    result.Add(new CachedTileFeature(layerName, feature.VtCode ?? 0, cachedPaths));
                }
            }
        }

        return result;
    }

    /// <summary>
    /// UTF-8 バイト列に対する Adler-32 風チェックサム。Kindle 版と互換。
    /// </summary>
    public static uint ComputeChecksum(string payload)
    {
        var bytes = Encoding.UTF8.GetBytes(payload);
        uint a = 1;
        uint b = 0;
        const uint mod = 65521;
        for (var i = 0; i < bytes.Length; i++)
        {
            a = (a + bytes[i]) % mod;
            b = (b + a) % mod;
        }

        return (b * 65536U) + a;
    }

    /// <summary>
    /// 抽出済み地物を ADST1 形式のテキストへ符号化する。
    /// </summary>
    public static string Encode(
        IReadOnlyList<CachedTileFeature> features,
        string? etag,
        long fetchedAtEpochSeconds)
    {
        ArgumentNullException.ThrowIfNull(features);

        var payloadBuilder = new StringBuilder();
        foreach (var feature in features)
        {
            payloadBuilder.Append("L ")
                .Append(feature.Layer)
                .Append(' ')
                .Append(feature.VtCode.ToString(CultureInfo.InvariantCulture))
                .Append(' ')
                .Append(feature.Paths.Count.ToString(CultureInfo.InvariantCulture))
                .Append('\n');

            foreach (var path in feature.Paths)
            {
                var pointCount = path.Points.Length / 2;
                payloadBuilder.Append("P ")
                    .Append(path.Closed ? '1' : '0')
                    .Append(' ')
                    .Append(pointCount.ToString(CultureInfo.InvariantCulture));

                for (var i = 0; i < pointCount * 2; i++)
                {
                    payloadBuilder.Append(' ')
                        .Append(path.Points[i].ToString(CultureInfo.InvariantCulture));
                }

                payloadBuilder.Append('\n');
            }
        }

        var payload = payloadBuilder.ToString();
        var sum = ComputeChecksum(payload);
        var sanitizedEtag = string.IsNullOrEmpty(etag)
            ? "-"
            : etag.Replace("\r", string.Empty).Replace("\n", string.Empty);

        var header = new StringBuilder();
        header.Append(FileHeaderMagic).Append('\n');
        header.Append("etag: ").Append(sanitizedEtag).Append('\n');
        header.Append("fetched: ").Append(fetchedAtEpochSeconds.ToString(CultureInfo.InvariantCulture)).Append('\n');
        header.Append("checksum: ").Append(sum.ToString(CultureInfo.InvariantCulture)).Append('\n');
        header.Append('\n');
        header.Append(payload);
        return header.ToString();
    }

    /// <summary>
    /// ADST1 形式のテキストを厳密検証しながら復号する。
    /// 破損・チェックサム不一致・点数／パス数不一致は false を返す。
    /// </summary>
    public static bool TryDecode(string? text, out CachedTile? tile, out string? error)
    {
        tile = null;
        if (text is null)
        {
            error = "キャッシュテキストが null である";
            return false;
        }

        var sepIndex = text.IndexOf("\n\n", StringComparison.Ordinal);
        if (sepIndex < 0)
        {
            error = "ヘッダー終端が見つからない";
            return false;
        }

        var header = text[..sepIndex];
        var payload = text[(sepIndex + 2)..];
        var headerLines = header.Split('\n');
        if (headerLines.Length < 4 || !string.Equals(headerLines[0], FileHeaderMagic, StringComparison.Ordinal))
        {
            error = "ヘッダー形式が不正である";
            return false;
        }

        string? etag = null;
        long fetched = 0;
        uint? expectedSum = null;

        for (var i = 1; i < headerLines.Length; i++)
        {
            var line = headerLines[i];
            if (line.StartsWith("etag: ", StringComparison.Ordinal))
            {
                var raw = line[6..];
                etag = string.Equals(raw, "-", StringComparison.Ordinal) || raw.Length == 0 ? null : raw;
            }
            else if (line.StartsWith("fetched: ", StringComparison.Ordinal))
            {
                if (!long.TryParse(line[9..], NumberStyles.Integer, CultureInfo.InvariantCulture, out fetched) || fetched < 0)
                {
                    error = "fetched 値が不正である";
                    return false;
                }
            }
            else if (line.StartsWith("checksum: ", StringComparison.Ordinal))
            {
                if (!uint.TryParse(line[10..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedSum))
                {
                    error = "checksum 値が不正である";
                    return false;
                }

                expectedSum = parsedSum;
            }
        }

        if (!expectedSum.HasValue || ComputeChecksum(payload) != expectedSum.Value)
        {
            error = "チェックサムが一致しない";
            return false;
        }

        var features = new List<CachedTileFeature>();
        string? currentLayer = null;
        int currentVtCode = 0;
        int expectedPaths = 0;
        List<CachedTilePath>? currentPaths = null;

        void FlushCurrent(out bool ok, out string? flushError)
        {
            if (currentLayer is not null && currentPaths is not null)
            {
                if (currentPaths.Count != expectedPaths)
                {
                    ok = false;
                    flushError = "パス数が一致しない";
                    return;
                }

                features.Add(new CachedTileFeature(currentLayer, currentVtCode, currentPaths));
                currentLayer = null;
                currentPaths = null;
            }

            ok = true;
            flushError = null;
        }

        if (payload.Length > 0)
        {
            var lines = payload.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            foreach (var line in lines)
            {
                if (line.StartsWith("L ", StringComparison.Ordinal))
                {
                    FlushCurrent(out var ok, out var flushError);
                    if (!ok)
                    {
                        error = flushError;
                        return false;
                    }

                    var parts = line.Split(' ');
                    if (parts.Length != 4 ||
                        string.IsNullOrWhiteSpace(parts[1]) ||
                        !int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var vtCode) ||
                        !int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var nPaths) ||
                        nPaths < 0)
                    {
                        error = "レイヤー行が不正である";
                        return false;
                    }

                    currentLayer = parts[1];
                    currentVtCode = vtCode;
                    expectedPaths = nPaths;
                    currentPaths = new List<CachedTilePath>(nPaths);
                }
                else if (line.StartsWith("P ", StringComparison.Ordinal))
                {
                    if (currentPaths is null)
                    {
                        error = "レイヤー行の前にパス行が現れた";
                        return false;
                    }

                    var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length < 3 ||
                        (parts[1] != "0" && parts[1] != "1") ||
                        !int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var nPoints) ||
                        nPoints < 0)
                    {
                        error = "パス行が不正である";
                        return false;
                    }

                    var expectedCoords = nPoints * 2;
                    if (parts.Length - 3 != expectedCoords)
                    {
                        error = "頂点数が一致しない";
                        return false;
                    }

                    var coords = new int[expectedCoords];
                    for (var i = 0; i < expectedCoords; i++)
                    {
                        if (!int.TryParse(parts[3 + i], NumberStyles.Integer, CultureInfo.InvariantCulture, out coords[i]))
                        {
                            error = "座標値が整数ではない";
                            return false;
                        }
                    }

                    currentPaths.Add(new CachedTilePath(coords, parts[1] == "1"));
                }
                else
                {
                    error = "不正なペイロード行である";
                    return false;
                }
            }

            FlushCurrent(out var finalOk, out var finalError);
            if (!finalOk)
            {
                error = finalError;
                return false;
            }
        }

        tile = new CachedTile(features, new CachedTileMetadata(etag, fetched));
        error = null;
        return true;
    }

    /// <summary>
    /// 平坦なキャッシュファイル名（z_x_y.adst）を返す。
    /// </summary>
    public static string GetTileFileName(TileCoord tile) =>
        string.Create(CultureInfo.InvariantCulture, $"{tile.Z}_{tile.X}_{tile.Y}.adst");

    public static string GetTilePath(string tilesDir, TileCoord tile) =>
        Path.Combine(tilesDir, GetTileFileName(tile));

    /// <summary>
    /// 未取得タイルの概算ダウンロード容量（バイト）。ズーム別平均値は Kindle 版 Phase 0 実測基準。
    /// </summary>
    public static (long EstimatedBytes, int UncachedCount) EstimateDownloadBytes(
        IEnumerable<TileCoord> tiles,
        Func<TileCoord, bool> isCached)
    {
        ArgumentNullException.ThrowIfNull(tiles);
        ArgumentNullException.ThrowIfNull(isCached);

        long total = 0;
        var uncached = 0;
        foreach (var tile in tiles)
        {
            if (!isCached(tile))
            {
                uncached++;
                total += EstimateBytesForZoom(tile.Z);
            }
        }

        return (total, uncached);
    }

    private static long EstimateBytesForZoom(int zoom) => zoom switch
    {
        8 => 29L * 1024L,
        9 => 41L * 1024L,
        10 => 51L * 1024L,
        11 => 57L * 1024L,
        _ => 50L * 1024L,
    };

    /// <summary>
    /// 容量上限を超過した場合に、保護対象外を古い順（FetchedAtEpochSeconds 昇順）に追い出す計画を立てる。
    /// </summary>
    public static TileEvictionPlan PlanEviction(
        IReadOnlyList<TileCacheEntryInfo> entries,
        long capBytes,
        IReadOnlySet<string>? protectedFileNames = null)
    {
        ArgumentNullException.ThrowIfNull(entries);

        long total = 0;
        foreach (var entry in entries)
        {
            total += Math.Max(0, entry.Bytes);
        }

        if (total <= capBytes)
        {
            return new TileEvictionPlan([], 0);
        }

        var candidates = new List<TileCacheEntryInfo>();
        foreach (var entry in entries)
        {
            if (protectedFileNames is null || !protectedFileNames.Contains(entry.Name))
            {
                candidates.Add(entry);
            }
        }

        candidates.Sort((a, b) =>
        {
            var cmp = a.FetchedAtEpochSeconds.CompareTo(b.FetchedAtEpochSeconds);
            return cmp != 0 ? cmp : string.CompareOrdinal(a.Name, b.Name);
        });

        var toDelete = new List<string>();
        long freed = 0;
        foreach (var candidate in candidates)
        {
            if (total - freed <= capBytes)
            {
                break;
            }

            toDelete.Add(candidate.Name);
            freed += Math.Max(0, candidate.Bytes);
        }

        return new TileEvictionPlan(toDelete, freed);
    }
}

/// <summary>
/// ディレクトリ上の共有タイルキャッシュ（.adst）の読み書き・破損検証・ETag 差分同期を扱う。
/// </summary>
public sealed class TileCacheStore
{
    public string DirectoryPath { get; }
    public long CapBytes { get; }

    public TileCacheStore(string directoryPath, long capBytes = TileCache.CapBytes)
    {
        if (string.IsNullOrWhiteSpace(directoryPath))
        {
            throw new ArgumentException("キャッシュディレクトリが空である。", nameof(directoryPath));
        }

        DirectoryPath = directoryPath;
        CapBytes = capBytes;
    }

    public bool Exists(TileCoord tile) =>
        File.Exists(TileCache.GetTilePath(DirectoryPath, tile));

    public bool TryLoad(TileCoord tile, out CachedTile? cached, out string? error)
    {
        cached = null;
        var path = TileCache.GetTilePath(DirectoryPath, tile);
        if (!File.Exists(path))
        {
            error = "キャッシュファイルが存在しない";
            return false;
        }

        try
        {
            var text = File.ReadAllText(path, Encoding.UTF8);
            return TileCache.TryDecode(text, out cached, out error);
        }
        catch (IOException ex)
        {
            error = $"読み込みに失敗した: {ex.Message}";
            return false;
        }
    }

    /// <summary>
    /// 同一ディレクトリの一時ファイル経由で原子的にキャッシュを保存する。
    /// </summary>
    public void SaveAtomic(TileCoord tile, IReadOnlyList<CachedTileFeature> features, string? etag, long fetchedAtEpochSeconds)
    {
        Directory.CreateDirectory(DirectoryPath);
        var path = TileCache.GetTilePath(DirectoryPath, tile);
        var encoded = TileCache.Encode(features, etag, fetchedAtEpochSeconds);
        WriteFileAtomic(path, encoded);
    }

    public bool Delete(TileCoord tile)
    {
        var path = TileCache.GetTilePath(DirectoryPath, tile);
        if (!File.Exists(path))
        {
            return false;
        }

        File.Delete(path);
        return true;
    }

    public int ClearAll()
    {
        if (!Directory.Exists(DirectoryPath))
        {
            return 0;
        }

        var count = 0;
        foreach (var file in Directory.EnumerateFiles(DirectoryPath, "*.adst"))
        {
            File.Delete(file);
            count++;
        }

        return count;
    }

    /// <summary>
    /// キャッシュディレクトリ内の全 .adst を検証し、必要に応じて破損ファイルを削除する。
    /// </summary>
    public TileVerificationReport VerifyAndRepair(bool deleteCorrupted = false)
    {
        if (!Directory.Exists(DirectoryPath))
        {
            return new TileVerificationReport(0, 0, [], 0);
        }

        var totalFiles = 0;
        var validFiles = 0;
        long totalBytes = 0;
        var corrupted = new List<string>();

        foreach (var path in Directory.EnumerateFiles(DirectoryPath, "*.adst").OrderBy(p => p, StringComparer.Ordinal))
        {
            totalFiles++;
            var info = new FileInfo(path);
            totalBytes += info.Length;
            var fileName = Path.GetFileName(path);

            try
            {
                var text = File.ReadAllText(path, Encoding.UTF8);
                if (TileCache.TryDecode(text, out _, out _))
                {
                    validFiles++;
                }
                else
                {
                    corrupted.Add(fileName);
                    if (deleteCorrupted)
                    {
                        File.Delete(path);
                    }
                }
            }
            catch (IOException)
            {
                corrupted.Add(fileName);
                if (deleteCorrupted)
                {
                    File.Delete(path);
                }
            }
        }

        return new TileVerificationReport(totalFiles, validFiles, corrupted, totalBytes);
    }

    /// <summary>
    /// 上限容量を超過していれば、保護対象外を古い順に削除する。
    /// </summary>
    public TileEvictionPlan EnforceCap(IReadOnlySet<string>? protectedFileNames = null)
    {
        if (!Directory.Exists(DirectoryPath))
        {
            return new TileEvictionPlan([], 0);
        }

        var entries = new List<TileCacheEntryInfo>();
        foreach (var path in Directory.EnumerateFiles(DirectoryPath, "*.adst"))
        {
            var info = new FileInfo(path);
            long fetched = 0;
            try
            {
                var text = File.ReadAllText(path, Encoding.UTF8);
                if (TileCache.TryDecode(text, out var tile, out _) && tile is not null)
                {
                    fetched = tile.Metadata.FetchedAtEpochSeconds;
                }
                else
                {
                    fetched = 0;
                }
            }
            catch (IOException)
            {
                fetched = 0;
            }

            entries.Add(new TileCacheEntryInfo(info.Name, info.Length, fetched));
        }

        var plan = TileCache.PlanEviction(entries, CapBytes, protectedFileNames);
        foreach (var name in plan.FilesToDelete)
        {
            var fullPath = Path.Combine(DirectoryPath, name);
            if (File.Exists(fullPath))
            {
                File.Delete(fullPath);
            }
        }

        return plan;
    }

    /// <summary>
    /// 指定タイル群を ETag 差分確認付きで同期し、最後に容量上限を適用する。
    /// 既存キャッシュがある場合は If-None-Match を送信し、304 応答では fetched 時刻のみ更新する。
    /// </summary>
    public async Task<TileSyncResult> SyncTilesAsync(
        IHttpTransport transport,
        IReadOnlyList<TileCoord> tiles,
        IProgress<TileSyncProgress>? progress = null,
        Func<long>? nowEpochSeconds = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(tiles);

        Directory.CreateDirectory(DirectoryPath);
        var clock = nowEpochSeconds ?? (() => DateTimeOffset.UtcNow.ToUnixTimeSeconds());

        var updated = 0;
        var notModified = 0;
        var failed = 0;
        long bytesDownloaded = 0;
        var errors = new List<string>();
        var protectedNames = new HashSet<string>(StringComparer.Ordinal);

        for (var i = 0; i < tiles.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var tile = tiles[i];
            var fileName = TileCache.GetTileFileName(tile);
            protectedNames.Add(fileName);

            CachedTile? existing = null;
            if (TryLoad(tile, out var loaded, out _))
            {
                existing = loaded;
            }

            Dictionary<string, string>? headers = null;
            if (!string.IsNullOrEmpty(existing?.Metadata.ETag))
            {
                headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["If-None-Match"] = existing.Metadata.ETag,
                };
            }

            var url = TileCache.BuildTileUrl(tile);
            var request = new HttpTransportRequest(url, headers, TimeSpan.FromSeconds(30));

            string status;
            try
            {
                var response = await transport.GetAsync(request, cancellationToken).ConfigureAwait(false);
                var now = clock();

                if (response.StatusCode == 304 && existing is not null)
                {
                    var newEtag = response.GetHeader("ETag") ?? existing.Metadata.ETag;
                    SaveAtomic(tile, existing.Features, newEtag, now);
                    notModified++;
                    status = "not_modified";
                }
                else if (response.IsSuccess)
                {
                    bytesDownloaded += response.Body.Length;
                    var decoded = MvtDecoder.Decode(response.Body, TileCache.WantedLayers);
                    var tolerance = RadarProjection.ToleranceForZoom(tile.Z);
                    var extracted = TileCache.Extract(decoded.Layers, tolerance);
                    var etag = response.GetHeader("ETag");
                    SaveAtomic(tile, extracted, etag, now);
                    updated++;
                    status = "updated";
                }
                else
                {
                    failed++;
                    errors.Add($"{tile.Key}: HTTP {response.StatusCode}");
                    status = "failed";
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                failed++;
                errors.Add($"{tile.Key}: {ex.Message}");
                status = "failed";
            }

            progress?.Report(new TileSyncProgress(i + 1, tiles.Count, tile, status));
        }

        var eviction = EnforceCap(protectedNames);

        return new TileSyncResult(
            tiles.Count,
            updated,
            notModified,
            failed,
            eviction.FilesToDelete.Count,
            bytesDownloaded,
            errors);
    }

    private static void WriteFileAtomic(string destinationPath, string content)
    {
        var dir = Path.GetDirectoryName(destinationPath) ?? ".";
        var tempPath = Path.Combine(dir, $".{Path.GetFileName(destinationPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(tempPath, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Move(tempPath, destinationPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch (IOException)
                {
                    // 一時ファイル削除失敗は無視する
                }
            }
        }
    }
}
