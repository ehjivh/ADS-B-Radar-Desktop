using System.Numerics;
using AdsbRadar.Core.Adsb;
using AdsbRadar.Core.Airports;
using AdsbRadar.Core.Geo;
using AdsbRadar.Core.Profiles;
using AdsbRadar.Core.Settings;
using AdsbRadar.Core.Tiles;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.Text;
using Microsoft.UI.Text;
using Windows.UI;
using Windows.UI.Text;

namespace AdsbRadar.Windows.Rendering;

public readonly record struct RadarGeometry(float CenterX, float CenterY, float RadiusPx);

/// <summary>
/// レーダー円盤（背景地図・距離リング・方位目盛り・空港/滑走路・航跡・速度ベクトル・航空機・3段ピルラベル・出典）を Win2D で描画する。
/// </summary>
public static class RadarRenderer
{
    public const string DefaultFontFamily = "Yu Gothic UI";

    public static RadarGeometry ComputeGeometry(float width, float height)
    {
        float topMargin = 34f;
        float bottomMargin = 20f;
        float usableW = Math.Max(80f, width - 36f);
        float usableH = Math.Max(80f, height - topMargin - bottomMargin);
        float radius = Math.Max(40f, Math.Min(usableW, usableH) / 2f - 4f);
        float cx = width / 2f;
        float cy = topMargin + usableH / 2f;
        return new RadarGeometry(cx, cy, radius);
    }

    public static List<RadarAircraftItem> BuildScreenItems(
        IReadOnlyList<AircraftRecord> aircraft,
        AirspaceProfile profile,
        int rangeKm,
        RadarGeometry geometry)
    {
        var items = new List<RadarAircraftItem>(aircraft.Count);
        foreach (var ac in aircraft)
        {
            var pt = RadarProjection.LatLonToScreen(
                profile.Lat,
                profile.Lon,
                ac.Lat,
                ac.Lon,
                rangeKm,
                geometry.CenterX,
                geometry.CenterY,
                geometry.RadiusPx);
            items.Add(new RadarAircraftItem(ac, pt.X, pt.Y));
        }
        return items;
    }

    public static AircraftRecord? HitTest(
        IReadOnlyList<RadarAircraftItem> items,
        float x,
        float y,
        float hitRadius = 24f)
    {
        AircraftRecord? best = null;
        double bestDistSq = hitRadius * hitRadius;
        foreach (var item in items)
        {
            double dx = item.ScreenX - x;
            double dy = item.ScreenY - y;
            double distSq = dx * dx + dy * dy;
            if (distSq <= bestDistSq)
            {
                bestDistSq = distSq;
                best = item.Aircraft;
            }
        }
        return best;
    }

