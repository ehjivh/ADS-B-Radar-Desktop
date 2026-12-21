using System.Text;
using System.Text.Json;
using AdsbRadar.Core.Adsb;
using AdsbRadar.Core.AirLabs;
using AdsbRadar.Core.Airports;
using AdsbRadar.Core.Geo;
using AdsbRadar.Core.History;
using AdsbRadar.Core.Http;
using AdsbRadar.Core.Profiles;
using AdsbRadar.Core.Routes;
using AdsbRadar.Core.Settings;
using AdsbRadar.Core.Theme;
using AdsbRadar.Core.Tiles;
using AdsbRadar.Core.Updates;

namespace AdsbRadar.Core.Tests;

internal static class Program
{
    public static async Task<int> Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        var t = new TestRunner();

        // ------------------------------------------------------------------
        // 1. 投影・タイル列挙・簡略化
        // ------------------------------------------------------------------
        t.Run("投影: 原点・北・赤道東・逆変換・大円距離方位", () =>
        {
            var origin = RadarProjection.ForwardKm(34.144528, 135.406139, 34.144528, 135.406139);
            TestRunner.AssertEqual(origin.X, 0.0, "origin X");
            TestRunner.AssertEqual(origin.Y, 0.0, "origin Y");

            var north = RadarProjection.ForwardKm(34, 135, 35, 135);
            TestRunner.AssertNear(north.X, 0.0, 0.01, "north X");
            TestRunner.AssertNear(north.Y, 111.19, 0.5, "north Y");

            var east = RadarProjection.ForwardKm(0, 135, 0, 136);
            TestRunner.AssertNear(east.X, 111.19, 0.5, "east equator X");
            TestRunner.AssertNear(east.Y, 0.0, 0.01, "east equator Y");

            var kixKm = RadarProjection.ForwardKm(34.144528, 135.406139, 34.427299, 135.244003);
            var (dist, bearing) = RadarProjection.DistanceAndBearing(34.144528, 135.406139, 34.427299, 135.244003);
            TestRunner.AssertNear(Math.Sqrt(kixKm.X * kixKm.X + kixKm.Y * kixKm.Y), dist, 0.01, "radius == distance");
            TestRunner.AssertNear(dist, 34.0, 2.0, "Misato-KIX ~34km");
            TestRunner.Assert(bearing > 300.0 && bearing < 350.0, $"bearing NW: {bearing}");

            var back = RadarProjection.InverseKm(34.144528, 135.406139, kixKm.X, kixKm.Y);
            TestRunner.AssertNear(back.Latitude, 34.427299, 1e-6, "inverse lat");
            TestRunner.AssertNear(back.Longitude, 135.244003, 1e-6, "inverse lon");

            var (_, bNorth) = RadarProjection.DistanceAndBearing(34, 135, 35, 135);
            var (_, bEast) = RadarProjection.DistanceAndBearing(0, 135, 0, 136);
            TestRunner.AssertNear(bNorth, 0.0, 0.01, "bearing north");
            TestRunner.AssertNear(bEast, 90.0, 0.01, "bearing east");

            var screen = RadarProjection.KmToScreen(new PointD(10, 20), 50, 500, 500, 400);
            TestRunner.AssertNear(screen.X, 580, 1e-6, "screen X");
            TestRunner.AssertNear(screen.Y, 340, 1e-6, "screen Y");
        });

        t.Run("投影: ズーム対応・タイル列挙（52枚和集合）・往復", () =>
        {
            var (fx, fy) = RadarProjection.LonLatToTileFraction(34.144528, 135.406139, 10);
            var ll = RadarProjection.TileFractionToLonLat(fx, fy, 10);
            TestRunner.AssertNear(ll.Latitude, 34.144528, 1e-6, "tile roundtrip lat");
            TestRunner.AssertNear(ll.Longitude, 135.406139, 1e-6, "tile roundtrip lon");

            TestRunner.AssertEqual(RadarProjection.ZoomForRange(10), 11, "zoom 10km");
            TestRunner.AssertEqual(RadarProjection.ZoomForRange(30), 10, "zoom 30km");
            TestRunner.AssertEqual(RadarProjection.ZoomForRange(50), 10, "zoom 50km");
            TestRunner.AssertEqual(RadarProjection.ZoomForRange(100), 9, "zoom 100km");
            TestRunner.AssertEqual(RadarProjection.ZoomForRange(200), 8, "zoom 200km");
            TestRunner.Assert(!RadarProjection.ZoomForRange(42).HasValue, "zoom invalid");

            var expectedCounts = new Dictionary<int, int>
            {
                [10] = 4, [30] = 9, [50] = 16, [100] = 16, [200] = 16,
            };
            foreach (var (range, count) in expectedCounts)
            {
                var tiles = RadarProjection.TilesForRange(34.144528, 135.406139, range);
                TestRunner.AssertEqual(tiles.Count, count, $"tiles count {range}km");
            }

            var all = RadarProjection.TilesForRanges(34.144528, 135.406139, RadarProjection.RangesKm);
            TestRunner.AssertEqual(all.Count, 52, "tiles union 52");

            var (cfx, cfy) = RadarProjection.LonLatToTileFraction(34.144528, 135.406139, 11);
            var tiles10 = RadarProjection.TilesForRange(34.144528, 135.406139, 10);
            TestRunner.Assert(tiles10.Any(tile => tile.X == (int)Math.Floor(cfx) && tile.Y == (int)Math.Floor(cfy)), "center tile included");
        });

        t.Run("簡略化: Douglas-Peucker 共線・スパイク・2点", () =>
        {
            double[] collinear = [0, 0, 10, 0, 20, 0, 30, 0];
            TestRunner.AssertEqual(RadarProjection.Simplify(collinear, 1).Length, 4, "collinear");

            double[] spike = [0, 0, 10, 50, 20, 0];
            TestRunner.AssertEqual(RadarProjection.Simplify(spike, 1).Length, 6, "keep spike");
            TestRunner.AssertEqual(RadarProjection.Simplify(spike, 100).Length, 4, "drop spike");

            double[] two = [0, 0, 5, 5];
            TestRunner.AssertEqual(RadarProjection.Simplify(two, 1).Length, 4, "two points");
        });

        // ------------------------------------------------------------------
        // 2. プロファイル
        // ------------------------------------------------------------------
        t.Run("プロファイル: 組み込み8件と検証", () =>
        {
            TestRunner.AssertEqual(ProfileCatalog.Builtins.Count, 8, "builtins count");
            var byId = ProfileCatalog.Builtins.ToDictionary(p => p.Id, StringComparer.Ordinal);
            TestRunner.Assert(byId["builtin_rjbb"].Name.Contains("（KIX）", StringComparison.Ordinal), "KIX name");
            TestRunner.Assert(!byId["builtin_rjbb"].Name.Contains("RJBB", StringComparison.Ordinal), "no RJBB in label");
            TestRunner.Assert(byId["builtin_rjoo"].Name.Contains("（ITM）", StringComparison.Ordinal), "ITM name");
            TestRunner.Assert(byId["builtin_rjtt"].Name.Contains("（HND）", StringComparison.Ordinal), "HND name");
            TestRunner.Assert(byId["builtin_rjaa"].Name.Contains("（NRT）", StringComparison.Ordinal), "NRT name");
            TestRunner.Assert(byId["builtin_rjff"].Name.Contains("（FUK）", StringComparison.Ordinal), "FUK name");
            TestRunner.Assert(byId["builtin_roah"].Name.Contains("（OKA）", StringComparison.Ordinal), "OKA name");
            TestRunner.AssertEqual(byId["builtin_roah"].Lat, 26.192437, "OKA lat");
            TestRunner.AssertEqual(byId["builtin_roah"].Lon, 127.639804, "OKA lon");

            TestRunner.Assert(ProfileCatalog.TryValidate(" テスト ", "34.5", "135.5", "50", out var valid, out _), "validate ok");
            TestRunner.AssertEqual(valid!.Name, "テスト", "trimmed name");
            TestRunner.AssertEqual(valid.DefaultRangeKm, 50, "range");
            TestRunner.Assert(!ProfileCatalog.TryValidate("  ", 34, 135, 50, out _, out _), "empty name");
            TestRunner.Assert(!ProfileCatalog.TryValidate("x", 91, 135, 50, out _, out _), "lat range");
            TestRunner.Assert(!ProfileCatalog.TryValidate("x", 34, 181, 50, out _, out _), "lon range");
            TestRunner.Assert(!ProfileCatalog.TryValidate("x", "abc", "135", "50", out _, out _), "non numeric");
            TestRunner.Assert(!ProfileCatalog.TryValidate("x", 34, 135, 42, out _, out _), "invalid range");
            TestRunner.Assert(ProfileCatalog.TryValidate("x", -33.9, -70.6, 30, out _, out _), "negative coords");
        });

