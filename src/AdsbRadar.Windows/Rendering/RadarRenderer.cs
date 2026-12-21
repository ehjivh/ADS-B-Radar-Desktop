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

namespace AdsbRadar.Windows.Rendering;

public readonly record struct RadarGeometry(float CenterX, float CenterY, float RadiusPx);

/// <summary>
/// レーダー円盤（背景地図・距離リング・方位目盛り・空港/滑走路・航空機・3段ラベル・出典）を Win2D で描画する。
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
        ThemePalette palette)
    {
        if (width <= 1f || height <= 1f) return;

        try
        {
            ds.Clear(palette.Background);
            var geom = ComputeGeometry(width, height);
            float cx = geom.CenterX;
            float cy = geom.CenterY;
            float radius = geom.RadiusPx;

            using var dashed = new CanvasStrokeStyle { DashStyle = CanvasDashStyle.Dash };
            using var northFormat = new CanvasTextFormat
            {
                FontFamily = DefaultFontFamily,
                FontSize = 18f,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = CanvasHorizontalAlignment.Center
            };
            using var ringFormat = new CanvasTextFormat
            {
                FontFamily = DefaultFontFamily,
                FontSize = 12f
            };
            using var labelFormat = new CanvasTextFormat
            {
                FontFamily = DefaultFontFamily,
                FontSize = 12.5f
            };
            using var selectedLabelFormat = new CanvasTextFormat
            {
                FontFamily = DefaultFontFamily,
                FontSize = 12.5f,
                FontWeight = FontWeights.SemiBold
            };
            using var airportLabelFormat = new CanvasTextFormat
            {
                FontFamily = DefaultFontFamily,
                FontSize = 11.5f
            };
            using var noticeFormat = new CanvasTextFormat
            {
                FontFamily = DefaultFontFamily,
                FontSize = 17f,
                HorizontalAlignment = CanvasHorizontalAlignment.Center,
                VerticalAlignment = CanvasVerticalAlignment.Center
            };
            using var attribFormat = new CanvasTextFormat
            {
                FontFamily = DefaultFontFamily,
                FontSize = 11f,
                HorizontalAlignment = CanvasHorizontalAlignment.Right
            };

            // 1. 背景地図（レーダー円盤内へクリップ）
            if (mapScene is not null && mapScene.Features.Count > 0 && mapScene.RadiusPx > 1.0)
            {
                using var clipGeo = CanvasGeometry.CreateCircle(ds, cx, cy, radius);
                using (ds.CreateLayer(1.0f, clipGeo))
                {
                    DrawMapScene(ds, mapScene, cx, cy, radius, dashed, palette);
                }
            }

            // 2. 距離リング（4 等分）とレンジ数値（北東 45 度軸）
            for (int i = 1; i <= 4; i++)
            {
                float rr = radius * i / 4f;
                bool isOuter = i == 4;
                ds.DrawCircle(
                    cx,
                    cy,
                    rr,
                    isOuter ? palette.Foreground : palette.Divider,
                    isOuter ? 2.0f : 1.0f);

                int kmValue = (int)Math.Floor(rangeKm * i / 4.0);
                var pt = AdsbFiClient.RingLabelPoint(cx, cy, rr);
                DrawHaloText(
                    ds,
                    $"{kmValue}",
                    (float)pt.X - 16f,
                    (float)pt.Y + 2f,
                    ringFormat,
                    palette.LabelGray,
                    palette.Background,
                    strongHalo: false);
            }

            // 3. 方位目盛り（30°刻み）と外周外側の北表示「N」
            for (int deg = 0; deg < 360; deg += 30)
            {
                double rad = deg * Math.PI / 180.0;
                bool isCardinal = deg % 90 == 0;
                float tickLen = isCardinal ? 14f : 8f;
                float x1 = cx + (float)(radius * Math.Sin(rad));
                float y1 = cy - (float)(radius * Math.Cos(rad));
                float x2 = cx + (float)((radius - tickLen) * Math.Sin(rad));
                float y2 = cy - (float)((radius - tickLen) * Math.Cos(rad));
                ds.DrawLine(x1, y1, x2, y2, palette.LabelGray, isCardinal ? 2.0f : 1.0f);
            }

            ds.DrawText("N", cx, cy - radius - 26f, palette.Foreground, northFormat);

            // 中心マーク（7x7 塗りつぶし四角）
            ds.FillRectangle(cx - 3.5f, cy - 3.5f, 7f, 7f, palette.Foreground);

            // 4. 航空機スクリーン座標とラベル配置（優先順位・衝突回避）
            var items = BuildScreenItems(aircraft, profile, rangeKm, geom);
            var bounds = new LabelBounds(4, 4, Math.Max(10, width - 8), Math.Max(10, height - 8));
            var placedLabels = AdsbFiClient.PlaceLabels(
                items,
                settings.MaxLabels,
                selectedHex,
                settings.Units,
                lines => MeasureLines(ds, lines, labelFormat),
                bounds);

            // 5. 空港・滑走路オーバーレイ（航空機記号・ラベルの下層）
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
                    palette);
            }

            // 6. 引き出し線（機体記号・ラベルの下層）
            foreach (var label in placedLabels)
            {
                if (!label.HasLeader) continue;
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
                    palette.LabelGray,
                    1.0f);
            }

            // 7. 航空機記号（飛行中は針路三角形、地上機は四角、選択中は二重枠）
            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                var ac = item.Aircraft;
                bool isSelected = !string.IsNullOrEmpty(selectedHex)
                    && string.Equals(ac.Hex, selectedHex, StringComparison.OrdinalIgnoreCase);
                Color fg = isSelected
                    ? palette.Foreground
                    : (ac.Freshness == AircraftFreshness.Stale ? palette.AircraftStale : palette.Foreground);

                DrawAircraftSymbol(ds, (float)item.ScreenX, (float)item.ScreenY, ac, isSelected, fg);
            }

            // 8. 3段ラベル（ハロー縁取り付き・不透明箱なし）
            foreach (var label in placedLabels)
            {
                var ac = items[label.ItemIndex].Aircraft;
                bool isSelected = !string.IsNullOrEmpty(selectedHex)
                    && string.Equals(ac.Hex, selectedHex, StringComparison.OrdinalIgnoreCase);
                Color fg = isSelected
                    ? palette.Foreground
                    : (ac.Freshness == AircraftFreshness.Stale ? palette.AircraftStale : palette.Foreground);
                var fmt = isSelected ? selectedLabelFormat : labelFormat;

                float ly = (float)label.Y + 2f;
                for (int lineIdx = 0; lineIdx < label.Lines.Count; lineIdx++)
                {
                    DrawHaloText(
                        ds,
                        label.Lines[lineIdx],
                        (float)label.X + 4f,
                        ly,
                        fmt,
                        fg,
                        palette.Background,
                        strongHalo: isSelected);
                    ly += 15.5f;
                }
            }

            // 9. 地図未取得／背景生成中ガイダンス
            if (isMapGenerating)
            {
                DrawHaloText(
                    ds,
                    "背景地図を生成中…",
                    cx,
                    cy + 28f,
                    noticeFormat,
                    palette.LabelGray,
                    palette.Background,
                    strongHalo: true);
            }
            else if (mapScene is null || mapScene.LoadedTileCount == 0)
            {
                DrawHaloText(
                    ds,
                    "地図未取得。設定から更新できます",
                    cx,
                    cy + 28f,
                    noticeFormat,
                    palette.LabelGray,
                    palette.Background,
                    strongHalo: true);
            }

            // 10. 出典表示（右下常設）
            DrawHaloText(
                ds,
                "地図: 国土地理院 最適化ベクトルタイル（加工）",
                width - 10f,
                height - 34f,
                attribFormat,
                palette.LabelGray,
                palette.Background,
                strongHalo: false);
            DrawHaloText(
                ds,
                "航空機: adsb.fi Open Data",
                width - 10f,
                height - 19f,
                attribFormat,
                palette.LabelGray,
                palette.Background,
                strongHalo: false);
        }
        catch
        {
            // 描画例外でアプリ全体が落ちないように保護する
        }
    }

    private static void DrawMapScene(
        CanvasDrawingSession ds,
        MapBackgroundScene scene,
        float cx,
        float cy,
        float radius,
        CanvasStrokeStyle dashed,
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
                    }
                    break;
                }
                case MapRenderKind.AdminBoundary:
                    DrawPolylinePaths(ds, feature.Paths, scene.CenterX, scene.CenterY, cx, cy, scale, palette.AdminBoundary, 1.0f, dashed);
                    break;
                case MapRenderKind.RiverLine:
                    DrawPolylinePaths(ds, feature.Paths, scene.CenterX, scene.CenterY, cx, cy, scale, palette.RiverLine, 1.0f, null);
                    break;
                case MapRenderKind.RailLine:
                    DrawPolylinePaths(ds, feature.Paths, scene.CenterX, scene.CenterY, cx, cy, scale, palette.RailLine, 1.2f, null);
                    break;
                case MapRenderKind.RoadLine:
                    DrawPolylinePaths(ds, feature.Paths, scene.CenterX, scene.CenterY, cx, cy, scale, palette.RoadLine, 0.9f, null);
                    break;
                case MapRenderKind.Coastline:
                    DrawPolylinePaths(ds, feature.Paths, scene.CenterX, scene.CenterY, cx, cy, scale, palette.Coastline, 1.8f, null);
                    break;
            }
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

            ds.DrawCircle((float)pt.X, (float)pt.Y, 4.5f, palette.AirportColor, 1.5f);
            ds.FillRectangle((float)pt.X - 1.5f, (float)pt.Y - 1.5f, 3f, 3f, palette.AirportColor);

            if (!item.LabelAllowed || string.IsNullOrWhiteSpace(item.Label)) continue;

            var (lw, lh) = MeasureSingleLine(ds, item.Label, format);
            var rect = new LabelBounds(pt.X + 7.0, pt.Y - lh / 2.0, lw + 2.0, lh + 2.0);
            if (occupied.Any(o => Intersects(o, rect))) continue;

            occupied.Add(rect);
            DrawHaloText(
                ds,
                item.Label,
                (float)rect.X,
                (float)rect.Y,
                format,
                palette.AirportColor,
                palette.Background,
                strongHalo: false);
        }
    }

    private static void DrawAircraftSymbol(
        CanvasDrawingSession ds,
        float x,
        float y,
        AircraftRecord ac,
        bool isSelected,
        Color fg)
    {
        const float size = 9.5f;

        if (ac.IsGround)
        {
            float half = size * 0.85f;
            ds.DrawRectangle(x - half, y - half, half * 2f, half * 2f, fg, isSelected ? 2.8f : 2.0f);
            if (isSelected)
            {
                float outer = half + 6f;
                ds.DrawRectangle(x - outer, y - outer, outer * 2f, outer * 2f, fg, 2.0f);
            }
            return;
        }

        double headingDeg = ac.TrackDeg ?? 0.0;
        Vector2 nose = Polar(x, y, headingDeg, size * 1.4f);
        Vector2 left = Polar(x, y, headingDeg - 140.0, size);
        Vector2 right = Polar(x, y, headingDeg + 140.0, size);

        using var pb = new CanvasPathBuilder(ds);
        pb.BeginFigure(nose);
        pb.AddLine(left);
        pb.AddLine(right);
        pb.EndFigure(CanvasFigureLoop.Closed);
        using var geo = CanvasGeometry.CreatePath(pb);
        ds.DrawGeometry(geo, fg, isSelected ? 3.0f : 2.0f);

        if (isSelected)
        {
            ds.DrawCircle(x, y, size * 1.9f, fg, 2.0f);
            ds.DrawCircle(x, y, size * 1.9f + 5f, fg, 1.5f);
        }
    }

    private static Vector2 Polar(float cx, float cy, double degFromNorth, float radius)
    {
        double rad = degFromNorth * Math.PI / 180.0;
        return new Vector2(cx + (float)(radius * Math.Sin(rad)), cy - (float)(radius * Math.Cos(rad)));
    }

    private static (double Width, double Height) MeasureLines(
        CanvasDrawingSession ds,
        IReadOnlyList<string> lines,
        CanvasTextFormat format)
    {
        double maxW = 0;
        foreach (string line in lines)
        {
            var (w, _) = MeasureSingleLine(ds, line, format);
            if (w > maxW) maxW = w;
        }
        double h = Math.Max(15.5, lines.Count * 15.5);
        return (Math.Max(24.0, maxW), h);
    }

    private static (double Width, double Height) MeasureSingleLine(
        CanvasDrawingSession ds,
        string text,
        CanvasTextFormat format)
    {
        using var layout = new CanvasTextLayout(ds, text, format, 400f, 100f);
        return (layout.LayoutBounds.Width, layout.LayoutBounds.Height);
    }

    private static void DrawHaloText(
        CanvasDrawingSession ds,
        string text,
        float x,
        float y,
        CanvasTextFormat format,
        Color fg,
        Color halo,
        bool strongHalo)
    {
        if (strongHalo)
        {
            ds.DrawText(text, x - 1.5f, y, halo, format);
            ds.DrawText(text, x + 1.5f, y, halo, format);
            ds.DrawText(text, x, y - 1.5f, halo, format);
            ds.DrawText(text, x, y + 1.5f, halo, format);
        }
        ds.DrawText(text, x - 1f, y - 1f, halo, format);
        ds.DrawText(text, x + 1f, y - 1f, halo, format);
        ds.DrawText(text, x - 1f, y + 1f, halo, format);
        ds.DrawText(text, x + 1f, y + 1f, halo, format);
        ds.DrawText(text, x, y, fg, format);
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