    public static void Draw(
        CanvasDrawingSession ds,
        float width,
        float height,
        AirspaceProfile profile,
        int rangeKm,
        IReadOnlyList<AircraftRecord> aircraft,
        string? selectedHex,
        AppSettings settings,
        MapBackgroundScene? mapScene,
        bool isMapGenerating,
        AirportDataset? airportDataset,
        ThemePalette palette,
        IReadOnlyDictionary<string, IReadOnlyList<LatLon>>? trails = null)
    {
        if (width <= 1f || height <= 1f) return;

        try
        {
            ds.Clear(palette.Background);
            var geom = ComputeGeometry(width, height);
            float cx = geom.CenterX;
            float cy = geom.CenterY;
            float radius = geom.RadiusPx;

            using var tabularTypography = new CanvasTypography();
            tabularTypography.AddFeature(CanvasTypographyFeatureName.TabularFigures, 1u);

            using var ringDashStyle = new CanvasStrokeStyle { CustomDashStyle = [4.0f, 4.0f] };
            using var adminDashStyle = new CanvasStrokeStyle { CustomDashStyle = [4.5f, 4.5f] };
            using var railDashStyle = new CanvasStrokeStyle { CustomDashStyle = [4.5f, 2.7f] };
            using var vectorStrokeStyle = new CanvasStrokeStyle
            {
                StartCap = CanvasCapStyle.Round,
                EndCap = CanvasCapStyle.Round
            };

            using var northFormat = CreateLeftTextFormat(16f, FontWeights.Bold);
            using var ringFormat = CreateLeftTextFormat(11.5f, FontWeights.Normal);
            using var labelNormalFormat = CreateLeftTextFormat(12f, FontWeights.Normal);
            using var labelSemiBoldFormat = CreateLeftTextFormat(12f, FontWeights.SemiBold);
            using var labelBoldFormat = CreateLeftTextFormat(12f, FontWeights.Bold);
            using var airportLabelFormat = CreateLeftTextFormat(11f, FontWeights.SemiBold);
            using var noticeFormat = CreateLeftTextFormat(16f, FontWeights.Normal);
            using var attribFormat = CreateLeftTextFormat(11f, FontWeights.Normal);

            // 1. レーダー円盤の陸地面塗り＋背景地図（円盤内へクリップ）
            ds.FillCircle(cx, cy, radius, palette.LandFill);
            using (var clipGeo = CanvasGeometry.CreateCircle(ds, cx, cy, radius))
            {
                if (mapScene is not null && mapScene.Features.Count > 0 && mapScene.RadiusPx > 1.0)
                {
                    using (ds.CreateLayer(1.0f, clipGeo))
                    {
                        DrawMapScene(ds, mapScene, cx, cy, radius, adminDashStyle, railDashStyle, palette);
                    }
                }

                // 2. 距離リング（切りのよい刻み・破線低不透明度）とレンジ数値（北東 45 度軸）
                var ringDistances = RadarProjection.GetRangeRingDistancesKm(rangeKm);
                for (int i = 0; i < ringDistances.Count; i++)
                {
                    int kmValue = ringDistances[i];
                    bool isOuter = kmValue == rangeKm;
                    float rr = radius * kmValue / rangeKm;
                    if (isOuter)
                    {
                        ds.DrawCircle(cx, cy, rr, palette.RangeRingOuter, 1.5f);
                    }
                    else
                    {
                        ds.DrawCircle(cx, cy, rr, palette.RangeRing, 1.0f, ringDashStyle);
                    }

                    var pt = AdsbFiClient.RingLabelPoint(cx, cy, rr);
                    var ringText = isOuter ? $"{kmValue} km" : $"{kmValue}";
                    DrawHaloText(
                        ds,
                        ringText,
                        (float)pt.X - 16f,
                        (float)pt.Y + 2f,
                        ringFormat,
                        tabularTypography,
                        palette.MutedText,
                        palette.LandFill,
                        strongHalo: false);
                }

                // 3. 方位目盛り（30°刻み）と外周外側の北表示「N」
                for (int deg = 0; deg < 360; deg += 30)
                {
                    double rad = deg * Math.PI / 180.0;
                    bool isCardinal = deg % 90 == 0;
                    float tickLen = isCardinal ? 12f : 7f;
                    float x1 = cx + (float)(radius * Math.Sin(rad));
                    float y1 = cy - (float)(radius * Math.Cos(rad));
                    float x2 = cx + (float)((radius - tickLen) * Math.Sin(rad));
                    float y2 = cy - (float)((radius - tickLen) * Math.Cos(rad));
                    ds.DrawLine(
                        x1,
                        y1,
                        x2,
                        y2,
                        isCardinal ? palette.RangeRingOuter : palette.RangeRing,
                        isCardinal ? 1.6f : 1.0f);
                }

                DrawCenteredText(ds, "N", cx, cy - radius - 24f, northFormat, tabularTypography, palette.Foreground, centerY: false);

                // 中心マーク（アクセント色の十字＋小円）
                ds.DrawLine(cx - 6f, cy, cx + 6f, cy, palette.Accent, 1.4f);
                ds.DrawLine(cx, cy - 6f, cx, cy + 6f, palette.Accent, 1.4f);
                ds.FillCircle(cx, cy, 2.5f, palette.Accent);

                // 4. 航空機スクリーン座標とラベル配置（優先順位・衝突回避）
                var items = BuildScreenItems(aircraft, profile, rangeKm, geom);
                var bounds = new LabelBounds(4, 4, Math.Max(10, width - 8), Math.Max(10, height - 8));
                var placedLabels = AdsbFiClient.PlaceLabels(
                    items,
                    settings.MaxLabels,
                    selectedHex,
                    settings.Units,
                    lines => MeasureLines(ds, lines, labelNormalFormat, tabularTypography),
                    bounds);

                // 5. 空港・滑走路オーバーレイ（航空図風・紺系）
                if (settings.ShowAirports && airportDataset is not null)
                {
                    DrawAirports(
                        ds,
                        airportDataset,
                        profile,
                        rangeKm,
                        cx,
                        cy,
                        radius,
                        placedLabels,
                        airportLabelFormat,
                        tabularTypography,
                        palette);
                }

                // 6. 直近航跡点列（円盤クリップ内・既存履歴バッファの範囲のみ）
                if (trails is not null && trails.Count > 0)
                {
                    using (ds.CreateLayer(1.0f, clipGeo))
                    {
                        DrawAircraftTrails(ds, items, trails, profile, rangeKm, geom, selectedHex, palette);
                    }
                }

                // 7. 速度ベクトル線（飛行中のみ・円盤クリップ内）
                using (ds.CreateLayer(1.0f, clipGeo))
                {
                    DrawVelocityVectors(ds, items, rangeKm, cx, cy, radius, selectedHex, vectorStrokeStyle, palette);
                }

                // 8. 引き出し線（機体記号・ラベルの下層）
                var normalLeaderColor = Color.FromArgb(170, palette.LabelGray.R, palette.LabelGray.G, palette.LabelGray.B);
                foreach (var label in placedLabels)
                {
                    if (!label.HasLeader) continue;
                    var ac = items[label.ItemIndex].Aircraft;
                    bool isSelected = !string.IsNullOrEmpty(selectedHex)
                        && string.Equals(ac.Hex, selectedHex, StringComparison.OrdinalIgnoreCase);
                    var (tx, ty) = ClosestPointOnRect(
                        label.AnchorX,
                        label.AnchorY,
                        label.X,
                        label.Y,
                        label.Width,
                        label.Height);
                    ds.DrawLine(
                        (float)label.AnchorX,
                        (float)label.AnchorY,
                        (float)tx,
                        (float)ty,
                        isSelected ? palette.SelectedAircraft : normalLeaderColor,
                        isSelected ? 1.2f : 1.0f);
                }

                // 9. 航空機記号（飛行中は高度色塗り三角形、地上機は灰色四角、選択中はマゼンタ二重枠）
                Color outlineColor = palette.IsDark ? palette.Background : palette.Surface;
                for (int i = 0; i < items.Count; i++)
                {
                    var item = items[i];
                    var ac = item.Aircraft;
                    bool isSelected = !string.IsNullOrEmpty(selectedHex)
                        && string.Equals(ac.Hex, selectedHex, StringComparison.OrdinalIgnoreCase);
                    Color fillCol = isSelected
                        ? palette.SelectedAircraft
                        : (ac.Freshness == AircraftFreshness.Stale
                            ? palette.AircraftStale
                            : palette.ResolveAltitudeColor(ac.IsGround, ac.AltitudeFt));
                    DrawAircraftSymbol(ds, (float)item.ScreenX, (float)item.ScreenY, ac, isSelected, fillCol, outlineColor);
                }

                // 10. 3段ラベル（半透明ピル＋細枠、衝突回避・引き出し線は維持）
                float cornerRadius = (float)ThemePalette.CornerRadiusPx;
                foreach (var label in placedLabels)
                {
                    var ac = items[label.ItemIndex].Aircraft;
                    bool isSelected = !string.IsNullOrEmpty(selectedHex)
                        && string.Equals(ac.Hex, selectedHex, StringComparison.OrdinalIgnoreCase);
                    Color titleColor = isSelected
                        ? palette.SelectedAircraft
                        : (ac.Freshness == AircraftFreshness.Stale ? palette.AircraftStale : palette.Foreground);
                    Color subColor = ac.Freshness == AircraftFreshness.Stale ? palette.AircraftStale : palette.LabelGray;

                    float lx = (float)label.X;
                    float lyBox = (float)label.Y;
                    float lw = (float)label.Width;
                    float lh = (float)label.Height;
                    ds.FillRoundedRectangle(lx, lyBox, lw, lh, cornerRadius, cornerRadius, palette.LabelPillFill);
                    ds.DrawRoundedRectangle(
                        lx,
                        lyBox,
                        lw,
                        lh,
                        cornerRadius,
                        cornerRadius,
                        isSelected ? palette.SelectedAircraft : palette.LabelPillBorder,
                        isSelected ? 1.3f : 1.0f);

                    float ly = lyBox + 2f;
                    for (int lineIdx = 0; lineIdx < label.Lines.Count; lineIdx++)
                    {
                        bool isTitle = lineIdx == 0;
                        var fmt = isTitle ? (isSelected ? labelBoldFormat : labelSemiBoldFormat) : labelNormalFormat;
                        DrawTextTabular(ds, label.Lines[lineIdx], lx + 4f, ly, fmt, tabularTypography, isTitle ? titleColor : subColor);
                        ly += 15f;
                    }
                }
            }

            // 11. 地図未取得／背景生成中ガイダンス
            if (isMapGenerating)
            {
                DrawCenteredHaloText(
                    ds,
                    "背景地図を生成中…",
                    cx,
                    cy + 28f,
                    noticeFormat,
                    tabularTypography,
                    palette.LabelGray,
                    palette.LandFill,
                    strongHalo: true);
            }
            else if (mapScene is null || mapScene.LoadedTileCount == 0)
            {
                DrawCenteredHaloText(
                    ds,
                    "地図未取得。設定から更新できます",
                    cx,
                    cy + 28f,
                    noticeFormat,
                    tabularTypography,
                    palette.LabelGray,
                    palette.LandFill,
                    strongHalo: true);
            }

            // 12. 出典表示（右下常設・補助文字色）
            DrawRightAlignedHaloText(
                ds,
                "地図: 国土地理院 最適化ベクトルタイル（加工）",
                width - 10f,
                height - 34f,
                attribFormat,
                tabularTypography,
                palette.MutedText,
                palette.Background);
            DrawRightAlignedHaloText(
                ds,
                "航空機: adsb.fi Open Data",
                width - 10f,
                height - 19f,
                attribFormat,
                tabularTypography,
                palette.MutedText,
                palette.Background);
        }
        catch
        {
            // 描画例外でアプリ全体が落ちないように保護する
        }
    }