        t.Run("プロファイル: CRUD と Kindle profiles.json 互換往復・破損拒否", () =>
        {
            var state = ProfileCatalog.CreateEmptyState();
            TestRunner.Assert(ProfileCatalog.TryAddUserProfile(state, "自宅周辺", 34.123456, 135.654321, 10, "メモ", 1000, out var added, out _), "add");
            TestRunner.Assert(ProfileCatalog.TrySetDefaultRange(state, "builtin_rjbb", 30, out _), "override builtin range");
            TestRunner.Assert(ProfileCatalog.TryDuplicate(state, "builtin_rjbb", null, 1000, out var dup, out _), "duplicate");
            TestRunner.Assert(dup!.Id != added!.Id, "unique duplicate id");
            TestRunner.Assert(ProfileCatalog.TryUpdateUserProfile(state, added.Id, "自宅周辺改", 34.2, 135.6, 30, null, out var upd, out _), "update");
            TestRunner.AssertEqual(upd!.Name, "自宅周辺改", "updated name");
            TestRunner.Assert(!ProfileCatalog.TryDeleteUserProfile(state, "builtin_rjbb", out _), "cannot delete builtin");
            TestRunner.Assert(ProfileCatalog.TryDeleteUserProfile(state, dup.Id, out _), "delete user");

            state.CurrentId = added.Id;
            var encoded = ProfileCatalog.EncodeState(state);
            TestRunner.Assert(ProfileCatalog.TryDecodeState(encoded, out var back, out var err), $"roundtrip: {err}");
            TestRunner.AssertEqual(back!.CurrentId, added.Id, "current id");
            TestRunner.AssertEqual(back.RangeOverrides["builtin_rjbb"], 30, "override");
            TestRunner.AssertEqual(back.UserProfiles.Count, 1, "user count");
            TestRunner.AssertEqual(ProfileCatalog.Find(back, "builtin_rjbb")!.DefaultRangeKm, 30, "override applied");

            TestRunner.Assert(!ProfileCatalog.TryDecodeState("{not json", out _, out _), "corrupt json rejected");
            TestRunner.Assert(!ProfileCatalog.TryDecodeState(
                """{"profiles":[{"id":"u","name":"x","lat":999,"lon":0,"default_range_km":50}]}""",
                out _, out _), "corrupt profile rejected");
            TestRunner.Assert(ProfileCatalog.TryDecodeState("{}", out _, out _), "empty json accepted");
        });

        // ------------------------------------------------------------------
        // 3. AppSettings とエクスポートバンドル
        // ------------------------------------------------------------------
        t.Run("設定: 既定値・正規化・レイヤー署名・バックアップ往復（認証情報非含有）", () =>
        {
            var settings = new AppSettings();
            TestRunner.AssertEqual(settings.Theme, ThemeMode.Auto, "default theme");
            TestRunner.AssertEqual(settings.PollIntervalSeconds, 20, "default poll interval");
            TestRunner.AssertEqual(settings.AirportIata, "KIX", "default airport");
            TestRunner.AssertEqual(settings.GetEffectiveLayers(50).ToSignature(), "WADLR", "50km layers");
            TestRunner.AssertEqual(settings.GetEffectiveLayers(100).ToSignature(), "WA---", "100km layers");

            settings.MaxLabels = 999;
            settings.PollIntervalSeconds = 17;
            settings.AirportIata = "hnd";
            settings.LayerRoad = MapLayerMode.Off;
            settings.Normalize();
            TestRunner.AssertEqual(settings.MaxLabels, 100, "clamped max labels");
            TestRunner.AssertEqual(settings.PollIntervalSeconds, 20, "fallback interval");
            TestRunner.AssertEqual(settings.AirportIata, "HND", "normalized airport");
            TestRunner.AssertEqual(settings.GetEffectiveLayers(30).ToSignature(), "WA-LR", "road off");

            var pState = ProfileCatalog.CreateEmptyState();
            var bundleJson = SettingsBackupBundle.Encode(settings, pState);
            TestRunner.Assert(!bundleJson.Contains("api_key", StringComparison.OrdinalIgnoreCase), "no api_key in backup");
            TestRunner.Assert(SettingsBackupBundle.TryDecode(bundleJson, out var backSettings, out var backProfiles, out _), "bundle decode");
            TestRunner.AssertEqual(backSettings!.AirportIata, "HND", "bundle airport");
            TestRunner.AssertEqual(backProfiles!.DefaultId, pState.DefaultId, "bundle profiles");
        });

        // ------------------------------------------------------------------
        // 4. MVT デコード・共有タイルキャッシュ・同期
        // ------------------------------------------------------------------
        t.Run("MVT/PBF: 非圧縮・gzip デコードとレイヤー抽出・簡略化", () =>
        {
            var raw = MvtFixtureBuilder.BuildSampleTile();
            var gz = MvtFixtureBuilder.BuildSampleTileGzip();

            var resRaw = MvtDecoder.Decode(raw, TileCache.WantedLayers);
            var resGz = MvtDecoder.Decode(gz, TileCache.WantedLayers);

            TestRunner.Assert(resRaw.PresentLayers.Contains("Anno"), "present includes skipped Anno");
            TestRunner.Assert(!resRaw.Layers.ContainsKey("Anno"), "Anno skipped");
            TestRunner.Assert(resRaw.Layers.ContainsKey("WA"), "WA present");
            TestRunner.Assert(resRaw.Layers.ContainsKey("RdCL"), "RdCL present");
            TestRunner.Assert(resRaw.Layers.ContainsKey("AdmBdry"), "AdmBdry present");
            TestRunner.AssertEqual(resGz.Layers.Count, resRaw.Layers.Count, "gzip matches raw");

            var extracted = TileCache.Extract(resRaw.Layers, RadarProjection.ToleranceForZoom(10));
            // 期待: WA(5101 海域2パス, 5231 湖沼1パス), AdmBdry(1), RdCL(国道1) = 計4地物
            TestRunner.AssertEqual(extracted.Count, 4, "extracted count (2 WA + 1 AdmBdry + 1 RdCL)");
            TestRunner.Assert(extracted.Where(f => f.Layer == "WA").All(f => f.VtCode != 5201), "WA 5201 river polygon dropped");
            TestRunner.AssertEqual(extracted.First(f => f.Layer == "WA" && f.VtCode == 5101).Paths.Count, 2, "WA island hole kept");
            TestRunner.AssertEqual(extracted.First(f => f.Layer == "RdCL").Paths[0].Points.Length, 4, "collinear road simplified");
        });

        t.Run("タイルキャッシュ: 保持規則・ADST1 往復・破損検知・概算・追い出し計画", () =>
        {
            TestRunner.Assert(TileCache.KeepFeature("WA", new MvtFeature(MvtGeometryType.Polygon, 5101, null, [])), "WA sea");
            TestRunner.Assert(TileCache.KeepFeature("WA", new MvtFeature(MvtGeometryType.Polygon, 5231, null, [])), "WA lake");
            TestRunner.Assert(!TileCache.KeepFeature("WA", new MvtFeature(MvtGeometryType.Polygon, 5201, null, [])), "drop WA river");
            TestRunner.Assert(TileCache.KeepFeature("RdCL", new MvtFeature(MvtGeometryType.LineString, 2701, "国道", [])), "national road");
            TestRunner.Assert(!TileCache.KeepFeature("RdCL", new MvtFeature(MvtGeometryType.LineString, 2701, "市区町村道等", [])), "drop municipal");
            TestRunner.Assert(!TileCache.KeepFeature("Anno", new MvtFeature(MvtGeometryType.Point, 1402, null, [])), "drop anno");

            List<CachedTileFeature> features =
            [
                new("WA", 5101,
                [
                    new CachedTilePath([0, 0, 100, 0, 100, 100], true),
                    new CachedTilePath([10, 10, 20, 10, 20, 20], true),
                ]),
                new("RdCL", 2701, [new CachedTilePath([-10, 20, 30, 40], false)]),
            ];
            var encoded = TileCache.Encode(features, "\"etag123\"", 1234567);
            TestRunner.Assert(TileCache.TryDecode(encoded, out var decoded, out var err), $"decode: {err}");
            TestRunner.AssertEqual(decoded!.Features.Count, 2, "feature count");
            TestRunner.AssertEqual(decoded.Features[0].Paths.Count, 2, "path count");
            TestRunner.AssertEqual(decoded.Features[1].Paths[0].Points[0], -10, "negative coord");
            TestRunner.AssertEqual(decoded.Metadata.ETag, "\"etag123\"", "etag");
            TestRunner.AssertEqual(decoded.Metadata.FetchedAtEpochSeconds, 1234567L, "fetched");

            var corrupted = encoded.Replace("100 100", "101 100", StringComparison.Ordinal);
            TestRunner.Assert(!TileCache.TryDecode(corrupted, out _, out _), "checksum detects corruption");

            var empty = TileCache.Encode([], null, 0);
            TestRunner.Assert(TileCache.TryDecode(empty, out var emptyTile, out _), "empty decode");
            TestRunner.AssertEqual(emptyTile!.Features.Count, 0, "empty features");
            TestRunner.Assert(emptyTile.Metadata.ETag is null, "null etag");

            TileCoord[] tiles = [new(10, 1, 1), new(10, 1, 2), new(8, 1, 1)];
            var (est, uncached) = TileCache.EstimateDownloadBytes(tiles, tc => tc.Z == 8);
            TestRunner.AssertEqual(uncached, 2, "uncached count");
            TestRunner.AssertEqual(est, 2L * 51 * 1024, "estimated bytes");

            TileCacheEntryInfo[] entries =
            [
                new("a.adst", 60, 100),
                new("b.adst", 60, 200),
                new("c.adst", 60, 300),
            ];
            var plan1 = TileCache.PlanEviction(entries, 100);
            TestRunner.AssertEqual(plan1.FilesToDelete.Count, 2, "evict count");
            TestRunner.AssertEqual(plan1.FilesToDelete[0], "a.adst", "oldest first");
            TestRunner.AssertEqual(plan1.FreedBytes, 120L, "freed bytes");

            var plan2 = TileCache.PlanEviction(entries, 100, new HashSet<string> { "a.adst" });
            TestRunner.AssertEqual(plan2.FilesToDelete[0], "b.adst", "protected kept");
            TestRunner.AssertEqual(TileCache.CapBytes, 100L * 1024L * 1024L, "cap 100MB");
        });

