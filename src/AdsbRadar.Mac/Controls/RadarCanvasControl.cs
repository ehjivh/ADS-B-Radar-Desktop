using System.Globalization;
using AdsbRadar.Core.Adsb;
using AdsbRadar.Core.Airports;
using AdsbRadar.Core.Geo;
using AdsbRadar.Core.Profiles;
using AdsbRadar.Core.Settings;
using AdsbRadar.Core.Tiles;
using AdsbRadar.Mac.Rendering;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace AdsbRadar.Mac.Controls;

public readonly record struct RadarGeometry(double CenterX, double CenterY, double RadiusPx);

/// <summary>
/// レーダー円盤（背景地図・距離リング・方位目盛り・空港/滑走路・航空機・3段ラベル・出典）を
/// Avalonia の DrawingContext で描画するカスタムコントロール（Windows 版 RadarRenderer 準拠）。
/// </summary>
public sealed class RadarCanvasControl : Control
{
    private AirspaceProfile _profile = ProfileCatalog.Builtins[0];
    private int _rangeKm = ProfileCatalog.Builtins[0].DefaultRangeKm;
    private IReadOnlyList<AircraftRecord> _aircraft = [];
    private string? _selectedHex;
    private AppSettings _settings = new();
    private MapBackgroundScene? _mapScene;
    private bool _isMapGenerating;
    private AirportDataset? _airportDataset;
    private ThemePalette _palette = ThemePalette.Light;
    private List<RadarAircraftItem> _lastItems = [];