    private static CanvasTextFormat CreateLeftTextFormat(float size, FontWeight weight) => new()
    {
        FontFamily = DefaultFontFamily,
        FontSize = size,
        FontWeight = weight,
        HorizontalAlignment = CanvasHorizontalAlignment.Left,
        WordWrapping = CanvasWordWrapping.NoWrap
    };

    private static void DrawMapScene(
        CanvasDrawingSession ds,
        MapBackgroundScene scene,
        float cx,
        float cy,
        float radius,
        CanvasStrokeStyle adminDashStyle,
        CanvasStrokeStyle railDashStyle,
        ThemePalette palette)
    {
        double scale = radius / scene.RadiusPx;

        foreach (var feature in scene.Features)
        {
            if (feature.Paths.Count == 0) continue;

            switch (feature.Kind)
            {
                case MapRenderKind.WaterFill:
                {
                    using var pb = new CanvasPathBuilder(ds);
                    // Even-Odd 規則（Alternate）で島や中州の穴を正しく抜く
                    pb.SetFilledRegionDetermination(CanvasFilledRegionDetermination.Alternate);
                    bool anyFigure = false;
                    foreach (var path in feature.Paths)
                    {
                        if (path.Points.Count < 3) continue;
                        AddPathToBuilder(pb, path.Points, scene.CenterX, scene.CenterY, cx, cy, scale, closed: true);
                        anyFigure = true;
                    }
                    if (anyFigure)
                    {
                        using var geo = CanvasGeometry.CreatePath(pb);
                        ds.FillGeometry(geo, palette.WaterFill);
                        // 隣接タイル境界のアンチエイリアス細隙間を防ぐため水域と同色の細線を併用する
                        ds.DrawGeometry(geo, palette.WaterFill, 0.8f);
                    }
                    break;
                }
                case MapRenderKind.AdminBoundary:
                    DrawPolylinePaths(ds, feature.Paths, scene.CenterX, scene.CenterY, cx, cy, scale, palette.AdminBoundary, 0.85f, adminDashStyle);
                    break;
                case MapRenderKind.RiverLine:
                    DrawPolylinePaths(ds, feature.Paths, scene.CenterX, scene.CenterY, cx, cy, scale, palette.RiverLine, 1.0f, null);
                    break;
                case MapRenderKind.RailLine:
                    DrawPolylinePaths(ds, feature.Paths, scene.CenterX, scene.CenterY, cx, cy, scale, palette.RailLine, 1.1f, railDashStyle);
                    break;
                case MapRenderKind.RoadLine:
                    DrawPolylinePaths(ds, feature.Paths, scene.CenterX, scene.CenterY, cx, cy, scale, palette.RoadLine, 0.9f, null);
                    break;
                case MapRenderKind.Coastline:
                    DrawPolylinePaths(ds, feature.Paths, scene.CenterX, scene.CenterY, cx, cy, scale, palette.Coastline, 1.5f, null);
                    break;
            }
        }
    }