        await t.RunAsync("タイルキャッシュストア: ETag 差分同期（200/304）・破損検証・追い出し", async () =>
        {
            var tempDir = Path.Combine(Path.GetTempPath(), $"adsbradar_tile_test_{Guid.NewGuid():N}");
            try
            {
                var store = new TileCacheStore(tempDir, capBytes: 1024 * 1024);
                var tile = new TileCoord(10, 897, 407);
                var gzBytes = MvtFixtureBuilder.BuildSampleTileGzip();

                // 初回 200 応答
                var transport1 = new MockHttpTransport(_ => MockHttpTransport.BytesResponse(
                    gzBytes,
                    200,
                    new Dictionary<string, string> { ["ETag"] = "\"v1\"" }));

                var res1 = await store.SyncTilesAsync(transport1, [tile], nowEpochSeconds: () => 1000);
                TestRunner.AssertEqual(res1.UpdatedCount, 1, "first update");
                TestRunner.AssertEqual(res1.FailedCount, 0, "no failure");
                TestRunner.Assert(store.TryLoad(tile, out var loaded1, out _), "saved tile loads");
                TestRunner.AssertEqual(loaded1!.Metadata.ETag, "\"v1\"", "etag saved");

                // 2 回目 304 応答（If-None-Match 送信を確認）
                var transport2 = new MockHttpTransport(req =>
                {
                    TestRunner.Assert(req.Headers is not null && req.Headers["If-None-Match"] == "\"v1\"", "If-None-Match sent");
                    return MockHttpTransport.BytesResponse([], 304);
                });

                var res2 = await store.SyncTilesAsync(transport2, [tile], nowEpochSeconds: () => 2000);
                TestRunner.AssertEqual(res2.NotModifiedCount, 1, "304 counted");
                TestRunner.Assert(store.TryLoad(tile, out var loaded2, out _), "tile still loads");
                TestRunner.AssertEqual(loaded2!.Metadata.FetchedAtEpochSeconds, 2000L, "fetched updated");

                // 破損ファイル検出と修復
                var badPath = Path.Combine(tempDir, "9_1_1.adst");
                await File.WriteAllTextAsync(badPath, "CORRUPTED");
                var report = store.VerifyAndRepair(deleteCorrupted: true);
                TestRunner.AssertEqual(report.TotalFiles, 2, "total files");
                TestRunner.AssertEqual(report.ValidFiles, 1, "valid files");
                TestRunner.AssertEqual(report.CorruptedFiles.Count, 1, "corrupted files");
                TestRunner.Assert(!File.Exists(badPath), "corrupted deleted");
            }
            finally
            {
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, recursive: true);
                }
            }
        });

        // ------------------------------------------------------------------
        // 5. 背景中間表現とキャッシュキー／LRU
        // ------------------------------------------------------------------
        t.Run("背景モデル: 描画順・レイヤー切替・キー往復・LRU 索引", () =>
        {
            var profile = ProfileCatalog.Builtins[0];
            var tile = new TileCoord(10, 897, 407);
            var cached = new CachedTile(
                [
                    new CachedTileFeature("WA", 5101, [new CachedTilePath([0, 0, 100, 0, 100, 100], true)]),
                    new CachedTileFeature("RdCL", 2701, [new CachedTilePath([0, 0, 100, 100], false)]),
                    new CachedTileFeature("AdmBdry", 1211, [new CachedTilePath([0, 50, 100, 50], false)]),
                ],
                new CachedTileMetadata("\"e\"", 100));

            var dict = new Dictionary<TileCoord, CachedTile> { [tile] = cached };
            var allLayers = new EffectiveMapLayers(true, true, true, true, true);
            var scene = MapBackgroundModel.BuildRadarScene(profile, 50, allLayers, 800, dict);
            TestRunner.AssertEqual(scene.LoadedTileCount, 1, "loaded tile count");
            TestRunner.AssertEqual(scene.Features.Count, 4, "water fill + admin + road + coast");
            TestRunner.AssertEqual(scene.Features[0].Kind, MapRenderKind.WaterFill, "first WaterFill");
            TestRunner.AssertEqual(scene.Features[1].Kind, MapRenderKind.AdminBoundary, "second Admin");
            TestRunner.AssertEqual(scene.Features[2].Kind, MapRenderKind.RoadLine, "third Road");
            TestRunner.AssertEqual(scene.Features[3].Kind, MapRenderKind.Coastline, "last Coastline");

            var key = MapBackgroundModel.BuildKey(profile, 50, "WADLR", 760);
            TestRunner.Assert(MapBackgroundModel.TryParseKey(key, out var parsed), "key parse");
            TestRunner.AssertEqual(parsed!.ProfileId, profile.Id, "key profile id");
            TestRunner.AssertEqual(parsed.RangeKm, 50, "key range");
            TestRunner.AssertEqual(parsed.LayerSignature, "WADLR", "key sig");
            TestRunner.Assert(!MapBackgroundModel.TryParseKey("nonsense", out _), "bad key");

            var fname = MapBackgroundModel.ComputeFileName(key);
            TestRunner.Assert(fname.StartsWith("bg_", StringComparison.Ordinal) && fname.EndsWith(".adbg", StringComparison.Ordinal), "bg filename format");

            var entries = new List<BackgroundLruEntry>();
            for (var i = 1; i <= 12; i++)
            {
                (entries, _) = MapBackgroundModel.TouchIndex(entries, $"bg_{i}.adbg", $"k{i}", i, 10);
            }

            TestRunner.AssertEqual(entries.Count, 10, "lru cap");
            TestRunner.AssertEqual(entries[0].FileName, "bg_3.adbg", "oldest kept");
            (entries, _) = MapBackgroundModel.TouchIndex(entries, "bg_5.adbg", "k5", 100, 10);
            TestRunner.AssertEqual(entries[^1].FileName, "bg_5.adbg", "touched moved to end");
            var back = MapBackgroundModel.DecodeIndex(MapBackgroundModel.EncodeIndex(entries));
            TestRunner.AssertEqual(back.Count, entries.Count, "index roundtrip");
        });

        // ------------------------------------------------------------------
        // 6. adsb.fi クライアント・鮮度・プレースホルダ・ラベル配置
        // ------------------------------------------------------------------
        t.Run("adsb.fi: URL 丸め・半径・正規化・プレースホルダ・鮮度・位置桁", () =>
        {
            TestRunner.AssertEqual(AdsbFiClient.QueryRadiusNm(10), 8, "radius 10km");
            TestRunner.AssertEqual(AdsbFiClient.QueryRadiusNm(50), 29, "radius 50km");
            TestRunner.AssertEqual(AdsbFiClient.QueryRadiusNm(200), 110, "radius 200km");
            TestRunner.AssertEqual(
                AdsbFiClient.BuildUrl(34.144528, 135.406139, 50),
                "https://opendata.adsb.fi/api/v3/lat/34.145/lon/135.406/dist/29",
                "url rounded 3 decimals");

            TestRunner.Assert(AdsbFiClient.CleanCallsign("@@@@@@@@") is null, "placeholder only");
            TestRunner.AssertEqual(AdsbFiClient.CleanCallsign("@@@ABC123 "), "ABC123", "padded placeholder");
            TestRunner.Assert(AdsbFiClient.CleanCallsign("   ") is null, "spaces only");
            TestRunner.AssertEqual(AdsbFiClient.CleanCallsign(" ANA123 "), "ANA123", "normal callsign");

            TestRunner.AssertEqual(AdsbFiClient.FormatPositionText(34.12521, 134.55156), "34.125, 134.552", "pos 3dp");
            TestRunner.AssertEqual(AdsbFiClient.FormatPositionText(34.12521, 134.55156, true), "34.125210, 134.551560", "pos 6dp");
            TestRunner.AssertEqual(AdsbFiClient.FormatPositionText(null, 134.5), "不明", "pos null");

            TestRunner.AssertEqual(AdsbFiClient.EvaluateFreshness(10, 20), AircraftFreshness.Fresh, "fresh");
            TestRunner.AssertEqual(AdsbFiClient.EvaluateFreshness(40, 20), AircraftFreshness.Stale, "stale");
            TestRunner.AssertEqual(AdsbFiClient.EvaluateFreshness(61, 20), AircraftFreshness.Drop, "drop");
            TestRunner.AssertEqual(AdsbFiClient.EvaluateFreshness(null, 20), AircraftFreshness.Fresh, "null fresh");

            TestRunner.AssertEqual(AdsbFiClient.ComputeBackoffDelaySeconds(20, 0), 20, "backoff 0");
            TestRunner.AssertEqual(AdsbFiClient.ComputeBackoffDelaySeconds(20, 1), 40, "backoff 1");
            TestRunner.AssertEqual(AdsbFiClient.ComputeBackoffDelaySeconds(20, 10), 300, "backoff cap");
        });

        await t.RunAsync("adsb.fi: モック取得・絞り込み・3段ラベル・衝突回避（密集12機含む）", async () =>
        {
            const string json = """
                {
                  "ac": [
                    { "hex": "near", "flight": "JAL123 ", "r": "JA123J", "lat": 34.2, "lon": 135.4, "alt_baro": 35000, "gs": 450.4, "track": 90, "seen_pos": 1, "squawk": "1200" },
                    { "hex": "far", "flight": "FAR1", "lat": 36.0, "lon": 135.4, "alt_baro": 10000, "gs": 300, "seen_pos": 1 },
                    { "hex": "gnd", "flight": "@@@@@@@@", "r": "JA01G", "lat": 34.15, "lon": 135.41, "alt_baro": "ground", "seen_pos": 1 },
                    { "hex": "old", "flight": "OLD1", "lat": 34.2, "lon": 135.4, "alt_baro": 10000, "seen_pos": 500 },
                    { "hex": "nopos", "flight": "NOPOS" }
                  ]
                }
                """;
            var transport = new MockHttpTransport(_ => MockHttpTransport.JsonResponse(json));
            var withGround = await AdsbFiClient.FetchAsync(transport, 34.144528, 135.406139, 50, showGround: true, intervalSeconds: 20, nowEpochSeconds: () => 5000);
            TestRunner.AssertEqual(withGround.Aircraft.Count, 2, "count with ground");
            TestRunner.AssertEqual(withGround.RawCount, 5, "raw count");

            var ac = withGround.Aircraft.First(a => a.Hex == "near");
            var gnd = withGround.Aircraft.First(a => a.Hex == "gnd");
            TestRunner.AssertEqual(ac.Squawk, "1200", "squawk");
            TestRunner.AssertEqual(AdsbFiClient.FormatLabelText(ac, MeasurementUnits.FeetKnots), "JAL123 FL350 450kt", "label FL");
            TestRunner.AssertEqual(AdsbFiClient.FormatLabelText(ac, MeasurementUnits.Metric), "JAL123 10668m 834km/h", "label metric");
            TestRunner.AssertEqual(AdsbFiClient.FormatLabelText(gnd, MeasurementUnits.FeetKnots), "JA01G GND", "label ground fallback reg");

            var noGround = AdsbFiClient.ParseAndFilter(json, 34.144528, 135.406139, 50, showGround: false, intervalSeconds: 20);
            TestRunner.AssertEqual(noGround.Aircraft.Count, 1, "count without ground");

            // ラベル優先順位と衝突回避
            List<RadarAircraftItem> items =
            [
                new(new AircraftRecord("a", "A", null, null, 0, 0, false, 30000, null, null, null, null, null, null, 40), 100, 100),
                new(new AircraftRecord("b", "B", null, null, 0, 0, false, 30000, null, null, null, null, null, null, 5), 400, 100),
                new(new AircraftRecord("c", "C", null, null, 0, 0, false, 10000, null, null, null, null, null, null, 5), 700, 100),
                new(new AircraftRecord("d", "D", null, null, 0, 0, false, 10000, 250, null, null, null, null, null, 6), 405, 100),
            ];
            (double, double) Measure(IReadOnlyList<string> lines) => (lines.Count * 20, 20);

            var top2 = AdsbFiClient.PlaceLabels(items, 2, null, MeasurementUnits.FeetKnots, Measure);
            TestRunner.Assert(top2.Any(l => l.ItemIndex == 2) && top2.Any(l => l.ItemIndex == 1), "priority c then b");

            var selFirst = AdsbFiClient.PlaceLabels(items, 2, "a", MeasurementUnits.FeetKnots, Measure);
            TestRunner.Assert(selFirst.Any(l => l.ItemIndex == 0) && selFirst.Any(l => l.ItemIndex == 2), "selected first");

            var allPlaced = AdsbFiClient.PlaceLabels(items, 20, null, MeasurementUnits.FeetKnots, Measure);
            var pb = allPlaced.First(l => l.ItemIndex == 1);
            var pd = allPlaced.First(l => l.ItemIndex == 3);
            TestRunner.Assert(!pb.HasLeader && pd.HasLeader, "leader on offset");
            TestRunner.AssertEqual(pd.Lines.Count, 3, "keep 3 lines");
            TestRunner.Assert(pd.AnchorX >= pd.X && pd.AnchorX <= pd.X + pd.Width && pd.AnchorY >= pd.Y && pd.AnchorY <= pd.Y + pd.Height, "anchor on edge");

            // 密集 12 機
            var dense = Enumerable.Range(1, 12)
                .Select(i => new RadarAircraftItem(
                    new AircraftRecord($"d{i}", $"DENSE{i}", null, null, 0, 0, false, 5000, 250, null, null, null, null, null, 10 + i),
                    500 + i * 3, 500))
                .ToList();
            var densePlaced = AdsbFiClient.PlaceLabels(dense, 20, null, MeasurementUnits.FeetKnots, lines => (80, 18 * lines.Count), new LabelBounds(0, 0, 1088, 900));
            TestRunner.Assert(densePlaced.Count >= 10, $"dense placed: {densePlaced.Count}");
            TestRunner.Assert(densePlaced.Count(l => l.HasLeader) >= 8, "dense leaders");

            // 北東 45 度軸の距離リング数値点
            var ringPt = AdsbFiClient.RingLabelPoint(500, 500, 200);
            TestRunner.Assert(ringPt.X > 500 && ringPt.Y < 500 && Math.Abs((ringPt.X - 500) - (500 - ringPt.Y)) <= 1, "ring label NE 45deg");
        });

        // ------------------------------------------------------------------
        // 7. 機体履歴リングバッファとスパークライン
        // ------------------------------------------------------------------
        t.Run("機体履歴: 重複拒否・上限・消失除去・スパークライン（欠測・余白）", () =>
        {
            var h = new AircraftHistoryBuffer(maxAgeSeconds: 100, maxPoints: 3, maxAircraft: 2, vanishSeconds: 50);
            TestRunner.Assert(h.Append("aaa", new HistorySample(1000, 10000, 300)), "append");
            TestRunner.Assert(!h.Append("aaa", new HistorySample(1000, 10100)), "dup rejected");
            h.Append("aaa", new HistorySample(1020, 11000));
            h.Append("aaa", new HistorySample(1040, 12000));
            h.Append("aaa", new HistorySample(1060, 13000));
            TestRunner.AssertEqual(h.GetPoints("aaa").Count, 3, "max points");
            TestRunner.AssertEqual(h.GetPoints("aaa")[0].TimestampEpochSeconds, 1020L, "oldest dropped");

            h.Append("aaa", new HistorySample(1200, 14000));
            TestRunner.AssertEqual(h.GetPoints("aaa").Count, 1, "max age trims");

            h.Append("bbb", new HistorySample(1200, 5000));
            h.Prune(1300, keepHex: "bbb");
            TestRunner.AssertEqual(h.GetPoints("aaa").Count, 0, "vanished pruned");
            TestRunner.Assert(h.GetPoints("bbb").Count >= 1, "selected kept");

            var h2 = new AircraftHistoryBuffer(maxAircraft: 2);
            h2.Append("a", new HistorySample(1, 1000));
            h2.Append("b", new HistorySample(2, 1000));
            h2.Append("c", new HistorySample(3, 1000));
            TestRunner.AssertEqual(h2.TrackedAircraftCount, 2, "aircraft cap");
            TestRunner.AssertEqual(h2.GetPoints("a").Count, 0, "oldest aircraft evicted");

            HistorySample[] pts =
            [
                new(0, 10000),
                new(20, 11000),
                new(200, 9000),
                new(220, 9500),
            ];
            var spark = AircraftHistoryBuffer.BuildSparkline(pts, 101, 51, gapSeconds: 40);
            TestRunner.AssertEqual(spark.Segments.Count, 2, "gap splits");
            TestRunner.AssertEqual(spark.MinAltitudeFt, 9000.0, "min alt");
            TestRunner.AssertEqual(spark.MaxAltitudeFt, 11000.0, "max alt");
            TestRunner.AssertEqual(spark.AxisMinFt, 8800.0, "axis min 10% pad");
            TestRunner.AssertEqual(spark.AxisMaxFt, 11200.0, "axis max 10% pad");
            TestRunner.Assert(spark.Segments[0][1].Y > 0 && spark.Segments[1][0].Y < 50, "off edges");

            var narrow = AircraftHistoryBuffer.BuildSparkline([new(0, 7475), new(60, 7575)], 101, 51, 120);
            TestRunner.AssertEqual(narrow.AxisMaxFt - narrow.AxisMinFt, 1000.0, "min axis span 1000ft");

            var empty = AircraftHistoryBuffer.BuildSparkline([new(0, null), new(20, null)], 100, 50, 40);
            TestRunner.AssertEqual(empty.Segments.Count, 0, "no altitude empty");

            var flat = AircraftHistoryBuffer.BuildSparkline([new(0, 5000), new(20, 5000)], 100, 51, 40);
            TestRunner.AssertEqual(flat.Segments[0][0].Y, 25, "flat centered");
        });

        t.Run("機体履歴: 高度Y軸・時刻X軸の目盛り計算", () =>
        {
            // 通常幅（8,800〜11,200 ft）
            var yNormal = AircraftHistoryBuffer.BuildAltitudeAxisTicks(8800, 11200, minDataAltFt: 9000);
            TestRunner.Assert(yNormal.Count is >= 3 and <= 4, $"y normal count: {yNormal.Count}");
            TestRunner.Assert(yNormal.All(tick => tick.Label.EndsWith(" ft", StringComparison.Ordinal)), "y normal unit");
            TestRunner.Assert(yNormal.All(tick => tick.Ratio >= 0.0 && tick.Ratio <= 1.0), "y normal ratio bounds");
            TestRunner.Assert(yNormal[0].Ratio > yNormal[^1].Ratio, "y ticks ordered low to high (top ratio smaller)");

            // 最小幅 1,000 ft（7,025〜8,025 ft）
            var yNarrow = AircraftHistoryBuffer.BuildAltitudeAxisTicks(7025, 8025, minDataAltFt: 7475);
            TestRunner.Assert(yNarrow.Count is >= 2 and <= 5, $"y narrow count: {yNarrow.Count}");
            TestRunner.Assert(yNarrow.All(tick => tick.Ratio >= 0.0 && tick.Ratio <= 1.0), "y narrow ratio bounds");

            // 0 ft 付近では負値目盛りを抑制する
            var yNearZero = AircraftHistoryBuffer.BuildAltitudeAxisTicks(-400, 600, minDataAltFt: 100);
            TestRunner.Assert(yNearZero.Count >= 2, $"y near zero count: {yNearZero.Count}");
            TestRunner.Assert(yNearZero.All(tick => !tick.Label.StartsWith("-", StringComparison.Ordinal)), "y near zero suppresses negative");

            // 非有限・逆転入力は空
            TestRunner.AssertEqual(AircraftHistoryBuffer.BuildAltitudeAxisTicks(double.NaN, 1000).Count, 0, "y NaN empty");
            TestRunner.AssertEqual(AircraftHistoryBuffer.BuildAltitudeAxisTicks(1000, 1000).Count, 0, "y equal empty");

            // 30 分幅（HH:mm 目盛り、UTC+09:00）
            var jst = TimeSpan.FromHours(9);
            long tStart = new DateTimeOffset(2026, 12, 22, 10, 0, 0, jst).ToUnixTimeSeconds();
            long tEnd = tStart + 1800;
            var x30m = AircraftHistoryBuffer.BuildTimeAxisTicks(tStart, tEnd, jst, maxTicks: 5);
            TestRunner.Assert(x30m.Count is >= 3 and <= 5, $"x 30m count: {x30m.Count}");
            TestRunner.Assert(x30m.All(tick => tick.Label.Length == 5 && tick.Label[2] == ':'), "x 30m HH:mm format");
            TestRunner.AssertEqual(x30m[0].Label, "10:00", "x 30m first");
            TestRunner.AssertEqual(x30m[^1].Label, "10:30", "x 30m last");

            // 短時間 40 秒幅（HH:mm:ss 目盛り）
            var x40s = AircraftHistoryBuffer.BuildTimeAxisTicks(tStart, tStart + 40, jst, maxTicks: 5);
            TestRunner.Assert(x40s.Count is >= 2 and <= 5, $"x 40s count: {x40s.Count}");
            TestRunner.Assert(x40s.All(tick => tick.Label.Length == 8 && tick.Label[2] == ':' && tick.Label[5] == ':'), "x 40s HH:mm:ss format");

            // 単一点は中央配置（Ratio 0.5）
            var xSingle = AircraftHistoryBuffer.BuildTimeAxisTicks(tEnd, tEnd, jst, maxTicks: 5);
            TestRunner.AssertEqual(xSingle.Count, 1, "x single count");
            TestRunner.AssertEqual(xSingle[0].Ratio, 0.5, "x single centered");
            TestRunner.AssertEqual(xSingle[0].Label, "10:30", "x single label");

            // 端数タイムゾーン（UTC+05:30）での目盛り境界整合
            var ist = TimeSpan.FromMinutes(330);
            long istStart = new DateTimeOffset(2026, 12, 22, 10, 0, 0, ist).ToUnixTimeSeconds();
            var xIst = AircraftHistoryBuffer.BuildTimeAxisTicks(istStart, istStart + 1800, ist, maxTicks: 5);
            TestRunner.AssertEqual(xIst[0].Label, "10:00", "x IST aligned start");
            TestRunner.AssertEqual(xIst[^1].Label, "10:30", "x IST aligned end");
        });

        // ------------------------------------------------------------------
        // 8. adsbdb 推定経路
        // ------------------------------------------------------------------
        await t.RunAsync("adsbdb: URL・解析・短名整形・10分キャッシュ・失敗保持・キャンセル非保持", async () =>
        {
            TestRunner.AssertEqual(AdsbdbRouteClient.BuildUrl("ANA123"), "https://api.adsbdb.com/v0/callsign/ANA123", "route url");
            TestRunner.Assert(AdsbdbRouteClient.BuildUrl("@@@@@@@@") is null, "placeholder rejected");
            TestRunner.Assert(AdsbdbRouteClient.BuildUrl("  ") is null, "blank rejected");

            const string foundJson = """
                {
                  "response": {
                    "flightroute": {
                      "callsign": "ANA123",
                      "airline": { "name": "All Nippon Airways" },
                      "origin": { "iata_code": "HND", "icao_code": "RJTT", "name": "Tokyo Haneda", "municipality": "Tokyo" },
                      "destination": { "iata_code": "KIX", "icao_code": "RJBB", "name": "Kansai", "municipality": "Izumisano" }
                    }
                  }
                }
                """;
            var now = 1000L;
            var transport = new MockHttpTransport((req, ct) =>
            {
                if (req.Url.EndsWith("/UNKNOWN1", StringComparison.Ordinal))
                {
                    return Task.FromResult(MockHttpTransport.JsonResponse("""{"response":"unknown callsign"}"""));
                }

                if (req.Url.EndsWith("/CANCEL1", StringComparison.Ordinal))
                {
                    return Task.FromException<HttpTransportResponse>(new OperationCanceledException(ct));
                }

                return Task.FromResult(MockHttpTransport.JsonResponse(foundJson));
            });

            var client = new AdsbdbRouteClient(transport, () => now);
            var r1 = await client.LookupAsync("ANA123");
            TestRunner.AssertEqual(r1.Status, RouteLookupStatus.Found, "found");
            TestRunner.Assert(!r1.FromCache, "not cached first");
            TestRunner.AssertEqual(AdsbdbRouteClient.FormatAirportShortText(r1.Route!.Origin), "HND 羽田", "short origin");
            TestRunner.AssertEqual(AdsbdbRouteClient.FormatAirportShortText(r1.Route.Destination), "KIX 関西", "short dest");
            TestRunner.AssertEqual(AdsbdbRouteClient.FormatIataPairText(r1.Route), "HND → KIX", "iata pair");
            TestRunner.AssertEqual(AdsbdbRouteClient.FormatAirportShortText(new RouteAirport(null, "RJTT", null, null, null)), "不明", "no icao shown");

            // キャッシュヒット
            now += 300;
            var r2 = await client.LookupAsync("ANA123");
            TestRunner.Assert(r2.FromCache, "cached hit");
            TestRunner.AssertEqual(transport.Requests.Count, 1, "no extra http");

            // 失敗結果もキャッシュ保持
            var u1 = await client.LookupAsync("UNKNOWN1");
            var u2 = await client.LookupAsync("UNKNOWN1");
            TestRunner.AssertEqual(u1.Status, RouteLookupStatus.NotFound, "unknown not found");
            TestRunner.Assert(u2.FromCache, "failure cached");
            TestRunner.AssertEqual(transport.Requests.Count, 2, "failure not re-queried");

            // 強制再照会
            var r3 = await client.LookupAsync("ANA123", forceRefresh: true);
            TestRunner.Assert(!r3.FromCache, "force refresh bypasses cache");
            TestRunner.AssertEqual(transport.Requests.Count, 3, "force refresh hit http");

            // 期限切れ後は再照会
            now += 700;
            var r4 = await client.LookupAsync("ANA123");
            TestRunner.Assert(!r4.FromCache, "expired refetched");

            // キャンセルはキャッシュしない
            var canceled = false;
            try
            {
                await client.LookupAsync("CANCEL1");
            }
            catch (OperationCanceledException)
            {
                canceled = true;
            }

            TestRunner.Assert(canceled, "cancellation propagated");
            TestRunner.AssertEqual(client.CachedEntryCount, 2, "cancel not cached");
        });

        // ------------------------------------------------------------------
        // 9. AirLabs 発着表ロジックとクライアント
        // ------------------------------------------------------------------
        t.Run("AirLabs: IATA・キー解析・URL・出発到着解析・表整形", () =>
        {
            TestRunner.AssertEqual(AirLabsLogic.NormalizeIata(" kix "), "KIX", "normalize kix");
            TestRunner.Assert(AirLabsLogic.NormalizeIata("KI") is null, "too short");
            TestRunner.Assert(AirLabsLogic.NormalizeIata("K1X") is null, "digit rejected");

            TestRunner.AssertEqual(AirLabsLogic.ParseKeyFileContent("\uFEFF# comment\n\n\"abc123\"\n"), "abc123", "parse key");
            TestRunner.Assert(AirLabsLogic.ParseKeyFileContent("# 説明\nここにAPIキーを貼る\n") is null, "template placeholder");
            TestRunner.Assert(AirLabsLogic.ParseKeyFileContent("your_api_key") is null, "english placeholder");

            var depUrl = AirLabsLogic.BuildScheduleUrl(FlightDirection.Departure, "kix", "KEY123");
            TestRunner.AssertEqual(depUrl, "https://airlabs.co/api/v9/schedules?dep_iata=KIX&api_key=KEY123", "dep url");
            TestRunner.Assert(AirLabsLogic.BuildScheduleUrl(FlightDirection.Departure, "KIX", "") is null, "needs key");

            const string depJson = """
                {
                  "response": [
                    {
                      "airline_iata": "NH", "flight_iata": "NH123", "dep_iata": "KIX",
                      "dep_terminal": "1", "dep_gate": "12",
                      "dep_time": "2026-12-19 19:00", "dep_estimated": "2026-12-19 19:25",
                      "dep_delayed": 25, "arr_iata": "HND", "status": "scheduled"
                    },
                    {
                      "airline_iata": "JL", "flight_iata": "JL456",
                      "cs_airline_iata": "AA", "cs_flight_iata": "AA7890",
                      "dep_iata": "KIX", "dep_time": "2026-12-19 18:00",
                      "arr_iata": "NRT", "status": "cancelled"
                    },
                    {
                      "flight_iata": "MM789", "dep_iata": "KIX",
                      "dep_time": "2026-12-19 17:30", "dep_actual": "2026-12-19 17:32",
                      "arr_iata": "CTS", "status": "active"
                    },
                    { "status": "scheduled" }
                  ]
                }
                """;
            TestRunner.Assert(AirLabsLogic.TryParseScheduleResponse(depJson, FlightDirection.Departure, out var deps, out var err, 9 * 3600), $"parse dep: {err}");
            TestRunner.AssertEqual(deps!.Count, 3, "dep count");
            TestRunner.AssertEqual(deps[0].FlightIata, "MM789", "sorted 1");
            TestRunner.AssertEqual(deps[1].FlightIata, "JL456", "sorted 2");
            TestRunner.AssertEqual(deps[2].FlightIata, "NH123", "sorted 3");
            TestRunner.AssertEqual(AirLabsLogic.FormatTimePairText(deps[2], FlightDirection.Departure), "19:00->19:25", "time pair");
            TestRunner.Assert(!AirLabsLogic.ShouldShowDelayBadge(deps[2]), "25m no badge");
            TestRunner.AssertEqual(AirLabsLogic.FormatTerminalGateText(deps[2], FlightDirection.Departure), "T1 / G12", "dep gate");
            TestRunner.Assert(deps[1].IsCodeshare && deps[1].StatusJa == "欠航", "cs cancelled");

            TestRunner.Assert(!AirLabsLogic.TryParseScheduleResponse("""{"error":{"message":"Invalid API key"}}""", FlightDirection.Departure, out _, out var errMsg), "error json");
            TestRunner.AssertEqual(errMsg, "Invalid API key", "error msg");

            TestRunner.AssertEqual(AirLabsLogic.FormatCounterpartText("NRT", "Narita International Airport"), "NRT 成田", "short NRT");
            TestRunner.AssertEqual(AirLabsLogic.FormatCounterpartText("PVG"), "PVG 上海浦東", "short PVG");
            TestRunner.AssertEqual(AirLabsLogic.FormatCounterpartText("XYZ", "どこか空港"), "XYZ どこか", "derived jp");
            TestRunner.AssertEqual(AirLabsLogic.FormatCounterpartText("XYZ", "A Very Long Airport Name Indeed Airport"), "XYZ", "too long fallback");
        });

        t.Run("AirLabs: コードシェア集約・不変性・実効時刻・±6時間異常時刻ガード・過去便ソート", () =>
        {
            const long Jst = 9 * 3600;
            TestRunner.AssertEqual(AirLabsLogic.ParseEpochUtc("1970-01-01 00:00"), 0L, "epoch 0");
            TestRunner.AssertEqual(AirLabsLogic.ParseEpochUtc("2026-12-20 00:05") - AirLabsLogic.ParseEpochUtc("2026-12-19 23:55"), 600L, "midnight diff");
            TestRunner.Assert(AirLabsLogic.ParseEpochUtc("2024-02-29 12:00").HasValue, "leap year valid");
            TestRunner.Assert(!AirLabsLogic.ParseEpochUtc("2026-02-29 12:00").HasValue, "non-leap invalid");

            // コードシェア集約
            const string csJson = """
                {
                  "response": [
                    { "flight_iata": "QF1234", "cs_flight_iata": "JQ16", "dep_iata": "KIX", "dep_terminal": "1", "dep_time": "2026-12-19 21:38", "dep_estimated": "2026-12-19 23:11", "dep_delayed": 93, "arr_iata": "CNS" },
                    { "flight_iata": "JQ16", "dep_iata": "KIX", "dep_terminal": "1", "dep_time": "2026-12-19 21:38", "dep_estimated": "2026-12-19 23:11", "dep_delayed": 93, "arr_iata": "CNS" },
                    { "flight_iata": "AA5678", "cs_flight_iata": "JQ16", "dep_iata": "KIX", "dep_terminal": "1", "dep_time": "2026-12-19 21:38", "arr_iata": "CNS" },
                    { "flight_iata": "BA9012", "cs_flight_iata": "JQ16", "dep_iata": "KIX", "dep_terminal": "1", "dep_time": "2026-12-19 21:38", "arr_iata": "CNS" },
                    { "flight_iata": "NH100", "dep_iata": "KIX", "dep_terminal": "1", "dep_time": "2026-12-19 21:38", "arr_iata": "HND" }
                  ]
                }
                """;
            AirLabsLogic.TryParseScheduleResponse(csJson, FlightDirection.Departure, out var csList, out _, Jst);
            var agg = AirLabsLogic.AggregateCodeshares(csList!, FlightDirection.Departure, Jst);
            TestRunner.AssertEqual(agg.Count, 2, "aggregated count");
            var jq = agg.First(f => f.FlightIata == "JQ16");
            TestRunner.AssertEqual(AirLabsLogic.FormatFlightLabel(jq), "JQ16 (+他3便)", "aggregated label");
            TestRunner.Assert(AirLabsLogic.ShouldShowDelayBadge(jq), "93m badge");
            TestRunner.AssertEqual(csList![0].CodeshareCount, 0, "original not mutated");

            // 異常時刻ガード ±6時間境界
            var schedEpoch = AirLabsLogic.ParseEpochUtc("2026-12-19 03:00")!.Value; // JST 12:00
            var (e1, k1) = AirLabsLogic.ComputeEffectiveTime(
                new ScheduledFlight { DepTime = "2026-12-19 12:00", DepEstimated = "2026-12-19 17:59" },
                FlightDirection.Departure, Jst);
            TestRunner.AssertEqual(k1, EffectiveTimeKind.Estimated, "+5h59m kept");
            TestRunner.AssertEqual(e1, schedEpoch + 5 * 3600 + 59 * 60, "+5h59m epoch");

            var (e2, k2) = AirLabsLogic.ComputeEffectiveTime(
                new ScheduledFlight { DepTime = "2026-12-19 12:00", DepEstimated = "2026-12-19 18:00" },
                FlightDirection.Departure, Jst);
            TestRunner.AssertEqual(k2, EffectiveTimeKind.Scheduled, "+6h00m dropped");
            TestRunner.AssertEqual(e2, schedEpoch, "+6h00m fallback");

            var (e3, k3) = AirLabsLogic.ComputeEffectiveTime(
                new ScheduledFlight { DepTime = "2026-12-19 12:00", DepEstimated = "2026-12-19 13:33", DepActual = "2026-12-20 13:00" },
                FlightDirection.Departure, Jst);
            TestRunner.AssertEqual(k3, EffectiveTimeKind.Estimated, "actual bad falls back to estimated");
            TestRunner.AssertEqual(e3, schedEpoch + 93 * 60, "fallback epoch");

            // ガード掛かり時は遅延バッジ抑止
            const string guardJson = """
                {
                  "response": [
                    { "flight_iata": "XX100", "dep_iata": "KIX", "dep_time": "2026-12-19 12:00", "dep_estimated": "2026-12-20 13:00", "dep_delayed": 1500, "arr_iata": "HND" }
                  ]
                }
                """;
            AirLabsLogic.TryParseScheduleResponse(guardJson, FlightDirection.Departure, out var guarded, out _, Jst);
            TestRunner.AssertEqual(guarded![0].DelayMinutes, 0.0, "guard resets delay to 0");
            TestRunner.Assert(!AirLabsLogic.ShouldShowDelayBadge(guarded[0]), "guard suppresses badge");
            TestRunner.Assert(guarded[0].ChangedTime is null, "guard clears changed time");

            // cutoff = now - 600 秒グループ並べ替えと過去便非表示（時刻不明は維持）
            var noon = AirLabsLogic.ParseEpochUtc("2026-12-19 12:00")!.Value;
            ScheduledFlight[] cutoffInput =
            [
                new() { FlightIata = "PAST30", DepTimeUtc = "2026-12-19 11:30" },
                new() { FlightIata = "FUTURE", DepTimeUtc = "2026-12-19 12:30" },
                new() { FlightIata = "NOTIME" },
                new() { FlightIata = "PAST5", DepTimeUtc = "2026-12-19 11:55" },
                new() { FlightIata = "EDGE", DepTimeUtc = "2026-12-19 11:50" },
            ];
            var ordered = AirLabsLogic.OrderFlights(cutoffInput, FlightDirection.Departure, noon, hidePast: false, Jst);
            TestRunner.AssertEqual(string.Join(',', ordered.Select(f => f.FlightIata)), "EDGE,PAST5,FUTURE,PAST30,NOTIME", "cutoff order");

            var hidden = AirLabsLogic.OrderFlights(cutoffInput, FlightDirection.Departure, noon, hidePast: true, Jst);
            TestRunner.AssertEqual(string.Join(',', hidden.Select(f => f.FlightIata)), "EDGE,PAST5,FUTURE,NOTIME", "hide past keeps unknown");
        });

        await t.RunAsync("AirLabs クライアント: 5分キャッシュ・照会回数・API OFF 無通信・キー非露出", async () =>
        {
            var now = 1000L;
            var transport = new MockHttpTransport(_ => MockHttpTransport.JsonResponse(
                """{"response":[{"flight_iata":"NH1","dep_iata":"KIX","dep_time":"2026-12-19 12:00","arr_iata":"HND"}]}"""));
            var client = new AirLabsClient(transport, () => now);

            var offRes = await client.GetSchedulesAsync(FlightDirection.Departure, "KIX", "SECRETKEY", apiEnabled: false);
            TestRunner.Assert(!offRes.Success, "api off fails");
            TestRunner.AssertEqual(transport.Requests.Count, 0, "api off zero http");
            TestRunner.AssertEqual(client.SessionQueryCount, 0, "api off zero query count");

            var r1 = await client.GetSchedulesAsync(FlightDirection.Departure, "KIX", "SECRETKEY", apiEnabled: true);
            TestRunner.Assert(r1.Success && !r1.FromCache && r1.SessionQueryCount == 1, "first query");

            now += 120;
            var r2 = await client.GetSchedulesAsync(FlightDirection.Departure, "KIX", "SECRETKEY", apiEnabled: true);
            TestRunner.Assert(r2.Success && r2.FromCache && r2.SessionQueryCount == 1, "cached hit");
            TestRunner.AssertEqual(transport.Requests.Count, 1, "still 1 http");

            // 例外時にキーがマスクされること
            var failTransport = new MockHttpTransport((_, _) => Task.FromException<HttpTransportResponse>(
                new InvalidOperationException("failed url https://airlabs.co/?api_key=SECRETKEY")));
            var failClient = new AirLabsClient(failTransport, () => now);
            var failRes = await failClient.GetSchedulesAsync(FlightDirection.Departure, "KIX", "SECRETKEY", apiEnabled: true);
            TestRunner.Assert(!failRes.Success, "fail returns false");
            TestRunner.Assert(failRes.ErrorMessage is not null && !failRes.ErrorMessage.Contains("SECRETKEY", StringComparison.Ordinal), "key redacted");
        });

        // ------------------------------------------------------------------
        // 10. 近傍推定分類
        // ------------------------------------------------------------------
        t.Run("近傍推定分類: 到着・出発・地上10km制限・除外・距離順", () =>
        {
            static AircraftRecord Nearby(
                string hex, double distKm, double bearing = 90, double track = 270,
                double? altFt = 5000, double? rate = -800, bool ground = false) =>
                new(hex, hex, null, null, 34.4, 135.2, ground, altFt, 180, track, rate, null, 1, 1, distKm, bearing);

            TestRunner.AssertEqual(AirLabsLogic.ClassifyNearby(Nearby("arr", 20)), NearbyFlightCategory.Arrival, "descending approach");
            TestRunner.AssertEqual(AirLabsLogic.ClassifyNearby(Nearby("dep", 20, track: 90, rate: 1200)), NearbyFlightCategory.Departure, "climbing departure");
            TestRunner.AssertEqual(AirLabsLogic.ClassifyNearby(Nearby("low", 10, altFt: 2000, rate: 0)), NearbyFlightCategory.Arrival, "low final approach");
            TestRunner.Assert(AirLabsLogic.ClassifyNearby(Nearby("trn", 20, altFt: 30000, rate: 0)) is null, "level transit excluded");
            TestRunner.Assert(AirLabsLogic.ClassifyNearby(Nearby("awy", 20, track: 90, rate: -800)) is null, "descending away excluded");
            TestRunner.AssertEqual(AirLabsLogic.ClassifyNearby(Nearby("g1", 2, ground: true, altFt: null)), NearbyFlightCategory.Ground, "ground near");
            TestRunner.Assert(AirLabsLogic.ClassifyNearby(Nearby("g2", 25, ground: true, altFt: null)) is null, "ground far excluded");
            TestRunner.Assert(AirLabsLogic.ClassifyNearby(Nearby("far", 40)) is null, "out of range");

            var grouped = AirLabsLogic.ClassifyNearbyList([
                Nearby("a1", 25),
                Nearby("a2", 10),
                Nearby("d1", 15, track: 90, rate: 1000),
                Nearby("g1", 1, ground: true, altFt: null),
                Nearby("x1", 15, altFt: 30000, rate: 0),
            ]);
            TestRunner.AssertEqual(grouped.Arrivals.Count, 2, "arrivals count");
            TestRunner.AssertEqual(grouped.Arrivals[0].Hex, "a2", "sorted closest first");
            TestRunner.AssertEqual(grouped.Departures.Count, 1, "departures count");
            TestRunner.AssertEqual(grouped.Ground.Count, 1, "ground count");
        });

        // ------------------------------------------------------------------
        // 11. 空港・滑走路データと OurAirports CSV 抽出
        // ------------------------------------------------------------------
        await t.RunAsync("空港・滑走路: JSON 解析・表示モード・円クリップ・CSV 抽出・検索", async () =>
        {
            const string sampleJson = """
                {
                  "meta": { "source": "OurAirports", "generated_at": "2026-12-19", "country": "JP" },
                  "airports": [
                    { "ident": "RJBB", "name": "Kansai International", "type": "large_airport", "lat": 34.427299, "lon": 135.244003, "iata": "KIX", "municipality": "Izumisano" },
                    { "ident": "RJOO", "name": "Osaka Itami", "type": "large_airport", "lat": 34.780853, "lon": 135.440829, "iata": "ITM", "municipality": "Toyonaka" },
                    { "ident": "RJZZ", "name": "Small Field", "type": "small_airport", "lat": 34.16, "lon": 135.41, "iata": "", "municipality": "Kimino" },
                    { "ident": "RJXX", "name": "Heliport", "type": "heliport", "lat": 34.5, "lon": 135.5 },
                    { "ident": "RJYY", "name": "Bad Coord", "type": "small_airport", "lat": 999, "lon": 135.5 },
                    { "ident": "RJBB", "name": "Duplicate", "type": "small_airport", "lat": 34.4, "lon": 135.2 }
                  ],
                  "runways": [
                    { "airport": "RJBB", "le": "06R", "he": "24L", "le_lat": 34.42, "le_lon": 135.23, "he_lat": 34.435, "he_lon": 135.258, "length_ft": 9843, "closed": false },
                    { "airport": "RJBB", "le": "06L", "he": "24R", "le_lat": 34.41, "le_lon": 135.22, "he_lat": 34.425, "he_lon": 135.248, "length_ft": 5000, "closed": true },
                    { "airport": "RJZZ", "le": "09", "he": "27", "le_lat": null, "le_lon": null, "he_lat": null, "he_lon": null, "length_ft": 2000, "closed": false }
                  ]
                }
                """;
            TestRunner.Assert(AirportCatalog.TryParseJson(sampleJson, out var ds, out var err), $"parse: {err}");
            TestRunner.AssertEqual(ds!.Airports.Count, 3, "filtered invalid airports");
            TestRunner.AssertEqual(ds.RunwaysByIdent["RJBB"].Count, 1, "closed runway dropped");
            TestRunner.Assert(!ds.RunwaysByIdent.ContainsKey("RJZZ"), "null endpoints dropped");

            TestRunner.AssertEqual(AirportCatalog.GetDisplayMode(50), AirportDisplayMode.Code, "mode 50");
            TestRunner.AssertEqual(AirportCatalog.GetDisplayMode(30), AirportDisplayMode.Name, "mode 30");
            TestRunner.AssertEqual(AirportCatalog.GetDisplayMode(10), AirportDisplayMode.Runway, "mode 10");

            double DistFromKix(double lat, double lon) => RadarProjection.DistanceAndBearing(34.427299, 135.244003, lat, lon).DistanceKm;
            var kix10 = AirportCatalog.GetVisibleAirports(ds, 10, DistFromKix);
            TestRunner.AssertEqual(kix10.Count, 1, "kix 10km");
            TestRunner.Assert(kix10[0].Runways is not null && kix10[0].Runways!.Count == 1, "runway attached at 10km");

            var searched = AirportCatalog.SearchAirportsWithIata(ds, "kansai");
            TestRunner.AssertEqual(searched.Count, 1, "search hit");
            TestRunner.AssertEqual(searched[0].Iata, "KIX", "search KIX");

            var clip = AirportCatalog.ClipSegmentToCircle(-20, 0, 20, 0, 10);
            TestRunner.Assert(clip.HasValue && clip.Value.X1 == -10 && clip.Value.X2 == 10, "clip diameter");
            TestRunner.Assert(!AirportCatalog.ClipSegmentToCircle(20, 20, 30, 30, 10).HasValue, "clip outside");

            const string airportsCsv = "ident,type,name,latitude_deg,longitude_deg,iso_country,municipality,iata_code\n"
                + "RJBB,large_airport,\"Kansai International Airport\",34.427299,135.244003,JP,Izumisano,KIX\n"
                + "RJXX,heliport,Heliport,34.5,135.5,JP,Osaka,\n"
                + "KSFO,large_airport,San Francisco,37.6,-122.3,US,SF,SFO\n";
            const string runwaysCsv = "airport_ident,le_ident,he_ident,le_latitude_deg,le_longitude_deg,he_latitude_deg,he_longitude_deg,length_ft,closed\n"
                + "RJBB,06R,24L,34.42,135.23,34.435,135.258,9843,0\n";

            var csvTransport = new MockHttpTransport(req =>
                req.Url.EndsWith("airports.csv", StringComparison.Ordinal)
                    ? MockHttpTransport.JsonResponse(airportsCsv)
                    : MockHttpTransport.JsonResponse(runwaysCsv));
            var (fetchedDs, normalizedJson) = await AirportCatalog.FetchAndExtractFromOurAirportsAsync(
                csvTransport, "JP", new DateOnly(2026, 12, 21));
            TestRunner.AssertEqual(fetchedDs.Airports.Count, 1, "JP large_airport extracted");
            TestRunner.AssertEqual(fetchedDs.Airports[0].Iata, "KIX", "extracted KIX");
            TestRunner.Assert(normalizedJson.Contains("\"generated_at\":\"2026-12-21\"", StringComparison.Ordinal), "meta date");
        });

        // ------------------------------------------------------------------
        // 12. リリース更新確認
        // ------------------------------------------------------------------
        await t.RunAsync("リリース更新確認: 版比較・JSON 解析・ノート要約", async () =>
        {
            TestRunner.AssertEqual(ReleaseUpdateChecker.CompareVersions("v0.3.1", "0.3.0"), 1, "newer");
            TestRunner.AssertEqual(ReleaseUpdateChecker.CompareVersions("v0.3.0", "0.3.0"), 0, "equal");
            TestRunner.AssertEqual(ReleaseUpdateChecker.CompareVersions("0.2.9", "0.3.0"), -1, "older");
            TestRunner.Assert(ReleaseUpdateChecker.IsNewer("1.0", "0.9.9"), "length diff");

            const string releaseJson = """
                {
                  "tag_name": "v0.2.0",
                  "name": "Phase 2",
                  "html_url": "https://github.com/ehjivh/ADS-B-Radar-Desktop/releases/tag/v0.2.0",
                  "body": "## 変更\n- Windows 版追加\n- [詳細](https://example.invalid)",
                  "assets": [
                    { "name": "AdsbRadar_x64.exe", "browser_download_url": "https://example.invalid/app.exe", "size": 12345 }
                  ]
                }
                """;
            var transport = new MockHttpTransport(_ => MockHttpTransport.JsonResponse(releaseJson));
            var rel = await ReleaseUpdateChecker.FetchLatestAsync(transport);
            TestRunner.Assert(rel is not null && rel.Tag == "v0.2.0" && rel.Assets.Count == 1, "release parsed");

            var summary = ReleaseUpdateChecker.SummarizeNotes(rel!.Notes);
            TestRunner.Assert(summary is not null && summary.Contains("・Windows 版追加", StringComparison.Ordinal) && !summary.Contains("https://example.invalid", StringComparison.Ordinal), "notes summarized");
        });

        // ------------------------------------------------------------------
        // 13. テーマ設定・配色正本・距離リング／速度ベクトル・海岸線境界除外
        // ------------------------------------------------------------------
        t.Run("テーマ設定: Monochrome 往復・既存設定互換・解決規則", () =>
        {
            var mono = new AppSettings { Theme = ThemeMode.Monochrome };
            var encoded = mono.Encode();
            TestRunner.Assert(encoded.Contains("\"Monochrome\"", StringComparison.Ordinal), "mono serialized");
            TestRunner.Assert(AppSettings.TryDecode(encoded, out var decoded, out _), "mono decode");
            TestRunner.AssertEqual(decoded!.Theme, ThemeMode.Monochrome, "mono roundtrip");

            TestRunner.Assert(AppSettings.TryDecode("""{"version":1,"theme":"Light"}""", out var legacyLight, out _), "legacy light");
            TestRunner.AssertEqual(legacyLight!.Theme, ThemeMode.Light, "legacy light value");
            TestRunner.Assert(AppSettings.TryDecode("""{"version":1,"theme":"UnknownTheme"}""", out _, out _) == false, "invalid enum rejected");
            TestRunner.Assert(AppSettings.TryDecode("""{"version":1}""", out var noTheme, out _), "missing theme defaults");
            TestRunner.AssertEqual(noTheme!.Theme, ThemeMode.Auto, "missing theme auto");

            TestRunner.AssertEqual(ThemeColorSchemes.Resolve(ThemeMode.Auto, systemIsDark: false), ResolvedTheme.Light, "auto light");
            TestRunner.AssertEqual(ThemeColorSchemes.Resolve(ThemeMode.Auto, systemIsDark: true), ResolvedTheme.Dark, "auto dark");
            TestRunner.AssertEqual(ThemeColorSchemes.Resolve(ThemeMode.Monochrome, systemIsDark: true), ResolvedTheme.Monochrome, "mono stays mono");
        });

        t.Run("配色正本: Hex 解析・高度帯境界・昇降／遅延分類・WCAG AA コントラスト", () =>
        {
            var rgb = ThemeColorParser.ParseHex("#F7F3E8");
            TestRunner.AssertEqual((rgb.A, rgb.R, rgb.G, rgb.B), ((byte)255, (byte)0xF7, (byte)0xF3, (byte)0xE8), "rgb hex");
            var argb = ThemeColorParser.ParseHex("#DCFFFDF6");
            TestRunner.AssertEqual((argb.A, argb.R, argb.G, argb.B), ((byte)0xDC, (byte)0xFF, (byte)0xFD, (byte)0xF6), "argb hex");

            var badThrown = false;
            try { ThemeColorParser.ParseHex("FFFFFF"); } catch (FormatException) { badThrown = true; }
            TestRunner.Assert(badThrown, "invalid hex throws");

            var light = ThemeColorSchemes.Light;
            TestRunner.AssertEqual(ThemeColorSchemes.ResolveAltitudeHex(light, true, 10000), light.AltitudeGround, "ground color");
            TestRunner.AssertEqual(ThemeColorSchemes.ResolveAltitudeHex(light, false, 9999), light.AltitudeLow, "low alt");
            TestRunner.AssertEqual(ThemeColorSchemes.ResolveAltitudeHex(light, false, 10000), light.AltitudeMidLow, "mid low alt");
            TestRunner.AssertEqual(ThemeColorSchemes.ResolveAltitudeHex(light, false, 25000), light.AltitudeMidHigh, "mid high alt");
            TestRunner.AssertEqual(ThemeColorSchemes.ResolveAltitudeHex(light, false, 35000), light.AltitudeHigh, "high alt");

            var mono = ThemeColorSchemes.Monochrome;
            TestRunner.AssertEqual(ThemeColorSchemes.ResolveAltitudeHex(mono, false, 35000), mono.Foreground, "mono fg");
            TestRunner.AssertEqual(ThemeColorSchemes.ResolveAltitudeHex(mono, true, null), mono.AltitudeGround, "mono ground");

            TestRunner.AssertEqual(ThemeColorSchemes.ClassifyVerticalRate(200), VerticalRateTrend.Climbing, "climb");
            TestRunner.AssertEqual(ThemeColorSchemes.ClassifyVerticalRate(-200), VerticalRateTrend.Descending, "descent");
            TestRunner.AssertEqual(ThemeColorSchemes.ClassifyVerticalRate(32), VerticalRateTrend.Level, "level");
            TestRunner.AssertEqual(ThemeColorSchemes.ClassifyVerticalRate(null), VerticalRateTrend.Level, "null level");

            TestRunner.AssertEqual(ThemeColorSchemes.ClassifyDelay(0), DelaySeverity.None, "delay none");
            TestRunner.AssertEqual(ThemeColorSchemes.ClassifyDelay(10), DelaySeverity.Minor, "delay minor");
            TestRunner.AssertEqual(ThemeColorSchemes.ClassifyDelay(20), DelaySeverity.Moderate, "delay moderate");
            TestRunner.AssertEqual(ThemeColorSchemes.ClassifyDelay(30), DelaySeverity.Severe, "delay severe");

            foreach (var (name, spec) in new[] { ("Light", ThemeColorSchemes.Light), ("Dark", ThemeColorSchemes.Dark), ("Monochrome", ThemeColorSchemes.Monochrome) })
            {
                var bg = ThemeColorParser.ParseHex(spec.Background);
                var surf = ThemeColorParser.ParseHex(spec.Surface);
                var fg = ThemeColorParser.ParseHex(spec.Foreground);
                var muted = ThemeColorParser.ParseHex(spec.MutedText);
                TestRunner.Assert(ThemeColorParser.ComputeContrastRatio(fg, bg) >= 4.5, $"{name} fg/bg AA");
                TestRunner.Assert(ThemeColorParser.ComputeContrastRatio(fg, surf) >= 4.5, $"{name} fg/surface AA");
                TestRunner.Assert(ThemeColorParser.ComputeContrastRatio(muted, bg) >= 4.5, $"{name} muted/bg AA");
                TestRunner.Assert(ThemeColorParser.ComputeContrastRatio(muted, surf) >= 4.5, $"{name} muted/surface AA");
            }

            // 全3テーマの全 hex 文字列プロパティ（58 × 3 = 174 値）が ParseHex を通ることと ForTheme 対応を確認
            var colorProps = typeof(ThemePaletteSpec).GetProperties()
                .Where(p => p.PropertyType == typeof(string))
                .ToList();
            TestRunner.AssertEqual(colorProps.Count, 58, "palette spec color property count");
            foreach (var (resolved, expected) in new[]
                     {
                         (ResolvedTheme.Light, ThemeColorSchemes.Light),
                         (ResolvedTheme.Dark, ThemeColorSchemes.Dark),
                         (ResolvedTheme.Monochrome, ThemeColorSchemes.Monochrome),
                     })
            {
                TestRunner.Assert(ReferenceEquals(ThemeColorSchemes.ForTheme(resolved), expected), $"ForTheme {resolved}");
                foreach (var prop in colorProps)
                {
                    var hex = (string?)prop.GetValue(expected);
                    TestRunner.Assert(!string.IsNullOrEmpty(hex), $"{resolved}.{prop.Name} not empty");
                    _ = ThemeColorParser.ParseHex(hex!);
                }
            }
        });

        t.Run("レーダー補助: 切りのよい距離リング刻み・速度ベクトル計算", () =>
        {
            var r50 = RadarProjection.GetRangeRingDistancesKm(50);
            TestRunner.AssertEqual(string.Join(",", r50), "10,20,30,40,50", "50km rings");
            var r100 = RadarProjection.GetRangeRingDistancesKm(100);
            TestRunner.AssertEqual(string.Join(",", r100), "25,50,75,100", "100km rings");
            var r30 = RadarProjection.GetRangeRingDistancesKm(30);
            TestRunner.AssertEqual(string.Join(",", r30), "10,20,30", "30km rings");
            var r10 = RadarProjection.GetRangeRingDistancesKm(10);
            TestRunner.AssertEqual(string.Join(",", r10), "2,4,6,8,10", "10km rings");
            var r200 = RadarProjection.GetRangeRingDistancesKm(200);
            TestRunner.AssertEqual(string.Join(",", r200), "50,100,150,200", "200km rings");

            var endNorth = RadarProjection.ComputeVelocityVectorEnd(100, 100, 450, 0, 50, 250);
            TestRunner.Assert(endNorth.HasValue && Math.Abs(endNorth.Value.X - 100) < 0.01 && endNorth.Value.Y < 100, "north vector");
            var endFast = RadarProjection.ComputeVelocityVectorEnd(100, 100, 50000, 90, 50, 200);
            TestRunner.Assert(endFast.HasValue && Math.Abs((endFast.Value.X - 100) - 70.0) < 0.01, "vector clamped 35%");
            TestRunner.Assert(!RadarProjection.ComputeVelocityVectorEnd(100, 100, 0, 90, 50, 200).HasValue, "zero speed null");
        });

        t.Run("背景モデル: 海岸線タイル境界辺の除去と内側島の保持", () =>
        {
            var profile = ProfileCatalog.Builtins[0];
            var tile = new TileCoord(10, 897, 407);
            var cached = new CachedTile(
                [
                    // 全面海タイル（4辺すべて境界上）→ 海岸線は 0 本になるべき
                    new CachedTileFeature("WA", 5101, [new CachedTilePath([0, 0, 4096, 0, 4096, 4096, 0, 4096], true)]),
                    // タイル内側の島（全辺が内側）→ 閉パスとして保持
                    new CachedTileFeature("WA", 5101, [new CachedTilePath([500, 500, 1000, 500, 1000, 1000, 500, 1000], true)]),
                ],
                new CachedTileMetadata("\"e\"", 100));
            var scene = MapBackgroundModel.BuildRadarScene(
                profile,
                50,
                new EffectiveMapLayers(true, false, false, false, false),
                800,
                new Dictionary<TileCoord, CachedTile> { [tile] = cached });

            var waterFills = scene.Features.Where(f => f.Kind == MapRenderKind.WaterFill).ToList();
            var coastlines = scene.Features.Where(f => f.Kind == MapRenderKind.Coastline).ToList();
            TestRunner.AssertEqual(waterFills.Count, 2, "both water fills kept");
            TestRunner.AssertEqual(coastlines.Count, 1, "full-tile boundary dropped");
            TestRunner.Assert(coastlines[0].Paths[0].Closed, "interior island stays closed");
        });

        Console.WriteLine($"結果: 成功 {t.Passed} 件 / 失敗 {t.Failed} 件");
        return t.Failed == 0 ? 0 : 1;
    }
}