    public static RadarGeometry ComputeGeometry(double width, double height)
    {
        double topMargin = 34.0;
        double bottomMargin = 20.0;
        double usableW = Math.Max(80.0, width - 36.0);
        double usableH = Math.Max(80.0, height - topMargin - bottomMargin);
        double radius = Math.Max(40.0, Math.Min(usableW, usableH) / 2.0 - 4.0);
        double cx = width / 2.0;
        double cy = topMargin + usableH / 2.0;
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

    public void Update(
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
        _profile = profile;
        _rangeKm = rangeKm;
        _aircraft = aircraft;
        _selectedHex = selectedHex;
        _settings = settings;
        _mapScene = mapScene;
        _isMapGenerating = isMapGenerating;
        _airportDataset = airportDataset;
        _palette = palette;
        InvalidateVisual();
    }

    public AircraftRecord? HitTest(Point point, double hitRadius = 24.0)
    {
        double width = Bounds.Width;
        double height = Bounds.Height;
        if (width <= 1.0 || height <= 1.0)
        {
            return null;
        }

        var items = _lastItems.Count == _aircraft.Count
            ? _lastItems
            : BuildScreenItems(_aircraft, _profile, _rangeKm, ComputeGeometry(width, height));

        AircraftRecord? best = null;
        double bestDistSq = hitRadius * hitRadius;
        foreach (var item in items)
        {
            double dx = item.ScreenX - point.X;
            double dy = item.ScreenY - point.Y;
            double distSq = dx * dx + dy * dy;
            if (distSq <= bestDistSq)
            {
                bestDistSq = distSq;
                best = item.Aircraft;
            }
        }
        return best;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        double width = Bounds.Width;
        double height = Bounds.Height;
        if (width <= 1.0 || height <= 1.0)
        {
            return;
        }

        try
        {
            var palette = _palette;
            var bgBrush = new SolidColorBrush(palette.Background);
            var fgBrush = new SolidColorBrush(palette.Foreground);
            var labelGrayBrush = new SolidColorBrush(palette.LabelGray);
            var dividerBrush = new SolidColorBrush(palette.Divider);
            var airportBrush = new SolidColorBrush(palette.AirportColor);
            var staleBrush = new SolidColorBrush(palette.AircraftStale);

            context.DrawRectangle(bgBrush, null, new Rect(0, 0, width, height));

            var geom = ComputeGeometry(width, height);
            double cx = geom.CenterX;
            double cy = geom.CenterY;
            double radius = geom.RadiusPx;
            var center = new Point(cx, cy);

            var fontFamily = ThemePalette.DefaultFontFamily;
            var normalTypeface = new Typeface(fontFamily, FontStyle.Normal, FontWeight.Normal);
            var semiBoldTypeface = new Typeface(fontFamily, FontStyle.Normal, FontWeight.SemiBold);
            var boldTypeface = new Typeface(fontFamily, FontStyle.Normal, FontWeight.Bold);

            // 1. 背景地図（レーダー円盤内へクリップ）
            if (_mapScene is not null && _mapScene.Features.Count > 0 && _mapScene.RadiusPx > 1.0)
            {
                var clipGeo = new EllipseGeometry(new Rect(cx - radius, cy - radius, radius * 2.0, radius * 2.0));
                using (context.PushGeometryClip(clipGeo))
                {
                    DrawMapScene(context, _mapScene, cx, cy, radius, palette);
                }
            }

            // 2. 距離リング（4 等分）とレンジ数値（北東 45 度軸）
            var outerRingPen = new Pen(fgBrush, 2.0);
            var innerRingPen = new Pen(dividerBrush, 1.0);
            for (int i = 1; i <= 4; i++)
            {
                double rr = radius * i / 4.0;
                bool isOuter = i == 4;
                context.DrawEllipse(null, isOuter ? outerRingPen : innerRingPen, center, rr, rr);

                int kmValue = (int)Math.Floor(_rangeKm * i / 4.0);
                var pt = AdsbFiClient.RingLabelPoint(cx, cy, rr);
                DrawHaloText(
                    context,
                    $"{kmValue}",
                    pt.X - 16.0,
                    pt.Y + 2.0,
                    normalTypeface,
                    12.0,
                    labelGrayBrush,
                    bgBrush,
                    strongHalo: false);
            }

            // 3. 方位目盛り（30°刻み）と外周外側の北表示「N」
            var cardinalTickPen = new Pen(labelGrayBrush, 2.0);
            var minorTickPen = new Pen(labelGrayBrush, 1.0);
            for (int deg = 0; deg < 360; deg += 30)
            {
                double rad = deg * Math.PI / 180.0;
                bool isCardinal = deg % 90 == 0;
                double tickLen = isCardinal ? 14.0 : 8.0;
                double x1 = cx + radius * Math.Sin(rad);
                double y1 = cy - radius * Math.Cos(rad);
                double x2 = cx + (radius - tickLen) * Math.Sin(rad);
                double y2 = cy - (radius - tickLen) * Math.Cos(rad);
                context.DrawLine(isCardinal ? cardinalTickPen : minorTickPen, new Point(x1, y1), new Point(x2, y2));
            }

            var northFt = MakeText("N", boldTypeface, 18.0, fgBrush);
            context.DrawText(northFt, new Point(cx - northFt.Width / 2.0, cy - radius - 26.0));

            // 中心マーク（7x7 塗りつぶし四角）
            context.DrawRectangle(fgBrush, null, new Rect(cx - 3.5, cy - 3.5, 7.0, 7.0));

            // 4. 航空機スクリーン座標とラベル配置（優先順位・衝突回避）
            var items = BuildScreenItems(_aircraft, _profile, _rangeKm, geom);
            _lastItems = items;
            var bounds = new LabelBounds(4, 4, Math.Max(10, width - 8), Math.Max(10, height - 8));
            var placedLabels = AdsbFiClient.PlaceLabels(
                items,
                _settings.MaxLabels,
                _selectedHex,
                _settings.Units,
                lines => MeasureLines(lines, normalTypeface, 12.5, fgBrush),
                bounds);

            // 5. 空港・滑走路オーバーレイ（航空機記号・ラベルの下層）
            if (_settings.ShowAirports && _airportDataset is not null)
            {
                DrawAirports(
                    context,
                    _airportDataset,
                    _profile,
                    _rangeKm,
                    cx,
                    cy,
                    radius,
                    placedLabels,
                    normalTypeface,
                    airportBrush,
                    bgBrush);
            }

            // 6. 引き出し線（機体記号・ラベルの下層）
            var leaderPen = new Pen(labelGrayBrush, 1.0);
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
                context.DrawLine(leaderPen, new Point(label.AnchorX, label.AnchorY), new Point(tx, ty));
            }

            // 7. 航空機記号（飛行中は針路三角形、地上機は四角、選択中は二重枠）
            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                var ac = item.Aircraft;
                bool isSelected = !string.IsNullOrEmpty(_selectedHex)
                    && string.Equals(ac.Hex, _selectedHex, StringComparison.OrdinalIgnoreCase);
                IBrush fg = isSelected
                    ? fgBrush
                    : (ac.Freshness == AircraftFreshness.Stale ? staleBrush : fgBrush);

                DrawAircraftSymbol(context, item.ScreenX, item.ScreenY, ac, isSelected, fg);
            }

            // 8. 3段ラベル（ハロー縁取り付き・不透明箱なし）
            foreach (var label in placedLabels)
            {
                var ac = items[label.ItemIndex].Aircraft;
                bool isSelected = !string.IsNullOrEmpty(_selectedHex)
                    && string.Equals(ac.Hex, _selectedHex, StringComparison.OrdinalIgnoreCase);
                IBrush fg = isSelected
                    ? fgBrush
                    : (ac.Freshness == AircraftFreshness.Stale ? staleBrush : fgBrush);
                var tf = isSelected ? semiBoldTypeface : normalTypeface;

                double ly = label.Y + 2.0;
                for (int lineIdx = 0; lineIdx < label.Lines.Count; lineIdx++)
                {
                    DrawHaloText(
                        context,
                        label.Lines[lineIdx],
                        label.X + 4.0,
                        ly,
                        tf,
                        12.5,
                        fg,
                        bgBrush,
                        strongHalo: isSelected);
                    ly += 15.5;
                }
            }

            // 9. 地図未取得／背景生成中ガイダンス
            if (_isMapGenerating)
            {
                DrawCenteredHaloText(
                    context,
                    "背景地図を生成中…",
                    cx,
                    cy + 28.0,
                    normalTypeface,
                    17.0,
                    labelGrayBrush,
                    bgBrush,
                    strongHalo: true);
            }
            else if (_mapScene is null || _mapScene.LoadedTileCount == 0)
            {
                DrawCenteredHaloText(
                    context,
                    "地図未取得。設定から更新できます",
                    cx,
                    cy + 28.0,
                    normalTypeface,
                    17.0,
                    labelGrayBrush,
                    bgBrush,
                    strongHalo: true);
            }

            // 10. 出典表示（右下常設）
            DrawRightAlignedHaloText(
                context,
                "地図: 国土地理院 最適化ベクトルタイル（加工）",
                width - 10.0,
                height - 34.0,
                normalTypeface,
                11.0,
                labelGrayBrush,
                bgBrush);
            DrawRightAlignedHaloText(
                context,
                "航空機: adsb.fi Open Data",
                width - 10.0,
                height - 19.0,
                normalTypeface,
                11.0,
                labelGrayBrush,
                bgBrush);
        }
        catch
        {
            // 描画例外でアプリ全体が落ちないように保護する
        }
    }

    private static void DrawMapScene(
        DrawingContext context,
        MapBackgroundScene scene,
        double cx,
        double cy,
        double radius,
        ThemePalette palette)
    {
        double scale = radius / scene.RadiusPx;
        var waterBrush = new SolidColorBrush(palette.WaterFill);
        var adminPen = new Pen(new SolidColorBrush(palette.AdminBoundary), 1.0, dashStyle: DashStyle.Dash);
        var riverPen = new Pen(new SolidColorBrush(palette.RiverLine), 1.0);
        var railPen = new Pen(new SolidColorBrush(palette.RailLine), 1.2);
        var roadPen = new Pen(new SolidColorBrush(palette.RoadLine), 0.9);
        var coastPen = new Pen(new SolidColorBrush(palette.Coastline), 1.8);

        foreach (var feature in scene.Features)
        {
            if (feature.Paths.Count == 0) continue;

            switch (feature.Kind)
            {
                case MapRenderKind.WaterFill:
                {
                    var geo = new StreamGeometry();
                    bool anyFigure = false;
                    using (var gc = geo.Open())
                    {
                        // Even-Odd 規則で島や中州の穴を正しく抜く（BeginFigure より前に設定）
                        gc.SetFillRule(FillRule.EvenOdd);
                        foreach (var path in feature.Paths)
                        {
                            if (path.Points.Count < 3) continue;
                            WritePathToGeometry(gc, path.Points, scene.CenterX, scene.CenterY, cx, cy, scale, isFilled: true, isClosed: true);
                            anyFigure = true;
                        }
                    }
                    if (anyFigure)
                    {
                        context.DrawGeometry(waterBrush, null, geo);
                    }
                    break;
                }
                case MapRenderKind.AdminBoundary:
                    DrawPolylinePaths(context, feature.Paths, scene.CenterX, scene.CenterY, cx, cy, scale, adminPen);
                    break;
                case MapRenderKind.RiverLine:
                    DrawPolylinePaths(context, feature.Paths, scene.CenterX, scene.CenterY, cx, cy, scale, riverPen);
                    break;
                case MapRenderKind.RailLine:
                    DrawPolylinePaths(context, feature.Paths, scene.CenterX, scene.CenterY, cx, cy, scale, railPen);
                    break;
                case MapRenderKind.RoadLine:
                    DrawPolylinePaths(context, feature.Paths, scene.CenterX, scene.CenterY, cx, cy, scale, roadPen);
                    break;
                case MapRenderKind.Coastline:
                    DrawPolylinePaths(context, feature.Paths, scene.CenterX, scene.CenterY, cx, cy, scale, coastPen);
                    break;
            }
        }
    }

    private static void WritePathToGeometry(
        StreamGeometryContext gc,
        IReadOnlyList<PointD> points,
        double sceneCx,
        double sceneCy,
        double cx,
        double cy,
        double scale,
        bool isFilled,
        bool isClosed)
    {
        double x0 = cx + (points[0].X - sceneCx) * scale;
        double y0 = cy + (points[0].Y - sceneCy) * scale;
        gc.BeginFigure(new Point(x0, y0), isFilled);
        for (int i = 1; i < points.Count; i++)
        {
            double xi = cx + (points[i].X - sceneCx) * scale;
            double yi = cy + (points[i].Y - sceneCy) * scale;
            gc.LineTo(new Point(xi, yi));
        }
        gc.EndFigure(isClosed);
    }

    private static void DrawPolylinePaths(
        DrawingContext context,
        IReadOnlyList<MapVectorPath> paths,
        double sceneCx,
        double sceneCy,
        double cx,
        double cy,
        double scale,
        IPen pen)
    {
        foreach (var path in paths)
        {
            if (path.Points.Count < 2) continue;
            var geo = new StreamGeometry();
            using (var gc = geo.Open())
            {
                WritePathToGeometry(gc, path.Points, sceneCx, sceneCy, cx, cy, scale, isFilled: false, isClosed: path.Closed);
            }
            context.DrawGeometry(null, pen, geo);
        }
    }

    private static void DrawAirports(
        DrawingContext context,
        AirportDataset dataset,
        AirspaceProfile profile,
        int rangeKm,
        double cx,
        double cy,
        double radius,
        IReadOnlyList<PlacedLabel> aircraftLabels,
        Typeface typeface,
        IBrush airportBrush,
        IBrush haloBrush)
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

        var runwayPen = new Pen(airportBrush, 3.0);
        var markerPen = new Pen(airportBrush, 1.5);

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
                        context.DrawLine(
                            runwayPen,
                            new Point(cx + clipped.Value.X1, cy + clipped.Value.Y1),
                            new Point(cx + clipped.Value.X2, cy + clipped.Value.Y2));
                    }
                }
            }

            double dx = pt.X - cx;
            double dy = pt.Y - cy;
            if (dx * dx + dy * dy > radius * radius) continue;

            context.DrawEllipse(null, markerPen, new Point(pt.X, pt.Y), 4.5, 4.5);
            context.DrawRectangle(airportBrush, null, new Rect(pt.X - 1.5, pt.Y - 1.5, 3.0, 3.0));

            if (!item.LabelAllowed || string.IsNullOrWhiteSpace(item.Label)) continue;

            var ft = MakeText(item.Label, typeface, 11.5, airportBrush);
            var rect = new LabelBounds(pt.X + 7.0, pt.Y - ft.Height / 2.0, ft.Width + 2.0, ft.Height + 2.0);
            if (occupied.Any(o => Intersects(o, rect))) continue;

            occupied.Add(rect);
            DrawHaloText(
                context,
                item.Label,
                rect.X,
                rect.Y,
                typeface,
                11.5,
                airportBrush,
                haloBrush,
                strongHalo: false);
        }
    }

    private static void DrawAircraftSymbol(
        DrawingContext context,
        double x,
        double y,
        AircraftRecord ac,
        bool isSelected,
        IBrush fg)
    {
        const double size = 9.5;

        if (ac.IsGround)
        {
            double half = size * 0.85;
            context.DrawRectangle(null, new Pen(fg, isSelected ? 2.8 : 2.0), new Rect(x - half, y - half, half * 2.0, half * 2.0));
            if (isSelected)
            {
                double outer = half + 6.0;
                context.DrawRectangle(null, new Pen(fg, 2.0), new Rect(x - outer, y - outer, outer * 2.0, outer * 2.0));
            }
            return;
        }

        double headingDeg = ac.TrackDeg ?? 0.0;
        var nose = Polar(x, y, headingDeg, size * 1.4);
        var left = Polar(x, y, headingDeg - 140.0, size);
        var right = Polar(x, y, headingDeg + 140.0, size);

        var geo = new StreamGeometry();
        using (var gc = geo.Open())
        {
            gc.BeginFigure(nose, isFilled: false);
            gc.LineTo(left);
            gc.LineTo(right);
            gc.EndFigure(isClosed: true);
        }
        context.DrawGeometry(null, new Pen(fg, isSelected ? 3.0 : 2.0), geo);

        if (isSelected)
        {
            var center = new Point(x, y);
            context.DrawEllipse(null, new Pen(fg, 2.0), center, size * 1.9, size * 1.9);
            context.DrawEllipse(null, new Pen(fg, 1.5), center, size * 1.9 + 5.0, size * 1.9 + 5.0);
        }
    }

    private static Point Polar(double cx, double cy, double degFromNorth, double radius)
    {
        double rad = degFromNorth * Math.PI / 180.0;
        return new Point(cx + radius * Math.Sin(rad), cy - radius * Math.Cos(rad));
    }

    private static (double Width, double Height) MeasureLines(
        IReadOnlyList<string> lines,
        Typeface typeface,
        double fontSize,
        IBrush brush)
    {
        double maxW = 0;
        foreach (string line in lines)
        {
            var ft = MakeText(line, typeface, fontSize, brush);
            if (ft.Width > maxW) maxW = ft.Width;
        }
        double h = Math.Max(15.5, lines.Count * 15.5);
        return (Math.Max(24.0, maxW), h);
    }

    private static void DrawHaloText(
        DrawingContext context,
        string text,
        double x,
        double y,
        Typeface typeface,
        double size,
        IBrush fg,
        IBrush halo,
        bool strongHalo)
    {
        var haloFt = MakeText(text, typeface, size, halo);
        var fgFt = MakeText(text, typeface, size, fg);

        if (strongHalo)
        {
            context.DrawText(haloFt, new Point(x - 1.5, y));
            context.DrawText(haloFt, new Point(x + 1.5, y));
            context.DrawText(haloFt, new Point(x, y - 1.5));
            context.DrawText(haloFt, new Point(x, y + 1.5));
        }
        context.DrawText(haloFt, new Point(x - 1.0, y - 1.0));
        context.DrawText(haloFt, new Point(x + 1.0, y - 1.0));
        context.DrawText(haloFt, new Point(x - 1.0, y + 1.0));
        context.DrawText(haloFt, new Point(x + 1.0, y + 1.0));
        context.DrawText(fgFt, new Point(x, y));
    }

    private static void DrawCenteredHaloText(
        DrawingContext context,
        string text,
        double cx,
        double cy,
        Typeface typeface,
        double size,
        IBrush fg,
        IBrush halo,
        bool strongHalo)
    {
        var measure = MakeText(text, typeface, size, fg);
        DrawHaloText(
            context,
            text,
            cx - measure.Width / 2.0,
            cy - measure.Height / 2.0,
            typeface,
            size,
            fg,
            halo,
            strongHalo);
    }

    private static void DrawRightAlignedHaloText(
        DrawingContext context,
        string text,
        double rightX,
        double y,
        Typeface typeface,
        double size,
        IBrush fg,
        IBrush halo)
    {
        var measure = MakeText(text, typeface, size, fg);
        DrawHaloText(context, text, rightX - measure.Width, y, typeface, size, fg, halo, strongHalo: false);
    }

    private static FormattedText MakeText(string text, Typeface typeface, double size, IBrush brush) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, size, brush);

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