    private static void DrawAircraftTrails(
        CanvasDrawingSession ds,
        IReadOnlyList<RadarAircraftItem> items,
        IReadOnlyDictionary<string, IReadOnlyList<LatLon>> trails,
        AirspaceProfile profile,
        int rangeKm,
        RadarGeometry geom,
        string? selectedHex,
        ThemePalette palette)
    {
        foreach (var item in items)
        {
            var ac = item.Aircraft;
            if (!trails.TryGetValue(ac.Hex, out var coords) || coords.Count < 2)
            {
                continue;
            }

            bool isSelected = !string.IsNullOrEmpty(selectedHex)
                && string.Equals(ac.Hex, selectedHex, StringComparison.OrdinalIgnoreCase);
            Color baseColor = isSelected
                ? palette.SelectedAircraft
                : (ac.Freshness == AircraftFreshness.Stale
                    ? palette.AircraftStale
                    : palette.ResolveAltitudeColor(ac.IsGround, ac.AltitudeFt));

            // 最終点は現在位置と重複しやすいので直前まで描く
            int count = coords.Count - 1;
            for (int i = 0; i < count; i++)
            {
                var pt = RadarProjection.LatLonToScreen(
                    profile.Lat,
                    profile.Lon,
                    coords[i].Latitude,
                    coords[i].Longitude,
                    rangeKm,
                    geom.CenterX,
                    geom.CenterY,
                    geom.RadiusPx);
                double dx = pt.X - item.ScreenX;
                double dy = pt.Y - item.ScreenY;
                if (dx * dx + dy * dy < 16.0) continue;

                double t = count <= 1 ? 1.0 : (double)i / (count - 1);
                byte alpha = (byte)(38 + t * 102); // 約 15%〜55%
                float dotR = isSelected ? 2.1f : 1.7f;
                var dotColor = Color.FromArgb(alpha, baseColor.R, baseColor.G, baseColor.B);
                ds.FillCircle((float)pt.X, (float)pt.Y, dotR, dotColor);
            }
        }
    }

    private static void DrawVelocityVectors(
        CanvasDrawingSession ds,
        IReadOnlyList<RadarAircraftItem> items,
        int rangeKm,
        float cx,
        float cy,
        float radius,
        string? selectedHex,
        CanvasStrokeStyle strokeStyle,
        ThemePalette palette)
    {
        foreach (var item in items)
        {
            var ac = item.Aircraft;
            if (ac.IsGround || !ac.GroundSpeedKt.HasValue || !ac.TrackDeg.HasValue)
            {
                continue;
            }

            var end = RadarProjection.ComputeVelocityVectorEnd(
                item.ScreenX,
                item.ScreenY,
                ac.GroundSpeedKt.Value,
                ac.TrackDeg.Value,
                rangeKm,
                radius);
            if (!end.HasValue)
            {
                continue;
            }

            var clipped = AirportCatalog.ClipSegmentToCircle(
                item.ScreenX - cx,
                item.ScreenY - cy,
                end.Value.X - cx,
                end.Value.Y - cy,
                radius);
            if (!clipped.HasValue)
            {
                continue;
            }

            bool isSelected = !string.IsNullOrEmpty(selectedHex)
                && string.Equals(ac.Hex, selectedHex, StringComparison.OrdinalIgnoreCase);
            Color baseColor = isSelected
                ? palette.SelectedAircraft
                : (ac.Freshness == AircraftFreshness.Stale
                    ? palette.AircraftStale
                    : palette.ResolveAltitudeColor(false, ac.AltitudeFt));
            var penColor = Color.FromArgb(isSelected ? (byte)220 : (byte)178, baseColor.R, baseColor.G, baseColor.B);
            ds.DrawLine(
                cx + (float)clipped.Value.X1,
                cy + (float)clipped.Value.Y1,
                cx + (float)clipped.Value.X2,
                cy + (float)clipped.Value.Y2,
                penColor,
                isSelected ? 1.8f : 1.4f,
                strokeStyle);
        }
    }

    private static void AddPathToBuilder(
        CanvasPathBuilder pb,
        IReadOnlyList<PointD> points,
        double sceneCx,
        double sceneCy,
        float cx,
        float cy,
        double scale,
        bool closed)
    {
        float x0 = cx + (float)((points[0].X - sceneCx) * scale);
        float y0 = cy + (float)((points[0].Y - sceneCy) * scale);
        pb.BeginFigure(x0, y0);
        for (int i = 1; i < points.Count; i++)
        {
            float xi = cx + (float)((points[i].X - sceneCx) * scale);
            float yi = cy + (float)((points[i].Y - sceneCy) * scale);
            pb.AddLine(xi, yi);
        }
        pb.EndFigure(closed ? CanvasFigureLoop.Closed : CanvasFigureLoop.Open);
    }

    private static void DrawPolylinePaths(
        CanvasDrawingSession ds,
        IReadOnlyList<MapVectorPath> paths,
        double sceneCx,
        double sceneCy,
        float cx,
        float cy,
        double scale,
        Color color,
        float strokeWidth,
        CanvasStrokeStyle? strokeStyle)
    {
        foreach (var path in paths)
        {
            if (path.Points.Count < 2) continue;
            using var pb = new CanvasPathBuilder(ds);
            AddPathToBuilder(pb, path.Points, sceneCx, sceneCy, cx, cy, scale, path.Closed);
            using var geo = CanvasGeometry.CreatePath(pb);
            if (strokeStyle is not null)
            {
                ds.DrawGeometry(geo, color, strokeWidth, strokeStyle);
            }
            else
            {
                ds.DrawGeometry(geo, color, strokeWidth);
            }
        }
    }

    private static void DrawAirports(
        CanvasDrawingSession ds,
        AirportDataset dataset,
        AirspaceProfile profile,
        int rangeKm,
        float cx,
        float cy,
        float radius,
        IReadOnlyList<PlacedLabel> aircraftLabels,
        CanvasTextFormat format,
        CanvasTypography typography,
        ThemePalette palette)
    {
        var visible = AirportCatalog.GetVisibleAirports(
            dataset,
            rangeKm,
            (lat, lon) => RadarProjection.DistanceAndBearing(profile.Lat, profile.Lon, lat, lon).DistanceKm);

        var occupied = new List<LabelBounds>(aircraftLabels.Count + visible.Count);
        foreach (var al in aircraftLabels)
        {
            occupied.Add(new LabelBounds(al.X, al.Y, al.Width, al.Height));
        }

        foreach (var item in visible)
        {
            var pt = RadarProjection.LatLonToScreen(
                profile.Lat, profile.Lon, item.Airport.Lat, item.Airport.Lon, rangeKm, cx, cy, radius);

            // 10 km レンジ時は滑走路中心線を円盤内にクリップして描画する
            if (item.Mode == AirportDisplayMode.Runway && item.Runways is not null)
            {
                foreach (var rwy in item.Runways)
                {
                    var p1 = RadarProjection.LatLonToScreen(
                        profile.Lat, profile.Lon, rwy.LeLat, rwy.LeLon, rangeKm, cx, cy, radius);
                    var p2 = RadarProjection.LatLonToScreen(
                        profile.Lat, profile.Lon, rwy.HeLat, rwy.HeLon, rangeKm, cx, cy, radius);
                    var clipped = AirportCatalog.ClipSegmentToCircle(
                        p1.X - cx, p1.Y - cy, p2.X - cx, p2.Y - cy, radius);
                    if (clipped is not null)
                    {
                        ds.DrawLine(
                            cx + (float)clipped.Value.X1,
                            cy + (float)clipped.Value.Y1,
                            cx + (float)clipped.Value.X2,
                            cy + (float)clipped.Value.Y2,
                            palette.AirportColor,
                            3.0f);
                    }
                }
            }

            float dx = (float)pt.X - cx;
            float dy = (float)pt.Y - cy;
            if (dx * dx + dy * dy > radius * radius) continue;

            // 航空図風の空港記号（円＋4方向小目盛り＋中心点）
            float px = (float)pt.X;
            float py = (float)pt.Y;
            ds.DrawCircle(px, py, 5.0f, palette.AirportColor, 1.5f);
            ds.DrawLine(px - 7.5f, py, px - 5.0f, py, palette.AirportColor, 1.5f);
            ds.DrawLine(px + 5.0f, py, px + 7.5f, py, palette.AirportColor, 1.5f);
            ds.DrawLine(px, py - 7.5f, px, py - 5.0f, palette.AirportColor, 1.5f);
            ds.DrawLine(px, py + 5.0f, px, py + 7.5f, palette.AirportColor, 1.5f);
            ds.FillCircle(px, py, 1.6f, palette.AirportColor);

            if (!item.LabelAllowed || string.IsNullOrWhiteSpace(item.Label)) continue;

            var (lw, lh) = MeasureSingleLine(ds, item.Label, format, typography);
            var rect = new LabelBounds(pt.X + 9.0, pt.Y - lh / 2.0, lw + 2.0, lh + 2.0);
            if (occupied.Any(o => Intersects(o, rect))) continue;

            occupied.Add(rect);
            DrawHaloText(
                ds,
                item.Label,
                (float)rect.X,
                (float)rect.Y,
                format,
                typography,
                palette.AirportColor,
                palette.LandFill,
                strongHalo: false);
        }
    }

    private static void DrawAircraftSymbol(
        CanvasDrawingSession ds,
        float x,
        float y,
        AircraftRecord ac,
        bool isSelected,
        Color fillColor,
        Color outlineColor)
    {
        const float size = 9.0f;

        if (ac.IsGround)
        {
            float half = size * 0.72f;
            ds.FillRectangle(x - half, y - half, half * 2f, half * 2f, fillColor);
            ds.DrawRectangle(x - half, y - half, half * 2f, half * 2f, outlineColor, 1.1f);
            if (isSelected)
            {
                float inner = half + 4.5f;
                float outer = half + 8.5f;
                ds.DrawRectangle(x - inner, y - inner, inner * 2f, inner * 2f, fillColor, 1.8f);
                ds.DrawRectangle(x - outer, y - outer, outer * 2f, outer * 2f, fillColor, 1.2f);
            }
            return;
        }

        double headingDeg = ac.TrackDeg ?? 0.0;
        Vector2 nose = Polar(x, y, headingDeg, size * 1.35f);
        Vector2 left = Polar(x, y, headingDeg - 140.0, size * 0.95f);
        Vector2 right = Polar(x, y, headingDeg + 140.0, size * 0.95f);

        using var pb = new CanvasPathBuilder(ds);
        pb.BeginFigure(nose);
        pb.AddLine(left);
        pb.AddLine(right);
        pb.EndFigure(CanvasFigureLoop.Closed);
        using var geo = CanvasGeometry.CreatePath(pb);
        ds.FillGeometry(geo, fillColor);
        ds.DrawGeometry(geo, outlineColor, 1.1f);

        if (isSelected)
        {
            ds.DrawCircle(x, y, size * 1.85f, fillColor, 1.9f);
            ds.DrawCircle(x, y, size * 1.85f + 4.5f, fillColor, 1.3f);
        }
    }

    private static Vector2 Polar(float cx, float cy, double degFromNorth, float radius)
    {
        double rad = degFromNorth * Math.PI / 180.0;
        return new Vector2(cx + (float)(radius * Math.Sin(rad)), cy - (float)(radius * Math.Cos(rad)));
    }

    private static CanvasTextLayout CreateTabularLayout(
        CanvasDrawingSession ds,
        string text,
        CanvasTextFormat format,
        CanvasTypography typography)
    {
        var layout = new CanvasTextLayout(ds, text, format, 2000f, 200f);
        if (text.Length > 0)
        {
            layout.SetTypography(0, text.Length, typography);
        }
        return layout;
    }

    private static void DrawTextTabular(
        CanvasDrawingSession ds,
        string text,
        float x,
        float y,
        CanvasTextFormat format,
        CanvasTypography typography,
        Color color)
    {
        using var layout = CreateTabularLayout(ds, text, format, typography);
        ds.DrawTextLayout(layout, x, y, color);
    }

    private static void DrawCenteredText(
        CanvasDrawingSession ds,
        string text,
        float cx,
        float y,
        CanvasTextFormat format,
        CanvasTypography typography,
        Color color,
        bool centerY)
    {
        using var layout = CreateTabularLayout(ds, text, format, typography);
        float drawX = cx - (float)layout.LayoutBounds.Width / 2f;
        float drawY = centerY ? y - (float)layout.LayoutBounds.Height / 2f : y;
        ds.DrawTextLayout(layout, drawX, drawY, color);
    }

    private static (double Width, double Height) MeasureLines(
        CanvasDrawingSession ds,
        IReadOnlyList<string> lines,
        CanvasTextFormat format,
        CanvasTypography typography)
    {
        double maxW = 0;
        foreach (string line in lines)
        {
            var (w, _) = MeasureSingleLine(ds, line, format, typography);
            if (w > maxW) maxW = w;
        }
        double h = Math.Max(15.0, lines.Count * 15.0);
        return (Math.Max(28.0, maxW), h);
    }

    private static (double Width, double Height) MeasureSingleLine(
        CanvasDrawingSession ds,
        string text,
        CanvasTextFormat format,
        CanvasTypography typography)
    {
        using var layout = CreateTabularLayout(ds, text, format, typography);
        return (layout.LayoutBounds.Width, layout.LayoutBounds.Height);
    }

    private static void DrawHaloText(
        CanvasDrawingSession ds,
        string text,
        float x,
        float y,
        CanvasTextFormat format,
        CanvasTypography typography,
        Color fg,
        Color halo,
        bool strongHalo)
    {
        using var layout = CreateTabularLayout(ds, text, format, typography);
        if (strongHalo)
        {
            ds.DrawTextLayout(layout, x - 1.5f, y, halo);
            ds.DrawTextLayout(layout, x + 1.5f, y, halo);
            ds.DrawTextLayout(layout, x, y - 1.5f, halo);
            ds.DrawTextLayout(layout, x, y + 1.5f, halo);
        }
        ds.DrawTextLayout(layout, x - 1f, y - 1f, halo);
        ds.DrawTextLayout(layout, x + 1f, y - 1f, halo);
        ds.DrawTextLayout(layout, x - 1f, y + 1f, halo);
        ds.DrawTextLayout(layout, x + 1f, y + 1f, halo);
        ds.DrawTextLayout(layout, x, y, fg);
    }

    private static void DrawCenteredHaloText(
        CanvasDrawingSession ds,
        string text,
        float cx,
        float cy,
        CanvasTextFormat format,
        CanvasTypography typography,
        Color fg,
        Color halo,
        bool strongHalo)
    {
        using var layout = CreateTabularLayout(ds, text, format, typography);
        float x = cx - (float)layout.LayoutBounds.Width / 2f;
        float y = cy - (float)layout.LayoutBounds.Height / 2f;
        if (strongHalo)
        {
            ds.DrawTextLayout(layout, x - 1.5f, y, halo);
            ds.DrawTextLayout(layout, x + 1.5f, y, halo);
            ds.DrawTextLayout(layout, x, y - 1.5f, halo);
            ds.DrawTextLayout(layout, x, y + 1.5f, halo);
        }
        ds.DrawTextLayout(layout, x - 1f, y - 1f, halo);
        ds.DrawTextLayout(layout, x + 1f, y - 1f, halo);
        ds.DrawTextLayout(layout, x - 1f, y + 1f, halo);
        ds.DrawTextLayout(layout, x + 1f, y + 1f, halo);
        ds.DrawTextLayout(layout, x, y, fg);
    }

    private static void DrawRightAlignedHaloText(
        CanvasDrawingSession ds,
        string text,
        float rightX,
        float y,
        CanvasTextFormat format,
        CanvasTypography typography,
        Color fg,
        Color halo)
    {
        using var layout = CreateTabularLayout(ds, text, format, typography);
        float x = rightX - (float)layout.LayoutBounds.Width;
        ds.DrawTextLayout(layout, x - 1f, y - 1f, halo);
        ds.DrawTextLayout(layout, x + 1f, y - 1f, halo);
        ds.DrawTextLayout(layout, x - 1f, y + 1f, halo);
        ds.DrawTextLayout(layout, x + 1f, y + 1f, halo);
        ds.DrawTextLayout(layout, x, y, fg);
    }

    private static (double X, double Y) ClosestPointOnRect(
        double px, double py, double rx, double ry, double rw, double rh)
    {
        double cx = Math.Clamp(px, rx, rx + rw);
        double cy = Math.Clamp(py, ry, ry + rh);
        return (cx, cy);
    }

    private static bool Intersects(LabelBounds a, LabelBounds b) =>
        a.X < b.X + b.Width && a.X + a.Width > b.X && a.Y < b.Y + b.Height && a.Y + a.Height > b.Y;
}
